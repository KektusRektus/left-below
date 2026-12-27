using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using LeftBelow.Game.Debug;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;
using World = LeftBelow.Sim.World;

namespace LeftBelow.Game.Audio;

/// <summary>
/// What the operator hears: the unit's own microphone over the radio (its drive, its steps, what happens around it and
/// how far away that is), the bunker's own noises, and the terminal. Sounds come from where they are relative to the
/// unit's nose; with distance they get late (speed of sound), quiet, and dull behind walls. When the link goes, the
/// unit's sound goes with it and static comes up. A unit without microphones (or with them switched off) sends no sound
/// at all: only the terminal is left. Reads the simulation only to make sound; nothing here acts on it.
/// </summary>
public partial class UnitAudio : Node
{
    private readonly SoundBank? _bank;
    private readonly RandomNumberGenerator _rng = new() { Seed = 77 };
    private SubViewport _space = null!;
    private readonly Dictionary<string, Loop> _loops = new();
    private readonly List<(double Due, Action Play)> _late = new();
    private readonly List<double> _strides = new();
    private readonly List<ThingState> _states = new();
    private readonly List<double> _breaths = new();
    private readonly List<bool> _stands = new();
    private object? _session;
    private World? _world;
    private int _events, _attacks, _stills, _shells, _grenades;
    private bool _busyArm;
    private bool _airborne, _fallen, _linked = true;
    private double _clock, _nextNoise = 4, _nextDrip = 2, _nextThunder = 18, _counts, _armSound = -1;
    private float _radio = 1;
    /// <summary>The unit has microphones that are on.</summary>
    private bool _ears;

    private sealed class Loop
    {
        public required AudioStreamPlayer Player;
        public float Level, Pitch = 1;
    }

    public UnitAudio(SoundBank? bank) => _bank = bank;
    public UnitAudio() : this(null) { }

    public override void _Ready()
    {
        // a small room of its own for left and right: the listener is the unit's microphone, nose along -Z
        _space = new SubViewport { OwnWorld3D = true, AudioListenerEnable3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled, Size = new Vector2I(2, 2) };
        AddChild(_space);
        // Godot mixes 3D sound only for viewports that have a camera: without this one nothing placed here is heard
        var eye = new Camera3D();
        _space.AddChild(eye);
        eye.MakeCurrent();
        var ears = new AudioListener3D();
        _space.AddChild(ears);
        ears.MakeCurrent();
    }

    /// <summary>Sets a loop's level (0..1, made audible slowly) and pitch; the player starts when first needed.</summary>
    private void Set(string cue, double level, double pitch = 1)
    {
        if (!_loops.TryGetValue(cue, out Loop? l))
        {
            if (level < 0.005 || _bank?.Stream(cue) is not { } s) return;
            l = new Loop { Player = new AudioStreamPlayer { Stream = s, Bus = SoundBank.BusOf(cue), VolumeDb = -80 } };
            AddChild(l.Player);
            _loops[cue] = l;
        }
        l.Level = Mathf.Lerp(l.Level, (float)level, 0.15f);
        l.Pitch = Mathf.Lerp(l.Pitch, (float)pitch, 0.15f);
        bool on = l.Level > 0.004f;
        if (on && !l.Player.Playing) l.Player.Play(_rng.RandfRange(0, 1.5f));
        else if (!on && l.Player.Playing) l.Player.Stop();
        l.Player.VolumeDb = Mathf.LinearToDb(Mathf.Max(l.Level, 0.0001f));
        l.Player.PitchScale = Mathf.Max(0.1f, l.Pitch);
    }

    /// <summary>At the unit itself.</summary>
    private void Own(string cue, float db = 0)
    {
        if (_ears) _bank?.Play(cue, db + Mathf.LinearToDb(Mathf.Max(_radio, 0.001f)));
    }

    /// <summary>At a place in the bunker: later, quieter and duller the farther and the more wall in between.</summary>
    /// <param name="loud">Level one metre away [dB]; the ear adapts, so distance takes less than in the open.</param>
    private void At(HopperDebugView h, string cue, Vec3 at, float loud)
    {
        if (!_ears) return;
        IRobot r = h.Unit;
        Vec3 d = at - r.Position;
        double dist = d.Length, az = Math.Atan2(d.Y, d.X) - r.Attitude.Yaw;
        float db = loud - 15f * (float)Math.Log10(Math.Max(1, dist)) + Mathf.LinearToDb(Mathf.Max(_radio, 0.001f));
        bool wall = dist > 0.5 && h.World.Terrain.RayAll(r.Position + new Vec3(0, 0, 0.15), (d + new Vec3(0, 0, 0.2)) * (1 / dist), dist - 0.3, null) is { } hit && hit.Material != Materials.Unknown;
        if (wall && loud < 6) db -= 6; // a blast comes round the corner
        if (db < -50) return;
        // nose along -Z, left along -X
        Vector3 where = dist < 0.3 ? new Vector3(0, 0, -0.1f) : new Vector3(-(float)Math.Sin(az), 0, -(float)Math.Cos(az));
        _late.Add((_clock + dist / 343.0, () =>
        {
            if (_bank?.Stream(cue) is not { } s) return;
            var p = new AudioStreamPlayer3D
            {
                Stream = s, Bus = wall && !(loud >= 6 && dist < 6) ? "Muffled" : SoundBank.BusOf(cue), VolumeDb = db, Position = where, MaxDb = 6,
                AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.Disabled, AttenuationFilterCutoffHz = 20500, PanningStrength = loud >= 5 ? 0.4f : 1.6f, // a bang fills both ears
                PitchScale = _rng.RandfRange(0.96f, 1.04f),
            };
            _space.AddChild(p);
            p.Finished += p.QueueFree;
            p.Play();
            if (cue is "shot" or "launch" or "blast" or "breach" or "ceiling_fall") _bangs.Add(p);
        }));
    }

    /// <summary>The microphone recovers: the tail of a bang gives way to what the unit's own mechanism does next. One that
    /// only just went off keeps its force.</summary>
    private void Recovered()
    {
        _bangs.RemoveAll(p => !IsInstanceValid(p) || p.IsQueuedForDeletion());
        foreach (AudioStreamPlayer3D p in _bangs.Where(p => p.GetPlaybackPosition() > 0.35).ToList())
        {
            CreateTween().TweenProperty(p, "volume_db", p.VolumeDb - 24, 0.3);
            _bangs.Remove(p);
        }
    }

    private readonly List<AudioStreamPlayer3D> _bangs = new();

    /// <summary>Call every frame while the run goes on.</summary>
    public void Update(HopperDebugView h, double delta)
    {
        if (_bank is null) return;
        IRobot r = h.Unit;
        double now = h.World.Time;
        if (!ReferenceEquals(r, _session)) Restart(h);
        bool still = h.Paused || delta <= 0;
        _clock += delta;
        for (int i = _late.Count - 1; i >= 0; i--)
            if (_clock >= _late[i].Due) { var p = _late[i].Play; _late.RemoveAt(i); p(); }

        // the radio carries the unit's sound
        bool linked = now - h.Link.LastAckTime < 0.5;
        if (linked != _linked) _bank.Play(linked ? "link_back" : "link_lost");
        _linked = linked;
        _ears = (h.Walker?.Instruments ?? h.Robot?.Instruments) is { Hears: true };
        double bad = linked ? MathUtil.Clamp(h.Link.PacketErrorRate, 0, 1) : 1;
        _radio = _ears ? Mathf.Lerp(_radio, linked && r.Armed ? (float)(1 - 0.5 * bad) : 0f, 0.2f) : 0;
        Set("static_loop", still ? 0 : linked ? 0.35 * bad * bad + (_ears && _radio < 0.4 ? 0.1 : 0) : 0.22);
        Set("terminal_loop", 0.5);
        float on = still ? 0 : _radio;

        Recover(delta);
        Drive(h, on);
        Place(h, on);
        if (still) return;
        Steps(h);
        foreach (WorldEvent e in New(h)) Hear(h, e);
        Creatures(h, delta);
        Room(h, delta);
        Instruments(h, delta);
    }

    private void Restart(HopperDebugView h)
    {
        _session = h.Unit;
        // another unit in the same bunker (Tab): what happened before is over
        bool begins = !ReferenceEquals(_world, h.World) && h.World.Time < 0.5 && h.Site.Floor == 0;
        _world = h.World;
        _events = h.World.Events.Count;
        _attacks = Contacts(h);
        _stills = h.Station.Photos.Count;
        _shells = h.Walker?.Gun?.Shells ?? 0;
        _grenades = h.Walker?.GrenadesLeft ?? 0;
        _busyArm = h.Walker is { ArmJob: not null } or { Hand: not null };
        _airborne = _fallen = false;
        _late.Clear();
        _strides.Clear();
        _states.Clear();
        _breaths.Clear();
        _stands.Clear();
        _landings.Clear();
        _armSound = -1;
        if (begins) LetOut(h);
    }

    /// <summary>The run starts: the unit is let out next to the operator, the rest of the team after it.</summary>
    private void LetOut(HopperDebugView h)
    {
        double at = _clock + 0.3;
        float db = -4;
        foreach (TeamUnit u in h.Team.OrderBy(u => !ReferenceEquals(u, h.Member)))
        {
            string cue = u.Robot is WalkerRobot w ? w.Params.Chassis switch { ScoutParams => "deploy_scout", HeavyParams => "deploy_heavy", _ => "deploy" } : "deploy_hopper";
            float level = db;
            _late.Add((at, () => _bank?.Play(cue, level)));
            at += 1.3;
            db = -11;
        }
    }

    private static int Contacts(HopperDebugView h)
    {
        int hits = 0;
        foreach (Thing t in h.Things) if (t.Breed.Contact) hits += t.Attacks;
        return hits;
    }

    private IEnumerable<WorldEvent> New(HopperDebugView h)
    {
        for (; _events < h.World.Events.Count; _events++) yield return h.World.Events[_events];
    }

    private static readonly string[] Legs = { "drive_walker_loop", "drive_trot_loop", "drive_hexapod_loop", "drive_biped_loop", "drive_heavy_loop" };
    /// <summary>Strides a second in the walker's trot as it was rendered.</summary>
    private const double TrotPace = 2.4;

    /// <summary>The sound of a legged unit's walk, and how many strides a second it was rendered with.</summary>
    public static (string Cue, double Pace) Walks(WalkerRobot w) => w.Params.Chassis switch
    {
        HeavyParams => ("drive_heavy_loop", 0.7),
        StepperParams { Balancing: true } => ("drive_biped_loop", 1.1),
        StepperParams => ("drive_hexapod_loop", 1.5),
        _ => ("drive_walker_loop", 1.4),
    };

    public static string StepOf(WalkerRobot w) => w.Params.Chassis switch
    {
        HeavyParams => "step_heavy",
        StepperParams { Balancing: true } => "step_biped",
        StepperParams => "step_hexapod",
        _ => "step",
    };

    private readonly List<double> _landings = new();

    /// <summary>Strides a second over the last steps; 0: it stands.</summary>
    private double StepPace(WalkerRobot w, double now)
    {
        int feet = Math.Max(1, w.Drive.Feet.Count);
        while (_landings.Count > 2 * feet + 1) _landings.RemoveAt(0);
        if (_landings.Count > 0 && now - _landings[^1] > 1.2) _landings.Clear();
        if (_landings.Count == 0) return 0;
        double span = _landings[^1] - _landings[0];
        return _landings.Count <= feet || span < 0.05 ? Walks(w).Pace : (_landings.Count - 1) / span / feet;
    }

    /// <summary>The unit's own machinery.</summary>
    private void Drive(HopperDebugView h, float on)
    {
        double wheels = 0, tracks = 0, legs = 0, up = 0, trot = 0, rotors = 0, pitch = 1, lidar = 0, turret = 0, flame = 0, siren = 0, ratchet = 0, arm = 0, armPitch = 1;
        string walks = "";
        if (h.Walker is { } w)
        {
            ChassisParams c = w.Params.Chassis;
            double turn = Math.Abs(w.AngularVelocity.Z) / Math.Max(0.1, c.TopTurn);
            double go = MathUtil.Clamp(MathUtil.Hypot(w.Velocity.X, w.Velocity.Y) / Math.Max(0.05, c.TopSpeed) + 0.5 * turn, 0, 1.2);
            bool alive = w.Armed;
            switch (c)
            {
                case RoverParams { Tracked: true }: tracks = alive ? 0.95 * Math.Min(1, 2.5 * go) : 0; pitch = 0.82 + 0.18 * go; break;
                case RoverParams: wheels = alive ? 0.9 * Math.Min(1, 2.5 * go) : 0; pitch = 0.82 + 0.18 * go; break;
                case ScoutParams: rotors = alive && !w.Drive.Resting && !((Scout)w.Drive).Fouled ? 0.55 : 0; pitch = 0.95 + 0.12 * go + 0.05 * w.Velocity.Z; break;
                default:
                    // the whine rises and falls with every step, so it runs at the pace of the real ones; standing, the motors only hold
                    (walks, double pace) = Walks(w);
                    double steps = StepPace(w, h.World.Time);
                    trot = w.Quad?.GaitMix ?? 0;
                    if (alive && !w.Fallen && steps > 0) legs = 0.55 + 0.35 * Math.Min(1, go);
                    pitch = steps > 0 ? MathUtil.Clamp(steps / (pace + trot * (TrotPace - pace)), 0.75, 1.3) : 1;
                    up = alive && w.Fallen && w.Limp is null ? 0.8 : 0;
                    break;
            }
            lidar = alive && w.Limp is null && w.Lidar is { Params.On: true } ? 0.14 : 0;
            turret = w.Turret is { On: true } t ? t.Tracking ? 0.7 : 0.35 : 0;
            flame = h.World.Time < w.FlameUntil ? 1 : 0;
            siren = w.SirenOn ? 0.55 : 0;
            arm = w.ArmJob is not null ? 0.6 : 0;
            // (led by hand its motors are heard as fast and as hard as they work)
            if (w.Hand is { } led) (arm, armPitch) = led.Out < 1 ? (0.6, 1) : (0.06 + 0.5 * Math.Min(1, led.Velocity.Length / led.Params.Speed) + 0.3 * led.Load * led.Load, 0.85 + 0.35 * Math.Min(1, led.Velocity.Length / led.Params.Speed) - 0.12 * led.Load);
        }
        else if (h.Robot is { } hp)
            ratchet = hp.Armed && !hp.Fallen && !hp.Airborne && hp.Hops > 0 && MathUtil.Hypot(hp.Velocity.X, hp.Velocity.Y) < 0.2 && hp.Power.Total > 1.5 ? 0.4 : 0;
        Set("drive_wheels_loop", wheels * on, pitch);
        Set("drive_tracks_loop", tracks * on, pitch);
        foreach (string cue in Legs) Set(cue, cue == "drive_trot_loop" ? legs * Math.Sqrt(trot) * on : cue == walks ? legs * Math.Sqrt(1 - trot) * on : 0, pitch);
        Set("drive_get_up_loop", up * on);
        Set("drive_rotors_loop", rotors * on, pitch);
        Set("ratchet_loop", ratchet * on);
        Set("lidar_loop", lidar * on);
        Set("turret_loop", turret * on);
        Set("flame_loop", flame * on);
        Set("siren_loop", siren * on);
        Set("arm_loop", arm * on, armPitch);
        Tools(h, on);
    }

    /// <summary>A tool that runs somewhere: until when, and how loud it is from here (0..1).</summary>
    private readonly Dictionary<string, (double Until, double Level)> _running = new();

    /// <summary>Driver, grinder and saw: in the operator's hand as fast and as hard as they work, elsewhere as loud as they are from there.</summary>
    private void Tools(HopperDebugView h, double on)
    {
        double driver = 0, grinder = 0, saw = 0, cutG = 0, cutS = 0, hammer = 0, speed = 1;
        if (h.Walker is { Armed: true, Hand: { } led })
        {
            speed = Math.Max(0.3, 0.35 + 0.65 * led.Spin - (led.Cutting > 0 ? 0.10 * led.Load : 0));
            double run = Math.Sqrt(led.Spin);
            switch (led.Tool)
            {
                case LeftBelow.Sim.Work.HandTool.Driver: driver = 0.5 * run; break;
                case LeftBelow.Sim.Work.HandTool.Grinder: (grinder, cutG) = (0.45 * run, 0.7 * led.Cutting); break;
                case LeftBelow.Sim.Work.HandTool.Saw: (saw, cutS) = (0.7 * run, 0.95 * led.Cutting); break;
                case LeftBelow.Sim.Work.HandTool.Hammer: hammer = run * (led.Cutting > 0 ? 0.95 : 0.3); break;
            }
        }
        double Far(string kind) => _running.TryGetValue(kind, out var r) && _clock < r.Until ? r.Level : 0;
        double g = Far("grind"), s = Far("saw");
        Set("driver_loop", Math.Max(driver, 0.5 * Far("screw")) * on, speed);
        Set("grinder_loop", Math.Max(grinder, 0.4 * g) * on, speed);
        Set("grinder_cut_loop", Math.Max(cutG, 0.6 * g) * on, 0.5 + 0.5 * speed);
        Set("hammer_loop", Math.Max(hammer, 0.9 * Far("hammer")) * on, hammer > 0 ? 0.7 + 0.3 * speed : 1);
        Set("saw_loop", Math.Max(saw, 0.6 * s) * on, speed);
        Set("saw_cut_loop", Math.Max(cutS, 0.9 * s) * on, 0.5 + 0.5 * speed);
    }

    /// <summary>The bunker where the unit is, and noises from nobody knows where.</summary>
    private void Place(HopperDebugView h, float on)
    {
        Vec3 p = h.Unit.Position;
        HazardField? hz = h.World.Hazards;
        double wet = 0;
        foreach (Puddle q in h.Level.Puddles) wet = Math.Max(wet, 1 - MathUtil.Hypot(q.Center.X - p.X, q.Center.Y - p.Y) / 3.5);
        // (the worse it is, the more there is in the air; nothing says so)
        double stir = (h.World.Unrest?.Level ?? 40) / 100;
        Set("bunker_loop", (0.7 + 0.6 * stir) * on);
        Set("vent_loop", 0.35 * on * (0.6 + 0.4 * Math.Sin(p.X * 0.7 + p.Y * 0.5)));
        Set("water_loop", 0.5 * wet * on);
        Set("gas_loop", 0.7 * Math.Min(1, hz?.Gas(p) ?? 0) * on);
        Set("smoulder_loop", 0.8 * Math.Min(1, (hz?.Smoke(p, p + new Vec3(0.5, 0, 0)) ?? 0) / 1.5) * on);
        double odd = hz is null ? 0 : Math.Max(MathUtil.Clamp((hz.Magnetic(p) - 55) / 200, 0, 1), MathUtil.Clamp(hz.RadioLoss(p) / 25, 0, 1));
        Set("anomaly_loop", 0.8 * odd * on);
        if (on <= 0) return;
        if (_clock > _nextDrip)
        {
            _nextDrip = _clock + _rng.RandfRange(0.8f, 5f) * (wet > 0 ? 0.4 : 1);
            At(h, "drip", p + Somewhere(1, 5), -12);
        }
        // the storm outside comes down the way in, on the top level
        double fromDoor = MathUtil.Hypot(p.X - h.Level.Base.X, p.Y - h.Level.Base.Y);
        if (_clock > _nextThunder)
        {
            _nextThunder = _clock + _rng.RandfRange(25, 80);
            if (h.Site.Floor == 0 && fromDoor < 14) At(h, "thunder", new Vec3(h.Level.Base.X, h.Level.Base.Y, 0.5), -8);
        }
        Set("rain_loop", h.Site.Floor == 0 ? 0.35 * Math.Exp(-fromDoor / 3.5) * on : 0);
        if (_clock < _nextNoise) return;
        _nextNoise = _clock + _rng.RandfRange(9, 34);
        float k = _rng.Randf();
        At(h, k < 0.35f ? "groan" : k < 0.6f ? "rubble" : k < 0.82f ? "thud_far" : "pipe_knock", p + Somewhere(5, 13), k is > 0.35f and < 0.6f ? 2 : 6);
    }

    private Vec3 Somewhere(float near, float far)
    {
        float a = _rng.RandfRange(0, Mathf.Tau), d = _rng.RandfRange(near, far);
        return new Vec3(d * Math.Cos(a), d * Math.Sin(a), 0.3);
    }

    private void Steps(HopperDebugView h)
    {
        IRobot r = h.Unit;
        if (h.Robot is not null && r.Airborne != _airborne && !r.Fallen) Own(r.Airborne ? "hop_jump" : "hop_land", -5);
        _airborne = r.Airborne;
        if (h.Walker is { } w)
        {
            var feet = w.Drive.Feet;
            float soft = Mathf.LinearToDb((float)MathUtil.Clamp(0.35 + w.Velocity.Length, 0.3, 1));
            for (int i = 0; i < feet.Count; i++)
            {
                if (_stands.Count <= i) _stands.Add(true);
                if (feet[i].Stands && !_stands[i] && !w.Fallen && w.Params.Chassis is not RoverParams)
                {
                    Own(StepOf(w), soft - 7);
                    _landings.Add(h.World.Time);
                }
                _stands[i] = feet[i].Stands;
            }
            if (w.Gun is { } g && g.Shells < _shells)
            {
                _shells = g.Shells;
                if (g.Loaded && g.Params.Reload > 0) _late.Add((_clock + Math.Max(0.4, g.Params.Reload - 1.2), () => { Recovered(); Own("gun_reload", 5); })); // home just as it is ready
            }
            if (w.GrenadesLeft < _grenades && w.GrenadesLeft > 0) 
            {
                _late.Add((_clock + 0.4, () => { Recovered(); Own("launcher_reload", 5); }));
                _late.Add((_clock + 1.7, Recovered)); // the grenade may have gone off meanwhile
            }
            _grenades = w.GrenadesLeft;
            if (w.ArmJob is { } job && !_busyArm)
            {
                Own("arm_unfold", -7);
                if (job.Task is LeftBelow.Sim.ArmTask.OpenDoor or LeftBelow.Sim.ArmTask.CloseDoor) _late.Add((_clock + 0.7, () => { if (h.Walker?.ArmJob is not null) Own("door_wheel", -5); }));
            }
            if (w.Hand is not null && !_busyArm) Own("arm_unfold", -7);
            _busyArm = w.ArmJob is not null || w.Hand is not null;
            if (_fallen && !w.Fallen) Own("servo_strain", -9); // it got up
        }
        if (r.Fallen && !_fallen) Own("fall", -3);
        _fallen = r.Fallen;
        if (_armSound > 0 && _clock > _armSound) { _armSound = -1; Own("mine_armed", -4); }
    }

    /// <summary>Something the unit did on command (the terminal calls it with the sound of it).</summary>
    public void Did(string cue)
    {
        Own(cue, cue is "gun_arm" or "gun_empty" or "switch" or "posture" ? -8 : -5);
        if (cue == "mine_deploy") _armSound = _clock + World.ClaymoreDelay;
    }

    /// <summary>An alarm of the terminal: at the operator's, so no radio carries it.</summary>
    public void Alarm(string cue) => _bank?.Play(cue, cue.EndsWith("_critical") || cue == "alarm_unit_lost" ? -5 : -9);

    private double _deaf;
    private readonly Dictionary<string, AudioEffectAmplify> _ducked = new(); // (an effect: the bus volumes are the operator's, AudioLevels)

    /// <summary>A gun or a blast overloads the microphone: everything else drops away and comes back slowly, which is
    /// also what makes a bang loud when the output has no room left above it.</summary>
    private void Deafen(double how)
    {
        if (_ears) _deaf = Math.Max(_deaf, MathUtil.Clamp(how, 0, 1));
    }

    private void Recover(double delta)
    {
        if (_deaf <= 0 && _ducked.Count == 0) return;
        foreach (string name in new[] { "Music", "Ambience" })
        {
            int bus = AudioServer.GetBusIndex(name);
            if (bus < 0) continue;
            if (!_ducked.TryGetValue(name, out AudioEffectAmplify? duck)) AudioServer.AddBusEffect(bus, _ducked[name] = duck = new AudioEffectAmplify());
            duck.VolumeDb = -24 * (float)Math.Min(1, 1.4 * _deaf);
        }
        if (_deaf <= 0) Undeafen();
        _deaf = Math.Max(0, _deaf - delta / 2.2);
    }

    private void Undeafen()
    {
        foreach (var (name, duck) in _ducked)
        {
            int bus = AudioServer.GetBusIndex(name);
            for (int e = AudioServer.GetBusEffectCount(bus) - 1; e >= 0; e--) if (AudioServer.GetBusEffect(bus, e) == duck) AudioServer.RemoveBusEffect(bus, e);
        }
        _ducked.Clear();
    }

    public override void _ExitTree()
    {
        Undeafen();
        _deaf = 0;
    }

    private void Hear(HopperDebugView h, WorldEvent e)
    {
        double away = (e.At - h.Unit.Position).Length;
        switch (e.Kind)
        {
            case "blast": At(h, away < 7 ? "blast" : "blast_far", e.At, away < 7 ? 6 : 14); Deafen(1.3 - away / 8); break;
            case "shot": At(h, "shot", e.At, 5); Deafen(1 - away / 8); break;
            case "turret": At(h, "turret_shot", e.At, 0); if (away < 0.5) _late.Add((_clock + 0.06, () => Own("turret_feed", -10))); Deafen(0.45 - away / 12); break;
            case "strobe": At(h, "strobe_fire", e.At, 2); break;
            case "decoy": At(h, "decoy_chirp", e.At, -4); break;
            case "tripwire": At(h, "tripwire", e.At, 0); break;
            case "lift": At(h, "lift", e.At, 2); break;
            case "fibre": Own("snip", -8); break;
            case "spool": Own("fibre_release", -6); break;
            case "chirp": At(h, "chirp", e.At, 2); break;
            case "launch": At(h, "launch", e.At, 3); Deafen(0.4 - away / 12); break;
            case "flashbang": At(h, "flashbang", e.At, 6); Deafen(1.2 - away / 8); break;
            case "tap": At(h, "clank", e.At, -16 + 10 * (float)e.Loud); break;
            case "lever": At(h, "clank", e.At, -12 + 16 * (float)e.Loud); break;
            case "grasp": Own("dock_lock", -16); break;
            case "screw" or "grind" or "saw" or "hammer":
                if (h.Walker?.Hand is { } mine && (mine.Tip - e.At).Length < 0.5) break; // (that one is heard as it runs)
                _running[e.Kind] = (_clock + 0.4, Math.Pow(Math.Max(1, away), -0.75));
                break;
            case "tick": At(h, "clank", e.At, -20); break;
            case "screw_out": At(h, "screw_out", e.At, -4); break;
            case "cut_through": At(h, "cut_through", e.At, 0); break;
            case "trip": Own("motor_trip", -5); break;
            case "shears": At(h, "shears_close", e.At, -3); break;
            case "bar_cut": At(h, "bar_cut", e.At, 5); break;
            case "jam": At(h, "saw_jam", e.At, 3); break;
            case "concrete_cracks": At(h, "concrete_cracks", e.At, 6); break;
            case "mesh_falls": At(h, "mesh_falls", e.At, 6); break;
            case "tear": At(h, "cable_tear", e.At, 0); break;
            case "drawer": At(h, "drawer", e.At, 1); break;
            case "isolator": At(h, "isolator", e.At, 0); break;
            case "part_out": At(h, "part_out", e.At, -2); break;
            case "fuse_in": At(h, "fuse_in", e.At, 0); break;
            case "clatter": At(h, "clatter", e.At, -8 + 10 * (float)e.Loud); break;
            case "wall_gives": At(h, "wall_gives", e.At, 5); break;
            case "wall_falls": At(h, "wall_falls", e.At, 12); Deafen(0.7 - away / 9); break;
            case "locker_falls": At(h, "locker_falls", e.At, 9); break;
            case "door_power": At(h, "door_power", e.At, 4); break;
            case "shock": At(h, "zap", e.At, 3); break;
            case "whip": At(h, "bar_cut", e.At, 2); break;
            case "stray": At(h, "turret_shot", e.At, 6); Deafen(0.5 - away / 6); break;
            case "slip": Own("dock_release", -10); break;
            case "clank": At(h, "clank", e.At, -6); break;
            case "patched": Own("mine_armed", -8); break;
            case "beep": At(h, "charge_beep", e.At, 0); break;
            case "charge": At(h, "charge_set", e.At, 0); _armSound = _clock + 1.2; break;
            case "throw": At(h, "throw", e.At, -1); break;
            case "breach": At(h, away < 14 ? "breach" : "blast_far", e.At, away < 14 ? 6 : 14); Deafen(1.4 - away / 10); break;
            case "creak": At(h, "door_creak", e.At, -2); break;
            case "door": At(h, "door_open", e.At, 2); break;
            case "door_shut": At(h, "door_close", e.At, 2); break;
            case "dock": At(h, "dock_lock", e.At, -2); break;
            case "undock": At(h, "dock_release", e.At, -2); break;
            case "snip": Own("snip", -4); break;
            case "papers": Own("pickup", -8); break;
            case "note": Own("paper", -6); break;
            case "pickup": Own("pickup", -5); break;
            case "knock": At(h, "pipe_knock", e.At, 7); break;
            case "groan": At(h, "groan", e.At, 6); break;
            case "thud": At(h, "thud_far", e.At, 8); break;
            case "switch": At(h, "switch", e.At, 4); break;
            case "power": At(h, "lift", e.At, 6); At(h, "groan", e.At, 10); break;
            case "crack": At(h, "ceiling_crack", e.At, 5); break;
            case "ceiling_fall": At(h, "ceiling_fall", e.At, 13); Deafen(1.1 - away / 9); break;
            case "duct_fall": At(h, "duct_fall", e.At, 11); Deafen(0.8 - away / 9); break;
            case "collapse": At(h, "collapse", e.At, 4); break;
            case "voice": At(h, "whisper", e.At, -2); break;
            case "upset": _bank!.Play("glitch", -4); break;
            case "sentry_challenge": At(h, "sentry_challenge", e.At, 3); break;
            case "sentry_shot": At(h, "sentry_shot", e.At, 4); Deafen(0.5 - away / 12); break;
            case "sentry_lost": At(h, "sentry_turn", e.At, -4); break;
            case "vent": At(h, "vent_rattle", e.At, 0); break;
            case "steam": At(h, "steam", e.At, 3); break;
            case "zap": At(h, "zap", e.At, 2); break;
            case "bones": At(h, "bones", e.At, -3); break;
        }
    }

    /// <summary>The breeds that are not stalkers. <paramref name="many"/> gathers how loud the ticks are here.</summary>
    private void Other(HopperDebugView h, Thing t, int i, double delta, ref double many)
    {
        Vec3 p = t.Position;
        double away = (p - h.Unit.Position).Length;
        ThingState was = _states[i];
        _states[i] = t.State;
        if (t.Breed.Mind == Mind.Swarm)
        {
            if (t.DuctAt is { } inside) // in the wall: a rattle over sheet metal, from where they are
            {
                _breaths[i] -= delta;
                if (_breaths[i] > 0) return;
                _breaths[i] = _rng.RandfRange(0.8f, 2.4f);
                At(h, "vent_rattle", inside, -7);
            }
            else if (!t.Dead) many += (t.Moving ? 0.22 : 0.08) / (0.4 + away * away);
            else if (was != ThingState.Dead) At(h, "ticks_dies", p, -4);
            return;
        }
        if (t.State != was)
        {
            if (t.State == ThingState.Attack) At(h, t.Breed.Mind == Mind.Ambush ? "rigger_drop" : t.Breed.Mind == Mind.Guard ? "clank" : "loader_horn", p, 2);
            else if (t.State == ThingState.Dead) At(h, t.Breed.Mind == Mind.Ambush ? "rigger_dies" : t.Breed.Mind == Mind.Guard ? "sentry_dies" : "thing_dies", p, 1);
            else if (t.State == ThingState.Fleeing && t.Breed.Mind == Mind.Ambush) At(h, "rigger_ratchet", p, -2); // found out
        }
        if (t.Dead) return;
        if (t.Breed.Mind == Mind.Ambush) { Rigger(h, t, i, delta, away); return; }
        if (t.Breed.Mind == Mind.Guard)
        {
            _breaths[i] -= delta;
            if (_breaths[i] > 0 || t.State != ThingState.Lurk || away > 9) return;
            _breaths[i] = _rng.RandfRange(3.5f, 6);
            At(h, "sentry_turn", p, -5);
            return;
        }
        if (t.Moving)
        {
            _strides[i] += delta * h.TimeScale;
            if (_strides[i] > 0.95) { _strides[i] = 0; At(h, "loader_step", p, 2); }
        }
        _breaths[i] -= delta;
        if (t.Breed.Mind == Mind.Press && _breaths[i] <= 0 && away < 8)
        {
            _breaths[i] = _rng.RandfRange(4, 8);
            // it has parts of units in it, and they still call
            At(h, _rng.Randf() < 0.3f ? "decoy_chirp" : "loader_horn", p, -6);
        }
    }

    /// <summary>It crawls in short bursts, runs when it was seen, and while it hangs still a dry clicking now and then is all
    /// there is to tell that something is up there.</summary>
    private void Rigger(HopperDebugView h, Thing t, int i, double delta, double away)
    {
        bool runs = t.State is ThingState.Fleeing or ThingState.Attack;
        if (t.Moving && t.State != ThingState.Attack)
        {
            _strides[i] += delta * h.TimeScale;
            if (_strides[i] > (runs ? 0.85 : 0.30)) { _strides[i] = 0; At(h, runs ? "rigger_run" : "rigger_step", t.Position, runs ? -4 : -9); }
        }
        _breaths[i] -= delta;
        if (_breaths[i] > 0 || t.State != ThingState.Lurk || away > 6) return;
        _breaths[i] = _rng.RandfRange(7, 16);
        At(h, "rigger_ratchet", t.Position, -12);
    }

    private double _roomDue;
    private float _roomSize = 0.3f, _roomWet = 0.1f, _roomDelay = 15;
    private AudioEffectReverb[]? _reverbs;

    /// <summary>The room the unit stands in, as it sounds: rays all round give its size and how much of it is open, Sabine's
    /// formula the time the sound takes to die, the mean way to a wall the delay before it answers.</summary>
    private void Room(HopperDebugView h, double delta)
    {
        if (_reverbs is null)
        {
            _reverbs = new AudioEffectReverb[1];
            string[] buses = { "Sfx" }; // what comes through walls runs through it too
            for (int i = 0; i < 1; i++)
            {
                int bus = AudioServer.GetBusIndex(buses[i]);
                if (bus < 0) continue;
                for (int e = AudioServer.GetBusEffectCount(bus) - 1; e >= 0; e--) if (AudioServer.GetBusEffect(bus, e) is AudioEffectReverb old) _reverbs[i] = old;
                if (_reverbs[i] is not null) continue;
                _reverbs[i] = new AudioEffectReverb { Dry = 1, Hipass = 0.12f, Spread = 0.8f };
                AudioServer.AddBusEffect(bus, _reverbs[i], 0);
            }
        }
        _roomDue -= delta;
        if (_roomDue <= 0)
        {
            _roomDue = 0.4;
            Vec3 o = h.Unit.Position + new Vec3(0, 0, 0.15);
            double sum = 0, area = 0, soft = 0;
            const int n = 24;
            for (int i = 0; i < n; i++)
            {
                double a = Math.Tau * i / n;
                var hit = h.World.Terrain.RayAll(o, new Vec3(Math.Cos(a), Math.Sin(a), 0), 12, null);
                double r = hit?.T ?? 12;
                sum += r;
                area += Math.PI / n * r * r;
                soft += hit is null ? 0.6 : hit.Value.Leaf ? 0.5 : 0.045; // concrete answers, an opening swallows
            }
            double mean = sum / n, high = BunkerGenerator.WallHeight, wall = Math.Tau * mean * high;
            double decay = 0.161 * area * high / (wall * soft / n + 2 * area * 0.05 + 0.4);
            _roomSize = (float)MathUtil.Clamp(decay / 2.6, 0.12, 0.92);
            _roomWet = (float)MathUtil.Clamp(0.06 + 0.10 * decay, 0.06, 0.30);
            _roomDelay = (float)MathUtil.Clamp(2000 * mean / 343, 4, 60);
        }
        for (int i = 0; i < 1; i++)
            if (_reverbs[i] is { } v)
            {
                v.RoomSize = Mathf.Lerp(v.RoomSize, _roomSize, 0.05f);
                v.Wet = Mathf.Lerp(v.Wet, _roomWet, 0.05f);
                v.PredelayMsec = Mathf.Lerp(v.PredelayMsec, _roomDelay, 0.05f);
                v.Damping = 0.45f;
            }
    }

    private void Creatures(HopperDebugView h, double delta)
    {
        double many = 0;
        for (int i = 0; i < h.Things.Count; i++)
        {
            Thing t = h.Things[i];
            if (_states.Count <= i) { _states.Add(t.State); _strides.Add(0); _breaths.Add(3 + 2 * i); }
            if (t.Breed.Mind != Mind.Stalk) { Other(h, t, i, delta, ref many); continue; }
            Vec3 mouth = t.Position + new Vec3(0, 0, 0.5);
            double away = (t.Position - h.Unit.Position).Length;
            if (t.State != _states[i])
            {
                if (t.State == ThingState.Attack) At(h, "thing_charge", mouth, 2);
                else if (t.State == ThingState.Stalk && _states[i] is ThingState.Hunt or ThingState.Roam) At(h, "thing_spool", mouth, 0);
                else if (t.State == ThingState.Dead) At(h, "thing_dies", mouth, 1);
                _states[i] = t.State;
            }
            if (t.Dead) continue;
            if (t.Moving)
            {
                double speed = t.State is ThingState.Attack or ThingState.Fleeing ? 1.0 : 0.45;
                _strides[i] += delta * h.TimeScale * speed;
                if (_strides[i] > 0.52) { _strides[i] = 0; At(h, "thing_step", t.Position, t.State == ThingState.Attack ? 1 : -5); }
            }
            _breaths[i] -= delta;
            if (_breaths[i] <= 0 && away < 4.5)
            {
                _breaths[i] = _rng.RandfRange(3.2f, 6);
                At(h, "thing_idle", mouth, -7);
            }
        }
        int hits = Contacts(h);
        Set("ticks_loop", h.Paused ? 0 : Math.Min(0.9, many) * _radio);
        if (hits > _attacks) Own("hit", 0);
        _attacks = hits;
    }

    private double _beep;

    private void Instruments(HopperDebugView h, double delta)
    {
        if (h.Station.Photos.Count > _stills) _bank!.Play("still_in");
        _stills = h.Station.Photos.Count;
        // one click a count, as long as clicks can be told apart
        if (h.Station.Instruments.Counts is double cps && _linked)
        {
            _counts += Math.Min(cps, 45) * delta * _rng.RandfRange(0.2f, 1.8f);
            if (_counts >= 1) { _counts = 0; _bank!.Play("geiger", -6); }
        }
        // the transmitter that is looked for: a beep every second and a half where it is hardly heard, seven a second beside it
        _beep -= delta;
        if (h.Mission is { Kind: LeftBelow.Sim.Missions.JobKind.Signal, Traced: false } && h.Station.Instruments.Beacon is double dbm && _linked && _beep <= 0)
        {
            _beep = Mathf.Lerp(1.5f, 0.14f, Mathf.Clamp(((float)dbm + 100) / 62, 0, 1));
            _bank!.Play("signal_beep", -13);
        }
    }
}
