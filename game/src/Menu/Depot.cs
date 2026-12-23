using System;
using System.Collections.Generic;
using Godot;
using Saltopto.Game.Audio;
using Saltopto.Game.Editor;
using Saltopto.Game.Terminal;
using Saltopto.Sim.Design;
using Saltopto.Sim.Play;

namespace Saltopto.Game.Menu;

/// <summary>The career's file in the game's user folder.</summary>
public static class CareerFile
{
    /// <summary>Changed with <c>--career=file</c> on the command line.</summary>
    public static string Path { get; set; } = "user://career.json";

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
/// The depot between runs: work on offer, the units and kits owned, the shop. Everything it shows comes from the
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
    private readonly List<(int Unit, Kit Kit)> _team = new();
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
        // the best kit there is, to begin with
        Kit best = Kit.Bare;
        foreach (Kit k in Kit.All) if (_career.Has(k)) best = k;
        _team.Add((IndexOfWalker(), best));
    }

    public Depot() : this(new Career(), null) { }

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
        Work(Column(three, "Work"));
        Team(Column(three, "Who goes in", 1.1f));
        Shop(Column(three, "Shop", 1.2f));

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 10);
        var go = new MainButton("Deploy ▸");
        go.Pressed += Go;
        actions.AddChild(go);
        RibbonKey back = Key(actions, "main menu", false, () => Leave?.Invoke());
        back.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        Label said = TerminalStyle.Text(_said.Length > 0 ? "> " + _said : "> Enter deploy · 1-3 contract · Esc main menu", TerminalStyle.Type.Body, TerminalStyle.MutedStrong);
        said.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        actions.AddChild(said);
        column.AddChild(actions);
    }

    private void Work(VBoxContainer v)
    {
        IReadOnlyList<Contract> offers = _career.Offers();
        for (int i = 0; i < offers.Count; i++)
        {
            int n = i;
            Contract c = offers[i];
            PlaySetup w = c.Where;
            Key(v, $"{i + 1} · {c.Site} · pays {c.Pay}", _contract == i, () => Pick(() => _contract = n)).SizeFlagsHorizontal = SizeFlags.Fill;
            var about = TerminalStyle.Text($"{c.Client}. {w.Floors} level{(w.Floors > 1 ? "s" : "")}, {w.Size.Rooms}×{w.Size.Rooms} rooms, {w.Hazards.Name.ToLowerInvariant()} traps, {w.Debris.Name.ToLowerInvariant()} debris. " +
                                           $"What lives there: {w.Difficulty.Name.ToLowerInvariant()}.", TerminalStyle.Type.Control, _contract == i ? TerminalStyle.Ink : TerminalStyle.MutedStrong);
            about.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            v.AddChild(about);
            v.AddChild(new Control { CustomMinimumSize = new Vector2(0, 8) });
        }
        Label rules = TerminalStyle.Text("The target is a cabinet on the lowest level: sweep it and map 40 m² there. Then bring a unit back to the way in and pull it out (U). Finds are paid when they are handed over there. " +
                                         $"Every square metre mapped pays {Contract.PerSquareMetre:0.#}. A unit left below is gone.", TerminalStyle.Type.Control, TerminalStyle.Muted);
        rules.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        v.AddChild(rules);
    }

    private void Team(VBoxContainer v)
    {
        v.AddChild(Small("TEAM · ONE RADIO NETWORK, ONE MAP · TAB SWITCHES"));
        HFlowContainer slots = Flow(v);
        for (int i = 0; i < _team.Count; i++)
        {
            int n = i;
            Key(slots, $"{i + 1} {_career.Units[_team[i].Unit].Unit}", i == _slot, () => Pick(() => _slot = n));
        }
        int free = Spare();
        if (_team.Count < PlaySetup.MaxTeam && free >= 0) Key(slots, "+ add", false, () => Pick(() => { _team.Add((free, Kit.Bare)); _slot = _team.Count - 1; }), "Add a unit to the team");
        if (_team.Count > 1) Key(slots, "remove", false, () => Pick(() => { _team.RemoveAt(_slot); _slot = Math.Min(_slot, _team.Count - 1); }), "Remove this unit from the team");

        v.AddChild(Small("UNIT"));
        HFlowContainer units = Flow(v);
        for (int i = 0; i < _career.Units.Count; i++)
        {
            int n = i;
            Owned o = _career.Units[i];
            if (KindOf(o) is not { } k) continue;
            int taken = _team.FindIndex(t => t.Unit == n);
            RibbonKey key = Key(units, o.Condition < 1 ? $"{o.Unit} {o.Condition * 100:F0} %" : o.Unit, taken == _slot, () => { if (taken < 0) Pick(() => _team[_slot] = (n, _team[_slot].Kit)); }, k.Note);
            if (taken >= 0 && taken != _slot) key.Modulate = new Color(1, 1, 1, 0.45f); // goes in as somebody else
        }
        v.AddChild(Small("ITS KIT"));
        UnitKind? unit = KindOf(_career.Units[_team[_slot].Unit]);
        Kit chosen = _team[_slot].Kit;
        if (unit is not { Walker: true, AsBuilt: false }) v.AddChild(TerminalStyle.Text(unit is null ? "-" : unit.AsBuilt ? "goes in as built" : "no mounts", TerminalStyle.Type.Control, TerminalStyle.Muted));
        else
        {
            HFlowContainer f = Flow(v);
            foreach (Kit k in Kit.All) if (_career.Has(k)) Key(f, k.Name, chosen == k, () => Pick(() => _team[_slot] = (_team[_slot].Unit, k)), k.Note);
            Label note = TerminalStyle.Text(MainMenu.KitText(unit, _career.Improve(chosen.Fit(unit.Design!)), chosen), TerminalStyle.Type.Control, TerminalStyle.MutedStrong);
            note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            v.AddChild(note);
        }
        v.AddChild(new Control { CustomMinimumSize = new Vector2(0, 8) });
        for (int i = 0; i < _career.Units.Count; i++)
        {
            int n = i;
            Owned o = _career.Units[i];
            if (KindOf(o) is not { } kind || Career.RepairOf(o, kind) is not (> 0 and var cost)) continue;
            Key(v, $"repair {o.Unit} ({o.Condition * 100:F0} %) · {cost}", false, () => Change(_career.Repair(n, kind), $"{o.Unit} as new"));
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
        v.AddChild(Small("KITS · BOUGHT ONCE, FOR EVERY UNIT"));
        HFlowContainer kits = Flow(v);
        bool any = false;
        foreach (Kit k in Kit.All)
            if (!_career.Has(k)) { any = true; Item(kits, k.Name, k.Price, k.Note, () => Change(_career.Buy(k), $"{k.Name}: {k.Note}")); }
        if (!any) v.AddChild(TerminalStyle.Text("all of them are here", TerminalStyle.Type.Control, TerminalStyle.Muted));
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
        foreach (var (at, kit) in _team)
        {
            if (KindOf(_career.Units[at]) is not { } k) { _said = "That unit's design is gone from the workshop"; Draw_(); return; }
            crew.Add(new Crew(k, kit) { Condition = _career.Units[at].Condition });
            used.Add(at);
        }
        PlaySetup s = _career.Go(c, crew.ToArray());
        _sounds?.Play("ui_confirm");
        Deploy?.Invoke(new Job(c, s, used.ToArray()));
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return;
        switch (key.Keycode)
        {
            case Godot.Key.Enter or Godot.Key.KpEnter: Go(); break;
            case Godot.Key.Key1 or Godot.Key.Key2 or Godot.Key.Key3: Pick(() => _contract = (int)(key.Keycode - Godot.Key.Key1)); break;
            case Godot.Key.Escape: Leave?.Invoke(); break;
            default: return;
        }
        GetViewport()?.SetInputAsHandled();
    }
}
