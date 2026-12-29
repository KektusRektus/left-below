using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Base.Mapping;

/// <summary>A lidar point to be fitted: where it lies now and how far it was measured.</summary>
public readonly record struct SweepPoint(Vec3 P, double Range);

/// <summary>What fitting a piece of lidar scan found.</summary>
/// <param name="Move">The move that makes it lie on the map.</param>
/// <param name="Known">Share of the points where the maps know a surface close by.</param>
/// <param name="On">Share of those by walls that lie on them after the move (floor and ceiling fit wherever the unit is).</param>
/// <param name="Mates">Share of the points used that lie on another unit's map.</param>
/// <param name="Free">Directions (of x, y, yaw) that the surfaces seen do not hold: 0 is a full fix.</param>
public readonly record struct SweepFit(MapMove Move, double Known, double On, double Mates, int Free, int Used, double Rms)
{
    /// <summary>What the points say of a move about <see cref="Centre"/> along x, y, z and round (row-major, 4x4, on average per point).</summary>
    public double[]? Says { get; init; }
    public Vec3 Centre { get; init; }
}

/// <summary>
/// The surfaces a lidar saw, as lidar odometry keeps them: a voxel holds the mean and the spread of the points in it, and
/// where they are flat, that is a piece of wall, floor or ceiling. A new piece of scan is fitted by the distances of its
/// points from those planes. All round and 10 m far it sees enough walls to hold a unit in place that skids or turns
/// sharply. Not in the reference (docs/LOCALIZATION.md).
/// </summary>
public sealed class PlaneMap
{
    /// <summary>Voxel sizes [m]: where the fine ones have too few points yet, the coarse ones have to do (in the first seconds).</summary>
    public const double Cell = 0.25, Coarse = 0.6;
    /// <summary>A voxel with so many points does not change any more: what was drawn first stays where it is.</summary>
    private const int Full = 200;
    private const double Flat = 0.035, Wide = 0.04;

    private sealed class Voxel
    {
        public int N, Next = 8;
        public Vec3 Sum;
        public double Xx, Xy, Xz, Yy, Yz, Zz; // about Origin
        public Vec3 Origin, Mean, Normal;
        public bool Plane;
    }

    private readonly Dictionary<(int, int, int), Voxel> _fine = new(), _coarse = new();
    /// <summary>Flat pieces known (fine ones).</summary>
    public int Planes { get; private set; }
    /// <summary>Points it was given.</summary>
    public long Points { get; private set; }

    private static (int X, int Y, int Z) Key(Vec3 p, double cell) => ((int)Math.Floor(p.X / cell), (int)Math.Floor(p.Y / cell), (int)Math.Floor(p.Z / cell));

    public void Add(Vec3 p)
    {
        Points++;
        Planes += Add(_fine, Cell, p);
        Add(_coarse, Coarse, p);
    }

    /// <summary>Returns 1 when a plane came of it, -1 when one is none any more.</summary>
    private static int Add(Dictionary<(int, int, int), Voxel> voxels, double cell, Vec3 p)
    {
        var key = Key(p, cell);
        if (!voxels.TryGetValue(key, out Voxel? v)) voxels[key] = v = new Voxel { Origin = new Vec3(key.X * cell, key.Y * cell, key.Z * cell) };
        if (v.N >= Full) return 0;
        Vec3 d = p - v.Origin;
        v.N++;
        v.Sum += d;
        v.Xx += d.X * d.X; v.Xy += d.X * d.Y; v.Xz += d.X * d.Z; v.Yy += d.Y * d.Y; v.Yz += d.Y * d.Z; v.Zz += d.Z * d.Z;
        if (v.N < v.Next) return 0;
        v.Next = Math.Min(Full, v.N * 3 / 2);
        double k = 1.0 / v.N;
        Vec3 m = v.Sum * k;
        Span<double> c = stackalloc double[] { v.Xx * k - m.X * m.X, v.Xy * k - m.X * m.Y, v.Xz * k - m.X * m.Z, v.Xy * k - m.X * m.Y, v.Yy * k - m.Y * m.Y, v.Yz * k - m.Y * m.Z, v.Xz * k - m.X * m.Z, v.Yz * k - m.Y * m.Z, v.Zz * k - m.Z * m.Z };
        var (val, vec) = LinearAlgebra.Eig3(c);
        bool was = v.Plane;
        v.Plane = val[0] < Flat * Flat && val[1] > Wide * Wide;
        v.Mean = v.Origin + m;
        v.Normal = vec[0];
        return v.Plane == was ? 0 : v.Plane ? 1 : -1;
    }

    /// <summary>The plane nearest to <paramref name="p"/> in its voxel and those beside it; its distance, or false.</summary>
    private bool Nearest(Vec3 p, out Vec3 normal, out double distance) =>
        Nearest(_fine, Cell, p, out normal, out distance) || Nearest(_coarse, Coarse, p, out normal, out distance);

    private static bool Nearest(Dictionary<(int, int, int), Voxel> voxels, double cell, Vec3 p, out Vec3 normal, out double distance)
    {
        var (x, y, z) = Key(p, cell);
        normal = default;
        distance = double.MaxValue;
        for (int k = 0; k < 7; k++)
        {
            var key = k switch { 0 => (x, y, z), 1 => (x + 1, y, z), 2 => (x - 1, y, z), 3 => (x, y + 1, z), 4 => (x, y - 1, z), 5 => (x, y, z + 1), _ => (x, y, z - 1) };
            if (!voxels.TryGetValue(key, out Voxel? v) || !v.Plane) continue;
            Vec3 d = p - v.Mean;
            double r = Vec3.Dot(d, v.Normal);
            if (Math.Abs(r) >= Math.Abs(distance) || (d - v.Normal * r).Length > 1.2 * cell) continue;
            distance = r;
            normal = v.Normal;
        }
        return distance < 1e9;
    }

    private static readonly double[] Gates = { 0.45, 0.45, 0.35, 0.28, 0.2, 0.15, 0.12, 0.1, 0.1 };

    /// <summary>Points of a try, and how far apart the tries begin [m].</summary>
    private const int TryPoints = 90;
    private const double TryStep = 0.4;

    /// <summary>Looks for the place of a scan within <paramref name="reach"/> [m] of where it lies: a fit from every point of a grid. Null:
    /// nowhere does it lie well. In rooms that look alike one scan alone may well be wrong.</summary>
    public static SweepFit? Search(IReadOnlyList<PlaneMap> maps, int own, IReadOnlyList<SweepPoint> pts, double reach)
    {
        var few = new List<SweepPoint>();
        for (int i = 0; i < pts.Count; i += 1 + pts.Count / TryPoints) few.Add(pts[i]);
        if (few.Count < 60) return null;
        Vec3 cen = Vec3.Zero;
        foreach (SweepPoint s in few) cen += s.P * (1.0 / few.Count);
        int n = (int)Math.Ceiling(reach / TryStep);
        var starts = new List<Vec3>();
        for (int i = -n; i <= n; i++)
            for (int j = -n; j <= n; j++)
                if (Math.Sqrt(i * i + j * j) * TryStep <= reach + 1e-9) starts.Add(new Vec3(i * TryStep, j * TryStep, 0));
        SweepFit From(Vec3 start, List<SweepPoint> of)
        {
            SweepFit f = Fit(maps, own, of.ConvertAll(s => s with { P = s.P + start }));
            return f with { Move = new MapMove(f.Move.Apply(start), f.Move.Turn) };
        }
        static double Score(SweepFit f) => f.Rms < 0.07 && f.Used >= 30 ? f.On * Math.Min(1, f.Known / 0.6) : 0;
        var tried = new SweepFit[starts.Count];
        System.Threading.Tasks.Parallel.For(0, tried.Length, i => tried[i] = From(starts[i], few));
        // of places that look alike the nearer one is the likelier: the reckoning is off by a third of the reach, more or less
        double Likely(int i)
        {
            Vec3 d = tried[i].Move.Apply(cen) - cen;
            return Score(tried[i]) * Math.Exp(-0.5 * (d.X * d.X + d.Y * d.Y) / (4 * reach * reach / 9));
        }
        int best = 0;
        for (int i = 1; i < tried.Length; i++) if (Likely(i) > Likely(best)) best = i;
        if (Score(tried[best]) < 0.55) return null;
        // all the points from there
        MapMove m = tried[best].Move;
        SweepFit full = Fit(maps, own, new List<SweepPoint>(pts).ConvertAll(s => s with { P = m.Apply(s.P) }));
        if (full.Used < 40 || full.On < 0.6 || full.Known < 0.4 || full.Rms > 0.06) return null;
        return full with { Move = new MapMove(full.Move.Apply(m.Shift), m.Turn + full.Move.Turn) };
    }

    /// <summary>Fits points to the first of <paramref name="maps"/> that knows a surface near each of them.</summary>
    /// <param name="own">Which of them is the unit's own.</param>
    public static SweepFit Fit(IReadOnlyList<PlaneMap> maps, int own, IReadOnlyList<SweepPoint> pts)
    {
        var none = new SweepFit(default, 0, 0, 0, 3, 0, 0);
        if (pts.Count < 60) return none;
        Vec3 cen = Vec3.Zero;
        foreach (SweepPoint s in pts) cen += s.P;
        cen *= 1.0 / pts.Count;
        double x = 0, y = 0, z = 0, th = 0, rss = 0;
        int known = 0, used = 0, mates = 0, free = 3, walls = 0, on = 0;
        var h = new double[4, 4];
        var b = new double[4];
        var a = new double[4];
        var says = new double[16];
        Span<double> h3 = stackalloc double[9];
        foreach (double gate in Gates)
        {
            double c = Math.Cos(th), s = Math.Sin(th);
            Array.Clear(h); Array.Clear(b);
            known = used = mates = walls = on = 0;
            rss = 0;
            foreach (SweepPoint sp in pts)
            {
                double dx = sp.P.X - cen.X, dy = sp.P.Y - cen.Y;
                double rx = c * dx - s * dy, ry = s * dx + c * dy;
                var p = new Vec3(cen.X + rx + x, cen.Y + ry + y, sp.P.Z + z);
                Vec3 n = default;
                double r = 0;
                int from = -1;
                for (int m = 0; m < maps.Count; m++)
                    if (maps[m].Nearest(p, out n, out r)) { from = m; if (Math.Abs(r) < gate) break; }
                if (from < 0) continue;
                known++;
                bool wall = Math.Abs(n.Z) < 0.5;
                if (wall) walls++;
                if (Math.Abs(r) >= gate) continue;
                used++;
                if (wall) on++;
                if (from != own) mates++;
                rss += r * r;
                // (a lean that is off by a degree shows far out)
                double w = (Math.Abs(r) < 0.04 ? 1 : 0.04 / Math.Abs(r)) / (1 + sp.Range * sp.Range / 25);
                a[0] = n.X; a[1] = n.Y; a[2] = n.Z; a[3] = -n.X * ry + n.Y * rx;
                for (int i = 0; i < 4; i++)
                {
                    b[i] -= w * a[i] * r;
                    for (int j = 0; j < 4; j++) h[i, j] += w * a[i] * a[j];
                }
            }
            if (used < 30) return none with { Known = known / (double)pts.Count };
            const double lever = 2; // yaw by the 2 m the walls are away, so the units compare
            h3[0] = h[0, 0]; h3[1] = h3[3] = h[0, 1]; h3[2] = h3[6] = h[0, 3] / lever; h3[4] = h[1, 1]; h3[5] = h3[7] = h[1, 3] / lever; h3[8] = h[3, 3] / (lever * lever);
            var (val, vec) = LinearAlgebra.Eig3(h3);
            for (int i = 0; i < 16; i++) says[i] = h[i / 4, i % 4] / used;
            double least = Math.Max(6, 0.03 * used);
            for (int i = 0; i < 4; i++) h[i, i] += 1;
            if (LinearAlgebra.Solve(h, b) is not { } d) return none;
            var v = new Vec3(d[0], d[1], d[3] * lever);
            free = 0;
            for (int e = 0; e < 3; e++)
            {
                if (val[e] >= least) continue;
                free++;
                v -= vec[e] * Vec3.Dot(v, vec[e]); // (along a plain corridor the odometry has to do)
            }
            x += v.X; y += v.Y; z += h[2, 2] - 1 < least ? 0 : d[2]; th += v.Z / lever;
            if (gate <= 0.15 && v.Length < 0.001) break;
        }
        return new SweepFit(MapMove.About(cen, th, new Vec3(x, y, z)), known / (double)pts.Count, on / (double)Math.Max(1, walls), mates / (double)Math.Max(1, used), free, used, Math.Sqrt(rss / Math.Max(1, used))) { Says = says, Centre = cen };
    }
}
