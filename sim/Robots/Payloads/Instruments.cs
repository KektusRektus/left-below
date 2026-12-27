using System;
using System.Collections.Generic;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Robots.Payloads;

/// <summary>
/// The small instruments of one unit. Each measures at its own pace from the true world with its own faults; what is
/// due goes out together in one packet. Own random stream.
/// </summary>
public sealed class Instruments
{
    public const int ThermalWidth = 16, ThermalHeight = 12;
    /// <summary>The bunker's air [°C]. What lives there is colder than its walls.</summary>
    public const double Ambient = 9.0, CreatureTemperature = 3.5;
    private const double WideCone = 13 * MathUtil.Deg, NarrowCone = 6 * MathUtil.Deg;

    private readonly Loadout _load;
    private readonly ITerrain _terrain;
    private readonly Rng _rng;
    private readonly Vec3 _nose;
    private readonly double[] _due;
    private readonly InstrumentSetting[] _set;
    private double _gas, _lookDue = 0.3;
    private int _sequence, _eventsHeard;

    /// <param name="nose">Where they look out from, in the body frame.</param>
    public Instruments(Loadout load, ITerrain terrain, Rng rng, Vec3 nose)
    {
        _load = load;
        _terrain = terrain;
        _rng = rng;
        _nose = nose;
        _set = new InstrumentSetting[load.Instruments.Count];
        Array.Fill(_set, new InstrumentSetting());
        _due = new double[load.Instruments.Count];
        for (int i = 0; i < _due.Length; i++) _due[i] = 0.05 * i; // not all at once
    }

    public Loadout Loadout => _load;
    public double Power
    {
        get
        {
            double p = 0;
            for (int i = 0; i < _set.Length; i++) p += InstrumentParams.Of(_load.Instruments[i]).Power * _set[i].Power;
            return p;
        }
    }

    /// <summary>It has microphones and they are on: the only way any sound gets to the operator.</summary>
    public bool Hears => Setting(InstrumentKind.Microphone) is { On: true };

    /// <summary>The setting of the first instrument of this kind; null when none is fitted.</summary>
    public InstrumentSetting? Setting(InstrumentKind k)
    {
        for (int i = 0; i < _set.Length; i++) if (_load.Instruments[i] == k) return _set[i];
        return null;
    }

    internal void Set(InstrumentKind k, InstrumentSetting s)
    {
        for (int i = 0; i < _set.Length; i++)
        {
            if (_load.Instruments[i] != k || _set[i] == s) continue;
            _set[i] = s;
            _due[i] = 0; // a reading with the new setting at once
        }
    }

    /// <summary>Where a unit believes it is.</summary>
    internal static (Vec3 Position, Quat Attitude) Believed(IRobot w) => w is WalkerRobot walker ? (walker.Estimator.Position, walker.Estimator.Attitude) : w is Hopper h ? (h.Firmware.Estimator.Position, h.Firmware.Estimator.Attitude) : (w.Position, w.Attitude);

    /// <summary>Takes the readings due at <paramref name="time"/>; null when none is.</summary>
    internal InstrumentPacket? Tick(double time, IRobot w, World world)
    {
        bool any = false;
        for (int i = 0; i < _due.Length; i++) any |= _set[i].On && time >= _due[i];
        bool look = _load.Arm is not null && time >= _lookDue;
        any |= look;
        if (!any || !w.Armed) return null;
        Mat3 r = Mat3.FromQuat(w.Attitude);
        Mat3 ahead = r * Gimbal.Turn(w.Tilt);
        Vec3 head = w.Position + r * _nose;
        double? sonar = null, finder = null, level = null, bearing = null, counts = null, temp = null, hum = null, pres = null, gas = null, mag = null;
        WallReading? wall = null;
        RadarTarget[]? radar = null;
        float[]? thermal = null;
        HazardField? hz = world.Hazards;
        for (int i = 0; i < _due.Length; i++)
        {
            if (!_set[i].On || time < _due[i]) continue;
            InstrumentParams p = InstrumentParams.Of(_load.Instruments[i]);
            bool other = _set[i].Alternative;
            double period = p.Period / Math.Max(0.1, _set[i].Rate);
            Vec3 eye = i < _load.Mounts.Count ? w.Position + r * _load.Mounts[i] : head;
            _due[i] += period;
            if (_due[i] < time) _due[i] = time + period;
            switch (p.Kind)
            {
                case InstrumentKind.Sonar: sonar = Sonar(eye, ahead, hz, other); break;
                case InstrumentKind.Rangefinder: finder = Finder(eye, ahead); break;
                case InstrumentKind.WallRadar: wall = world.ScanWall(eye, ahead * Vec3.UnitX, _rng); break;
                case InstrumentKind.Radar: radar = Radar(eye, w, world, other); break;
                case InstrumentKind.Microphone: (level, bearing) = Listen(time, eye, w, world, other); break;
                case InstrumentKind.Geiger:
                {
                    // 2.5 counts a second for 1 µSv/h; the tube is blind for 190 µs after each
                    double rate = 2.5 * (hz?.Radiation(eye) ?? 0.15);
                    double seen = Math.Max(0, rate * period + Math.Sqrt(rate * period) * _rng.NextGaussian()) / period;
                    counts = seen / (1 + seen * 190e-6);
                    break;
                }
                case InstrumentKind.Environment:
                {
                    // the gas cell takes seconds to follow
                    _gas += ((hz?.Gas(eye) ?? 0) - _gas) * (1 - Math.Exp(-period / 2.5));
                    gas = Math.Max(0, 100 * _gas + 0.6 * _rng.NextGaussian());
                    bool wet = _terrain.MaterialAt(eye.X, eye.Y) == Materials.Water;
                    temp = Ambient + 0.1 * _rng.NextGaussian() + Chill(eye, world.Things);
                    hum = MathUtil.Clamp(78 + (wet ? 12 : 0) + 0.5 * _rng.NextGaussian(), 0, 100);
                    pres = 1009.4 + 0.05 * _rng.NextGaussian() - 0.12 * eye.Z;
                    break;
                }
                case InstrumentKind.Magnetometer: mag = Math.Max(0, (hz?.Magnetic(eye) ?? 48) + 0.8 * _rng.NextGaussian()); break;
                case InstrumentKind.Thermal: thermal = Heat(eye, ahead, other); break;
            }
        }
        Find[]? finds = null;
        if (look)
        {
            _lookDue = time + 0.5;
            finds = w is WalkerRobot hand ? world.Look(hand).ToArray() : null;
        }
        (Vec3 Position, Quat Attitude) est = Believed(w);
        return new InstrumentPacket
        {
            Time = time, Sequence = ++_sequence, EstimatedPosition = est.Position, EstimatedAttitude = est.Attitude, AppliedCorrection = w.AppliedCorrection,
            Sonar = sonar, Rangefinder = finder, Wall = wall, Radar = radar, SoundLevel = level, SoundBearing = bearing, Counts = counts, Temperature = temp,
            Tilt = w.Tilt, Humidity = hum, Pressure = pres, Gas = gas, Magnetic = mag, Thermal = thermal, ThermalWidth = thermal is null ? 0 : thermal.Length > ThermalWidth * ThermalHeight ? 2 * ThermalWidth : ThermalWidth, Finds = finds,
        };
    }

    /// <summary>Nearest echo loud enough in the cone. A surface seen at a slant throws the sound away; a wire or a
    /// root is round, so it always answers, only faintly.</summary>
    private double Sonar(Vec3 eye, Mat3 r, HazardField? hz, bool narrow)
    {
        double cone = narrow ? NarrowCone : WideCone, reach = narrow ? 6.5 : 4, gain = narrow ? 2.4 : 1;
        double best = double.PositiveInfinity;
        for (int ring = 0; ring < 3; ring++)
        {
            int n = ring == 0 ? 1 : 6 * ring;
            double off = cone * ring / 2;
            for (int k = 0; k < n; k++)
            {
                double a = 2 * Math.PI * k / n;
                Vec3 d = r * new Vec3(Math.Cos(off), Math.Sin(off) * Math.Cos(a), Math.Sin(off) * Math.Sin(a));
                if (_terrain.RayAll(eye, d, reach, null) is not { } hit) continue;
                double facing = Math.Abs(Vec3.Dot(hit.Normal, d));
                double echo = facing * facing * facing * facing / (0.05 + hit.T * hit.T);
                if (hit.Material is Materials.Foliage or Materials.Unknown) echo *= 0.35; // soft
                if (echo * gain > 0.045 && hit.T < best) best = hit.T;
            }
        }
        if (hz is not null)
        {
            Vec3 fwd = r * Vec3.UnitX;
            foreach (Hazard h in hz.Hazards)
            {
                if ((h.At - eye).Length > reach) continue;
                if (h.Kind == HazardKind.Tripwire && !hz.Spent(h)) Thin(eye, fwd, h.At, h.To, narrow ? 1.8 : 1.2, cone, ref best);
                foreach (var (a, b) in h.Lines) Thin(eye, fwd, a, b, narrow ? 3.2 : 2.2, cone, ref best);
            }
        }
        return double.IsInfinity(best) || best < 0.03 ? best < 0.03 ? 0.03 : best : Math.Max(0.03, best + 0.004 * _rng.NextGaussian());
    }

    private static void Thin(Vec3 eye, Vec3 fwd, Vec3 a, Vec3 b, double reach, double cone, ref double best)
    {
        // the nearest point of the line that is inside the cone
        for (int i = 0; i <= 24; i++)
        {
            Vec3 d = a + (b - a) * (i / 24.0) - eye;
            double l = d.Length;
            if (l < reach && l < best && l > 0.02 && Vec3.Dot(d, fwd) > l * Math.Cos(cone)) best = l;
        }
    }

    private double Finder(Vec3 eye, Mat3 r)
    {
        if (_terrain.RayAll(eye, r * Vec3.UnitX, 40, null) is not { } hit) return double.PositiveInfinity;
        double reach = 40 * Math.Sqrt(Materials.All[hit.Material].Reflectance / 0.9);
        return hit.T > reach ? double.PositiveInfinity : hit.T + 0.02 * _rng.NextGaussian();
    }

    /// <summary>Radar at 60 GHz: things that move, also through up to a third of a metre of wall. Its own motion hides
    /// them in clutter; now and then it sees something that is not there.</summary>
    private RadarTarget[] Radar(Vec3 eye, IRobot w, World world, bool keen)
    {
        double far = keen ? 11 : 8;
        var found = new List<RadarTarget>();
        double yaw = w.Attitude.Yaw, own = MathUtil.Hypot(w.Velocity.X, w.Velocity.Y) + 0.3 * (w is WalkerRobot b0 ? b0.AngularVelocity : ((Hopper)w).AngularVelocity).Length;
        void Look(Vec3 at, Vec3 middle, bool moving, double girth)
        {
            Vec3 d = middle - eye;
            double range = MathUtil.Hypot(d.X, d.Y), az = Math.IEEERemainder(Math.Atan2(d.Y, d.X) - yaw, 2 * Math.PI);
            // (as wide up and down about where it is tilted)
            if (range > far || Math.Abs(az) > 60 * MathUtil.Deg || Math.Abs(Math.Atan2(d.Z, range) - w.Tilt) > 60 * MathUtil.Deg) return;
            double solid = SolidOn(eye, at);
            double chance = (moving ? 0.9 : 0.12) * Math.Min(1, girth / 0.15) * (1 - range / (1.25 * far)) * Math.Max(0, 1 - solid / 0.4) * Math.Exp(-own / 0.25);
            if (_rng.NextDouble() < chance)
                found.Add(new RadarTarget(range + 0.05 * _rng.NextGaussian(), az + 4 * MathUtil.Deg * _rng.NextGaussian(), moving ? 0.3 + 0.1 * _rng.NextGaussian() : 0));
        }
        foreach (Thing th in world.Things) if (!th.Dead) Look(th.Position, th.Position + new Vec3(0, 0, 0.2), th.Moving, th.Girth);
        foreach (IRobot o in world.Units) if (!ReferenceEquals(o, w)) Look(o.Position, o.Position, o.Velocity.Length > 0.05, o is WalkerRobot b ? b.Params.Chassis.BodySize.Y : 0.09);
        if (_rng.NextDouble() < (keen ? 0.02 : 0.002)) found.Add(new RadarTarget(1 + 6 * _rng.NextDouble(), (_rng.NextDouble() - 0.5) * 2, 0.2));
        return found.ToArray();
    }

    /// <summary>Metres of solid on the way (a creature itself does not count).</summary>
    private double SolidOn(Vec3 a, Vec3 b)
    {
        Vec3 d = b - a;
        int n = Math.Max(2, (int)(d.Length / 0.08)), s = 0;
        double end = 1 - (Thing.Radius + 0.05) / Math.Max(0.3, d.Length);
        for (int i = 1; i < n; i++)
        {
            double u = (double)i / n;
            if (u < end && _terrain.SolidAt(a + d * u)) s++;
        }
        return s * d.Length / n;
    }

    private (double Level, double? Bearing) Listen(double time, Vec3 eye, IRobot w, World world, bool keen)
    {
        // what the unit itself makes: loud in the air, hardly anything parked
        // (a hopper's winch and springs; in the air only its little props)
        double own = w is WalkerRobot u ? u.Airborne ? 74 : u.Drive.Resting ? 26 : 30 + 26 * Math.Min(1, u.Velocity.Length / Math.Max(0.05, u.Params.Chassis.TopSpeed)) * (0.5 + 0.5 * u.Drive.StepLoudness)
            : w.Airborne ? 50 : w is Hopper { Leg.WinchRate: > 0 } ? 54 : 27;
        double loud = own + 1.5 * _rng.NextGaussian();
        double best = 0;
        Vec3 from = default;
        void Hear(Vec3 at, double source)
        {
            double d = Math.Max(0.3, (at - eye).Length);
            double l = source - 20 * Math.Log10(d) - Math.Min(18, 45 * SolidOn(eye, at));
            if (l > best) { best = l; from = at; }
        }
        foreach (Thing th in world.Things)
            if (!th.Dead && (th.Moving || th.State != ThingState.Lurk)) Hear(th.Position, th.Breed.Mind == Mind.Swarm ? 44 : th.Moving ? th.State == ThingState.Attack ? 62 : 52 : 33);
        // the other units' drives; parked ones are silent
        foreach (IRobot o in world.Units)
            if (!ReferenceEquals(o, w) && o.Armed && (o.Airborne || o.Velocity.Length > 0.05))
                Hear(o.Position, o is WalkerRobot b ? b.Airborne ? 74 : 30 + 26 * Math.Min(1, b.Velocity.Length / Math.Max(0.05, b.Params.Chassis.TopSpeed)) * (0.5 + 0.5 * b.Drive.StepLoudness) : 60);
        for (; _eventsHeard < world.Events.Count; _eventsHeard++)
        {
            WorldEvent e = world.Events[_eventsHeard];
            if (time - e.Time > 0.5) continue;
            Hear(e.At, e.Kind switch { "blast" or "breach" => 120, "throw" => 45, "shot" => 110, "voice" => 58, "decoy" => 66, "siren" => 96, "tripwire" => 48, "creak" => 72, "launch" => 95, "flashbang" => 115, "chirp" => 105, "clank" => 66, "lift" => 78, "door" or "door_shut" => 64, "collapse" => 95, "beep" => 50, "saw" => 60 + 40 * e.Loud, "grind" => 55 + 30 * e.Loud, "screw" => 48, "bar_cut" => 96, "hammer" => 100, "jam" => 84, "concrete_cracks" => 92, "mesh_falls" => 90, "wall_falls" => 108, "locker_falls" => 98, "wall_gives" => 84, "clatter" => 66, "drawer" => 62, "door_power" => 64, "shock" => 78, "steam" => 76, "whip" => 86, "stray" => 108, _ => 30 });
        }
        if (best < own + (keen ? -4 : 3)) return (Math.Max(loud, best), null);
        double az = Math.Atan2(from.Y - eye.Y, from.X - eye.X) - w.Attitude.Yaw + (best < own + 3 ? 25 : 9) * MathUtil.Deg * _rng.NextGaussian();
        return (Math.Max(loud, best), Math.IEEERemainder(az, 2 * Math.PI));
    }

    private static double Chill(Vec3 eye, IReadOnlyList<Thing> things)
    {
        double c = 0;
        foreach (Thing th in things)
        {
            double d = (th.Position - eye).Length;
            if (!th.Dead && d < 3) c -= 1.5 * (1 - d / 3) * Math.Min(1, th.Girth / 0.2);
        }
        return c;
    }

    private float[] Heat(Vec3 eye, Mat3 r, bool fine)
    {
        int W = fine ? 2 * ThermalWidth : ThermalWidth, H = fine ? 2 * ThermalHeight : ThermalHeight;
        double noise = fine ? 0.5 : 0.25; // smaller pixels catch less
        var img = new float[W * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                double az = (0.5 - (x + 0.5) / W) * 60 * MathUtil.Deg, el = (0.5 - (y + 0.5) / H) * 45 * MathUtil.Deg;
                Vec3 d = r * new Vec3(Math.Cos(el) * Math.Cos(az), Math.Cos(el) * Math.Sin(az), Math.Sin(el));
                double t = Ambient;
                if (_terrain.RayAll(eye, d, 9, null) is { } hit)
                    t = hit.Material switch
                    {
                        Materials.Unknown => CreatureTemperature + 0.25 * hit.T, // fades into the air with distance
                        Materials.Machine => Ambient + Math.Max(1, 9 - 0.6 * hit.T), // motors and electronics
                        Materials.Water => Ambient - 1.2,
                        Materials.RustySteel or Materials.PaintedSteel => Ambient - 0.5,
                        _ => Ambient + 0.15 * (hit.Normal.Z < -0.5 ? 1 : 0),
                    };
                img[y * W + x] = (float)(t + noise * _rng.NextGaussian());
            }
        return img;
    }
}
