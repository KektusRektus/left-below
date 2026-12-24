using System;
using System.Collections.Generic;
using Godot;
using Saltopto.Game.Audio;
using Saltopto.Game.Editor;
using Saltopto.Game.Terminal;
using Saltopto.Sim.Design;
using Saltopto.Sim.Missions;
using Saltopto.Sim.Play;

namespace Saltopto.Game.Menu;

/// <summary>The career's file in the game's user folder.</summary>
public static class CareerFile
{
    /// <summary>Changed with <c>--career=file</c> on the command line.</summary>
    public static string Path { get; set; } = "user://career.json";

    /// <summary>Where the map of a floor is kept.</summary>
    public static string Survey(int seed, int place, int floor) => $"{Path.GetBaseName()}_maps/{seed}-{place}-{floor}.map";

    public static Career? Load() => FileAccess.FileExists(Path) ? Career.Read(FileAccess.GetFileAsString(Path)) : null;

    public static void Save(Career c)
    {
        using FileAccess? f = FileAccess.Open(Path, FileAccess.ModeFlags.Write);
        if (f is null) GD.PushWarning($"career not saved: {FileAccess.GetOpenError()}");
        else f.StoreString(c.Write());
    }
}

/// <summary>What was chosen in the depot for one run.</summary>
public sealed record Job(Contract Contract, PlaySetup Setup, int[] Used);

/// <summary>
/// The depot between runs: work on offer, the units and equipment owned, the shop. Everything it shows comes from the
/// <see cref="Career"/>; every purchase makes a new one, saves it and draws the screen again.
/// </summary>
public partial class Depot : Control
{
    private readonly SoundBank? _sounds;
    private readonly Settlement? _bill;
    private Career _career = new();
    private readonly List<UnitKind> _kinds = new();
    private int _contract;
    /// <summary>Who goes in: places in <see cref="Career.Units"/> and what each takes along.</summary>
    private readonly List<(int Unit, Pack Pack)> _team = new();
    private int _slot;
    private Control? _content;
    private string _said = "";

    public event Action<Job>? Deploy;
    public event Action? Leave;

    /// <param name="bill">What the last run came to (null: just arrived).</param>
    public Depot(Career career, SoundBank? sounds, Settlement? bill = null)
    {
        _career = career;
        _sounds = sounds;
        _bill = bill;
        _kinds.AddRange(UnitKind.All);
        foreach (RobotDesign d in DesignStore.All()) if (DesignBuilder.Build(d).Kind is { } k && !_kinds.Exists(o => o.Name == k.Name)) _kinds.Add(k);
        _team.Add((IndexOfWalker(), PackOf(IndexOfWalker())));
    }

    public Depot() : this(new Career().Christened(), null) { }

    /// <summary>What this unit took along last time.</summary>
    private Pack PackOf(int unit) => KindOf(_career.Units[unit])?.Design is { } d ? (_career.Units[unit].Pack ?? Pack.Empty).For(d) : Pack.Empty;

    private int IndexOfWalker()
    {
        for (int i = 0; i < _career.Units.Count; i++) if (KindOf(_career.Units[i]) is { Walker: true }) return i;
        return 0;
    }

    /// <summary>A unit nobody has chosen yet (-1: none).</summary>
    private int Spare()
    {
        for (int i = 0; i < _career.Units.Count; i++) if (KindOf(_career.Units[i]) is not null && !_team.Exists(t => t.Unit == i)) return i;
        return -1;
    }

    /// <summary>Null: a unit from the workshop whose design is gone.</summary>
    private UnitKind? KindOf(Owned o) => _kinds.Find(k => k.Name == o.Unit);

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        var ground = new Panel { MouseFilter = MouseFilterEnum.Ignore };
        ground.SetAnchorsPreset(LayoutPreset.FullRect);
        ground.AddThemeStyleboxOverride("panel", TerminalStyle.Box(TerminalStyle.Bg));
        AddChild(ground);
        Draw_();
    }

    private void Change(Career? next, string said)
    {
        if (next is null) { _said = "Not enough scrap"; _sounds?.Play("ui_deny"); }
        else
        {
            _career = next;
            _said = said;
            CareerFile.Save(next);
            _sounds?.Play("ui_confirm");
        }
        Draw_();
    }

    private void Pick(Action what)
    {
        what();
        _sounds?.Play("ui_move");
        Draw_();
    }

    private static Label Small(string text, Color? c = null) => TerminalStyle.Text(text, TerminalStyle.Type.Micro, c ?? TerminalStyle.Muted);

    private static VBoxContainer Column(Container into, string legend, float stretch = 1)
    {
        var panel = new TerminalPanel(legend) { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsStretchRatio = stretch };
        into.AddChild(panel);
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 7);
        panel.Content.AddChild(v);
        return v;
    }

    private static HFlowContainer Flow(Container into)
    {
        var f = new HFlowContainer();
        f.AddThemeConstantOverride("h_separation", 4);
        f.AddThemeConstantOverride("v_separation", 4);
        into.AddChild(f);
        return f;
    }

    private RibbonKey Key(Container into, string text, bool on, Action pressed, string? tip = null)
    {
        var k = new RibbonKey(text) { Shown = on ? RibbonKey.State.On : RibbonKey.State.Off, TooltipText = tip ?? "" };
        k.Pressed += pressed;
        into.AddChild(k);
        return k;
    }

    private void Draw_()
    {
        _content?.QueueFree();
        var margin = new MarginContainer();
        margin.SetAnchorsPreset(LayoutPreset.FullRect);
        foreach (string s in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) margin.AddThemeConstantOverride(s, 40);
        AddChild(margin);
        _content = margin;
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 12);
        margin.AddChild(column);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", 26);
        head.AddChild(TerminalStyle.Text("DEPOT", TerminalStyle.Type.Title, TerminalStyle.Acc, glow: true));
        head.AddChild(TerminalStyle.Text($"SCRAP {_career.Scrap:F0}", TerminalStyle.Type.Title, TerminalStyle.Ink, glow: true));
        Label record = Small($"RUNS {_career.Runs}   DONE {_career.Completed}   UNITS LOST {_career.Lost}   DEEPEST LEVEL {_career.Deepest}   EARNED {_career.Earned:F0}");
        record.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        head.AddChild(record);
        column.AddChild(head);
        if (_bill is { } b)
        {
            var lines = new List<string>();
            foreach (var (what, scrap) in b.Lines) lines.Add(scrap > 0 ? $"{what} +{scrap:F0}" : what);
            column.AddChild(TerminalStyle.Text($"> Last run: {string.Join("  ·  ", lines)}  =  {b.Total:F0}", TerminalStyle.Type.Body, b.Result == Sim.Missions.MissionResult.Complete ? TerminalStyle.Acc : TerminalStyle.Bad));
        }

        var three = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        three.AddThemeConstantOverride("separation", 12);
        column.AddChild(three);
        Work(Column(three, "Map", 1.5f));
        Team(Column(three, "Who goes in", 1.1f));
        Shop(Column(three, "Shop", 1.1f));

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 10);
        var go = new MainButton("Deploy ▸");
        go.Pressed += Go;
        actions.AddChild(go);
        RibbonKey back = Key(actions, "main menu", false, () => Leave?.Invoke());
        back.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        Label said = TerminalStyle.Text(_said.Length > 0 ? "> " + _said : "> Enter deploy · click or arrows choose the bunker · Esc main menu", TerminalStyle.Type.Body, TerminalStyle.MutedStrong);
        said.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        actions.AddChild(said);
        column.AddChild(actions);
    }

    /// <summary>The map, and what is known of the bunker chosen on it.</summary>
    private void Work(VBoxContainer v)
    {
        IReadOnlyList<Contract> offers = _career.Offers();
        _contract = Math.Clamp(_contract, 0, offers.Count - 1);
        var map = new RegionMap(_career, offers, _contract) { SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 250) };
        map.Chosen += i => Pick(() => _contract = i);
        var frame = new PanelContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        frame.AddThemeStyleboxOverride("panel", TerminalStyle.Box(TerminalStyle.View, TerminalStyle.Line2));
        frame.AddChild(map);
        v.AddChild(frame);

        Contract c = offers[_contract];
        PlaySetup w = c.Where;
        PlaceState was = _career.StateOf(c.Place.Id);
        void Say(string text, Color colour)
        {
            Label l = TerminalStyle.Text(text, TerminalStyle.Type.Control, colour);
            l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            v.AddChild(l);
        }
        v.AddChild(TerminalStyle.Text($"{c.Site.ToUpperInvariant()} · {(c.Kind == JobKind.Own ? "NO CLIENT" : $"PAYS {c.Pay}")}", TerminalStyle.Type.Title, TerminalStyle.Acc));
        Say($"{c.Place.Planned} level{(c.Place.Planned > 1 ? "s" : "")} on the old plans, {w.Bunker.Size:0} m across, {(c.Place.At - Region.Depot).Length:F0} km from here.", TerminalStyle.MutedStrong);
        Say(Briefing.Task(c), TerminalStyle.Ink);
        if (c.Needs is { } needs && !c.Equipped(Crew())) Say($"That takes {needs}, and nobody in the team has one.", TerminalStyle.Bad);
        Say($"Those who were there spoke of {string.Join(", ", Briefing.Hearsay(c))}.", TerminalStyle.MutedStrong);
        if (was.Runs > 0)
        {
            double plan = 0;
            int relays = 0;
            foreach (FloorState f in was.Floors) { plan += f.Mapped; relays += f.Relays.Count; }
            Say($"You have been there {(was.Runs == 1 ? "once" : was.Runs + " times")}: {plan:F0} m² on the plan, {relays} relay{(relays == 1 ? "" : "s")} still standing.", TerminalStyle.MutedStrong);
        }
        foreach (Wreck k in was.Wrecks)
            if (!k.Foreign) Say($"{k.Unit.Called}, a {k.Unit.Unit.ToLowerInvariant()}, lies on level {k.Floor + 1}. An arm and a strap could bring it home.", TerminalStyle.Bad);
        Say($"Every new square metre pays {Contract.PerSquareMetre:0.#}, on levels that are on no plan {Contract.PerUnknownMetre:0.#}. What stays below stays there.", TerminalStyle.Muted);
    }

    /// <summary>The team as it would go.</summary>
    private List<Crew> Crew()
    {
        var l = new List<Crew>();
        foreach (var (at, pack) in _team) if (KindOf(_career.Units[at]) is { } k) l.Add(new Crew(k, pack));
        return l;
    }

    private void Team(VBoxContainer v)
    {
        v.AddChild(Small("TEAM · ONE RADIO NETWORK, ONE MAP · TAB SWITCHES"));
        HFlowContainer slots = Flow(v);
        for (int i = 0; i < _team.Count; i++)
        {
            int n = i;
            Key(slots, $"{i + 1} {_career.Units[_team[i].Unit].Called}", i == _slot, () => Pick(() => _slot = n));
        }
        int free = Spare();
        if (_team.Count < PlaySetup.MaxTeam && free >= 0) Key(slots, "+ add", false, () => Pick(() => { _team.Add((free, PackOf(free))); _slot = _team.Count - 1; }), "Add a unit to the team");
        if (_team.Count > 1) Key(slots, "remove", false, () => Pick(() => { _team.RemoveAt(_slot); _slot = Math.Min(_slot, _team.Count - 1); }), "Remove this unit from the team");

        v.AddChild(Small("UNIT"));
        HFlowContainer units = Flow(v);
        for (int i = 0; i < _career.Units.Count; i++)
        {
            int n = i;
            Owned o = _career.Units[i];
            if (KindOf(o) is not { } k) continue;
            int taken = _team.FindIndex(t => t.Unit == n);
            RibbonKey key = Key(units, (o.Name is null ? o.Unit : $"{o.Name}, {o.Unit.ToLowerInvariant()}") + (o.Condition < 1 ? $" {o.Condition * 100:F0} %" : ""), taken == _slot, () => { if (taken < 0) Pick(() => _team[_slot] = (n, PackOf(n))); }, k.Note);
            if (taken >= 0 && taken != _slot) key.Modulate = new Color(1, 1, 1, 0.45f); // goes in as somebody else
        }
        Owned mine = _career.Units[_team[_slot].Unit];
        Label past = TerminalStyle.Text($"{mine.Called}: {(mine.Runs == 0 ? "has not been below yet" : mine.Runs == 1 ? "one run" : mine.Runs + " runs")}{(mine.Scars.Count > 0 ? ". " + string.Join(", ", System.Linq.Enumerable.TakeLast(mine.Scars, 3)) : "")}", TerminalStyle.Type.Control, TerminalStyle.MutedStrong);
        past.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        v.AddChild(past);
        v.AddChild(Small("WHAT IT TAKES ALONG · RIGHT CLICK TAKES OFF"));
        UnitKind? unit = KindOf(_career.Units[_team[_slot].Unit]);
        var panel = new PackPanel(_career.Has);
        panel.Changed += p => { _team[_slot] = (_team[_slot].Unit, p); _sounds?.Play("ui_move"); };
        panel.Refused += () => _sounds?.Play("ui_deny");
        panel.Show(unit, _team[_slot].Pack);
        v.AddChild(panel);
        v.AddChild(new Control { CustomMinimumSize = new Vector2(0, 8) });
        for (int i = 0; i < _career.Units.Count; i++)
        {
            int n = i;
            Owned o = _career.Units[i];
            if (KindOf(o) is not { } kind || Career.RepairOf(o, kind) is not (> 0 and var cost)) continue;
            Key(v, $"repair {o.Called} ({o.Condition * 100:F0} %) · {cost}", false, () => Change(_career.Repair(n, kind), $"{o.Called} as new"));
        }
    }

    private void Shop(VBoxContainer v)
    {
        void Item(Container into, string name, int price, string note, Action buy)
        {
            RibbonKey k = Key(into, $"{name} {price}", false, buy, note);
            if (price > _career.Scrap) k.Modulate = new Color(1, 1, 1, 0.45f);
        }
        v.AddChild(Small("UNITS"));
        HFlowContainer units = Flow(v);
        foreach (UnitKind u in _kinds) Item(units, u.Name, Career.PriceOf(u), u.Note, () => Change(_career.Buy(u), $"{u.Name}: {u.Note}"));
        v.AddChild(Small("EQUIPMENT · BOUGHT ONCE, FOR EVERY UNIT"));
        HFlowContainer things = Flow(v);
        bool any = false;
        foreach (PackItem i in PackItem.All)
            if (!_career.Has(i)) { any = true; Item(things, i.Name, i.Price, i.Note, () => Change(_career.Buy(i), $"{i.Name}: {i.Note}")); }
        if (!any) v.AddChild(TerminalStyle.Text("all of it is here", TerminalStyle.Type.Control, TerminalStyle.Muted));
        v.AddChild(Small("IMPROVEMENTS · EVERY UNIT GETS THEM"));
        foreach (Upgrade u in Upgrade.All)
        {
            int step = _career.StepOf(u);
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            v.AddChild(row);
            if (step < u.Prices.Length) Item(row, u.Name, u.Prices[step], u.Note, () => Change(_career.Buy(u), $"{u.Name}: {u.Note}"));
            else Key(row, $"{u.Name} done", true, () => { });
            Label note = TerminalStyle.Text($"{new string('■', step)}{new string('□', u.Prices.Length - step)}  {u.Note}", TerminalStyle.Type.Control, TerminalStyle.MutedStrong);
            note.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(note);
        }
    }

    /// <summary>Goes with what is chosen (smoke runs).</summary>
    public void DeployNow() => Go();

    private void Go()
    {
        Contract c = _career.Offers()[_contract];
        var crew = new List<Crew>();
        var used = new List<int>();
        foreach (var (at, pack) in _team)
        {
            if (KindOf(_career.Units[at]) is not { } k) { _said = "That unit's design is gone from the workshop"; Draw_(); return; }
            crew.Add(new Crew(k, pack) { Condition = _career.Units[at].Condition, Name = _career.Units[at].Name });
            used.Add(at);
        }
        // they remember it for the next time
        var units = new List<Owned>(_career.Units);
        foreach (var (at, pack) in _team) units[at] = units[at] with { Pack = pack };
        CareerFile.Save(_career = _career with { Units = units });
        PlaySetup s = _career.Go(c, crew.ToArray()) with { Kinds = _kinds };
        _sounds?.Play("ui_confirm");
        Deploy?.Invoke(new Job(c, s, used.ToArray()));
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return;
        switch (key.Keycode)
        {
            case Godot.Key.Enter or Godot.Key.KpEnter: Go(); break;
            case Godot.Key.Right or Godot.Key.Down: Pick(() => _contract = (_contract + 1) % _career.Known.Count); break;
            case Godot.Key.Left or Godot.Key.Up: Pick(() => _contract = (_contract + _career.Known.Count - 1) % _career.Known.Count); break;
            case Godot.Key.Escape: Leave?.Invoke(); break;
            default: return;
        }
        GetViewport()?.SetInputAsHandled();
    }
}
