using System;
using System.Collections.Generic;
using Godot;
using LeftBelow.Game.Audio;
using LeftBelow.Game.Editor;
using LeftBelow.Game.Lang;
using LeftBelow.Game.Terminal;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Play;

namespace LeftBelow.Game.Menu;

/// <summary>
/// The main menu in the Cassette Terminal look. For now only Play: three independent settings (difficulty, debris,
/// bunker size) plus the bunker seed, then DEPLOY. Units built in the workshop have a row of their own.
/// Keys: Enter deploys, ←/→ change the seed, W the workshop, S the settings, Esc quits.
/// </summary>
public partial class MainMenu : Control
{
    private readonly SoundBank? _sounds;
    private readonly AudioLevels? _levels;
    private PlaySetup _setup;
    private readonly List<Action> _refresh = new();
    private Label _seed = null!, _summary = null!;

    /// <summary>The operator chose a run.</summary>
    public event Action<PlaySetup>? Deploy;
    /// <summary>To the robot editor.</summary>
    public event Action? OpenEditor, OpenDepot, OpenSaves, OpenLab;

    public MainMenu() : this(PlaySetup.Default(), null, null) { }

    public MainMenu(PlaySetup setup, SoundBank? sounds, AudioLevels? levels)
    {
        _setup = setup;
        _sounds = sounds;
        _levels = levels;
    }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect); // the parent is a plain Node: fill the window
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        var ground = new Panel { MouseFilter = MouseFilterEnum.Ignore };
        ground.SetAnchorsPreset(LayoutPreset.FullRect);
        ground.AddThemeStyleboxOverride("panel", TerminalStyle.Box(TerminalStyle.Bg));
        AddChild(ground);

        var center = new CenterContainer();
        center.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(center);
        var column = new VBoxContainer { CustomMinimumSize = new Vector2(1240, 0) };
        column.AddThemeConstantOverride("separation", 14);
        center.AddChild(column);

        var title = new HBoxContainer();
        title.AddChild(TerminalStyle.Text("LEFT BELOW ", TerminalStyle.Type.Title, TerminalStyle.Ink, glow: true));
        title.AddChild(TerminalStyle.Text("FT-2", TerminalStyle.Type.Title, TerminalStyle.Acc, glow: true));
        column.AddChild(title);
        column.AddChild(TerminalStyle.Text("FIELD TERMINAL · OPERATOR CONSOLE · SELECT OPERATION", TerminalStyle.Type.Micro, TerminalStyle.Muted));

        var both = new HBoxContainer();
        both.AddThemeConstantOverride("separation", 14);
        column.AddChild(both);
        VBoxContainer Side(string legend)
        {
            var panel = new TerminalPanel(legend) { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            both.AddChild(panel);
            var v = new VBoxContainer();
            v.AddThemeConstantOverride("separation", 10);
            panel.Content.AddChild(v);
            return v;
        }
        VBoxContainer team = Side("Quick run · team"), rows = Side("Quick run · site");

        Slots(team);
        Choice(team, "Unit", UnitKind.All, u => u.Name, () => Chosen.Unit, u => Change(Chosen with { Unit = u }), wrap: true, tip: u => TechTree.Of(u) is { } t ? Tip.Of(u.Name, Primer.Of(t)) : u.Note);
        Built(team);
        Berths(team);
        team.AddChild(TerminalStyle.Text("LOADOUT · LMB ADD, RMB REMOVE · HOVER EXPLAINS", TerminalStyle.Type.Micro, TerminalStyle.Muted));
        var pack = new PackPanel(_ => true);
        pack.Changed += p => { Change(Chosen with { Pack = p }); _sounds?.Play("ui_move"); Refresh(); };
        pack.Refused += () => _sounds?.Play("ui_deny");
        team.AddChild(pack);
        _refresh.Add(() => pack.Show(Chosen.Unit, Chosen.Pack));

        Choice(rows, "Levels", Depth.All, d => d.Name, () => System.Array.Find(Depth.All, d => d.Floors == _setup.Floors) ?? Depth.All[0],
            d => _setup = _setup with { Floors = d.Floors, Return = _setup.Return || d.Floors > 1 });
        Choice(rows, "Ends", Ending.All, e => e.Name, () => Ending.All[_setup.Return ? 1 : 0], e => _setup = _setup with { Return = e.Return });
        Choice(rows, "Difficulty", Difficulty.All, d => d.Name, () => _setup.Difficulty, d => _setup = _setup with { Difficulty = d });
        Choice(rows, "Hostiles", Fauna.All, f => f.Name, () => _setup.Fauna, f => _setup = _setup with { Fauna = f });
        Choice(rows, "Debris", DebrisLevel.All, d => d == DebrisLevel.Heavy ? "Dense" : d.Name, // ("Heavy" is a machine)
            () => _setup.Debris, d => _setup = _setup with { Debris = d });
        Choice(rows, "Rebar pits", PitLevel.All, p => p.Name, () => _setup.Pits, p => _setup = _setup with { Pits = p });
        Choice(rows, "Hazards", HazardLevel.All, h => h.Name, () => _setup.Hazards, h => _setup = _setup with { Hazards = h });
        Choice(rows, "Site size", BunkerSize.All, s => s.Name, () => _setup.Size, s => _setup = _setup with { Size = s });

        rows.AddChild(TerminalStyle.Text("SITE SEED", TerminalStyle.Type.Micro, TerminalStyle.Muted));
        var seedRow = new HBoxContainer();
        seedRow.AddThemeConstantOverride("separation", 4);
        RibbonKey prev = new("◀"), next = new("▶"), random = new("random");
        prev.Pressed += () => Seed(_setup.Seed - 1);
        next.Pressed += () => Seed(_setup.Seed + 1);
        random.Pressed += () => Seed((int)(GD.Randi() % 100000));
        seedRow.AddChild(prev);
        seedRow.AddChild(next);
        seedRow.AddChild(random);
        _seed = TerminalStyle.Text("", TerminalStyle.Type.Control, TerminalStyle.Ink);
        _seed.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        seedRow.AddChild(_seed);
        rows.AddChild(seedRow);

        _summary = TerminalStyle.Text("", TerminalStyle.Type.Body, TerminalStyle.MutedStrong);
        _summary.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(_summary);

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 10);
        var deploy = new MainButton("Deploy ▸");
        deploy.Pressed += DoDeploy;
        actions.AddChild(deploy);
        var editor = new RibbonKey("workshop") { TooltipText = "Unit designer" };
        editor.Pressed += () => OpenEditor?.Invoke();
        var depot = new RibbonKey("depot · career") { TooltipText = "Contracts, salvage, upgrades", SizeFlagsVertical = SizeFlags.ShrinkCenter };
        depot.Pressed += () => OpenDepot?.Invoke();
        actions.AddChild(depot);
        editor.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        actions.AddChild(editor);
        var lab = new RibbonKey("test lab") { TooltipText = "One of everything the arms work on, no hostiles. Try them by hand", SizeFlagsVertical = SizeFlags.ShrinkCenter };
        lab.Pressed += () => OpenLab?.Invoke();
        actions.AddChild(lab);
        var saves = new RibbonKey("load · new career") { TooltipText = "Saved careers and runs. Start over", SizeFlagsVertical = SizeFlags.ShrinkCenter };
        saves.Pressed += () => OpenSaves?.Invoke();
        actions.AddChild(saves);
        actions.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var settings = new RibbonKey("settings") { TooltipText = "Volumes, language", SizeFlagsVertical = SizeFlags.ShrinkCenter };
        settings.Pressed += OpenSettings;
        actions.AddChild(settings);
        actions.AddChild(LanguageKeys.Other());
        var quit = new RibbonKey("quit");
        quit.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        quit.Pressed += () => GetTree().Quit();
        actions.AddChild(quit);
        column.AddChild(actions);

        column.AddChild(TerminalStyle.Text("> ENTER deploy · ←/→ seed · C career · L load, new career · W workshop · T test lab · S settings · ESC quit", TerminalStyle.Type.Control, TerminalStyle.Muted));
        Refresh();
    }

    // ---------------------------------------------------------------- the team: up to four, one of them being chosen

    /// <summary>What a unit of a quick run takes along until somebody chooses: without microphones there is no sound.</summary>
    public static readonly Pack Usual = Pack.Of("microphone");

    private int _slot;
    private Crew Chosen => _setup.Team[_slot];

    /// <summary>The chosen place gets this unit and pack, as much of it as the unit carries.</summary>
    private void Change(Crew c)
    {
        if (!c.Unit.AsBuilt) c = c with { Pack = c.Pack.For(c.Unit.RackOf(false)) };
        var l = new List<Crew>(_setup.Team) { [_slot] = c };
        // what a smaller one has no room for stays behind
        for (int i = l.Count - 1; i > _slot; i--) if (l[i].On == _slot && Boarding.Aboard(l, _slot) > c.Unit.Berths) l = new List<Crew>(Boarding.Without(l, i));
        _setup = _setup.With(l);
    }

    /// <summary>One key per place in the team; the lit one is what the rows below are about.</summary>
    private void Slots(VBoxContainer rows)
    {
        rows.AddChild(TerminalStyle.Text("TEAM", TerminalStyle.Type.Micro, TerminalStyle.Muted));
        var row = new HFlowContainer();
        foreach (string s in new[] { "h_separation", "v_separation" }) row.AddThemeConstantOverride(s, 4);
        rows.AddChild(row);
        for (int i = 0; i < PlaySetup.MaxTeam; i++)
        {
            int at = i;
            var key = new RibbonKey("") { CustomMinimumSize = new Vector2(128, 0) };
            key.Pressed += () =>
            {
                if (at >= _setup.Team.Count) _setup = _setup.With(new List<Crew>(_setup.Team) { new(UnitKind.Scout, Usual) });
                _slot = at;
                _sounds?.Play("ui_move");
                Refresh();
            };
            row.AddChild(key);
            _refresh.Add(() =>
            {
                int count = _setup.Team.Count;
                key.Visible = at <= count;
                key.Text = at < count ? $"{at + 1} {_setup.Team[at].Unit.Name}{(_setup.Team[at].On is int on ? $" · on {on + 1}" : "")}".ToUpperInvariant() : "+ ADD UNIT";
                key.Shown = at == _slot ? RibbonKey.State.On : RibbonKey.State.Off;
            });
        }
        var remove = new RibbonKey("remove") { TooltipText = "Remove unit" };
        remove.Pressed += () =>
        {
            if (_setup.Team.Count < 2) return;
            // (the first of a team goes by itself, so what rode on it can follow in its place)
            _setup = _setup.With(Boarding.Without(_setup.Team, _slot));
            _slot = Math.Min(_slot, _setup.Team.Count - 1);
            _sounds?.Play("ui_move");
            Refresh();
        };
        row.AddChild(remove);
        _refresh.Add(() => remove.Visible = _setup.Team.Count > 1);
    }

    /// <summary>For a big unit: which small ones it takes in on its back.</summary>
    private void Berths(VBoxContainer rows)
    {
        Label title = TerminalStyle.Text("", TerminalStyle.Type.Micro, TerminalStyle.Muted);
        rows.AddChild(title);
        var row = new HFlowContainer();
        foreach (string s in new[] { "h_separation", "v_separation" }) row.AddThemeConstantOverride(s, 4);
        rows.AddChild(row);
        foreach (UnitKind u in UnitKind.All)
        {
            if (!u.Rides) continue;
            // a key more or less for every one of the kind: 0, 1, 2 of them
            var key = new RibbonKey(u.Name) { CustomMinimumSize = new Vector2(96, 0), TooltipText = "Goes in on this unit's back. Needs no place in the team" };
            int On() { int n = 0; foreach (Crew c in _setup.Team) if (c.On == _slot && c.Unit == u) n++; return n; }
            key.Pressed += () =>
            {
                IReadOnlyList<Crew> team = _setup.Team, more = Boarding.Load(team, _slot, new Crew(u, Usual));
                if (more.Count == team.Count)
                {
                    // no more room: all of this kind get off
                    if (On() == 0) { _sounds?.Play("ui_deny"); return; }
                    for (int i = team.Count - 1; i > _slot; i--) if (team[i].On == _slot && team[i].Unit == u) more = Boarding.Without(more, i);
                }
                _setup = _setup.With(more);
                _sounds?.Play("ui_move");
                Refresh();
            };
            row.AddChild(key);
            _refresh.Add(() =>
            {
                int n = On();
                key.Text = (n > 1 ? $"{n}× {u.Name}" : u.Name).ToUpperInvariant();
                key.Shown = n > 0 ? RibbonKey.State.On : RibbonKey.State.Off;
            });
        }
        _refresh.Add(() =>
        {
            int room = Chosen.Unit.Berths;
            title.Visible = row.Visible = room > 0;
            title.Text = $"BERTHS · {Boarding.Aboard(_setup.Team, _slot)} OF {room}";
        });
    }

    private sealed record Depth(string Name, int Floors) { public static readonly Depth[] All = { new("One", 1), new("Two", 2), new("Three", 3), new("Five", 5) }; }
    private sealed record Ending(string Name, bool Return) { public static readonly Ending[] All = { new("On objective", false), new("On extraction", true) }; }

    /// <summary>The units built in the workshop that can go in (the newest list from disk), if there are any.</summary>
    private void Built(VBoxContainer rows)
    {
        var units = new List<UnitKind>();
        foreach (RobotDesign d in DesignStore.All())
        {
            if (DesignBuilder.Build(d).Kind is not { } k) continue;
            units.Add(k);
            // chosen before: the same unit, built again from its file
            var l = new List<Crew>();
            foreach (Crew c in _setup.Team) l.Add(c.Unit.AsBuilt && c.Unit.Name == k.Name ? c with { Unit = k } : c);
            _setup = _setup.With(l);
        }
        foreach (Crew c in _setup.Team) if (c.Unit.AsBuilt && !units.Contains(c.Unit)) units.Insert(0, c.Unit);
        if (units.Count > 0) Choice(rows, "Custom design", units.ToArray(), u => u.Name, () => Chosen.Unit, u => Change(Chosen with { Unit = u }), wrap: true);
    }

    /// <summary>One setting: a label and a ribbon key per option, the chosen one lit.</summary>
    private void Choice<T>(VBoxContainer rows, string name, T[] options, Func<T, string> label, Func<T> get, Action<T> set, bool wrap = false, Func<T, string>? tip = null) where T : class
    {
        rows.AddChild(TerminalStyle.Text(name.ToUpperInvariant(), TerminalStyle.Type.Micro, TerminalStyle.Muted));
        Container row = wrap ? new HFlowContainer() : new HBoxContainer();
        foreach (string s in new[] { "separation", "h_separation", "v_separation" }) row.AddThemeConstantOverride(s, 4);
        rows.AddChild(row);
        foreach (T o in options)
        {
            var key = new RibbonKey(label(o)) { CustomMinimumSize = new Vector2(96, 0), TooltipText = tip?.Invoke(o) ?? "" };
            key.Pressed += () =>
            {
                set(o);
                _sounds?.Play("ui_move");
                Refresh();
            };
            _refresh.Add(() => key.Shown = ReferenceEquals(get(), o) ? RibbonKey.State.On : RibbonKey.State.Off);
            row.AddChild(key);
        }
    }

    private void Seed(int seed)
    {
        _setup = _setup with { Seed = Math.Max(0, seed) };
        _sounds?.Play("ui_move");
        Refresh();
    }

    private void Refresh()
    {
        foreach (Action a in _refresh) a();
        _seed.Text = $"  {_setup.Seed:D5}";
        Difficulty d = _setup.Difficulty;
        double side = _setup.Bunker.Size;
        string team = "";
        foreach (Crew c in _setup.Team) team += $"{c.Unit.Name}: {c.Unit.Note.TrimEnd('.')}. Takes: {PackPanel.Line(c.Unit, c.Pack)}\n";
        _summary.Text = $"{team}{d.Things} thing{(d.Things > 1 ? "s" : "")} · speed x{d.Thing.Speed:0.##} · back after x{d.Thing.Cooldown:0.##}" +
                        $"   |   {side:0} m across   |   debris x{_setup.Debris.Factor:0.##}, {_setup.Pits.Count} pit{(_setup.Pits.Count == 1 ? "" : "s")}, {_setup.Hazards.Count} hazard{(_setup.Hazards.Count == 1 ? "" : "s")}";
    }

    private void OpenSettings()
    {
        _sounds?.Play("ui_move");
        AddChild(new SettingsMenu(_levels, _sounds));
    }

    private void DoDeploy()
    {
        _sounds?.Play("ui_confirm");
        Deploy?.Invoke(_setup);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true } key) return;
        switch (key.Keycode)
        {
            case Key.Enter or Key.KpEnter when !key.Echo: DoDeploy(); break;
            case Key.Left: Seed(_setup.Seed - 1); break;
            case Key.Right: Seed(_setup.Seed + 1); break;
            case Key.C when !key.Echo: OpenDepot?.Invoke(); break;
            case Key.W when !key.Echo: OpenEditor?.Invoke(); break;
            case Key.T when !key.Echo: OpenLab?.Invoke(); break;
            case Key.S when !key.Echo: OpenSettings(); break;
            case Key.L when !key.Echo: OpenSaves?.Invoke(); break;
            case Key.Escape when !key.Echo: GetTree().Quit(); break;
            default: return;
        }
        GetViewport().SetInputAsHandled();
    }
}
