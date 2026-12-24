using System.Collections.Generic;
using System.Linq;
using Godot;
using Saltopto.Base;
using Saltopto.Base.Mapping;
using Saltopto.Game.Debug;
using Saltopto.Sim.Protocol;
using Saltopto.Sim.Radio;
using Saltopto.Sim.Robots;
using Saltopto.Sim.Robots.Walkers;

namespace Saltopto.Game.Terminal;

/// <summary>
/// The operator's field terminal, in the Cassette Terminal design system (docs/UI.md): a slim header with live
/// readouts, the base station's map (the point cloud in the neutral workspace palette, rendered at half resolution),
/// the camera's stills, telemetry, the module ribbon with the robot's settings, and a status bar. The robot is driven
/// as in the debug view (WASD, Space, Q/E, right click on the map). F1 shows the true level (debug), F2 cycles the
/// map view, F3 switches the scanlines, F4 and F5 the raster and the size of the map's dots. Everything on the panels comes from radio packets only.
/// </summary>
public partial class TerminalView : Control
{
    /// <summary>The run chosen in the Play menu (set before the view enters the tree).</summary>
    /// <summary>A run of the career: no second try, and its end leads back to the depot.</summary>
    public bool Career { get; set; }
    public Saltopto.Sim.Play.Expedition Run => _level.Run;
    /// <summary>Floor on the maps, all levels together [m²].</summary>
    public double Mapped(Saltopto.Sim.Play.Site site) => _level.Mapped(site);
    /// <summary>The file with the map of a floor from earlier runs (null: there are none).</summary>
    public System.Func<int, string>? Survey { get; set; }
    public void KeepSurveys(System.Func<int, string> file) => _level.KeepSurveys(file);
    public Saltopto.Sim.Play.PlaySetup Setup { get; set; } = Saltopto.Sim.Play.PlaySetup.Default(7);
    /// <summary>The operator abandoned the run from the pause menu.</summary>
    public event System.Action? QuitToMenu;
    /// <summary>Music and ambience (set by Main; null = silent).</summary>
    public Saltopto.Game.Audio.MusicDirector? Music { get; set; }
    /// <summary>The game's sounds (set by Main; null = silent).</summary>
    public Saltopto.Game.Audio.SoundBank? Sounds { get; set; }
    /// <summary>The volumes, for the pause menu.</summary>
    public Saltopto.Game.Audio.AudioLevels? Levels { get; set; }
    private Saltopto.Game.Audio.UnitAudio _audio = null!;
    private Saltopto.Game.Menu.PauseMenu? _pause;
    private readonly AlertBoard _board = new();
    private AlertStrip _alerts = null!;
    private object? _boardOf;
    private int _attacksHeard;
    private bool _stingHit;
    private double _stalkedUntil = -1;

    private LevelDebugView _level = null!;
    private PhotoMonitor _photos = null!;
    private ModuleBay _bay = null!;
    private DebugPanel _debug = null!;
    private MissionPanel _mission = null!;
    private ReviewPanel _review = null!;
    private InstrumentPanel? _instruments;
    private string? _warned;
    private double _strain;
    private Label _clock = null!, _kpiBatt = null!, _kpiLink = null!, _kpiCells = null!, _status = null!, _truthWarning = null!;
    private readonly Dictionary<string, StatusDot> _dots = new();
    private readonly Dictionary<string, (Label Value, DashBar? Bar)> _rows = new();
    private readonly Dictionary<string, Label> _rowNames = new();
    private double _camFlash;
    private double _telemetryDue;
    private ActionMenuPanel _menu = null!;
    private bool _openDebug;
    private double _laserAt = -1, _demoLift = -1;
    private double _elapsed;
    private int _photosSeen;
    private string _event = "Terminal up. Waiting for the unit";
    private double _eventAt;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect); // the parent is a plain Node: fill the window
        // numbers with a decimal point, whatever the PC's language; the UI is in English
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        ReadArgs();
        _audio = new Saltopto.Game.Audio.UnitAudio(Sounds);
        AddChild(_audio);

        var ground = new Panel { MouseFilter = MouseFilterEnum.Ignore };
        ground.SetAnchorsPreset(LayoutPreset.FullRect);
        ground.AddThemeStyleboxOverride("panel", TerminalStyle.Box(TerminalStyle.Bg));
        AddChild(ground);

        var margin = new MarginContainer();
        margin.SetAnchorsPreset(LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 16);
        margin.AddThemeConstantOverride("margin_right", 16);
        margin.AddThemeConstantOverride("margin_top", 14);
        margin.AddThemeConstantOverride("margin_bottom", 14);
        AddChild(margin);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 10);
        margin.AddChild(column);

        column.AddChild(BuildBrand());

        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 10);
        column.AddChild(body);

        // left: the map, under it the mission and the numbers; right, from top to bottom: camera and instruments
        var left = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 2.1f };
        left.AddThemeConstantOverride("separation", 10);
        body.AddChild(left);
        var map = new TerminalPanel("Map · base station", workspace: true, scanlines: false) { SizeFlagsVertical = SizeFlags.ExpandFill };
        left.AddChild(map);
        var under = new HBoxContainer();
        under.AddThemeConstantOverride("separation", 10);
        left.AddChild(under);
        var mapArea = new Control { ClipContents = true };
        map.Content.AddChild(mapArea);
        var container = new SubViewportContainer { Stretch = true, StretchShrink = 2, TextureFilter = TextureFilterEnum.Nearest };
        container.SetAnchorsPreset(LayoutPreset.FullRect);
        mapArea.AddChild(container);
        var viewport = new SubViewport { HandleInputLocally = true, Msaa3D = Viewport.Msaa.Disabled };
        container.AddChild(viewport);
        _level = new LevelDebugView { OperatorView = true, Once = Career, Setup = Setup, Seed = Setup.Seed, Survey = Survey };
        _level.Rebuilt += AttachSession;
        _level.Arrived += OnArrived;
        viewport.AddChild(_level);
        _truthWarning = TerminalStyle.Text("", TerminalStyle.Type.Legend, TerminalStyle.Bad);
        _truthWarning.Position = new Vector2(10, 8);
        _truthWarning.Visible = false;
        mapArea.AddChild(_truthWarning);
        mapArea.AddChild(MapLegend());
        _alerts = new AlertStrip();
        _alerts.SetAnchorsPreset(LayoutPreset.FullRect);
        mapArea.AddChild(_alerts);
        _menu = new ActionMenuPanel(slot => { _level.Runner.Settle(); _level.Hopper?.Choose(slot); });
        mapArea.AddChild(_menu);
        var reviewBox = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        reviewBox.SetAnchorsPreset(LayoutPreset.FullRect);
        _review = new ReviewPanel(Career);
        reviewBox.AddChild(_review);
        mapArea.AddChild(reviewBox);
        _debug = new DebugPanel(_level);
        _debug.SetAnchorsPreset(LayoutPreset.TopRight);
        _debug.GrowHorizontal = GrowDirection.Begin;
        _debug.OffsetLeft = _debug.OffsetRight = -10;
        _debug.OffsetTop = 10;
        mapArea.AddChild(_debug);
        _debug.Visible = _openDebug;

        var right = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        right.AddThemeConstantOverride("separation", 10);
        body.AddChild(right);
        var cam = new TerminalPanel("CAM", workspace: true, scanlines: false)
        { SizeFlagsVertical = SizeFlags.ExpandFill };
        right.AddChild(cam);
        _photos = new PhotoMonitor { Runner = _level.Runner };
        _photos.NewPhoto += () => _camFlash = 0.25;
        cam.Content.AddChild(Padded(_photos, 8));
        var mission = new TerminalPanel("Mission") { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        under.AddChild(mission);
        _mission = new MissionPanel();
        mission.Content.AddChild(_mission);
        if (Setup.Anybody(o => o.Loadout.Instruments.Count > 0))
        {
            var ins = new TerminalPanel("Instruments");
            right.AddChild(ins);
            _instrumentPanel = ins;
            _instruments = new InstrumentPanel();
            ins.Content.AddChild(_instruments);
        }
        var tele = new TerminalPanel("Telemetry") { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 2.2f };
        under.AddChild(tele);
        tele.Content.AddChild(BuildTelemetry());

        _bay = new ModuleBay { Runner = _level.Runner };
        column.AddChild(_bay);
        column.AddChild(BuildStatusBar());
        AttachSession();
    }

    private static MarginContainer Padded(Control c, int px)
    {
        var m = new MarginContainer();
        foreach (string side in new[] { "left", "right", "top", "bottom" }) m.AddThemeConstantOverride("margin_" + side, px);
        m.AddChild(c);
        return m;
    }

    /// <summary>Header (ct-brand without the wordmark, to leave the room to the panels): which unit, then the status
    /// dots and live readouts (KPI) on one line.</summary>
    private Control BuildBrand()
    {
        var brand = new PanelContainer();
        brand.AddThemeStyleboxOverride("panel", TerminalStyle.Box(TerminalStyle.Panel, TerminalStyle.Line2, 1, 10, 4));
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 16);
        brand.AddChild(row);

        _unitName = TerminalStyle.Text("", TerminalStyle.Type.Legend, TerminalStyle.Acc);
        _unitName.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        row.AddChild(_unitName);
        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        foreach (string d in new[] { "LINK", "DTOF", "CAM", "FALL" })
        {
            var box = new HBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter };
            box.AddThemeConstantOverride("separation", 6);
            var dot = new StatusDot { SizeFlagsVertical = SizeFlags.ShrinkCenter };
            box.AddChild(dot);
            box.AddChild(TerminalStyle.Text(d, TerminalStyle.Type.Micro, TerminalStyle.Muted));
            row.AddChild(box);
            _dots[d] = dot;
        }
        row.AddChild(new Control { CustomMinimumSize = new Vector2(8, 0) });
        _kpiCells = Kpi(row, "Map cells");
        _kpiLink = Kpi(row, "RSSI dBm");
        _kpiBatt = Kpi(row, "Battery");
        _clock = Kpi(row, "Mission");
        return brand;
    }

    /// <summary>A KPI: micro label beside a glowing tabular value, a 2 px rule on the left.</summary>
    private static Label Kpi(HBoxContainer row, string label)
    {
        var p = new PanelContainer { CustomMinimumSize = new Vector2(140, 0) };
        StyleBoxFlat rule = TerminalStyle.Box(Colors.Transparent);
        rule.BorderWidthLeft = 2;
        rule.BorderColor = TerminalStyle.Line2;
        rule.ContentMarginLeft = 8;
        p.AddThemeStyleboxOverride("panel", rule);
        var v = new HBoxContainer();
        v.AddThemeConstantOverride("separation", 8);
        v.AddChild(TerminalStyle.Text(label.ToUpperInvariant(), TerminalStyle.Type.Micro, TerminalStyle.Muted));
        Label value = TerminalStyle.Text("--", TerminalStyle.Type.Kpi, TerminalStyle.Ink, glow: true);
        v.AddChild(value);
        p.AddChild(v);
        row.AddChild(p);
        return value;
    }

    /// <summary>Floating legend for the map's height bands (workspace colours).</summary>
    private Control MapLegend()
    {
        var p = new PanelContainer();
        p.AddThemeStyleboxOverride("panel", TerminalStyle.Box(TerminalStyle.Panel with { A = 0.94f }, TerminalStyle.Line2, 1, 8, 5));
        p.SetAnchorsPreset(LayoutPreset.BottomLeft);
        p.GrowVertical = GrowDirection.Begin;
        p.OffsetLeft = 10;
        p.OffsetBottom = -10;
        p.OffsetTop = -10;
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 3);
        v.AddChild(TerminalStyle.Text("HEIGHT ABOVE FLOOR", TerminalStyle.Type.Micro, TerminalStyle.Acc));
        string[] names = { "floor", "< 0.4 m", "< 1.0 m", "< 1.8 m", "above" };
        for (int i = 0; i < names.Length; i++) v.AddChild(Swatch(BaseMapView.WorkspaceBands[i], names[i]));
        v.AddChild(Swatch(BaseMapView.WorkspaceRobot, "unit (base estimate)"));
        v.AddChild(Swatch(RadioPathView.Good, "radio path (dBm)"));
        v.AddChild(Swatch(HopperDebugView.MovingColour, "moving"));
        if (Setup.Mates.Count > 0) v.AddChild(Swatch(HopperDebugView.UnitColour, "our units"));
        v.AddChild(Swatch(EchoView.Colour, "sounder echo"));
        v.AddChild(Swatch(InstrumentMarksView.ColourOf(MarkKind.Sound), "sound from"));
        v.AddChild(Swatch(InstrumentMarksView.ColourOf(MarkKind.Dose), "radiation"));
        v.AddChild(Swatch(InstrumentMarksView.ColourOf(MarkKind.Gas), "gas"));
        v.AddChild(Swatch(InstrumentMarksView.ColourOf(MarkKind.Magnetic), "magnetic"));
        if (Setup.Anybody(o => o.Loadout.Arm is not null))
        {
            v.AddChild(Swatch(InstrumentMarksView.ColourOf(MarkKind.Salvage), "salvage"));
            v.AddChild(Swatch(InstrumentMarksView.ColourOf(MarkKind.Door), "door (bars: how shut)"));
        }
        p.AddChild(v);
        return p;
    }

    private static Control Swatch(Color c, string name)
    {
        var r = new HBoxContainer();
        r.AddThemeConstantOverride("separation", 7);
        r.AddChild(new ColorRect { Color = c, CustomMinimumSize = new Vector2(9, 9), SizeFlagsVertical = SizeFlags.ShrinkCenter });
        r.AddChild(TerminalStyle.Text(name, TerminalStyle.Type.Control, TerminalStyle.WsInk));
        return r;
    }

    private Control BuildTelemetry()
    {
        // two columns of rows side by side: power, radio and map; the unit and what it carries
        var both = new HBoxContainer();
        both.AddThemeConstantOverride("separation", 18);
        GridContainer Column()
        {
            var g = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            g.AddThemeConstantOverride("h_separation", 10);
            g.AddThemeConstantOverride("v_separation", 3);
            both.AddChild(g);
            return g;
        }
        void Row(GridContainer grid, string key, bool bar)
        {
            Label l = TerminalStyle.Text(key, TerminalStyle.Type.Label, TerminalStyle.Muted);
            l.CustomMinimumSize = new Vector2(44, 0);
            l.SizeFlagsVertical = SizeFlags.ShrinkBegin;
            grid.AddChild(l);
            _rowNames[key] = l;
            var cell = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            cell.AddThemeConstantOverride("separation", 10);
            DashBar? b = null;
            if (bar) { b = new DashBar { SizeFlagsVertical = SizeFlags.ShrinkCenter, CustomMinimumSize = new Vector2(70, 10) }; cell.AddChild(b); }
            Label v = TerminalStyle.Text("", TerminalStyle.Type.Body, TerminalStyle.Ink);
            v.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            // a long value never pushes the panels about: it wraps, or beside a bar it is cut
            if (bar) { v.ClipText = true; v.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis; }
            else v.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            cell.AddChild(v);
            grid.AddChild(cell);
            _rows[key] = (v, b);
        }
        GridContainer one = Column(), two = Column();
        foreach (string k in new[] { "BATT", "LINK" }) Row(one, k, true);
        foreach (string k in new[] { "AIR", "MAP", "CORR", "DTOF" }) Row(one, k, false);
        foreach (string k in new[] { "UNIT", "GOTO", "LASR", "STRB", "LOAD", "CAM" }) Row(two, k, false);
        // room for the instruments: the frame counters are the least useful rows
        if (_instruments is not null)
            foreach (string k in new[] { "DTOF", "CAM" })
            {
                _rowNames[k].Visible = false;
                ((Control)_rows[k].Value.GetParent()).Visible = false;
            }
        return both;
    }

    /// <summary>Status bar (ct-status): the latest report after a ">" prompt, keyboard hints in kbd frames.</summary>
    private Control BuildStatusBar()
    {
        var bar = new PanelContainer();
        bar.AddThemeStyleboxOverride("panel", TerminalStyle.Box(TerminalStyle.Panel, TerminalStyle.Line2, 1, 16, 7));
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        bar.AddChild(row);
        row.AddChild(TerminalStyle.Text(">", TerminalStyle.Type.Body, TerminalStyle.Acc));
        _status = TerminalStyle.Text("", TerminalStyle.Type.Body, TerminalStyle.Ink);
        _status.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(_status);
        _keyRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 2.6f };
        row.AddChild(_keyRow);
        return bar;
    }

    /// <summary>The keys that do something on this unit.</summary>
    private Control Keys(Saltopto.Sim.Play.TeamUnit unit)
    {
        var row = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = FlowContainer.AlignmentMode.End };
        row.AddThemeConstantOverride("h_separation", 6);
        row.AddThemeConstantOverride("v_separation", 3);
        var keys = new List<(string, string)>();
        if (unit.Outfit is { } o)
        {
            keys.AddRange(new[] { ("WASD", "walk"), ("Q/E", "turn"), ("SHIFT", "slow") });
            if (o.Chassis is QuadrupedParams or HeavyParams or Saltopto.Sim.Robots.Locomotion.StepperParams) keys.Add(("CTRL", "force"));
            // what the same keys do differs with the undercarriage
            if (o.Chassis is QuadrupedParams or HeavyParams) keys.AddRange(new[] { ("G", "gait"), ("H", "sit up"), ("SPACE", "rear up") });
            else if (o.Chassis is Saltopto.Sim.Robots.Locomotion.ScoutParams) keys.Add(("H", "land"));
            else if (o.Chassis is Saltopto.Sim.Robots.Locomotion.StepperParams) keys.Add(("H", "sit up"));
            keys.AddRange(new[] { ("C", "scan spin"), ("X", "relay"), ("L", "strobe"), ("N", "go back") });
            if (o.Chassis is Saltopto.Sim.Robots.Locomotion.ScoutParams) keys.Add(("I", "explore"));
            if (o.Shotgun is not null) keys.Add(("K K", "fire"));
        }
        else keys.AddRange(new[] { ("WASD", "hop"), ("SPACE", "in place"), ("Q/E", "turn"), ("RMB", "go there"), ("C", "scan spin"), ("X", "relay"), ("L", "strobe"), ("Z", "laser") });
        if (Setup.Return || Setup.Floors > 1) keys.Add(("U", "lift"));
        keys.Insert(3, ("R", "actions"));
        if (_level.Run.Team.Count > 1) keys.Add(("TAB", "unit"));
        if (unit.Kind.Berths > 0 || unit.Kind.Rides) if (_level.Run.Team.Any(o => o.Kind.Berths > 0) && _level.Run.Team.Any(o => o.Kind.Rides)) keys.Add(("O", "carry"));
        keys.AddRange(new[] { ("PGUP/DN", "camera"), ("BKSP", "erase 5 s"), ("HOME", "master map"), ("Y", "silence"), ("F1", "truth"), ("F2", "map"), ("F4", "raster"), ("F5", "dots"), ("F12", "debug") });
        if (!Career) keys.Insert(keys.Count - 5, ("T", "restart"));
        foreach (var (key, what) in keys)
        {
            var pair = new HBoxContainer(); // (a key and its word stay together when the row wraps)
            pair.AddThemeConstantOverride("separation", 5);
            pair.AddChild(TerminalStyle.Kbd(key));
            pair.AddChild(TerminalStyle.Text(what.ToUpperInvariant() + " ", TerminalStyle.Type.Micro, TerminalStyle.Muted));
            row.AddChild(pair);
        }
        return row;
    }

    /// <summary>A new level or robot reset: follow the new session.</summary>
    private void AttachSession()
    {
        HopperDebugView? h = _level.Hopper;
        if (h is null || _photos is null) return;
        _level.Background = TerminalStyle.View;
        if (h.MapView is { } mv) mv.Colours = BaseMapView.Palette.Workspace;
        _photosSeen = 0;
        h.Acted -= _audio.Did;
        h.Acted += _audio.Did;
        var team = _level.Run.Team;
        _unitName.Text = $"UNIT {h.Member.Kind.Code} · {h.Member.Kind.Name.ToUpperInvariant()}{(h.Member.Name is { } called ? " " + called.ToUpperInvariant() : "")}" + (team.Count > 1 ? $" · {h.Member.Index + 1}/{team.Count}, TAB SWITCHES" : "")
                         + (_level.Run.Floors > 1 ? $" · LEVEL {h.Site.Floor + 1}" : "");
        if (_instrumentPanel is not null) _instrumentPanel.Visible = h.Walker is { Params.Loadout.Instruments.Count: > 0 };
        _keys?.QueueFree();
        _keys = Keys(h.Member);
        _keyRow.AddChild(_keys);
        Report(h.Unit.ResetCount > 0 && h.World.Time > 1 ? $"{h.Member.Kind.Code} on the line" : h.Mission.Final ? "Unit up. " + h.Mission.Kind switch
            {
                Saltopto.Sim.Missions.JobKind.Cabinet => "Find the cabinet, " + h.Mission.Hint,
                Saltopto.Sim.Missions.JobKind.Recover => "The unit to tow out lies " + h.Mission.Hint,
                Saltopto.Sim.Missions.JobKind.BlackBox => "The recorder should be " + h.Mission.Hint,
                Saltopto.Sim.Missions.JobKind.Power => "The first switch is " + h.Mission.Hint,
                Saltopto.Sim.Missions.JobKind.Survey => "Put this level on the plan",
                Saltopto.Sim.Missions.JobKind.Evidence => "Get a clear still of what lives here",
                _ => "Nobody waits for anything here",
            } : "Unit up. Find the lift down, " + h.Mission.Hint);
    }

    private Label _unitName = null!;
    private Control? _instrumentPanel, _keys;
    private HBoxContainer _keyRow = null!;
    private Saltopto.Sim.Play.LiftUse _offered;

    private void OnArrived(Saltopto.Sim.Play.TeamUnit u)
    {
        Report($"{u.Kind.Code} on level {u.Site.Floor + 1}. The antenna came down the shaft with it");
    }

    private int _callsFrom;

    /// <summary>Says once that there is one call sign too many on the network, and once that there is not.</summary>
    private void CallsIn(HopperDebugView h)
    {
        int now = h.Station.Stray is { } s && h.World.Time - s.At < 6 ? s.Call.Number : 0;
        if (now == _callsFrom) return;
        int was = _callsFrom;
        _callsFrom = now;
        int ours = _level.Run.Team.Count(u => !u.Out && !u.Lost);
        if (now != 0) { Report($"U{now} on the network. {(ours == 1 ? "There is only one unit in there" : $"There are only {ours} units in there")}"); _audio.Did("still_in"); }
        else if (was != 0) Report($"U{was} does not answer");
    }

    /// <summary>Tells the operator once when the unit stands on the lift or at the way in.</summary>
    private void OfferLift(HopperDebugView h)
    {
        var now = h.Present ? _level.Run.Offers(h.Member) : Saltopto.Sim.Play.LiftUse.None;
        if (now == _offered) return;
        _offered = now;
        if (h.World.Time < 3) return;
        if (now == Saltopto.Sim.Play.LiftUse.Down) Report("On the freight lift: U rides it down");
        else if (now == Saltopto.Sim.Play.LiftUse.Up) Report("Under the shaft: U rides the lift up");
        else if (now == Saltopto.Sim.Play.LiftUse.Out && Setup.Return) Report("At the way in: U hands the finds over and changes the pack");
    }

    private void Report(string text)
    {
        _event = text;
        _eventAt = _elapsed;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return;
        switch (key.Keycode)
        {
            case Key.F1:
                _debug.SetTruth(!_level.TruthShown);
                break;
            case Key.Enter or Key.KpEnter when _review.Visible:
                if (Career) QuitToMenu?.Invoke();
                else _level.NextSeed(1);
                break;
            case Key.Y:
                _board.Silence();
                Report("Alarms silenced until something gets worse");
                break;
            case Key.F12:
                _debug.Visible = !_debug.Visible;
                break;
            case Key.F2:
                _level.Hopper?.MapView?.NextMode();
                break;
            case Key.F4:
                Report(_bay.NextRaster());
                break;
            case Key.F5:
                Report(_bay.NextDotSize());
                break;
            case Key.F3:
                TerminalPanel.Scanlines = !TerminalPanel.Scanlines;
                break;
            case Key.Escape when _level.Hopper?.Menu is not null:
                _level.Hopper.CloseMenu();
                break;
            case Key.Escape:
                SetPaused(_pause is null);
                break;
            default:
                return;
        }
        GetViewport().SetInputAsHandled();
    }

    private double _late;

    public override void _Process(double delta)
    {
        _elapsed += delta;
        _late += delta;
        if (_level.Runner.Busy) return; // (all of this reads the simulation: with the next picture)
        (delta, _late) = (_late, 0);
        using var _ = Perf.Of("terminal");
        HopperDebugView? h = _level.Hopper;
        if (h is null) return;
        if (_pause is null) UpdateTension(h);
        _audio.Update(h, _pause is null ? delta : 0);
        if (h.MapView is { Colours: not BaseMapView.Palette.Workspace } mv) mv.Colours = BaseMapView.Palette.Workspace;
        if (_pause is null) UpdateAlerts(h);
        _photos.Attach(h.Station);
        _photos.Fitted = h.Unit.Modules.Camera is not null;
        _bay.Attach(h);
        if (_bay.TakeReport() is { } r) Report(r);
        if (h.CommandReport is { } rr) { Report(rr); h.CommandReport = null; }
        _debug.Apply(h);
        _menu.Show(h);
        _mission.Show(h.Mission, _level.Run, h.Site.Floor);
        _review.Show(h, _level.Run);
        if (_debug.TakeReport() is { } dr) Report(dr);
        string active = _debug.ActiveSummary(h);
        _truthWarning.Visible = active.Length > 0;
        _truthWarning.Text = "DEBUG · " + active;
        UpdateReports(h);
        OfferLift(h);
        CallsIn(h);
        _camFlash -= delta;
        _telemetryDue -= delta;
        if (_telemetryDue <= 0)
        {
            _telemetryDue = 0.1;
            UpdateReadouts(h);
        }
        _status.Text = _event;
        if (_demoLift >= 0 && _elapsed >= _demoLift && h.Walker is { } dw && h.Level.Lift is { } pad)
        {
            _demoLift = -1;
            dw.Drive.Reset(pad, 0);
            h.UseLift();
        }
        if (_laserAt >= 0 && _elapsed >= _laserAt) { _laserAt = -1; h.LaserSweep(); }
    }

    /// <summary>The alarms: on the map, and heard at the terminal.</summary>
    private void UpdateAlerts(HopperDebugView h)
    {
        IRobot r = h.Unit;
        if (!ReferenceEquals(_boardOf, r)) { _boardOf = r; _board.Reset(r.Integrity); }
        double now = h.World.Time;
        if (!h.Paused)
        {
            var known = new UnitReadings(now - h.Link.LastAckTime < 0.5, h.Link.PacketErrorRate, h.Link.RelaysLeft, r.Battery.Soc, r.Integrity, r.Fallen && r.Limp is not { Folds: true }, r.Trapped);
            if (_board.Update(now, known, h.Station.Instruments) is { } cue) _audio.Alarm(cue);
        }
        _alerts.Show(_board.Active, _elapsed);
    }

    private int _eventsSeen;
    private bool _wasDestroyed;
    private bool _wasFallen, _wasTrapped, _wasLinked = true;
    private int _hitsSeen;
    private bool _spinAsked;
    private Saltopto.Sim.Firmware.RecoveryState? _recoverySeen;
    private Saltopto.Sim.Firmware.PilotState? _pilotSeen;
    private object? _robotSeen;

    /// <summary>Present-tense reports of what just happened (ship's log voice).</summary>
    private void UpdateReports(HopperDebugView h)
    {
        IRobot r = h.Unit;
        if (!ReferenceEquals(r, _robotSeen))
        {
            _robotSeen = r;
            _photosSeen = 0;
            _hitsSeen = 0;
            _eventsSeen = h.World.Events.Count; // (Tab: what happened before is no news)
            _recoverySeen = null;
            _pilotSeen = null;
        }
        if (h.Station.Photos.Count > _photosSeen)
        {
            _photosSeen = h.Station.Photos.Count;
            Photo p = h.Station.Photos[^1];
            if (_elapsed - _eventAt > 1.5) Report($"Still {p.Packet.Sequence:D4} received: {(p.Packet.AtApex ? "apex" : "standing")}, gain {p.Packet.Gain:F2}");
        }
        bool linked = h.World.Time - h.Link.LastAckTime < 0.5;
        if (linked != _wasLinked) Report(linked ? "Link restored" : h.Link.Down ? $"Too much data: the network fell. Back in {h.Link.DownUntil - h.World.Time:F0} s. Send less" : "Link lost: frames are queued on the unit");
        else if (h.Link.Strain > 0.3 && _strain <= 0.3) Report("Channel overloaded: send less, or the network falls");
        _strain = h.Link.Strain;
        _wasLinked = linked;
        if (r.Fallen && !_wasFallen) Report(r.Limp is { Folds: true } ? "Folding up. R stands it up again" : r.Limp is not null ? "Unit on the tow strap: it goes where it is taken" : h.Walker is not null ? "Unit fell: it tries to get up (T resets it at the start)" : "Unit fell: press T to reset it at the start");
        _wasFallen = r.Fallen;
        if (r.Trapped && !_wasTrapped) Report(h.Walker is not null ? "Unit caught: down a hole among the rebar" : "Unit caught: the leg is snagged in rebar down a hole");
        _wasTrapped = r.Trapped;
        // what the unit itself feels: its own shock sensor and its own restarts
        for (; _eventsSeen < h.World.Events.Count; _eventsSeen++)
        {
            var ev = h.World.Events[_eventsSeen];
            double away = (ev.At - r.Position).Length;
            if (ev.Kind == "tripwire" && away < 2) Report("A click. Something pulled tight against the unit");
            else if (ev.Kind is "blast" or "breach") Report(away < 4 ? "Blast at the unit" : "A blast somewhere in the bunker");
            else if (ev.Kind == "collapse" && away < 8) Report("Something came down: the way may be open");
            else if (ev.Kind == "upset") Report("Unit restarted itself: memory errors");
        }
        if (r.Integrity <= 0 && !_wasDestroyed) Report("Unit destroyed");
        _wasDestroyed = r.Integrity <= 0;
        if (h.Station.SpinWanted && !_spinAsked) Report("Known place ahead: a scan spin (C) here re-anchors the unit");
        _spinAsked = h.Station.SpinWanted;
        var rs = h.Robot?.Recovery?.State;
        if (rs != _recoverySeen && _recoverySeen is not null)
            Report(rs switch
            {
                Saltopto.Sim.Firmware.RecoveryState.Retracing => "No link: the unit retraces its steps",
                Saltopto.Sim.Firmware.RecoveryState.Exhausted => "End of the trail and still no link: the unit waits",
                _ => "Link back: the unit holds here",
            });
        _recoverySeen = rs;
        var ps = h.Walker?.Pilot?.State;
        if (ps != _pilotSeen && _pilotSeen is not null && ps is not null)
            Report(ps switch // (an order done or taken over: the explorer says so)
            {
                Saltopto.Sim.Firmware.PilotState.ToSignal => "No link: the unit goes back along its own track",
                Saltopto.Sim.Firmware.PilotState.Home => "The unit goes back along its own track to the start (N or any stick stops it)",
                Saltopto.Sim.Firmware.PilotState.Lost => "The unit cannot get further back and hears nothing: it waits",
                _ when _pilotSeen == Saltopto.Sim.Firmware.PilotState.ToSignal => "Link back: the unit holds here",
                _ when _pilotSeen == Saltopto.Sim.Firmware.PilotState.Home => "The unit stopped: back at the start or called off",
                _ => _event,
            });
        _pilotSeen = ps;
        int hits = System.Linq.Enumerable.Sum(h.Things, t => t.Breed.Contact ? t.Attacks : 0), bites = System.Linq.Enumerable.Sum(h.Things, t => t.Breed.Contact ? 0 : t.Attacks);
        if (hits > _hitsSeen) Report("Unit hit by something. Radio dead");
        else if (bites > _bitesSeen && h.World.Time > _bittenAt + 6)
        {
            _bittenAt = h.World.Time;
            Report("Many small contacts on the hull. Light keeps them off (L)");
        }
        (_hitsSeen, _bitesSeen) = (hits, bites);
        if (h.Paused && _level.Run.Result == Saltopto.Sim.Missions.MissionResult.Running && _event != "Simulation paused (P)") Report("Simulation paused (P)");
    }

    private int _bitesSeen;
    private double _bittenAt = -99;

    private void UpdateReadouts(HopperDebugView h)
    {
        IRobot r = h.Unit;
        RadioLink l = h.Link;
        BaseStation b = h.Station;
        Matcher m = b.Matcher;
        MapCorrection corr = b.Correction;
        double now = h.World.Time;
        bool linked = now - l.LastAckTime < 0.5;

        _clock.Text = $"T+{now:F1}";
        _kpiBatt.Text = $"{r.Battery.Soc * 100:F0} %";
        _kpiLink.Text = $"{l.Rssi:F0}";
        _kpiCells.Text = $"{h.MapView?.Cloud.Map.Count ?? 0}";

        _dots["LINK"].Shown = linked ? StatusDot.State.Live : StatusDot.State.Dead;
        _dots["DTOF"].Shown = now - b.LastReceiveTime < 0.5 ? StatusDot.State.Steady : StatusDot.State.Off;
        _dots["CAM"].Shown = _camFlash > 0 ? StatusDot.State.Steady : StatusDot.State.Off;
        _dots["FALL"].Shown = r.Fallen || r.Trapped ? StatusDot.State.Dead : StatusDot.State.Off;

        double soc = r.Battery.Soc;
        Set("BATT", $"{soc * 100:F1} %  {r.Battery.Voltage:F2} V  {r.Power.Total:F2} W", soc < 0.15, soc);
        Set("LINK", (linked ? $"{l.Rssi:F0} dBm" + (l.PacketErrorRate >= 0.005 ? $"  loss {l.PacketErrorRate * 100:F0} %" : "") : l.Down ? $"network down {l.DownUntil - now:F0} s" : "no ack") + (l.Wired ? "  fibre" : l.ViaWired ? "  via tied unit" : l.ViaMate is { } on ? $"  via {h.NameOf(on.Link)}" : l.ViaShared ? "  via team relay" : l.Via > 0 ? $"  via R{l.Via}" : "") + $"  {l.RelaysLeft} left", !linked, (l.Rssi + 100) / 60);
        Set("AIR", $"{l.Load * 100:F0} % of channel  queue {l.Queued}  {l.Throughput:F0} kbit/s", l.Load > 0.9 || l.Queued > 200);
        if (h.Walker is { } wk)
        {
            Set("UNIT", r.Limp is { Folds: true } folded ? folded.By is not null ? "folded, on the strap" : folded.Folded ? "folded: R, stand up" : "folding up" : r.Limp?.By is not null ? r.Integrity <= 0 ? "destroyed, on the strap" : "on the strap" : r.Integrity <= 0 ? "destroyed" : r.Integrity < 1 && !r.Fallen && !r.Trapped ? $"damaged {(1 - r.Integrity) * 100:F0} %  {wk.Drive.Status}" : r.Trapped ? "caught in rebar" : r.Fallen ? "fallen: getting up" : wk.Drive.Status, r.Fallen || r.Trapped || wk.Drive.Stalled);
            _rowNames["GOTO"].Text = "NAV";
            Set("LASR", wk.Lidar is { } ld
                ? (ld.Params.On ? $"lidar {ld.Params.SendRate:F0} pts/s" : "lidar off") + $"  {b.LidarPacketsReceived} pkts  {b.Laser.Count} pts"
                : "none fitted", false);
            Set("GOTO", $"kalman ±{wk.Estimator.PositionSigma * 100:F0} cm ±{Mathf.RadToDeg(wk.Estimator.YawSigma):F1}°", false);
        }
        else if (h.Robot is { } hp)
        {
            _rowNames["GOTO"].Text = "GOTO";
            Set("UNIT", r.Limp is { Folds: true } ? "folded: R, stand up" : r.Limp?.By is not null ? "on the strap" : r.Trapped ? "caught in rebar" : r.Fallen ? "fallen" : $"{hp.Phase.ToString().ToLowerInvariant()}  hops {hp.Hops}  apex {hp.LastApex * 100:F0} cm", r.Fallen || r.Trapped);
            string togo = hp.Assist.Target is { } t && b.LastFrame is PlacedFrame f
                ? $"  {System.Math.Sqrt((t.X - f.Position.X) * (t.X - f.Position.X) + (t.Y - f.Position.Y) * (t.Y - f.Position.Y)):F2} m to go" : "";
            Set("GOTO", hp.Assist.State.ToString().ToLowerInvariant() + togo, false);
        }
        Set("MAP", b.Relocating ? "UNIT LOST ITS PLACE: TURN ON THE SPOT (C)" : b.SpinWanted ? "KNOWN PLACE: SCAN SPIN (C) TO RE-ANCHOR" : h.FitLine + $"{b.Map.Count} cells  matched {m.Accepted}/{m.Runs}  anchors {b.AnchorScans}", b.SpinWanted || b.Relocating);
        Set("CORR", $"{corr.Translation.X * 100:F0} {corr.Translation.Y * 100:F0} cm  {Mathf.RadToDeg(corr.Theta):F1}°  applied {r.CorrectionsApplied}" + (b.MarkOff is double mo ? $"  relay {mo * 100:F0} cm off" : ""), false);
        int z = r.Tof?.Last?.Zones ?? 8;
        Set("DTOF", $"{b.FramesReceived} frames  {r.Tof?.Last?.ValidCount ?? 0}/{z * z} zones", false);
        if (h.Robot?.Laser is { } lz)
            Set("LASR", (lz.Busy ? $"{lz.State.ToString().ToLowerInvariant()} {lz.Progress * 100:F0} %" : "idle") + $"  {b.LaserFramesReceived} lines  {b.Laser.Count} pts", false);
        if (_instruments is not null && h.Walker is { } iw)
        {
            _instruments.Show(b.Instruments, iw, now);
            if (_instruments.Warning is { } warn && warn != _warned) Report(warn);
            _warned = _instruments.Warning;
        }
        Set("LOAD", h.Walker is { } lw ? LoadText(lw) : "no mounts", false);
        double charge = r.StrobeReadyAt - now;
        Set("STRB", (charge > 0 ? $"charging {charge:F0} s" : "ready") + $"  flashes {r.StrobeFlashes}" +
                    (h.Walker?.Gun is { } gun ? (gun.Loaded ? $"   gun: {gun.Shells} shell{(gun.Shells == 1 ? "" : "s")}" : "   gun: spent") : ""), false);
        Set("CAM", $"{b.Photos.Count} stills" + (r.Camera?.Last is { } st ? $"  gain {st.Gain:F2}  exp {st.Exposure * 1000:F1} ms" : ""), false);
    }

    /// <summary>What the unit can still drop and fire, with the key for each.</summary>
    private string LoadText(WalkerRobot w)
    {
        var l = w.Params.Loadout;
        var s = new List<string>();
        if (l.Decoys > 0) s.Add($"1 decoy {w.DecoysLeft}");
        if (l.Mines > 0) s.Add($"2 mine {w.MinesLeft}");
        if (l.Flamer is not null) s.Add(w.FlamerSpent ? "3 flame spent" : "3 flame");
        if (l.Siren is not null) s.Add(w.SirenOn ? "4 SIREN ON" : "4 siren");
        if (w.Turret is { } t) s.Add(t.On ? $"5 TURRET {t.Rounds}{(t.Tracking ? " TRACKING" : "")}" : $"5 turret {t.Rounds}");
        if (l.Charges > 0) s.Add($"6 charge {w.ChargesLeft}");
        if (l.Fibre is not null) s.Add(w.Fibre is { Whole: true } line ? $"7 fibre {line.Left:F0} m" : "fibre gone");
        double now = _level.Hopper!.World.Time;
        if (l.Sounder is not null) s.Add(now < w.SounderReadyAt ? $"8 sounder {w.SounderReadyAt - now:F0} s" : "8 sounder");
        if (l.Flashbangs > 0) s.Add($"9 flash {w.FlashbangsLeft}");
        if (l.Launcher is not null) s.Add($"0 grenade {w.GrenadesLeft}");
        if (l.Utility is not null) s.Add(w.PatchDone is double pd ? $"J REPAIR {System.Math.Max(0, pd - now):F0} s" : w.UtilitySpent ? "pack used" : "J repair");
        if (l.Arm is { } arm) s.Add(w.Towing is not null ? "TOWING" : w.ArmJob is { } j ? $"ARM {System.Math.Max(0, j.Done - _level.Hopper!.World.Time):F0} s" : $"arm  basket {w.Carried:F1}/{arm.Basket:F1} kg ({w.CarriedValue:F0})");
        return s.Count == 0 ? "nothing to drop or fire" : string.Join("  ", s);
    }

    private void Set(string key, string value, bool bad, double? bar = null)
    {
        var (label, dash) = _rows[key];
        label.Text = value;
        label.AddThemeColorOverride("font_color", bad ? TerminalStyle.Bad : TerminalStyle.Ink);
        label.AddThemeFontOverride("font", TerminalStyle.FontOf(bad ? TerminalStyle.Type.Button : TerminalStyle.Type.Body));
        if (dash is not null && bar is double k)
        {
            dash.Value = k;
            dash.Colour = bad ? TerminalStyle.Bad : TerminalStyle.Acc;
        }
    }

    /// <summary>Esc: the pause menu over everything; the level (simulation, robot keys) stops while it is open.</summary>
    private void SetPaused(bool paused)
    {
        if (paused == (_pause is not null)) return;
        _level.ProcessMode = paused ? ProcessModeEnum.Disabled : ProcessModeEnum.Inherit;
        Music?.SetPaused(paused);
        if (paused)
        {
            _pause = new Saltopto.Game.Menu.PauseMenu { Career = Career, Levels = Levels, Sounds = Sounds };
            _pause.Resume += () => SetPaused(false);
            _pause.Abandon += () => QuitToMenu?.Invoke();
            AddChild(_pause);
        }
        else
        {
            _pause!.QueueFree();
            _pause = null;
        }
    }

    /// <summary>The stalker loop while a Thing stalks the unit; the attack sting from the moment one commits to an
    /// attack (its hit lands at the Thing's planned contact; a late start skips ahead into the track).</summary>
    private void UpdateTension(HopperDebugView h)
    {
        if (Music is null) return;
        bool stalked = false;
        double? strike = null;
        int attacks = 0;
        foreach (var t in h.Things)
        {
            stalked |= t.State is Saltopto.Sim.Creatures.ThingState.Stalk;
            if (t.StrikeAt is double at && (strike is null || at < strike)) strike = at;
            if (t.Breed.Contact) attacks += t.Attacks;
        }
        double now = h.World.Time;
        // the loop holds a while after the Thing ducks out of the stalk (it is still close; no flicker)
        if (_stalkedUntil - now > 8) _stalkedUntil = -1; // a new session restarted the clock
        if (stalked || strike is not null) _stalkedUntil = now + 8;
        Music.SetStalked(now < _stalkedUntil);
        if (attacks > _attacksHeard) _stingHit = true; // after a hit the sting plays out its tail
        else if (!Music.StingPlaying) _stingHit = false;
        _attacksHeard = attacks;
        if (strike is double s) Music.StartSting(Saltopto.Sim.Creatures.Thing.StrikeLead - (s - now));
        else if (!_stingHit) Music.StopSting(); // called off before the hit
    }

    private void ReadArgs()
    {
        foreach (string a in OS.GetCmdlineUserArgs())
        {
            if (a == "--debug") _openDebug = true;
            else if (a == "--demo-lift") _demoLift = 2; // sets the unit on the lift and rides down (smoke runs)
            else if (a.StartsWith("--walk-off=")) GetTree().CreateTimer(double.Parse(a["--walk-off=".Length..], System.Globalization.CultureInfo.InvariantCulture)).Timeout += () => QuitToMenu?.Invoke(); // leaves the run (smoke runs)
            else if (a == "--demo-mine") // a tripwire's mine goes off next to the unit (smoke runs)
                GetTree().CreateTimer(6).Timeout += () => { if (_level.Hopper is { } hm) hm.World.Blast(hm.Unit.Position + new Saltopto.Sim.Numerics.Vec3(0.4, 0, 0.05), 1, 8); };
            else if (a == "--tab") GetTree().CreateTimer(2).Timeout += () => _level.NextUnit();
            else if (a == "--laser") _laserAt = 2; // start a sweep after 2 s (screenshots)
        }
    }
}
