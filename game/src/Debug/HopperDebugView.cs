using Godot;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Game.Terminal;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim;
using LeftBelow.Sim.Firmware;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Radio;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Sensors;

namespace LeftBelow.Game.Debug;

/// <summary>
/// Debug "truth" view of one unit (a hopper, or with <c>walker</c> the quadruped) driven by the simulation: body, props (glow = thrust), leg and foot (green on the
/// ground), heading marker, the dToF points of the last seconds (placed with the robot's own pose estimate, coloured by
/// range), and a telemetry line. The robot's radio carries the frames to a base station whose map (built from packets
/// only, see <see cref="BaseMapView"/>) is drawn too, and whose pose correction goes back to the robot.
/// Keyboard: WASD / arrows move the way the unit faces, Space hop in place, Q / E turn, Shift full stride, Ctrl gentle, T reset, P pause,
/// M slow motion, V dToF points, B base station map (points / surface / both / off). Right click on the floor: hop
/// there (on-board assist). Not what the player sees.
/// Walker: W / S forward and back, A / D sideways, Q / E turn, Shift run, Ctrl crawl, both force a step, G gait (auto, crawl, trot),
/// H sit up (looks over things), Space held: rear up; with W climb, with Shift too leap, K twice: fire the shotgun.
/// </summary>
public partial class HopperDebugView : Node3D
{
    private readonly EchoView _echoView = new();
    private int _echoSeen;
    private MultiMeshInstance3D _movers = null!, _unitDots = null!;
    /// <summary>Returns from moving things on the map (base station's motion detector).</summary>
    public static readonly Color MovingColour = new("#ff1f3d");
    /// <summary>What the sensors see of our own units.</summary>
    public static readonly Color UnitColour = new("#2effc0");

    /// <summary>Returns of the last 2.5 s from what moves and from our own units, shrinking as they age.</summary>
    private void UpdateMovers()
    {
        ShowDots(_movers.Multimesh, _station.Moving);
        ShowDots(_unitDots.Multimesh, _station.OnUnits);
    }

    private void ShowDots(MultiMesh mm, IReadOnlyList<(Vec3 Point, double Time)> list)
    {
        int n = 0;
        for (int i = list.Count - 1; i >= 0 && n < mm.InstanceCount; i--, n++)
        {
            float k = 1f - (float)((_world.Time - list[i].Time) / BaseStation.MovingMemory);
            mm.SetInstanceTransform(n, new Transform3D(Basis.Identity.Scaled(Vector3.One * Mathf.Clamp(0.3f + k, 0.3f, 1.3f)), SimConvert.ToGodot(list[i].Point)));
        }
        mm.VisibleInstanceCount = n;
    }
    private readonly List<CreatureView> _thingViews = new();
    /// <summary>Frames of dToF points kept on screen (15 Hz: 3 s).</summary>
    private const int CloudFrames = 45;
    private const int MaxStepsPerFrame = 4000;

    private readonly BunkerLevel _level;
    private readonly Camera3D _camera;
    private World _world = null!;
    private Hopper? _hopper;
    private WalkerRobot? _walker;
    private IRobot _unit = null!;
    private WalkerGait _walkerGait = WalkerGait.Auto;
    private bool _sitUp;
    /// <summary>No movement key was held since the drone sat down.</summary>
    private bool _keysFree;
    private bool Seated => _sitUp && _walker?.Drive is Scout { Landed: true };
    private void TakeOff() { _sitUp = false; CommandReport = "Taking off"; }
    private RadioLink _link = null!;
    private BaseStation _station = null!;
    private BaseMapView? _mapView;
    private int _tourLeg;
    private double _tourNext;

    private UnitBodyView? _bodyView;
    private readonly RadioPathView _pathView = new();
    /// <summary>For a <see cref="FilmCast"/>: see <see cref="RadioPathView.Faint"/>.</summary>
    public float PathFaint { set => _pathView.Faint = value; }
    /// <inheritdoc cref="RadioPathView.Off"/>
    public bool PathOff { set => _pathView.Off = value; }
    /// <summary>For a <see cref="FilmCast"/>: its radio never fails and its battery never runs down.</summary>
    public bool Spared { get; set; }
    private Label _hud = null!;
    private MultiMeshInstance3D _cloud = null!;
    private readonly Queue<List<(Vec3 Point, double Range)>> _frames = new();
    private double _lastFrameAt = -9;
    private bool _cloudDirty;
    private MeshInstance3D _targetMarker = null!;
    private readonly List<Node3D> _relayMarkers = new();
    private readonly List<Node3D> _relayBodies = new();
    private readonly List<(Node3D Body, System.Func<bool>? Gone)> _leftBodies = new();
    private readonly StandardMaterial3D _targetMaterial = new() { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color("#3fc6ff") };

    /// <summary>The running session (replaced on reset: read these every frame, do not keep them).</summary>
    public World World => _world;
    /// <summary>The hopper (null when the walker went in).</summary>
    public Hopper? Robot => _hopper;
    /// <summary>The line laser of whichever unit it is (null: not fitted).</summary>
    public LeftBelow.Sim.Sensors.LaserLine? Laser => _hopper?.Laser ?? _walker?.Laser;
    /// <summary>The walker (null when the hopper went in).</summary>
    public WalkerRobot? Walker => _walker;
    /// <summary>Whichever unit went in.</summary>
    public IRobot Unit => _unit;
    public RadioLink Link => _link;
    /// <summary>The first Thing (debug panel); all of them are in <see cref="Things"/>.</summary>
    public LeftBelow.Sim.Creatures.Thing? Thing => _world.Things.Count > 0 ? _world.Things[0] : null;
    public IReadOnlyList<LeftBelow.Sim.Creatures.Thing> Things => _world.Things;
    public LeftBelow.Sim.Missions.Mission Mission => _mission;
    private LeftBelow.Sim.Missions.Mission _mission = null!;
    public BaseStation Station => _station;
    /// <summary>The map is put together this way from now on (while nothing of the run is under way).</summary>
    public void Tune(MapTuning t) => _station.Tune(t);
    public BunkerLevel Level => _level;
    /// <summary>The unit did something on command that has a sound (its cue, SoundBank.Cues).</summary>
    public event System.Action<string>? Acted;
    public bool Paused { get => _host.Paused; set => _host.Paused = value; }

    /// <summary>Simulated seconds per real second (debug: M toggles 0.1, the terminal's debug panel sets others).</summary>
    public double TimeScale { get => _host.TimeScale; set => _host.TimeScale = value; }

    /// <summary>The run from the start (T).</summary>
    public void Reset() => _host.Restart();
    /// <summary>The unit this view belongs to, on this view's floor.</summary>
    public LeftBelow.Sim.Play.TeamUnit Member { get; }
    /// <summary>What one press takes back [s].</summary>
    private const double EraseSeconds = 5;

    /// <summary>The unit tumbled: what it recorded meanwhile comes out of the map.</summary>
    private void EraseLast()
    {
        var (frames, points) = _station.Erase(EraseSeconds);
        _frames.Clear();
        _cloudDirty = true;
        CommandReport = frames + points == 0 ? "No scan data to erase"
            : _station.Relocating ? $"Last {EraseSeconds:F0} s erased, {frames} frames. Scan spin (C) to relocate" : $"Last {EraseSeconds:F0} s erased, {frames} frames";
    }

    /// <summary>What looks ahead (camera, sensors, the weapons on the hull) up or down, by a command over the radio.</summary>
    private void Tilt(double degrees)
    {
        double max = LeftBelow.Sim.Sensors.CameraParams.MaxTilt, to = System.Math.Clamp(_unit.Tilt + degrees * MathUtil.Deg, -max, max);
        if (System.Math.Abs(to - _unit.Tilt) < 1e-6) { CommandReport = "At tilt limit"; return; }
        if (!_link.SendCommand()) { CommandReport = "Tilt failed, no ack"; return; }
        TiltTo(to);
        double deg = System.Math.Round(to / MathUtil.Deg);
        string what = _walker is { } w && (w.Gun is not null || w.Params.Loadout is { Launcher: not null } or { Flamer: not null }) ? "Sensors and weapons" : "Sensors";
        CommandReport = deg == 0 ? $"{what} level" : $"{what} {System.Math.Abs(deg):F0}° {(deg > 0 ? "up" : "down")}";
    }

    private void TiltTo(double to) => _unit.Configure(_unit.Modules is { Camera: { } cam } m ? m with { Camera = cam with { Tilt = to } } : new LeftBelow.Sim.Robots.ModuleSettings { Tilt = to });

    /// <summary>What the terminal calls the unit this radio is on.</summary>
    public string NameOf(LeftBelow.Sim.Radio.RadioLink link)
    {
        foreach (HopperDebugView v in _host.On(Site)) if (ReferenceEquals(v._link, link)) return v.Member.Kind.Code;
        return "another unit";
    }
    public IReadOnlyList<LeftBelow.Sim.Play.TeamUnit> Team => _host.Run.Team;
    public LeftBelow.Sim.Play.Site Site { get; }
    /// <summary>The unit is on this floor now.</summary>
    public bool Present => ReferenceEquals(Member.Site, Site) && !Member.Out;
    /// <summary>It goes by itself, not on the back of another one.</summary>
    public bool Afoot => Present && Member.Carrier is null;
    /// <summary>Draws what the floor's units share: creatures, the cabinet.</summary>
    private readonly bool _primary;
    private readonly LevelDebugView _host;

    /// <summary>Whether the debug telemetry line is drawn (the terminal has its own).</summary>
    public bool HudVisible
    {
        get => _hudVisible;
        set { _hudVisible = value; if (_hud != null) _hud.Visible = value; }
    }
    private bool _hudVisible = true;

    /// <summary>The base station's map view.</summary>
    public BaseMapView? MapView => _mapView;

    /// <summary>Whether the keyboard drives the robot (false: the keys belong to the free camera).</summary>
    public bool Controlled { get; set; } = true;

    /// <summary>The node that follows the robot's body (for the camera).</summary>
    public Node3D Body => _bodyView!.Body;

    /// <summary>The robot where the base station believes it is (same frame as the map).</summary>
    public Node3D? MapRobot => _mapView?.Robot;

    /// <summary>Whether the true robot is drawn (false: only what the base station knows).</summary>
    public bool TruthShown
    {
        get => _truthShown;
        set
        {
            _truthShown = value;
            if (_mapView is not null) _mapView.Filled = !value;
            ShowBody();
        }
    }
    private bool _truthShown = true;
    /// <summary>The true robot is there for a camera other than the operator's (<see cref="TrueLayer"/>).</summary>
    public bool Filmed { get => _filmed; set { _filmed = value; ShowBody(); } }
    private bool _filmed;
    private void ShowBody()
    {
        if (_bodyView is null) return;
        _bodyView.Shown = _truthShown || _filmed;
        TrueLayer.Put(_bodyView);
    }
    /// <summary>Whether the creatures and the cabinet are drawn (they stay when this unit leaves the floor).</summary>
    public bool SharedShown { get; set; } = true;

    private readonly InstrumentMarksView _marksView = new();

    /// <param name="primary">The first unit on this floor: draws the creatures too.</param>
    public HopperDebugView(LevelDebugView host, LeftBelow.Sim.Play.TeamUnit member, LeftBelow.Sim.Play.Site site, Camera3D camera, bool primary)
    {
        _host = host;
        Member = member;
        Site = site;
        _level = site?.Level!;
        _camera = camera;
        _primary = primary;
        Name = "Unit" + (member?.Index ?? 0);
    }

    // Godot needs a parameterless constructor for scripts; this view is only created from code.
    public HopperDebugView() : this(null!, null!, null!, null!, true) { }

    public override void _Ready()
    {
        Connect();
        _bodyView = new UnitBodyView(_unit) { Diagnostic = _mission.Kind != LeftBelow.Sim.Missions.JobKind.Training };
        AddChild(_bodyView);
        ShowBody();
        BuildOverlays();
        _mapView = new BaseMapView(_station, _host.CloudOf(Site)) { Design = _walker?.Params.Chassis, Filled = !_truthShown, Clock = () => _world.Time };
        AddChild(_mapView);
        if (System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--demo-map") >= 0) _mapView.SetMode(BaseMapView.Mode.Both);
        var ui = new CanvasLayer();
        _hud = new Label { AnchorTop = 1, AnchorBottom = 1, OffsetTop = -106, OffsetLeft = 12, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        _hud.AddThemeColorOverride("font_color", Colors.White);
        _hud.AddThemeColorOverride("font_outline_color", Colors.Black);
        _hud.AddThemeConstantOverride("outline_size", 4);
        _hud.Visible = _hudVisible;
        ui.AddChild(_hud);
        AddChild(ui);
        UpdateVisuals();
    }

    /// <summary>Takes the unit on this floor and gives it a base station of its own: it maps from packets only, and its
    /// correction goes back over the same radio.</summary>
    private void Connect()
    {
        _world = Site.World;
        _unit = Member.On(Site.Floor) ?? Member.Robot; // (on this floor: it may be on another one by now)
        _hopper = _unit as Hopper;
        _walker = _unit as WalkerRobot;
        _link = _unit.Radio!;
        _mission = Site.Mission;
        _station = new BaseStation(_host.Matching.Now.On(new BaseStationParams { DisplayEveryBatches = 1, StanceFloor = true, SpinScan = true, PoseGraph = true, DetectMotion = true, LidarMatch = true }),
            new MapBounds(_level.Terrain.Origin, _level.Terrain.Size)); // the site's size is known to the operator
        if (_walker is { } body)
        {
            Vec3 size = body.Params.Chassis.BodySize;
            bool legs = body.Params.Chassis is LeftBelow.Sim.Robots.Locomotion.StepperParams { Balancing: false };
            _station.Reach = 0.5 * MathUtil.Hypot(size.X, size.Y) + (legs ? 0.12 : 0.05);
            _station.Stands = body.Params.Chassis.RideHeight;
            _station.Rolls = body.Params.Chassis is LeftBelow.Sim.Robots.Locomotion.RoverParams;
        }
        else (_station.Reach, _station.Stands) = (0.1, 0.1);
        _station.Tune(_host.Matching.Now);
        _host.CloudOf(Site).Map.Join(_station);
        _host.CloudOf(Site).Map.Fitted += Fitted;
        // the live dToF points are what reached the base (placed with its correction): no link, no points
        _link.Delivered = (p, t) =>
        {
            _station.Receive(p, t);
            if (p is not TofPacket tp) return;
            PlacedFrame g = _station.Matcher.Correct(tp);
            _frames.Enqueue(Mapper.FramePoints(tp, g.Position, g.Attitude));
            while (_frames.Count > CloudFrames) _frames.Dequeue();
            _lastFrameAt = _world.Time;
            _cloudDirty = true;
        };
        // --meet=loader: one of that kind 2.2 m ahead (smoke runs)
        if (_primary && Site.Floor == 0)
            foreach (string a in OS.GetCmdlineUserArgs())
                if (a.StartsWith("--meet=") && System.Array.Find(LeftBelow.Sim.Creatures.Breed.All, b => b.Name.Equals(a["--meet=".Length..], System.StringComparison.OrdinalIgnoreCase)) is { } kind)
                    _world.AddPack(_level, new Rng(5), new LeftBelow.Sim.Creatures.ThingParams { Breed = kind }, new Vec2(_unit.Position.X, _unit.Position.Y + 1.4));
        _marksView.Attach(_station);
        _marksView.Runner = _host.Runner;

        _link.CorrectionSource = () => _station.Correction;
        _mapView?.Attach(_station);
        _cloudDirty = true;
    }

    /// <summary>What a unit in deep sleep does not do: of its commands it only hears those of the menu.</summary>
    private static readonly Key[] NeedAwake =
    {
        Key.X, Key.L, Key.Z, Key.C, Key.U, Key.N, Key.I, Key.O, Key.J, Key.G, Key.F, Key.K, Key.H, Key.Pageup, Key.Pagedown, Key.B,
        Key.Key1, Key.Key2, Key.Key3, Key.Key4, Key.Key5, Key.Key6, Key.Key7, Key.Key8, Key.Key9, Key.Key0,
    };

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Controlled || _host.Held) return;
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right } click)
        {
            PickTarget(click.Position);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return;
        if (Menu is not null && System.Array.FindIndex(MenuKeys, k => k.Key == key.Keycode) is >= 0 and var slot)
        {
            Choose(slot);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (_unit.Limp is { Asleep: true } && System.Array.IndexOf(NeedAwake, key.Keycode) >= 0)
        {
            CommandReport = "Unit in deep sleep. Wake: R";
            GetViewport().SetInputAsHandled();
            return;
        }
        switch (key.Keycode)
        {
            case Key.T: _host.Restart(); break;
            case Key.X: DropRelay(); break;
            case Key.L: FireStrobe(); break;
            case Key.Z when key.CtrlPressed: if (_host.TopDown) CommandReport = _host.UndoLine(); break;
            case Key.Z: LaserSweep(); break;
            case Key.C: ScanSpin(); break;
            case Key.P: Paused = !Paused; break;
            case Key.U: UseLift(); break;
            case Key.M: TimeScale = TimeScale == 1.0 ? 0.1 : 1.0; break;
            case Key.Backspace: EraseLast(); break;
            case Key.Home: Lead(); break;
            case Key.Pageup: Tilt(key.ShiftPressed ? 5 : 15); break;
            case Key.Pagedown: Tilt(key.ShiftPressed ? -5 : -15); break;
            case Key.V: _cloud.Visible = !_cloud.Visible; break;
            case Key.B when key.ShiftPressed: _mapView?.NextMode(); break;
            case Key.B: ToggleBasket(); break;
            case Key.Key1 when _walker is not null: DropDecoy(); break;
            case Key.Key2 when _walker is not null: SetMine(); break;
            case Key.Key3 when _walker is not null: LightFlamer(); break;
            case Key.Key4 when _walker is not null: SwitchSiren(); break;
            case Key.Key5 when _walker is not null: SwitchTurret(); break;
            case Key.Key7 when _walker is not null: WorkLine(key.ShiftPressed ? LineKind.Power : LineKind.Fibre); break;
            case Key.Key8 when _walker is not null: Chirp(); break;
            case Key.Key9 when _walker is not null: ThrowFlashbang(); break;
            case Key.Key0 when _walker is not null: FireLauncher(); break;
            case Key.N when _walker?.Pilot is not null: GoHome(); break;
            case Key.I when _walker is not null: Explore(); break;
            case Key.O: Dock(); break;
            case Key.F when !key.ShiftPressed: CallTeam(); break;
            case Key.J when _walker is not null: Patch(); break;
            case Key.Key6 when _walker is not null: SetCharge(); break;
            case Key.R when !key.ShiftPressed: ToggleMenu(); break;
            case Key.G when _walker?.Drive is Quadruped or HeavyWalker:
                _walkerGait = _walkerGait switch { WalkerGait.Auto => WalkerGait.Crawl, WalkerGait.Crawl => WalkerGait.Trot, _ => WalkerGait.Auto };
                Acted?.Invoke("posture");
                CommandReport = $"Gait: {_walkerGait.ToString().ToLowerInvariant()}";
                break;
            case Key.K when _walker is not null:
                FireShotgun();
                break;
            case Key.H when _walker is not null:
                _sitUp = !_sitUp;
                if (_walker.Drive is not Rover) Acted?.Invoke("posture");
                CommandReport = _walker.Drive switch
                {
                    Scout => _sitUp ? "Landing" : "Taking off",
                    Rover => "Not available on this chassis",
                    _ => _sitUp ? "Raised" : "Standing",
                };
                break;
            default: return;
        }
        GetViewport().SetInputAsHandled();
    }

    /// <summary>What the last relay command did (for the terminal's status line).</summary>
    public string? CommandReport { get; set; }

    /// <summary>X: the operator tells the robot to drop a relay where it stands (a command over the radio). The base
    /// marks it where it believes the robot is.</summary>
    public void DropRelay()
    {
        if (_link.RelaysLeft <= 0) { CommandReport = "RELAY none left"; return; }
        if (!_link.SendCommand()) { CommandReport = "RELAY command lost, no link"; return; }
        _link.DropRelay(_unit.Position);
        Vec3 at = _station.LastFrame?.Position ?? _unit.Position;
        double yaw = _unit.Attitude.Yaw;
        Vec3 here = _unit.Position;
        Node3D marker = PartLook.OnMap(PartCatalogue.Relay, RelayColour, yaw), body = PartLook.Standing(PartCatalogue.Relay, new Vec3(here.X, here.Y, _world.Terrain.Height(here.X, here.Y)), yaw);
        marker.Position = SimConvert.ToGodot(new Vec2(at.X, at.Y), _station.Map.FloorZ ?? at.Z - 0.1);
        AddChild(TrueLayer.Put(body));
        _relayBodies.Add(body);
        AddChild(marker);
        _relayMarkers.Add(marker);
        Acted?.Invoke("relay_deploy");
        CommandReport = $"RELAY {_link.Relays.Count} deployed, {_link.RelaysLeft} left";
    }

    /// <summary>A relay that some unit has measured is drawn where it says it is, not where the unit believed it was dropped.</summary>
    private void SnapRelays()
    {
        for (int i = 0; i < _relayMarkers.Count; i++)
            foreach (BaseStation s in _host.CloudOf(Site).Map.Stations)
                if (s.Marks.TryGetValue(_link.MarkId(i), out Vec3 at))
                {
                    _relayMarkers[i].Position = SimConvert.ToGodot(new Vec2(at.X, at.Y), _station.Map.FloorZ ?? at.Z - 0.06);
                    break;
                }
    }

    private double _spinUntil;
    /// <summary>Turn rate of a scan spin [rad/s]: the hopper hops round, the walker turns on the spot.</summary>
    private double SpinRate => _walker is { } w ? w.Params.Chassis.CarefulTurn : 1.5;

    /// <summary>C: one slow turn on the spot (a command over the radio). Back at a known place it removes the drift.</summary>
    public void ScanSpin()
    {
        if (Laser is { Busy: true }) { CommandReport = "LASER busy"; return; }
        if (!_link.SendCommand()) { CommandReport = "SPIN command lost, no link"; return; }
        _hopper?.Assist.Cancel();
        _spinUntil = _world.Time + 2 * System.Math.PI / SpinRate;
        CommandReport = "Scan spin";
    }

    /// <summary>Z: starts a laser sweep (a command over the radio); Z again during a sweep stops it.</summary>
    public void LaserSweep()
    {
        if (Laser is not { } laser) { CommandReport = "LASER not fitted"; return; }
        if (!_link.SendCommand()) { CommandReport = "LASER command lost, no link"; return; }
        if (laser.Busy)
        {
            if (_hopper is { } h) laser.Stop(h.Input); else laser.Stop(_walker!.Input);
            CommandReport = "LASER sweep aborted";
            return;
        }
        if (Seated) { CommandReport = "LASER unavailable, drone on the ground. Take off first"; return; }
        double? takes = _hopper is { } hopper ? _world.StartLaser(hopper) : _world.StartLaser(_walker!);
        if (takes is not null && _walker is not null) StopExploring();
        CommandReport = takes is double t ? $"LASER sweep, {t:F0} s. Hold position" : "LASER unavailable, unit not upright";
    }

    /// <summary>L: the strobe goes off (a command over the radio, then the capacitor recharges).</summary>
    public void FireStrobe()
    {
        if (_unit.StrobeRange <= 0) { CommandReport = "STROBE not fitted"; return; }
        if (_world.Time < _unit.StrobeReadyAt) { CommandReport = $"STROBE charging, {_unit.StrobeReadyAt - _world.Time:F0} s"; return; }
        if (!_link.SendCommand()) { CommandReport = "STROBE command lost, no link"; return; }
        CommandReport = _world.FireStrobe(_unit) ? "STROBE fired" : "STROBE misfire";
    }

    private double _gunArmedUntil = -1;

    /// <summary>K: the first press arms the shotgun (3 s), the second fires it (a command over the radio).</summary>
    public void FireShotgun()
    {
        if (_walker?.Gun is not { } gun) { CommandReport = "GUN not fitted"; return; }
        if (!gun.Loaded) { Acted?.Invoke("gun_empty"); CommandReport = "GUN empty"; return; }
        if (_world.Time > _gunArmedUntil)
        {
            _gunArmedUntil = _world.Time + 3;
            Acted?.Invoke("gun_arm");
            CommandReport = "GUN armed. Fire: K";
            return;
        }
        if (_world.Time < gun.ReadyAt) { CommandReport = "GUN cycling"; return; }
        _gunArmedUntil = -1;
        if (!_link.SendCommand()) { CommandReport = "GUN command lost, no link"; return; }
        CommandReport = _world.FireShotgun(_walker) is null ? "GUN misfire" : gun.Loaded ? $"GUN fired, {gun.Shells} left" : "GUN fired, empty";
    }

    /// <summary>Marks on the map where the base believes the unit left something, and shows it in the truth view where it is
    /// (until <paramref name="gone"/>).</summary>
    private void Mark(string part, Color colour, Vec3 truth, double yaw, System.Func<bool> gone, int index = -1, double until = double.MaxValue)
    {
        Vec3 at = _station.LastFrame?.Position ?? _unit.Position;
        Vector3 on = SimConvert.ToGodot(new Vec2(at.X, at.Y), _station.Map.FloorZ ?? at.Z - 0.1);
        Lay(new LaidMark(part, colour.ToHtml(), on.X, on.Y, on.Z, yaw) { Index = index, Until = until });
        Node3D body = PartLook.Standing(part, new Vec3(truth.X, truth.Y, _world.Terrain.Height(truth.X, truth.Y)), yaw);
        AddChild(TrueLayer.Put(body));
        _leftBodies.Add((body, gone));
    }

    /// <summary>Home: this unit's map is the one the others' are fitted to.</summary>
    public void Lead()
    {
        SiteMap map = _host.CloudOf(Site).Map;
        if (map.Stations.Count < 2) { CommandReport = "MAP master: only unit on level"; return; }
        if (ReferenceEquals(map.Master, _station)) { CommandReport = "MAP already master"; return; }
        map.Lead(_station);
        CommandReport = ReferenceEquals(map.Master, _station) ? "MAP set as master"
            : "MAP master requires lidar";
    }

    /// <summary>How this unit's map lies on the master map, for the MAP line ("" for a unit alone).</summary>
    public string FitLine
    {
        get
        {
            SiteMap map = _host.CloudOf(Site).Map;
            if (map.Stations.Count < 2) return "";
            return ReferenceEquals(map.Master, _station) ? "MASTER  " : _station.Fit is { } f ? $"fit {f * 100:F0} %  " : "no overlap  ";
        }
    }

    private void Fitted(BaseStation s, MapMove m)
    {
        if (ReferenceEquals(s, _station)) CommandReport = $"MAP realigned, {Mathf.Abs(Mathf.RadToDeg(m.Turn)):F0}°";
    }

    /// <summary>1: a lure on the floor. It starts to chirp after 3 s, for a minute.</summary>
    public void DropDecoy()
    {
        if (_walker is not { DecoysLeft: > 0 } w) { CommandReport = "DECOY none left"; return; }
        if (!_link.SendCommand()) { CommandReport = "DECOY command lost, no link"; return; }
        if (!_world.DropDecoy(w)) { CommandReport = "DECOY jammed"; return; }
        Decoy lure = _world.Decoys[^1];
        Mark(PartCatalogue.Decoy, new Color("#3fc6ff"), lure.At, 0, () => _world.Time > lure.Until, until: lure.Until);
        Acted?.Invoke("decoy_deploy");
        CommandReport = $"DECOY deployed, active 60 s. {w.DecoysLeft} left";
    }

    /// <summary>2: a directional mine, facing where the unit faces, live after 4 s.</summary>
    public void SetMine()
    {
        if (_walker is not { MinesLeft: > 0 } w) { CommandReport = "MINE none left"; return; }
        if (!_link.SendCommand()) { CommandReport = "MINE command lost, no link"; return; }
        if (!_world.SetClaymore(w)) { CommandReport = "MINE not set, unit not upright"; return; }
        Claymore mine = _world.Claymores[^1];
        Mark(PartCatalogue.Mine, new Color("#ff5823"), mine.At, w.Attitude.Yaw, () => mine.Spent, _world.Claymores.Count - 1);
        Acted?.Invoke("mine_deploy");
        CommandReport = $"MINE set, armed in {World.ClaymoreDelay:F0} s. Clear front arc";
    }

    private double _flameArmedUntil = -1;

    /// <summary>3 twice: the flamethrower, once.</summary>
    public void LightFlamer()
    {
        if (_walker?.Params.Loadout.Flamer is null) { CommandReport = "FLAMER not fitted"; return; }
        if (_walker.FlamerSpent) { CommandReport = "FLAMER empty"; return; }
        if (_world.Time > _flameArmedUntil)
        {
            _flameArmedUntil = _world.Time + 3;
            Acted?.Invoke("gun_arm");
            CommandReport = "FLAMER armed. Fire: 3";
            return;
        }
        _flameArmedUntil = -1;
        if (!_link.SendCommand()) { CommandReport = "Fire command lost, no link"; return; }
        Acted?.Invoke("flame_ignite");
        CommandReport = _world.LightFlamer(_walker) ? "Burning" : "FLAMER no ignition";
    }

    /// <summary>4: the siren on and off.</summary>
    public void SwitchSiren()
    {
        if (_walker?.Params.Loadout.Siren is null) { CommandReport = "SIREN not fitted"; return; }
        if (!_link.SendCommand()) { CommandReport = "SIREN command lost, no link"; return; }
        _world.SwitchSiren(_walker);
        Acted?.Invoke("switch");
        CommandReport = _walker.SirenOn ? "SIREN on. Position compromised" : "SIREN off";
    }

    /// <summary>5: the turret watches or sleeps.</summary>
    public void SwitchTurret()
    {
        if (_walker?.Turret is not { } t) { CommandReport = "TURRET not fitted"; return; }
        if (!_link.SendCommand()) { CommandReport = "TURRET command lost, no link"; return; }
        _world.SwitchTurret(_walker);
        Acted?.Invoke(t.On ? "turret_deploy" : "turret_stow");
        CommandReport = t.On ? $"TURRET active, {t.Rounds} rounds" : "TURRET off";
    }

    /// <summary>6: a breaching charge where the unit stands.</summary>
    public void SetCharge()
    {
        if (_walker is not { ChargesLeft: > 0 } w) { CommandReport = "CHARGE none left"; return; }
        if (!_link.SendCommand()) { CommandReport = "CHARGE command lost, no link"; return; }
        if (!_world.DropCharge(w)) { CommandReport = "CHARGE not set, unit not upright"; return; }
        Charge charge = _world.Charges[^1];
        Mark(PartCatalogue.Charge, new Color("#ff5823"), charge.At, charge.Yaw, () => charge.Spent, _world.Charges.Count - 1);
        CommandReport = $"CHARGE set, {World.ChargeDelay:F0} s. Take cover. {w.ChargesLeft} left";
    }

    private ulong _echoClock;

    /// <summary>The echoes of the last chirp arrive on the map.</summary>
    private void UpdateEcho()
    {
        ulong now = Time.GetTicksMsec();
        _echoView.Step(System.Math.Min(0.1, (now - _echoClock) / 1000.0));
        _echoClock = now;
        if (_station.LastEcho is not { } e || e.Serial == _echoSeen) return;
        _echoSeen = e.Serial;
        _echoView.Show(e, _station.Map.FloorZ ?? 0);
        double near = 99, far = 0;
        foreach (Vec3 p in e.Points)
        {
            double d = MathUtil.Hypot(p.X - e.From.X, p.Y - e.From.Y);
            near = System.Math.Min(near, d);
            far = System.Math.Max(far, d);
        }
        CommandReport = $"SONAR {e.Points.Count} echoes, {near:F1} to {far:F1} m";
    }

    /// <summary>8: the sounder, one loud chirp.</summary>
    public void Chirp()
    {
        if (_walker is not { Params.Loadout.Sounder: not null } w) { CommandReport = "SONAR not fitted"; return; }
        if (!_link.SendCommand()) { CommandReport = "SONAR command lost, no link"; return; }
        CommandReport = _world.Chirp(w) is int n ? n > 0 ? "SONAR ping" : "SONAR no echo" : $"SONAR charging, {System.Math.Max(0, w.SounderReadyAt - _world.Time):F0} s";
    }

    /// <summary>9: a flashbang ahead.</summary>
    public void ThrowFlashbang()
    {
        if (_walker is not { FlashbangsLeft: > 0 } w) { CommandReport = "FLASHBANG none left"; return; }
        if (!_link.SendCommand()) { CommandReport = "FLASHBANG command lost, no link"; return; }
        CommandReport = _world.ThrowFlashbang(w) ? $"FLASHBANG out, {w.FlashbangsLeft} left" : "FLASHBANG blocked, unit not upright";
    }

    private double _launchArmedUntil = -1;

    /// <summary>0 twice: one grenade.</summary>
    public void FireLauncher()
    {
        if (_walker is not { Params.Loadout.Launcher: { } l } w) { CommandReport = "LAUNCHER not fitted"; return; }
        if (w.GrenadesLeft <= 0) { Acted?.Invoke("gun_empty"); CommandReport = "LAUNCHER empty"; return; }
        if (_world.Time > _launchArmedUntil)
        {
            _launchArmedUntil = _world.Time + 3;
            Acted?.Invoke("gun_arm");
            CommandReport = $"LAUNCHER armed. Fire: 0. Minimum range {l.ArmsAfter:F1} m";
            return;
        }
        _launchArmedUntil = -1;
        if (!_link.SendCommand()) { CommandReport = "Fire command lost, no link"; return; }
        CommandReport = _world.FireLauncher(w) ? $"LAUNCHER fired, {w.GrenadesLeft} left" : "LAUNCHER cycling";
    }

    /// <summary>J: the utility pack.</summary>
    public void Patch()
    {
        if (_walker is not { Params.Loadout.Utility: { } u } w) { CommandReport = "UTILITY not fitted"; return; }
        if (w.UtilitySpent) { CommandReport = "UTILITY used"; return; }
        if (!_link.SendCommand()) { CommandReport = "UTILITY command lost, no link"; return; }
        bool begun = _world.StartPatch(w);
        if (begun) Acted?.Invoke("patch_start");
        CommandReport = begun ? $"UTILITY repairing, {u.Time:F0} s. Hold position" : "UTILITY blocked, unit not upright";
    }

    /// <summary>U: the freight lift, or the way in.</summary>
    public void UseLift()
    {
        if (!_link.SendCommand()) { CommandReport = "Command lost, no link"; return; }
        CommandReport = _host.Run.Use(Member);
    }

    /// <summary>7, and with Shift for the power cable: puts the end down; without one takes what lies there, or connects its spool.</summary>
    public void WorkLine(LineKind kind)
    {
        if (_walker is not { } w) return;
        string name = World.NameOf(kind);
        LineOption? best = null;
        foreach (LineOption o in _world.LineOptions(w))
            if (o.Line.Kind == kind && (best is null || Rank(o) < Rank(best) || Rank(o) == Rank(best) && o.Away < best.Away)) best = o;
        if (best is null) { CommandReport = w.On(kind) is null && w.Params.Loadout is var l && (kind == LineKind.Fibre ? l.Fibre is null : l.Cable is null) ? $"{name} not fitted" : $"{name}: no end in reach"; return; }
        CommandReport = _link.SendCommand() ? _world.UseLine(w, best) : "Command lost, no link";
        static int Rank(LineOption o) => o.Task switch { LineTask.Put => 0, LineTask.Join => 1, LineTask.Take => 2, _ => 3 };
    }

    /// <summary>What could be done now, one for each key of <see cref="MenuKeys"/>, while the operator chooses (null: no menu).</summary>
    public UnitAction?[]? Menu { get; private set; }
    /// <summary>The six keys over the arrows, as they lie on the keyboard.</summary>
    public static readonly (Key Key, string Name)[] MenuKeys = { (Key.Insert, "INS"), (Key.Home, "HOME"), (Key.Pageup, "PGUP"), (Key.Delete, "DEL"), (Key.End, "END"), (Key.Pagedown, "PGDN") };

    /// <summary>R: the menu of everything there is to do here opens or closes. The arm is one part of it.</summary>
    public void ToggleMenu()
    {
        if (HandOut) { TakeArm(); return; }
        if (Menu is not null) { CloseMenu(); return; }
        if (Actions().Count == 0) { CommandReport = "No actions available"; return; }
        Open(null);
    }

    /// <summary>The operator leads the arm, and what its camera sent last.</summary>
    public bool HandOut => Controlled && _walker?.Hand is { Leaving: false };
    public (HandPacket Packet, double At)? HandSeen => _station.Hand is { } got && _walker?.Hand is { } now && got.Packet.Time >= now.Started ? got : null;
    /// <summary>Where the operator wants the tip, from the arm's base in the unit's frame [m].</summary>
    private Vec3 _handAim;
    /// <summary>The tool the operator asked for.</summary>
    public LeftBelow.Sim.Work.HandTool HandTool { get; private set; }
    public System.Collections.Generic.IReadOnlyList<LeftBelow.Sim.Work.HandTool> HandTools => _walker?.Params.Loadout.Arm?.Hand.Tools ?? System.Array.Empty<LeftBelow.Sim.Work.HandTool>();
    /// <summary>How far the operator wants the blade of a saw turned from upright [rad].</summary>
    public double BladeTurn { get; private set; }
    /// <summary>The blade is turned by so much, or (null) from upright to level and back.</summary>
    public void TurnBlade(double? by)
    {
        double to = by is { } d ? BladeTurn + d : System.Math.Abs(BladeTurn) < 0.01 ? System.Math.PI / 2 : 0;
        BladeTurn = to > System.Math.PI / 2 + 0.01 ? to - System.Math.PI : to < -System.Math.PI / 2 + 0.01 ? to + System.Math.PI : to;
    }
    public void PickTool(LeftBelow.Sim.Work.HandTool t) { foreach (var has in HandTools) if (has == t) HandTool = t; }

    /// <summary>Takes the arm in hand or folds it. Folding needs no link: it gives up by itself.</summary>
    public void TakeArm()
    {
        if (_walker is not { } w) return;
        CommandReport = w.Hand is not null || _link.SendCommand() ? TakeArmNow() : "Command lost, no link";
    }

    private string TakeArmNow()
    {
        if (_walker is not { } w) return "ARM not fitted";
        CloseMenu();
        StopNavigation();
        string said = _host.Run.Lead(Member);
        if (w.Hand is { } h) (_handAim, HandTool, BladeTurn) = (h.Wanted, h.Tool, 0);
        return said;
    }

    /// <summary>The mouse moved: the hand is to go to the left, up and further out by so much [m].</summary>
    public void LeadHand(double left, double up, double out_, bool grip)
    {
        if (_walker is not { Hand: { Leaving: false } h } w) return;
        // as its camera has it: to the side of where it points, along it, and straight up
        double yaw = System.Math.Atan2(_handAim.Y, _handAim.X), far = MathUtil.Hypot(_handAim.X, _handAim.Y);
        yaw += left / System.Math.Max(0.12, far);
        far += out_;
        Vec3 aim = GuidedHand.Within(new Vec3(far * System.Math.Cos(yaw), far * System.Math.Sin(yaw), _handAim.Z + up), w.Params.Chassis.BodySize, LeftBelow.Sim.Looks.ArmModel.Mount(w.Params), h.Params);
        // pressed against something it does not get ahead of itself, or the mouse would have to come all the way back
        if (HandSeen is { } seen)
        {
            Vec3 ahead = aim - seen.Packet.Tip;
            double most = seen.Packet.Touching ? 0.045 : 0.12;
            if (ahead.Length > most) aim = seen.Packet.Tip + ahead * (most / ahead.Length);
        }
        _handAim = aim;
        h.Order(aim, grip, HandTool, BladeTurn);
    }

    /// <summary>For smoke runs: the hand goes to a point of the world.</summary>
    public void LeadHandTo(Vec3 at, bool grip)
    {
        if (_walker is not { Hand: { } h } w) return;
        h.Order(_handAim = Mat3.FromQuat(w.Attitude).TransposeMultiply(at - w.Position) - LeftBelow.Sim.Looks.ArmModel.Mount(w.Params), grip, HandTool);
    }

    /// <summary>Debug: the unit's own idea of where it is jumps, as after a bad blow (to try putting the map right by hand).</summary>
    public void Twist()
    {
        if (_walker is not { } w) return;
        w.Estimator.Reset(w.Estimator.Position + new Vec3(0.5, -0.4, 0), Quat.FromAxisAngle(Vec3.UnitZ, 60 * MathUtil.Deg) * w.Estimator.Attitude, w.Estimator.GyroBias);
    }

    /// <summary>B: what is in the basket.</summary>
    public void ToggleBasket()
    {
        if (Menu is not null && _page is not null) { CloseMenu(); return; }
        if (_walker is not { Params.Loadout.Arm: not null }) { CommandReport = "ARM not fitted"; return; }
        Open("");
    }

    /// <summary>What the menu shows: what there is to do (null), the basket (""), or one thing out of it (<see cref="Heap.Id"/>).</summary>
    private string? _page;
    /// <summary>So many of a long list come before what is shown.</summary>
    private int _from;
    /// <summary>What stands over the keys.</summary>
    public string MenuTitle => _page is null || _walker is not { Params.Loadout.Arm: { } arm } w ? "ACTIONS"
        : _page != "" && Heaps(w).Find(h => h.Id == _page) is { } heap ? heap.Label : $"BASKET {w.Carried:F1}/{arm.Basket:F1} KG";

    private void Open(string? page)
    {
        (_page, _from) = (page, 0);
        Menu = new UnitAction?[MenuKeys.Length];
        UpdateMenu();
    }

    public void CloseMenu() => Menu = null;

    /// <summary>One of the menu's keys.</summary>
    public void Choose(int slot)
    {
        if (Menu?[slot] is not { } a) return;
        Menu = null;
        a.Do();
    }

    /// <summary>What is out of reach by now goes from the menu and what came into reach takes a free key; the others keep theirs.</summary>
    private void UpdateMenu()
    {
        if (Menu is not { } menu) return;
        if (!Controlled) { Menu = null; return; }
        List<UnitAction> now = _page is null ? Actions() : BasketActions();
        if (now.Count == 0) { Menu = null; return; }
        // folding up, standing up and going back are always on the last key, the basket on the one before it
        var free = new List<int>();
        var set = new UnitAction?[menu.Length];
        foreach (UnitAction a in now)
            if (a.Id is "fold" or "stand" or "back") set[^1] = a;
            else if (a.Id == "basket") set[^2] = a;
        for (int i = 0; i < menu.Length - 1; i++) if (set[i] is null) free.Add(i);
        now.RemoveAll(a => System.Array.IndexOf(set, a) >= 0);
        if (now.Count > free.Count)
        {
            // more than there are keys: a page at a time
            int room = free.Count - 1, pages = (now.Count + room - 1) / room, page = _from % pages;
            set[free[room]] = new UnitAction("more", "more", $"{page + 1} of {pages}", () => { _from = page + 1; Menu = new UnitAction?[MenuKeys.Length]; UpdateMenu(); });
            now = now.Skip(page * room).Take(room).ToList();
            free.RemoveAt(room);
        }
        foreach (int i in free) if (menu[i] is { } o) set[i] = now.Find(a => a.Id == o.Id);
        foreach (UnitAction a in now)
            if (!System.Array.Exists(set, m => m?.Id == a.Id) && free.FindIndex(i => set[i] is null) is >= 0 and var k) set[free[k]] = a;
        Menu = set;
    }

    /// <summary>Things in the basket that are alike, as one line.</summary>
    /// <param name="Place">The first of them (<see cref="World.Drop"/>).</param>
    private sealed record Heap(string Id, string Label, string Weight, int Place);

    private static List<Heap> Heaps(WalkerRobot w)
    {
        var l = new List<(string Id, string Name, double Mass, int Place, int Count)>();
        void Add(string id, string name, double mass, int place)
        {
            int i = l.FindIndex(h => h.Id == id);
            if (i < 0) l.Add((id, name, mass, place, 1)); else l[i] = l[i] with { Count = l[i].Count + 1 };
        }
        for (int i = 0; i < w.Spares.Count; i++)
        {
            LeftBelow.Sim.Robots.Payloads.Spare s = w.Spares[i];
            string left = s.Kind.Battery ? $" {s.Left * 100:F0} %" : s.Kind.Full > 1 ? $" {s.Left:F0} pcs" : "";
            Add($"{s.Kind.Id}{left}", s.Kind.Name + left, s.Kind.Mass, i);
        }
        for (int i = 0; i < w.Basket.Count; i++) Add(w.Basket[i].Name, w.Basket[i].Name, w.Basket[i].Mass, w.Spares.Count + i);
        return l.ConvertAll(h => new Heap(h.Id, (h.Count > 1 ? $"{h.Count}× " : "") + h.Name, h.Count > 1 ? $"{h.Mass:F2} kg each" : $"{h.Mass:F2} kg", h.Place));
    }

    /// <summary>The basket, or what can be done with one thing in it.</summary>
    private List<UnitAction> BasketActions()
    {
        var l = new List<UnitAction>();
        if (_walker is not { Params.Loadout.Arm: not null } w) return l;
        List<Heap> all = Heaps(w);
        if (_page != "" && all.Find(h => h.Id == _page) is { } it)
        {
            void Add(string id, string what, string where, System.Func<string> act) => l.Add(new UnitAction(id, what, where, () => CommandReport = _link.SendCommand() ? act() : "Command lost, no link"));
            foreach (ArmOption a in _world.UsesOf(w, it.Place))
            {
                string id = $"{a.Task} {_world.Units.ToList().IndexOf(a.Unit!)}";
                if (_world.Unlearnt(a.Task) is null) Add(id, ActionMenuPanel.What(a), a.Away <= 0 ? "on board" : ActionMenuPanel.Where(a), () => _world.Use(w, a));
                Add(id + " by hand", ActionMenuPanel.What(a), ByHand(a), () => Serve(w, a));
            }
            Add("drop", "put down", "ahead of the unit", () => _world.Drop(w, it.Place));
            l.Add(new UnitAction("back", "back", "basket", () => Open("")));
            return l;
        }
        _page = "";
        foreach (Heap h in all) l.Add(new UnitAction(h.Id, h.Label, h.Weight, () => Open(h.Id)));
        l.Add(new UnitAction("back", "back", all.Count == 0 ? "basket empty" : "actions", () => { if (Actions().Count > 0) Open(null); }));
        return l;
    }

    /// <summary>How far its operator has practised what the arm could learn to do by itself.</summary>
    private string ByHand(ArmOption a) => _world.Unlearnt(a.Task) is { } still ? $"by hand, practice {System.Math.Min(still.Done, still.Of)}/{still.Of}" : "by hand";

    /// <summary>A unit holds out its tray, and the arm is in the operator's hand.</summary>
    private string Serve(WalkerRobot w, ArmOption a)
    {
        CloseMenu();
        StopNavigation();
        string said = _world.Serve(w, a);
        if (w.Hand is { } h) (_handAim, HandTool, BladeTurn) = (h.Wanted, h.Tool, 0);
        return said;
    }

    private List<UnitAction> Actions()
    {
        var l = new List<UnitAction>();
        void Add(string id, string what, string where, System.Func<string> act) => l.Add(new UnitAction(id, what, where, () => CommandReport = _link.SendCommand() ? act() : "Command lost, no link"));
        if (_unit.Limp is { } limp)
        {
            if (limp.Asleep) Add("wake", "wake up", "sensors on, standby", () => _world.Wake(_unit));
            else if (limp.Folds) Add("sleep", "deep sleep", "network only, blind", () => _world.Sleep(_unit));
            if (limp.Folds) Add("stand", "stand up", limp.By is null ? "unfold legs" : "releases tow", () => _world.Unfold(_unit));
            return l;
        }
        if (_walker is { Armed: true, Fallen: false } w)
        {
            if (w.Hand is not null) Add("hand", "fold arm", "manual control ends", TakeArmNow);
            else if (w.Towing is { } o) Add("drop", "release " + World.NameOf(o), "end tow", () => _world.UseArm(w));
            else if (w.ArmJob is { } j) Add("stop", "stop arm", "abort " + j.What, () => _world.UseArm(w));
            else if (!w.Airborne) foreach (ArmOption a in _world.ArmOptions(w))
            {
                string id = $"{a.Task} {a.Index} {(a.Unit is null ? 0 : _world.Units.ToList().IndexOf(a.Unit))}";
                if (_world.Unlearnt(a.Task) is null) Add(id, ActionMenuPanel.What(a), ActionMenuPanel.Where(a), () => _world.UseArm(w, a));
                if (World.FirmwareOf(a.Task) is not null) Add(id + " by hand", ActionMenuPanel.What(a), ByHand(a), () => Serve(w, a));
            }
        }
        if (_host.Run.AtSource(Member)) Add("source", "identify source", "transmitter", () => _host.Run.Trace(Member));
        if (_walker is { Armed: true, Fallen: false, Airborne: false, Params.Loadout.Arm: not null, Hand: null, ArmJob: null, Towing: null })
            Add("hand", "manual arm", _host.Run.SwitchBy(Member) is not null && HandTools.Contains(LeftBelow.Sim.Work.HandTool.Gripper) ? "breaker" : _host.Run.WorkBy(Member) ?? "mouse control", TakeArmNow);
        if (_host.Run.SwitchBy(Member) is not null && _walker?.Hand is null) Add("switch", "close breaker", _walker is { Armed: true } ? "automatic, loud" : "arm required", () => _host.Run.Throw(Member));
        if (_host.Run.CanRead(Member)) Add("papers", "scan documents", "filing cabinet", () => _host.Run.ReadPapers(Member));
        if (_host.Run.NoteBy(Member) is { } note) Add("note", "scan note", note.On is null ? "" : "on the body", () => _host.Run.ScanNote(Member));
        LiftUse here = _unit.Fallen || Member.Out ? LiftUse.None : _host.Run.Offers(Member);
        if (here != LiftUse.None && Member.Ride is null)
            Add("lift", here switch { LiftUse.Down => "lift down", LiftUse.Up => "lift up", _ => "entry" }, here == LiftUse.Out ? "deliver, 2x extract" : "freight lift", () => _host.Run.Use(Member));
        if (_walker is { Params.Loadout: { Arm: null, Utility: { } u }, UtilitySpent: false, PatchDone: null, Fallen: false } p && p.Integrity < 0.995)
            l.Add(new UnitAction("patch", "repair self", $"utility pack, {u.Time:F0} s", Patch));
        if (_walker is { } hauler)
            foreach (LineOption o in _world.LineOptions(hauler))
            {
                string what = o.Line.Kind == LineKind.Fibre ? "fibre" : "power cable";
                Add($"line {o.Task} {o.Line.Kind} {o.Line.Id}", o.Task switch { LineTask.Put => $"put down {what}", LineTask.Take => $"take {what}", _ => $"connect {what}" },
                    o.Task switch { LineTask.Put => $"{o.Line.Left:F0} m left", LineTask.Tie => "at the entry", _ => ActionMenuPanel.Way(o.Away, o.Turn) }, () => _world.UseLine(hauler, o));
            }
        if (_nav is { Active: true }) l.Add(new UnitAction("halt", "hold position", NavLine, () => { StopNavigation(); CommandReport = "Holding position"; }));
        else foreach (HopperDebugView v in _host.On(Site))
            if (!ReferenceEquals(v, this) && v.Afoot && !_unit.Fallen) l.Add(new UnitAction("follow " + v.Member.Index, $"follow {v.Member.Kind.Code}", "on its track", () => FollowUnit(v)));
        if (_walker is { Params.Loadout.Arm: not null, Fallen: false } b)
            l.Add(new UnitAction("basket", "basket", $"{b.Carried:F1}/{b.Params.Loadout.Arm!.Basket:F1} kg", () => Open("")));
        if (World.CanRun(_unit) && !_unit.Fallen && !_unit.Airborne) Add("fold", "fold", "standby, drive off", () => _world.Fold(_unit));
        return l;
    }

    /// <summary>The way the signal takes, where the base believes the unit and the relays are.</summary>
    private void UpdateRadioPath()
    {
        if (!Afoot || _link.Wired || _station.LastFrame is not { } at || _mapView is { Shown: BaseMapView.Mode.Off }) { _pathView.Visible = false; return; } // (a fibre is drawn as such)
        var points = new List<Vector3> { SimConvert.ToGodot(at.Position) };
        var rssi = new List<double>();
        foreach (LeftBelow.Sim.Radio.RadioHop h in _link.Route()) { points.Add(NodeOnMap(h.Node)); rssi.Add(h.Rssi); }
        _pathView.Draw(points, rssi, _world.Time - _link.LastAckTime < 0.5, ReferenceEquals(_host.Hopper, this), GetProcessDeltaTime());
    }

    /// <summary>Where on a relay its line ends: the top.</summary>
    private static readonly Vector3 Antenna = new(0, 0.027f, 0);

    /// <summary>Where the operator has a node of the network: the antenna, a relay as it is marked, the unit on the fibre.</summary>
    private Vector3 NodeOnMap(int node)
    {
        double floor = _station.Map.FloorZ ?? 0;
        if (node == 0) return SimConvert.ToGodot(_link.BasePosition, floor + _link.Params.BaseAntennaHeight);
        if (node <= _relayMarkers.Count) return _relayMarkers[node - 1].Position + Antenna;
        int shared = node - 1 - _link.Relays.Count;
        if (shared < _link.SharedRelays.Count)
        {
            Vec3 there = _link.SharedRelays[shared];
            foreach (HopperDebugView v in _host.On(Site))
                if (v._link.Relays.IndexOf(there) is >= 0 and var k && k < v._relayMarkers.Count) return v._relayMarkers[k].Position + Antenna;
            return SimConvert.ToGodot(there);
        }
        shared -= _link.SharedRelays.Count;
        if (shared < _link.Mates.Count)
        {
            LeftBelow.Sim.Radio.RadioMate mate = _link.Mates[shared];
            foreach (HopperDebugView v in _host.On(Site))
                if (ReferenceEquals(v._link, mate.Link) && v._station.LastFrame is { } seen) return SimConvert.ToGodot(seen.Position);
            return SimConvert.ToGodot(mate.At);
        }
        shared -= _link.Mates.Count;
        if (shared >= _link.WiredNodes.Count) return SimConvert.ToGodot(_link.BasePosition, floor);
        // the end of a fibre on the floor, or a unit that hangs on one
        Vec3 wired = _link.WiredNodes[shared];
        foreach (Line l in _world.Lines)
            if (l.Serves && new Vec2(l.End.X - wired.X, l.End.Y - wired.Y).Length < 0.01) return SimConvert.ToGodot(l.Told[^1] with { Z = floor + 0.12 });
        foreach (HopperDebugView v in _host.On(Site))
            if (v._link.Wired && (v.Unit.Position - wired).Length < 0.6 && v._station.LastFrame is { } tied) return SimConvert.ToGodot(tied.Position);
        return SimConvert.ToGodot(wired);
    }

    /// <summary>The hostile machines, in the truth view only.</summary>
    private void UpdateThing()
    {
        for (int i = 0; i < _thingViews.Count; i++) _thingViews[i].Visible = i < _world.Things.Count && SharedShown;
        for (int i = 0; i < _world.Things.Count; i++) UpdateThing(_world.Things[i], i);
    }

    private void UpdateThing(LeftBelow.Sim.Creatures.Thing thing, int index)
    {
        if (index >= _thingViews.Count)
        {
            var made = CreatureView.Build(thing.Breed, index);
            AddChild(TrueLayer.Put(made));
            _thingViews.Add(made);
        }
        CreatureView view = _thingViews[index];
        view.Visible = SharedShown;
        view.Show(thing, _world.Time);
    }

    /// <summary>First occupied map cell along the ray (marching 2 cm steps, read-only queries).</summary>
    private Vec3? PickOnMap(Vec3 from, Vec3 dir)
    {
        SiteMap map = _host.CloudOf(Site).Map;
        for (double t = 0.05; t < 30; t += 0.02)
            if (map.Nearest(from + dir * t, 0.04) is { } at) return at;
        return null;
    }

    /// <summary>The operator's keys, before the simulation goes on (the host calls it every frame).</summary>
    private bool _demoSent;

    public void ReadKeyboard()
    {
        if (_walker is { } walker) { ReadWalkerKeys(walker); return; }
        if (_hopper is null) return;
        HopperInput input = _hopper.Input;
        // retracing after a link loss: the unit steers itself (and the operator's keys would not reach it anyway)
        if (_hopper.Recovery is { State: LeftBelow.Sim.Firmware.RecoveryState.Retracing }) return;
        if (_world.Time < _spinUntil)
        {
            // a scan spin: one slow turn on the spot (the base registers it against its anchors)
            input.Stick = new Vec2(0, 0);
            input.StickWorld = null;
            input.Jump = false;
            input.YawRate = 1.5;
            return;
        }
        if (_spinUntil > 0) { input.YawRate = 0; _spinUntil = 0; }
        // `godot -- --demo-hop`: hop forward without a keyboard (screenshots, smoke runs).
        string[] args = OS.GetCmdlineUserArgs();
        if (System.Array.IndexOf(args, "--demo-hop") >= 0)
        {
            input.StickWorld = _world.Time > 1 ? new Vec2(0, 0.6) : new Vec2(0, 0);
            return;
        }
        // `godot -- --demo-goto`: after a second, send the robot 1.5 m north into open floor (as a right click would).
        if (System.Array.IndexOf(args, "--demo-goto") >= 0)
        {
            if (_world.Time > 1 && _hopper.Assist.State == GoToState.Idle)
                _hopper.Assist.GoTo(new Vec2(_level.Spawn.X, _level.Spawn.Y + 1.5), _world.Time);
            return;
        }
        // `godot -- --demo-map`: a tour of the start room (screenshots of the base station's map).
        if (System.Array.IndexOf(args, "--demo-map") >= 0)
        {
            Vec2[] tour = { new(0, 1.5), new(1.0, 1.5), new(0, 0) };
            // a pause after each arrival: chaining hops straight into a new leg can tip the robot (DECISIONS.md, open)
            if (_hopper.Assist.State == GoToState.Going) _tourNext = _world.Time + 1.5;
            else if (_world.Time > 1 && _world.Time >= _tourNext && _tourLeg < tour.Length)
                _hopper.Assist.GoTo(_level.Spawn + tour[_tourLeg++], _world.Time);
            return;
        }
        if (!Controlled)
        {
            if (_hopper.Assist.State == GoToState.Going) return; // goes on by itself while the operator is at another unit
            input.StickWorld = new Vec2(0, 0);
            input.Jump = false;
            input.YawRate = 0;
            return;
        }
        bool manual = Pressed(Key.W, Key.Up) || Pressed(Key.S, Key.Down) || Pressed(Key.A, Key.Left) || Pressed(Key.D, Key.Right)
                      || Input.IsKeyPressed(Key.Space) || Input.IsKeyPressed(Key.Q) || Input.IsKeyPressed(Key.E);
        if (manual) TakeOver();
        if (_hopper.Assist.State == GoToState.Going)
        {
            if (!manual) return; // the assist is steering
            _hopper.Assist.Cancel(); // any movement key takes the robot back
        }
        float fwd = (Pressed(Key.W, Key.Up) ? 1 : 0) - (Pressed(Key.S, Key.Down) ? 1 : 0);
        float left = (Pressed(Key.A, Key.Left) ? 1 : 0) - (Pressed(Key.D, Key.Right) ? 1 : 0);
        // as with every other unit: forward is where it faces, whichever way the map is turned
        float scale = (Input.IsKeyPressed(Key.Ctrl) ? 0.35f : Input.IsKeyPressed(Key.Shift) ? 1f : 0.8f) / (fwd != 0 && left != 0 ? Mathf.Sqrt2 : 1);
        input.StickWorld = null;
        input.Stick = new Vec2(fwd * scale, left * scale);
        input.Jump = Input.IsKeyPressed(Key.Space);
        input.YawRate = ((Input.IsKeyPressed(Key.Q) ? 1 : 0) - (Input.IsKeyPressed(Key.E) ? 1 : 0)) * 1.5;
    }

    private static bool Pressed(Key a, Key b) => Input.IsKeyPressed(a) || Input.IsKeyPressed(b);

    /// <summary>What a <see cref="FilmCast"/> has it do, in its own frame [m/s, rad/s] (null: the keys drive it).</summary>
    public (Vec2 Velocity, double Turn)? Directed { get; set; }

    /// <summary>The walker is driven in its own frame (W forward, A / D sideways, Q / E turn), like a vehicle.</summary>
    private void ReadWalkerKeys(WalkerRobot w)
    {
        if (Member.Ride is not null) { if (w.Pilot is { Steering: true } onLift) onLift.Release(); w.Input.Velocity = new Vec2(0, 0); w.Input.TurnRate = 0; return; } // on the lift
        if (w.Laser is { Busy: true }) return; // the sweep turns it; Z stops it
        WalkerInput input = w.Input;
        input.Force = input.Bold = false;
        w.Watched = Controlled || Directed is not null;
        ChassisParams p = w.Params.Chassis;
        if (w.Pilot is not { Steering: true }) { input.Gait = _walkerGait; input.SitUp = _sitUp; }
        if (_world.Time < _spinUntil)
        {
            input.Velocity = new Vec2(0, 0);
            input.TurnRate = SpinRate;
            input.RearUp = false;
            if (Seated && Heard) TakeOff(); // (it cannot turn on the floor)
            return;
        }
        if (_spinUntil > 0) { input.TurnRate = 0; _spinUntil = 0; }
        // `godot -- --demo-team`: all of them drive about by themselves, a drone explores (long runs, --perf)
        if (System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--demo-team") >= 0 && _world.Time > 1)
        {
            if (w.Drive is Scout) { if (!_demoSent) { _demoSent = true; Explore(); } return; }
            double t = _world.Time + 1.7 * _relayBodies.Count;
            input.Velocity = new Vec2(0.6 * p.TopSpeed, 0);
            input.TurnRate = t % 9 < 2.5 ? 0.7 * p.TopTurn : 0;
            return;
        }
        if (Directed is { } told) // (a film's cast)
        {
            if (Seated) TakeOff();
            (input.Velocity, input.TurnRate, input.RearUp) = (told.Velocity, told.Turn, false);
            return;
        }
        if (!Controlled)
        {
            if (w.Pilot is { Steering: true }) return; // goes on by itself while the operator is at another unit
            input.Velocity = new Vec2(0, 0);
            input.TurnRate = 0;
            input.RearUp = false;
            return;
        }
        // `godot -- --demo-run`: runs about as fast as it can and turns off before what it sees coming (looks at the live picture and the map)
        if (System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--demo-run") >= 0)
        {
            double end = input.Ahead?.End ?? 9;
            input.Bold = end > 1.6;
            input.Velocity = new Vec2(_world.Time < 2 ? 0 : input.Bold ? p.RunSpeed : 0.5 * p.TopSpeed, 0);
            input.TurnRate = end < 1.6 ? 0.8 * p.TopTurn : 0;
            return;
        }
        // `godot -- --demo-drive`: forward without a keyboard (screenshots, smoke runs)
        if (System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--demo-drive") >= 0)
        {
            input.Velocity = new Vec2(_world.Time > 1 ? 0.6 * p.TopSpeed : 0, 0);
            return;
        }
        double fwd = (Pressed(Key.W, Key.Up) ? 1 : 0) - (Pressed(Key.S, Key.Down) ? 1 : 0);
        double left = (Pressed(Key.A, Key.Left) ? 1 : 0) - (Pressed(Key.D, Key.Right) ? 1 : 0);
        double turn = (Input.IsKeyPressed(Key.Q) ? 1 : 0) - (Input.IsKeyPressed(Key.E) ? 1 : 0);
        bool moved = fwd != 0 || left != 0 || turn != 0;
        // a drone on the floor takes off when it is told to go somewhere (not by the key that was held while it landed)
        if (!Seated) _keysFree = false;
        else if (!moved) _keysFree = true;
        else if (_keysFree && Heard) TakeOff();
        // Shift: run, whatever low lies in the way; Ctrl: creep; both: on over what it refuses
        bool run = Input.IsKeyPressed(Key.Shift), creep = Input.IsKeyPressed(Key.Ctrl), slow = creep || !run && _walkerGait == WalkerGait.Crawl;
        double v = slow ? p.CarefulSpeed : p.TopSpeed;
        // what cannot step sideways steers with those keys
        if (!p.Strafes) { turn = System.Math.Clamp(turn + left, -1, 1); left = 0; }
        if (moved && Heard) TakeOver();
        if (w.Pilot is { Steering: true } pilot)
        {
            // it drives itself; the sticks take over again, if they reach it
            if (!moved || !Heard) return;
            pilot.Release();
            StopExploring();
        }
        double k = fwd != 0 && left != 0 ? 1 / System.Math.Sqrt(2) : 1;
        if (run && !slow && fwd > 0 && left == 0) v = p.RunSpeed;
        input.Velocity = new Vec2(fwd * v * k, left * v * k);
        input.TurnRate = turn * (slow ? p.CarefulTurn : p.TopTurn);
        input.RearUp = Input.IsKeyPressed(Key.Space);
        input.Bold = run && !creep;
        input.Force = run && creep; // the operator insists
        if (input.Bold) input.Gait = WalkerGait.Auto;
        else if (creep) input.Gait = WalkerGait.Crawl;
    }

    private readonly List<MeshInstance3D> _flying = new();

    /// <summary>What is in the air (the true view only).</summary>
    private void UpdateThrown()
    {
        for (int i = 0; i < System.Math.Max(_flying.Count, _world.Thrown.Count); i++)
        {
            if (i >= _flying.Count)
            {
                var m = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.03f, Height = 0.06f, RadialSegments = 10, Rings = 6 }, MaterialOverride = ModelNodes.Paint(Paints.Limb) };
                AddChild(TrueLayer.Put(m));
                _flying.Add(m);
            }
            _flying[i].Visible = SharedShown && i < _world.Thrown.Count;
            if (i < _world.Thrown.Count) _flying[i].Position = SimConvert.ToGodot(_world.Thrown[i].At);
        }
    }

    /// <summary>What both units share: the dToF cloud, the sounder's echoes, moving returns, the go-to target.</summary>
    private void BuildOverlays()
    {
        // the way in is known: a frame on the floor
        var frame = new ImmediateMesh();
        frame.SurfaceBegin(Mesh.PrimitiveType.LineStrip);
        foreach (var (x, y) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1), (-1, -1) }) frame.SurfaceAddVertex(SimConvert.ToGodot(new Vec2(_level.Spawn.X + 0.6 * x, _level.Spawn.Y + 0.6 * y), 0.02));
        frame.SurfaceEnd();
        AddChild(new MeshInstance3D
        {
            Name = "WayIn", Mesh = frame, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color("#7c8b99") },
        });

        _cloud = new MultiMeshInstance3D
        {
            Name = "TofPoints",
            Multimesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                Mesh = new BoxMesh { Size = new Vector3(0.012f, 0.012f, 0.012f) },
                InstanceCount = CloudFrames * 64,
                VisibleInstanceCount = 0,
            },
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_cloud);
        AddChild(_echoView);
        AddChild(_marksView);
        AddChild(_pathView);
        _movers = new MultiMeshInstance3D
        {
            Name = "MovingPoints",
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new BoxMesh { Size = new Vector3(0.04f, 0.04f, 0.04f) }, InstanceCount = 512, VisibleInstanceCount = 0 },
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = MovingColour },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_movers);
        _unitDots = new MultiMeshInstance3D
        {
            Name = "MovingPoints",
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new BoxMesh { Size = new Vector3(0.04f, 0.04f, 0.04f) }, InstanceCount = 512, VisibleInstanceCount = 0 },
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = UnitColour },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_unitDots);
        _targetMarker = new MeshInstance3D
        {
            Name = "Target",
            Mesh = new TorusMesh { InnerRadius = 0.3f, OuterRadius = 0.35f, Rings = 32 },
            MaterialOverride = _targetMaterial,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        AddChild(_targetMarker);
        AddChild(new MeshInstance3D
        {
            Name = "Route", Mesh = _routeMesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color("#3fc6ff"), NoDepthTest = true },
        });
    }

    /// <summary>Draws the state after the simulation went on (the host calls it every frame).</summary>
    public void UpdateVisuals()
    {
        if (_bodyView is null) return;
        if (_mapView is not null) _mapView.Afoot = Afoot;
        UpdateCloud();
        SnapRelays();
        UpdateTarget();
        _bodyView.Update(_world.Time);
        UpdateMenu();
        UpdateLaid();
        UpdateRadioPath();
        foreach (Node3D m in _relayBodies) m.Visible = SharedShown;
        foreach (var (m, gone) in _leftBodies) m.Visible = SharedShown && gone?.Invoke() != true;
        if (_primary) { UpdateThing(); UpdateThrown(); }
        UpdateEcho();
        UpdateMovers();
        if (_walker is { } w)
        {
            if (w.ArmReport is { } said) { CommandReport = said; w.ArmReport = null; }
            _hud.Text = WalkerLine(w) + RadioLine();
            return;
        }
        Hopper h = _hopper!;
        _hud.Text =
            $"t {_world.Time,6:F2} s   {h.Phase,-8} lift-offs {h.Hops,3}   last apex {h.LastApex * 100,5:F1} cm  hop {h.LastHopLength * 100,5:F1} cm   " +
            $"battery {h.Battery.Soc * 100,5:F1} %  {h.Battery.Voltage:F2} V  {h.Power.Total:F2} W" +
            (h.Fallen ? "   FALLEN (T: reset)" : "") + (Paused ? "   PAUSED" : "") + (TimeScale != 1.0 ? $"   SPEED x{TimeScale:0.##}" : "") + "\n" +
            $"dToF {h.Tof?.Last?.ValidCount ?? 0,2}/64 zones   assist {h.Assist.State}" +
            (h.Assist.Target is { } tg ? $" to ({tg.X:F2}, {tg.Y:F2})" : "") +
            (h.Assist.Lean is { } ln ? $"  lean {Mathf.RadToDeg(ln):F1} deg" : "") + $"   learned hop k {h.Assist.HopK:F2} m\n" +
            RadioLine();
    }

    private string WalkerLine(WalkerRobot w)
    {
        ILocomotion q = w.Drive;
        WalkerEstimator e = w.Estimator;
        return $"t {_world.Time,6:F2} s   {q.Status}" +
               $"  speed {MathUtil.Hypot(q.Velocity.X, q.Velocity.Y) * 100,3:F0} cm/s   battery {w.Battery.Soc * 100,5:F1} %  {w.Power.Total:F2} W" +
               (w.Limp is not null ? "   LIMP" : w.Fallen ? "   FALLEN (getting up)" : "") + (q.Stalled ? "   NO FOOTHOLD" : "") + (Paused ? "   PAUSED" : "") +
               (TimeScale != 1.0 ? $"   SPEED x{TimeScale:0.##}" : "") + "\n" +
               $"dToF {w.Tof?.Last?.ValidCount ?? 0,2}/64 zones   Kalman: ±{e.PositionSigma * 100:F1} cm ±{Mathf.RadToDeg(e.YawSigma):F1}°  " +
               $"legs {e.LegUpdates}  still {e.StillUpdates}  slam {e.SlamUpdates}   debug: off by {(e.Position - w.Position).Length * 100:F1} cm\n";
    }

    private string RadioLine()
    {
        RadioLink l = _link;
        BaseStation b = _station;
        Matcher m = b.Matcher;
        MapCorrection c = b.Correction;
        return $"radio {l.Rssi,4:F0} dBm  loss {l.PacketErrorRate * 100,3:F0} %  queue {l.Queued,3}  {l.Throughput,3:F0} kbit/s  " +
               $"latency {l.Latency * 1000,3:F0} ms   base: {b.Map.Count} cells, matched {m.Accepted}/{m.Runs}, loops {m.Loops}, " +
               $"correction ({c.Translation.X:F2}, {c.Translation.Y:F2}, {c.Translation.Z:F2}) m {Mathf.RadToDeg(c.Theta):F1} deg, " +
               $"applied {_unit.CorrectionsApplied}x\n" +
               (b.LastFrame is PlacedFrame f ? $"debug: base station's robot pose vs truth {(f.Position - _unit.Position).Length * 100:F0} cm" : "");
    }

    private void UpdateCloud()
    {
        MultiMesh mm = _cloud.Multimesh;
        if (_world.Time - _lastFrameAt > 1.0 && mm.VisibleInstanceCount > 0) { mm.VisibleInstanceCount = 0; return; } // nothing arriving
        if (!_cloudDirty) return;
        _cloudDirty = false;
        int n = 0;
        foreach (var f in _frames)
            foreach (var p in f)
            {
                if (n >= mm.InstanceCount) break;
                mm.SetInstanceTransform(n, new Transform3D(Basis.Identity, SimConvert.ToGodot(p.Point)));
                // near: yellow, far (4 m): blue
                float k = Mathf.Clamp((float)p.Range / 4f, 0, 1);
                mm.SetInstanceColor(n, new Color(1f - k * 0.8f, 0.9f - k * 0.5f, 0.2f + k * 0.8f));
                n++;
            }
        mm.VisibleInstanceCount = n;
    }
}
