using System;
using System.Collections.Generic;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Robots;

namespace Saltopto.Sim.Hazards;

/// <summary>Something loud or bright that happened in the world (truth side): the game makes the sound, the creatures
/// hear it.</summary>
public readonly record struct WorldEvent(double Time, string Kind, Vec3 At);

/// <summary>
/// The hazards of a level at work: what a point in the bunker is like (radiation, gas, radio, magnetism, temperature)
/// and what happens to units that run into them. The world steps it 100 times a second. Own random stream.
/// </summary>
public sealed class HazardField
{
    public const double Period = 0.01;
    private const double Fuse = 0.35;
    /// <summary>A tripwire's mine throws fragments: whatever pulled the wire, anywhere across a passage, is destroyed.</summary>
    private const double MineHarm = 8;

    private readonly ITerrain _terrain;
    private readonly Rng _rng;
    private readonly List<(Vec3 At, double When)> _fuses = new();
    private readonly HashSet<Hazard> _spent = new(ReferenceEqualityComparer.Instance);
    private readonly List<double> _upsetUntil = new();
    private double _nextVoice = 12;

    public HazardField(IReadOnlyList<Hazard> hazards, ITerrain terrain, Rng rng)
    {
        Hazards = hazards;
        _terrain = terrain;
        _rng = rng;
    }

    public IReadOnlyList<Hazard> Hazards { get; }
    /// <summary>Set off or used up.</summary>
    public bool Spent(Hazard h) => _spent.Contains(h);
    /// <summary>Electronics upsets by radiation so far.</summary>
    public int Upsets { get; private set; }

    // ---- what a place is like

    /// <summary>Dose rate [µSv/h]: background, and each source by the inverse square, thinned by what is in between.</summary>
    public double Radiation(Vec3 p)
    {
        double sum = 0.15;
        foreach (Hazard h in Hazards)
        {
            if (h.Kind != HazardKind.Radiation) continue;
            double d = Math.Max(0.12, (p - h.At).Length);
            if (d > 9) continue;
            sum += h.Strength / (d * d) * Math.Exp(-9 * Solid(h.At + new Vec3(0, 0, 0.12), p));
        }
        return sum;
    }

    /// <summary>Explosive gas, 1 = the lower explosive limit.</summary>
    public double Gas(Vec3 p)
    {
        double sum = 0;
        foreach (Hazard h in Hazards)
            if (h.Kind == HazardKind.Gas && !Spent(h)) sum += h.Strength * Fall(h, p);
        return sum;
    }

    /// <summary>Radio loss [dB].</summary>
    public double RadioLoss(Vec3 p)
    {
        double sum = 0;
        foreach (Hazard h in Hazards) if (h.Kind == HazardKind.RadioShadow) sum += h.Strength * Fall(h, p);
        return sum;
    }

    /// <summary>What turns the gyro [rad/s]. The field itself [µT] is 48 (the Earth) plus a lot.</summary>
    public double Twist(Vec3 p)
    {
        double sum = 0;
        foreach (Hazard h in Hazards) if (h.Kind == HazardKind.Magnetic) sum += h.Strength * Fall(h, p);
        return sum;
    }
    public double Magnetic(Vec3 p)
    {
        double sum = 48;
        foreach (Hazard h in Hazards) if (h.Kind == HazardKind.Magnetic) sum += 9000 * Math.Abs(h.Strength) * Fall(h, p);
        return sum;
    }

    /// <summary>1 in the middle, 0 at the hazard's radius.</summary>
    private static double Fall(Hazard h, Vec3 p)
    {
        double d = MathUtil.Hypot(p.X - h.At.X, p.Y - h.At.Y) / h.Radius;
        return d >= 1 ? 0 : (1 - d * d) * (1 - d * d);
    }

    /// <summary>Metres of solid between two points.</summary>
    private double Solid(Vec3 a, Vec3 b)
    {
        Vec3 d = b - a;
        int n = Math.Max(1, (int)(d.Length / 0.08));
        int s = 0;
        for (int i = 1; i < n; i++) if (_terrain.SolidAt(a + d * ((double)i / n))) s++;
        return s * d.Length / n;
    }

    // ---- what it does

    /// <summary>One step at <paramref name="time"/> on every unit; events go to the world.</summary>
    internal void Step(double time, World world)
    {
        while (_upsetUntil.Count < world.Units.Count) _upsetUntil.Add(-1);
        for (int u = 0; u < world.Units.Count; u++)
        {
            IRobot r = world.Units[u];
            if (r.Radio is { } radio) radio.ExtraLoss = RadioLoss(r.Position) + world.Murmur;
            r.GyroDisturbance = Twist(r.Position);
            double dose = Radiation(r.Position);
            if (r.Camera is { } cam) cam.Radiation = dose;
            // a particle in the wrong place: the ESP32 restarts, the radio is gone for a moment, a little breaks for good
            if (dose > 2000 && _rng.NextDouble() < Math.Min(0.8, dose / 1e6) * Period && time > _upsetUntil[u])
            {
                _upsetUntil[u] = time + 2;
                Upsets++;
                if (r.Radio is { } rad) rad.JamUntil = Math.Max(rad.JamUntil, time + 1.5);
                r.Hurt(0.02);
                world.Report(new WorldEvent(time, "upset", r.Position));
            }
            foreach (Hazard h in Hazards)
            {
                double near = MathUtil.Hypot(r.Position.X - h.At.X, r.Position.Y - h.At.Y);
                if (near > 3) continue;
                if (h.Kind == HazardKind.Tripwire && !Spent(h) && r.Touches(h.At, h.To, 0.004))
                {
                    _spent.Add(h);
                    _fuses.Add((h.At, time + Fuse));
                    world.Report(new WorldEvent(time, "tripwire", h.At));
                }
                else if (h.Kind == HazardKind.Lianas && near < 1.3) Tangle(r, h);
            }
        }
        for (int i = _fuses.Count - 1; i >= 0; i--)
        {
            if (time < _fuses[i].When) continue;
            Vec3 at = _fuses[i].At;
            _fuses.RemoveAt(i);
            world.Blast(at, 1.0, MineHarm);
        }
        if (time >= _nextVoice)
        {
            _nextVoice = time + 7 + 16 * _rng.NextDouble();
            foreach (Hazard h in Hazards) if (h.Kind == HazardKind.Voices) world.Report(new WorldEvent(time, "voice", h.At));
        }
    }

    /// <summary>A hanging root drags on what pushes through it; what flies gets it in the rotors.</summary>
    private void Tangle(IRobot r, Hazard h)
    {
        int held = 0;
        foreach (var (a, b) in h.Lines) if (r.Touches(a, b, 0.004)) held++;
        if (held == 0) return;
        double drag = Math.Min(0.25, 0.05 * held);
        Vec3 dv = new(-r.Velocity.X * drag, -r.Velocity.Y * drag, r.Airborne ? -0.02 : 0);
        Vec3 dw = r.Airborne ? new Vec3((_rng.NextDouble() - 0.5) * 2.4, (_rng.NextDouble() - 0.5) * 2.4, (_rng.NextDouble() - 0.5)) : Vec3.Zero;
        r.Kick(dv, dw);
        if (r.Airborne) r.Foul(0.6);
    }

    /// <summary>Someone cut the wire.</summary>
    internal void Disarm(Hazard h) => _spent.Add(h);

    /// <summary>A blast at <paramref name="at"/>: mines close to it go too, a moment later.</summary>
    internal void SetOff(Vec3 at, double size, double time)
    {
        foreach (Hazard h in Hazards)
        {
            if (h.Kind != HazardKind.Tripwire || Spent(h) || (h.At - at).Length > size) continue;
            _spent.Add(h);
            _fuses.Add((h.At, time + 0.12));
        }
    }

    /// <summary>A flash or a flame at <paramref name="p"/>: gas there goes off.</summary>
    internal void Ignite(Vec3 p, World world)
    {
        if (Gas(p) < 1) return;
        foreach (Hazard h in Hazards)
            if (h.Kind == HazardKind.Gas && !Spent(h) && Fall(h, p) > 0)
            {
                _spent.Add(h);
                world.Blast(h.At, 1.6);
            }
    }
}
