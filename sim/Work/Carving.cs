using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Work;

/// <summary>A board, a post, a plate of something that is being cut up: a box with any attitude (a round one: its axis is z).</summary>
internal sealed class Shard
{
    public int Id, Prim, Material;
    public Vec3 At, Half;
    public Mat3 Turn;
    public bool Round, Ring;
    /// <summary>It stood on the floor, by itself or on what did, and how far the middle of that was from going over [m].</summary>
    public bool Stood;
    public double Margin;

    public Vec3 Axis(int k) => k == 0 ? Turn * Vec3.UnitX : k == 1 ? Turn * Vec3.UnitY : Turn * Vec3.UnitZ;
    public double Size(int k) => k == 0 ? Half.X : k == 1 ? Half.Y : Half.Z;
    /// <summary>Which of its axes is the longest one.</summary>
    public int Along => Half.Z >= Half.X && Half.Z >= Half.Y ? 2 : Half.X >= Half.Y ? 0 : 1;
    /// <summary>Half of its second longest side [m].</summary>
    public double Across { get { int a = Along; return Math.Max(Size((a + 1) % 3), Size((a + 2) % 3)); } }
    /// <summary>Shears get round it: a leg, a rail, a post.</summary>
    public bool Thin => !Ring && Across <= Carving.ThinHalf && Size(Along) > Math.Max(0.04, 1.5 * Across);
    public Vec3 Corner(int i) => At + Turn * new Vec3((i & 1) == 0 ? -Half.X : Half.X, (i & 2) == 0 ? -Half.Y : Half.Y, (i & 4) == 0 ? -Half.Z : Half.Z);

    /// <summary>Where a line goes in and out of it (null: past it), with this much added all round.</summary>
    public (double In, double Out)? Pierced(Vec3 o, Vec3 d, double grow)
    {
        Vec3 l = Turn.TransposeMultiply(o - At), v = Turn.TransposeMultiply(d);
        double a = double.NegativeInfinity, b = double.PositiveInfinity;
        for (int k = 0; k < 3; k++)
        {
            double p = k == 0 ? l.X : k == 1 ? l.Y : l.Z, q = k == 0 ? v.X : k == 1 ? v.Y : v.Z, h = Size(k) + grow;
            if (Math.Abs(q) < 1e-9) { if (Math.Abs(p) > h) return null; continue; }
            double t0 = (-h - p) / q, t1 = (h - p) / q;
            (a, b) = (Math.Max(a, Math.Min(t0, t1)), Math.Min(b, Math.Max(t0, t1)));
        }
        return a <= b ? (a, b) : null;
    }
}

/// <summary>
/// A piece of furniture that saws and shears get at. It is what holds together: boards and posts that touch. A cut parts some of them; what
/// no longer stands on the floor comes down and goes to pieces, and what stands but has lost a leg goes over. Every cut is kept, and doing
/// them again gives the same thing.
/// </summary>
internal sealed class Carving
{
    public const double ThinHalf = 0.026;
    /// <summary>What still stands, and what lies about.</summary>
    public const string Standing = "furniture", Scrap = "scrap";
    // (what blades part has to be further apart than what still touches)
    private const double Touching = 0.012, OnFloor = 0.03, Steady = 0.03, Tall = 1.1, Tile = 0.48, Gap = 0.02, Sliver = 0.015, G = 9.81;

    /// <summary>On its way down, turning on to its flat side.</summary>
    private sealed record Falling(int Prim, bool Round, Vec3 From, Vec3 To, Mat3 Turn, Vec3 About, double Angle, double Since, double Long);
    /// <summary>What goes over: the shapes as they stood, and the edge they go over.</summary>
    private sealed class Tipping
    {
        public required List<(Shard S, Vec3 At, Mat3 Turn)> Was;
        public required Vec3 Pivot, Axis;
        public double High, Angle, Speed;
    }

    private readonly Terrain _t;
    private readonly Func<double> _now;
    private readonly List<Falling> _falling = new();
    private readonly List<Tipping> _tipping = new();
    private readonly List<(int Prim, Vec3 At, Mat3 Turn)> _was = new();
    private int _next;

    public int Index { get; }
    public Furnishing Of { get; }
    public List<Shard> Shards { get; } = new();
    /// <summary>All that was done to it, eight numbers for each cut.</summary>
    public List<double> Done { get; } = new();
    /// <summary>The shapes that came of it: pieces that stand, and scrap.</summary>
    public List<int> Made { get; } = new();
    public bool Moves => _falling.Count + _tipping.Count > 0;
    /// <summary>Some of it is going over.</summary>
    public bool Moving => _tipping.Count > 0;
    /// <summary>Something of it hit the floor: where, how hard (0..1), and whether that was something big.</summary>
    public Action<Vec3, double, bool>? Landed { get; init; }
    /// <summary>What fell last came from between here, and was this heavy [kg, roughly].</summary>
    public Action<Vec3, Vec3, double>? Fell { get; init; }

    public Carving(Terrain t, int index, Furnishing of, Func<double> now)
    {
        (_t, Index, Of, _now) = (t, index, of, now);
        for (int i = of.First; i < of.First + of.Count; i++)
        {
            Prim p = t.Prims[i];
            if (p.Type is not (PrimType.Box or PrimType.Cylinder or PrimType.Ring) || p.Center.Z < -1) continue;
            bool box = p.Type == PrimType.Box;
            Shards.Add(new Shard
            {
                Id = _next++, Prim = i, Material = p.Material, At = p.Center, Turn = box ? p.Rotation : AlongZ(p.Axis), Round = !box, Ring = p.Type == PrimType.Ring,
                Half = box ? p.HalfExtents : new Vec3(p.Radius, p.Radius, p.HalfLength),
            });
        }
        foreach (Shard s in Shards) _was.Add((s.Prim, s.At, s.Turn));
        Remember();
    }

    public bool Owns(int prim)
    {
        if (prim >= Of.First && prim < Of.First + Of.Count) return true;
        return Made.Contains(prim);
    }

    public Shard? Find(int id) => Shards.Find(s => s.Id == id);

    private static Mat3 AlongZ(Vec3 z)
    {
        Vec3 x = (Math.Abs(z.X) < 0.8 ? Vec3.UnitX - z * z.X : Vec3.UnitY - z * z.Y).Normalized(), y = Vec3.Cross(z, x);
        return new Mat3(x.X, y.X, z.X, x.Y, y.Y, z.Y, x.Z, y.Z, z.Z);
    }

    // ---------------------------------------------------------------- cuts

    /// <summary>All that is inside this upright box comes out.</summary>
    public void Window(Vec3 middle, double yaw, Vec3 half)
    {
        Settle();
        Done.AddRange(new[] { 0, middle.X, middle.Y, middle.Z, yaw, half.X, half.Y, half.Z });
        Mat3 r = Mat3.FromYawPitchRoll(yaw, 0, 0);
        var loose = new List<Shard>();
        foreach (Shard s in Shards.ToArray())
        {
            Vec3 c = r.TransposeMultiply(s.At - middle);
            if (s.Round && !s.Ring && s.Across <= 0.06) Clip(s, r.TransposeMultiply(s.Axis(2)), c, half, loose);
            else if (!s.Round && Square(r, s) is { } to) Split(s, r, c, to, half, loose);
            else if (Reaches(s, r, middle, half)) { Shards.Remove(s); loose.Add(s); }
        }
        foreach (Shard s in loose) Drop(s);
        Weigh();
    }

    /// <summary>Shears close on one of its thin parts, so far along it from its middle [m].</summary>
    public void Snip(int id, double at)
    {
        Settle();
        Done.AddRange(new[] { 1, id, at, 0, 0, 0, 0, 0 });
        if (Find(id) is not { } s) return;
        int k = s.Along;
        double h = s.Size(k);
        at = Math.Clamp(at, -h + 0.01, h - 0.01);
        Shards.Remove(s);
        foreach (var (a, b) in new[] { (-h, at - Gap / 2), (at + Gap / 2, h) }) if (b - a > 0.03) Part(s, k, a, b);
        Put(s.Prim);
        Weigh();
    }

    /// <summary>What this belongs to goes to pieces.</summary>
    public void Break(int id)
    {
        Done.AddRange(new[] { 2, id, 0, 0, 0, 0, 0, 0.0 });
        if (Find(id) is not { } s) return;
        List<Shard> all = _tipping.Find(t => t.Was.Exists(w => w.S == s))?.Was.ConvertAll(w => w.S) ?? Groups().Find(g => g.Contains(s))!;
        _tipping.RemoveAll(t => t.Was.Exists(w => w.S == s));
        Collapse(all);
        Remember();
    }

    /// <summary>The same cuts as before, one after the other, and everything lies where it came to lie.</summary>
    public void Again(IReadOnlyList<double> done)
    {
        for (int i = 0; i + 8 <= done.Count; i += 8)
        {
            int id = (int)Math.Round(done[i + 1]);
            if (done[i] == 0) Window(new Vec3(done[i + 1], done[i + 2], done[i + 3]), done[i + 4], new Vec3(done[i + 5], done[i + 6], done[i + 7]));
            else if (done[i] == 1) Snip(id, done[i + 2]);
            else Break(id);
        }
        Settle();
        Step(double.PositiveInfinity, 0, null);
    }

    /// <summary>It is whole again (the test lab).</summary>
    public void Restore()
    {
        _falling.Clear();
        _tipping.Clear();
        foreach (int i in Made) Put(i);
        Made.Clear();
        Done.Clear();
        foreach (var (i, at, turn) in _was) if (_t.Prims[i].Type == PrimType.Box) _t.PosePrim(i, at, turn); else _t.TurnPrim(i, at, turn * Vec3.UnitZ);
    }

    private void Put(int prim) => _t.MovePrim(prim, _t.Prims[prim].Center with { Z = -12 });

    /// <summary>A length of it, along one of its axes, as a piece of its own.</summary>
    private Shard Part(Shard s, int k, double a, double b)
    {
        Vec3 half = s.Half, at = s.At + s.Axis(k) * ((a + b) / 2);
        double h = (b - a) / 2;
        half = k == 0 ? half with { X = h } : k == 1 ? half with { Y = h } : half with { Z = h };
        return Make(s, at, half);
    }

    private Shard Make(Shard s, Vec3 at, Vec3 half)
    {
        var n = new Shard { Id = _next++, Material = s.Material, At = at, Half = half, Turn = s.Turn, Round = s.Round, Stood = s.Stood, Margin = s.Margin };
        n.Prim = s.Round ? _t.AddCylinder(at, s.Axis(2), half.X, 2 * half.Z, s.Material, Standing) : _t.AddBox(at, half * 2, s.Turn, s.Material, Standing);
        Made.Add(n.Prim);
        Shards.Add(n);
        return n;
    }

    /// <summary>A rod: what of it is outside stays.</summary>
    private void Clip(Shard s, Vec3 way, Vec3 c, Vec3 half, List<Shard> loose)
    {
        double a = -s.Half.Z, b = s.Half.Z;
        for (int k = 0; k < 3; k++)
        {
            double p = k == 0 ? c.X : k == 1 ? c.Y : c.Z, q = k == 0 ? way.X : k == 1 ? way.Y : way.Z, h = k == 0 ? half.X : k == 1 ? half.Y : half.Z;
            if (Math.Abs(q) < 1e-6) { if (Math.Abs(p) > h) return; continue; }
            double t0 = (-h - p) / q, t1 = (h - p) / q;
            (a, b) = (Math.Max(a, Math.Min(t0, t1)), Math.Min(b, Math.Max(t0, t1)));
        }
        if (b - a < 0.01) return;
        if (a + s.Half.Z < 0.03) a = -s.Half.Z;
        if (s.Half.Z - b < 0.03) b = s.Half.Z;
        Shards.Remove(s);
        if (a > -s.Half.Z) Part(s, 2, -s.Half.Z, a);
        if (b < s.Half.Z) Part(s, 2, b, s.Half.Z);
        loose.Add(new Shard { Id = _next++, Prim = s.Prim, Material = s.Material, Turn = s.Turn, Round = true, At = s.At + s.Axis(2) * ((a + b) / 2), Half = s.Half with { Z = (b - a) / 2 } });
    }

    /// <summary>Which of its axes lies along which one of the frame (null: it stands askew in it).</summary>
    private static int[]? Square(Mat3 r, Shard s)
    {
        var to = new int[3];
        int seen = 0;
        for (int k = 0; k < 3; k++)
        {
            Vec3 a = r.TransposeMultiply(s.Axis(k));
            to[k] = Math.Abs(a.X) > 0.975 ? 0 : Math.Abs(a.Y) > 0.975 ? 1 : Math.Abs(a.Z) > 0.975 ? 2 : -1;
            if (to[k] < 0) return null;
            seen |= 1 << to[k];
        }
        return seen == 7 ? to : null;
    }

    /// <summary>A box that stands square to the cut: up to six pieces round it stay.</summary>
    private void Split(Shard s, Mat3 r, Vec3 c, int[] to, Vec3 half, List<Shard> loose)
    {
        // in its own axes, from its middle
        var lo = new double[3];
        var hi = new double[3];
        for (int k = 0; k < 3; k++)
        {
            double p = to[k] == 0 ? c.X : to[k] == 1 ? c.Y : c.Z, w = to[k] == 0 ? half.X : to[k] == 1 ? half.Y : half.Z;
            Vec3 a = r.TransposeMultiply(s.Axis(k));
            double sign = Math.Sign(to[k] == 0 ? a.X : to[k] == 1 ? a.Y : a.Z), x = (-w - p) * sign, y = (w - p) * sign, h = s.Size(k);
            (lo[k], hi[k]) = (Math.Max(-h, Math.Min(x, y)), Math.Min(h, Math.Max(x, y)));
            if (hi[k] - lo[k] < Math.Min(0.004, h)) return;
            if (lo[k] + h < Sliver) lo[k] = -h;
            if (h - hi[k] < Sliver) hi[k] = h;
        }
        Shards.Remove(s);
        double[] l = { -s.Half.X, -s.Half.Y, -s.Half.Z }, u = { s.Half.X, s.Half.Y, s.Half.Z };
        // (level pieces last: what stands beside the cut stays in one piece from the floor to the top)
        for (int k = 0; k < 3; k++)
        {
            if (lo[k] > l[k]) { var e = (double[])u.Clone(); e[k] = lo[k]; Box(s, l, e); l[k] = lo[k]; }
            if (hi[k] < u[k]) { var b = (double[])l.Clone(); b[k] = hi[k]; Box(s, b, u); u[k] = hi[k]; }
        }
        loose.Add(new Shard { Id = _next++, Prim = s.Prim, Material = s.Material, Turn = s.Turn, At = s.At + s.Turn * (new Vec3(l[0] + u[0], l[1] + u[1], l[2] + u[2]) * 0.5), Half = new Vec3(u[0] - l[0], u[1] - l[1], u[2] - l[2]) * 0.5 });
    }

    private void Box(Shard s, double[] l, double[] u) => Make(s, s.At + s.Turn * (new Vec3(l[0] + u[0], l[1] + u[1], l[2] + u[2]) * 0.5), new Vec3(u[0] - l[0], u[1] - l[1], u[2] - l[2]) * 0.5);

    /// <summary>Some of it, more than an edge, is in there.</summary>
    private static bool Reaches(Shard s, Mat3 r, Vec3 middle, Vec3 half)
    {
        const double edge = 0.04;
        for (int i = -3; i <= 3; i++)
            for (int j = -3; j <= 3; j++)
                for (int k = -3; k <= 3; k++)
                {
                    Vec3 p = r.TransposeMultiply(s.At + s.Turn * new Vec3(i / 3.0 * s.Half.X, j / 3.0 * s.Half.Y, k / 3.0 * s.Half.Z) - middle);
                    if (Math.Abs(p.X) < half.X - edge && Math.Abs(p.Y) < half.Y && Math.Abs(p.Z) < half.Z - edge) return true;
                }
        return false;
    }

    // ---------------------------------------------------------------- what holds

    /// <summary>What hangs together.</summary>
    public List<List<Shard>> Groups()
    {
        int n = Shards.Count;
        var of = new int[n];
        for (int i = 0; i < n; i++) of[i] = i;
        int Root(int i) { while (of[i] != i) i = of[i] = of[of[i]]; return i; }
        for (int i = 0; i < n; i++)
            for (int k = i + 1; k < n; k++)
                if (Root(i) != Root(k) && Touch(Shards[i], Shards[k])) of[Root(k)] = Root(i);
        var l = new List<List<Shard>>();
        var at = new int[n];
        Array.Fill(at, -1);
        for (int i = 0; i < n; i++)
        {
            int r = Root(i);
            if (at[r] < 0) { at[r] = l.Count; l.Add(new List<Shard>()); }
            l[at[r]].Add(Shards[i]);
        }
        return l;
    }

    /// <summary>Two boxes are no further apart than a gap one does not see: no axis parts them.</summary>
    private static bool Touch(Shard a, Shard b)
    {
        Vec3 d = b.At - a.At;
        if (d.Length > a.Half.Length + b.Half.Length + Touching) return false;
        Span<Vec3> x = stackalloc Vec3[6];
        for (int k = 0; k < 3; k++) (x[k], x[3 + k]) = (a.Axis(k), b.Axis(k));
        for (int i = 0; i < 6; i++) if (Parts(x[i], x)) return false;
        for (int i = 0; i < 3; i++)
            for (int k = 3; k < 6; k++)
                if (Vec3.Cross(x[i], x[k]) is { Length: > 1e-4 } c && Parts(c.Normalized(), x)) return false;
        return true;

        bool Parts(Vec3 n, Span<Vec3> axes)
        {
            double r = Touching;
            for (int k = 0; k < 3; k++) r += a.Size(k) * Math.Abs(Vec3.Dot(axes[k], n)) + b.Size(k) * Math.Abs(Vec3.Dot(axes[3 + k], n));
            return Math.Abs(Vec3.Dot(d, n)) > r;
        }
    }

    /// <summary>Where it stands, and its middle. Null: it does not stand on the floor.</summary>
    private (List<Vec2> Feet, Vec3 Middle)? Stands(List<Shard> g)
    {
        var feet = new List<Vec2>();
        Vec3 sum = Vec3.Zero;
        double mass = 0;
        foreach (Shard s in g)
        {
            double m = Mass(s);
            (sum, mass) = (sum + s.At * m, mass + m);
            for (int i = 0; i < 8; i++) if (s.Corner(i) is var c && c.Z - _t.Height(c.X, c.Y) < OnFloor) feet.Add(new Vec2(c.X, c.Y));
        }
        return feet.Count == 0 ? null : (feet, sum * (1 / mass));
    }

    private static double Mass(Shard s) => 8 * s.Half.X * s.Half.Y * s.Half.Z * (s.Round ? 0.785 : 1) * s.Material switch
    {
        // (steel furniture is mostly hollow)
        Materials.PaintedSteel or Materials.RustySteel => s.Across > 0.05 ? 700 : 5000, Materials.Concrete => 2200, Materials.Wood => 600, _ => 300,
    };

    /// <summary>How far its middle is inside the hull of its feet (negative: outside), and the edge it is nearest to.</summary>
    private static (double Margin, Vec2 A, Vec2 B) Balance(List<Vec2> feet, Vec3 middle)
    {
        var p = new List<Vec2>(feet);
        p.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
        static double Turn(Vec2 o, Vec2 a, Vec2 b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        var hull = new List<Vec2>();
        for (int pass = 0; pass < 2; pass++)
        {
            int start = hull.Count;
            foreach (Vec2 q in p)
            {
                while (hull.Count >= start + 2 && Turn(hull[^2], hull[^1], q) <= 1e-9) hull.RemoveAt(hull.Count - 1);
                hull.Add(q);
            }
            hull.RemoveAt(hull.Count - 1);
            p.Reverse();
        }
        var c = new Vec2(middle.X, middle.Y);
        if (hull.Count < 2)
        {
            Vec2 o = p[0], off = c - o;
            double l = MathUtil.Hypot(off.X, off.Y);
            var side = l > 1e-6 ? new Vec2(-off.Y / l, off.X / l) : new Vec2(1, 0);
            return (-Math.Max(l, 0.001), o, o + side);
        }
        (double, Vec2, Vec2) least = (double.PositiveInfinity, p[0], p[0]);
        for (int i = 0; i < hull.Count; i++)
        {
            Vec2 a = hull[i], b = hull[(i + 1) % hull.Count];
            double l = MathUtil.Hypot(b.X - a.X, b.Y - a.Y);
            if (l > 1e-6 && Turn(a, b, c) / l is var m && m < least.Item1) least = (m, a, b);
        }
        return least;
    }

    private void Remember()
    {
        foreach (List<Shard> g in Groups())
        {
            var on = Stands(g);
            double margin = on is { } o ? Balance(o.Feet, o.Middle).Margin : 0;
            foreach (Shard s in g) (s.Stood, s.Margin) = (on is not null, margin);
        }
    }

    /// <summary>After a cut: what comes down, and what goes over.</summary>
    private void Weigh()
    {
        foreach (List<Shard> g in Groups())
        {
            if (!g.Exists(s => s.Stood)) continue; // (it hangs on a wall)
            if (Stands(g) is not { } on) { Collapse(g); continue; }
            if (g.Count == 1 && g[0].Thin) { Collapse(g); continue; } // (what is left of a leg)
            var (margin, a, b) = Balance(on.Feet, on.Middle);
            if (margin >= Steady || g[0].Margin < Steady && margin > g[0].Margin - 0.01) continue;
            double high = 0;
            foreach (Shard s in g) for (int i = 0; i < 8; i++) high = Math.Max(high, s.Corner(i).Z);
            // (the hull runs round to the left, so that its outside is to the right of the edge)
            _tipping.Add(new Tipping { Was = g.ConvertAll(s => (s, s.At, s.Turn)), Pivot = new Vec3(a.X, a.Y, _t.Height(a.X, a.Y)), Axis = new Vec3(b.X - a.X, b.Y - a.Y, 0).Normalized(), High = high });
        }
        if (_tipping.Count == 0) Remember();
    }

    private void Collapse(List<Shard> g)
    {
        Vec3 lo = new(1e9, 1e9, 1e9), hi = lo * -1;
        double mass = 0;
        foreach (Shard s in g)
        {
            mass += Mass(s);
            for (int i = 0; i < 8; i++)
            {
                Vec3 c = s.Corner(i);
                (lo, hi) = (new Vec3(Math.Min(lo.X, c.X), Math.Min(lo.Y, c.Y), Math.Min(lo.Z, c.Z)), new Vec3(Math.Max(hi.X, c.X), Math.Max(hi.Y, c.Y), Math.Max(hi.Z, c.Z)));
            }
            Shards.Remove(s);
        }
        foreach (Shard s in g) Drop(s);
        Fell?.Invoke(lo, hi, mass);
    }

    // ---------------------------------------------------------------- what comes down

    /// <summary>It goes to pieces that lie flat, none of them longer than one steps over: thin things as they are, bulky ones as the plates they were made of.</summary>
    private void Drop(Shard s)
    {
        Put(s.Prim);
        var rng = new Rng(unchecked(Index * 7919 + s.Id * 104729 + 31));
        int order = 0;
        double a = Math.Min(s.Half.X, Math.Min(s.Half.Y, s.Half.Z));
        bool soft = s.Material is Materials.Dirt or Materials.Foliage or Materials.Rubber;
        if (a <= 0.032 && !s.Ring || soft && !s.Round && a <= 0.06) { Tiles(s.At, s.Turn, s.Half); return; }
        // (six sides, thin; of a big one not every piece is worth a shape)
        const double thin = 0.008;
        for (int k = 0; k < 3; k++)
            foreach (int side in new[] { -1, 1 })
            {
                double h = s.Size(k) * (s.Round && k < 2 ? 0.8 : 1);
                if (s.Ring && k == 2) continue;
                Vec3 half = s.Half * (s.Round ? 0.7 : 1);
                half = k == 0 ? half with { X = thin, Z = s.Half.Z } : k == 1 ? half with { Y = thin, Z = s.Half.Z } : half with { Z = thin };
                Tiles(s.At + s.Axis(k) * (side * (h - thin)), s.Turn, half);
            }

        void Tiles(Vec3 at, Mat3 turn, Vec3 half)
        {
            int nx = Pieces(half.X), ny = Pieces(half.Y), nz = Pieces(half.Z);
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                    for (int k = 0; k < nz; k++)
                    {
                        if (order >= 14) return;
                        var h = new Vec3(half.X / nx, half.Y / ny, half.Z / nz);
                        Vec3 off = new((2 * i + 1 - nx) * h.X, (2 * j + 1 - ny) * h.Y, (2 * k + 1 - nz) * h.Z);
                        Send(at + turn * off, turn, h - new Vec3(h.X > 0.05 ? 0.004 : 0, h.Y > 0.05 ? 0.004 : 0, h.Z > 0.05 ? 0.004 : 0), order++);
                    }
        }
        static int Pieces(double half) => Math.Max(1, (int)Math.Ceiling(2 * half / Tile - 0.1));

        void Send(Vec3 at, Mat3 turn, Vec3 half, int i)
        {
            // on to its flat side, the shorter way round
            Vec3 up = half.X <= half.Y && half.X <= half.Z ? turn * Vec3.UnitX : half.Y <= half.Z ? turn * Vec3.UnitY : turn * Vec3.UnitZ;
            if (s.Round && half.Z > 1.2 * half.X) { up = (Vec3.UnitZ - turn * Vec3.UnitZ * (turn * Vec3.UnitZ).Z); up = up.Length > 0.05 ? up.Normalized() : turn * Vec3.UnitX; }
            if (up.Z < 0) up *= -1;
            Vec3 about = Vec3.Cross(up, Vec3.UnitZ);
            double angle = Math.Atan2(about.Length, up.Z), thick = Math.Min(half.X, Math.Min(half.Y, half.Z)), wide = Math.Min(0.22, 0.7 * Math.Max(half.X, Math.Max(half.Y, half.Z)));
            about = about.Length > 1e-6 ? about.Normalized() : Vec3.UnitX;
            // where there is room for it: not in a wall it stood against
            Vec3 to = at + new Vec3(0.10 * (rng.NextDouble() - 0.5), 0.10 * (rng.NextDouble() - 0.5), 0), front = Mat3.FromYawPitchRoll(Of.Yaw, 0, 0) * Vec3.UnitY;
            for (int k = 0; k <= 4; k++)
            {
                Vec3 q = to + front * (0.07 * k);
                bool wall = false;
                foreach (var (dx, dy) in new[] { (0, 0), (1, 0), (-1, 0), (0, 1), (0, -1) }) wall |= _t.Inside(new Vec3(q.X + dx * wide, q.Y + dy * wide, 0.3), p => p.Kind == "wall");
                if (wall && k < 4) continue;
                to = wall ? to : q;
                break;
            }
            to = to with { Z = _t.Height(to.X, to.Y) + thick + 0.003 * (i % 5) };
            int prim = s.Round && half.Z > 1.2 * half.X ? _t.AddThin(at - turn * Vec3.UnitZ * half.Z, at + turn * Vec3.UnitZ * half.Z, half.X, s.Material, Scrap) : _t.AddGhost(at, half * 2, turn, s.Material, Scrap);
            Made.Add(prim);
            _falling.Add(new Falling(prim, _t.Prims[prim].Type == PrimType.Cylinder, at, to, turn, about, angle, _now(), Math.Max(0.22, Math.Sqrt(Math.Max(0, 2 * (at.Z - to.Z) / G)))));
        }
    }

    /// <summary>Everything that moves is moved on.</summary>
    /// <param name="taken">Somebody stands between these corners: what would come down on them goes to pieces instead (null: nobody).</param>
    public void Step(double time, double dt, Func<Vec3, Vec3, bool>? taken)
    {
        for (int i = _falling.Count - 1; i >= 0; i--)
        {
            Falling f = _falling[i];
            double k = Math.Clamp((time - f.Since) / f.Long, 0, 1);
            Vec3 at = f.From + (f.To - f.From) * k;
            at = at with { Z = f.From.Z + (f.To.Z - f.From.Z) * k * k };
            Mat3 turn = Mat3.FromQuat(Quat.FromAxisAngle(f.About, f.Angle * k)) * f.Turn;
            if (f.Round) _t.TurnPrim(f.Prim, at, turn * Vec3.UnitZ); else _t.PosePrim(f.Prim, at, turn);
            if (k < 1) continue;
            _falling.RemoveAt(i);
            if (dt > 0) Landed?.Invoke(f.To, Math.Clamp(0.25 + 0.5 * (f.From.Z - f.To.Z), 0, 1), false);
        }
        for (int i = _tipping.Count - 1; i >= 0; i--)
        {
            Tipping g = _tipping[i];
            g.Speed += (1.5 * G / Math.Max(0.4, g.High) * Math.Sin(Math.Max(0.12, g.Angle)) + 0.6) * dt;
            bool there = Lean(g, g.Angle + g.Speed * dt);
            Vec3 lo = new(1e9, 1e9, 1e9), hi = lo * -1;
            foreach (var (s, _, _) in g.Was)
                for (int c = 0; c < 8; c++) if (s.Corner(c) is var p) (lo, hi) = (new Vec3(Math.Min(lo.X, p.X), Math.Min(lo.Y, p.Y), 0), new Vec3(Math.Max(hi.X, p.X), Math.Max(hi.Y, p.Y), 0));
            if (taken?.Invoke(lo, hi) == true) { Break(g.Was[0].S.Id); continue; }
            if (there) Down(i);
        }
    }

    /// <summary>Whatever is about to go over has gone over.</summary>
    private void Settle()
    {
        while (_tipping.Count > 0)
        {
            Tipping g = _tipping[^1];
            while (!Lean(g, g.Angle + 0.02)) { }
            Down(_tipping.Count - 1);
        }
    }

    /// <returns>It lies, or leans on a wall.</returns>
    private bool Lean(Tipping g, double angle)
    {
        double before = g.Angle;
        Pose(g, Math.Min(angle, Math.PI / 2));
        if (g.Angle >= Math.PI / 2) return true;
        foreach (var (s, was, turn) in g.Was)
            for (int c = 0; c < 8; c++)
            {
                Vec3 p = s.Corner(c), o = was + turn * s.Turn.TransposeMultiply(p - s.At);
                if (o.Z > OnFloor + 0.02 && p.Z < _t.Height(p.X, p.Y) + 0.004 && p.Z < o.Z || _t.Inside(p, q => q.Kind == "wall") && !_t.Inside(o, q => q.Kind == "wall")) { Pose(g, before); return true; }
            }
        return false;
    }

    private void Pose(Tipping g, double angle)
    {
        g.Angle = angle;
        Mat3 r = Mat3.FromQuat(Quat.FromAxisAngle(g.Axis, angle));
        foreach (var (s, at, turn) in g.Was)
        {
            (s.At, s.Turn) = (g.Pivot + r * (at - g.Pivot), r * turn);
            _t.Prims[s.Prim].Stood ??= turn;
            if (s.Round) _t.TurnPrim(s.Prim, s.At, s.Axis(2)); else _t.PosePrim(s.Prim, s.At, s.Turn);
        }
    }

    /// <summary>It has hit the floor: something tall does not survive that.</summary>
    private void Down(int i)
    {
        Tipping g = _tipping[i];
        _tipping.RemoveAt(i);
        List<Shard> all = g.Was.ConvertAll(w => w.S);
        Vec3 middle = Vec3.Zero;
        foreach (Shard s in all) middle += s.At * (1.0 / all.Count);
        bool big = g.High > Tall;
        Landed?.Invoke(middle with { Z = 0.1 }, big ? 1 : 0.7, big);
        if (big) Collapse(all);
        if (_tipping.Count == 0) Remember();
    }
}
