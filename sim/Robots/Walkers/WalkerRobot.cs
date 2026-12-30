using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots.Locomotion;

namespace LeftBelow.Sim.Robots.Walkers;

/// <summary>
/// The quadruped as a unit in the game: body and gait (<see cref="Quadruped"/>), the hopper's IMU, the navigation
/// filter (<see cref="WalkerEstimator"/>: IMU, leg odometry and the base station's SLAM correction in one Kalman
/// filter), dToF and camera on the nose (a line laser next to it if one is packed), radio, strobe and battery.
/// <para>The gait controller balances on the true body state (it stands in for an on-board stabiliser that is good
/// enough over one step); everything that leaves the robot (packets, the operator's view) uses the filter's
/// estimate.</para>
/// </summary>
public sealed partial class WalkerRobot : IRobot
{
    public const double Dt = Quadruped.Dt;

    private readonly ITerrain _terrain;
    private readonly Rng _rng;
    private readonly Vec3[] _legPrev;
    private readonly bool[] _standPrev;
    private Quat _attPrev;
    private double _legClock;
    /// <summary>How far the filter thinks it went since the feet were last read [m].</summary>
    private Vec3 _legWay;
    /// <summary>Time without a foot to go by [s].</summary>
    private double _blind;
    private int _stepsHeard;
    private double _noise;

    /// <param name="rng">The robot's own random stream (IMU noise and biases, joint encoders).</param>
    public WalkerRobot(WalkerParams p, ITerrain terrain, Rng rng, Vec2 spawn, double yaw = Math.PI / 2)
    {
        Params = p;
        _terrain = terrain;
        _rng = rng;
        Drive = p.Chassis.Create(terrain, spawn, yaw);
        if (p.FeelsGround && (Drive as Quadruped ?? (Drive as HeavyWalker)?.Model) is { } legs)
        {
            double size = (p.Chassis as HeavyParams)?.Scale ?? 1;
            legs.Footholds = Feet = new Firmware.FeltFootholds(Ground, () => (legs.Position * size, legs.Attitude.Yaw), () => (Estimator!.Position, Estimator.Attitude.Yaw), () => _now, size);
        }
        _legPrev = new Vec3[Drive.Feet.Count];
        _standPrev = new bool[_legPrev.Length];
        Imu = new Imu(p.Electronics, rng);
        Battery = new Battery(p.CapacityAh, p.InternalResistance);
        Gun = p.Shotgun is { } g ? new Shotgun(g) : null;
        Siren = p.Loadout.Siren;
        Sounder = p.Loadout.Sounder;
        Turret = p.Loadout.Turret is { } tp ? new Payloads.Turret(tp) : null;
        DecoysLeft = p.Loadout.Decoys;
        MinesLeft = p.Loadout.Mines;
        ChargesLeft = p.Loadout.Charges;
        FlashbangsLeft = p.Loadout.Flashbangs;
        GrenadesLeft = p.Loadout.Launcher?.Rounds ?? 0;
        Restock();
        Estimator = new WalkerEstimator(p.Electronics.G, p.Electronics.GyroNoise, p.Electronics.AccNoise, p.OdometryDrift, p.OdometryYawDrift);
        Reset(spawn, yaw);
    }

    public WalkerParams Params { get; }
    /// <summary>What it moves on: legs, wheels, tracks, rotors.</summary>
    public ILocomotion Drive { get; }
    /// <summary>The four-legged body; null on any other undercarriage.</summary>
    public Quadruped? Quad => Drive as Quadruped;
    /// <summary>The four-legged body of a unit known to be one.</summary>
    public Quadruped Body => (Quadruped)Drive;
    public WalkerInput Input => Drive.Input;
    public Imu Imu { get; }
    public WalkerEstimator Estimator { get; }
    public Battery Battery { get; }
    public PowerBreakdown Power { get; private set; }
    public PowerBreakdown Energy { get; private set; }

    public Sensors.TofSensor? Tof { get; internal set; }
    public Sensors.CameraSensor? Camera { get; internal set; }
    /// <summary>The line laser next to the camera (null = not fitted).</summary>
    public Sensors.LaserLine? Laser { get; internal set; }
    public Radio.RadioLink? Radio { get; internal set; }
    /// <summary>What it can do by itself (null: nothing).</summary>
    public Firmware.TrailPilot? Pilot { get; internal set; }
    public Sensors.Lidar? Lidar { get; internal set; }
    /// <summary>The shotgun on its back (null: none fitted).</summary>
    public Shotgun? Gun { get; }
    /// <summary>The small instruments (null: none fitted).</summary>
    public Payloads.Instruments? Instruments { get; internal set; }
    /// <summary>What it can still drop.</summary>
    public int DecoysLeft { get; internal set; }
    public int MinesLeft { get; internal set; }
    public int ChargesLeft { get; internal set; }
    public int FlashbangsLeft { get; internal set; }
    public int GrenadesLeft { get; internal set; }
    public double LauncherReadyAt { get; internal set; }
    /// <summary>The sounder: when it can chirp again, how often it did.</summary>
    public double SounderReadyAt { get; internal set; }
    public int Chirps { get; internal set; }
    /// <summary>The utility pack: used up, when the work will be done (null: not at it).</summary>
    public bool UtilitySpent { get; internal set; }
    public double? PatchDone { get; internal set; }
    internal Vec3 PatchFrom;
    /// <summary>The unit it drags behind it (null: none).</summary>
    public IRobot? Towing { get; internal set; }
    public Locomotion.LimpBody? Limp { get; private set; }

    Locomotion.LimpBody IRobot.GoLimp(Func<double, double, double> floor)
    {
        var hips = new List<(Vec3, double, Vec3)>();
        for (int i = 0; i < Drive.Hips.Count; i++) hips.Add((Drive.Hips[i].At, Drive.Hips[i].Length, Drive.Feet[i].World));
        Limp = new Locomotion.LimpBody(Params.Chassis.BodySize, Drive.Position, Drive.Attitude, floor, hips);
        (ArmJob, Hand) = (null, null);
        PatchDone = null;
        _kickLeft = 0;
        ResetCount++; // from now on its place is what the one that tows it says
        AppliedCorrection = PendingCorrection = null;
        return Limp;
    }

    void IRobot.FollowLimp() => Drive.Trail(Limp!);

    /// <summary>Towed: the other one tells it where it is.</summary>
    internal void Believe(Vec3 position, Quat attitude)
    {
        Estimator.Reset(position, attitude, Estimator.GyroBias);
        _attPrev = attitude;
    }

    public void Mend(double share) => Integrity = Math.Min(1, Integrity + share);
    /// <summary>What the arm is doing (null: nothing), what it last said (the terminal shows it once and clears it), and
    /// what is in its basket.</summary>
    public ArmJob? ArmJob { get; internal set; }
    /// <summary>The arm while the operator leads it (null: they do not).</summary>
    public Payloads.GuidedHand? Hand { get; internal set; }
    public string? ArmReport { get; set; }
    public List<Levels.SalvageKind> Basket { get; } = new();
    /// <summary>Batteries and ammunition in the same basket.</summary>
    public List<Payloads.Spare> Spares { get; } = new();

    /// <summary>The spares it went in with are there and full again, as far as the basket has room.</summary>
    /// <returns>Something was missing.</returns>
    /// <param name="take">Fetches so many of something and says how many there were (null: there is always enough).</param>
    private bool Restock(Func<string, int, int>? take = null)
    {
        if (Params.Loadout is not { Arm: { } arm, Spares: { } want }) return false;
        bool missing = false;
        foreach (Payloads.Spare s in Spares)
        {
            double gone = s.Kind.Full - s.Left;
            if (gone < 0.01) continue;
            // (a battery is charged, a box is filled up)
            double more = s.Kind.Battery || take is null ? gone : take(Shelf(s.Kind), (int)gone);
            missing |= more > 0;
            s.Left += more;
        }
        var there = new List<Payloads.Spare>(Spares);
        foreach (string id in want)
        {
            if (there.FindIndex(s => s.Kind.Id == id) is >= 0 and var i) { there.RemoveAt(i); continue; }
            if (Payloads.SpareKind.Find(id) is not { } k || Carried + k.Mass > arm.Basket + 1e-9) continue;
            double full = take is null ? k.Full : take(Shelf(k), (int)k.Full);
            if (full <= 0) continue;
            Spares.Add(new Payloads.Spare { Kind = k, Left = full });
            missing = true;
        }
        return missing;
    }

    public double Carried { get { double m = 0; foreach (var k in Basket) m += k.Mass; foreach (var s in Spares) m += s.Kind.Mass; return m; } }
    public double CarriedValue { get { double v = 0; foreach (var k in Basket) v += k.Value; return v; } }
    /// <summary>The spools on it: paid out, or still closed (null: none fitted, put down, or broken).</summary>
    public Payloads.Line? Fibre { get; private set; }
    public Payloads.Line? Cable { get; private set; }
    public Payloads.Line? On(Payloads.LineKind k) => k == Payloads.LineKind.Fibre ? Fibre : Cable;
    internal void Hold(Payloads.LineKind k, Payloads.Line? l)
    {
        if (k == Payloads.LineKind.Fibre) Fibre = l; else Cable = l;
    }
    /// <summary>What it carries more than it came with, in spools: less without its own [kg].</summary>
    private double Reels
    {
        get
        {
            Payloads.Loadout l = Params.Loadout;
            return (Fibre is null ? 0 : (l.Fibre ?? new()).Mass) - (l.Fibre?.Mass ?? 0) + (Cable is null ? 0 : (l.Cable ?? new()).Mass) - (l.Cable?.Mass ?? 0);
        }
    }

    /// <summary>Under what it is kept in the depot: a mine for the basket is a mine.</summary>
    private static string Shelf(Payloads.SpareKind k) => k.Use is Payloads.SpareUse.Mine or Payloads.SpareUse.Charge or Payloads.SpareUse.Decoy or Payloads.SpareUse.Flashbang ? k.For! : k.Id;

    /// <summary>Nothing in it to fire, throw or set down, and nothing in its basket.</summary>
    internal void Unload()
    {
        (DecoysLeft, MinesLeft, ChargesLeft, FlashbangsLeft, GrenadesLeft, FlamerSpent) = (0, 0, 0, 0, 0, Params.Loadout.Flamer is not null);
        if (Gun is { } g) g.Shells = 0;
        if (Turret is { } t) t.Rounds = 0;
        Spares.Clear();
    }

    /// <summary>It goes without some of what it fires, throws or sets down.</summary>
    internal bool Lacks
    {
        get
        {
            Payloads.Loadout l = Params.Loadout;
            return DecoysLeft < l.Decoys || MinesLeft < l.Mines || ChargesLeft < l.Charges || FlashbangsLeft < l.Flashbangs || l.Flamer is not null && FlamerSpent || l.Launcher is { } g && GrenadesLeft < g.Rounds
                || Gun is { } s && s.Shells < s.Params.Shells || Turret is { } t && t.Rounds < t.Params.Rounds;
        }
    }

    /// <summary>What was fired, thrown or set down is there again, as far as there is any.</summary>
    /// <param name="take">Fetches so many of something and says how many there were.</param>
    /// <returns>Something came.</returns>
    internal bool Rearm(Func<string, int, int> take)
    {
        Payloads.Loadout l = Params.Loadout;
        int all = 0;
        int More(string id, int missing) { int n = missing > 0 ? take(id, missing) : 0; all += n; return n; }
        DecoysLeft += More(Design.PartCatalogue.Decoy, l.Decoys - DecoysLeft);
        MinesLeft += More(Design.PartCatalogue.Mine, l.Mines - MinesLeft);
        ChargesLeft += More(Design.PartCatalogue.Charge, l.Charges - ChargesLeft);
        FlashbangsLeft += More(Design.PartCatalogue.Flashbang, l.Flashbangs - FlashbangsLeft);
        GrenadesLeft += More("spare_grenades", (l.Launcher?.Rounds ?? 0) - GrenadesLeft);
        if (l.Flamer is not null && FlamerSpent && More("spare_fuel", 1) > 0) FlamerSpent = false;
        if (Gun is { } g) g.Shells += More("spare_shells", g.Params.Shells - g.Shells);
        if (Turret is { } t) t.Rounds += More("spare_belt", t.Params.Rounds - t.Rounds);
        return Restock(take) || all > 0;
    }

    /// <summary>Everything that was fired, thrown or set down is there again.</summary>
    /// <returns>Something was missing.</returns>
    internal bool Rearm()
    {
        Payloads.Loadout l = Params.Loadout;
        bool missing = DecoysLeft < l.Decoys || MinesLeft < l.Mines || ChargesLeft < l.Charges || FlashbangsLeft < l.Flashbangs || FlamerSpent
            || GrenadesLeft < (l.Launcher?.Rounds ?? 0) || Gun is { } old && old.Shells < old.Params.Shells || Turret is { } head && head.Rounds < head.Params.Rounds;
        (DecoysLeft, MinesLeft, ChargesLeft, FlamerSpent) = (l.Decoys, l.Mines, l.Charges, false);
        (FlashbangsLeft, GrenadesLeft) = (l.Flashbangs, l.Launcher?.Rounds ?? 0);
        if (Gun is { } g) g.Shells = g.Params.Shells;
        if (Turret is { } t) t.Rounds = t.Params.Rounds;
        return Restock() || missing;
    }

    /// <summary>Takes over what <paramref name="o"/> (the same unit on another floor) still had on it.</summary>
    internal void TakeOver(WalkerRobot o)
    {
        Integrity = o.Integrity;
        Armed = o.Armed;
        (DecoysLeft, MinesLeft, ChargesLeft, FlamerSpent) = (o.DecoysLeft, o.MinesLeft, o.ChargesLeft, o.FlamerSpent);
        (FlashbangsLeft, GrenadesLeft, UtilitySpent) = (o.FlashbangsLeft, o.GrenadesLeft, o.UtilitySpent);
        o.PatchDone = null;
        if (Gun is { } g && o.Gun is { } og) g.Shells = og.Shells;
        if (Turret is { } t && o.Turret is { } ot) t.Rounds = ot.Rounds;
        Basket.Clear();
        Basket.AddRange(o.Basket);
        o.Basket.Clear();
        Spares.Clear();
        Spares.AddRange(o.Spares);
        o.Spares.Clear();
        (o.ArmJob, o.Hand) = (null, null);
        o.SirenOn = false;
        if (o.Turret is { } off) off.On = false;
    }

    /// <summary>Flame until [s]; the tank is good for one burn.</summary>
    public double FlameUntil { get; internal set; } = -1;
    public bool FlamerSpent { get; internal set; }
    public bool SirenOn { get; internal set; }
    /// <summary>The self-aiming turret (null: none fitted).</summary>
    public Payloads.Turret? Turret { get; }
    /// <summary>The horn and the sounder as they are set (null: none fitted).</summary>
    public Payloads.SirenParams? Siren { get; private set; }
    public Payloads.SounderParams? Sounder { get; private set; }

    public Vec3 Position => Drive.Position;
    public Vec3 Velocity => Drive.Velocity;
    public Quat Attitude => Drive.Attitude;
    /// <summary>Body frame [rad/s].</summary>
    public Vec3 AngularVelocity => Drive.AngularVelocity;
    public bool Fallen => Drive.Fallen;
    public bool Trapped => Drive.Trapped;
    public bool Armed { get; private set; } = true;
    /// <summary>Running, and not in deep sleep: it does what it is told.</summary>
    public bool Awake => Armed && Limp is not { Asleep: true };
    public double Integrity { get; private set; } = 1;
    public void Hurt(double share)
    {
        Integrity = Math.Max(0, Integrity - share / Params.Toughness);
        if (Integrity <= 0) Armed = false;
    }
    public void Foul(double seconds) => (Drive as Scout)?.Foul(seconds);
    public bool Airborne => Drive is Scout { Landed: false };
    public double GyroDisturbance { set => Imu.Disturbance = value; }
    /// <summary>Against the shapes it is drawn with.</summary>
    public bool Touches(Vec3 a, Vec3 b, double margin)
    {
        Mat3 r = Mat3.FromQuat(Attitude);
        Vec3 la = r.TransposeMultiply(a - Position), lb = r.TransposeMultiply(b - Position);
        var feet = new Vec3[Drive.Feet.Count];
        for (int i = 0; i < feet.Length; i++) feet[i] = r.TransposeMultiply(Drive.Feet[i].World - Position);
        foreach (BodyPart p in Params.Chassis.Parts(feet, Drive.Spine))
        {
            if (p.Shape == PartShape.Cylinder ? Geometry.Distance(la, lb, p.A, p.B) < p.Radius + margin
                : Geometry.CrossesBox(la, lb, p.A, p.Size * 0.5 + new Vec3(margin, margin, margin))) return true;
        }
        return false;
    }

    public double StrobeReadyAt { get; set; }
    public int StrobeFlashes { get; set; }
    public double StrobeRange => Params.Electronics.StrobeRange;
    public double StrobeRecharge => Params.Electronics.StrobeRecharge;

    /// <summary>Footfalls a creature hears: every trot step, every fourth crawl step (the crawl places its feet).</summary>
    public int Noises { get; private set; }

    public int ResetCount { get; private set; }
    public MapCorrection? AppliedCorrection { get; private set; }
    public MapCorrection? PendingCorrection { get; private set; }
    public int CorrectionsApplied { get; private set; }
    public void ReceiveCorrection(MapCorrection c) { if (Limp is null) PendingCorrection = c; }

    /// <summary>Where a standing foot is under the body, from the joint encoders (null: none standing) [m].</summary>
    public double? HeightAboveFeet { get; private set; }
    /// <summary>The feet in the body frame from the joint encoders (FL, FR, HL, HR) at the last leg odometry [m].</summary>
    public IReadOnlyList<Vec3> EncoderFeet => _legPrev;
    /// <summary>Bit i: leg i stands (in stance and touching) at the last leg odometry.</summary>
    public byte StanceMask { get; private set; }

    // world bookkeeping (sensor and radio schedules), as on the hopper
    internal double TofLastTime { get; set; }
    /// <summary>What it remembers of the ground round it, from its own dToF and lidar.</summary>
    public Firmware.GroundMemory Ground { get; } = new();
    /// <summary>What its feet go by (null: not one of the four-legged).</summary>
    public Firmware.FeltFootholds? Feet { get; }
    private double _now;
    private int _lookClock;
    internal double ChannelLastTime { get; set; }
    internal double CorrectionLastTime { get; set; }
    internal List<(double Ready, Packet Packet)> CameraOut { get; } = new();
    /// <summary>The operator looks through its camera: while it goes it sends a moving picture (<see cref="Sensors.CameraParams.Live"/>).</summary>
    public bool Watched { get; set; }
    /// <summary>It sends one now.</summary>
    public bool Films { get; internal set; }
    /// <summary>When it last was on the move, and when somebody last could see its light [s].</summary>
    internal double MovedAt { get; set; } = -9;
    internal double LitAt { get; set; } = -9;
    /// <summary>What becomes of the still being taken.</summary>
    internal Action<Sensors.CameraStill>? StillDone { get; set; }

    /// <summary>Puts the walker standing at <paramref name="spawn"/>; the filter restarts from this pose and the gyro
    /// is calibrated again.</summary>
    public void Reset(Vec2 spawn, double yaw) => Reset(spawn, yaw, null);

    private void Reset(Vec2 spawn, double yaw, double? below)
    {
        Drive.Reset(spawn, yaw, below);
        (Limp, Hand) = (null, null);
        Integrity = 1;
        _kickLeft = 0;
        ResetCount++;
        AppliedCorrection = PendingCorrection = null;
        Armed = true;
        Estimator.Reset(Drive.Position, Drive.Attitude, Imu.CalibrateGyro());
        _attPrev = Drive.Attitude;
        Array.Clear(_standPrev);
        Ground.Clear();
        Feet?.StartOver(Drive.Feet);
        _legClock = _blind = 0;
        _legWay = Vec3.Zero;
        _stepsHeard = Drive.Steps;
        _noise = 0;
    }

    void IRobot.Place(Vec3 position, Quat attitude) => (Drive as Locomotion.ChassisBody)?.Place(position, attitude);

    void IRobot.PutDown(Vec2 at, double yaw, Vec3 believed, double believedYaw, double? below)
    {
        double whole = Integrity;
        Reset(at, yaw, below);
        Integrity = whole;
        Estimator.Reset(believed, Quat.FromAxisAngle(Vec3.UnitZ, believedYaw), Estimator.GyroBias);
        _attPrev = Estimator.Attitude;
        Ground.Clear();
        Feet?.StartOver(Drive.Feet);
        Pilot?.StartOver();
    }

    /// <summary>A push from outside. It takes <see cref="KickTime"/>, and the accelerometer feels it.</summary>
    public void Kick(Vec3 dv, Vec3 dw)
    {
        if (Limp is { } l) { l.Shove(dv, dw); return; }
        double left = _kickLeft * (1.0 / KickSteps);
        _kickV = _kickV * left + dv;
        _kickW = _kickW * left + dw;
        _kickLeft = KickSteps;
    }

    private double _hinderedTo, _hinderedUntil = double.NegativeInfinity;

    /// <summary>It pushes something along: no faster than this share of its top speed until then.</summary>
    internal void Hinder(double to, double until)
    {
        _hinderedTo = Input is not null && until - 0.3 < _hinderedUntil ? Math.Min(_hinderedTo, to) : to;
        _hinderedUntil = until;
    }

    /// <summary>How long a blow lasts [s].</summary>
    private const double KickTime = 0.02;
    private const int KickSteps = (int)(KickTime / Dt + 0.5);
    private Vec3 _kickV, _kickW;
    private int _kickLeft;

    public ModuleSettings Modules => new()
    {
        Tof = Tof?.Params,
        Camera = Camera?.Params,
        Led = Camera is { } c ? LedParams.Of(c.Params) : null,
        Tilt = Camera is null ? _tilt : null,
        Lidar = Lidar?.Params,
        Laser = Laser?.Params,
        Sonar = Of(Payloads.InstrumentKind.Sonar), Rangefinder = Of(Payloads.InstrumentKind.Rangefinder), Radar = Of(Payloads.InstrumentKind.Radar),
        Microphone = Of(Payloads.InstrumentKind.Microphone), Geiger = Of(Payloads.InstrumentKind.Geiger), Environment = Of(Payloads.InstrumentKind.Environment),
        Thermal = Of(Payloads.InstrumentKind.Thermal), Magnetometer = Of(Payloads.InstrumentKind.Magnetometer),
        Turret = Turret?.Params, Siren = Siren, Sounder = Sounder,
    };

    private Payloads.InstrumentSetting? Of(Payloads.InstrumentKind k) => Instruments?.Setting(k);

    private double _tilt;
    public double Tilt => Camera?.Params.Tilt ?? _tilt;

    public int ConfigsApplied { get; private set; }

    /// <summary>New module settings arrived over the radio: each module uses them from its next frame on.</summary>
    public void Configure(ModuleSettings m)
    {
        ModuleSettings before = Modules;
        if (m.Tof is { } t && Tof is { } tof) tof.Params = t;
        if (m.Camera is { } cp && Camera is { } cam) cam.Params = cp with { Led = cam.Params.Led, LedK = cam.Params.LedK };
        if (m.Tilt is { } up && Camera is null) _tilt = up;
        if (m.Led is { } led && Camera is { } cam2) cam2.Params = led.Into(cam2.Params);
        if (m.Lidar is { } l && Lidar is { } lidar) lidar.Params = l;
        if (m.Laser is { } ll && Laser is { Busy: false } line) line.Params = ll;
        if (Instruments is { } ins)
            foreach (Payloads.InstrumentKind k in System.Enum.GetValues<Payloads.InstrumentKind>())
                if (m.Of(k) is { } s) ins.Set(k, s);
        if (m.Turret is { } tu && Turret is { } gun) gun.Params = tu;
        if (m.Siren is { } si && Siren is not null) Siren = si;
        if (m.Sounder is { } so && Sounder is not null) Sounder = so;
        if (Modules != before) ConfigsApplied++;
    }

    /// <summary>What it carries, finds included, against the most it was built for (over 1: more than that).</summary>
    public double Burden => MathUtil.Clamp((Params.Loaded + Carried + Reels) / Math.Max(1e-6, Params.Chassis.Payload), 0, 1.6);
    /// <summary>How fast it goes with it, 1 = as fast as ever.</summary>
    /// <summary>What the arm takes now [W]: a chain that runs is another thing than one that is held.</summary>
    private double ArmPower => Params.Loadout.Arm is not { } a || ArmJob is null && Hand is null && Towing is null ? 0 : ArmJob is null && Hand is { Spin: < 0.3 } ? a.Held ?? a.Power : a.Power;
    public double Pace => PaceWith(Burden);
    public static double PaceWith(double burden) => 1 - 0.35 * Math.Min(1.6, Math.Max(0, burden));

    /// <summary>Asks its memory of the ground what comes next: the legs step higher before a lump, and a run ends before
    /// a wall or a hole it knows of. It slows down for nothing else: what it has not seen is the operator's risk.</summary>
    private void LookAhead(double time)
    {
        if (Tof is null && Lidar is not { Params.On: true }) { Input.Ahead = null; return; }
        if (++_lookClock >= LookEvery)
        {
            _lookClock = 0;
            Vec3 at = Estimator.Position;
            ChassisParams c = Params.Chassis;
            Input.Ahead = Ground.Look(new Vec2(at.X, at.Y), Estimator.Attitude.Yaw, at.Z - c.RideHeight, 0.45 * c.BodySize.Y, c.BodySize.X, time);
        }
        // (a gallop looks for itself, see Quadruped)
        if (Feet is not null || Input.Ahead is not { } way || Input.Velocity.X <= Params.Chassis.TopSpeed) return;
        double most = Math.Max(Params.Chassis.TopSpeed, Math.Sqrt(2 * SightBrake * Math.Max(0, way.End - 0.5)));
        if (Input.Velocity.X > most) Input.Velocity = new Vec2(most, Input.Velocity.Y);
    }

    /// <summary>Firmware ticks between two looks, and how hard it counts on braking before a wall [m/s2].</summary>
    private const int LookEvery = 50;
    private const double SightBrake = 1.8;

    /// <summary>One firmware tick of <see cref="Dt"/> at world time <paramref name="time"/>: body, IMU, filter, power.</summary>
    public void Step(double time)
    {
        _now = time;
        if (!Armed) { Input.Velocity = new Vec2(0, 0); Input.TurnRate = 0; }
        if (Limp is not null) { Draw(time); return; } // the world moves it
        if (Pace < 1)
        {
            // (with a heavy load on it, it does not run)
            double most = Pace * (Burden < 0.6 ? Params.Chassis.RunSpeed : Params.Chassis.TopSpeed), v = Input.Velocity.Length;
            if (v > most) Input.Velocity *= most / v;
        }
        if (Towing is { } behind)
        {
            // it is heavy going
            double most = World.TowPace(this, behind) * Params.Chassis.TopSpeed, v = Input.Velocity.Length;
            if (v > most) Input.Velocity *= most / v;
        }
        if (time < _hinderedUntil)
        {
            double most = _hinderedTo * Params.Chassis.TopSpeed, v = Input.Velocity.Length;
            if (v > most) Input.Velocity *= most / v;
        }
        LookAhead(time);
        Vec3 v0 = Drive.Velocity;
        if (_kickLeft > 0)
        {
            Drive.Shove(_kickV * (1.0 / KickSteps), _kickW * (1.0 / KickSteps));
            _kickLeft--;
        }
        Drive.Step();
        Imu.Sample(Drive.AngularVelocity, Drive.Attitude, (Drive.Velocity - v0) * (1 / Dt));
        Estimator.Predict(Dt, Imu.Gyro, Imu.Acc, Imu.Clipped);
        LearnGyro();
        _legClock += Dt;
        _legWay += Estimator.Velocity * Dt;
        if (_legClock >= Params.LegOdometryPeriod - 1e-9) LegOdometry();
        if (PendingCorrection is { } pc && !Drive.Fallen)
        {
            Quat before = Estimator.Attitude;
            Vec3 there = Estimator.Position;
            AppliedCorrection = Estimator.FuseCorrection(AppliedCorrection ?? MapCorrection.Zero, pc, Params.SlamPositionSigma, Params.SlamYawSigma);
            // (what it remembers lies round it as before)
            Ground.Moved(there, before.Yaw, Estimator.Position, Estimator.Attitude.Yaw);
            _attPrev = Estimator.Attitude * before.Conjugate() * _attPrev; // (a correction is no motion either)
            PendingCorrection = null;
            CorrectionsApplied++;
        }
        Listen();
        Draw(time);
    }

    /// <summary>So long nothing has moved it and nothing was asked of it, before it takes the gyro at its word [s]; over what time that is
    /// averaged [s]; faster than this it turns [rad/s]. Three seconds: a stop on the way still rocks on its springs, and only long looks need it.</summary>
    private const double StandsFor = 3, TurnlessPeriod = 0.1, Turnless = 0.03;
    private double _stands;
    private Vec3 _gyroSum;
    private int _gyroCount;

    /// <summary>Whenever it stands it measures the error of its gyro anew. What hovers never stands.</summary>
    private void LearnGyro()
    {
        bool still = Input.Velocity is { X: 0, Y: 0 } && Input.TurnRate == 0 && Drive is not Scout && !Drive.Fallen && !Drive.HeldBack && !Estimator.Adrift && Limp is null
            && Estimator.Gyro.Length < Turnless && Math.Abs(Imu.Acc.Length - Params.Electronics.G) < 0.5 && MathUtil.Hypot(Estimator.Velocity.X, Estimator.Velocity.Y) < 0.03;
        if (!still) { (_stands, _gyroSum, _gyroCount) = (0, Vec3.Zero, 0); return; }
        if ((_stands += Dt) < StandsFor) return;
        _gyroSum += Imu.Gyro;
        if (++_gyroCount * Dt < TurnlessPeriod - 1e-9) return;
        Estimator.UpdateTurnless(_gyroSum * (1.0 / _gyroCount), 0.0005 + Params.Electronics.GyroNoise / Math.Sqrt(_gyroCount));
        (_gyroSum, _gyroCount) = (Vec3.Zero, 0);
    }

    /// <summary>Standing feet do not move: their displacement in the body frame over the period is the body's
    /// displacement. Nothing standing and the gyro quiet (lying after a fall): it is not moving.</summary>
    private void LegOdometry()
    {
        double dt = _legClock;
        // the feet tell the mean speed over the period, the filter wants the speed now: a leg that throws the body into the air
        // changes it by a lot in that time (taken for the same, a sprinting biped thought it was sinking)
        Vec3 since = Estimator.Velocity - _legWay * (1 / dt);
        (_legClock, _legWay) = (0, Vec3.Zero);
        Mat3 r = Mat3.FromQuat(Drive.Attitude);
        // the body's turn over the period from the filter's attitude (gyro): feet then give the displacement in the
        // body frame of now
        Mat3 re = Mat3.FromQuat(Estimator.Attitude), rp = Mat3.FromQuat(_attPrev);
        Vec3 sum = Vec3.Zero;
        double height = 0;
        int n = 0, standing = 0;
        IReadOnlyList<FootState> feet = Drive.Feet;
        if (feet.Count == 0)
        {
            // wheels or rotors: their own velocity sensor
            HeightAboveFeet = Drive is Scout sc ? sc.Altitude : Params.Chassis.RideHeight;
            if (Drive.Fallen)
            {
                // (sliding along, friction shows on the accelerometer)
                if (Estimator.Gyro.Length < 0.05 && Math.Abs(Imu.Acc.Length - Params.Electronics.G) < 0.3) Estimator.UpdateStill(0.02);
                else if ((_blind += dt) > 1.5) Estimator.UpdateStill(0.3);
                return;
            }
            _blind = 0;
            if (Drive.MeasureVelocity(_rng) is var (v, sigma)) Estimator.UpdateBodyVelocity(v, sigma, slips: Drive is not Scout, held: Drive.HeldBack, calm: Estimator.Gyro.Length < 0.5 && Math.Abs(Imu.Acc.Length - Params.Electronics.G) < 0.5);
            return;
        }
        for (int i = 0; i < feet.Count; i++)
        {
            Vec3 enc = r.TransposeMultiply(feet[i].World - Drive.Position) + Noise(Params.EncoderNoise);
            bool stand = feet[i].Stands;
            if (stand)
            {
                standing++;
                height -= (re * enc).Z;
                if (_standPrev[i]) { sum += (rp * _legPrev[i] - re * enc) * (1 / dt); n++; }
            }
            _legPrev[i] = enc;
            _standPrev[i] = stand;
        }
        byte mask = 0;
        for (int i = 0; i < _standPrev.Length; i++) if (_standPrev[i]) mask |= (byte)(1 << i);
        StanceMask = mask;
        HeightAboveFeet = standing > 0 ? height / standing : null;
        _blind = n > 0 ? 0 : _blind + dt;
        if (n > 0) Estimator.UpdateBodyVelocity(re.TransposeMultiply(sum * (1.0 / n) + since), Params.LegVelocitySigma / Math.Sqrt(n));
        else if (standing == 0 && Estimator.Gyro.Length < 0.05 && Math.Abs(Imu.Acc.Length - Params.Electronics.G) < 0.3)
            Estimator.UpdateStill(0.02);
        // no foot to go by for longer than any fall takes: it hangs on something or lies there rocking, going nowhere fast
        else if (_blind > 0.6) Estimator.UpdateStill(0.3);
        // the next period's turn is the gyro's alone: what the filter just corrected is no motion of the body (taken for
        // one, it feeds back through the length of the legs, and a tall unit's filter runs away)
        _attPrev = Estimator.Attitude;
    }

    private Vec3 Noise(double s) => new(_rng.NextGaussian() * s, _rng.NextGaussian() * s, _rng.NextGaussian() * s);

    private void Listen()
    {
        int steps = Drive.Steps - _stepsHeard;
        if (steps <= 0) { _stepsHeard = Drive.Steps; return; }
        _stepsHeard = Drive.Steps;
        _noise += steps * Drive.StepLoudness * Params.Hush;
        while (_noise >= 1) { _noise -= 1; Noises++; }
    }

    /// <summary>What moving takes, of what it takes at top speed: running is harder work, but far less for every metre.</summary>
    private static double Effort(double share) => share <= 1 ? share : 1 + 0.35 * (share - 1);

    private void Draw(double time)
    {
        HopperParams e = Params.Electronics;
        double v = Battery.UpdateVoltage();
        if (Battery.Soc <= 0.001 && Armed) Armed = false;
        double legs = 0;
        if (Armed)
        {
            double speed = MathUtil.Hypot(Drive.Velocity.X, Drive.Velocity.Y);
            ChassisParams c0 = Params.Chassis;
            legs = Limp is not null ? 0 : Drive.Fallen ? c0.PowerRecover : Drive.Resting ? 0 : Drive.Strain * (c0.PowerHold * (1 + 0.3 * Burden) + c0.PowerMove * (1 + 0.6 * Burden) * Effort(speed / c0.TopSpeed));
        }
        double el = Armed ? e.PowerEsp : 0;
        double tof = Armed && Tof is { } ts ? Sensors.TofOptics.Power(ts.Params) : 0;
        double rad = Radio?.Power(time) ?? 0;
        if (Armed && Limp is { Asleep: true })
        {
            Power = new PowerBreakdown(e.PowerSleep, 0, 0, 0, rad, 0);
            Energy = Energy.Add(Power, Dt);
            Battery.Draw(Power.Total, v, Dt);
            return;
        }
        double cam = Armed && Camera is not null ? e.PowerCameraIdle : 0;
        if (Camera is { } c && c.Working(time))
            cam += e.PowerCameraActive + (c.Lit(time) ? LedParams.Of(c.Params).Power(e.PowerCameraLed) : 0);
        if (time < StrobeReadyAt) cam += e.PowerStrobe;
        if (Armed) el += (Instruments?.Power ?? 0) + (SirenOn ? Siren?.Power ?? 0 : 0) + (Turret is { On: true } tu ? tu.Params.Power : 0)
            + (Sounder?.Power ?? 0) + ArmPower;
        double lidar = Armed && Limp is null && Lidar is { Params.On: true } li ? li.Params.Power : 0;
        Power = new PowerBreakdown(el, 0, 0, tof, rad, cam, legs, lidar);
        Energy = Energy.Add(Power, Dt);
        Battery.Draw(Power.Total, v, Dt);
    }
}
