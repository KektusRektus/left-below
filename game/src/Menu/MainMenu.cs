using System;
using System.Collections.Generic;
using Godot;
using Saltopto.Game.Audio;
using Saltopto.Game.Editor;
using Saltopto.Game.Terminal;
using Saltopto.Sim.Design;
using Saltopto.Sim.Play;
using Saltopto.Sim.Robots.Walkers;

namespace Saltopto.Game.Menu;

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
    public event Action? OpenEditor, OpenDepot;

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
        title.AddChild(TerminalStyle.Text("SALTOPTO ", TerminalStyle.Type.Title, TerminalStyle.Ink, glow: true));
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
        VBoxContainer team = Side("Play · who goes in"), rows = Side("Play · where to");

        Slots(team);
        Choice(team, "Unit", UnitKind.All, u => u.Name, () => Chosen.Unit, u => Change(Chosen with { Unit = u }), wrap: true);
        Built(team);
        Choice(team, "Its kit", Kit.All, k => k.Name, () => Chosen.Kit, k => Change(Chosen with { Kit = k }), wrap: true);

        Choice(rows, "Levels, one under another", Depth.All, d => d.Name, () => System.Array.Find(Depth.All, d => d.Floors == _setup.Floors) ?? Depth.All[0],
            d => _setup = _setup with { Floors = d.Floors, Return = _setup.Return || d.Floors > 1 });
        Choice(rows, "The run ends", Ending.All, e => e.Name, () => Ending.All[_setup.Return ? 1 : 0], e => _setup = _setup with { Return = e.Return });
        Choice(rows, "Difficulty", Difficulty.All, d => d.Name, () => _setup.Difficulty, d => _setup = _setup with { Difficulty = d });
        Choice(rows, "What lives there", Fauna.All, f => f.Name, () => _setup.Fauna, f => _setup = _setup with { Fauna = f });
        Choice(rows, "Debris", DebrisLevel.All, d => d.Name, () => _setup.Debris, d => _setup = _setup with { Debris = d });
        Choice(rows, "Rebar pits", PitLevel.All, p => p.Name, () => _setup.Pits, p => _setup = _setup with { Pits = p });
        Choice(rows, "Hazards", HazardLevel.All, h => h.Name, () => _setup.Hazards, h => _setup = _setup with { Hazards = h });
        Choice(rows, "Bunker size", BunkerSize.All, s => s.Name, () => _setup.Size, s => _setup = _setup with { Size = s });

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
        var editor = new RibbonKey("workshop · build a unit") { TooltipText = "The robot editor: undercarriage, bodies, components" };
        editor.Pressed += () => OpenEditor?.Invoke();
        var depot = new RibbonKey("depot · career") { TooltipText = "Contracts, scrap, a shop: units and kits have to be earned", SizeFlagsVertical = SizeFlags.ShrinkCenter };
        depot.Pressed += () => OpenDepot?.Invoke();
        actions.AddChild(depot);
        editor.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        actions.AddChild(editor);
        actions.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var settings = new RibbonKey("settings") { TooltipText = "Volumes", SizeFlagsVertical = SizeFlags.ShrinkCenter };
        settings.Pressed += OpenSettings;
        actions.AddChild(settings);
        var quit = new RibbonKey("quit");
        quit.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        quit.Pressed += () => GetTree().Quit();
        actions.AddChild(quit);
        column.AddChild(actions);

        column.AddChild(TerminalStyle.Text("> Enter deploy · ←/→ seed · C career · W workshop · S settings · Esc quit", TerminalStyle.Type.Control, TerminalStyle.Muted));
        Refresh();
    }

    // ---------------------------------------------------------------- the team: up to four, one of them being chosen

    private int _slot;
    private Crew Chosen => _setup.Team[_slot];

    /// <summary>The chosen place gets this unit and kit.</summary>
    private void Change(Crew c)
    {
        var l = new List<Crew>(_setup.Team) { [_slot] = c };
        _setup = _setup.With(l);
    }

    /// <summary>One key per place in the team; the lit one is what the rows below are about.</summary>
    private void Slots(VBoxContainer rows)
    {
        rows.AddChild(TerminalStyle.Text("TEAM · ONE RADIO NETWORK, ONE MAP · TAB SWITCHES UNITS IN THE FIELD", TerminalStyle.Type.Micro, TerminalStyle.Muted));
        var row = new HFlowContainer();
        foreach (string s in new[] { "h_separation", "v_separation" }) row.AddThemeConstantOverride(s, 4);
        rows.AddChild(row);
        for (int i = 0; i < PlaySetup.MaxTeam; i++)
        {
            int at = i;
            var key = new RibbonKey("") { CustomMinimumSize = new Vector2(128, 0) };
            key.Pressed += () =>
            {
                if (at >= _setup.Team.Count) _setup = _setup.With(new List<Crew>(_setup.Team) { new(UnitKind.Scout, Kit.Bare) });
                _slot = at;
                _sounds?.Play("ui_move");
                Refresh();
            };
            row.AddChild(key);
            _refresh.Add(() =>
            {
                int count = _setup.Team.Count;
                key.Visible = at <= count;
                key.Text = at < count ? $"{at + 1} {_setup.Team[at].Unit.Name}".ToUpperInvariant() : "+ ADD UNIT";
                key.Shown = at == _slot ? RibbonKey.State.On : RibbonKey.State.Off;
            });
        }
        var remove = new RibbonKey("remove") { TooltipText = "Remove this unit from the team" };
        remove.Pressed += () =>
        {
            if (_setup.Team.Count < 2) return;
            var l = new List<Crew>(_setup.Team);
            l.RemoveAt(_slot);
            _setup = _setup.With(l);
            _slot = Math.Min(_slot, l.Count - 1);
            _sounds?.Play("ui_move");
            Refresh();
        };
        row.AddChild(remove);
        _refresh.Add(() => remove.Visible = _setup.Team.Count > 1);
    }

    private sealed record Depth(string Name, int Floors) { public static readonly Depth[] All = { new("One", 1), new("Two", 2), new("Three", 3), new("Five", 5) }; }
    private sealed record Ending(string Name, bool Return) { public static readonly Ending[] All = { new("At the target", false), new("Back outside", true) }; }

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
        if (units.Count > 0) Choice(rows, "From the workshop", units.ToArray(), u => u.Name, () => Chosen.Unit, u => Change(Chosen with { Unit = u }), wrap: true);
    }

    /// <summary>One setting: a label and a ribbon key per option, the chosen one lit.</summary>
    private void Choice<T>(VBoxContainer rows, string name, T[] options, Func<T, string> label, Func<T> get, Action<T> set, bool wrap = false) where T : class
    {
        rows.AddChild(TerminalStyle.Text(name.ToUpperInvariant(), TerminalStyle.Type.Micro, TerminalStyle.Muted));
        Container row = wrap ? new HFlowContainer() : new HBoxContainer();
        foreach (string s in new[] { "separation", "h_separation", "v_separation" }) row.AddThemeConstantOverride(s, 4);
        rows.AddChild(row);
        foreach (T o in options)
        {
            var key = new RibbonKey(label(o)) { CustomMinimumSize = new Vector2(96, 0) };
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
        foreach (Crew c in _setup.Team) team += $"{c.Unit.Name}: {c.Unit.Note}. {KitText(c.Unit, _setup.OutfitOf(c), c.Kit)}\n";
        _summary.Text = $"{team}{d.Things} thing{(d.Things > 1 ? "s" : "")} · speed x{d.Thing.Speed:0.##} · back after x{d.Thing.Cooldown:0.##}" +
                        $"   |   {_setup.Size.Rooms}×{_setup.Size.Rooms} rooms, {side:0} m site   |   debris x{_setup.Debris.Factor:0.##}, {_setup.Pits.Count} pit{(_setup.Pits.Count == 1 ? "" : "s")}, {_setup.Hazards.Count} hazard{(_setup.Hazards.Count == 1 ? "" : "s")}";
    }

    /// <summary>What of the kit this unit really takes along, and how much of its load that is.</summary>
    internal static string KitText(UnitKind unit, WalkerParams? outfit, Kit kit)
    {
        if (outfit is not { } o) return "Kit: none, the hopper has no mounting points";
        if (unit.AsBuilt) return "Kit: as built in the workshop";
        var l = o.Loadout;
        var s = new List<string>();
        foreach (var k in l.Instruments) s.Add(Saltopto.Sim.Robots.Payloads.InstrumentParams.Of(k).Name.ToLowerInvariant());
        if (l.Arm is { } arm) s.Add(arm.Name.ToLowerInvariant());
        if (l.Charges > 0) s.Add($"{l.Charges} charge{(l.Charges > 1 ? "s" : "")}");
        if (l.Fibre is { } f) s.Add($"fibre {f.Length:F0} m");
        if (l.Decoys > 0) s.Add($"{l.Decoys} decoy{(l.Decoys > 1 ? "s" : "")}");
        if (l.Mines > 0) s.Add($"{l.Mines} mine{(l.Mines > 1 ? "s" : "")}");
        if (l.Sounder is not null) s.Add("sounder");
        if (l.Launcher is not null) s.Add("grenade launcher");
        if (l.Flashbangs > 0) s.Add($"{l.Flashbangs} flashbang{(l.Flashbangs > 1 ? "s" : "")}");
        if (l.Utility is not null) s.Add("utility pack");
        if (l.Siren is not null) s.Add("siren");
        if (l.Flamer is not null) s.Add("flamethrower");
        if (l.Turret is not null) s.Add("turret");
        if (o.Shotgun is { Shells: > 1 }) s.Add("five-shot shotgun");
        double kg = o.Chassis.BodyMass - unit.Design!.Chassis.BodyMass;
        string load = o.Chassis.Payload < 0.5 ? $"{kg * 1000:F0} of {o.Chassis.Payload * 1000:F0} g" : $"{kg:0.0#} of {o.Chassis.Payload:0.0#} kg";
        return $"Kit: {(s.Count == 0 ? kit.Note : string.Join(", ", s))} (payload {load})";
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
            case Key.S when !key.Echo: OpenSettings(); break;
            case Key.Escape when !key.Echo: GetTree().Quit(); break;
            default: return;
        }
        GetViewport().SetInputAsHandled();
    }
}
