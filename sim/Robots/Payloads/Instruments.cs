using System;
using System.Collections.Generic;
using Saltopto.Sim.Creatures;
using Saltopto.Sim.Hazards;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Protocol;
using Saltopto.Sim.Robots.Walkers;

namespace Saltopto.Sim.Robots.Payloads;

/// <summary>
/// The small instruments of one unit. Each measures at its own pace from the true world with its own faults; what is
/// due goes out together in one packet. Own random stream.
/// </summary>
public sealed class Instruments
{
    public const int ThermalWidth = 16, ThermalHeight = 12;
    /// <summary>The bunker's air [°C]. What lives there is colder than its walls.</summary>
    public const double Ambient = 9.0, CreatureTemperature = 3.5;
    private const double SonarCone = 13 * MathUtil.Deg;

    private readonly Loadout _load;
    private readonly ITerrain _terrain;
    private readonly Rng _rng;
    private readonly Vec3 _nose;
    private readonly double[] _due;
    private double _gas, _lookDue = 0.3;
    private int _sequence, _eventsHeard;

    /// <param name="nose">Where they look out from, in the body frame.</param>
    public Instruments(Loadout load, ITerrain terrain, Rng rng, Vec3 nose)
    {
        _load = load;
        _terrain = terrain;
        _rng = rng;
        _nose = nose;
        _due = new double[load.Instruments.Count];
        for (int i = 0; i < _due.Length; i++) _due[i] = 0.05 * i; // not all at once
    }

    public Loadout Loadout => _load;
    public double Power
    {
        get
        {
            double p = 0;
            foreach (InstrumentKind k in _load.Instruments) p += InstrumentParams.Of(k).Power;
            return p;
        }
    }

    /// <summary>Takes the readings due at <paramref name="time"/>; null when none is.</summary>
    internal InstrumentPacket? Tick(double time, WalkerRobot w, World world)
    {
        bool any = false;
        foreach (double d in _due) any |= time >= d;
        bool look = _load.Arm is not null && time >= _lookDue;
        any |= look;
        if (!any || !w.Armed) return null;
        Mat3 r = Mat3.FromQuat(w.Attitude);
        Vec3 head = w.Position + r * _nose;
        double? sonar = null, finder = null, level = null, bearing = null, counts = null, temp = null, hum = null, pres = null, gas = null, mag = null;
        RadarTarget[]? radar = null;
        float[]? thermal = null;
        HazardField? hz = world.Hazards;
        for (int i = 0; i < _due.Length; i++)
        {
            if (time < _due[i]) continue;
            InstrumentParams p = InstrumentParams.Of(_load.Instruments[i]);
            Vec3 eye = i < _load.Mounts.Count ? w.Position + r * _load.Mounts[i] : head;
            _due[i] += p.Period;
            if (_due[i] < time) _due[i] = time + p.Period;
            switch (p.Kind)
            {
                case InstrumentKind.Sonar: sonar = Sonar(eye, r, hz); break;
                case InstrumentKind.Rangefinder: finder = Finder(eye, r); break;
                case InstrumentKind.Radar: radar = Radar(eye, w, world.Things); break;
                case InstrumentKind.Microphone: (level, bearing) = Listen(time, eye, w, world); break;
                case InstrumentKind.Geiger:
                {
                    // 2.5 counts a second for 1 µSv/h; the tube is blind for 190 µs after each
                    double rate = 2.5 * (hz?.Radiation(eye) ?? 0.15);
                    double seen = Math.Max(0, rate * p.Period + Math.Sqrt(rate * p.Period) * _rng.NextGaussian()) / p.Period;
                    counts = seen / (1 + seen * 190e-6);
                    break;
                }
                case InstrumentKind.Environment:
                {
                    // the gas cell takes seconds to follow
                    _gas += ((hz?.Gas(eye) ?? 0) - _gas) * (1 - Math.Exp(-p.Period / 2.5));
                    gas = Math.Max(0, 100 * _gas + 0.6 * _rng.NextGaussian());
                    bool wet = _terrain.MaterialAt(eye.X, eye.Y) == Materials.Water;
                    temp = Ambient + 0.1 * _rng.NextGaussian() + Chill(eye, world.Things);
                    hum = MathUtil.Clamp(78 + (wet ? 12 : 0) + 0.5 * _rng.NextGaussian(), 0, 100);
                    pres = 1009.4 + 0.05 * _rng.NextGaussian() - 0.12 * eye.Z;
                    break;
                }
                case InstrumentKind.Magnetometer: mag = Math.Max(0, (hz?.Magnetic(eye) ?? 48) + 0.8 * _rng.NextGaussian()); break;
                case InstrumentKind.Thermal: thermal = Heat(eye, r); break;
            }
        }
        Find[]? finds = null;
        if (look)
        {
            _lookDue = time + 0.5;
            finds = world.Look(w).ToArray();
        }
        var est = w.Estimator;
        return new InstrumentPacket
        {
            Time = time, Sequence = ++_sequence, EstimatedPosition = est.Position, EstimatedAttitude = est.Attitude, AppliedCorrection = w.AppliedCorrection,
            Sonar = sonar, Rangefinder = finder, Radar = radar, SoundLevel = level, SoundBearing = bearing, Counts = counts, Temperature = temp,
            Humidity = hum, Pressure = pres, Gas = gas, Magnetic = mag, Thermal = thermal, ThermalWidth = thermal is null ? 0 : ThermalWidth, Finds = finds,
        };
    }

    /// <summary>Nearest echo loud enough in the cone. A surface seen at a slant throws the sound away; a wire or a
    /// root is round, so it always answers, only faintly.</summary>
    private double Sonar(Vec3 eye, Mat3 r, HazardField? hz)
    {
        double best = double.PositiveInfinity;
        for (int ring = 0; ring < 3; ring++)
        {
            int n = ring == 0 ? 1 : 6 * ring;
            double off = SonarCone * ring / 2;
            for (int k = 0; k < n; k++)
            {
                double a = 2 * Math.PI * k / n;
                Vec3 d = r * new Vec3(Math.Cos(off), Math.Sin(off) * Math.Cos(a), Math.Sin(off) * Math.Sin(a));
                if (_terrain.RayAll(eye, d, 4, null) is not { } hit) continue;
                double facing = Math.Abs(Vec3.Dot(hit.Normal, d));
                double echo = facing * facing * facing * facing / (0.05 + hit.T * hit.T);
                if (hit.Material is Materials.Foliage or Materials.Unknown) echo *= 0.35; // soft
                if (echo > 0.045 && hit.T < best) best = hit.T;
            }
        }
        if (hz is not null)
        {
            Vec3 fwd = r * Vec3.UnitX;
            foreach (Hazard h in hz.Hazards)
            {
                if ((h.At - eye).Length > 4) continue;
                if (h.Kind == HazardKind.Tripwire && !hz.Spent(h)) Thin(eye, fwd, h.At, h.To, 1.2, ref best);
                foreach (var (a, b) in h.Lines) Thin(eye, fwd, a, b, 2.2, ref best);
            }
        }
        return double.IsInfinity(best) || best < 0.03 ? best < 0.03 ? 0.03 : best : Math.Max(0.03, best + 0.004 * _rng.NextGaussian());
    }

    private static void Thin(Vec3 eye, Vec3 fwd, Vec3 a, Vec3 b, double reach, ref double best)
    {
        // the nearest point of the line that is inside the cone
        for (int i = 0; i <= 24; i++)
        {
            Vec3 d = a + (b - a) * (i / 24.0) - eye;
            double l = d.Length;
            if (l < reach && l < best && l > 0.02 && Vec3.Dot(d, fwd) > l * Math.Cos(SonarCone)) best = l;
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
    private RadarTarget[] Radar(Vec3 eye, WalkerRobot w, IReadOnlyList<Thing> things)
    {
        var found = new List<RadarTarget>();
        double yaw = w.Attitude.Yaw, own = MathUtil.Hypot(w.Velocity.X, w.Velocity.Y) + 0.3 * w.AngularVelocity.Length;
        foreach (Thing th in things)
        {
            if (th.Dead) continue;
            Vec3 d = th.Position + new Vec3(0, 0, 0.2) - eye;
            double range = MathUtil.Hypot(d.X, d.Y), az = Math.IEEERemainder(Math.Atan2(d.Y, d.X) - yaw, 2 * Math.PI);
            if (range > 8 || Math.Abs(az) > 60 * MathUtil.Deg) continue;
            double solid = SolidOn(eye, th.Position);
            double chance = (th.Moving ? 0.9 : 0.12) * Math.Min(1, th.Girth / 0.15) * (1 - range / 10) * Math.Max(0, 1 - solid / 0.4) * Math.Exp(-own / 0.25);
            if (_rng.NextDouble() < chance)
                found.Add(new RadarTarget(range + 0.05 * _rng.NextGaussian(), az + 4 * MathUtil.Deg * _rng.NextGaussian(), th.Moving ? 0.3 + 0.1 * _rng.NextGaussian() : 0));
        }
        if (_rng.NextDouble() < 0.002) found.Add(new RadarTarget(1 + 6 * _rng.NextDouble(), (_rng.NextDouble() - 0.5) * 2, 0.2));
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

    private (double Level, double? Bearing) Listen(double time, Vec3 eye, WalkerRobot w, World world)
    {
        // what the unit itself makes: loud in the air, hardly anything parked
        double own = w.Airborne ? 74 : w.Drive.Resting ? 26 : 30 + 26 * Math.Min(1, w.Velocity.Length / Math.Max(0.05, w.Params.Chassis.TopSpeed)) * (0.5 + 0.5 * w.Drive.StepLoudness);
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
        for (; _eventsHeard < world.Events.Count; _eventsHeard++)
        {
            WorldEvent e = world.Events[_eventsHeard];
            if (time - e.Time > 0.5) continue;
            Hear(e.At, e.Kind switch { "blast" or "breach" => 120, "throw" => 45, "shot" => 110, "voice" => 58, "decoy" => 66, "siren" => 96, "tripwire" => 48, "creak" => 72, "launch" => 95, "flashbang" => 115, "chirp" => 105, "clank" => 66, "lift" => 78, "door" => 64, "collapse" => 95, "beep" => 50, _ => 30 });
        }
        if (best < own + 3) return (Math.Max(loud, best), null);
        double az = Math.Atan2(from.Y - eye.Y, from.X - eye.X) - w.Attitude.Yaw + 9 * MathUtil.Deg * _rng.NextGaussian();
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

    private float[] Heat(Vec3 eye, Mat3 r)
    {
        var img = new float[ThermalWidth * ThermalHeight];
        for (int y = 0; y < ThermalHeight; y++)
            for (int x = 0; x < ThermalWidth; x++)
            {
                double az = (0.5 - (x + 0.5) / ThermalWidth) * 60 * MathUtil.Deg, el = (0.5 - (y + 0.5) / ThermalHeight) * 45 * MathUtil.Deg;
                Vec3 d = r * new Vec3(Math.Cos(el) * Math.Cos(az), Math.Cos(el) * Math.Sin(az), Math.Sin(el));
                double t = Ambient;
                if (_terrain.RayAll(eye, d, 9, null) is { } hit)
                    t = hit.Material switch
                    {
                        Materials.Unknown => CreatureTemperature + 0.25 * hit.T, // fades into the air with distance
                        Materials.Water => Ambient - 1.2,
                        Materials.RustySteel or Materials.PaintedSteel => Ambient - 0.5,
                        _ => Ambient + 0.15 * (hit.Normal.Z < -0.5 ? 1 : 0),
                    };
                img[y * ThermalWidth + x] = (float)(t + 0.25 * _rng.NextGaussian());
            }
        return img;
    }
}
