using System.Collections.Generic;
using System.Linq;
using Godot;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Game.Debug;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Radio;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Robots.Payloads;

namespace LeftBelow.Game.Terminal;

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
    public LeftBelow.Sim.Play.Expedition Run => _level.Run;
    /// <summary>Floor on the maps, all levels together [m²].</summary>
    public double Mapped(LeftBelow.Sim.Play.Site site) => _level.Mapped(site);
    /// <summary>The file with the map of a floor from earlier runs (null: there are none).</summary>
    public System.Func<int, string>? Survey { get; set; }
    public void KeepSurveys(System.Func<int, string> file) => _level.KeepSurveys(file);
    public LeftBelow.Sim.Play.PlaySetup Setup { get; set; } = LeftBelow.Sim.Play.PlaySetup.Default(7);
    /// <summary>The operator abandoned the run from the pause menu.</summary>
    public event System.Action? QuitToMenu;
    /// <summary>The operator wants to save or load.</summary>
    public event System.Action? OpenSaves;
    /// <summary>A run to go on with (set before the view enters the tree).</summary>
    public ResumedRun? Resumed { get; set; }
    /// <summary>Adds the run, as it is now, to a save's parts.</summary>
    public void Save(Dictionary<string, byte[]> parts) => _level.Save(parts);
    /// <summary>Music and ambience (set by Main; null = silent).</summary>
    public LeftBelow.Game.Audio.MusicDirector? Music { get; set; }
    /// <summary>The game's sounds (set by Main; null = silent).</summary>
    public LeftBelow.Game.Audio.SoundBank? Sounds { get; set; }
    /// <summary>The volumes, for the pause menu.</summary>
    public LeftBelow.Game.Audio.AudioLevels? Levels { get; set; }
    private LeftBelow.Game.Audio.UnitAudio _audio = null!;
    private LeftBelow.Game.Audio.Stingers _stingers = null!;
    private LeftBelow.Game.Menu.PauseMenu? _pause;
    private LeftBelow.Game.Menu.NoteReader? _reader;
    /// <summary>Something is open over the terminal, and everything below waits.</summary>
    private bool Halted => _pause is not null || _reader is not null;
    private int _noted = -1, _papers = -1;
    /// <summary>The career the run belongs to, for the notes read before (null: a run of its own).</summary>
    public LeftBelow.Sim.Play.Career? Book { get; set; }
    private readonly AlertBoard _board = new();
    private AlertStrip _alerts = null!;
    private object? _boardOf;

    private LevelDebugView _level = null!;
    /// <summary>The bunker the units are in.</summary>
    public LevelDebugView Level => _level;
    private PhotoMonitor _photos = null!;
    private ModuleBay _bay = null!;
    private DebugPanel _debug = null!;
    private MissionPanel _mission = null!;
    private ReviewPanel _review = null!;
    private LessonPlate _lesson = null!;
    private EscortPlate _escort = null!;
    private VBoxContainer _voice = null!;
    private Panel _curtain = null!;
    private HudPlate _missionPlate = null!;
    private InstrumentPanel? _instruments;
    private string? _warned;
    private double _strain;
    private Label _truthWarning = null!;
    private readonly Dictionary<string, (Label Value, DashBar? Bar)> _rows = new();
    private readonly Dictionary<string, Label> _rowNames = new();
    private double _camFlash;
    private double _telemetryDue;
    private ActionMenuPanel _menu = null!;
    private HandPanel _hand = null!;
    private bool _openDebug;
    private double _laserAt = -1, _demoLift = -1;
    private double _elapsed;
    private int _photosSeen;
    private string _event = "Terminal ready. Awaiting unit";
    private double _eventAt;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect); // the parent is a plain Node: fill the window
        // numbers with a decimal point, whatever the PC's language; the UI is in English
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        ReadArgs();
        _audio = new LeftBelow.Game.Audio.UnitAudio(Sounds);
        AddChild(_audio);
        AddChild(_stingers = new LeftBelow.Game.Audio.Stingers(Sounds) { Name = "Stingers" });

        var ground = new Panel { MouseFilter = MouseFilterEnum.Ignore };
        ground.SetAnchorsPreset(LayoutPreset.FullRect);
        ground.AddThemeStyleboxOverride("panel", TerminalStyle.Box(TerminalStyle.Bg));
        AddChild(ground);

        // the map is the whole screen; everything else floats over it, and only the settings push it up when they are open
        var column = new VBoxContainer();
        column.SetAnchorsPreset(LayoutPreset.FullRect);
        column.AddThemeConstantOverride("separation", 0);
        AddChild(column);
        var mapArea = new Control { ClipContents = true, SizeFlagsVertical = SizeFlags.ExpandFill };
        column.AddChild(mapArea);
        _screen = new SubViewportContainer { Stretch = true, StretchShrink = 2, TextureFilter = TextureFilterEnum.Nearest };
        _screen.SetAnchorsPreset(LayoutPreset.FullRect);
        mapArea.AddChild(_screen);
        var viewport = new SubViewport { HandleInputLocally = true, Msaa3D = Viewport.Msaa.Disabled };
        _screen.AddChild(viewport);
        _level = new LevelDebugView { OperatorView = true, Once = Career, Setup = Setup, Seed = Setup.Seed, Survey = Survey, Resumed = Resumed };
        _level.Rebuilt += AttachSession;
        _level.Arrived += OnArrived;
        viewport.AddChild(_level);

        // left: the unit, the team, the contract, the numbers
        var left = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        left.AddThemeConstantOverride("separation", 6);
        left.SetAnchorsPreset(LayoutPreset.TopLeft);
        (left.OffsetLeft, left.OffsetTop, left.OffsetRight) = (Edge, Edge, Edge + LeftWide);
        mapArea.AddChild(left);
        left.AddChild(_plate = new UnitPlate());
        left.AddChild(_team = new TeamList { Visible = false });
        _team.Chosen += i => { _level.Runner.Settle(); _level.Select(i); };
        _team.Called += i =>
        {
            _level.Runner.Settle();
            if (_level.Hopper is { } led && _level.Known(_level.Run.Team[i]) is { } mate && !ReferenceEquals(led, mate)) led.Call(mate);
        };
        var mission = new HudPlate();
        mission.Content.AddChild(_mission = new MissionPanel());
        left.AddChild(_missionPlate = mission);
        _telemetry = new HudPlate { Visible = false };
        _telemetry.Content.AddChild(BuildTelemetry());
        left.AddChild(_telemetry);

        // right: the camera, the instruments, the legend
        _right = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        _right.AddThemeConstantOverride("separation", 6);
        _right.SetAnchorsPreset(LayoutPreset.TopRight);
        _right.GrowHorizontal = GrowDirection.Begin;
        (_right.OffsetTop, _right.OffsetRight) = (Edge, -Edge);
        mapArea.AddChild(_right);
        _right.AddChild(_escort = new EscortPlate());
        _cam = new HudPlate(4);
        _photos = new PhotoMonitor { Runner = _level.Runner, SizeFlagsVertical = SizeFlags.ExpandFill };
        _photos.NewPhoto += () => _camFlash = 0.25;
        _photos.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _cam.Content.AddChild(_photos);
        _right.AddChild(_cam);
        if (Finds || _level.Run.Team.Any(u => LoadOf(u.Robot).Instruments.Count > 0))
        {
            var ins = new HudPlate();
            ins.Content.AddChild(_instruments = new InstrumentPanel());
            _right.AddChild(ins);
            _instrumentPanel = ins;
        }
        _legend = MapLegend();
        _legend.Visible = false;
        _right.AddChild(_legend);

        // top: heading, under it what is wrong
        _tape = new HeadingTape();
        _tape.SetAnchorsPreset(LayoutPreset.CenterTop);
        _tape.GrowHorizontal = GrowDirection.Both;
        _tape.OffsetTop = Edge;
        mapArea.AddChild(_tape);
        _alerts = new AlertStrip();
        _alerts.SetAnchorsPreset(LayoutPreset.FullRect);
        mapArea.AddChild(_alerts);
        _truthWarning = TerminalStyle.Text("", TerminalStyle.Type.Legend, TerminalStyle.Bad);
        _truthWarning.SetAnchorsPreset(LayoutPreset.CenterTop);
        _truthWarning.GrowHorizontal = GrowDirection.Both;
        _truthWarning.OffsetTop = 84;
        _truthWarning.Visible = false;
        mapArea.AddChild(_truthWarning);

        // bottom: the log, the tools, the switches for the panels
        _log = new LogFeed();
        _log.SetAnchorsPreset(LayoutPreset.BottomLeft);
        _log.GrowVertical = GrowDirection.Begin;
        (_log.OffsetLeft, _log.OffsetTop, _log.OffsetBottom) = (Edge, -Edge, -Edge);
        mapArea.AddChild(_log);
        var tools = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        tools.SetAnchorsPreset(LayoutPreset.BottomWide);
        tools.GrowVertical = GrowDirection.Begin;
        tools.OffsetTop = tools.OffsetBottom = -Edge - 38; // (over the log's and the switches' line: a full bar is wide)
        tools.AddChild(_bar = new HotBar());
        _bar.Used += Press;
        mapArea.AddChild(tools);
        var tabs = new HBoxContainer();
        tabs.AddThemeConstantOverride("separation", 4);
        tabs.SetAnchorsPreset(LayoutPreset.BottomRight);
        tabs.GrowHorizontal = GrowDirection.Begin;
        tabs.GrowVertical = GrowDirection.Begin;
        (tabs.OffsetLeft, tabs.OffsetRight, tabs.OffsetTop, tabs.OffsetBottom) = (-Edge, -Edge, -Edge, -Edge);
        mapArea.AddChild(tabs);
        foreach (var (name, key) in Panels)
        {
            var tab = new RibbonKey($"{key} {name}");
            tab.Pressed += () => Toggle(key);
            tabs.AddChild(tab);
            _tabs[key] = tab;
        }
        _help = new HudPlate { Visible = false };
        _help.SetAnchorsPreset(LayoutPreset.BottomRight);
        _help.GrowHorizontal = GrowDirection.Begin;
        _help.GrowVertical = GrowDirection.Begin;
        (_help.OffsetLeft, _help.OffsetRight, _help.OffsetTop, _help.OffsetBottom) = (-Edge, -Edge, -Edge - 34, -Edge - 34);
        mapArea.AddChild(_help);

        // before the training begins there is nothing but the voice
        _curtain = new Panel { Visible = false };
        _curtain.SetAnchorsPreset(LayoutPreset.FullRect);
        _curtain.AddThemeStyleboxOverride("panel", TerminalStyle.Box(TerminalStyle.Bg));
        mapArea.AddChild(_curtain);
        _lesson = new LessonPlate();
        _lesson.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        _lesson.Next += NextLesson;
        VBoxContainer voice = _voice = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.End }; // (it grows upwards from the tool bar)
        voice.SetAnchorsPreset(LayoutPreset.FullRect);
        voice.OffsetBottom = -Edge - 38 - 72;
        voice.AddChild(_lesson);
        mapArea.AddChild(voice);

        _menu = new ActionMenuPanel(slot => { _level.Runner.Settle(); _level.Hopper?.Choose(slot); });
        mapArea.AddChild(_menu);
        mapArea.AddChild(_hand = new HandPanel());
        _hand.SetAnchorsPreset(LayoutPreset.Center);
        (_hand.GrowHorizontal, _hand.GrowVertical) = (GrowDirection.Both, GrowDirection.Both);
        var reviewBox = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        reviewBox.SetAnchorsPreset(LayoutPreset.FullRect);
        _review = new ReviewPanel(Career);
        reviewBox.AddChild(_review);
        mapArea.AddChild(reviewBox);
        _debug = new DebugPanel(_level);
        _debug.SetAnchorsPreset(LayoutPreset.TopLeft);
        (_debug.OffsetLeft, _debug.OffsetTop) = (Edge * 2 + LeftWide, 110);
        mapArea.AddChild(_debug);
        _debug.Visible = _openDebug;

        _bay = new ModuleBay { Runner = _level.Runner, Matching = _level.Matching, Visible = false };
        column.AddChild(_bay);
        foreach (char c in _openPanels) Toggle("F" + c);
        Resized += Fit;
        Fit();
        AttachSession();
    }

    /// <summary>A transmitter is looked for: the units say how strong they hear it.</summary>
    private bool Finds => Setup.Kind == LeftBelow.Sim.Missions.JobKind.Signal;
    private static string PhaseName(LeftBelow.Sim.Firmware.HopPhase p) => p switch
    {
        LeftBelow.Sim.Firmware.HopPhase.Locked => "standing", LeftBelow.Sim.Firmware.HopPhase.Compress => "landing", LeftBelow.Sim.Firmware.HopPhase.Push => "taking off",
        LeftBelow.Sim.Firmware.HopPhase.Flight => "in the air", _ => "down",
    };

    private static LeftBelow.Sim.Robots.Payloads.Loadout LoadOf(IRobot r) => r is WalkerRobot w ? w.Params.Loadout : r is LeftBelow.Sim.Robots.Hopper h ? h.Params.Loadout : new();

    private const int Edge = 12, LeftWide = 300;
    /// <summary>The panels that can be put away, with their keys.</summary>
    private static readonly (string Name, string Key)[] Panels = { ("MODULES", "F6"), ("TELEMETRY", "F7"), ("LEGEND", "F8"), ("KEYS", "F9") };
    private readonly Dictionary<string, RibbonKey> _tabs = new();
    private SubViewportContainer _screen = null!;
    private UnitPlate _plate = null!;
    private TeamList _team = null!;
    private HudPlate _telemetry = null!, _cam = null!, _help = null!;
    private VBoxContainer _right = null!;
    private Control _legend = null!;
    private HeadingTape _tape = null!;
    private readonly System.Collections.Generic.List<(string Name, double Bearing, double Away, double Spread)> _targetsNow = new();
    private readonly System.Collections.Generic.HashSet<string> _presumed = new();
    private LogFeed _log = null!;
    private HotBar _bar = null!;
    private bool _bigCam;
    private string _openPanels = "";

    private void Toggle(string key)
    {
        Control p = key switch { "F6" => _bay, "F7" => _telemetry, "F8" => _legend, _ => _help };
        p.Visible = !p.Visible;
        _tabs[key].Shown = p.Visible ? RibbonKey.State.On : RibbonKey.State.Off;
    }

    /// <summary>The camera takes a good quarter of the window, or half of it when enlarged.</summary>
    private void Fit()
    {
        float w = Mathf.Clamp(Size.X * (_bigCam ? 0.5f : 0.27f), 340, 1100);
        // (the arm's picture: as large as the window lets it, clear of the bars above and below)
        float tall = Mathf.Clamp(Size.Y * 0.66f, 300, 980);
        _hand.CustomMinimumSize = new Vector2(Mathf.Min(tall * 1.18f, Size.X * 0.56f), tall);
        _right.OffsetLeft = -Edge - w;
        _cam.CustomMinimumSize = new Vector2(w, w * 0.75f + 62);
        _right.OffsetTop = _bigCam && _escort.Visible ? Edge + 44 : Edge; // (under the compass)
        _voice.OffsetRight = 0;
        if (_instrumentPanel is { } scope) scope.Visible = !_escort.Visible; // (no room for it under two pictures)
        if (!_escort.Visible) return;
        // (the drone's picture has to be looked at while driving: more of the window, and the unit's own camera under it)
        w = Mathf.Clamp(Size.X * (_bigCam ? 0.46f : 0.36f), 340, 1100);
        _right.OffsetLeft = -Edge - w;
        _voice.OffsetRight = -Mathf.Max(0, w - 200); // (what is said stands beside the pictures, not on them)
        _escort.CustomMinimumSize = new Vector2(w, Mathf.Min(w * 0.68f, Size.Y * 0.62f));
        _cam.CustomMinimumSize = new Vector2(w, Size.Y * 0.32f);
    }

    /// <summary>The operator has read what the instructor said.</summary>
    private void NextLesson()
    {
        _level.Runner.Settle();
        _level.Hopper?.Mission.Next();
    }

    /// <summary>A tool on the bar was clicked: the same as its key.</summary>
    private static void Press(string key)
    {
        bool shift = key.StartsWith("S+");
        if (shift) key = key[2..];
        Key k = key switch { "ESC" => Key.Escape, _ when key[0] is >= '0' and <= '9' => Key.Key0 + (key[0] - '0'), _ => Key.A + (key[0] - 'A') };
        foreach (bool down in new[] { true, false }) Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = down, ShiftPressed = shift });
    }

    /// <summary>Floating legend for the map's height bands (workspace colours).</summary>
    private Control MapLegend()
    {
        var p = new HudPlate();
        var v = new GridContainer { Columns = 3 };
        v.AddThemeConstantOverride("h_separation", 14);
        v.AddThemeConstantOverride("v_separation", 2);
        p.Content.AddChild(TerminalStyle.Text("ELEVATION / MARKERS", TerminalStyle.Type.Micro, TerminalStyle.Acc));
        string[] names = { "floor", "< 0.4 m", "< 1.0 m", "< 1.8 m", "above" };
        for (int i = 0; i < names.Length; i++) v.AddChild(Swatch(BaseMapView.WorkspaceBands[i], names[i]));
        v.AddChild(Swatch(BaseMapView.WorkspaceRobot, "unit"));
        v.AddChild(Swatch(RadioPathView.Good, "radio path"));
        v.AddChild(Swatch(HopperDebugView.MovingColour, "motion"));
        if (Setup.Mates.Count > 0) v.AddChild(Swatch(HopperDebugView.UnitColour, "team"));
        v.AddChild(Swatch(EchoView.Colour, "sonar"));
        v.AddChild(Swatch(InstrumentMarksView.ColourOf(MarkKind.Sound), "acoustic"));
        v.AddChild(Swatch(InstrumentMarksView.ColourOf(MarkKind.Dose), "radiation"));
        v.AddChild(Swatch(InstrumentMarksView.ColourOf(MarkKind.Gas), "gas"));
        v.AddChild(Swatch(InstrumentMarksView.ColourOf(MarkKind.Magnetic), "magnetic"));
        if (Finds) v.AddChild(Swatch(InstrumentMarksView.ColourOf(MarkKind.Beacon), "signal"));
        if (Setup.Anybody(o => o.Loadout.Arm is not null))
        {
            v.AddChild(Swatch(InstrumentMarksView.ColourOf(MarkKind.Salvage), "salvage"));
            v.AddChild(Swatch(InstrumentMarksView.ColourOf(MarkKind.Door), "door"));
        }
        p.Content.AddChild(v);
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
        var both = new VBoxContainer();
        both.AddThemeConstantOverride("separation", 3);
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
        return both;
    }

    /// <summary>The keys that do something on this unit.</summary>
    private Control Keys(LeftBelow.Sim.Play.TeamUnit unit)
    {
        var row = new GridContainer { Columns = 3 };
        row.AddThemeConstantOverride("h_separation", 14);
        row.AddThemeConstantOverride("v_separation", 4);
        var keys = new List<(string, string)>();
        if (unit.Outfit is { } o)
        {
            keys.AddRange(new[] { ("WASD", "move"), ("Q/E", "turn"), ("SHIFT", "slow") });
            if (o.Chassis is QuadrupedParams or HeavyParams or LeftBelow.Sim.Robots.Locomotion.StepperParams) keys.Add(("CTRL", "force"));
            // what the same keys do differs with the undercarriage
            if (o.Chassis is QuadrupedParams or HeavyParams) keys.AddRange(new[] { ("G", "gait"), ("H", "raise"), ("SPACE", "rear") });
            else if (o.Chassis is LeftBelow.Sim.Robots.Locomotion.ScoutParams) keys.Add(("H", "land"));
            else if (o.Chassis is LeftBelow.Sim.Robots.Locomotion.StepperParams) keys.Add(("H", "raise"));
            keys.AddRange(new[] { ("C", "spin"), ("X", "relay"), ("N", "return") });
            if (o.Chassis is LeftBelow.Sim.Robots.Locomotion.ScoutParams) keys.Add(("I", "explore"));
            if (o.Shotgun is not null) keys.Add(("K K", "fire"));
        }
        else keys.AddRange(new[] { ("WASD", "move"), ("SPACE", "hop"), ("Q/E", "turn"), ("C", "spin"), ("X", "relay") });
        if (unit.Robot.StrobeRange > 0) keys.Add(("L", "strobe"));
        if (unit.Robot is LeftBelow.Sim.Robots.Hopper { Laser: not null }) keys.Add(("Z", "laser"));
        if (Setup.Return || Setup.Floors > 1) keys.Add(("U", "lift"));
        keys.Insert(3, ("R", "actions"));
        if (unit.Robot is WalkerRobot { Params.Loadout.Arm: not null }) keys.Insert(4, ("B", "basket"));
        if (unit.Robot is WalkerRobot { Params.Loadout.Arm: { Hand.Tools.Count: > 1 } many }) keys.Insert(5, ($"1 TO {many.Hand.Tools.Count}", "tool, with the arm out"));
        if (_level.Run.Team.Count > 1) keys.AddRange(new[] { ("TAB", "unit"), ("F", "follow me") });
        if (unit.Kind.Berths > 0 || unit.Kind.Rides) if (_level.Run.Team.Any(o => o.Kind.Berths > 0) && _level.Run.Team.Any(o => o.Kind.Rides)) keys.Add(("O", "carry"));
        keys.AddRange(new[] { ("PGUP/DN", "tilt"), ("BKSP", "erase 5 s"), ("HOME", "master map"), ("Y", "mute"), ("SHIFT+F", "map mode"), ("F1", "truth"), ("F2", "map"), ("F11", "top view: zones, align map"), ("F3", "scanlines"), ("F4", "raster"), ("F5", "dots"), ("F10", "enlarge camera"), ("F12", "debug") });
        if (!Career) keys.Insert(keys.Count - 8, ("T", "restart"));
        keys.InsertRange(0, new[] { ("RIGHT CLICK", "go there"), ("LEFT DRAG", "turn map"), ("WHEEL", "zoom") });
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
        _plate.Head($"{h.Member.Kind.Code} {(h.Member.Name ?? h.Member.Kind.Name).ToUpperInvariant()}", _level.Run.Floors > 1 ? $"LEVEL {h.Site.Floor + 1}" : "");
        if (_instrumentPanel is not null) _instrumentPanel.Visible = Finds || LoadOf(h.Unit).Instruments.Count > 0;
        _keys?.QueueFree();
        _keys = Keys(h.Member);
        _help.Content.AddChild(_keys);
        Report(h.Unit.ResetCount > 0 && h.World.Time > 1 ? $"{h.Member.Kind.Code} selected" : h.Mission.Final ? "Unit online. " + h.Mission.Kind switch
            {
                LeftBelow.Sim.Missions.JobKind.Cabinet => "Locate cabinet, " + h.Mission.Hint,
                LeftBelow.Sim.Missions.JobKind.Recover => "Locate disabled unit, " + h.Mission.Hint,
                LeftBelow.Sim.Missions.JobKind.BlackBox => "Locate flight recorder, " + h.Mission.Hint,
                LeftBelow.Sim.Missions.JobKind.Power => "First breaker " + h.Mission.Hint,
                LeftBelow.Sim.Missions.JobKind.Survey => "Map this level",
                LeftBelow.Sim.Missions.JobKind.Evidence => "Photograph one hostile",
                LeftBelow.Sim.Missions.JobKind.Signal => "Follow signal strength",
                LeftBelow.Sim.Missions.JobKind.Training => "Training site. Nothing lives here",
                LeftBelow.Sim.Missions.JobKind.Lab => "Test lab. Drive up, then R. TAB: other arms",
                LeftBelow.Sim.Missions.JobKind.Clear => "Disable all hostiles on this level. Ammunition at entry",
                _ => "No contract",
            } + (h.Site.Mains ? ". Mains on" : ". Mains off") : "Unit online. Lift down " + h.Mission.Hint + (h.Site.Mains ? ". Mains on" : ". Mains off"));
        if (!LoadOf(h.Unit).Has(LeftBelow.Sim.Robots.Payloads.InstrumentKind.Microphone)) Report("No microphones, no sound"); // (or it looks like a fault)
    }

    private Control? _instrumentPanel, _keys;
    private LeftBelow.Sim.Play.LiftUse _offered;

    private void OnArrived(LeftBelow.Sim.Play.TeamUnit u)
    {
        Report($"{u.Kind.Code} on level {u.Site.Floor + 1}. Weak signal down the shaft");
    }

    private int _callsFrom;

    /// <summary>Says once that there is one call sign too many on the network, and once that there is not.</summary>
    private void CallsIn(HopperDebugView h)
    {
        int now = h.Station.Stray is { } s && h.World.Time - s.At < 6 ? s.Call.Number : 0;
        if (now == _callsFrom || (_callsFrom < 0 && now == 0)) return;
        int was = _callsFrom;
        _callsFrom = now;
        int ours = _level.Run.Team.Count(u => !u.Out && !u.Lost);
        if (now != 0) { Report("UNKNOWN connected to network"); _audio.Did("still_in"); _disturbed = 1; }
        else if (was != 0) { Report("UNKNOWN disconnected"); _disturbed = 0.7; }
    }

    private double _disturbed, _burstAt;
    private ShaderMaterial? _glitch;

    /// <summary>The map while UNKNOWN is on the network: torn when it comes and goes, and in short bursts as long as it stays.</summary>
    private void Disturb(double delta)
    {
        if (_callsFrom != 0 && _elapsed > _burstAt)
        {
            uint n = (uint)(_elapsed * 7) * 2654435761u; // (looks only: nothing depends on it)
            _burstAt = _elapsed + 0.5 + (n >> 16) % 1900 / 1000.0;
            _disturbed = System.Math.Max(_disturbed, 0.25 + (n >> 8) % 100 / 180.0);
        }
        _disturbed = System.Math.Max(_callsFrom != 0 ? 0.05 : 0, _disturbed - delta * 1.1);
        _screen.Material = _disturbed > 0.01 ? _glitch ??= Glitch.Make() : null; // (costs nothing when it is off)
        if (_disturbed <= 0.01) return;
        _glitch!.SetShaderParameter("amount", _disturbed);
        _glitch.SetShaderParameter("clock", _elapsed % 600);
    }

    private bool _atGrate;
    private int _grates;

    /// <summary>Tells the operator once when the unit stands on the lift or at the way in.</summary>
    private void OfferLift(HopperDebugView h)
    {
        var now = h.Present ? _level.Run.Offers(h.Member) : LeftBelow.Sim.Play.LiftUse.None;
        bool grate = h.Present && LeftBelow.Sim.Play.Expedition.AtGrate(h.Member);
        if (grate && !_atGrate) Report(_grates++ == 0 ? "Grate locked from outside. Nothing leaves unescorted. Extraction: U" : "Grate still locked. Extraction: U");
        _atGrate = grate;
        if (now == _offered) return;
        _offered = now;
        if (h.World.Time < 3) return;
        if (now == LeftBelow.Sim.Play.LiftUse.Down) Report("Freight lift. Descend: U");
        else if (now == LeftBelow.Sim.Play.LiftUse.Up) Report("Freight lift. Ascend: U");
        else if (now == LeftBelow.Sim.Play.LiftUse.Out && Setup.Return) Report("Entry. Deliver salvage, swap battery: U");
    }

    private void Report(string text)
    {
        if (text != _event || _elapsed - _eventAt > 3)
        {
            double t = _level.Hopper?.World.Time ?? 0;
            _log.Add($"{(int)t / 60:00}:{(int)t % 60:00}", text, Wrong(text));
        }
        _event = text;
        _eventAt = _elapsed;
    }

    private static readonly string[] Trouble = { "lost", "down", "destroyed", "UNKNOWN", "Impact", "failed", "overload", "Detonation", "snagged", "contact", "cut,", "Multiple" };

    private static bool Wrong(string text) => System.Array.Exists(Trouble, w => text.Contains(w));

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
            case Key.Enter or Key.KpEnter when _lesson.Visible && _level.Hopper?.Mission.Waits == true:
                NextLesson();
                break;
            case Key.Y:
                _board.Silence();
                Report("Alarms muted");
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
            case Key.F6 or Key.F7 or Key.F8 or Key.F9:
                Toggle(key.Keycode.ToString());
                break;
            case Key.F10:
                _bigCam = !_bigCam;
                Fit();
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

    public void Twist() => _level.Hopper?.Twist();

    private double _late;
    private double _demoHand = -1;
    private int _demoStep;

    /// <summary>The unit stands askew before a breaker, takes its grip and leads it up as far as asked.</summary>
    private void DemoHand(HopperDebugView h)
    {
        if (h.Walker is not { } w || h.Mission.Switches.Count == 0) return;
        LeftBelow.Sim.Levels.SwitchLever l = h.Mission.Switches[0].Lever;
        _hand.Scripted = true;
        if (_demoStep == 0 && h.World.Time > 1.5)
        {
            var front = LeftBelow.Sim.Numerics.Vec3.Cross(LeftBelow.Sim.Numerics.Vec3.UnitZ, l.Across);
            double yaw = System.Math.Atan2(-front.Y, -front.X) + 0.35;
            h.World.Place(w, new LeftBelow.Sim.Numerics.Vec2(l.Grip.X - 0.25 * System.Math.Cos(yaw), l.Grip.Y - 0.25 * System.Math.Sin(yaw)), yaw);
            _demoStep = 1;
        }
        else if (_demoStep == 1 && h.World.Time > 3) { h.TakeArm(); if (w.Hand is not null) _demoStep = 2; }
        else if (_demoStep == 2 && w.Hand is { Out: >= 1 } hand)
        {
            bool near = (hand.Tip - l.Grip).Length < 0.03 || hand.Holding is not null;
            h.LeadHandTo(l.Grip + (hand.Holding is not null ? l.Way * (l.Travel < _demoHand ? 0.05 : 0.012) : LeftBelow.Sim.Numerics.Vec3.Zero), near && _demoHand > 0);
        }
    }

    /// <summary>What a practised hand is to show (a kind of <see cref="LeftBelow.Sim.Work.WorkPiece"/>), and after how many steps it stops.</summary>
    private (string Kind, double Steps)? _demoWork;
    private LeftBelow.Sim.Work.PractisedHand? _practised;

    /// <summary>The unit in front stands before a piece of work of the lab, and somebody who knows how sets about it.</summary>
    private void DemoWork(HopperDebugView h, string kind, double steps)
    {
        if (h.Walker is not { } w) return;
        if (kind == "cut" && _demoStep == 0 && h.World.Time > 1.5) _demoStep = FaceWall(h, w) ? 1 : 0;
        if (h.Site.Level.Terrain.Furnishings.Find(f => f.Name == kind) is { } thing)
        {
            // (a prop is cut across at slants, one above the other, before the eyes of the unit)
            var out_ = LeftBelow.Sim.Numerics.Mat3.FromYawPitchRoll(thing.Yaw, 0, 0) * LeftBelow.Sim.Numerics.Vec3.UnitY;
            var side = new LeftBelow.Sim.Numerics.Vec3(-out_.Y, out_.X, 0);
            if (_demoStep > 0)
            {
                // (one every second and a half, to be seen)
                if (_demoStep > steps || h.World.Time < 1.5 + 1.5 * _demoStep) return;
                int i = _demoStep++;
                h.World.CutThrough(thing.At + out_ * 1.5 + LeftBelow.Sim.Numerics.Vec3.UnitZ * (0.45 * i), side + LeftBelow.Sim.Numerics.Vec3.UnitZ * (0.4 * i), out_ * -1, 2, 2.5);
                GD.Print($"demo: {kind} in {h.World.Pieces().Count()} pieces");
                return;
            }
            _demoStep = 1;
            h.World.Place(w, new LeftBelow.Sim.Numerics.Vec2(thing.At.X + 2.2 * out_.X, thing.At.Y + 2.2 * out_.Y), System.Math.Atan2(-out_.Y, -out_.X));
            return;
        }
        if (h.World.Works.LastOrDefault(p => kind == "cut" ? p.Plain : !p.Plain && (p.Kind == kind || p.Name == kind)) is not { } p)
        {
            // (a wall becomes a piece of work once an arm is out before it)
            if (kind == "cut" && _demoStep == 1 && h.World.Time > 3 && w.Hand is null) h.TakeArm();
            return;
        }
        if (kind == "cut" && _demoStep == 1 && w.Hand is not null) { _demoStep = 2; _practised = new(w, p); }
        _hand.Scripted = true;
        if (_demoStep == 0 && h.World.Time > 1.5)
        {
            var o = p.Turn * LeftBelow.Sim.Numerics.Vec3.UnitY;
            double front = kind switch { "wall" => 0.06 + 0.24, "circuit" => 0.055 + 0.13, "letter" => 0.18, "cabinet" => 0.5, _ when p.Service => 0.12, _ => LeftBelow.Sim.Work.WorkKinds.Footprint(kind).Front + 0.16 } + w.Params.Chassis.BodySize.X / 2;
            double yaw = System.Math.Atan2(-o.Y, -o.X);
            h.World.Place(w, new LeftBelow.Sim.Numerics.Vec2(p.At.X - front * System.Math.Cos(yaw), p.At.Y - front * System.Math.Sin(yaw)), yaw + 0.12);
            _demoStep = 1;
        }
        else if (_demoStep == 1 && h.World.Time > 3) { h.TakeArm(); if (w.Hand is not null) { _demoStep = 2; _practised = new(w, p); } }
        else if (_demoStep == 2 && w.Hand is { Out: >= 1 } hand)
        {
            var (done, _) = p.Count;
            double share = p.Joints.Where(j => !j.Done).Select(j => j.Share).DefaultIfEmpty(0).Max();
            if (done + 0.99 * share < steps) _practised!.Step(h.World.Time);
            h.PickTool(hand.Tool);
        }
    }

    /// <summary>The unit stands before the nearest wall of the building that its saw gets through.</summary>
    private static bool FaceWall(HopperDebugView h, LeftBelow.Sim.Robots.Walkers.WalkerRobot w)
    {
        var from = w.Position;
        for (double r = 0; r < 12; r += 0.25)
            for (int k = 0; k < 4 + (int)(r * 16); k++)
            {
                double a = k * System.Math.Tau / (4 + (int)(r * 16));
                var p = new LeftBelow.Sim.Numerics.Vec2(from.X + r * System.Math.Cos(a), from.Y + r * System.Math.Sin(a));
                if ((h.Site.Level.NearestWalked(p) - p).Length > 0.01) continue;
                // (in sight of the antenna: without a link nobody leads an arm)
                var antenna = new LeftBelow.Sim.Numerics.Vec3(h.Site.Level.Base.X, h.Site.Level.Base.Y, 0.3);
                var sight = new LeftBelow.Sim.Numerics.Vec3(p.X, p.Y, 0.3) - antenna;
                if (!h.Link.Ideal && h.Site.Level.Terrain.RayAll(antenna, sight.Normalized(), sight.Length, null) is not null) continue;
                for (int q = 0; q < 4; q++)
                {
                    h.World.Place(w, p, q * System.Math.PI / 2);
                    if (h.World.WallBefore(w) is not { Blind: false } s) continue;
                    double front = (s.Face with { Z = w.Position.Z } - w.Position).Length - 0.39 - w.Params.Chassis.BodySize.X / 2; // (far enough for the arm not to be folded up)
                    h.World.Place(w, new LeftBelow.Sim.Numerics.Vec2(p.X + front * System.Math.Cos(q * System.Math.PI / 2), p.Y + front * System.Math.Sin(q * System.Math.PI / 2)), q * System.Math.PI / 2);
                    if (h.World.WallBefore(w) is not { Blind: false }) continue;
                    GD.Print($"demo: before the wall at {w.Position.X:F2} {w.Position.Y:F2}, {q * 90} deg");
                    return true;
                }
            }
        return false;
    }

    public override void _Process(double delta)
    {
        _elapsed += delta;
        _late += delta;
        Disturb(delta);
        if (_level.Runner.Busy) return; // (all of this reads the simulation: with the next picture)
        (delta, _late) = (_late, 0);
        using var _ = Perf.Of("terminal");
        HopperDebugView? h = _level.Hopper;
        if (h is null) return;
        ShowNote();
        if (_pause is null) UpdateMusic(h, delta); // (it goes on while a letter is read)
        _audio.Update(h, !Halted ? delta : 0);
        _stingers.Covered = Music is { Storms: true };
        _stingers.Update(h, !Halted ? delta : 0);
        if (h.MapView is { Colours: not BaseMapView.Palette.Workspace } mv) mv.Colours = BaseMapView.Palette.Workspace;
        if (!Halted) UpdateAlerts(h);
        _photos.Attach(h.Station);
        _photos.Fitted = h.Unit.Modules.Camera is not null;
        _cam.Visible = _photos.Fitted && !h.HandOut; // (without one the map has the room)
        _photos.Sights(Sights(h.Walker));
        _photos.Arm = h.Walker?.Params.Loadout.Arm;
        _bay.Attach(h);
        if (_bay.TakeReport() is { } r) Report(r);
        if (h.CommandReport is { } rr) { Report(rr); h.CommandReport = null; }
        if (_level.Run.TakeNews() is { } news)
        {
            Report(news);
            Sounds?.Play("ui_confirm", -12);
        }
        _debug.Apply(h);
        _menu.Show(h);
        if (_demoHand >= 0) DemoHand(h);
        if (_demoWork is { } demo) DemoWork(h, demo.Kind, demo.Steps);
        _hand.Update(h, Halted || h.Paused, delta);
        _mission.Show(h.Mission, _level.Run, h.Site.Floor);
        _lesson.Show(h.Mission, !Halted ? delta : 0);
        _plate.Visible = !h.Mission.Held; // (nothing of it runs yet: "no link" would look like a fault)
        _curtain.Visible = h.Mission.Now is { Id: "hello" };
        _missionPlate.Visible = h.Mission.Kind != LeftBelow.Sim.Missions.JobKind.Training || h.Mission.Objectives.Count > 0;
        bool filmed = _escort.Visible;
        _escort.Follow(h, _level, delta);
        if (filmed != _escort.Visible) Fit();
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
            var known = new UnitReadings(now - h.Link.LastAckTime < 0.5, h.Link.PacketErrorRate, h.Link.RelaysLeft, r.Battery.Soc, r.Integrity, r.Fallen && r.Limp is not { Folds: true }, r.Trapped)
                { Challenged = r.Radio?.Challenge is { } ask && now - ask.Heard < 1 ? System.Math.Max(0, ask.FireAt - now) : null };
            if (_board.Update(now, known, h.Station.Instruments) is { } cue) _audio.Alarm(cue);
        }
        _alerts.Show(_board.Active, _elapsed);
    }

    private int _eventsSeen;
    private bool _wasDestroyed;
    private bool _wasFallen, _wasTrapped, _wasLinked = true;
    private int _hitsSeen;
    private bool _spinAsked;
    private LeftBelow.Sim.Firmware.RecoveryState? _recoverySeen;
    private LeftBelow.Sim.Firmware.PilotState? _pilotSeen;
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
        }
        bool linked = h.World.Time - h.Link.LastAckTime < 0.5;
        if (linked != _wasLinked && h.World.Time > 2) Report(linked ? "Link restored" : h.Link.Down ? $"Network overload. Restart in {h.Link.DownUntil - h.World.Time:F0} s" : "Link lost. Buffering on unit");
        else if (h.Link.Strain > 0.3 && _strain <= 0.3) Report("Channel overload. Reduce data rate");
        _strain = h.Link.Strain;
        _wasLinked = linked;
        if (r.Fallen && !_wasFallen) Report(r.Limp is { Folds: true } ? "Unit on standby. Deep sleep or stand up: R" : r.Limp is not null ? "Unit in tow" : h.Walker is not null ? "Unit down. Self-righting" : "Unit down");
        _wasFallen = r.Fallen;
        if (r.Trapped && !_wasTrapped) Report(h.Walker is not null ? "Unit snagged in rebar pit" : "Leg snagged in rebar pit");
        _wasTrapped = r.Trapped;
        // what the unit itself feels: its own shock sensor and its own restarts
        for (; _eventsSeen < h.World.Events.Count; _eventsSeen++)
        {
            var ev = h.World.Events[_eventsSeen];
            double away = (ev.At - r.Position).Length;
            if (ev.Kind == "tripwire" && away < 2) Report("Tripwire contact");
            else if (ev.Kind is "blast" or "breach") Report(away < 4 ? "Detonation, close" : "Detonation, distant");
            else if (ev.Kind == "collapse" && away < 8) Report("Structure collapsed nearby. Path may be open");
            else if (ev.Kind == "crack" && away < 4) Report("Ceiling giving way overhead");
            else if (ev.Kind is "ceiling_fall" or "duct_fall" && away < 8) Report(away < 0.9 ? "Hit by falling debris" : ev.Kind == "duct_fall" ? "Air duct came down nearby" : "Ceiling came down nearby");
            else if (ev.Kind == "sentry_challenge" && away < 9) Report("IFF challenge received. No valid reply on file");
            else if (ev.Kind == "sentry_lost" && away < 12 && r.Radio?.Challenge is { } asked && ev.Time - asked.Heard < 4) Report("Sentry lost track");
            else if (ev.Kind == "zap" && away < 0.6) Report("Electric shock. Standing water is live");
            else if (ev.Kind == "steam" && away < 2) Report("Steam discharge");
            else if (ev.Kind == "upset") Report("Unit rebooted. Memory corruption");
        }
        if (r.Integrity <= 0 && !_wasDestroyed) Report("Unit destroyed");
        _wasDestroyed = r.Integrity <= 0;
        if (h.Station.SpinWanted && !_spinAsked) Report("Known area. Scan spin (C) to re-anchor");
        _spinAsked = h.Station.SpinWanted;
        var rs = h.Robot?.Recovery?.State;
        if (rs != _recoverySeen && _recoverySeen is not null)
            Report(rs switch
            {
                LeftBelow.Sim.Firmware.RecoveryState.Retracing => "Link lost. Backtracking",
                LeftBelow.Sim.Firmware.RecoveryState.Exhausted => "End of track, no link. Holding",
                _ => "Link restored. Holding",
            });
        _recoverySeen = rs;
        var ps = h.Walker?.Pilot?.State;
        if (ps != _pilotSeen && _pilotSeen is not null && ps is not null)
            Report(ps switch // (an order done or taken over: the explorer says so)
            {
                LeftBelow.Sim.Firmware.PilotState.ToSignal => "Link lost. Backtracking",
                LeftBelow.Sim.Firmware.PilotState.Home => "Returning to start. Cancel: N",
                LeftBelow.Sim.Firmware.PilotState.Lost => "Backtrack blocked, no link. Holding",
                _ when _pilotSeen == LeftBelow.Sim.Firmware.PilotState.ToSignal => "Link restored. Holding",
                _ when _pilotSeen == LeftBelow.Sim.Firmware.PilotState.Home => "Return ended",
                _ => _event,
            });
        _pilotSeen = ps;
        int hits = System.Linq.Enumerable.Sum(h.Things, t => t.Breed.Contact ? t.Attacks : 0), bites = System.Linq.Enumerable.Sum(h.Things, t => t.Breed.Mind == LeftBelow.Sim.Creatures.Mind.Swarm ? t.Attacks : 0);
        if (hits > _hitsSeen) Report("Impact. Radio down");
        else if (bites > _bitesSeen && h.World.Time > _bittenAt + 6)
        {
            _bittenAt = h.World.Time;
            Report("Multiple contacts on hull. Strobe: L");
        }
        (_hitsSeen, _bitesSeen) = (hits, bites);
        if (h.Paused && !_pauseSaid && _level.Run.Result == LeftBelow.Sim.Missions.MissionResult.Running) Report(Resumed is null ? "Paused" : "Run restored. Paused, resume with P");
        _pauseSaid = h.Paused;
        if (!h.Paused) Resumed = null; // (seen)
    }

    private bool _pauseSaid;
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

        ShowUnit(h, linked);
        ShowTools(h);
        ShowTeam(h);
        var known = b.LastFrame is PlacedFrame lf ? lf.Position : default;
        LeftBelow.Sim.Numerics.Vec2 home = h.Level.Spawn;
        double hx = home.X - known.X, hy = home.Y - known.Y, away = System.Math.Sqrt(hx * hx + hy * hy);
        if (b.LastFrame is PlacedFrame at) _tape.Show(90 - Mathf.RadToDeg(at.Attitude.Yaw), away > 1.5 ? (90 - Mathf.RadToDeg(System.Math.Atan2(hy, hx)), away) : null);
        _targetsNow.Clear();
        foreach (LeftBelow.Sim.Missions.ObjectiveMark goal in _level.Run.Told(h.Site))
        {
            double mx = goal.Center.X - known.X, my = goal.Center.Y - known.Y, off = System.Math.Sqrt(mx * mx + my * my);
            if (goal.Name != "ENTRY") _targetsNow.Add((goal.Name, 90 - Mathf.RadToDeg(System.Math.Atan2(my, mx)), off, !goal.Rough ? 0 : off > goal.Area ? Mathf.RadToDeg(System.Math.Asin(goal.Area / off)) : 180));
            string key = $"{h.Site.Floor} {goal.Name}";
            if (goal.Rough) _presumed.Add(key);
            else if (_presumed.Remove(key)) Report($"Located: {goal.Name.ToLowerInvariant()}");
        }
        int papers = _level.Run.Noted.Count;
        foreach (LeftBelow.Sim.Play.Site? s in _level.Run.Sites) if (s is not null) papers += _level.Run.NotesSeen(s).Count;
        if (papers > _papers && _papers >= 0) Report("Note in view. Scan it from close up: R");
        _papers = papers;
        _targetsNow.Sort((a, b) => a.Away.CompareTo(b.Away));
        _tape.Targets(_targetsNow);

        double soc = r.Battery.Soc;
        Set("BATT", $"{soc * 100:F1} %  {r.Battery.Voltage:F2} V  {r.Power.Total:F2} W", soc < 0.15, soc);
        Set("LINK", (linked ? $"{l.Rssi:F0} dBm" + (l.PacketErrorRate >= 0.005 ? $"  loss {l.PacketErrorRate * 100:F0} %" : "") : l.Down ? $"network down {l.DownUntil - now:F0} s" : "no ack") + (l.Wired ? "  fibre" : l.ViaWired ? "  via tethered unit" : l.ViaMate is { } on ? $"  via {h.NameOf(on.Link)}" : l.ViaShared ? "  via team relay" : l.Via > 0 ? $"  via R{l.Via}" : "") + $"  {l.RelaysLeft} left", !linked, (l.Rssi + 100) / 60);
        Set("AIR", $"{l.Load * 100:F0} % of channel  queue {l.Queued}  {l.Throughput:F0} kbit/s", l.Load > 0.9 || l.Queued > 200);
        if (h.Walker is { } wk)
        {
            Set("UNIT", r.Limp is { Folds: true } folded ? Folded(folded) : r.Limp?.By is not null ? r.Integrity <= 0 ? "destroyed, in tow" : "in tow" : r.Integrity <= 0 ? "destroyed" : r.Integrity < 1 && !r.Fallen && !r.Trapped ? $"damaged {(1 - r.Integrity) * 100:F0} %  {wk.Drive.Status}" : r.Trapped ? "snagged" : r.Fallen ? "down, self-righting" : wk.Drive.Status, (r.Fallen && r.Limp is not { Folds: true }) || r.Trapped || wk.Drive.Stalled);
            _rowNames["GOTO"].Text = "NAV";
            if (wk.Laser is null or { Busy: false }) Set("LASR", wk.Lidar is { } ld
                ? (ld.Params.On && r.Limp is null ? $"lidar {ld.Params.SendRate:F0} pts/s" : "lidar off") + $"  {b.LidarPacketsReceived} pkts  {b.Laser.Count} pts"
                : "not fitted", false);
            if (wk.Laser is { } wl && (wl.Busy || wk.Lidar is null)) Set("LASR", LaserLine(wl, b), false);
            Set("GOTO", h.NavLine + $"  kalman ±{wk.Estimator.PositionSigma * 100:F0} cm ±{Mathf.RadToDeg(wk.Estimator.YawSigma):F1}°", false);
        }
        else if (h.Robot is { } hp)
        {
            _rowNames["GOTO"].Text = "GOTO";
            Set("UNIT", r.Limp is { Folds: true } lies ? Folded(lies) : r.Limp?.By is not null ? "in tow" : r.Trapped ? "snagged" : r.Fallen ? "down" : $"{PhaseName(hp.Phase)}  hops {hp.Hops}  apex {hp.LastApex * 100:F0} cm", (r.Fallen && r.Limp is not { Folds: true }) || r.Trapped);
            Set("GOTO", h.NavLine, false);
        }
        Set("MAP", b.Relocating ? "POSITION LOST. SCAN SPIN (C)" : b.SpinWanted ? "KNOWN AREA. SCAN SPIN (C)" : h.FitLine + $"{b.Map.Count} cells  matched {m.Accepted}/{m.Runs}  anchors {b.AnchorScans}", b.SpinWanted || b.Relocating);
        Set("CORR", $"{corr.Translation.X * 100:F0} {corr.Translation.Y * 100:F0} cm  {Mathf.RadToDeg(corr.Theta):F1}°  applied {r.CorrectionsApplied}" + (b.MarkOff is double mo ? $"  relay {mo * 100:F0} cm off" : ""), false);
        int z = r.Tof?.Last?.Zones ?? 8;
        double up = System.Math.Round(Mathf.RadToDeg(r.Tilt));
        Set("DTOF", $"{b.FramesReceived} frames  {r.Tof?.Last?.ValidCount ?? 0}/{z * z} zones" + (up == 0 ? "" : $"  {System.Math.Abs(up):F0}° {(up > 0 ? "up" : "down")}"), false);
        if (h.Robot is { Laser: null }) Set("LASR", "not fitted", false);
        if (h.Robot?.Laser is { } lz) Set("LASR", LaserLine(lz, b), false);
        if (_instruments is not null)
        {
            _instruments.Show(b.Instruments, LoadOf(r), now, Finds && !h.Mission.Traced);
            if (_instruments.Warning is { } warn && warn != _warned) Report(warn);
            _warned = _instruments.Warning;
        }
        Set("LOAD", h.Walker is { } lw ? LoadText(lw) : LoadOf(r) is { Mass: > 0 } strapped ? $"{strapped.Mass * 1000:F0} g" : "empty", false);
        double charge = r.StrobeReadyAt - now;
        Set("STRB", (r.StrobeRange <= 0 ? "not fitted" : charge > 0 ? $"charging {charge:F0} s" : "ready") + (r.StrobeRange <= 0 ? "" : $"  flashes {r.StrobeFlashes}") +
                    (h.Walker?.Gun is { } gun ? (gun.Loaded ? $"   gun: {gun.Shells} shell{(gun.Shells == 1 ? "" : "s")}" : "   gun: empty") : ""), false);
        Set("CAM", r.Camera is null ? "not fitted" : $"{b.Photos.Count} images" + (r.Camera?.Last is { } st ? $"  gain {st.Gain:F2}  exp {st.Exposure * 1000:F1} ms" : ""), false);
    }

    /// <summary>Where each weapon on the hull would hit, and whether it is loaded.</summary>
    private static List<(LeftBelow.Sim.Robots.Payloads.Aim, bool)> Sights(WalkerRobot? w)
    {
        var l = new List<(LeftBelow.Sim.Robots.Payloads.Aim, bool)>();
        if (w is not null)
            foreach (LeftBelow.Sim.Robots.Payloads.Aim a in LeftBelow.Sim.Robots.Payloads.Aim.Of(w.Params, w.Tilt))
                l.Add((a, a.Weapon switch { "GUN" => w.Gun is { Loaded: true }, "GRENADE" => w.GrenadesLeft > 0, _ => !w.FlamerSpent }));
        return l;
    }

    private void ShowUnit(HopperDebugView h, bool linked)
    {
        IRobot r = h.Unit;
        RadioLink l = h.Link;
        double soc = r.Battery.Soc;
        _plate.Show(0, r.Integrity, $"{r.Integrity * 100:F0} %", r.Integrity < 0.5);
        _plate.Show(1, soc, r.Battery.Charging ? $"{soc * 100:F0} % CHARGING" : r.Battery.Fed ? $"{soc * 100:F0} % CABLE" : _bay.Minutes > 60000 ? $"{soc * 100:F0} %" : _bay.Minutes > 600 ? $"{soc * 100:F0} %  {_bay.Minutes / 60:F0} h" : $"{soc * 100:F0} %  {_bay.Minutes:F0} min", soc < 0.15);
        string over = l.Wired ? " FIBRE" : l.ViaWired ? " TETHER" : l.ViaMate is { } on ? " " + h.NameOf(on.Link) : l.ViaShared ? " TEAM" : l.Via > 0 ? $" R{l.Via}" : "";
        _plate.Show(2, linked ? (l.Rssi + 100) / 60 : 0, linked ? $"{l.Rssi:F0} dBm{over}" : "NO LINK", !linked || l.PacketErrorRate > 0.35);
        _plate.Show(3, l.Down ? 1 : l.Load, l.Down ? $"RESTART {l.DownUntil - h.World.Time:F0} s" : $"{l.Load * 100:F0} %", l.Down || l.Load > 0.9);
        _plate.State(_rows["UNIT"].Value.Text, (r.Fallen && r.Limp is not { Folds: true }) || r.Trapped || r.Integrity <= 0);
    }

    private static string LaserLine(LeftBelow.Sim.Sensors.LaserLine l, BaseStation b) =>
        (l.Busy ? $"{l.State.ToString().ToLowerInvariant()} {l.Progress * 100:F0} %" : "idle") + $"  {b.LaserFramesReceived} lines  {b.Laser.Count} pts";

    /// <summary>What a folded unit is at.</summary>
    private static string Folded(LeftBelow.Sim.Robots.Locomotion.LimpBody l) =>
        (l.Asleep ? "deep sleep, network only" : l.Folded || l.By is not null ? "standby, drive off" : "folding") + (l.By is not null ? ", in tow" : "");

    private void ShowTeam(HopperDebugView h)
    {
        var mates = new List<Mate>();
        foreach (var u in _level.Run.Team)
        {
            IRobot r = u.Robot;
            bool linked = u.Site.World.Time - u.Link.LastAckTime < 0.5;
            string state = u.Out ? "EXTRACTED" : u.Lost ? "LOST" : u.Carrier is not null ? "DOCKED" : r.Limp?.By is not null ? "IN TOW" : r.Limp is { Folds: true } low ? r.Battery.Charging ? "CHARGING" : low.Asleep ? "ASLEEP" : "STANDBY" : r.Limp is not null ? "DOWN" : r.Fallen ? "DOWN" : !linked ? "NO LINK" : _level.Known(u)?.Leader is { } led ? "> " + led.Member.Kind.Code : _level.Known(u)?.Going == true ? "EN ROUTE" : _level.Run.Floors > 1 ? $"LEVEL {u.Site.Floor + 1}" : "OK";
            mates.Add(new Mate($"{u.Kind.Code} {(u.Name ?? u.Kind.Name).ToUpperInvariant()}", System.Math.Round(r.Integrity, 2), System.Math.Round(r.Battery.Soc, 2), state, u.Lost || (!u.Out && (r.Fallen || !linked) && r.Limp is null && u.Carrier is null), u == h.Member));
        }
        _team.Show(mates);
    }

    private readonly List<ToolSlot> _tools = new();

    /// <summary>The bar: what this unit has, with its key and what is left of it.</summary>
    private void ShowTools(HopperDebugView h)
    {
        double now = h.World.Time;
        IRobot r = h.Unit;
        _tools.Clear();
        float Wait(double ready, double whole) => (float)System.Math.Round(System.Math.Clamp((ready - now) / System.Math.Max(0.1, whole), 0, 1), 2);
        void Add(string key, string name, string count = "", bool on = false, bool empty = false, float wait = 0) => _tools.Add(new ToolSlot(key, name, count, on, empty, wait));
        void Stock(string key, string name, int left) => Add(key, name, $"{left}", empty: left == 0);

        Add("R", "ACTION", on: h.Menu is not null);
        if (h.Walker is { Params.Loadout.Arm: not null } hand) Add("B", "BASKET", $"{hand.Carried:F1}");
        Stock("X", "RELAY", h.Link.RelaysLeft);
        if (r.StrobeRange > 0) Add("L", "STROBE", wait: Wait(r.StrobeReadyAt, r.StrobeRecharge));
        Add("C", "SPIN", on: h.Station.SpinWanted || h.Station.Relocating);
        if (h.Laser is { } lz) Add("Z", "LASER", lz.Busy ? $"{lz.Progress * 100:F0}" : "", lz.Busy);
        if (h.Walker is { } w)
        {
            var o = w.Params.Loadout;
            if (w.Gun is { } gun) Add("K", "GUN", $"{gun.Shells}", empty: !gun.Loaded, wait: Wait(gun.ReadyAt, gun.Params.Reload));
            if (o.Decoys > 0) Stock("1", "DECOY", w.DecoysLeft);
            if (o.Mines > 0) Stock("2", "MINE", w.MinesLeft);
            if (o.Flamer is not null) Add("3", "FLAMER", empty: w.FlamerSpent);
            if (o.Siren is not null) Add("4", "SIREN", on: w.SirenOn);
            if (w.Turret is { } t) Add("5", "TURRET", $"{t.Rounds}", t.On, t.Rounds == 0);
            if (o.Charges > 0) Stock("6", "CHARGE", w.ChargesLeft);
            foreach (LineKind kind in new[] { LineKind.Fibre, LineKind.Power })
                if (w.On(kind) is not null || (kind == LineKind.Fibre ? o.Fibre is not null : o.Cable is not null) || h.World.LineOptions(w).Any(p => p.Line.Kind == kind))
                    Add(kind == LineKind.Fibre ? "7" : "S+7", kind == LineKind.Fibre ? "FIBRE" : "CABLE", w.On(kind) is { } line ? $"{line.Left:F0}" : "", on: w.On(kind) is { Live: true }, empty: w.On(kind) is null && !h.World.LineOptions(w).Any(p => p.Line.Kind == kind));
            if (o.Sounder is { } so) Add("8", "SONAR", wait: Wait(w.SounderReadyAt, 4));
            if (o.Flashbangs > 0) Stock("9", "FLASH", w.FlashbangsLeft);
            if (o.Launcher is not null) Stock("0", "GRENADE", w.GrenadesLeft);
            if (o.Utility is not null) Add("J", "REPAIR", w.PatchDone is double pd ? $"{System.Math.Max(0, pd - now):F0}" : "", w.PatchDone is not null, w.UtilitySpent);
            if (w.Pilot is not null) Add("N", "RETURN", on: w.Pilot.State is LeftBelow.Sim.Firmware.PilotState.Home or LeftBelow.Sim.Firmware.PilotState.ToSignal);
            if (w.Params.Chassis is LeftBelow.Sim.Robots.Locomotion.ScoutParams) Add("I", "EXPLORE", on: h.Exploring);
        }
        if (_level.Run.Team.Count > 1) Add("F", "FOLLOW", on: h.Leader is not null || _level.On(h.Site).Any(v => ReferenceEquals(v.Leader, h)));
        if (h.Member.Kind.Berths > 0 || h.Member.Kind.Rides)
            if (_level.Run.Team.Any(o => o.Kind.Berths > 0) && _level.Run.Team.Any(o => o.Kind.Rides)) Add("O", "CARRY", on: _level.Run.Team.Any(o => o.Carrier == h.Member));
        if (_offered is not LeftBelow.Sim.Play.LiftUse.None) Add("U", _offered is LeftBelow.Sim.Play.LiftUse.Out ? "ENTRY" : "LIFT", on: true);
        _bar.Show(_tools);
    }

    /// <summary>What the unit can still drop and fire, with the key for each.</summary>
    private string LoadText(WalkerRobot w)
    {
        var l = w.Params.Loadout;
        var s = new List<string>();
        if (l.Decoys > 0) s.Add($"1 decoy {w.DecoysLeft}");
        if (l.Mines > 0) s.Add($"2 mine {w.MinesLeft}");
        if (l.Flamer is not null) s.Add(w.FlamerSpent ? "3 flame empty" : "3 flame");
        if (l.Siren is not null) s.Add(w.SirenOn ? "4 SIREN ON" : "4 siren");
        if (w.Turret is { } t) s.Add(t.On ? $"5 TURRET {t.Rounds}{(t.Tracking ? " TRACKING" : "")}" : $"5 turret {t.Rounds}");
        if (l.Charges > 0) s.Add($"6 charge {w.ChargesLeft}");
        if (w.Fibre is { } line) s.Add($"7 fibre {line.Left:F0} m");
        if (w.Cable is { } cable) s.Add($"S+7 cable {cable.Left:F0} m");
        double now = _level.Hopper!.World.Time;
        if (l.Sounder is not null) s.Add(now < w.SounderReadyAt ? $"8 sounder {w.SounderReadyAt - now:F0} s" : "8 sounder");
        if (l.Flashbangs > 0) s.Add($"9 flash {w.FlashbangsLeft}");
        if (l.Launcher is not null) s.Add($"0 grenade {w.GrenadesLeft}");
        if (l.Utility is not null) s.Add(w.PatchDone is double pd ? $"J REPAIR {System.Math.Max(0, pd - now):F0} s" : w.UtilitySpent ? "utility used" : "J repair");
        if (l.Arm is { } arm) s.Add(w.Towing is not null ? "TOWING" : w.Hand is not null ? "ARM MANUAL" : w.ArmJob is { } j ? $"ARM {System.Math.Max(0, j.Done - _level.Hopper!.World.Time):F0} s" : $"arm  basket {w.Carried:F1}/{arm.Basket:F1} kg ({w.CarriedValue:F0})");
        return s.Count == 0 ? "empty" : string.Join("  ", s);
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

    /// <summary>All that was read so far, what this run found last.</summary>
    private List<string> Notes()
    {
        var l = new List<string>(Book?.Notes ?? System.Array.Empty<string>());
        foreach (string id in _level.Run.Noted) if (!l.Contains(id)) l.Add(id);
        return l;
    }

    /// <summary>A new one opens by itself; nothing moves while it is read.</summary>
    private void ShowNote()
    {
        int n = _level.Run.Noted.Count;
        bool more = _noted >= 0 && n > _noted;
        _noted = n;
        if (!more || Halted) return;
        _level.ProcessMode = ProcessModeEnum.Disabled;
        _reader = new LeftBelow.Game.Menu.NoteReader { Read = Notes(), Career = Book, Sounds = Sounds };
        _reader.Left += () =>
        {
            _reader = null;
            _level.ProcessMode = ProcessModeEnum.Inherit;
        };
        AddChild(_reader);
    }

    /// <summary>Esc: the pause menu over everything; the level (simulation, robot keys) stops while it is open.</summary>
    private void SetPaused(bool paused)
    {
        if (paused == (_pause is not null)) return;
        _level.ProcessMode = paused ? ProcessModeEnum.Disabled : ProcessModeEnum.Inherit;
        Music?.SetPaused(paused);
        if (paused)
        {
            _pause = new LeftBelow.Game.Menu.PauseMenu { Career = Career, Levels = Levels, Sounds = Sounds };
            _pause.Resume += () => SetPaused(false);
            _pause.Abandon += () => QuitToMenu?.Invoke();
            _pause.OpenSaves += () => OpenSaves?.Invoke();
            if (Notes().Count > 0) _pause.OpenNotes += () => AddChild(new LeftBelow.Game.Menu.NoteReader { Read = Notes(), Career = Book, Sounds = Sounds });
            AddChild(_pause);
        }
        else
        {
            _pause!.QueueFree();
            _pause = null;
        }
    }

    private readonly LeftBelow.Sim.Play.Danger _danger = new();
    private readonly List<LeftBelow.Sim.World> _floors = new();

    /// <summary>What the music goes by: how bad it is, and otherwise what the unit in front is about.</summary>
    private void UpdateMusic(HopperDebugView h, double delta)
    {
        if (Music is null) return;
        _floors.Clear();
        foreach (LeftBelow.Sim.Play.Site? s in _level.Run.Sites) if (s is { Peopled: true }) _floors.Add(s.World);
        Music.Threaten(_danger.Step(delta, _floors));
        LeftBelow.Sim.Play.PlaySetup setup = _level.Run.Setup;
        Music.Follow(delta, new LeftBelow.Sim.Play.Scene
        {
            // (before the training lets it go nothing of it runs yet)
            Linked = h.Mission.Held || h.World.Time - h.Link.LastAckTime < 0.5, ByHand = h.HandOut,
            Machines = h.Site.Level.Uses.Contains(LeftBelow.Sim.Levels.RoomUse.Plant), Lowest = setup.DownAt(h.Site.Floor),
            Home = _level.Run.GoalMet, Hushed = h.World.Hushed, Letters = _level.Run.Noted.Count, LastPage = Ended(_level.Run.Noted), Dead = h.World.DeadPassed,
        });
    }

    /// <summary>The last page of a story is among them.</summary>
    private static bool Ended(System.Collections.Generic.IReadOnlyList<string> notes)
    {
        foreach (string id in notes) if (LeftBelow.Sim.Play.NoteBook.Find(id) is { Last: true }) return true;
        return false;
    }

    private void ReadArgs()
    {
        foreach (string a in OS.GetCmdlineUserArgs())
        {
            if (a == "--debug") _openDebug = true;
            else if (a.StartsWith("--panels=")) _openPanels = a["--panels=".Length..]; // 6 modules, 7 telemetry, 8 legend, 9 keys (screenshots)
            else if (a == "--demo-stray") GetTree().CreateTimer(3).Timeout += () => { _callsFrom = -1; _disturbed = 1; Report("UNKNOWN connected to network"); }; // (screenshots)
            else if (a.StartsWith("--demo-work=")) { string[] of = a["--demo-work=".Length..].Split(':'); _demoWork = (of[0], of.Length > 1 ? double.Parse(of[1], System.Globalization.CultureInfo.InvariantCulture) : 99); } // in the lab: how it is done, up to so many steps
            else if (a.StartsWith("--demo-hand=")) { _demoHand = double.Parse(a["--demo-hand=".Length..], System.Globalization.CultureInfo.InvariantCulture); } // before the first breaker, throws it up to so much of its way (smoke runs)
            else if (a == "--demo-lift") _demoLift = 2; // sets the unit on the lift and rides down (smoke runs)
            else if (a.StartsWith("--walk-off=")) GetTree().CreateTimer(double.Parse(a["--walk-off=".Length..], System.Globalization.CultureInfo.InvariantCulture)).Timeout += () => QuitToMenu?.Invoke(); // leaves the run (smoke runs)
            else if (a == "--demo-falls") // pieces of the ceiling round the unit (smoke runs)
                GetTree().CreateTimer(4).Timeout += () => { var rng = new LeftBelow.Sim.Numerics.Rng(5); for (int i = 0; i < 6 && _level.Hopper is { } h; i++) h.World.Loosen(rng); };
            else if (a == "--demo-note") // the unit stands before the first note (smoke runs, with --notes=)
                GetTree().CreateTimer(4).Timeout += () =>
                {
                    if (_level.Hopper is not { Site: { Notes: { Count: > 0 } notes } s } hn) return;
                    var at = new LeftBelow.Sim.Numerics.Vec2(notes[0].At.X, notes[0].At.Y);
                    for (int k = 0; k < 24; k++)
                    {
                        double b = k * System.Math.Tau / 24;
                        var p = new LeftBelow.Sim.Numerics.Vec2(at.X - 0.85 * System.Math.Cos(b), at.Y - 0.85 * System.Math.Sin(b));
                        if ((s.Level.NearestWalked(p) - p).Length < 0.15) { s.World.Place(hn.Unit, p, b); return; }
                    }
                };
            else if (a == "--demo-mine") // a tripwire's mine goes off next to the unit (smoke runs)
                GetTree().CreateTimer(6).Timeout += () => { if (_level.Hopper is { } hm) hm.World.Blast(hm.Unit.Position + new LeftBelow.Sim.Numerics.Vec3(0.4, 0, 0.05), 1, 8); };
            else if (a.StartsWith("--tab=")) { for (int k = int.Parse(a["--tab=".Length..]); k > 0; k--) GetTree().CreateTimer(0.5 + 0.2 * k).Timeout += () => _level.NextUnit(); }
            else if (a == "--tab") GetTree().CreateTimer(2).Timeout += () => _level.NextUnit();
            else if (a == "--laser") _laserAt = 2; // start a sweep after 2 s (screenshots)
        }
    }
}
