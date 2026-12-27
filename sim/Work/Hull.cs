using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Work;

/// <summary>The inside of a handful of planes with its corners and edges: what a saw can part anywhere, and what falls and knocks against other things.</summary>
internal sealed class Hull
{
    public required Vec3[] Points { get; init; }
    /// <summary>Outward unit normals and distances from the origin [m].</summary>
    public required (Vec3 Normal, double Distance)[] Faces { get; init; }
    /// <summary>The corners of each face, running round it to the left as seen from outside.</summary>
    public required int[][] Loops { get; init; }
    public required (int A, int B)[] Edges { get; init; }
    /// <summary>The ways its faces look and its edges run, each once whatever its sign.</summary>
    public required Vec3[] Looks { get; init; }
    /// <summary>On long edges and wide faces, where the ground may come up between the corners.</summary>
    public required Vec3[] Between { get; init; }
    public required Vec3[] Runs { get; init; }

    public static Hull Box(Vec3 h)
    {
        var f = new List<(Vec3, List<Vec3>)>();
        for (int k = 0; k < 3; k++)
            foreach (int side in new[] { -1, 1 })
            {
                Vec3 n = Axis(k) * side, a = Axis((k + 1) % 3) * At(h, (k + 1) % 3), b = Axis((k + 2) % 3) * (At(h, (k + 2) % 3) * side), c = n * At(h, k);
                f.Add((n, new List<Vec3> { c - a - b, c + a - b, c + a + b, c - a + b }));
            }
        return From(f);
    }

    /// <summary>A round thing along z, as a prism.</summary>
    public static Hull Prism(double radius, double half, int sides)
    {
        var bottom = new List<Vec3>();
        for (int i = 0; i < sides; i++) bottom.Add(new Vec3(radius * Math.Cos(Math.Tau * (i + 0.5) / sides), radius * Math.Sin(Math.Tau * (i + 0.5) / sides), -half));
        return Pillar(bottom, 2 * half);
    }

    /// <summary>What stands on a flat outline that runs round to the left, so high.</summary>
    public static Hull Pillar(List<Vec3> bottom, double high)
    {
        Vec3 up = new(0, 0, high);
        var f = new List<(Vec3, List<Vec3>)>();
        var top = new List<Vec3>();
        var low = new List<Vec3>(bottom);
        low.Reverse();
        foreach (Vec3 p in bottom) top.Add(p + up);
        f.Add((Vec3.UnitZ, top));
        f.Add((-Vec3.UnitZ, low));
        for (int i = 0; i < bottom.Count; i++)
        {
            Vec3 a = bottom[i], b = bottom[(i + 1) % bottom.Count];
            f.Add((Vec3.Cross(b - a, Vec3.UnitZ).Normalized(), new List<Vec3> { a, b, b + up, a + up }));
        }
        return From(f);
    }

    private static Vec3 Axis(int k) => k == 0 ? Vec3.UnitX : k == 1 ? Vec3.UnitY : Vec3.UnitZ;
    private static double At(Vec3 v, int k) => k == 0 ? v.X : k == 1 ? v.Y : v.Z;

    private static Hull From(List<(Vec3 Normal, List<Vec3> Corners)> faces)
    {
        const double same = 1e-6;
        var p = new List<Vec3>();
        var f = new List<(Vec3, double)>();
        var loops = new List<int[]>();
        var edges = new List<(int, int)>();
        foreach (var (n, c) in faces)
        {
            var loop = new List<int>();
            double d = 0;
            foreach (Vec3 v in c)
            {
                int i = p.FindIndex(q => (q - v).Length < same);
                if (i < 0) { i = p.Count; p.Add(v); }
                if (loop.Count == 0 || loop[^1] != i && loop[0] != i) loop.Add(i);
                d += Vec3.Dot(n, v) / c.Count;
            }
            if (loop.Count < 3) continue;
            f.Add((n, d));
            loops.Add(loop.ToArray());
            for (int i = 0; i < loop.Count; i++)
            {
                int a = loop[i], b = loop[(i + 1) % loop.Count];
                if (!edges.Contains((a, b)) && !edges.Contains((b, a))) edges.Add((a, b));
            }
        }
        static Vec3[] Once(IEnumerable<Vec3> all)
        {
            var l = new List<Vec3>();
            foreach (Vec3 v in all) if (!l.Exists(o => Math.Abs(Vec3.Dot(o, v)) > 0.99999)) l.Add(v);
            return l.ToArray();
        }
        const double wide = 0.22;
        var between = new List<Vec3>();
        foreach (var (a, b) in edges) if ((p[a] - p[b]).Length > wide) between.Add((p[a] + p[b]) * 0.5);
        foreach (int[] l in loops)
        {
            Vec3 mid = Vec3.Zero;
            foreach (int i in l) mid += p[i] * (1.0 / l.Length);
            if (Array.TrueForAll(l, i => (p[i] - mid).Length > 0.5 * wide)) between.Add(mid);
        }
        return new Hull
        {
            Between = between.ToArray(),
            Points = p.ToArray(), Faces = f.ToArray(), Loops = loops.ToArray(), Edges = edges.ToArray(),
            Looks = Once(f.ConvertAll(x => x.Item1)), Runs = Once(edges.ConvertAll(e => (p[e.Item2] - p[e.Item1]).Normalized())),
        };
    }

    /// <summary>What of it is behind a plane: all points with n * p no more than <paramref name="d"/> (null: nothing).</summary>
    public Hull? Behind(Vec3 n, double d)
    {
        const double on = 1e-7;
        double least = double.PositiveInfinity, most = double.NegativeInfinity;
        foreach (Vec3 q in Points) if (Vec3.Dot(n, q) - d is var s) (least, most) = (Math.Min(least, s), Math.Max(most, s));
        if (most <= on) return this;
        if (least >= -on) return null;
        var faces = new List<(Vec3, List<Vec3>)>();
        var cap = new List<Vec3>();
        for (int k = 0; k < Loops.Length; k++)
        {
            int[] loop = Loops[k];
            var kept = new List<Vec3>();
            for (int i = 0; i < loop.Length; i++)
            {
                Vec3 a = Points[loop[i]], b = Points[loop[(i + 1) % loop.Length]];
                double sa = Vec3.Dot(n, a) - d, sb = Vec3.Dot(n, b) - d;
                if (sa <= on) { kept.Add(a); if (sa >= -on) cap.Add(a); }
                if (sa < -on && sb > on || sa > on && sb < -on)
                {
                    Vec3 c = a + (b - a) * (sa / (sa - sb));
                    kept.Add(c);
                    cap.Add(c);
                }
            }
            if (kept.Count >= 3) faces.Add((Faces[k].Normal, kept));
        }
        var round = new List<Vec3>();
        foreach (Vec3 c in cap) if (!round.Exists(o => (o - c).Length < 1e-6)) round.Add(c);
        if (round.Count >= 3)
        {
            Vec3 mid = Vec3.Zero;
            foreach (Vec3 c in round) mid += c * (1.0 / round.Count);
            Vec3 u = (round[0] - mid).Normalized(), v = Vec3.Cross(n, u);
            var turned = round.ConvertAll(c => (Math.Atan2(Vec3.Dot(c - mid, v), Vec3.Dot(c - mid, u)), c));
            turned.Sort((a, b) => a.Item1.CompareTo(b.Item1));
            faces.Add((n, turned.ConvertAll(t => t.c)));
        }
        return faces.Count < 4 ? null : From(faces);
    }

    public Hull Moved(Vec3 by) => new()
    {
        Points = Array.ConvertAll(Points, p => p + by), Faces = Array.ConvertAll(Faces, f => (f.Normal, f.Distance + Vec3.Dot(f.Normal, by))),
        Loops = Loops, Edges = Edges, Looks = Looks, Runs = Runs, Between = Array.ConvertAll(Between, p => p + by),
    };

    /// <summary>Its corners between two corners of a box along the axes.</summary>
    public (Vec3 Lo, Vec3 Hi) Extent()
    {
        Vec3 lo = new(1e9, 1e9, 1e9), hi = lo * -1;
        foreach (Vec3 p in Points) (lo, hi) = (new Vec3(Math.Min(lo.X, p.X), Math.Min(lo.Y, p.Y), Math.Min(lo.Z, p.Z)), new Vec3(Math.Max(hi.X, p.X), Math.Max(hi.Y, p.Y), Math.Max(hi.Z, p.Z)));
        return (lo, hi);
    }

    /// <summary>Its volume [m3], its middle, and the integral of p p^T over it (about the origin).</summary>
    public (double Volume, Vec3 Middle, Mat3 Spread) Weigh()
    {
        double all = 0;
        Vec3 mid = Vec3.Zero;
        double xx = 0, yy = 0, zz = 0, xy = 0, xz = 0, yz = 0;
        foreach (int[] loop in Loops)
            for (int i = 1; i + 1 < loop.Length; i++)
            {
                Vec3 a = Points[loop[0]], b = Points[loop[i]], c = Points[loop[i + 1]], s = a + b + c;
                double det = Vec3.Dot(a, Vec3.Cross(b, c)), q = det / 120;
                all += det / 6;
                mid += s * (det / 24);
                xx += q * (s.X * s.X + a.X * a.X + b.X * b.X + c.X * c.X);
                yy += q * (s.Y * s.Y + a.Y * a.Y + b.Y * b.Y + c.Y * c.Y);
                zz += q * (s.Z * s.Z + a.Z * a.Z + b.Z * b.Z + c.Z * c.Z);
                xy += q * (s.X * s.Y + a.X * a.Y + b.X * b.Y + c.X * c.Y);
                xz += q * (s.X * s.Z + a.X * a.Z + b.X * b.Z + c.X * c.Z);
                yz += q * (s.Y * s.Z + a.Y * a.Z + b.Y * b.Z + c.Y * c.Z);
            }
        return (all, all > 1e-12 ? mid * (1 / all) : mid, new Mat3(xx, xy, xz, xy, yy, yz, xz, yz, zz));
    }
}

/// <summary>A <see cref="Hull"/> where it is now.</summary>
internal sealed class Placed
{
    public readonly Hull Of;
    public readonly Vec3[] Points, Looks, Runs;
    public readonly (Vec3 Normal, double Distance)[] Faces;
    public Levels.Aabb Bounds;
    public Vec3 At;
    public Mat3 Turn;

    public Placed(Hull of)
    {
        Of = of;
        (Points, Looks, Runs, Faces) = (new Vec3[of.Points.Length], new Vec3[of.Looks.Length], new Vec3[of.Runs.Length], new (Vec3, double)[of.Faces.Length]);
    }

    public Placed(Hull of, Vec3 at, Mat3 turn) : this(of) => Put(at, turn);

    public void Put(Vec3 at, Mat3 r)
    {
        (At, Turn) = (at, r);
        double x0 = 1e9, y0 = 1e9, z0 = 1e9, x1 = -1e9, y1 = -1e9, z1 = -1e9;
        for (int i = 0; i < Points.Length; i++)
        {
            Vec3 p = Points[i] = at + r * Of.Points[i];
            (x0, y0, z0, x1, y1, z1) = (Math.Min(x0, p.X), Math.Min(y0, p.Y), Math.Min(z0, p.Z), Math.Max(x1, p.X), Math.Max(y1, p.Y), Math.Max(z1, p.Z));
        }
        for (int i = 0; i < Faces.Length; i++) if (r * Of.Faces[i].Normal is var n) Faces[i] = (n, Of.Faces[i].Distance + Vec3.Dot(n, at));
        for (int i = 0; i < Looks.Length; i++) Looks[i] = r * Of.Looks[i];
        for (int i = 0; i < Runs.Length; i++) Runs[i] = r * Of.Runs[i];
        Bounds = new Levels.Aabb(x0, y0, z0, x1, y1, z1);
    }

    public (double Lo, double Hi) Along(Vec3 n)
    {
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        foreach (Vec3 p in Points) { double s = Vec3.Dot(n, p); if (s < lo) lo = s; if (s > hi) hi = s; }
        return (lo, hi);
    }

    public static bool Near(Levels.Aabb a, Levels.Aabb b, double gap) =>
        a.X0 - gap <= b.X1 && a.X1 + gap >= b.X0 && a.Y0 - gap <= b.Y1 && a.Y1 + gap >= b.Y0 && a.Z0 - gap <= b.Z1 && a.Z1 + gap >= b.Z0;

    /// <summary>The two are no further apart than a gap one does not see.</summary>
    public static bool Touch(Placed a, Placed b, double gap) => Near(a.Bounds, b.Bounds, gap) && Shallowest(a, b, gap) is not null;

    /// <summary>The way b would have to go to be clear of a by the shortest path, and how deep they are in each other (null: something parts them by more than the gap).</summary>
    /// <param name="edge">It is one across an edge of each: which.</param>
    private static (Vec3 Way, double Deep, (Vec3 A, Vec3 B)? Edge)? Shallowest(Placed a, Placed b, double gap)
    {
        Vec3 way = default;
        double deep = double.PositiveInfinity;
        (Vec3, Vec3)? edge = null;
        bool Try(Vec3 n, double handicap, (Vec3, Vec3)? of)
        {
            var (a0, a1) = a.Along(n);
            var (b0, b1) = b.Along(n);
            double up = a1 - b0, down = b1 - a0;
            if (up < -gap || down < -gap) return false;
            // (a face is worth more than an edge that says about the same)
            if (Math.Min(up, down) + handicap < deep - 1e-9) (way, deep, edge) = (up <= down ? n : n * -1, Math.Min(up, down) + handicap, of);
            return true;
        }
        foreach (Vec3 n in a.Looks) if (!Try(n, 0, null)) return null;
        foreach (Vec3 n in b.Looks) if (!Try(n, 0, null)) return null;
        foreach (Vec3 p in a.Runs)
            foreach (Vec3 q in b.Runs)
                if (Vec3.Cross(p, q) is var c && c.Length is > 0.05 and var l && !Try(c * (1 / l), 0.0015, (p, q))) return null;
        return (way, edge is null ? deep : deep - 0.0015, edge);
    }

    /// <summary>Where two of them meet: points, the way from a to b, and how deep they are in each other there (negative: so far apart).</summary>
    public static void Meet(Placed a, Placed b, double gap, List<(Vec3 At, Vec3 Way, double Deep)> found)
    {
        if (!Near(a.Bounds, b.Bounds, gap) || Shallowest(a, b, gap) is not { } s) return;
        Vec3 n = s.Way;
        if (s.Edge is { } e)
        {
            var (p0, p1) = a.Edge(e.A, n);
            var (q0, q1) = b.Edge(e.B, n * -1);
            Vec3 u = p1 - p0, v = q1 - q0, w = p0 - q0;
            double uu = Vec3.Dot(u, u), uv = Vec3.Dot(u, v), vv = Vec3.Dot(v, v), uw = Vec3.Dot(u, w), vw = Vec3.Dot(v, w), det = uu * vv - uv * uv;
            if (det < 1e-12) return;
            Vec3 p = p0 + u * Math.Clamp((uv * vw - vv * uw) / det, 0, 1), q = q0 + v * Math.Clamp((uu * vw - uv * uw) / det, 0, 1);
            found.Add(((p + q) * 0.5, n, s.Deep));
            return;
        }
        // the face that looks along it most, whoever has it, and what the other one has against that
        var (fa, da) = a.Facing(n);
        var (fb, db) = b.Facing(n * -1);
        bool first = da >= db - 1e-3;
        (Placed on, int face, Placed other) = first ? (a, fa, b) : (b, fb, a);
        var (m, d) = on.Faces[face];
        var (against, _) = other.Facing(m * -1);
        var poly = new List<Vec3>();
        foreach (int i in other.Of.Loops[against]) poly.Add(other.Points[i]);
        int[] loop = on.Of.Loops[face];
        for (int i = 0; i < loop.Length && poly.Count > 0; i++)
        {
            Vec3 p = on.Points[loop[i]], q = on.Points[loop[(i + 1) % loop.Length]], side = Vec3.Cross(q - p, m).Normalized();
            double far = Vec3.Dot(side, p);
            var kept = new List<Vec3>();
            for (int k = 0; k < poly.Count; k++)
            {
                Vec3 x = poly[k], y = poly[(k + 1) % poly.Count];
                double sx = Vec3.Dot(side, x) - far, sy = Vec3.Dot(side, y) - far;
                if (sx <= 0) kept.Add(x);
                if (sx < 0 && sy > 0 || sx > 0 && sy < 0) kept.Add(x + (y - x) * (sx / (sx - sy)));
            }
            poly = kept;
        }
        int before = found.Count;
        foreach (Vec3 p in poly)
        {
            double deep = d - Vec3.Dot(m, p);
            if (deep > -gap) found.Add((p + m * (0.5 * deep), first ? m : m * -1, deep));
        }
        Few(found, before, 4);
    }

    /// <summary>Of many points only so many are worth looking at: the deepest, and those that are furthest from the others.</summary>
    public static void Few(List<(Vec3 At, Vec3 Way, double Deep)> l, int from, int most)
    {
        int n = l.Count - from;
        if (n <= most) return;
        for (int k = 0; k < most; k++)
        {
            int best = -1;
            double worth = double.NegativeInfinity;
            for (int i = from + k; i < l.Count; i++)
            {
                double w = l[i].Deep;
                if (k > 0)
                {
                    w = double.PositiveInfinity;
                    for (int j = from; j < from + k; j++) w = Math.Min(w, (l[i].At - l[j].At).Length);
                    w += l[i].Deep;
                }
                if (w > worth) (worth, best) = (w, i);
            }
            (l[from + k], l[best]) = (l[best], l[from + k]);
        }
        l.RemoveRange(from + most, n - most);
    }

    private (int Face, double Dot) Facing(Vec3 n)
    {
        int best = 0;
        double most = double.NegativeInfinity;
        for (int i = 0; i < Faces.Length; i++) if (Vec3.Dot(Faces[i].Normal, n) is var d && d > most + 1e-9) (best, most) = (i, d);
        return (best, most);
    }

    /// <summary>Of its edges that run this way the one furthest out along n.</summary>
    private (Vec3 A, Vec3 B) Edge(Vec3 runs, Vec3 n)
    {
        (Vec3, Vec3) best = default;
        double most = double.NegativeInfinity;
        foreach (var (i, j) in Of.Edges)
        {
            Vec3 p = Points[i], q = Points[j], d = q - p;
            if (Math.Abs(Vec3.Dot(d, runs)) < 0.9999 * d.Length) continue;
            double far = Vec3.Dot(n, p + q);
            if (far > most) (most, best) = (far, (p, q));
        }
        return best;
    }
}
