using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots;

namespace LeftBelow.Sim.Hazards;

/// <summary>Something loud or bright that happened in the world (truth side): the game makes the sound, the creatures
/// hear it.</summary>
/// <param name="Loud">How hard it was, for what is not always the same (0..1).</param>
public readonly record struct WorldEvent(double Time, string Kind, Vec3 At, double Loud = 1);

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
    private readonly List<double> _upsetUntil = new(), _shockAt = new();
    private double _nextVoice = 12;

    public HazardField(IReadOnlyList<Hazard> hazards, ITerrain terrain, Rng rng)
    {
        Hazards = hazards;
        _terrain = terrain;
        _rng = rng;
    }

    public IReadOnlyList<Hazard> Hazards { get; }
    /// <summary>The breakers are closed: without them a cable in the water is only a cable.</summary>
    public bool Mains { get; internal set; } = true;
    /// <summary>Set off or used up.</summary>
    public bool Spent(Hazard h) => _spent.Contains(h);
    /// <summary>Whether a line of a hazard is down already (null: none can be).</summary>
    internal Func<Hazard, int, bool>? Cut { get; set; }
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

    /// <summary>A vent of steam opens for <see cref="SteamTime"/> s in every <see cref="SteamPeriod"/> s.</summary>
    public const double SteamPeriod = 9, SteamTime = 2.4;
    /// <summary>What a light has to get through [optical depth] before nothing is seen on the other side.</summary>
    public const double Blind = 2;
    private double _now;

    public bool Blows(Hazard h, double time) => h.Kind == HazardKind.Steam && (time + 3.7 * h.At.X + 2.3 * h.At.Y) is var t && t - SteamPeriod * Math.Floor(t / SteamPeriod) < SteamTime;

    /// <summary>Everything that hides at <paramref name="time"/>: where, how wide, how thick in the middle.</summary>
    public IEnumerable<(Vec3 At, double Radius, double Thick)> Clouds(double time)
    {
        foreach (Hazard h in Hazards)
        {
            if (h.Kind == HazardKind.Smoke) yield return (h.At, h.Radius, h.Strength);
            else if (Blows(h, time)) for (int i = 0; i < 3; i++) yield return (h.At + (h.To - h.At) * (0.15 + 0.35 * i), h.Radius * (0.6 + 0.25 * i), h.Strength);
        }
    }

    /// <summary>Optical depth of the smoke along a line: 0 = clear, <see cref="Blind"/> = nothing to be seen. It fills a
    /// room from the floor to the ceiling.</summary>
    public double Smoke(Vec3 from, Vec3 to) => Smoke(from, to, _now);
    private double Smoke(Vec3 from, Vec3 to, double time)
    {
        double sum = 0;
        foreach (var (at, radius, thick) in Clouds(time)) sum += Through(from, to, at, radius, thick);
        return sum;
    }

    /// <summary>One cloud: (1 - r²/R²) thick, along the line, exactly.</summary>
    public static double Through(Vec3 from, Vec3 to, Vec3 at, double radius, double thick)
    {
        double dx = to.X - from.X, dy = to.Y - from.Y, len = (to - from).Length, a = dx * dx + dy * dy;
        double fx = from.X - at.X, fy = from.Y - at.Y, c = fx * fx + fy * fy - radius * radius;
        if (len < 1e-9) return 0;
        double t0 = 0, t1 = 1, b = 2 * (fx * dx + fy * dy);
        if (a < 1e-12) { if (c >= 0) return 0; }
        else
        {
            double disc = b * b - 4 * a * c;
            if (disc <= 0) return 0;
            double s = Math.Sqrt(disc);
            t0 = Math.Max(0, (-b - s) / (2 * a));
            t1 = Math.Min(1, (-b + s) / (2 * a));
            if (t1 <= t0) return 0;
        }
        double F(double t) => -(c * t + b * t * t / 2 + a * t * t * t / 3);
        return thick * len * (F(t1) - F(t0)) / (radius * radius);
    }

    private readonly Rng _haze = new(90121);

    /// <summary>What smoke does to a pulse that would come back from <paramref name="t"/> metres away: mostly it gets through;
    /// the thicker it is the more are lost (NaN), and a few come back from the smoke itself.</summary>
    public double Scatter(Vec3 o, Vec3 d, double t)
    {
        double depth = Smoke(o, o + d * t);
        if (depth < 0.05) return t;
        double lost = 1 - Math.Exp(-0.10 * depth), u = _haze.NextDouble();
        return u >= lost ? t : u < 0.08 * lost ? t * (0.3 + 0.6 * _haze.NextDouble()) : double.NaN;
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
        _now = time;
        while (_upsetUntil.Count < world.Units.Count) { _upsetUntil.Add(-1); _shockAt.Add(-1); }
        foreach (Hazard h in Hazards)
            if (h.Kind == HazardKind.Steam && Blows(h, time) && !Blows(h, time - Period)) world.Report(new WorldEvent(time, "steam", h.At));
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
                else if (h.Kind == HazardKind.Steam && Blows(h, time)) Scald(r, h);
                else if (h.Kind == HazardKind.LiveWater && Mains && r.Position.Z < 0.5 && _terrain.MaterialAt(r.Position.X, r.Position.Y) == Materials.Water && near < 1.4 * h.Radius && time >= _shockAt[u])
                {
                    _shockAt[u] = time + 0.7;
                    r.Hurt(ShockHarm);
                    if (r.Radio is { } rad) rad.JamUntil = Math.Max(rad.JamUntil, time + 0.4);
                    world.Report(new WorldEvent(time, "zap", r.Position));
                }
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

    /// <summary>Damage from one shock, and from a second in the steam.</summary>
    public const double ShockHarm = 0.02, ScaldHarm = 0.03;

    /// <summary>Steam pushes a unit along with it and gets in everywhere.</summary>
    private static void Scald(IRobot r, Hazard h)
    {
        Vec3 d = h.To - h.At;
        double l = d.Length, along = Vec3.Dot(r.Position - h.At, d) / (l * l);
        if (along < -0.05 || along > 1.05 || (r.Position - (h.At + d * along)).Length > 0.45) return;
        r.Kick(d * (2.2 * Period / l), Vec3.Zero);
        r.Hurt(ScaldHarm * Period);
    }

    /// <summary>A hanging root drags on what pushes through it; what flies gets it in the rotors.</summary>
    private void Tangle(IRobot r, Hazard h)
    {
        int held = 0;
        for (int i = 0; i < h.Lines.Count; i++) if (Cut?.Invoke(h, i) != true && r.Touches(h.Lines[i].A, h.Lines[i].B, 0.004)) held++;
        if (held == 0) return;
        // (legs and wheels push on against it, a drone has nothing to push with)
        double drag = r.Airborne ? Math.Min(0.25, 0.05 * held) : Math.Min(0.45, 0.12 * held);
        Vec3 dv = new(-r.Velocity.X * drag, -r.Velocity.Y * drag, r.Airborne ? -0.02 : 0);
        Vec3 dw = r.Airborne ? new Vec3((_rng.NextDouble() - 0.5) * 2.4, (_rng.NextDouble() - 0.5) * 2.4, (_rng.NextDouble() - 0.5)) : Vec3.Zero;
        r.Kick(dv, dw);
        if (r.Airborne) r.Foul(0.6);
    }

    /// <summary>The floor's clock goes on from <paramref name="time"/>.</summary>
    internal void Resume(double time) => (_now, _nextVoice) = (time, time + 7);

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
