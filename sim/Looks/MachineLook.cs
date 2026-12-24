using System;
using System.Collections.Generic;
using Saltopto.Sim.Creatures;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Robots.Locomotion;

namespace Saltopto.Sim.Looks;

/// <summary>
/// How a hostile machine is built: simple shapes on joints. The cameras of the units and the game's own view draw it from
/// the same description; the ranging sensors, bullets and bodies make do with one cylinder in the terrain.
/// </summary>
public sealed class MachineModel
{
    /// <param name="Joint">What it is fixed to; 0 is the body.</param>
    public readonly record struct Part(int Joint, BodyPart Shape, int Paint)
    {
        /// <summary>It glows while <see cref="Lit"/>.</summary>
        public bool Lamp { get; init; }
    }

    private readonly List<Part> _parts = new();
    private readonly List<Vec3> _pivots = new() { Vec3.Zero };
    private readonly Breed _breed;

    /// <summary>x ahead, y left, z up, from the middle of the body; shapes on a joint are counted from its pivot.</summary>
    public IReadOnlyList<Part> Parts => _parts;
    public int Joints => _pivots.Count;

    private static int Of(int rgb) => rgb | 1 << 24;
    private static readonly int Frame = Of(0x3A3C3B), Worn = Of(0x5C5E58), Olive = Of(0x4C5040), Hazard = Of(0x9C7A1E), Black = Of(0x161617), Rubber = Of(0x202022),
        Rust = Of(0x5A3522), Bright = Of(0x9A9C9E), Red = Of(0xC81408), Amber = Of(0xD8800C), Cable = Of(0x2A1A16);

    public MachineModel(Breed breed, int seed)
    {
        _breed = breed;
        var rng = new Rng(unchecked(seed * 131 + 7));
        switch (breed.Mind)
        {
            case Mind.Press: Loader(rng); break;
            case Mind.Swarm: Tick(); break;
            case Mind.Ambush: Rigger(); break;
            case Mind.Guard: Sentry(); break;
            default: Stalker(rng); break;
        }
    }

    private int Joint(double x, double y, double z)
    {
        _pivots.Add(new Vec3(x, y, z));
        return _pivots.Count - 1;
    }

    private void Box(int joint, double x, double y, double z, double lx, double ly, double lz, int paint, bool lamp = false) =>
        _parts.Add(new(joint, BodyPart.Box(new Vec3(x, y, z), new Vec3(lx, ly, lz)), paint) { Lamp = lamp });

    private void Rod(int joint, Vec3 a, Vec3 b, double r, int paint, bool lamp = false) => _parts.Add(new(joint, BodyPart.Rod(a, b, r), paint) { Lamp = lamp });

    /// <summary>1.5 m of patrol machine: legs that bend backwards, a narrow chest, a head on a mast. One hand holds, the
    /// other cuts.</summary>
    private void Stalker(Rng rng)
    {
        Box(0, 0, 0, -0.06, 0.13, 0.17, 0.09, Frame);
        Rod(0, new(-0.02, 0, -0.03), new(0.01, 0, 0.40), 0.026, Worn);
        Box(0, 0.01, 0, 0.27, 0.12, 0.20, 0.24, Olive);
        Box(0, 0.074, 0, 0.29, 0.01, 0.12, 0.10, Black);
        for (int i = 0; i < 3; i++) // what hangs out of it
        {
            double y = (i - 1) * 0.05;
            Rod(0, new(-0.05, y, 0.20), new(-0.07 - 0.03 * rng.NextDouble(), y * 1.4, -0.04 - 0.10 * rng.NextDouble()), 0.007, Cable);
        }
        Rod(0, new(-0.085, 0, 0.18), new(-0.085, 0, 0.36), 0.035, Rust);
        int head = Joint(0.01, 0, 0.56);
        Rod(0, new(0.01, 0, 0.38), new(0.01, 0, 0.56), 0.016, Worn);
        Box(head, 0.02, 0, 0.055, 0.15, 0.10, 0.08, Frame);
        Rod(head, new(0.09, 0.022, 0.06), new(0.112, 0.022, 0.06), 0.022, Black);
        Rod(head, new(0.112, 0.022, 0.06), new(0.115, 0.022, 0.06), 0.013, Red, lamp: true);
        Rod(head, new(0.09, -0.028, 0.045), new(0.105, -0.028, 0.045), 0.011, Black);
        Rod(head, new(-0.04, -0.04, 0.09), new(-0.06, -0.045, 0.19), 0.003, Bright);
        foreach (int s in new[] { 1, -1 })
        {
            int leg = Joint(0, 0.085 * s, -0.08);
            Rod(leg, Vec3.Zero, new(0.11, 0.01 * s, -0.27), 0.024, Olive);
            Rod(leg, new(0.11, 0.01 * s, -0.27), new(-0.07, 0.01 * s, -0.50), 0.017, Worn);
            Rod(leg, new(-0.07, 0.01 * s, -0.50), new(0.0, 0.01 * s, -0.65), 0.014, Frame);
            Box(leg, 0.02, 0.01 * s, -0.655, 0.13, 0.055, 0.025, Rubber);
        }
        foreach (int s in new[] { 1, -1 })
        {
            int arm = Joint(0.01, 0.125 * s, 0.35);
            Rod(arm, new(0, -0.03 * s, 0), new(0, 0.02 * s, 0), 0.03, Frame);
            Rod(arm, Vec3.Zero, new(-0.02, 0.02 * s, -0.27), 0.016, Olive);
            Rod(arm, new(-0.02, 0.02 * s, -0.27), new(0.09, 0.02 * s, -0.50), 0.012, Worn);
            if (s > 0) for (int k = -1; k <= 1; k++) Rod(arm, new(0.09, 0.02, -0.50), new(0.12, 0.02 + 0.025 * k, -0.60), 0.006, Bright);
            else Rod(arm, new(0.11, -0.03, -0.54), new(0.11, -0.022, -0.54), 0.062, Bright); // the cutter
        }
    }

    /// <summary>A stacker on four legs, with what it took to mend itself.</summary>
    private void Loader(Rng rng)
    {
        Box(0, -0.02, 0, 0.12, 0.34, 0.38, 0.40, Hazard);
        Box(0, -0.02, 0, 0.35, 0.30, 0.34, 0.08, Frame);
        for (int i = 0; i < 3; i++) Box(0, 0.152, (i - 1) * 0.13, 0.12, 0.006, 0.05, 0.36, Black);
        Box(0, -0.21, 0, 0.05, 0.07, 0.32, 0.26, Rust); // counterweight
        Rod(0, new(-0.12, 0.12, 0.36), new(-0.12, 0.12, 0.52), 0.02, Black);
        Rod(0, new(-0.02, -0.10, 0.39), new(-0.02, -0.10, 0.43), 0.028, Amber, lamp: true);
        Box(0, 0.158, 0.07, 0.25, 0.012, 0.09, 0.06, Black);
        // off other machines: a wheel, a leg, half a shell
        double t = 6 * rng.NextDouble();
        Rod(0, new(0.05, 0.19, 0.16), new(0.05, 0.235, 0.17), 0.07 + 0.02 * rng.NextDouble(), Rubber);
        Rod(0, new(-0.08, -0.20, 0.30), new(0.06 * Math.Cos(t), -0.23, 0.06), 0.012, Of(0xC8CCD2));
        Box(0, -0.10, -0.20, 0.02, 0.13, 0.03, 0.09, Of(0x8C9199));
        foreach (int sx in new[] { 1, -1 })
            foreach (int sy in new[] { 1, -1 })
            {
                int leg = Joint(0.11 * sx, 0.15 * sy, -0.10);
                Rod(leg, Vec3.Zero, new(0.05 * sx, 0.05 * sy, -0.22), 0.045, Worn);
                Rod(leg, new(0.05 * sx, 0.05 * sy, -0.22), new(0.02 * sx, 0.05 * sy, -0.45), 0.034, Frame);
                Box(leg, 0.02 * sx, 0.05 * sy, -0.46, 0.14, 0.12, 0.03, Rubber);
            }
        int fork = Joint(0.19, 0, -0.18);
        foreach (int s in new[] { 1, -1 })
        {
            Box(0, 0.18, 0.12 * s, 0.08, 0.035, 0.035, 0.80, Frame);
            Box(fork, 0.17, 0.11 * s, 0, 0.32, 0.06, 0.022, Bright);
            Box(fork, 0.02, 0.11 * s, 0.10, 0.022, 0.06, 0.20, Worn);
        }
        Box(fork, 0.02, 0, 0.16, 0.02, 0.30, 0.05, Worn);
    }

    /// <summary>A duct cleaner: a round lid, six magnet feet, brushes worn to the wire.</summary>
    private void Tick()
    {
        Rod(0, new(0, 0, -0.012), new(0, 0, 0.018), 0.042, Worn);
        Rod(0, new(-0.008, 0, 0.018), new(-0.008, 0, 0.030), 0.024, Black);
        Box(0, 0.044, 0, 0.0, 0.014, 0.030, 0.012, Bright);
        Rod(0, new(0.020, 0.012, 0.018), new(0.020, 0.012, 0.022), 0.004, Red, lamp: true);
        for (int i = 0; i < 6; i++)
        {
            double a = (i % 3 - 1) * 0.8 + (i < 3 ? Math.PI / 2 : -Math.PI / 2), c = Math.Cos(a), s = Math.Sin(a);
            int leg = Joint(0.034 * c, 0.034 * s, 0);
            Rod(leg, Vec3.Zero, new(0.024 * c, 0.024 * s, 0.010), 0.0045, Frame);
            Rod(leg, new(0.024 * c, 0.024 * s, 0.010), new(0.034 * c, 0.034 * s, -0.038), 0.004, Bright);
        }
    }

    /// <summary>A pipe fitter: a cable drum with eight clamps. It hangs with its feet up.</summary>
    private void Rigger()
    {
        Rod(0, new(0, -0.075, 0), new(0, 0.075, 0), 0.062, Cable);
        foreach (int s in new[] { 1, -1 }) Rod(0, new(0, 0.075 * s, 0), new(0, 0.085 * s, 0), 0.085, Worn);
        Box(0, -0.10, 0, 0.0, 0.11, 0.13, 0.08, Olive);
        Box(0, 0.105, 0, -0.01, 0.07, 0.10, 0.06, Frame);
        for (int k = 0; k < 3; k++) Rod(0, new(0.14, 0.03 * (k - 1), -0.01), new(0.147, 0.03 * (k - 1), -0.01), 0.010, k == 1 ? Red : Black, lamp: k == 1);
        Rod(0, new(0.05, 0.03, -0.06), new(0.11, 0.05, -0.10), 0.010, Bright); // the jaw of the crimper
        Rod(0, new(0.05, -0.03, -0.06), new(0.11, -0.05, -0.10), 0.010, Bright);
        for (int i = 0; i < 8; i++)
        {
            int side = i < 4 ? 1 : -1;
            double a = (i % 4 - 1.5) * 0.52, c = Math.Sin(a), s = side * Math.Cos(a);
            int leg = Joint(0.05 * c, 0.09 * side, 0);
            Rod(leg, Vec3.Zero, new(0.10 * c, 0.10 * s, 0.035), 0.012, Frame);
            Rod(leg, new(0.10 * c, 0.10 * s, 0.035), new(0.17 * c, 0.15 * s, -0.095), 0.008, Worn);
            Box(leg, 0.17 * c, 0.15 * s, -0.100, 0.03, 0.03, 0.02, Rubber);
        }
    }

    /// <summary>A foot plate, a post, a gun on a head that turns.</summary>
    private void Sentry()
    {
        Rod(0, new(0, 0, -0.25), new(0, 0, -0.235), 0.135, Frame);
        for (int i = 0; i < 4; i++)
        {
            double a = Math.PI / 4 + i * Math.PI / 2;
            Rod(0, new(0.11 * Math.Cos(a), 0.11 * Math.Sin(a), -0.235), new(0.11 * Math.Cos(a), 0.11 * Math.Sin(a), -0.222), 0.012, Bright);
        }
        Rod(0, new(0, 0, -0.235), new(0, 0, 0.08), 0.045, Olive);
        Box(0, -0.05, 0, -0.14, 0.06, 0.12, 0.16, Worn);
        int head = Joint(0, 0, 0.16);
        Rod(head, new(0, 0, -0.08), new(0, 0, -0.055), 0.07, Frame);
        Box(head, -0.02, 0, 0, 0.20, 0.13, 0.11, Olive);
        Box(head, -0.03, 0.09, -0.01, 0.10, 0.05, 0.10, Worn); // the belt box
        Rod(head, new(0.06, 0, 0), new(0.26, 0, 0), 0.013, Black);
        Rod(head, new(0.08, 0, 0), new(0.16, 0, 0), 0.022, Frame);
        Rod(head, new(0.08, -0.042, 0.022), new(0.096, -0.042, 0.022), 0.017, Black);
        Rod(head, new(0.096, -0.042, 0.022), new(0.099, -0.042, 0.022), 0.012, Red, lamp: true);
    }

    /// <summary>Its lamps: a stalker's eye while it is after somebody, a rigger's only once it has let go, a sentry's blinks
    /// while it waits for an answer.</summary>
    public static bool Lit(Thing t, double time) => !t.Dead && !t.Asleep && t.State != ThingState.Duct && t.Breed.Mind switch
    {
        Mind.Ambush => t.State is ThingState.Attack or ThingState.Fleeing,
        Mind.Guard => t.State == ThingState.Attack || (t.State == ThingState.Challenge ? time % 0.3 < 0.15 : t.State != ThingState.Stunned && time % 2.4 < 0.12),
        Mind.Press => time % 1.7 < 0.25,
        Mind.Swarm => t.State is ThingState.Attack or ThingState.Hunt,
        _ => t.State is ThingState.Stalk or ThingState.Attack or ThingState.Hunt,
    };

    /// <summary>Where every joint is now, in the world: <paramref name="at"/> its pivot, <paramref name="turn"/> its axes.</summary>
    public void Pose(Thing t, double time, Vec3[] at, Mat3[] turn)
    {
        Mat3 body = t.Axes;
        Vec3 p = t.Position;
        if (t.Dead) (p, body) = Fallen(t, body);
        for (int j = 0; j < _pivots.Count; j++)
        {
            at[j] = p + body * _pivots[j];
            turn[j] = j == 0 ? body : body * Swing(t, time, j);
        }
    }

    private (Vec3, Mat3) Fallen(Thing t, Mat3 body)
    {
        Vec3 p = t.Position;
        double floor = 0.01;
        switch (_breed.Mind)
        {
            case Mind.Stalk: return (new Vec3(p.X, p.Y, floor + 0.10), body * Mat3.FromYawPitchRoll(0, Math.PI / 2, 0));
            case Mind.Press: return (new Vec3(p.X, p.Y, floor + 0.20), body * Mat3.FromYawPitchRoll(0, 0.12, 0.35));
            case Mind.Guard: return (p, body);
            default: return (new Vec3(p.X, p.Y, floor + (_breed.Mind == Mind.Swarm ? 0.03 : 0.085)), Mat3.FromYawPitchRoll(Math.Atan2(body.M10, body.M00), 0, Math.PI));
        }
    }

    private Mat3 Swing(Thing t, double time, int j)
    {
        static Mat3 Nod(double a) => Mat3.FromYawPitchRoll(0, a, 0);
        double stride = Math.Sin(t.Walked / (_breed.Radius * (_breed.Mind == Mind.Stalk ? 3.4 : 1.6)) * Math.Tau + j * 2.4);
        switch (_breed.Mind)
        {
            case Mind.Stalk:
                if (j == 1) return t.Dead ? Nod(0.5) : Mat3.FromYawPitchRoll(t.Look, 0.10, 0);
                if (t.Dead) return Nod(0.4 * Math.Sin(2.0 * j));
                if (j <= 3) return Nod(0.42 * Math.Sin(t.Walked / 0.62 * Math.Tau + (j - 2) * Math.PI));
                return Nod(t.State == ThingState.Attack ? -1.15 - 0.10 * Math.Sin(31 * time) : -0.12 + 0.20 * Math.Sin(t.Walked / 0.62 * Math.Tau + (j - 3) * Math.PI));
            case Mind.Press:
                if (j == 5) return Mat3.Identity;
                return Nod(t.Dead ? 1.1 * (j < 3 ? 1 : -1) : 0.30 * Math.Sin(t.Walked / 0.42 * Math.Tau + (j is 1 or 4 ? 0 : Math.PI)));
            case Mind.Guard:
            {
                if (t.Dead) return Nod(0.5);
                Vec3 to = t.Axes.TransposeMultiply(new Vec3(Math.Cos(t.Aim), Math.Sin(t.Aim), 0));
                return Mat3.FromYawPitchRoll(Math.Atan2(to.Y, to.X), 0, 0);
            }
            default:
            {
                double fold = t.Dead ? 0.9 : 0;
                return Mat3.FromYawPitchRoll(t.Dead ? 0 : 0.28 * stride, 0, 0) * Mat3.FromYawPitchRoll(0, 0, (_pivots[j].Y > 0 ? -1 : 1) * -fold);
            }
        }
    }
}

/// <summary>One machine as cameras see it.</summary>
internal sealed class MachineLook
{
    private const double Fresh = 0.02;
    private readonly MachineModel _model;
    private readonly Thing _thing;
    private readonly Vec3[] _at;
    private readonly Mat3[] _turn;
    private readonly double _reach;
    private Vec3 _middle;
    private double _posed = double.NegativeInfinity;

    public MachineLook(Thing thing, int seed)
    {
        _thing = thing;
        _model = new MachineModel(thing.Breed, seed);
        _at = new Vec3[_model.Joints];
        _turn = new Mat3[_model.Joints];
        _reach = 0.62 * thing.Tall + thing.Girth + 0.15;
    }

    public MachineLook Now(double time)
    {
        if (time - _posed < Fresh) return this;
        _posed = time;
        _model.Pose(_thing, time, _at, _turn);
        _middle = _at[0];
        return this;
    }

    /// <summary>Where its first lamp is.</summary>
    public Vec3 Lamp()
    {
        foreach (MachineModel.Part p in _model.Parts) if (p.Lamp) return _at[p.Joint] + _turn[p.Joint] * p.Shape.B;
        return _middle;
    }

    public RayHit? Hit(Vec3 origin, Vec3 dir, double tMax)
    {
        Vec3 c = _middle - origin;
        double along = Vec3.Dot(c, dir);
        if (along < -_reach || along > tMax + _reach || Vec3.Dot(c, c) - along * along > _reach * _reach) return null;
        double best = tMax;
        int paint = 0, on = -1;
        Vec3 n = default, o = default, d = default;
        Mat3 r = default;
        foreach (MachineModel.Part p in _model.Parts)
        {
            if (p.Joint != on)
            {
                on = p.Joint;
                r = _turn[on];
                o = r.TransposeMultiply(origin - _at[on]);
                d = r.TransposeMultiply(dir);
            }
            BodyPart s = p.Shape;
            if (s.Shape == PartShape.Box ? !Geometry.RayBox(o, d, s.A, s.Size * 0.5, best, out double t, out Vec3 at) : !Geometry.RayRod(o, d, s.A, s.B, s.Radius, best, out t, out at)) continue;
            (best, n, paint) = (t, r * at, p.Paint);
        }
        return paint == 0 ? null : new RayHit(best, n, Materials.Unknown, false, paint);
    }
}
