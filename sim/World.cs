using LeftBelow.Sim.Numerics;
using System.Collections.Generic;
using System;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Radio;
using LeftBelow.Sim.Sensors;

namespace LeftBelow.Sim;

/// <summary>
/// The simulated world: terrain, robots and the clock. <see cref="Step"/> advances one physics tick of
/// <see cref="Dt"/>; firmware (estimator, controller) runs every <see cref="FirmwareDivider"/> ticks, the dToF sensor
/// at its frame rate (frames go into the radio), the channel every 50 ms, the radio every 1 ms, the base station's
/// correction back down every 0.5 s, the on-board assist every 20 ms.
/// Reference: <c>class Sim</c> in reference/core.js (only the parts ported so far).
/// </summary>
public sealed partial class World
{
    /// <summary>Physics time step [s] (20 kHz).</summary>
    public const double Dt = 5e-5;
    /// <summary>Firmware period in physics ticks (1 kHz).</summary>
    public const int FirmwareDivider = 20;
    public const double FirmwareDt = 1e-3;

    private readonly List<Hopper> _robots = new();
    private readonly List<WalkerRobot> _walkers = new();
    // every unit in the order it was added; the creatures hunt the first and count the noises they heard
    private readonly List<IRobot> _units = new();
    private readonly List<int> _heard = new();

    public World(ITerrain terrain) => Terrain = terrain;

    public ITerrain Terrain { get; }
    /// <summary>Simulated time [s] and physics ticks so far.</summary>
    public double Time { get; private set; }
    public long Steps { get; private set; }
    public IReadOnlyList<Hopper> Robots => _robots;
    public IReadOnlyList<WalkerRobot> Walkers => _walkers;
    /// <summary>Every unit, hoppers and walkers, in the order they were added.</summary>
    public IReadOnlyList<IRobot> Units => _units;

    /// <summary>Called with every new dToF frame (the link will take them from here).</summary>
    public System.Action<Hopper, TofFrame>? TofFrameReady { get; set; }

    /// <summary>Called with every camera still when it is taken (truth side: the full picture).</summary>
    public System.Action<Hopper, CameraStill>? CameraStillTaken { get; set; }

    /// <param name="rng">The robot's own random stream (IMU noise and biases).</param>
    /// <param name="tofRng">The dToF sensor's own random stream; null = no sensor fitted.</param>
    /// <param name="cameraRng">The camera's own random stream; null = no camera fitted.</param>
    public Hopper AddHopper(HopperParams p, Rng rng, Numerics.Vec2 spawn, double yaw = System.Math.PI / 2, Rng? tofRng = null,
        Rng? cameraRng = null, Rng? laserRng = null, Rng? instrumentRng = null)
    {
        var h = new Hopper(p, Terrain, rng, spawn, yaw);
        var sight = new UnitSight(this) { Owner = h };
        if (tofRng != null) h.Tof = new TofSensor(p.Tof, new UnitSight(this) { Owner = h, PastRemains = true }, tofRng) { CreatureHit = ThingSeen, Air = Air, Movables = HitRemains };
        if (cameraRng != null) h.Camera = Eye(new CameraSensor(p.Camera, p.Tof, new UnitSight(this) { Owner = h, Detailed = true }, cameraRng), h);
        if (laserRng != null) h.Laser = new LaserLine(p.Laser, sight, laserRng);
        if (p.Loadout.Instruments.Count > 0) h.Instruments = new Robots.Payloads.Instruments(p.Loadout, sight, instrumentRng ?? new Rng(6151), p.Tof.Position);
        _robots.Add(h);
        AddUnit(h);
        return h;
    }

    /// <summary>A walker standing at <paramref name="spawn"/>. It runs at the firmware rate (1 kHz).</summary>
    /// <param name="rng">The walker's own random stream (IMU, joint encoders).</param>
    /// <param name="tofRng">The dToF sensor's own random stream; null = no sensor fitted.</param>
    /// <param name="cameraRng">The camera's own random stream; null = no camera fitted.</param>
    /// <param name="lidarRng">The lidar's own random stream; null = no lidar fitted.</param>
    /// <param name="instrumentRng">The small instruments' own random stream (null: a fixed one).</param>
    public WalkerRobot AddWalker(WalkerParams p, Rng rng, Numerics.Vec2 spawn, double yaw = System.Math.PI / 2, Rng? tofRng = null,
        Rng? cameraRng = null, Rng? lidarRng = null, Rng? instrumentRng = null, Rng? laserRng = null)
    {
        var w = new WalkerRobot(p, Terrain, rng, spawn, yaw);
        UnitSight sight = new(this) { Owner = w }, forMap = new(this) { Owner = w, PastRemains = true };
        if (lidarRng != null) w.Lidar = new Lidar(p.Lidar, forMap, lidarRng) { CreatureHit = ThingSeen, Air = Air, Movables = HitRemains };
        if (w.Lidar is not null && p.Loadout.Arm is not null) w.Lidar.Shaded = new OwnBody(w, () => Time).InTheWay;
        if (tofRng != null) w.Tof = new TofSensor(p.Tof, forMap, tofRng) { CreatureHit = ThingSeen, Air = Air, Movables = HitRemains };
        if (cameraRng != null) w.Camera = Eye(new CameraSensor(p.Camera, p.Tof, new UnitSight(this) { Owner = w, Detailed = true }, cameraRng), w);
        if (laserRng != null) w.Laser = new LaserLine(p.Laser, sight, laserRng);
        if (p.Loadout.Instruments.Count > 0 || p.Loadout.Arm is not null)
            w.Instruments = new Robots.Payloads.Instruments(p.Loadout, sight, instrumentRng ?? new Rng(6151), p.Tof.Position);
        _walkers.Add(w);
        AddUnit(w);
        return w;
    }

    private void AddUnit(IRobot r)
    {
        _units.Add(r);
        _heard.Add(r.Noises);
    }

    /// <summary>Fits a radio to walker <paramref name="w"/> (see the hopper's overload).</summary>
    public RadioLink FitRadio(WalkerRobot w, LinkParams p, Rng rng, Numerics.Vec2 basePosition, double baseLoss = 0)
    {
        w.Radio = new RadioLink(p, Terrain, rng, basePosition) { BaseLoss = baseLoss };
        w.Radio.Number = _links.Count;
        _links.Add(w.Radio);
        if (w.Params.RetraceOnLinkLoss) w.Pilot = new Firmware.TrailPilot(w);
        return w.Radio;
    }

    /// <summary>Fits a radio to <paramref name="h"/> talking to a base station at <paramref name="basePosition"/>; dToF
    /// frames then go out as packets. <paramref name="rng"/> is the link's own random stream.</summary>
    public RadioLink FitRadio(Hopper h, LinkParams p, Rng rng, Numerics.Vec2 basePosition, double baseLoss = 0)
    {
        h.Radio = new RadioLink(p, Terrain, rng, basePosition) { BaseLoss = baseLoss };
        if (h.Params.RetraceOnLinkLoss) h.Recovery = new Firmware.LinkRecovery(h);
        h.Radio.Number = _links.Count;
        _links.Add(h.Radio);
        return h.Radio;
    }

    private Hazards.HazardField? _hazards;
    private double _hazardClock;
    private readonly List<Hazards.WorldEvent> _events = new();
    /// <summary>The level's traps and bad places (null: none).</summary>
    public Hazards.HazardField? Hazards => _hazards;
    private bool _mains = true;
    /// <summary>The current is on.</summary>
    public bool Mains { get => _mains; internal set { _mains = value; if (_hazards is { } h) h.Mains = value; } }
    /// <summary>What happened so far that makes a sound or a light (truth side), oldest first.</summary>
    public IReadOnlyList<Hazards.WorldEvent> Events => _events;
    internal void Report(Hazards.WorldEvent e) => _events.Add(e);

    private double Air(Vec3 o, Vec3 d, double t) => _hazards?.Scatter(o, d, t) ?? t;

    /// <summary>Puts the level's hazards to work. <paramref name="rng"/> is their own random stream.</summary>
    public void AddHazards(Levels.BunkerLevel level, Rng rng)
    {
        if (level.Hazards.Count + level.Planted.Count == 0) return;
        var all = new List<Levels.Hazard>(level.Hazards);
        all.AddRange(level.Planted);
        _hazards = new Hazards.HazardField(all, Terrain, rng);
        if (Terrain is not Levels.Terrain ground) return;
        var traps = new Dictionary<Levels.Hazard, Work.WorkPiece>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < all.Count; i++)
        {
            if (Work.TrapKinds.Of(ground, all[i]) is not { } w) continue;
            Levels.Hazard h = all[i];
            w.Key = $"trap-{i}";
            w.OnFinished = () => _hazards.Disarm(h);
            traps[h] = AddWork(w);
        }
        _hazards.Cut = (h, i) => traps.TryGetValue(h, out Work.WorkPiece? w) && i < w.Joints.Count && w.Joints[i].Done;
    }

    /// <summary>Something that sends (null: nothing does): every unit's radio hears how strong it is.</summary>
    public Vec3? Beacon { get; private set; }
    /// <summary>It is this much weaker than a unit's own radio [dB], walls take only this share away from it (it is a long
    /// wave), and nobody hears less than this [dBm].</summary>
    public const double BeaconLoss = 14, BeaconWalls = 0.4, BeaconFloor = -104;
    private Rng? _beaconRng;
    private double _beaconClock;
    private int _beaconCount;
    internal void AddBeacon(Vec3 at, Rng rng) => (Beacon, _beaconRng) = (at, rng);

    /// <summary>How strong it is at a place, without noise [dBm].</summary>
    public double BeaconAt(RadioLink link, Vec3 antenna) => link.Hop(antenna, Beacon!.Value + new Vec3(0, 0, 0.5), false) is var h ? h.Rssi + (1 - BeaconWalls) * h.Obstruction - BeaconLoss - link.ExtraLoss : 0;

    private void ListenForBeacon()
    {
        if (Beacon is null || Time - _beaconClock < 0.5) return;
        _beaconClock = Time;
        foreach (IRobot u in _units)
        {
            if (u.Radio is not { } link || u.Limp is not null || !u.Armed) continue;
            double level = BeaconAt(link, u.Position + new Vec3(0, 0, 0.08)) + 1.5 * _beaconRng!.NextGaussian();
            if (level < BeaconFloor) continue;
            (Vec3 at, Quat turned) = LeftBelow.Sim.Robots.Payloads.Instruments.Believed(u);
            link.Push(new Protocol.InstrumentPacket { Time = Time, Sequence = ++_beaconCount, EstimatedPosition = at, EstimatedAttitude = turned, AppliedCorrection = u.AppliedCorrection, Beacon = level });
        }
    }

    /// <summary>Something explodes at <paramref name="at"/> (<paramref name="size"/> 1 = a hand-sized mine): shoves and
    /// damages units with a clear line to it, kills creatures close by, is heard everywhere.</summary>
    /// <param name="harm">How much worse it is for units than a bare charge of that size (a mine's fragments).</param>
    /// <param name="kind">What it sounds like ("blast", "breach").</param>
    public void Blast(Vec3 at, double size, double harm = 1, string kind = "blast")
    {
        Report(new Hazards.WorldEvent(Time, kind, at));
        foreach (IRobot r in _units)
        {
            Vec3 d = r.Position + new Vec3(0, 0, 0.03) - at;
            double l = System.Math.Max(0.15, d.Length);
            if (l > 3 * size || Shielded(at, d, l)) continue;
            Vec3 dir = (d * (1 / l) + new Vec3(0, 0, 0.5)).Normalized();
            double dv = System.Math.Min(7, 1.3 * size / (l * l + 0.12));
            r.Kick(dir * dv, new Vec3(dir.Y * 2.5 * dv, -dir.X * 2.5 * dv, 0.5 * dv));
            // twice what a unit has is the most: plating does not save one that stood at a mine, only a big one's armour does
            double share = MathUtil.Clamp(harm * (1.15 - l / (1.35 * size)), 0, System.Math.Min(harm, 2));
            r.Hurt(share * (r is WalkerRobot armoured ? armoured.Params.Chassis.BlastShare : 1));
            r.Camera?.Rush();
        }
        foreach (Creatures.Thing th in _things)
        {
            Vec3 d = th.Position - at;
            double l = MathUtil.Hypot(d.X, d.Y);
            if (!th.Dead && l < 1.5 * size && !Shielded(at, new Vec3(d.X, d.Y, 0.3), l)) th.Hurt(320 * size * (1.25 - l / (1.5 * size)), Time);
            else { th.Hear(at, Time, 40); th.Light(at, 15, Time); }
        }
        Unrest?.Noise(at, 40, Time);
        Shine(new Glow(GlowKind.Blast, at, size, Time));
        Breach(at, size);
        Scatter(at, size);
        foreach (Robots.Payloads.Line l in _lines) if (l.Whole && l.Near(at, 0.5 * size) is >= 0 and var there) Snap(l, there, "blast");
    }

    private bool Shielded(Vec3 from, Vec3 d, double l) =>
        l > 0.3 && Terrain.RayAll(from + d * (0.12 / l), d * (1 / l), l - 0.25, null) is { } hit && hit.Material != Levels.Materials.Unknown;

    private readonly List<Creatures.Thing> _things = new();
    private double _thingClock;
    public IReadOnlyList<Creatures.Thing> Things => _things;

    /// <summary>Puts the Thing in a big room more than 9 m from the spawn (chosen with <paramref name="rng"/>, which
    /// it keeps). Reference: the things in <c>Sim</c>'s constructor.</summary>
    /// <param name="at">Put it here instead (tests, scripted scares).</param>
    /// <param name="p">How dangerous it is (difficulty); null = the tuned defaults.</param>
    public Creatures.Thing? AddThing(Levels.BunkerLevel level, Rng rng, Vec2? at = null, Creatures.ThingParams? p = null, Creatures.Pack? pack = null)
    {
        // a robot reset makes a new world on the same level: reuse the Thing prims already in the terrain
        int reuse = -1, seen = 0;
        Creatures.Breed breed = p?.Breed ?? Creatures.Breed.Stalker;
        int same = 0;
        foreach (Creatures.Thing t in _things) if (t.Breed == breed) same++;
        for (int i = 0; i < level.Terrain.Prims.Count && reuse < 0; i++)
            if (level.Terrain.Prims[i].Kind == breed.Solid && seen++ == same) reuse = i;
        if (at is Vec2 here)
        {
            var placed = new Creatures.Thing(level, here, rng, reuse, p, pack);
            return Wire(placed);
        }
        var far = new List<Levels.Room>();
        foreach (Levels.Room rm in level.Rooms)
            if (rm.Big && MathUtil.Hypot(rm.Center.X - level.Spawn.X, rm.Center.Y - level.Spawn.Y) > 9) far.Add(rm);
        // more than one Thing: prefer rooms nobody lives in yet (a small bunker may have no far room at all)
        if (_things.Count > 0)
        {
            var empty = far.FindAll(rm => !_things.Exists(t => MathUtil.Hypot(t.Position.X - rm.Center.X, t.Position.Y - rm.Center.Y) < 1));
            if (empty.Count > 0) far = empty;
        }
        if (far.Count == 0) return null;
        Levels.Room room = far[(int)System.Math.Floor(rng.NextDouble() * far.Count)];
        return Wire(new Creatures.Thing(level, level.NearestOpen(room.Center), rng, reuse, p));
    }

    private Creatures.Thing Wire(Creatures.Thing th)
    {
        _things.Add(th);
        th.Veil = (a, b) => _hazards is { } hz && hz.Smoke(a, b) > LeftBelow.Sim.Hazards.HazardField.Blind;
        th.Did = (kind, at) =>
        {
            Report(new Hazards.WorldEvent(Time, kind, at));
            if (kind != "sentry_shot") return;
            Shine(new Glow(GlowKind.Muzzle, at, 0.05, Time));
            Noise(at, SentryHeard, 0.25);
        };
        return th;
    }

    /// <summary>A sentry's shots carry this far [m].</summary>
    private const double SentryHeard = 10;

    /// <summary>A whole pack (or a single creature) of a breed, somewhere far from the way in.</summary>
    public void AddPack(Levels.BunkerLevel level, Rng rng, Creatures.ThingParams p, Vec2? at = null)
    {
        if (p.Breed.Mind == Creatures.Mind.Stalk) { AddThing(level, rng, at, p); return; }
        if (p.Breed.Mind == Creatures.Mind.Guard && at is null && (at = Post(level, rng)) is null) return;
        if (at is null)
        {
            // anywhere open and not near the way in; spiders in the passages
            int n = level.OpenN;
            double g = level.OpenCell, o = level.Terrain.Origin, worth = double.MinValue;
            for (int k = 0; k < 400; k++)
            {
                int i = (int)(rng.NextDouble() * n), j = (int)(rng.NextDouble() * n);
                if (!level.Open[j * n + i]) continue;
                var c = new Vec2(o + (i + 0.5) * g, o + (j + 0.5) * g);
                double far = MathUtil.Hypot(c.X - level.Spawn.X, c.Y - level.Spawn.Y);
                if (far < 6) continue;
                int open = 0;
                for (int b = -3; b <= 3; b++)
                    for (int a = -3; a <= 3; a++) if (i + a >= 0 && j + b >= 0 && i + a < n && j + b < n && level.Open[(j + b) * n + i + a]) open++;
                double w = (p.Breed.Mind == Creatures.Mind.Ambush ? -open : open) + 12 * rng.NextDouble();
                if (w > worth) { worth = w; at = c; }
            }
            if (at is null) return;
        }
        var pack = new Creatures.Pack();
        int many = p.Breed.Fewest + (int)(rng.NextDouble() * (p.Breed.Pack - p.Breed.Fewest + 1));
        for (int i = 0; i < many; i++)
        {
            double a = 2.4 * i, r = many == 1 ? 0 : 0.12 * System.Math.Sqrt(i);
            AddThing(level, new Rng(unchecked((int)(rng.NextDouble() * int.MaxValue))), new Vec2(at.Value.X + r * System.Math.Cos(a), at.Value.Y + r * System.Math.Sin(a)), p, pack);
        }
    }

    /// <summary>Where a sentry is bolted down: far from the way in and out of sight of it, off the ways, much in view.</summary>
    private Vec2? Post(Levels.BunkerLevel level, Rng rng)
    {
        int n = level.OpenN;
        double g = level.OpenCell, o = level.Terrain.Origin, worth = double.MinValue;
        Vec2? best = null;
        var way = new Vec3(level.Spawn.X, level.Spawn.Y, 0.4);
        for (int k = 0; k < 500; k++)
        {
            int i = (int)(rng.NextDouble() * n), j = (int)(rng.NextDouble() * n);
            if (!level.Open[j * n + i] || level.Furnished(j * n + i)) continue;
            var c = new Vec2(o + (i + 0.5) * g, o + (j + 0.5) * g);
            if (MathUtil.Hypot(c.X - level.Spawn.X, c.Y - level.Spawn.Y) < 8 || level.Terrain.TopAt(c.X, c.Y) > 0.03) continue;
            if (level.Lift is { } l && MathUtil.Hypot(c.X - l.X, c.Y - l.Y) < 2.5) continue;
            if (_things.Exists(t => t.Breed.Mind == Creatures.Mind.Guard && MathUtil.Hypot(t.Position.X - c.X, t.Position.Y - c.Y) < 6)) continue;
            // in a corner or against a wall: at most five of the eight cells around are open, and there is room beside it
            int open = 0;
            for (int b = -1; b <= 1; b++) for (int a = -1; a <= 1; a++) if ((a != 0 || b != 0) && i + a >= 0 && j + b >= 0 && i + a < n && j + b < n && level.Open[(j + b) * n + i + a]) open++;
            if (open is < 3 or > 5) continue;
            var eye = new Vec3(c.X, c.Y, 0.45);
            Vec3 to = way - eye;
            if (level.Terrain.RayAll(eye, to * (1 / to.Length), to.Length, null) is null) continue;
            double seen = 0;
            for (int s = 0; s < 24; s++)
                seen += System.Math.Min(6, level.Terrain.RayAll(eye, new Vec3(System.Math.Cos(s * System.Math.Tau / 24), System.Math.Sin(s * System.Math.Tau / 24), 0), 6, null)?.T ?? 6);
            double w = seen + 12 * rng.NextDouble();
            if (w > worth) { worth = w; best = c; }
        }
        return best;
    }

    /// <summary>The unit a creature is after: the one it stalks already, else the nearest that still runs.</summary>
    private IRobot PreyOf(Creatures.Thing th)
    {
        if (_units.Count == 1) return _units[0];
        if (th.State is Creatures.ThingState.Stalk or Creatures.ThingState.Attack && th.Prey is { Armed: true } same && _units.Contains(same)) return same;
        if (th.State == Creatures.ThingState.Challenge && th.Prey is { Armed: true } asked && _units.Contains(asked)) return asked;
        IRobot best = _units[0];
        double bd = double.MaxValue;
        foreach (IRobot r in _units)
        {
            double d = (th.Breed.Mind == Creatures.Mind.Guard && !th.Sees(r.Position) ? 100 : 0) + MathUtil.Hypot(r.Position.X - th.Position.X, r.Position.Y - th.Position.Y) + (r.Armed ? 0 : 1000);
            if (d >= bd) continue;
            bd = d;
            best = r;
        }
        return best;
    }

    /// <summary>The unit leaves this floor (its body stays as it is until it comes back).</summary>
    internal void Leave(IRobot r)
    {
        int i = _units.IndexOf(r);
        if (i < 0) return;
        CutLoose(r);
        (r.Battery.Fed, r.Battery.Charging) = (false, false);
        _units.RemoveAt(i);
        _heard.RemoveAt(i);
        if (r is Hopper h) _robots.Remove(h);
        if (r is WalkerRobot w) _walkers.Remove(w);
    }

    /// <summary>A unit that left comes back to where it stood.</summary>
    internal void Return(IRobot r)
    {
        if (_units.Contains(r)) return;
        AddUnit(r);
        // (it was off meanwhile, not out of range)
        if (r is Hopper h) { _robots.Add(h); if (h.Recovery is not null) h.Recovery = new Firmware.LinkRecovery(h); }
        if (r is WalkerRobot w) { _walkers.Add(w); w.Pilot?.Rejoin(); }
    }

    /// <summary>A sensor return hit the Thing's material at <paramref name="p"/>.</summary>
    private void ThingSeen(Vec3 p)
    {
        foreach (Creatures.Thing th in _things) th.Seen(p, Time);
    }

    /// <summary>The strobe goes off (the operator's command must already have arrived): false while it recharges.
    /// A flash dazzles the Thing in range and line of sight, and the camera takes a still at once.</summary>
    public bool FireStrobe(IRobot h)
    {
        if (Time < h.StrobeReadyAt || h.Fallen || h.StrobeRange <= 0) return false;
        h.StrobeReadyAt = Time + h.StrobeRecharge;
        h.StrobeFlashes++;
        Vec3 from = h.Position + new Vec3(0, 0, 0.05);
        foreach (Creatures.Thing th in _things)
            if (!th.Flash(from, h.StrobeRange, Time)) th.Light(from, 15, Time); // out of reach, the flash still shows
        h.Camera?.Rush();
        Report(new Hazards.WorldEvent(Time, "strobe", from));
        _hazards?.Ignite(from, this);
        return true;
    }

    /// <summary>The walker's shotgun goes off (the operator's command must already have arrived). Each pellet flies along
    /// its line from the muzzle; one that hits a Thing within range wounds it, the more the nearer. The bang carries far, the flash lights
    /// the room (and the camera takes a still), the recoil shoves the walker back. Null when there is no shell.</summary>
    /// <returns>True if a Thing went down (truth: the operator only sees what the sensors bring back).</returns>
    public bool? FireShotgun(WalkerRobot w)
    {
        if (w.Gun is not { } gun || !w.Awake || !gun.Spend(Time)) return null;
        ShotgunParams p = gun.Params;
        Mat3 r = Mat3.FromQuat(w.Attitude);
        Mat3 aim = r * Gimbal.Turn(w.Tilt);
        Vec3 end = Gimbal.Muzzle(p.Muzzle, w.Tilt), muzzle = w.Position + r * end;
        Vec3 axis = aim * Vec3.UnitX;
        bool killed = false;
        foreach (Vec3 db in gun.PelletDirections())
        {
            Vec3 d = aim * db;
            RayHit? first = Terrain.RayAll(muzzle, d, p.Range, null);
            Riddle(muzzle, d, first?.T ?? p.Range);
            if (first is not { } hit || hit.Material != Levels.Materials.Unknown) continue;
            Vec3 at = muzzle + d * hit.T;
            foreach (Creatures.Thing th in _things)
                if (!th.Dead && MathUtil.Hypot(th.Position.X - at.X, th.Position.Y - at.Y) < th.Girth + 0.1 && Math.Abs(th.Position.Z - at.Z) < th.Tall / 2 + 0.3)
                {
                    th.Hurt(p.Harm * (1 - 0.5 * hit.T / p.Range), Time);
                    killed |= th.Dead;
                }
        }
        foreach (Creatures.Thing th in _things)
        {
            th.Hear(muzzle, Time, p.HeardRange); // (and the unrest below)
            th.Light(muzzle, 15, Time);
        }
        double m = w.Params.Chassis.BodyMass;
        Vec3 size = w.Params.Chassis.BodySize;
        double iy = m / 12 * (size.X * size.X + size.Z * size.Z);
        // the tube sits above the centre of mass: the kick also pitches the nose up (less, the higher it aims)
        w.Kick(axis * (-p.Recoil / m), r * new Vec3(0, -p.Recoil * (end.Z * Math.Cos(w.Tilt) - end.X * Math.Sin(w.Tilt)) / iy, 0));
        w.Camera?.Rush();
        Unrest?.Noise(muzzle, p.HeardRange, Time);
        Report(new Hazards.WorldEvent(Time, "shot", muzzle));
        Shine(new Glow(GlowKind.Muzzle, muzzle + axis * 0.22, 0.07, Time));
        _hazards?.Ignite(muzzle, this);
        return killed;
    }

    /// <summary>Downlink period of the base station's correction [s]. Reference: <c>smUplinkPeriod</c>.</summary>
    public const double CorrectionPeriod = 0.5;

    public void Step()
    {
        bool tick = Steps % FirmwareDivider == 0;
        var clock = new StepClock(Time, tick, tick, FirmwareDt, FirmwareDt);
        foreach (Hopper h in _robots) h.Step(Dt, h.Input, clock);
        if (tick) { foreach (WalkerRobot w in _walkers) { Creep(w); w.Step(Time); } StepHands(); }
        if (tick) StepLimp();
        if (tick) StepRemains();
        if (tick) { StepWorks(); StepDust(); }
        Time += Dt;
        Steps++;
        if (Time - _payloadClock >= 0.05)
        {
            StepPayloads(Time - _payloadClock);
            _payloadClock = Time;
        }
        if (_hazards is { } hz && Time - _hazardClock >= LeftBelow.Sim.Hazards.HazardField.Period)
        {
            _hazardClock = Time;
            hz.Step(Time, this);
        }
        if (tick) StepFalls();
        if (tick) StepFigures();
        if (_things.Count > 0 && _units.Count > 0 && Time - _thingClock >= 0.05)
        {
            _thingClock = Time;
            for (int i = 0; i < _units.Count; i++)
            {
                if (_units[i].Noises == _heard[i]) continue;
                _heard[i] = _units[i].Noises;
                Noise(_units[i].Position, Creatures.Thing.HearRange, 0.12);
            }
            StepUnrest();
            StepHaunt();
            foreach (Creatures.Thing th in _things) { th.Update(0.05, Time, PreyOf(th)); th.Track(0.05); }
        }
        if (tick) ListenForBeacon();
        foreach (Hopper h in _robots)
        {
            if (h.Limp is null && h.Tof is { } tof && Time - h.TofLastTime >= tof.Period)
            {
                h.TofLastTime = Time;
                var est = h.Firmware.Estimator;
                TofFrame f = tof.Capture(Time, new TofPose(h.Position, h.Attitude, h.Velocity, h.AngularVelocity),
                    est.Position, est.Attitude, est.Gyro.Length, h.Tilt);
                TofFrameReady?.Invoke(h, f);
                h.Radio?.Push(f.ToPacket(h.ResetCount, h.AppliedCorrection, est.StanceFoot));
            }
            if (tick && (h.Limp is null or { Watches: true }) && h.Instruments?.Tick(Time, h, this) is { } readings) h.Radio?.Push(readings);
            if (tick && (h.Limp is null or { Watches: true }) && h.Camera is { } cam) ScheduleCamera(h, cam);
            while (h.CameraOut.Count > 0 && Time >= h.CameraOut[0].Ready)
            {
                h.Radio?.Push(h.CameraOut[0].Packet);
                h.CameraOut.RemoveAt(0);
            }
            if (tick && h.Limp is null && h.Radio is { } eyes) LookForMarks(eyes, h.Position, h.Attitude, h.Firmware.Estimator.Position, h.Firmware.Estimator.Attitude, h.AppliedCorrection);
            if (h.Radio is { } radio)
            {
                if (Time - h.ChannelLastTime >= 0.05)
                {
                    h.ChannelLastTime = Time;
                    radio.UpdateChannel(Time, h.Position);
                }
                if (tick) { Beat(h); radio.Process(Time); }
            }
            if (tick && h.Limp is null && h.Recovery is { } rec && h.Radio is { } rl) rec.Tick(Time, rl.Down ? Time : rl.LastAckTime, rl.Rssi);
            h.Assist.Tick(Time);
            if (tick && h.Laser is { Busy: true } laser && laser.Tick(Time, h, h.Input) is { } lp)
            {
                Queue(h, Time + laser.Stats.Processing + lp.Readout, lp);
                foreach (Creatures.Thing th in _things) th.Light(h.Position, 8, Time);
            }
            if (h.Radio is { CorrectionSource: { } source } link && Time - h.CorrectionLastTime >= CorrectionPeriod)
            {
                // the base station's current correction, as state (idempotent: a lost packet just waits for the next)
                h.CorrectionLastTime = Time;
                MapCorrection m = source(), a = h.AppliedCorrection ?? MapCorrection.Zero;
                bool changed = (m.Translation - a.Translation).Length > 0.01 || System.Math.Abs(m.Theta - a.Theta) > 0.2 * MathUtil.Deg;
                if (changed && link.SendCorrection()) h.ReceiveCorrection(m);
            }
        }
        foreach (WalkerRobot w in _walkers) SenseWalker(w, tick);
    }

    /// <summary>The walker's dToF frames, camera stills, line laser, radio and the base station's correction (as for a
    /// hopper, without the assist; its autonomy is the pilot).</summary>
    private void SenseWalker(WalkerRobot w, bool tick)
    {
        WalkerEstimator est = w.Estimator;
        bool awake = w.Limp is not { Asleep: true };
        if (awake && w.Tof is { } tof && Time - w.TofLastTime >= tof.Period)
        {
            w.TofLastTime = Time;
            TofFrame f = tof.Capture(Time, new TofPose(w.Position, w.Attitude, w.Velocity, w.AngularVelocity),
                est.Position, est.Attitude, est.Gyro.Length, w.Tilt);
            w.Ground.Add(f, est.Position.Z);
            w.Radio?.Push(f.ToPacket(w.ResetCount, w.AppliedCorrection, null, System.Linq.Enumerable.ToArray(w.EncoderFeet), w.StanceMask, est.Wander));
        }
        if (tick && w.Lidar is { } lidar && w.Armed && w.Limp is null && lidar.Tick(Time, w.Position, w.Attitude))
        {
            var (age, head, fast, range) = lidar.TakeWindow(Time);
            var scan = new LidarPacket
            {
                Time = Time, Sequence = lidar.Packets, Age = age, Head = head, Fast = fast, Range = range,
                MountPosition = lidar.Params.Position, Tilt = lidar.Params.Tilt, EstimatedPosition = est.Position,
                EstimatedAttitude = est.Attitude, EstimatedVelocity = est.Velocity, Gyro = est.Gyro, ResetCount = w.ResetCount,
                AppliedCorrection = w.AppliedCorrection, Wander = est.Wander,
            };
            scan.Movables = lidar.MovablesOf(scan);
            w.Ground.Add(scan, est.Position.Z);
            w.Radio?.Push(scan);
        }
        if (tick && awake && w.Instruments?.Tick(Time, w, this) is { } readings) w.Radio?.Push(readings);
        if (tick && awake && w.Radio is { } eyes) LookForMarks(eyes, w.Position, w.Attitude, w.Estimator.Position, w.Estimator.Attitude, w.AppliedCorrection);
        if (tick && awake && w.Camera is { } cam && (w.Hand is null || cam.Shooting)) ScheduleCamera(w, cam); // (the arm sends its own picture)
        while (w.CameraOut.Count > 0 && Time >= w.CameraOut[0].Ready)
        {
            w.Radio?.Push(w.CameraOut[0].Packet);
            w.CameraOut.RemoveAt(0);
        }
        if (w.Radio is { } radio)
        {
            if (Time - w.ChannelLastTime >= 0.05)
            {
                w.ChannelLastTime = Time;
                radio.UpdateChannel(Time, w.Position);
            }
            if (tick) { Beat(w); radio.Process(Time); }
            if (tick && w.Limp is null && w.Laser is not { Busy: true }) w.Pilot?.Tick(Time, radio.Down ? Time : radio.LastAckTime, radio.Rssi);
            // (its network is starting again: it knows, and waits where it is)
            if (radio.Down && w.Pilot is not { Steering: true }) (w.Input.Velocity, w.Input.TurnRate) = (default, 0);
        }
        if (tick && w.Laser is { Busy: true } laser && laser.Tick(Time, w) is { } line)
        {
            Queue(w.CameraOut, Time + laser.Stats.Processing + line.Readout, line);
            foreach (Creatures.Thing th in _things) th.Light(w.Position, 8, Time);
        }
        if (w.Radio is { CorrectionSource: { } source } link && Time - w.CorrectionLastTime >= CorrectionPeriod)
        {
            w.CorrectionLastTime = Time;
            MapCorrection m = source(), a = w.AppliedCorrection ?? MapCorrection.Zero;
            bool changed = (m.Translation - a.Translation).Length > 0.01 || System.Math.Abs(m.Theta - a.Theta) > 0.2 * MathUtil.Deg;
            if (changed && link.SendCorrection()) w.ReceiveCorrection(m);
        }
    }

    /// <summary>The walker's stills: one per period whenever the expected blur allows (it walks smoothly; no apex).</summary>
    private void ScheduleCamera(WalkerRobot w, CameraSensor cam)
    {
        if (cam.Shooting)
        {
            if (cam.Continue(Time) is { } done) w.StillDone?.Invoke(done);
            return;
        }
        CameraParams p = cam.Params;
        WalkerEstimator est = w.Estimator;
        if (Film(w, cam)) return;
        bool due = Time >= cam.BusyUntil && Time - cam.LastTime >= p.Period && w.Laser is not { Busy: true };
        if (!due || w.Tof?.Last is null || (w.Fallen && w.Limp is not { Watches: true } && !cam.Urgent)) return;
        if (cam.ExpectedBlur(est.Gyro.Length) >= p.MaxBlur && !cam.Urgent) return;
        double taken = Time;
        cam.Begin(taken, new TofPose(w.Position, w.Attitude, w.Velocity, w.AngularVelocity), false, w.HeightAboveFeet ?? w.Params.Chassis.RideHeight);
        if (cam.Lit(taken)) foreach (Creatures.Thing th in _things) th.Light(w.Position, LedParams.Of(cam.Params).SeenRange, Time);
        // where the unit believed to be at that moment; the picture itself follows
        var (at, attitude, gyro, resets, correction) = (est.Position, est.Attitude, est.Gyro, w.ResetCount, w.AppliedCorrection);
        w.StillDone = s => Queue(w.CameraOut, taken + s.Timing.Total, new CameraPacket
        {
            Time = taken, Sequence = cam.Captures, ThumbWidth = CameraStill.ThumbWidth, ThumbHeight = CameraStill.ThumbHeight,
            Thumb = s.Thumb, TilesX = s.TilesX, TilesY = s.TilesY, Labels = s.Labels, Confidence = s.Confidence, Gain = s.Gain,
            Led = s.Led, BlurPx = s.BlurPx, HorizontalFov = p.HorizontalFov, Readout = p.Readout, AtApex = false,
            MountPosition = w.Params.Tof.Position, Depression = w.Params.Tof.Depression - p.Tilt, EstimatedPosition = at,
            EstimatedAttitude = attitude, Gyro = gyro, ResetCount = resets, AppliedCorrection = correction, Detections = s.Detections,
        });
    }

    /// <summary>A walker on the move sends a moving picture: small ones, up to <see cref="CameraParams.Live"/> a second, each only when the
    /// last is through and the channel has room, so a weak link shows fewer of them and not late ones. Once it stands, a sharp
    /// still comes at once.</summary>
    /// <returns>Whether it does now (then there are no stills but the urgent ones).</returns>
    private bool Film(WalkerRobot w, CameraSensor cam)
    {
        CameraParams p = cam.Params;
        WalkerEstimator est = w.Estimator;
        if (w.Input.Velocity.Length > 0.02 || Math.Abs(w.Input.TurnRate) > 0.05 || w.Fallen && est.Gyro.Length > 0.5) w.MovedAt = Time;
        bool films = w.Watched && p.Live > 0 && w.Hand is null && w.Limp is null && w.Tof?.Last is not null && w.Radio is { Down: false } && Time - w.MovedAt < StillAfter;
        if (w.Films && !films) cam.Rush();
        w.Films = films;
        if (!films || cam.Urgent) return false;
        if (Time < cam.BusyUntil || Time - cam.LastTime < 1 / p.Live - 1e-6 || w.Laser is { Busy: true } || w.CameraOut.Count > 0) return true;
        if (w.Radio!.Carries<CameraPacket>() || !w.Radio.Wired && w.Radio.Load > FilmLoad) return true;
        double taken = Time;
        cam.Begin(taken, new TofPose(w.Position, w.Attitude, w.Velocity, w.AngularVelocity), false, w.HeightAboveFeet ?? w.Params.Chassis.RideHeight, p with { Resolution = CameraResolution.Live });
        // (what hunts by light sees the unit as often as it did by its stills)
        if (cam.Lit(taken) && taken - w.LitAt >= p.Period)
        {
            w.LitAt = taken;
            foreach (Creatures.Thing th in _things) th.Light(w.Position, LedParams.Of(p).SeenRange, Time);
        }
        var (at, attitude, gyro, resets, correction, feet, stance) = (est.Position, est.Attitude, est.Gyro, w.ResetCount, w.AppliedCorrection, System.Linq.Enumerable.ToArray(w.EncoderFeet), w.StanceMask);
        w.StillDone = s => Queue(w.CameraOut, taken + s.Timing.Total, new CameraPacket
        {
            Live = true, Time = taken, Sequence = Math.Max(1, cam.Captures), ThumbWidth = CameraStill.ThumbWidth, ThumbHeight = CameraStill.ThumbHeight, Thumb = s.Thumb,
            TilesX = 0, TilesY = 0, Labels = [], Confidence = [], Gain = s.Gain, Led = s.Led, BlurPx = s.BlurPx, HorizontalFov = p.HorizontalFov, Readout = p.Readout, AtApex = false,
            MountPosition = w.Params.Tof.Position, Depression = w.Params.Tof.Depression - p.Tilt, EstimatedPosition = at, EstimatedAttitude = attitude, Gyro = gyro,
            ResetCount = resets, AppliedCorrection = correction, Detections = s.Detections, Feet = feet, FeetStance = stance,
        });
        return true;
    }

    /// <summary>So long after it stopped the unit takes stills again [s].</summary>
    private const double StillAfter = 0.4;
    /// <summary>The moving picture leaves this share of the channel alone.</summary>
    private const double FilmLoad = 0.88;

    /// <summary>The ESP32 times its stills itself (checked every firmware tick): one per period, at the top of a hop
    /// (nearly still for a moment and ~1 m up, looking down) or standing, never while it would blur. While a still is
    /// due during hopping, the firmware pauses the scan spin around the apex. Reference: <c>Sim.step</c>, photos.</summary>
    private void ScheduleCamera(Hopper h, CameraSensor cam)
    {
        CameraParams p = cam.Params;
        var est = h.Firmware.Estimator;
        bool due = Time >= cam.BusyUntil && Time - cam.LastTime >= p.Period && h.Laser is not { Busy: true };
        bool hopping = h.Firmware.Chaining || h.Input.Scan || h.Input.Jump || h.Input.SpinContinuous;
        h.Input.CameraDue = due && hopping && p.SpinPause && p.When != CameraWhen.Stance;
        if (cam.Shooting)
        {
            if (cam.Continue(Time) is not { } done) return;
            CameraStillTaken?.Invoke(h, done);
            h.StillDone?.Invoke(done);
            return;
        }
        if (!due || h.Tof?.Last is null) return;
        double blur = cam.ExpectedBlur(est.Gyro.Length);
        bool apex = p.When != CameraWhen.Stance && h.Phase == Firmware.HopPhase.Flight && System.Math.Abs(est.Velocity.Z) < 0.3
            && MathUtil.Hypot(est.Velocity.X, est.Velocity.Y) < 0.8;
        bool stand = h.Limp is { Watches: true } || (p.When == CameraWhen.Stance || (p.When == CameraWhen.Both && !hopping)) && h.Contact && h.Phase == Firmware.HopPhase.Locked;
        if ((!(apex || stand) || blur >= p.MaxBlur) && !cam.Urgent) return;
        double taken = Time;
        cam.Begin(taken, new TofPose(h.Position, h.Attitude, h.Velocity, h.AngularVelocity), h.Phase == Firmware.HopPhase.Flight, h.Position.Z - est.LastFootZ);
        if (cam.Lit(taken)) foreach (Creatures.Thing th in _things) th.Light(h.Position, LedParams.Of(cam.Params).SeenRange, Time);
        // where the unit believed to be at that moment; the picture itself follows
        var (at, attitude, gyro, resets, correction) = (est.Position, est.Attitude, est.Gyro, h.ResetCount, h.AppliedCorrection);
        h.StillDone = s => Queue(h.CameraOut, taken + s.Timing.Total, new CameraPacket
        {
            Time = taken, Sequence = cam.Captures, ThumbWidth = CameraStill.ThumbWidth, ThumbHeight = CameraStill.ThumbHeight,
            Thumb = s.Thumb, TilesX = s.TilesX, TilesY = s.TilesY, Labels = s.Labels, Confidence = s.Confidence, Gain = s.Gain,
            Led = s.Led, BlurPx = s.BlurPx, HorizontalFov = p.HorizontalFov, Readout = p.Readout, AtApex = s.AtApex,
            MountPosition = h.Params.Tof.Position, Depression = h.Params.Tof.Depression - p.Tilt, EstimatedPosition = at,
            EstimatedAttitude = attitude, Gyro = gyro, ResetCount = resets, AppliedCorrection = correction, Detections = s.Detections,
        });
    }

    /// <summary>A camera or laser packet leaves the ESP32 at <paramref name="ready"/> (kept in time order).</summary>
    private static void Queue(Hopper h, double ready, Packet packet) => Queue(h.CameraOut, ready, packet);

    private static void Queue(List<(double Ready, Packet Packet)> outbox, double ready, Packet packet)
    {
        int i = outbox.Count;
        while (i > 0 && outbox[i - 1].Ready > ready) i--;
        outbox.Insert(i, (ready, packet));
    }

    /// <summary>The operator starts a laser sweep (the command must already have arrived): the go-to assist stops.
    /// Returns its expected duration [s], or null without a laser or while it sweeps.</summary>
    public double? StartLaser(Hopper h)
    {
        if (h.Laser is not { Busy: false } laser || h.Fallen) return null;
        h.Assist.Cancel();
        return laser.Start(Time, h.Firmware.Estimator.Attitude);
    }

    /// <summary>The same on any other unit; a drone has to be in the air. What it was doing by itself is over.</summary>
    public double? StartLaser(WalkerRobot w)
    {
        if (w.Laser is not { Busy: false } laser || !LaserLine.Ready(w)) return null;
        w.Pilot?.Release();
        return laser.Start(Time, w.Estimator.Attitude);
    }

    /// <summary>Runs whole ticks for (about) <paramref name="seconds"/> of simulated time.</summary>
    public void Run(double seconds)
    {
        long n = (long)Numerics.MathUtil.JsRound(seconds / Dt);
        for (long i = 0; i < n; i++) Step();
    }
}
