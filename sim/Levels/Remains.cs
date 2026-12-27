using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

/// <summary>What they had on.</summary>
public enum Attire { None, Uniform, Coverall, Coat, Suit }

/// <summary>How one of the dead looks.</summary>
/// <param name="Mummy">Dried skin is left on the bones.</param>
/// <param name="Scale">Size, 1 = 1.66 m.</param>
/// <param name="Seed">For the small differences.</param>
public sealed record RemainsLook(bool Mummy, Attire Attire, bool Mask, bool Helmet, double Scale, int Seed)
{
    /// <summary>A bandage over the eyes.</summary>
    public bool Bandaged { get; init; }
}

/// <summary>
/// Somebody who never got out: fifteen points held together by sticks and by how far joints bend. It has no will and no
/// strength, it only falls, slides and lies; the generator lets it drop where it died, and units push it about afterwards.
/// Units do not stand on it or get stuck in it: it gives way.
/// </summary>
public sealed class Remains
{
    public const int Head = 0, Neck = 1, ShoulderL = 2, ShoulderR = 3, Waist = 4, HipL = 5, HipR = 6, ElbowL = 7, ElbowR = 8, HandL = 9, HandR = 10,
        KneeL = 11, KneeR = 12, AnkleL = 13, AnkleR = 14, Count = 15;

    /// <summary>One step of its motion [s].</summary>
    public const double Dt = 0.01;
    private const double G = 9.81, Damp = 0.985, TopSpeed = 4, Friction = 0.8;
    private const int Rounds = 5;

    /// <summary>How thick it is at each point [m].</summary>
    private static readonly double[] Radii = { 0.085, 0.05, 0.055, 0.055, 0.07, 0.085, 0.085, 0.04, 0.04, 0.03, 0.03, 0.05, 0.05, 0.045, 0.045 };

    /// <summary>One over what hangs on each point [1/kg]: the trunk is heavy, hands and feet are light.</summary>
    private static readonly double[] Light = { 1 / 5.0, 1 / 8.0, 1 / 5.0, 1 / 5.0, 1 / 11.0, 1 / 9.0, 1 / 9.0, 1 / 2.5, 1 / 2.5, 1 / 1.3, 1 / 1.3, 1 / 5.0, 1 / 5.0, 1 / 2.6, 1 / 2.6 };
    /// <summary>The share of a correction between two points that falls to the first.</summary>
    private static double Share(int a, int b) => Light[a] / (Light[a] + Light[b]);

    /// <summary>Between two points: no closer and no further than this [m], for 1.66 m.</summary>
    private static readonly (int A, int B, double Least, double Most)[] Links = MakeLinks();
    /// <summary>Bones between points, for what lies on them and what they lie on.</summary>
    private static readonly (int A, int B, double Radius)[] Bones =
    {
        (Neck, Waist, 0.085), (Waist, HipL, 0.08), (Waist, HipR, 0.08), (ShoulderL, ElbowL, 0.035), (ShoulderR, ElbowR, 0.035), (ElbowL, HandL, 0.03), (ElbowR, HandR, 0.03),
        (HipL, KneeL, 0.055), (HipR, KneeR, 0.055), (KneeL, AnkleL, 0.04), (KneeR, AnkleR, 0.04), (Neck, Head, 0.05),
    };

    /// <summary>What dries in one place keeps its shape: these distances are held as they were, softly.</summary>
    private static readonly (int A, int B)[] Dried =
    {
        (Neck, KneeL), (Neck, KneeR), (Neck, AnkleL), (Neck, AnkleR), (Waist, AnkleL), (Waist, AnkleR), (HipL, AnkleL), (HipR, AnkleR), (KneeL, KneeR), (Head, KneeL), (Head, KneeR), (Head, HipL), (Head, HipR),
        (Neck, ElbowL), (Neck, ElbowR), (Waist, ElbowL), (Waist, ElbowR), (Neck, HandL), (Neck, HandR), (Waist, HandL), (Waist, HandR), (ShoulderL, HandL), (ShoulderR, HandR),
    };
    private readonly double[] _dry = new double[Dried.Length];
    private double _stiff;

    private readonly Vec3[] _p, _was;
    private int _still;

    /// <param name="stiff">How much of the shape it has it keeps, 0 = as loose as a rag, 1 = stiff.</param>
    public Remains(RemainsLook look, Vec3[] at, double stiff = 0)
    {
        Look = look;
        _stiff = stiff;
        _p = (Vec3[])at.Clone();
        _was = (Vec3[])at.Clone();
        Dry();
        Measure();
    }

    /// <summary>It keeps the shape it has now.</summary>
    private void Dry()
    {
        for (int i = 0; i < Dried.Length; i++) _dry[i] = (_p[Dried[i].A] - _p[Dried[i].B]).Length;
    }

    /// <summary>The same one again, to be pushed about by another world.</summary>
    internal Remains Copy() => new(Look, _p, Look.Mummy ? 0.5 : 0) { Asleep = true };

    public RemainsLook Look { get; }
    /// <summary>Head, neck, shoulders, waist, hips, elbows, hands, knees, ankles (left before right) in the world [m].</summary>
    public IReadOnlyList<Vec3> Points => _p;
    /// <summary>Its middle, and how far from it anything of it reaches [m].</summary>
    public Vec3 Middle { get; private set; }
    public double Reach { get; private set; }
    /// <summary>It lies still and is not looked at until something touches it.</summary>
    public bool Asleep { get; internal set; }
    /// <summary>Counts up whenever it moves.</summary>
    public int Version { get; private set; }
    /// <summary>It is not where the generator left it any more.</summary>
    public bool Moved { get; internal set; }
    /// <summary>It is no longer there.</summary>
    public bool Gone { get; internal set; }
    /// <summary>It has something on it that nobody has read: it stays.</summary>
    public bool Keeps { get; internal set; }
    internal double HeardAt { get; set; } = double.NegativeInfinity;
    internal double TouchedAt { get; set; }
    internal readonly List<Prim> Around = new();
    /// <summary>What pushers gave it in the last step, summed over its points [m].</summary>
    internal Vec3 Given;
    /// <summary>What is left of its weight, clothes included [kg].</summary>
    public double Mass => (Look.Mummy ? 9 : 5) * Look.Scale;

    private static (int, int, double, double)[] MakeLinks()
    {
        Vec3[] r = Standing(1);
        var l = new List<(int, int, double, double)>();
        void Stick(int a, int b) { double d = (r[a] - r[b]).Length; l.Add((a, b, d, d)); }
        foreach (var (a, b) in new[] { (Neck, ShoulderL), (Neck, ShoulderR), (ShoulderL, ShoulderR), (Neck, Waist), (ShoulderL, Waist), (ShoulderR, Waist), (Waist, HipL), (Waist, HipR), (HipL, HipR), (Head, Neck),
            (ShoulderL, ElbowL), (ShoulderR, ElbowR), (ElbowL, HandL), (ElbowR, HandR), (HipL, KneeL), (HipR, KneeR), (KneeL, AnkleL), (KneeR, AnkleR) }) Stick(a, b);
        const double far = 9;
        l.AddRange(new[]
        {
            // the small of the back bends and twists a little
            (Neck, HipL, 0.445, 0.52), (Neck, HipR, 0.445, 0.52), (ShoulderL, HipL, 0.38, 0.48), (ShoulderR, HipR, 0.38, 0.48), (ShoulderL, HipR, 0.45, 0.54), (ShoulderR, HipL, 0.45, 0.54),
            // chin on the chest, ear on the shoulder
            (Head, Waist, 0.44, 0.56), (Head, ShoulderL, 0.20, far), (Head, ShoulderR, 0.20, far),
            (HandL, ShoulderL, 0.15, far), (HandR, ShoulderR, 0.15, far), (AnkleL, HipL, 0.22, far), (AnkleR, HipR, 0.22, far),
            (KneeL, Waist, 0.29, far), (KneeR, Waist, 0.29, far), (KneeL, Neck, 0.30, far), (KneeR, Neck, 0.30, far), (KneeL, HipR, 0.33, 0.57), (KneeR, HipL, 0.33, 0.57),
            (KneeL, KneeR, 0.09, far), (AnkleL, AnkleR, 0.08, far), (ElbowL, Waist, 0.13, far), (ElbowR, Waist, 0.13, far), (HandL, Head, 0.10, far), (HandR, Head, 0.10, far),
        });
        return l.ToArray();
    }

    /// <summary>Upright, looking along x, the middle between the hips at the origin.</summary>
    private static Vec3[] Standing(double s) =>
        Pose(s, Vec3.Zero, Mat3.Identity, 0, new Vec3(0, 0, -1), new Vec3(0, 0, -1), new Vec3(0, 0, -1), new Vec3(0, 0, -1), new Vec3(0, 0, -1), new Vec3(0, 0, -1), new Vec3(0, 0, -1), new Vec3(0, 0, -1));

    /// <summary>A pose to be dropped from.</summary>
    /// <param name="s">Size, 1 = 1.66 m.</param>
    /// <param name="turn">Its axes: x where the belly faces, y left, z towards the head.</param>
    /// <param name="bow">How far the back is bent forward [rad].</param>
    /// <param name="thighL">Where each piece of a limb points, in its own axes.</param>
    public static Vec3[] Pose(double s, Vec3 pelvis, Mat3 turn, double bow, Vec3 thighL, Vec3 thighR, Vec3 shinL, Vec3 shinR, Vec3 armL, Vec3 armR, Vec3 foreL, Vec3 foreR)
    {
        var l = new Vec3[Count];
        var waist = new Vec3(0, 0, 0.12);
        Mat3 back = Mat3.FromYawPitchRoll(0, bow, 0);
        l[HipL] = new Vec3(0, 0.09, 0);
        l[HipR] = new Vec3(0, -0.09, 0);
        l[Waist] = waist;
        l[Neck] = waist + back * new Vec3(0, 0, 0.38);
        l[ShoulderL] = waist + back * new Vec3(0, 0.17, 0.33);
        l[ShoulderR] = waist + back * new Vec3(0, -0.17, 0.33);
        l[Head] = waist + back * new Vec3(0.02, 0, 0.54);
        l[ElbowL] = l[ShoulderL] + armL.Normalized() * 0.29;
        l[ElbowR] = l[ShoulderR] + armR.Normalized() * 0.29;
        l[HandL] = l[ElbowL] + foreL.Normalized() * 0.30;
        l[HandR] = l[ElbowR] + foreR.Normalized() * 0.30;
        l[KneeL] = l[HipL] + thighL.Normalized() * 0.42;
        l[KneeR] = l[HipR] + thighR.Normalized() * 0.42;
        l[AnkleL] = l[KneeL] + shinL.Normalized() * 0.41;
        l[AnkleR] = l[KneeR] + shinR.Normalized() * 0.41;
        for (int i = 0; i < Count; i++) l[i] = pelvis + turn * (l[i] * s);
        return l;
    }

    // ---------------------------------------------------------------- how it falls

    /// <summary>Lets it fall until it lies.</summary>
    public void Settle(Terrain ter, IReadOnlyList<Remains> others, int most = 330)
    {
        LookAround(ter, 0.5);
        var near = new List<Remains>();
        foreach (Remains o in others) if ((o.Middle - Middle).Length < o.Reach + Reach + 0.5) near.Add(o);
        Asleep = false;
        for (int i = 0; i < most && !Asleep; i++) Step(ter, near, null, fixedOthers: true);
        Asleep = true;
        Moved = false;
        for (int i = 0; i < Count; i++) _was[i] = _p[i];
    }

    /// <summary>Where it was when <see cref="LookAround"/> looked.</summary>
    internal Vec3 LookedFrom { get; private set; }

    /// <summary>What stands within reach of it.</summary>
    internal void LookAround(Terrain ter, double margin)
    {
        LookedFrom = Middle;
        Around.Clear();
        double r = Reach + margin;
        ter.Near(new Aabb(Middle.X - r, Middle.Y - r, Middle.Z - r, Middle.X + r, Middle.Y + r, Middle.Z + r), Around);
        Around.RemoveAll(q => q.Porous || q.Material == Materials.Unknown || q.Kind == "ceiling");
    }

    /// <summary>Something that shoves: a sphere on it is pushed out of the shape.</summary>
    internal readonly record struct Pusher(Vec3 Middle, double Reach, Mat3 Turn, IReadOnlyList<Robots.Locomotion.BodyPart> Parts);

    /// <summary>One <see cref="Dt"/>.</summary>
    internal void Step(Terrain ter, IReadOnlyList<Remains> others, IReadOnlyList<Pusher>? pushers, bool fixedOthers = false)
    {
        Given = Vec3.Zero;
        for (int i = 0; i < Count; i++)
        {
            Vec3 v = (_p[i] - _was[i]) * Damp;
            if (v.Length > TopSpeed * Dt) v *= TopSpeed * Dt / v.Length;
            _was[i] = _p[i];
            _p[i] = _p[i] + v - new Vec3(0, 0, G * Dt * Dt);
        }
        for (int k = 0; k < Rounds; k++)
        {
            Hold();
            if (pushers is not null) foreach (Pusher q in pushers) Yield(q);
            foreach (Remains o in others) if (!ReferenceEquals(o, this) && (o.Middle - Middle).Length < o.Reach + Reach) Against(o, fixedOthers);
            for (int i = 0; i < Count; i++) Collide(ter, i, i, Radii[i]);
            foreach (var (a, b, r) in Bones) if (a != Waist) Collide(ter, a, b, r);
        }
        double most = 0;
        for (int i = 0; i < Count; i++) most = Math.Max(most, (_p[i] - _was[i]).Length);
        _still = most < 0.0004 ? _still + 1 : 0;
        if (_still >= 20) Asleep = true;
        Version++;
        Elsewhere(Asleep ? 0.02 : 0.08);
        Measure();
    }

    internal void Wake() => (Asleep, _still) = (false, 0);

    /// <summary>It stays as it is now.</summary>
    internal void Rest()
    {
        Asleep = true;
        Elsewhere(0.02);
        _p.CopyTo(_was, 0);
    }

    /// <summary>How many places it has lain in: what sensors saw of it before the last change is out of date.</summary>
    public int Place { get; private set; }
    private Vec3[]? _lay;

    /// <summary>Any part of it that is not where it was makes another place (an arm that was flung is one).</summary>
    private void Elsewhere(double least)
    {
        bool moved = _lay is null;
        for (int i = 0; i < Count && !moved; i++) moved = (_p[i] - _lay![i]).Length >= least;
        if (!moved) return;
        _p.CopyTo(_lay ??= new Vec3[Count], 0);
        Place++;
    }

    /// <summary>A blow to one point: a velocity change [m/s].</summary>
    internal void Jolt(int i, Vec3 dv)
    {
        _was[i] -= dv * Dt;
        Wake();
        Moved = true;
    }

    /// <summary>It is held in a pose.</summary>
    internal void Stand(Vec3[] at)
    {
        at.CopyTo(_p, 0);
        at.CopyTo(_was, 0);
        Version++;
        Measure();
    }

    /// <summary>Puts it where it lay the last time.</summary>
    internal void Put(IReadOnlyList<double> at)
    {
        for (int i = 0; i < Count; i++) _p[i] = _was[i] = new Vec3(at[3 * i], at[3 * i + 1], at[3 * i + 2]);
        Moved = true;
        Version++;
        Dry();
        Measure();
    }

    private void Measure()
    {
        Vec3 m = Vec3.Zero;
        foreach (Vec3 p in _p) m += p;
        Middle = m * (1.0 / Count);
        double r = 0;
        foreach (Vec3 p in _p) r = Math.Max(r, (p - Middle).Length);
        Reach = r + 0.2; // (feet, a helmet)
    }

    /// <summary>Bones keep their length, joints bend only so far.</summary>
    private void Hold()
    {
        double s = Look.Scale;
        foreach (var (a, b, least, most) in Links)
        {
            Vec3 d = _p[b] - _p[a];
            double l = d.Length, want = MathUtil.Clamp(l, least * s, most * s);
            if (l == want || l < 1e-9) continue;
            Vec3 c = d * ((l - want) / l);
            double u = Share(a, b);
            _p[a] += c * u;
            _p[b] -= c * (1 - u);
        }
        if (_stiff > 0)
            for (int i = 0; i < Dried.Length; i++)
            {
                var (a, b) = Dried[i];
                Vec3 d = _p[b] - _p[a];
                double l = d.Length;
                if (l < 1e-9) continue;
                Vec3 c = d * (0.024 * _stiff * (l - _dry[i]) / l);
                double u = Share(a, b);
                _p[a] += c * u;
                _p[b] -= c * (1 - u);
            }
        Vec3 hips = (_p[HipL] + _p[HipR]) * 0.5, front = Vec3.Cross(_p[HipL] - _p[HipR], _p[Waist] - hips).Normalized();
        for (int i = 0; i < 2; i++)
        {
            int hip = HipL + i, knee = KneeL + i, ankle = AnkleL + i;
            // a knee does not bend forwards, and a leg does not go far back
            double wrong = -Vec3.Dot(_p[knee] - (_p[hip] + _p[ankle]) * 0.5, front);
            if (wrong > 0) { Vec3 c = front * (0.4 * wrong); _p[knee] += c; _p[hip] -= c * 0.5; _p[ankle] -= c * 0.5; }
            double behind = -Vec3.Dot(_p[knee] - _p[hip], front) - 0.16 * s;
            if (behind > 0) { Vec3 c = front * (0.4 * behind); _p[knee] += c; _p[hip] -= c; }
        }
        Vec3 chest = Vec3.Cross(_p[ShoulderL] - _p[ShoulderR], _p[Neck] - _p[Waist]).Normalized();
        for (int i = 0; i < 2; i++)
        {
            int shoulder = ShoulderL + i, elbow = ElbowL + i, hand = HandL + i;
            double wrong = Vec3.Dot(_p[elbow] - (_p[shoulder] + _p[hand]) * 0.5, chest);
            if (wrong > 0) { Vec3 c = chest * (0.12 * wrong); _p[elbow] -= c; _p[shoulder] += c * 0.5; _p[hand] += c * 0.5; }
            double behind = -Vec3.Dot(_p[elbow] - _p[shoulder], chest) - 0.17 * s;
            if (behind > 0) { Vec3 c = chest * (0.4 * behind); _p[elbow] += c; _p[shoulder] -= c; }
        }
        double nape = -Vec3.Dot(_p[Head] - _p[Neck], chest) - 0.09 * s;
        if (nape > 0) { Vec3 c = chest * (0.4 * nape); _p[Head] += c; _p[Neck] -= c; }
    }

    /// <summary>Moves a point, or the middle between two, by so much.</summary>
    private void Give(int a, int b, Vec3 by)
    {
        if (a == b) { _p[a] += by; return; }
        double u = 2 * Share(a, b);
        _p[a] += by * u;
        _p[b] += by * (2 - u);
    }

    /// <summary>A sphere at point <paramref name="a"/>, or halfway to <paramref name="b"/>, stays out of what is solid.</summary>
    private void Collide(Terrain ter, int a, int b, double r)
    {
        Vec3 p = (_p[a] + _p[b]) * 0.5, was = (_was[a] + _was[b]) * 0.5;
        void Move(Vec3 n, double depth)
        {
            Vec3 by = n * depth, slid = p + by - was;
            slid -= n * Vec3.Dot(slid, n);
            double l = slid.Length;
            if (l > 1e-12) by -= slid * Math.Min(1, Friction * depth / l);
            Give(a, b, by);
            p += by;
        }
        double floor = ter.Height(p.X, p.Y) + r - p.Z;
        if (floor > 0) Move(Vec3.UnitZ, Math.Min(floor, 0.05));
        foreach (Prim q in Around)
        {
            Aabb o = q.Bounds;
            if (p.X + r < o.X0 || p.X - r > o.X1 || p.Y + r < o.Y0 || p.Y - r > o.Y1 || p.Z + r < o.Z0 || p.Z - r > o.Z1) continue;
            double depth;
            Vec3 n;
            if (q.Type == PrimType.Box)
            {
                depth = InBox(q.Rotation.TransposeMultiply(p - q.Center), q.HalfExtents, r, out n);
                n = q.Rotation * n;
            }
            else depth = q.Type == PrimType.Chunk ? InChunk(p - q.Center, q.Faces, r, out n) : InRod(p, q.Center, q.Axis, q.HalfLength, q.Radius, r, out n);
            if (depth > 0) Move(n, Math.Min(depth, 0.05));
        }
    }

    /// <summary>How deep a sphere of radius <paramref name="r"/> is in a box, and which way is out; 0: it is not.</summary>
    private static double InBox(Vec3 l, Vec3 e, double r, out Vec3 n)
    {
        n = Vec3.UnitZ;
        var c = new Vec3(MathUtil.Clamp(l.X, -e.X, e.X), MathUtil.Clamp(l.Y, -e.Y, e.Y), MathUtil.Clamp(l.Z, -e.Z, e.Z));
        Vec3 d = l - c;
        double far = d.Length;
        if (far >= r) return 0;
        if (far > 1e-9) { n = d * (1 / far); return r - far; }
        double x = e.X - Math.Abs(l.X), y = e.Y - Math.Abs(l.Y), z = e.Z - Math.Abs(l.Z);
        if (x < y && x < z) { n = new Vec3(MathUtil.SignOrOne(l.X), 0, 0); return x + r; }
        if (y < z) { n = new Vec3(0, MathUtil.SignOrOne(l.Y), 0); return y + r; }
        n = new Vec3(0, 0, MathUtil.SignOrOne(l.Z));
        return z + r;
    }

    private static double InRod(Vec3 p, Vec3 middle, Vec3 axis, double half, double radius, double r, out Vec3 n)
    {
        Vec3 d = p - middle;
        double along = Vec3.Dot(d, axis);
        Vec3 side = d - axis * along;
        double off = side.Length;
        Vec3 outward = off > 1e-9 ? side * (1 / off) : MathUtil.Hypot(axis.X, axis.Y) > 0.5 ? Vec3.UnitZ : Vec3.UnitX;
        double end = Math.Abs(along) - half, wall = off - radius;
        n = outward;
        if (end >= r || wall >= r) return 0;
        if (end <= 0 && wall <= 0)
        {
            if (end > wall) n = axis * MathUtil.SignOrOne(along);
            return r - Math.Max(end, wall);
        }
        Vec3 away = axis * (MathUtil.SignOrOne(along) * Math.Max(end, 0)) + outward * Math.Max(wall, 0);
        double far = away.Length;
        if (far >= r) return 0;
        n = away * (1 / far);
        return r - far;
    }

    private static double InChunk(Vec3 l, (Vec3 Normal, double Distance)[] faces, double r, out Vec3 n)
    {
        n = Vec3.UnitZ;
        double least = double.MaxValue;
        foreach (var (fn, fd) in faces)
        {
            double depth = fd + r - Vec3.Dot(fn, l);
            if (depth <= 0) return 0;
            if (depth < least) (least, n) = (depth, fn);
        }
        return faces.Length == 0 ? 0 : least;
    }

    /// <summary>It gives way to a unit or a machine.</summary>
    private void Yield(in Pusher q)
    {
        if ((q.Middle - Middle).Length > q.Reach + Reach) return;
        for (int i = 0; i < Count; i++) Out(q, i, i, Radii[i]);
        foreach (var (a, b, r) in Bones) if (a != Waist) Out(q, a, b, r);
    }

    /// <summary>Whether it is in the way of something (while it sleeps).</summary>
    internal bool Touched(in Pusher q)
    {
        for (int i = 0; i < Count; i++) if (Deep(q, _p[i], Radii[i])) return true;
        foreach (var (a, b, r) in Bones) if (a != Waist && Deep(q, (_p[a] + _p[b]) * 0.5, r)) return true;
        return false;
    }

    private static bool Deep(in Pusher q, Vec3 p, double r)
    {
        const double least = 0.002;
        Vec3 to = p - q.Middle;
        if (to.Length > q.Reach + r) return false;
        Vec3 l = q.Turn.TransposeMultiply(to);
        foreach (Robots.Locomotion.BodyPart s in q.Parts)
        {
            Vec3 along = s.B - s.A;
            double length = along.Length;
            if (s.Shape == Robots.Locomotion.PartShape.Box ? InBox(l - s.A, s.Size * 0.5, r, out _) > least
                : length > 1e-6 && InRod(l, (s.A + s.B) * 0.5, along * (1 / length), length / 2, s.Radius, r, out _) > least) return true;
        }
        return false;
    }

    private void Out(in Pusher q, int a, int b, double r)
    {
        Vec3 p = (_p[a] + _p[b]) * 0.5;
        Vec3 to = p - q.Middle;
        if (to.Length > q.Reach + r) return;
        Vec3 l = q.Turn.TransposeMultiply(to);
        foreach (Robots.Locomotion.BodyPart s in q.Parts)
        {
            double depth;
            Vec3 n;
            if (s.Shape == Robots.Locomotion.PartShape.Box) depth = InBox(l - s.A, s.Size * 0.5, r, out n);
            else
            {
                Vec3 along = s.B - s.A;
                double length = along.Length;
                if (length < 1e-6) continue;
                depth = InRod(l, (s.A + s.B) * 0.5, along * (1 / length), length / 2, s.Radius, r, out n);
            }
            if (depth <= 0) continue;
            n = q.Turn * n;
            // never down into the floor: aside
            if (n.Z < 0.1)
            {
                n = new Vec3(n.X, n.Y, 0);
                if (n.Length < 0.3) n = new Vec3(to.X, to.Y, 0);
                n = n.Length > 1e-6 ? n.Normalized() : Vec3.UnitX;
            }
            Vec3 by = n * Math.Min(depth, 0.02);
            Give(a, b, by);
            Given += a == b ? by : by * 2;
            l += q.Turn.TransposeMultiply(by);
        }
    }

    /// <summary>One lies on the other.</summary>
    private void Against(Remains o, bool stays)
    {
        for (int i = 0; i < Count; i++)
        {
            double r = Radii[i];
            if ((_p[i] - o.Middle).Length > o.Reach + r) continue;
            foreach (var (a, b, thick) in Bones)
            {
                Vec3 along = o._p[b] - o._p[a], d = _p[i] - o._p[a];
                double u = MathUtil.Clamp(Vec3.Dot(d, along) / Math.Max(1e-9, Vec3.Dot(along, along)), 0, 1);
                Vec3 away = d - along * u;
                double far = away.Length, depth = r + thick - far;
                if (depth <= 0 || far < 1e-6) continue;
                Vec3 n = away * (1 / far), by = n * Math.Min(depth, 0.03);
                double mine = stays ? 1 : 0.5;
                _p[i] += by * mine;
                Vec3 slid = _p[i] - _was[i];
                slid -= n * Vec3.Dot(slid, n);
                if (slid.Length > 1e-12) _p[i] -= slid * Math.Min(1, Friction * depth / slid.Length);
                if (stays) continue;
                if (o.Asleep) { if (depth < 0.004) continue; o.Wake(); o.Moved = true; o.TouchedAt = TouchedAt; }
                o._p[a] -= by * (0.5 * (1 - u));
                o._p[b] -= by * (0.5 * u);
            }
        }
    }

    /// <summary>The bones as lines with a thickness (for what they cover).</summary>
    internal IEnumerable<(Vec3 A, Vec3 B, double Radius)> Lines()
    {
        foreach (var (a, b, r) in Bones) yield return (_p[a], _p[b], r);
        yield return (_p[Head], _p[Head], Radii[Head]);
    }

    /// <summary>The point nearest to a line of fire within <paramref name="within"/> of it, or -1.</summary>
    internal int On(Vec3 from, Vec3 dir, double most, double within)
    {
        int best = -1;
        for (int i = 0; i < Count; i++)
        {
            Vec3 d = _p[i] - from;
            double along = Vec3.Dot(d, dir), off = (d - dir * along).Length;
            if (along > 0 && along < most + within && off < within) (best, within) = (i, off);
        }
        return best;
    }
}
