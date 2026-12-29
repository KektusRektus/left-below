using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using LeftBelow.Game.Audio;
using LeftBelow.Game.Editor;
using LeftBelow.Game.Terminal;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Play;

namespace LeftBelow.Game.Menu;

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

    /// <summary>A career nobody has played yet.</summary>
    public static Career Fresh() => new Career { Seed = (int)(GD.Randi() % 100000) }.Christened();

    /// <summary>The career being played is erased with its maps; a new one takes its place.</summary>
    public static void StartOver()
    {
        if (Load() is { } old) foreach (string f in Maps(old.Seed)) DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(Folder.PathJoin(f)));
        Save(Fresh());
    }

    private const string Part = "career.json", MapPart = "maps/";

    /// <summary>The career and its maps as parts of a save.</summary>
    public static void Collect(Career c, Dictionary<string, byte[]> parts)
    {
        parts[Part] = c.Write().ToUtf8Buffer();
        foreach (string f in Maps(c.Seed)) parts[MapPart + f] = FileAccess.GetFileAsBytes(Folder.PathJoin(f));
    }

    /// <summary>The career in a save. Null: none, or none that can be read.</summary>
    public static Career? In(IReadOnlyDictionary<string, byte[]> parts) => parts.TryGetValue(Part, out byte[]? text) ? Career.Read(text.GetStringFromUtf8()) : null;

    /// <summary>The career of a save takes the place of the one being played, with the maps as they were then.</summary>
    public static void Restore(Career c, IReadOnlyDictionary<string, byte[]> parts)
    {
        Save(c);
        // maps of this career made since would show what it has not seen
        foreach (string f in Maps(c.Seed)) if (!parts.ContainsKey(MapPart + f)) DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(Folder.PathJoin(f)));
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(Folder));
        foreach (var (name, bytes) in parts)
        {
            if (!name.StartsWith(MapPart) || !Ours(name[MapPart.Length..], c.Seed)) continue;
            using FileAccess? to = FileAccess.Open(Folder.PathJoin(name[MapPart.Length..]), FileAccess.ModeFlags.Write);
            if (to is null) GD.PushWarning($"map not restored: {FileAccess.GetOpenError()}");
            else to.StoreBuffer(bytes);
        }
    }

    private static string Folder => Path.GetBaseName() + "_maps";

    /// <summary>A map file of the career with this seed, and nothing but a file name.</summary>
    private static bool Ours(string file, int seed) => file.StartsWith($"{seed}-") && file.EndsWith(".map") && file.IndexOfAny(new[] { '/', '\\', ':' }) < 0;

    private static List<string> Maps(int seed)
    {
        var l = new List<string>();
        using DirAccess? dir = DirAccess.Open(Folder);
        if (dir is not null) foreach (string f in dir.GetFiles()) if (Ours(f, seed)) l.Add(f);
        return l;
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
    private readonly List<Member> _team = new();
    /// <param name="On">It goes in on the back of this one (its place in <see cref="Career.Units"/>), which stands before it in the team.</param>
    private readonly record struct Member(int Unit, Pack Pack, int? On = null);
    private int _slot;
    private Control? _content;
    private string _said = "";

    public event Action<Job>? Deploy;
    public event Action? Leave, OpenSaves;
    /// <summary>The career as it is on the screen.</summary>
    public Career Career => _career;

    /// <param name="bill">What the last run came to (null: just arrived).</param>
    public Depot(Career career, SoundBank? sounds, Settlement? bill = null)
    {
        _career = career;
        _sounds = sounds;
        _bill = bill;
        _kinds.AddRange(DesignStore.Kinds());
        _team.Add(new(IndexOfWalker(), PackOf(IndexOfWalker())));
        // whoever has never been below begins with the course
        if (career is { Runs: 0, Trained: false }) _contract = Work().Count - 1;
    }

    public Depot() : this(new Career().Christened(), null) { }

    /// <summary>What this unit took along last time.</summary>
    private Pack PackOf(int unit) => KindOf(_career.Units[unit]) is { AsBuilt: false } k ? (_career.Units[unit].Pack ?? Pack.Empty).For(k.RackOf(true) with { Basket = _career.Basket }) : Pack.Empty;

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
        if (_bill?.Mail is not null) Read(); // (the newest is shown first)
    }

    private void Change(Career? next, string said, string denied = "Insufficient scrap")
    {
        if (next is null) { _said = denied; _sounds?.Play("ui_deny"); }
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
        _said = "";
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
        if (_tree)
        {
            Tree(three);
            var under = new HBoxContainer();
            under.AddThemeConstantOverride("separation", 10);
            var home = new MainButton("◂ Depot");
            home.Pressed += () => Pick(() => _tree = false);
            under.AddChild(home);
            Label keys = TerminalStyle.Text(_said.Length > 0 ? "> " + _said : "> HOVER explains · ARROWS select · ENTER unlock · ESC depot", TerminalStyle.Type.Body, TerminalStyle.MutedStrong);
            keys.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            under.AddChild(keys);
            column.AddChild(under);
            return;
        }
        if (_store)
        {
            var shelves = new StoreScreen(_career, Taken());
            shelves.Asked += (s, n) => Change(n > 0 ? _career.Buy(s, n) : _career.Sell(s, -n), n > 0 ? $"{s.Name}: {n} delivered" : $"{s.Name}: {-n} sold", s.Offered(_career) || n < 0 ? n > 0 ? "Insufficient scrap" : "None in stores" : "Tech tree first");
            three.AddChild(shelves);
            var under = new HBoxContainer();
            under.AddThemeConstantOverride("separation", 10);
            var home = new MainButton("◂ Depot");
            home.Pressed += () => Pick(() => _store = false);
            under.AddChild(home);
            Missing(under);
            Label keys = TerminalStyle.Text(_said.Length > 0 ? "> " + _said : "> Bought by the piece. Whatever comes back goes on the shelf again · ESC depot", TerminalStyle.Type.Body, TerminalStyle.MutedStrong);
            keys.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            under.AddChild(keys);
            column.AddChild(under);
            return;
        }
        Work(Column(three, "Map", 1.5f));
        bool course = Work()[Math.Clamp(_contract, 0, Work().Count - 1)].Kind == JobKind.Training;
        if (course) Lent(Column(three, "Training", 1.1f));
        else Team(Column(three, "Team", 1.1f));
        if (!course || _career.Trained || _career.Runs > 0) Shop(Column(three, "Shop", 1.1f));

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 10);
        var go = new MainButton(course ? "Start training ▸" : "Deploy ▸");
        go.Pressed += Go;
        actions.AddChild(go);
        RibbonKey back = Key(actions, "main menu", false, () => Leave?.Invoke());
        back.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        if (_career.Notes.Count > 0) Key(actions, "notes", false, Read, $"Notes read: {_career.Notes.Count}").SizeFlagsVertical = SizeFlags.ShrinkCenter;
        Key(actions, "handbook", false, Learn, "How things work together, and how to get the most out of them").SizeFlagsVertical = SizeFlags.ShrinkCenter;
        if (!course) Key(actions, "stores", false, () => Pick(() => _store = true), "Modules, ammunition, batteries: buy, sell").SizeFlagsVertical = SizeFlags.ShrinkCenter;
        Key(actions, "saves", false, () => OpenSaves?.Invoke(), "Save, load").SizeFlagsVertical = SizeFlags.ShrinkCenter;
        Label said = TerminalStyle.Text(_said.Length > 0 ? "> " + _said : "> ENTER deploy · ARROWS site · T tech tree · I stores · H handbook · S saves · ESC menu", TerminalStyle.Type.Body, TerminalStyle.MutedStrong);
        said.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        actions.AddChild(said);
        column.AddChild(actions);
    }

    private void Learn() => AddChild(new NoteReader { Name = "Handbook", Book = Handbook.All, Sounds = _sounds });
    private void Read() => AddChild(new NoteReader { Name = "Notes", Read = _career.Notes, Career = _career, Sounds = _sounds });

    /// <summary>All there is to do: the bunkers on the map, and the training ground.</summary>
    private List<Contract> Work() => new(_career.Offers()) { _career.Course() };

    /// <summary>What the course is and what it is done with, for whoever has never seen any of this.</summary>
    private void Lent(VBoxContainer v)
    {
        void Say(string text, Color colour)
        {
            Label l = TerminalStyle.Text(text, TerminalStyle.Type.Body, colour);
            l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            v.AddChild(l);
        }
        v.AddChild(TerminalStyle.Text("T-01 TRAINER · ON LOAN", TerminalStyle.Type.Title, TerminalStyle.Acc));
        Say("Tracked drone of the depot, with a camera. It does not fall over. Your own units stay here.", TerminalStyle.Ink);
        Say("The instructor says what to do, one step after another: the mouse, driving, the map, the signal, the way back. About ten minutes. Nothing can be lost.", TerminalStyle.Ink);
        if (!_career.Trained) Say("After that: choose a site on the map, equip your unit, deploy.", TerminalStyle.MutedStrong);
    }

    /// <summary>The map, and what is known of the bunker chosen on it.</summary>
    private void Work(VBoxContainer v)
    {
        IReadOnlyList<Contract> offers = Work();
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
        v.AddChild(TerminalStyle.Text($"{c.Site.ToUpperInvariant()} · {(c.Kind == JobKind.Own ? "NO CLIENT" : c.Pay == 0 ? "NO PAY" : $"PAYS {c.Pay}")}", TerminalStyle.Type.Title, TerminalStyle.Acc));
        if (c.Kind == JobKind.Training)
        {
            Say(Briefing.Task(c), TerminalStyle.Ink);
            Say(_career.Trained ? "Completed. May be repeated, unpaid." : "Recommended first. Paid once.", _career.Trained ? TerminalStyle.Muted : TerminalStyle.WsEdit);
            return;
        }
        Say("Post of the Line. Garrison on record: 57", TerminalStyle.MutedStrong); // (the same one at every post, see story/notes/6-operator.md)
        Say($"{c.Place.Planned} level{(c.Place.Planned > 1 ? "s" : "")} on record · {w.Bunker.Size:0} m wide · {(c.Place.At - Region.Depot).Length:F0} km", TerminalStyle.MutedStrong);
        Say(Briefing.Task(c), TerminalStyle.Ink);
        if (c.Needs is { } needs && !c.Equipped(Crew())) Say($"Requires {needs}. Not in team.", TerminalStyle.Bad);
        Say($"Prior reports: {string.Join(". ", Briefing.Hearsay(c))}.", TerminalStyle.MutedStrong);
        if (w.Archive is { } drawings && TechTree.Find(drawings) is { } tech) Say($"Archive on record. Plans: {tech.Name}. Scan the cabinet.", TerminalStyle.WsEdit);
        if (was.Runs > 0)
        {
            double plan = 0;
            int relays = 0;
            foreach (FloorState f in was.Floors) { plan += f.Mapped; relays += f.Relays.Count; }
            Say($"Visits {was.Runs} · mapped {plan:F0} m² · relays in place {relays}", TerminalStyle.MutedStrong);
        }
        foreach (Wreck k in was.Wrecks)
            if (!k.Foreign) Say($"{k.Unit.Called} ({k.Unit.Unit.ToLowerInvariant()}) down on level {k.Floor + 1}. Recoverable with arm.", TerminalStyle.Bad);
        Say($"Mapping {Contract.PerSquareMetre:0.#}/m², uncharted {Contract.PerUnknownMetre:0.#}/m²", TerminalStyle.Muted);
    }

    /// <summary>The team as it would go.</summary>
    private List<Crew> Crew()
    {
        var l = new List<Crew>();
        foreach (var (at, pack, _) in _team) if (KindOf(_career.Units[at]) is { } k) l.Add(new Crew(k, pack) { Tune = _career.Units[at].Tune ?? Tune.None });
        return l;
    }

    private void Team(VBoxContainer v)
    {
        int riding = _team.Count - Walking;
        v.AddChild(Small((_career.Slots > 1 ? $"TEAM · {Walking} OF {_career.Slots}" : "TEAM · 1 UNIT, MORE IN TECH TREE") + (riding > 0 ? $" · {riding} on board".ToUpperInvariant() : "")));
        HFlowContainer slots = Flow(v);
        for (int i = 0; i < _team.Count; i++)
        {
            int n = i;
            Key(slots, $"{i + 1} {_career.Units[_team[i].Unit].Called}{(_team[i].On is int on ? $" · on {_team.FindIndex(t => t.Unit == on) + 1}" : "")}", i == _slot, () => Pick(() => _slot = n));
        }
        int free = Spare();
        if (Walking < _career.Slots && _team.Count < PlaySetup.MaxTeam && free >= 0) Key(slots, "+ add", false, () => Pick(() => { _team.Add(new(free, PackOf(free))); _slot = _team.Count - 1; }), "Add unit");
        if (_team.Count > 1) Key(slots, "remove", false, () => Pick(() => { _team.RemoveAt(_slot); Settle(); _slot = Math.Min(_slot, _team.Count - 1); }), "Remove unit");

        v.AddChild(Small("UNIT"));
        HFlowContainer units = Flow(v);
        for (int i = 0; i < _career.Units.Count; i++)
        {
            int n = i;
            Owned o = _career.Units[i];
            if (KindOf(o) is not { } k) continue;
            int taken = _team.FindIndex(t => t.Unit == n);
            RibbonKey key = Key(units, (o.Name is null ? o.Unit : $"{o.Name}, {o.Unit.ToLowerInvariant()}") + (o.Condition < 1 ? $" {o.Condition * 100:F0} %" : ""), taken == _slot, () => { if (taken < 0) Swap(n, k); }, About(k));
            if (taken >= 0 && taken != _slot) key.Modulate = new Color(1, 1, 1, 0.45f); // goes in as somebody else
        }
        Owned mine = _career.Units[_team[_slot].Unit];
        Label past = TerminalStyle.Text($"{mine.Called}: {(mine.Runs == 0 ? "has not been below yet" : mine.Runs == 1 ? "one run" : mine.Runs + " runs")}{(mine.Scars.Count > 0 ? ". " + string.Join(", ", System.Linq.Enumerable.TakeLast(mine.Scars, 3)) : "")}", TerminalStyle.Type.Control, TerminalStyle.MutedStrong);
        past.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        v.AddChild(past);
        UnitKind? unit = KindOf(_career.Units[_team[_slot].Unit]);
        if (_team[_slot].On is int under) Wrap(v, $"Rides on {_career.Units[under].Called}. Release below: O", TerminalStyle.WsEdit);
        if (unit is { Berths: > 0 }) Berths(v, _team[_slot].Unit, unit);
        if (unit is not null) Tunings(v, _team[_slot].Unit, unit);
        v.AddChild(Small("LOADOUT · RMB REMOVES · HOVER EXPLAINS"));
        // what the others take is not there for this one
        Stock shelf = _career.Stock;
        for (int i = 0; i < _team.Count; i++) if (i != _slot && KindOf(_career.Units[_team[i].Unit]) is { } other) shelf = shelf.And(Stock.Needs(other, _team[i].Pack, out _), -1);
        var panel = new PackPanel(_career.Has, bare: true, basket: _career.Basket, free: i => Supply.Of(i) is var (what, count) ? shelf.Count(what) / count : null);
        var buy = new HFlowContainer();
        buy.AddThemeConstantOverride("h_separation", 8);
        panel.Changed += p => { _team[_slot] = _team[_slot] with { Pack = p }; _sounds?.Play("ui_move"); Missing(buy); };
        panel.Refused += () => _sounds?.Play("ui_deny");
        panel.Show(unit, _team[_slot].Pack);
        v.AddChild(panel);
        v.AddChild(buy);
        Missing(buy);
    }

    private IEnumerable<(UnitKind Unit, Pack Pack)> Loads() => _team.Where(m => KindOf(_career.Units[m.Unit]) is not null).Select(m => (KindOf(_career.Units[m.Unit])!, m.Pack));

    /// <summary>What the team would take off the shelves, with what its weapons are loaded with.</summary>
    private SortedDictionary<string, int> Taken()
    {
        Stock s = Stock.Empty;
        foreach (var (unit, pack) in Loads()) s = s.And(Stock.Needs(unit, pack, out var rounds)).And(rounds);
        return s.Items;
    }

    /// <summary>What the team still has to have bought for it, and the key that does.</summary>
    private void Missing(Container into)
    {
        foreach (Node n in into.GetChildren()) if (n is Control { Name: var name } && ((string)name).StartsWith("Missing")) { into.RemoveChild(n); n.QueueFree(); }
        SortedDictionary<string, int> lacks = _career.Short(Loads(), out var rounds);
        if (lacks.Count + rounds.Count == 0) return;
        Stock all = Stock.Empty.And(lacks).And(rounds);
        int cost = Career.CostOf(all.Items);
        var what = new List<string>();
        foreach (Supply s in Supply.All) if (all.Count(s) is > 0 and var n) what.Add($"{n}× {s.Name}");
        RibbonKey k = Key(into, $"buy missing · {cost}", false, () => Change(_career.Buy(all.Items), "Missing items delivered"), string.Join(", ", what));
        k.Name = "MissingBuy";
        if (cost > _career.Scrap) k.Modulate = new Color(1, 1, 1, 0.45f);
        Label l = TerminalStyle.Text(lacks.Count > 0 ? "Not in stores: " + string.Join(", ", what) : "Goes in with less ammunition: " + string.Join(", ", what), TerminalStyle.Type.Control, lacks.Count > 0 ? TerminalStyle.Bad : TerminalStyle.MutedStrong);
        l.Name = "MissingWhat";
        l.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        into.AddChild(l);
    }

    /// <summary>Those who take a place of the team; whoever rides does not.</summary>
    private int Walking => _team.Count(m => m.On is null);

    /// <summary>Another unit in the chosen place. What rode on the old one rides on the new one, if it has room.</summary>
    private void Swap(int unit, UnitKind kind)
    {
        Member old = _team[_slot];
        if (old.On is not null && !kind.Rides && Walking >= _career.Slots) { Deny("No free place in team"); return; }
        Pick(() =>
        {
            _team[_slot] = new(unit, PackOf(unit), kind.Rides ? old.On : null);
            for (int i = 0; i < _team.Count; i++) if (_team[i].On == old.Unit) _team[i] = _team[i] with { On = unit };
            Settle();
        });
    }

    private void Deny(string why)
    {
        _said = why;
        _sounds?.Play("ui_deny");
        Draw_();
    }

    /// <summary>Whoever has no carrier any more goes by itself, or stays in the depot when the team has no place for it.</summary>
    private void Settle()
    {
        var room = new Dictionary<int, int>();
        foreach (Member m in _team) room[m.Unit] = m.On is null ? KindOf(_career.Units[m.Unit])?.Berths ?? 0 : 0;
        for (int i = 0; i < _team.Count; i++)
        {
            if (_team[i].On is not int on) continue;
            if (room.TryGetValue(on, out int left) && left > 0) { room[on] = left - 1; continue; }
            if (Walking < _career.Slots) _team[i] = _team[i] with { On = null };
            else _team.RemoveAt(i--);
        }
    }

    /// <summary>The small units of the depot: which of them this one takes in on its back.</summary>
    private void Berths(VBoxContainer v, int carrier, UnitKind kind)
    {
        int aboard = _team.Count(m => m.On == carrier);
        v.AddChild(Small($"BERTHS · {aboard} OF {kind.Berths}"));
        HFlowContainer? row = null;
        for (int i = 0; i < _career.Units.Count; i++)
        {
            if (KindOf(_career.Units[i]) is not { Rides: true }) continue;
            int n = i, at = _team.FindIndex(m => m.Unit == n);
            Owned o = _career.Units[i];
            bool on = at >= 0 && _team[at].On == carrier;
            RibbonKey key = Key(row ??= Flow(v), o.Name is null ? o.Unit : $"{o.Name}, {o.Unit.ToLowerInvariant()}", on, () =>
            {
                if (!on && aboard >= kind.Berths) { Deny("Berths full"); return; }
                if (at < 0 && _team.Count >= PlaySetup.MaxTeam) { Deny($"Team full. Max {PlaySetup.MaxTeam} units"); return; }
                Pick(() =>
                {
                    Member m = at < 0 ? new(n, PackOf(n)) : _team[at];
                    if (at >= 0) _team.RemoveAt(at);
                    if (!on) _team.Add(m with { On = carrier }); // (behind its carrier)
                    _slot = _team.FindIndex(t => t.Unit == carrier);
                });
            }, "Goes in on this unit's back. Needs no place in the team");
            if (!on && aboard >= kind.Berths) key.Modulate = new Color(1, 1, 1, 0.45f);
        }
        if (row is null) Wrap(v, "No small unit in depot. Fits: hopper, scout", TerminalStyle.Muted);
    }

    /// <summary>Work on this one machine: what is done, and what the next step costs.</summary>
    private void Tunings(VBoxContainer v, int unit, UnitKind kind)
    {
        Tune tune = _career.Units[unit].Tune ?? Tune.None;
        bool any = false;
        HFlowContainer? row = null;
        foreach (Tuning t in Tuning.All)
        {
            int step = tune.StepOf(t);
            if (step == 0 && _career.StepOf(t) == 0) continue; // (nothing of it in the tree yet)
            if (!any) { v.AddChild(Small($"TUNING · {_career.Units[unit].Called.ToUpperInvariant()} ONLY")); row = Flow(v); }
            any = true;
            string bars = new string('■', step) + new string('□', Tuning.Steps - step);
            int? cost = _career.CostOf(unit, kind, t);
            Tuning what = t;
            RibbonKey k = Key(row!, cost is { } scrap ? $"{t.Name} {bars} {scrap}" : $"{t.Name} {bars}", false,
                () => { if (cost is null) _sounds?.Play("ui_deny"); else Change(_career.Fit(unit, kind, what), $"{_career.Units[unit].Called}: {what.Name} {step + 1}"); },
                Tip.Of(t.Name, t.Id, $"{t.Note}{(cost is null && step < Tuning.Steps ? "\nNext step: tech tree" : "")}"));
            if (cost is null || cost > _career.Scrap) k.Modulate = new Color(1, 1, 1, 0.45f);
        }
        if (!any) Wrap(v, "Tuning of single machines: tech tree", TerminalStyle.Muted);
    }

    private void Shop(VBoxContainer v)
    {
        // what could be unlocked now, and what comes nearest
        v.AddChild(Small("TECH TREE"));
        int now = 0;
        Tech? next = null;
        foreach (Tech t in TechTree.All)
        {
            if (!_career.Open(t)) continue;
            if (t.Price <= _career.Scrap) now++;
            else if (next is null || t.Price < next.Price) next = t;
        }
        var tree = new MainButton("Tech tree ▸") { SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        tree.Pressed += () => Pick(() => _tree = true);
        v.AddChild(tree);
        Wrap(v, now > 0 ? $"{now} within budget" : next is not null ? $"Next: {next.Name}, {next.Price}" : "Nothing open", now > 0 ? TerminalStyle.WsEdit : TerminalStyle.MutedStrong);
        v.AddChild(Small("BUY UNIT"));
        foreach (UnitKind u in _kinds)
        {
            IReadOnlyList<Tech> lacks = TechTree.Lacks(u, _career.Has);
            if (lacks.Count > 0 && !u.AsBuilt) continue; // (it is in the tree)
            int price = Career.PriceOf(u);
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            v.AddChild(row);
            RibbonKey k = Key(row, $"{u.Name} {price}", false, () => { if (lacks.Count == 0) Change(_career.Buy(u), $"{u.Name} delivered"); else _sounds?.Play("ui_deny"); }, About(u));
            if (price > _career.Scrap || lacks.Count > 0) k.Modulate = new Color(1, 1, 1, 0.45f);
            if (lacks.Count == 0) continue;
            Label why = TerminalStyle.Text("needs " + string.Join(", ", lacks.Select(t => t.Name)), TerminalStyle.Type.Control, TerminalStyle.Muted);
            why.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            why.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(why);
        }
        bool any = false;
        for (int i = 0; i < _career.Units.Count; i++)
        {
            int n = i;
            Owned o = _career.Units[i];
            if (KindOf(o) is not { } kind || Career.RepairOf(o, kind) is not (> 0 and var cost)) continue;
            if (!any) v.AddChild(Small("REPAIRS"));
            any = true;
            RibbonKey k = Key(v, $"repair {o.Called} ({o.Condition * 100:F0} %) · {cost}", false, () => Change(_career.Repair(n, kind), $"{o.Called} repaired"));
            if (cost > _career.Scrap) k.Modulate = new Color(1, 1, 1, 0.45f);
        }
        bool better = false;
        foreach (Upgrade u in Upgrade.All)
        {
            if (_career.StepOf(u) is not (> 0 and var step)) continue;
            if (!better) v.AddChild(Small("EQUIPMENT OF ALL UNITS"));
            better = true;
            Wrap(v, $"{new string('■', step)}{new string('□', u.Prices.Length - step)}  {u.Name}", TerminalStyle.MutedStrong);
        }
    }

    private static void Wrap(Container v, string text, Color colour)
    {
        Label l = TerminalStyle.Text(text, TerminalStyle.Type.Control, colour);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        v.AddChild(l);
    }

    /// <summary>What a unit is good for, without its equipment.</summary>
    private static string About(UnitKind u) => TechTree.Of(u) is { } t ? Tip.Of(u.Name, Primer.Of(t)) : u.Note;

    // ---------------------------------------------------------------- the tree

    private bool _tree, _store;
    private void Shelves() => Pick(() => _store = true);
    private string _tech = "";
    private TechMap? _map;

    private void Tree(HBoxContainer into)
    {
        if (TechTree.Find(_tech) is not { } t)
        {
            t = TechTree.All[0];
            foreach (Tech x in TechTree.All) if (TechMap.StateOf(_career, x) == TechState.Open) { t = x; break; }
            _tech = t.Id;
        }
        var left = new TerminalPanel("Tech tree") { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 3.2f };
        into.AddChild(left);
        left.Content.AddChild(_map = new TechMap(_career, _tech));
        _map.Chosen += x => Pick(() => _tech = x.Id);
        _map.Wanted += Unlock;
        VBoxContainer v = Column(into, "Selected");
        v.AddChild(TechText.About(_career, t, fresh: false));
        v.AddChild(new Control { CustomMinimumSize = new Vector2(0, 6) });
        TechState s = TechMap.StateOf(_career, t);
        if (s == TechState.Owned) { v.AddChild(TerminalStyle.Text("[x] UNLOCKED", TerminalStyle.Type.Button, TerminalStyle.Acc)); return; }
        var buy = new MainButton($"Unlock · {t.Price}") { SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        if (s != TechState.Open) buy.Modulate = new Color(1, 1, 1, 0.4f);
        buy.Pressed += () => Unlock(t);
        v.AddChild(buy);
    }

    private void Unlock(Tech t)
    {
        _tech = t.Id;
        TechState s = TechMap.StateOf(_career, t);
        if (s == TechState.Owned) return;
        if (s != TechState.Open)
        {
            _said = s switch { TechState.Dear => "Insufficient scrap", TechState.Hidden => "Plans missing", _ when !_career.Practised(t) => "Do it by hand first. See PRACTICE", _ => "Locked. See NEEDS" };
            _sounds?.Play("ui_deny");
            Draw_();
            return;
        }
        Change(_career.Unlock(t), $"{t.Name} unlocked");
        AddChild(new UnlockCard(_career, t) { Name = "Card" });
    }

    /// <summary>Goes with what is chosen (smoke runs).</summary>
    public void DeployNow() => Go();

    private void Go()
    {
        Contract c = Work()[_contract];
        var crew = new List<Crew>();
        var used = new List<int>();
        if (c.Kind == JobKind.Training)
        {
            // (with the depot's own unit)
            _sounds?.Play("ui_confirm");
            Deploy?.Invoke(new Job(c, _career.Go(c) with { Kinds = _kinds }, System.Array.Empty<int>()));
            return;
        }
        foreach (var (at, pack, on) in _team)
        {
            if (KindOf(_career.Units[at]) is not { } k) { _said = "Design file missing"; Draw_(); return; }
            crew.Add(new Crew(k, pack) { Condition = _career.Units[at].Condition, Name = _career.Units[at].Name, Tune = _career.Units[at].Tune ?? Tune.None, On = on is int o ? _team.FindIndex(t => t.Unit == o) : null });
            used.Add(at);
        }
        if (_career.Short(Loads(), out _).Count > 0) { Deny("Not in stores. Buy what is missing or take it off"); return; }
        // they remember it for the next time
        var units = new List<Owned>(_career.Units);
        foreach (var (at, pack, _) in _team) units[at] = units[at] with { Pack = pack };
        CareerFile.Save(_career = _career with { Units = units });
        PlaySetup s = _career.Go(c, crew.ToArray()) with { Kinds = _kinds };
        _sounds?.Play("ui_confirm");
        Deploy?.Invoke(new Job(c, s, used.ToArray()));
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return;
        if (_tree)
        {
            Vector2? way = key.Keycode switch { Godot.Key.Left => Vector2.Left, Godot.Key.Right => Vector2.Right, Godot.Key.Up => Vector2.Up, Godot.Key.Down => Vector2.Down, _ => null };
            if (way is { } w) { if (_map?.Beside(_tech, w) is { } to) Pick(() => _tech = to.Id); }
            else if (key.Keycode is Godot.Key.Enter or Godot.Key.KpEnter) { if (TechTree.Find(_tech) is { } t) Unlock(t); }
            else if (key.Keycode is Godot.Key.Escape or Godot.Key.T) Pick(() => _tree = false);
            else return;
            GetViewport()?.SetInputAsHandled();
            return;
        }
        if (_store)
        {
            if (key.Keycode is not (Godot.Key.Escape or Godot.Key.I)) return;
            Pick(() => _store = false);
            GetViewport()?.SetInputAsHandled();
            return;
        }
        int offers = _career.Known.Count + 1;
        switch (key.Keycode)
        {
            case Godot.Key.T: Pick(() => _tree = true); break;
            case Godot.Key.I: if (Work()[Math.Clamp(_contract, 0, offers - 1)].Kind != JobKind.Training) Pick(() => _store = true); break;
            case Godot.Key.Enter or Godot.Key.KpEnter: Go(); break;
            case Godot.Key.Right or Godot.Key.Down: Pick(() => _contract = (_contract + 1) % offers); break;
            case Godot.Key.Left or Godot.Key.Up: Pick(() => _contract = (_contract + offers - 1) % offers); break;
            case Godot.Key.H: Learn(); break;
            case Godot.Key.S: OpenSaves?.Invoke(); break;
            case Godot.Key.Escape: Leave?.Invoke(); break;
            default: return;
        }
        GetViewport()?.SetInputAsHandled();
    }
}
