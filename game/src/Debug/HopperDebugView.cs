using Godot;
using System.Collections.Generic;
using System.Linq;
using Saltopto.Game.Terminal;
using Saltopto.Base;
using Saltopto.Base.Mapping;
using Saltopto.Sim;
using Saltopto.Sim.Firmware;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Design;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Play;
using Saltopto.Sim.Protocol;
using Saltopto.Sim.Radio;
using Saltopto.Sim.Robots;
using Saltopto.Sim.Robots.Locomotion;
using Saltopto.Sim.Robots.Walkers;
using Saltopto.Sim.Sensors;

namespace Saltopto.Game.Debug;

/// <summary>
/// Debug "truth" view of one unit (a hopper, or with <c>walker</c> the quadruped) driven by the simulation: body, props (glow = thrust), leg and foot (green on the
/// ground), heading marker, the dToF points of the last seconds (placed with the robot's own pose estimate, coloured by
/// range), and a telemetry line. The robot's radio carries the frames to a base station whose map (built from packets
/// only, see <see cref="BaseMapView"/>) is drawn too, and whose pose correction goes back to the robot.
/// Keyboard: WASD / arrows hop relative to the camera, Space hop in place, Q / E turn, Shift gentle, T reset, P pause,
/// M slow motion, V dToF points, B base station map (points / surface / both / off). Right click on the floor: hop
/// there (on-board assist). Not what the player sees.
/// Walker: W / S forward and back, A / D sideways, Q / E turn, Shift slow (crawl speed), G gait (auto, crawl, trot),
/// H sit up (looks over things), Space held: rear up against a wall or box, K twice: fire the shotgun.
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
    /// <summary>Drop a model scene here to replace the placeholder (origin on the floor, facing +Z).</summary>
    private const string ThingModelPath = "res://models/thing.tscn";
    private readonly List<Node3D> _thingViews = new();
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
    private RadioLink _link = null!;
    private BaseStation _station = null!;
    private BaseMapView? _mapView;
    private int _tourLeg;
    private double _tourNext;

    private UnitBodyView? _bodyView;
    private readonly RadioPathView _pathView = new();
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
    /// <summary>The walker (null when the hopper went in).</summary>
    public WalkerRobot? Walker => _walker;
    /// <summary>Whichever unit went in.</summary>
    public IRobot Unit => _unit;
    public RadioLink Link => _link;
    /// <summary>The first Thing (debug panel); all of them are in <see cref="Things"/>.</summary>
    public Saltopto.Sim.Creatures.Thing? Thing => _world.Things.Count > 0 ? _world.Things[0] : null;
    public IReadOnlyList<Saltopto.Sim.Creatures.Thing> Things => _world.Things;
    public Saltopto.Sim.Missions.Mission Mission => _mission;
    private Saltopto.Sim.Missions.Mission _mission = null!;
    private MeshInstance3D? _cabinetView;

    /// <summary>The cabinet in the truth view (the level's meshes were built before the mission placed it).</summary>
    private void UpdateCabinet()
    {
        if (_cabinetView is null)
        {
            Vec3 s = Saltopto.Sim.Missions.Mission.CabinetSize;
            _cabinetView = new MeshInstance3D
            {
                Name = "Cabinet",
                Mesh = new BoxMesh { Size = new Vector3((float)s.X, (float)s.Z, (float)s.Y) },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.25f, 0.32f, 0.28f), Roughness = 0.7f },
            };
            AddChild(_cabinetView);
        }
        Prim? cab = null;
        foreach (Prim p in _level.Terrain.Prims) if (p.Kind == "cabinet") cab = p;
        if (cab is null) return;
        _cabinetView.Position = SimConvert.ToGodot(cab.Center);
        _cabinetView.Basis = new Basis(Vector3.Up, (float)System.Math.Atan2(cab.Rotation.M10, cab.Rotation.M00));
        _cabinetView.Visible = SharedShown;
    }
    public BaseStation Station => _station;
    public BunkerLevel Level => _level;
    /// <summary>The unit did something on command that has a sound (its cue, SoundBank.Cues).</summary>
    public event System.Action<string>? Acted;
    public bool Paused { get => _host.Paused; set => _host.Paused = value; }

    /// <summary>Simulated seconds per real second (debug: M toggles 0.1, the terminal's debug panel sets others).</summary>
    public double TimeScale { get => _host.TimeScale; set => _host.TimeScale = value; }

    /// <summary>The run from the start (T).</summary>
    public void Reset() => _host.Restart();
    /// <summary>The unit this view belongs to, on this view's floor.</summary>
    public Saltopto.Sim.Play.TeamUnit Member { get; }
    /// <summary>What one press takes back [s].</summary>
    private const double EraseSeconds = 5;

    /// <summary>The unit tumbled: what it recorded meanwhile comes out of the map.</summary>
    private void EraseLast()
    {
        var (frames, points) = _station.Erase(EraseSeconds);
        _frames.Clear();
        _cloudDirty = true;
        CommandReport = frames + points == 0 ? "Nothing on record to erase"
            : _station.Relocating ? $"Last {EraseSeconds:F0} s erased ({frames} frames). Turn on the spot: the unit looks for its place" : $"Last {EraseSeconds:F0} s erased ({frames} frames)";
    }

    /// <summary>The camera's servo, by a command over the radio.</summary>
    private void TiltCamera(double degrees)
    {
        if (_unit.Modules.Camera is not { } cam) { CommandReport = "This unit has no camera"; return; }
        double max = Saltopto.Sim.Sensors.CameraParams.MaxTilt, to = System.Math.Clamp(cam.Tilt + degrees * MathUtil.Deg, -max, max);
        if (System.Math.Abs(to - cam.Tilt) < 1e-6) { CommandReport = "The camera is at its stop"; return; }
        if (!_link.SendCommand()) { CommandReport = "Camera tilt failed: no ack from the unit"; return; }
        _unit.Configure(_unit.Modules with { Camera = cam with { Tilt = to } });
        double deg = System.Math.Round(to / MathUtil.Deg);
        CommandReport = deg == 0 ? "Camera level with the dToF" : $"Camera {System.Math.Abs(deg):F0}° {(deg > 0 ? "up" : "down")}";
    }

    /// <summary>What the terminal calls the unit this radio is on.</summary>
    public string NameOf(Saltopto.Sim.Radio.RadioLink link)
    {
        foreach (HopperDebugView v in _host.On(Site)) if (ReferenceEquals(v._link, link)) return v.Member.Kind.Code;
        return "another unit";
    }
    public IReadOnlyList<Saltopto.Sim.Play.TeamUnit> Team => _host.Run.Team;
    public Saltopto.Sim.Play.Site Site { get; }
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
            if (_bodyView is not null) _bodyView.Shown = value;
        }
    }
    private bool _truthShown = true;
    /// <summary>Whether the creatures and the cabinet are drawn (they stay when this unit leaves the floor).</summary>
    public bool SharedShown { get; set; } = true;

    private readonly InstrumentMarksView _marksView = new();

    /// <param name="primary">The first unit on this floor: draws the creatures too.</param>
    public HopperDebugView(LevelDebugView host, Saltopto.Sim.Play.TeamUnit member, Saltopto.Sim.Play.Site site, Camera3D camera, bool primary)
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
        _bodyView = new UnitBodyView(_unit) { Shown = _truthShown };
        AddChild(_bodyView);
        BuildOverlays();
        _mapView = new BaseMapView(_station, _host.CloudOf(Site)) { Design = _walker?.Params.Chassis };
        AddChild(_mapView);
        if (System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--demo-map") >= 0) _mapView.SetMode(BaseMapView.Mode.Both);
        var ui = new CanvasLayer();
        _hud = new Label { AnchorTop = 1, AnchorBottom = 1, OffsetTop = -106, OffsetLeft = 12 };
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
        _unit = Member.Robot;
        _hopper = _unit as Hopper;
        _walker = _unit as WalkerRobot;
        _link = Member.Link;
        _mission = Site.Mission;
        _station = new BaseStation(new BaseStationParams { DisplayEveryBatches = 1, StanceFloor = true, SpinScan = true, PoseGraph = true, DetectMotion = true, LidarMatch = true },
            new MapBounds(_level.Terrain.Origin, _level.Terrain.Size)); // the site's size is known to the operator
        if (_walker is { } body)
        {
            Vec3 size = body.Params.Chassis.BodySize;
            bool legs = body.Params.Chassis is Saltopto.Sim.Robots.Locomotion.StepperParams { Balancing: false };
            _station.Reach = 0.5 * MathUtil.Hypot(size.X, size.Y) + (legs ? 0.12 : 0.05);
            _station.Stands = body.Params.Chassis.RideHeight;
            _station.Rolls = body.Params.Chassis is Saltopto.Sim.Robots.Locomotion.RoverParams;
        }
        else (_station.Reach, _station.Stands) = (0.1, 0.1);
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
        if (_primary) UpdateCabinet();
        // --meet=husk: one of that kind 2.2 m ahead (smoke runs)
        if (_primary && Site.Floor == 0)
            foreach (string a in OS.GetCmdlineUserArgs())
                if (a.StartsWith("--meet=") && System.Array.Find(Saltopto.Sim.Creatures.Breed.All, b => b.Name.Equals(a["--meet=".Length..], System.StringComparison.OrdinalIgnoreCase)) is { } kind)
                    _world.AddPack(_level, new Rng(5), new Saltopto.Sim.Creatures.ThingParams { Breed = kind }, new Vec2(_unit.Position.X, _unit.Position.Y + 1.4));
        _marksView.Attach(_station);
        _marksView.Runner = _host.Runner;

        _link.CorrectionSource = () => _station.Correction;
        _mapView?.Attach(_station);
        _cloudDirty = true;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Controlled) return;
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
        switch (key.Keycode)
        {
            case Key.T: _host.Restart(); break;
            case Key.X: DropRelay(); break;
            case Key.L: FireStrobe(); break;
            case Key.Z: LaserSweep(); break;
            case Key.C: ScanSpin(); break;
            case Key.P: Paused = !Paused; break;
            case Key.U: UseLift(); break;
            case Key.M: TimeScale = TimeScale == 1.0 ? 0.1 : 1.0; break;
            case Key.Backspace: EraseLast(); break;
            case Key.Home: Lead(); break;
            case Key.Pageup: TiltCamera(15); break;
            case Key.Pagedown: TiltCamera(-15); break;
            case Key.V: _cloud.Visible = !_cloud.Visible; break;
            case Key.B: _mapView?.NextMode(); break;
            case Key.Key1 when _walker is not null: DropDecoy(); break;
            case Key.Key2 when _walker is not null: SetMine(); break;
            case Key.Key3 when _walker is not null: LightFlamer(); break;
            case Key.Key4 when _walker is not null: SwitchSiren(); break;
            case Key.Key5 when _walker is not null: SwitchTurret(); break;
            case Key.Key7 when _walker is not null: ReleaseFibre(); break;
            case Key.Key8 when _walker is not null: Chirp(); break;
            case Key.Key9 when _walker is not null: ThrowFlashbang(); break;
            case Key.Key0 when _walker is not null: FireLauncher(); break;
            case Key.N when _walker?.Pilot is not null: GoHome(); break;
            case Key.I when _walker is not null: Explore(); break;
            case Key.O: Dock(); break;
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
                    Scout => _sitUp ? "Landing: rotors off on the floor" : "Taking off",
                    Rover => "Wheels do not sit",
                    _ => _sitUp ? "Sitting up: looking over" : "Standing",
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
        if (_link.RelaysLeft <= 0) { CommandReport = "No relays left on the unit"; return; }
        if (!_link.SendCommand()) { CommandReport = "Relay command lost: no link, try again"; return; }
        _link.DropRelay(_unit.Position);
        Vec3 at = _station.LastFrame?.Position ?? _unit.Position;
        double yaw = _unit.Attitude.Yaw;
        Vec3 here = _unit.Position;
        Node3D marker = PartLook.OnMap(PartCatalogue.Relay, new Color("#9ad8ff"), yaw), body = PartLook.Standing(PartCatalogue.Relay, new Vec3(here.X, here.Y, _world.Terrain.Height(here.X, here.Y)), yaw);
        marker.Position = SimConvert.ToGodot(new Vec2(at.X, at.Y), _station.Map.FloorZ ?? at.Z - 0.1);
        AddChild(body);
        _relayBodies.Add(body);
        AddChild(marker);
        _relayMarkers.Add(marker);
        Acted?.Invoke("relay_deploy");
        CommandReport = $"Relay {_link.Relays.Count} dropped, {_link.RelaysLeft} left";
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
        if (_hopper?.Laser is { Busy: true }) { CommandReport = "Laser sweep running"; return; }
        if (!_link.SendCommand()) { CommandReport = "Spin command lost: no link"; return; }
        _hopper?.Assist.Cancel();
        _spinUntil = _world.Time + 2 * System.Math.PI / SpinRate;
        CommandReport = "Scan spin";
    }

    /// <summary>Z: starts a laser sweep (a command over the radio); Z again during a sweep stops it.</summary>
    public void LaserSweep()
    {
        if (_hopper?.Laser is not { } laser) { CommandReport = "No laser fitted"; return; }
        if (!_link.SendCommand()) { CommandReport = "Laser command lost: no link"; return; }
        if (laser.Busy)
        {
            laser.Stop(_hopper.Input);
            CommandReport = "Laser sweep stopped";
            return;
        }
        CommandReport = _world.StartLaser(_hopper) is double t ? $"Laser sweep: about {t:F0} s, hold still" : "Laser cannot start (fallen?)";
    }

    /// <summary>L: the strobe goes off (a command over the radio, then the capacitor recharges).</summary>
    public void FireStrobe()
    {
        if (_world.Time < _unit.StrobeReadyAt) { CommandReport = $"Strobe charging, {_unit.StrobeReadyAt - _world.Time:F0} s"; return; }
        if (!_link.SendCommand()) { CommandReport = "Strobe command lost: no link"; return; }
        CommandReport = _world.FireStrobe(_unit) ? "Strobe fired" : "Strobe did not fire";
    }

    private double _gunArmedUntil = -1;

    /// <summary>K: the first press arms the shotgun (3 s), the second fires it (a command over the radio).</summary>
    public void FireShotgun()
    {
        if (_walker?.Gun is not { } gun) { CommandReport = "No gun fitted"; return; }
        if (!gun.Loaded) { Acted?.Invoke("gun_empty"); CommandReport = "Shotgun: no shells left"; return; }
        if (_world.Time > _gunArmedUntil)
        {
            _gunArmedUntil = _world.Time + 3;
            Acted?.Invoke("gun_arm");
            CommandReport = "Shotgun armed: K again within 3 s to fire";
            return;
        }
        if (_world.Time < gun.ReadyAt) { CommandReport = "Loading the next shell"; return; }
        _gunArmedUntil = -1;
        if (!_link.SendCommand()) { CommandReport = "Fire command lost: no link. Still armed? Press K twice"; return; }
        CommandReport = _world.FireShotgun(_walker) is null ? "Shotgun did not fire" : gun.Loaded ? $"Shot fired. {gun.Shells} left" : "Shot fired. No shells left";
    }

    /// <summary>Marks on the map where the base believes the unit left something, and shows it in the truth view where it is
    /// (until <paramref name="gone"/>).</summary>
    private void Mark(string part, Color colour, Vec3 truth, double yaw, System.Func<bool>? gone = null)
    {
        Vec3 at = _station.LastFrame?.Position ?? _unit.Position;
        Node3D marker = PartLook.OnMap(part, colour, yaw);
        marker.Position = SimConvert.ToGodot(new Vec2(at.X, at.Y), _station.Map.FloorZ ?? at.Z - 0.1);
        AddChild(marker);
        Node3D body = PartLook.Standing(part, new Vec3(truth.X, truth.Y, _world.Terrain.Height(truth.X, truth.Y)), yaw);
        AddChild(body);
        _leftBodies.Add((body, gone));
    }

    /// <summary>Home: this unit's map is the one the others' are fitted to.</summary>
    public void Lead()
    {
        SiteMap map = _host.CloudOf(Site).Map;
        if (map.Stations.Count < 2) { CommandReport = "The only unit here: its map is the master"; return; }
        if (ReferenceEquals(map.Master, _station)) { CommandReport = "This unit's map is the master already"; return; }
        map.Lead(_station);
        CommandReport = ReferenceEquals(map.Master, _station) ? "This unit's map is the master now: the others fit theirs to it"
            : "No lidar on this unit: it would lead the others astray. A map made with a lidar stays the master";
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
        if (ReferenceEquals(s, _station)) CommandReport = $"Map of this unit moved to fit: turned {Mathf.Abs(Mathf.RadToDeg(m.Turn)):F0}°";
    }

    /// <summary>1: a lure on the floor. It starts to chirp after 3 s, for a minute.</summary>
    public void DropDecoy()
    {
        if (_walker is not { DecoysLeft: > 0 } w) { CommandReport = "No decoys on the unit"; return; }
        if (!_link.SendCommand()) { CommandReport = "Decoy command lost: no link"; return; }
        if (!_world.DropDecoy(w)) { CommandReport = "Decoy did not drop"; return; }
        Mark(PartCatalogue.Decoy, new Color("#3fc6ff"), _world.Decoys[^1].At, 0);
        Acted?.Invoke("decoy_deploy");
        CommandReport = $"Decoy down: calls for a minute. {w.DecoysLeft} left";
    }

    /// <summary>2: a directional mine, facing where the unit faces, live after 4 s.</summary>
    public void SetMine()
    {
        if (_walker is not { MinesLeft: > 0 } w) { CommandReport = "No mines on the unit"; return; }
        if (!_link.SendCommand()) { CommandReport = "Mine command lost: no link"; return; }
        if (!_world.SetClaymore(w)) { CommandReport = "Mine not set: the unit must stand"; return; }
        Claymore mine = _world.Claymores[^1];
        Mark(PartCatalogue.Mine, new Color("#ff5823"), mine.At, w.Attitude.Yaw, () => mine.Spent);
        Acted?.Invoke("mine_deploy");
        CommandReport = $"Mine set, live in {World.ClaymoreDelay:F0} s. It faces where the unit faces: back away";
    }

    private double _flameArmedUntil = -1;

    /// <summary>3 twice: the flamethrower, once.</summary>
    public void LightFlamer()
    {
        if (_walker?.Params.Loadout.Flamer is null) { CommandReport = "No flamethrower fitted"; return; }
        if (_walker.FlamerSpent) { CommandReport = "Flamethrower: the tank is empty"; return; }
        if (_world.Time > _flameArmedUntil)
        {
            _flameArmedUntil = _world.Time + 3;
            Acted?.Invoke("gun_arm");
            CommandReport = "Flamethrower armed: 3 again within 3 s. Not in gas";
            return;
        }
        _flameArmedUntil = -1;
        if (!_link.SendCommand()) { CommandReport = "Fire command lost: no link"; return; }
        Acted?.Invoke("flame_ignite");
        CommandReport = _world.LightFlamer(_walker) ? "Burning" : "It did not light";
    }

    /// <summary>4: the siren on and off.</summary>
    public void SwitchSiren()
    {
        if (_walker?.Params.Loadout.Siren is null) { CommandReport = "No siren fitted"; return; }
        if (!_link.SendCommand()) { CommandReport = "Siren command lost: no link"; return; }
        _world.SwitchSiren(_walker);
        Acted?.Invoke("switch");
        CommandReport = _walker.SirenOn ? "Siren on: keeps them off, and everything knows where the unit is" : "Siren off";
    }

    /// <summary>5: the turret watches or sleeps.</summary>
    public void SwitchTurret()
    {
        if (_walker?.Turret is not { } t) { CommandReport = "No turret fitted"; return; }
        if (!_link.SendCommand()) { CommandReport = "Turret command lost: no link"; return; }
        _world.SwitchTurret(_walker);
        Acted?.Invoke(t.On ? "turret_deploy" : "turret_stow");
        CommandReport = t.On ? $"Turret watching, {t.Rounds} rounds. Steadier when the unit stands" : "Turret off";
    }

    /// <summary>6: a breaching charge where the unit stands.</summary>
    public void SetCharge()
    {
        if (_walker is not { ChargesLeft: > 0 } w) { CommandReport = "No breaching charges on the unit"; return; }
        if (!_link.SendCommand()) { CommandReport = "Charge command lost: no link"; return; }
        if (!_world.DropCharge(w)) { CommandReport = "Charge not set: the unit must stand"; return; }
        Charge charge = _world.Charges[^1];
        Mark(PartCatalogue.Charge, new Color("#ff5823"), charge.At, charge.Yaw, () => charge.Spent);
        CommandReport = $"Charge set, {World.ChargeDelay:F0} s: get away, round a corner. {w.ChargesLeft} left";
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
        CommandReport = $"Sounder: {e.Points.Count} echoes added to the map, nearest {near:F1} m, farthest {far:F1} m";
    }

    /// <summary>8: the sounder, one loud chirp.</summary>
    public void Chirp()
    {
        if (_walker is not { Params.Loadout.Sounder: not null } w) { CommandReport = "No sounder fitted"; return; }
        if (!_link.SendCommand()) { CommandReport = "Sounder command lost: no link"; return; }
        CommandReport = _world.Chirp(w) is int n ? n > 0 ? "Chirp out. Everything near heard it" : "Chirp: nothing answered" : $"Sounder charging, {System.Math.Max(0, w.SounderReadyAt - _world.Time):F0} s";
    }

    /// <summary>9: a flashbang ahead.</summary>
    public void ThrowFlashbang()
    {
        if (_walker is not { FlashbangsLeft: > 0 } w) { CommandReport = "No flashbangs on the unit"; return; }
        if (!_link.SendCommand()) { CommandReport = "Throw command lost: no link"; return; }
        CommandReport = _world.ThrowFlashbang(w) ? $"Flashbang out. {w.FlashbangsLeft} left" : "Not thrown: the unit must stand";
    }

    private double _launchArmedUntil = -1;

    /// <summary>0 twice: one grenade.</summary>
    public void FireLauncher()
    {
        if (_walker is not { Params.Loadout.Launcher: { } l } w) { CommandReport = "No launcher fitted"; return; }
        if (w.GrenadesLeft <= 0) { Acted?.Invoke("gun_empty"); CommandReport = "Launcher empty"; return; }
        if (_world.Time > _launchArmedUntil)
        {
            _launchArmedUntil = _world.Time + 3;
            Acted?.Invoke("gun_arm");
            CommandReport = $"Launcher armed: 0 again within 3 s. Not under {l.ArmsAfter:F0} m";
            return;
        }
        _launchArmedUntil = -1;
        if (!_link.SendCommand()) { CommandReport = "Fire command lost: no link"; return; }
        CommandReport = _world.FireLauncher(w) ? $"Grenade away. {w.GrenadesLeft} left" : "Launcher not ready";
    }

    /// <summary>J: the utility pack.</summary>
    public void Patch()
    {
        if (_walker is not { Params.Loadout.Utility: { } u } w) { CommandReport = "No utility pack fitted"; return; }
        if (w.UtilitySpent) { CommandReport = "Utility pack: used up"; return; }
        if (!_link.SendCommand()) { CommandReport = "Repair command lost: no link"; return; }
        bool begun = _world.StartPatch(w);
        if (begun) Acted?.Invoke("patch_start");
        CommandReport = begun ? $"Repairing: stand still for {u.Time:F0} s" : "The unit must stand for that";
    }

    /// <summary>U: the freight lift, or the way in.</summary>
    public void UseLift()
    {
        if (!_link.SendCommand()) { CommandReport = "Command lost: no link"; return; }
        CommandReport = _host.Run.Use(Member);
    }

    /// <summary>7: lets the fibre go.</summary>
    public void ReleaseFibre()
    {
        if (_walker is not { } w || w.Params.Loadout.Fibre is null) { CommandReport = "No fibre fitted"; return; }
        bool gone = _world.ReleaseFibre(w);
        if (gone) Acted?.Invoke("fibre_release");
        CommandReport = gone ? "Fibre let go: the unit is on the radio" : "The fibre is gone already";
    }

    /// <summary>What could be done now, one for each key of <see cref="MenuKeys"/>, while the operator chooses (null: no menu).</summary>
    public UnitAction?[]? Menu { get; private set; }
    /// <summary>The six keys over the arrows, as they lie on the keyboard.</summary>
    public static readonly (Key Key, string Name)[] MenuKeys = { (Key.Insert, "INS"), (Key.Home, "HOME"), (Key.Pageup, "PGUP"), (Key.Delete, "DEL"), (Key.End, "END"), (Key.Pagedown, "PGDN") };

    /// <summary>R: the menu of everything there is to do here opens or closes. The arm is one part of it.</summary>
    public void ToggleMenu()
    {
        if (Menu is not null) { CloseMenu(); return; }
        List<UnitAction> l = Actions();
        if (l.Count == 0) { CommandReport = "Nothing to do here"; return; }
        Menu = new UnitAction?[MenuKeys.Length];
        foreach (UnitAction a in l) Put(Menu, a);
    }

    /// <summary>On the first free key; folding up and standing up are always on the last one.</summary>
    private static void Put(UnitAction?[] menu, UnitAction a)
    {
        if (a.Id is "fold" or "stand") menu[^1] = a;
        else if (System.Array.FindIndex(menu, 0, menu.Length - 1, m => m is null) is >= 0 and var free) menu[free] = a;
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
        List<UnitAction> now = Actions();
        for (int i = 0; i < menu.Length; i++)
            if (menu[i] is { } o) menu[i] = now.Find(a => a.Id == o.Id);
        foreach (UnitAction a in now)
            if (!System.Array.Exists(menu, m => m?.Id == a.Id)) Put(menu, a);
        if (now.Count == 0) Menu = null;
    }

    private List<UnitAction> Actions()
    {
        var l = new List<UnitAction>();
        void Add(string id, string what, string where, System.Func<string> act) => l.Add(new UnitAction(id, what, where, () => CommandReport = _link.SendCommand() ? act() : "Command lost: no link"));
        if (_unit.Limp is { } limp)
        {
            if (limp.Folds) Add("stand", "stand up", limp.By is null ? "legs out, on its feet" : "comes off the strap", () => _world.Unfold(_unit));
            return l;
        }
        if (_walker is { Armed: true, Fallen: false } w)
        {
            if (w.Towing is { } o) Add("drop", "let go of the " + World.NameOf(o), "off the strap", () => _world.UseArm(w));
            else if (w.ArmJob is { } j) Add("stop", "stop the arm", "gives up on the " + j.What, () => _world.UseArm(w));
            // (two keys stay free for the unit itself)
            else if (!w.Airborne) foreach (ArmOption a in _world.ArmOptions(w).Take(MenuKeys.Length - 2))
                Add($"{a.Task} {a.Index} {(a.Unit is null ? 0 : _world.Units.ToList().IndexOf(a.Unit))}", ActionMenuPanel.What(a), ActionMenuPanel.Where(a), () => _world.UseArm(w, a));
        }
        if (_host.Run.SwitchBy(Member) is not null) Add("switch", "close the switch", "it will be loud", () => _host.Run.Throw(Member));
        if (_host.Run.CanRead(Member)) Add("papers", "read the papers", "box on the floor", () => _host.Run.ReadPapers(Member));
        LiftUse here = _unit.Fallen || Member.Out ? LiftUse.None : _host.Run.Offers(Member);
        if (here != LiftUse.None && Member.Ride is null)
            Add("lift", here switch { LiftUse.Down => "ride the lift down", LiftUse.Up => "ride the lift up", _ => "the way in" }, here == LiftUse.Out ? "hand finds over, twice: out" : "the freight lift", () => _host.Run.Use(Member));
        if (_walker is { Params.Loadout: { Arm: null, Utility: { } u }, UtilitySpent: false, PatchDone: null, Fallen: false } p && p.Integrity < 0.995)
            l.Add(new UnitAction("patch", "repair itself", $"utility pack, {u.Time:F0} s", Patch));
        if (_walker is { Fallen: false } f && f.Params.Loadout.Fibre is not null && f.Fibre is { Whole: true })
            l.Add(new UnitAction("fibre", "let the fibre go", "back on the radio", ReleaseFibre));
        if (World.CanRun(_unit) && !_unit.Fallen && !_unit.Airborne) Add("fold", "fold up for towing", "goes limp, legs in after 2 s", () => _world.Fold(_unit));
        return l;
    }

    /// <summary>The way the signal takes, where the base believes the unit and the relays are.</summary>
    private void UpdateRadioPath()
    {
        if (!Afoot || _link.Wired || _station.LastFrame is not { } at || _mapView is { Shown: BaseMapView.Mode.Off }) { _pathView.Visible = false; return; } // (a fibre is drawn as such)
        var points = new List<Vector3> { SimConvert.ToGodot(at.Position) };
        var rssi = new List<double>();
        foreach (Saltopto.Sim.Radio.RadioHop h in _link.Route()) { points.Add(NodeOnMap(h.Node)); rssi.Add(h.Rssi); }
        _pathView.Draw(points, rssi, _world.Time - _link.LastAckTime < 0.5, ReferenceEquals(_host.Hopper, this), GetProcessDeltaTime());
    }

    /// <summary>Where on a relay its line ends: the top.</summary>
    private static readonly Vector3 Antenna = new(0, 0.027f, 0);

    /// <summary>Where the operator has a node of the network: the antenna, a relay as it is marked, the unit on the fibre.</summary>
    private Vector3 NodeOnMap(int node)
    {
        double floor = _station.Map.FloorZ ?? 0;
        if (node == 0) return SimConvert.ToGodot(_link.LastAntenna, floor + _link.Params.BaseAntennaHeight);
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
            Saltopto.Sim.Radio.RadioMate mate = _link.Mates[shared];
            foreach (HopperDebugView v in _host.On(Site))
                if (ReferenceEquals(v._link, mate.Link) && v._station.LastFrame is { } seen) return SimConvert.ToGodot(seen.Position);
            return SimConvert.ToGodot(mate.At);
        }
        foreach (HopperDebugView v in _host.On(Site))
            if (!ReferenceEquals(v, this) && v._link.Wired && v._station.LastFrame is { } tied) return SimConvert.ToGodot(tied.Position);
        return SimConvert.ToGodot(_link.WiredNode ?? new Vec3(_link.BasePosition.X, _link.BasePosition.Y, floor));
    }

    private readonly List<Vector3> _fibreTrail = new();
    private MeshInstance3D? _fibreView;
    private bool _fibreCut;

    /// <summary>The fibre behind the unit, as the base believes it lies: along the places it was seen at.</summary>
    private void UpdateFibre()
    {
        if (_walker?.Fibre is not { } f) return;
        bool grew = false;
        if (f.Whole && Present && _station.LastFrame is { } at)
        {
            Vector3 p = SimConvert.ToGodot(new Vec2(at.Position.X, at.Position.Y), (_station.Map.FloorZ ?? 0) + 0.02);
            if (_fibreTrail.Count == 0) _fibreTrail.Add(SimConvert.ToGodot(_level.Base, 0.02));
            if (_fibreTrail[^1].DistanceTo(p) > 0.12f) { _fibreTrail.Add(p); grew = true; }
        }
        if (!grew && _fibreCut == !f.Whole) return;
        if (!f.Whole && !_fibreCut) CommandReport = $"Fibre gone: {f.Cut}. On the radio now";
        _fibreCut = !f.Whole;
        if (_fibreView is null)
        {
            _fibreView = new MeshInstance3D { Name = "Fibre", Mesh = new ImmediateMesh(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true } };
            AddChild(_fibreView);
        }
        ((StandardMaterial3D)_fibreView.MaterialOverride).AlbedoColor = _fibreCut ? new Color("#5a4632") : new Color("#9ad8ff");
        var mesh = (ImmediateMesh)_fibreView.Mesh;
        mesh.ClearSurfaces();
        if (_fibreTrail.Count < 2) return;
        mesh.SurfaceBegin(Mesh.PrimitiveType.LineStrip);
        foreach (Vector3 v in _fibreTrail) mesh.SurfaceAddVertex(v);
        mesh.SurfaceEnd();
    }

    /// <summary>The Things in the truth view only: a placeholder (or game/models/thing.tscn) where each really is.</summary>
    private void UpdateThing()
    {
        for (int i = 0; i < _thingViews.Count; i++) _thingViews[i].Visible = i < _world.Things.Count && SharedShown;
        for (int i = 0; i < _world.Things.Count; i++) UpdateThing(_world.Things[i], i);
    }

    private void UpdateThing(Saltopto.Sim.Creatures.Thing thing, int index)
    {
        if (index >= _thingViews.Count)
        {
            Node3D _thingView;
            Saltopto.Sim.Creatures.Breed b = thing.Breed;
            if (b.Mind != Saltopto.Sim.Creatures.Mind.Stalk) _thingView = CreatureView.Build(b, index);
            else if (ResourceLoader.Exists(ThingModelPath) && GD.Load<PackedScene>(ThingModelPath) is { } scene) _thingView = scene.Instantiate<Node3D>();
            else
                _thingView = new MeshInstance3D
                {
                    Name = "ThingPlaceholder",
                    Mesh = new CapsuleMesh { Radius = (float)Saltopto.Sim.Creatures.Thing.Radius, Height = (float)Saltopto.Sim.Creatures.Thing.Height },
                    MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.05f, 0.04f, 0.04f), Roughness = 1 },
                };
            AddChild(_thingView);
            _thingViews.Add(_thingView);
        }
        Node3D view = _thingViews[index];
        view.Visible = SharedShown;
        Vec3 p = thing.Position;
        if (view is CreatureView other) { other.Show(thing, _world.Time, _unit.Position); return; }
        if (thing.Dead)
        {
            // shot: lying on the floor
            view.Position = SimConvert.ToGodot(new Vec2(p.X, p.Y), Saltopto.Sim.Creatures.Thing.Radius);
            view.Rotation = new Vector3(Mathf.Pi / 2, view.Rotation.Y, 0);
            return;
        }
        // the placeholder capsule is centred; a model scene stands on the floor
        view.Position = SimConvert.ToGodot(new Vec2(p.X, p.Y), view.Name.ToString().StartsWith("ThingPlaceholder") ? p.Z : 0);
        Vec3 to = _unit.Position - p;
        view.Rotation = new Vector3(0, Mathf.Atan2((float)to.X, (float)-to.Y), 0);
    }

    /// <summary>Right click: cast the mouse ray into the simulated level (Godot has no colliders here) and send the
    /// robot there.</summary>
    private void PickTarget(Vector2 mouse)
    {
        if (_hopper is null) { CommandReport = "The walker has no go-to assist: drive it with WASD"; return; }
        Vec3 from = SimConvert.ToSim(_camera.ProjectRayOrigin(mouse));
        Vec3 dir = SimConvert.ToSim(_camera.ProjectRayNormal(mouse)).Normalized();
        // On the base station's map first: the robot's estimate lives in the map's frame, so a target picked on the
        // map is where the operator meant. The true level only when the map has nothing along the ray.
        Vec3? p = PickOnMap(from, dir);
        if (p is null && _truthShown && _world.Terrain.RayAll(from, dir, 60, null) is { } hit) p = from + dir * hit.T;
        if (p is Vec3 q) _hopper.Assist.GoTo(new Vec2(q.X, q.Y), _world.Time);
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
        if (_hopper.Recovery is { State: Saltopto.Sim.Firmware.RecoveryState.Retracing }) return;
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
            input.StickWorld = new Vec2(0, 0);
            input.Jump = false;
            input.YawRate = 0;
            return;
        }
        bool manual = Pressed(Key.W, Key.Up) || Pressed(Key.S, Key.Down) || Pressed(Key.A, Key.Left) || Pressed(Key.D, Key.Right)
                      || Input.IsKeyPressed(Key.Space) || Input.IsKeyPressed(Key.Q) || Input.IsKeyPressed(Key.E);
        if (_hopper.Assist.State == GoToState.Going)
        {
            if (!manual) return; // the assist is steering
            _hopper.Assist.Cancel(); // any movement key takes the robot back
        }
        float fwd = (Pressed(Key.W, Key.Up) ? 1 : 0) - (Pressed(Key.S, Key.Down) ? 1 : 0);
        float right = (Pressed(Key.D, Key.Right) ? 1 : 0) - (Pressed(Key.A, Key.Left) ? 1 : 0);
        // Directions relative to where the camera looks, flattened onto the floor.
        Vector3 camForward = (-_camera.GlobalBasis.Z) with { Y = 0 };
        Vector3 camRight = _camera.GlobalBasis.X with { Y = 0 };
        Vector3 dir = camForward.Normalized() * fwd + camRight.Normalized() * right;
        if (dir.LengthSquared() > 1) dir = dir.Normalized();
        float scale = Input.IsKeyPressed(Key.Shift) ? 0.35f : 0.8f;
        input.StickWorld = SimConvert.ToSimXY(dir * scale);
        input.Jump = Input.IsKeyPressed(Key.Space);
        input.YawRate = ((Input.IsKeyPressed(Key.Q) ? 1 : 0) - (Input.IsKeyPressed(Key.E) ? 1 : 0)) * 1.5;
    }

    private static bool Pressed(Key a, Key b) => Input.IsKeyPressed(a) || Input.IsKeyPressed(b);

    /// <summary>The walker is driven in its own frame (W forward, A / D sideways, Q / E turn), like a vehicle.</summary>
    private void ReadWalkerKeys(WalkerRobot w)
    {
        if (Member.Ride is not null) { if (w.Pilot is { Steering: true } onLift) onLift.Release(); w.Input.Velocity = new Vec2(0, 0); w.Input.TurnRate = 0; return; } // on the lift
        WalkerInput input = w.Input;
        input.Force = false;
        ChassisParams p = w.Params.Chassis;
        if (w.Pilot is not { Steering: true }) { input.Gait = _walkerGait; input.SitUp = _sitUp; }
        if (_world.Time < _spinUntil)
        {
            input.Velocity = new Vec2(0, 0);
            input.TurnRate = SpinRate;
            input.RearUp = false;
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
        if (!Controlled)
        {
            if (w.Pilot is { Steering: true }) return; // goes on by itself while the operator is at another unit
            input.Velocity = new Vec2(0, 0);
            input.TurnRate = 0;
            input.RearUp = false;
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
        bool slow = Input.IsKeyPressed(Key.Shift) || _walkerGait == WalkerGait.Crawl;
        double v = slow ? p.CarefulSpeed : p.TopSpeed;
        double turn = (Input.IsKeyPressed(Key.Q) ? 1 : 0) - (Input.IsKeyPressed(Key.E) ? 1 : 0);
        // what cannot step sideways steers with those keys
        if (!p.Strafes) { turn = System.Math.Clamp(turn + left, -1, 1); left = 0; }
        if (w.Pilot is { Steering: true } pilot)
        {
            // it drives itself; the sticks take over again, if they reach it
            if ((fwd == 0 && left == 0 && turn == 0) || !Heard) return;
            pilot.Release();
            StopExploring();
        }
        double k = fwd != 0 && left != 0 ? 1 / System.Math.Sqrt(2) : 1;
        input.Velocity = new Vec2(fwd * v * k, left * v * k);
        input.TurnRate = turn * (slow ? p.CarefulTurn : p.TopTurn);
        input.RearUp = Input.IsKeyPressed(Key.Space);
        input.Force = Input.IsKeyPressed(Key.Ctrl); // the operator insists
    }

    private readonly List<MeshInstance3D> _flying = new();

    /// <summary>What is in the air (the true view only).</summary>
    private void UpdateThrown()
    {
        for (int i = 0; i < System.Math.Max(_flying.Count, _world.Thrown.Count); i++)
        {
            if (i >= _flying.Count)
            {
                var m = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.03f, Height = 0.06f, RadialSegments = 10, Rings = 6 }, MaterialOverride = UnitBodyView.LimbMaterial };
                AddChild(m);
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
        UpdateRadioPath();
        foreach (Node3D m in _relayBodies) m.Visible = SharedShown;
        foreach (var (m, gone) in _leftBodies) m.Visible = SharedShown && gone?.Invoke() != true;
        if (_primary) { UpdateThing(); UpdateThrown(); }
        UpdateFibre();
        UpdateEcho();
        UpdateMovers();
        if (_cabinetView is not null) _cabinetView.Visible = SharedShown;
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

    private void UpdateTarget()
    {
        if (_hopper is null) { _targetMarker.Visible = false; return; }
        GoToAssist a = _hopper.Assist;
        _targetMarker.Visible = a.Target is not null && a.State != GoToState.Idle;
        if (a.Target is not { } t) return;
        double floor = !_truthShown && _station.Map.FloorZ is double fz ? fz : _world.Terrain.Height(t.X, t.Y);
        _targetMarker.Position = SimConvert.ToGodot(t, floor + 0.01);
        _targetMaterial.AlbedoColor = a.State switch
        {
            // workspace colours of the terminal (docs/UI.md): selection, edit, error
            GoToState.Going => new Color("#3fc6ff"),
            GoToState.Arrived => new Color("#ffd400"),
            _ => new Color("#ff5823"),
        };
    }
}
