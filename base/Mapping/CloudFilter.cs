using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Base.Mapping;

/// <summary>
/// Cleans a point cloud for the eye, as scanner software does. Statistical outlier removal (Patrik's idea): the mean distance
/// of a point to its <see cref="Neighbours"/> nearest ones is compared with that of all the points, and those that hang
/// alone are dropped. Then a mild averaging: a point goes part of the way onto the plane of its neighbours, not
/// towards their middle, so that walls get thinner and edges stay. The maps themselves keep what was measured.
/// </summary>
public sealed class CloudFilter
{
    public const int Neighbours = 8;
    /// <summary>Dropped when farther than the mean by so many standard deviations.</summary>
    public const double Deviations = 2.0;
    /// <summary>How much of the way to the plane of its neighbours a point goes, and how far at most [m].</summary>
    public const double Smoothing = 0.6, Most = 0.05;
    /// <summary>Neighbours are looked for in cells of this size, so at least this far [m].</summary>
    private const double Cell = 0.15;
    /// <summary>What a neighbour that is not there counts as [m].</summary>
    private const double None = 0.3;

    private readonly List<Vec3> _in;
    private readonly Dictionary<(int, int, int), int> _first = new();
    private readonly int[] _next;

    public CloudFilter(List<Vec3> points)
    {
        _in = points;
        _next = new int[points.Count];
    }

    /// <summary>The cleaned points, once <see cref="Run"/> is through.</summary>
    public List<Vec3> Points { get; } = new();
    public int Dropped => _in.Count - Points.Count;

    private static (int X, int Y, int Z) Key(Vec3 p) => ((int)Math.Floor(p.X / Cell), (int)Math.Floor(p.Y / Cell), (int)Math.Floor(p.Z / Cell));

    /// <summary>Does the work, in pieces of <paramref name="piece"/> points.</summary>
    public IEnumerable<int> Run(int piece)
    {
        int n = _in.Count;
        for (int i = 0; i < n; i++)
        {
            var key = Key(_in[i]);
            _next[i] = _first.TryGetValue(key, out int f) ? f : -1;
            _first[key] = i;
            if (i % (8 * piece) == 0) yield return i;
        }
        var alone = new float[n];
        double sum = 0, squares = 0;
        for (int i = 0; i < n; i++)
        {
            double d = Alone(i);
            alone[i] = (float)d;
            sum += d;
            squares += d * d;
            if (i % piece == 0) yield return i;
        }
        double mean = sum / Math.Max(1, n), limit = mean + Deviations * Math.Sqrt(Math.Max(0, squares / Math.Max(1, n) - mean * mean));
        for (int i = 0; i < n; i++)
        {
            if (alone[i] <= limit) Points.Add(Settled(i, alone, limit));
            if (i % piece == 0) yield return i;
        }
    }

    private double Alone(int i)
    {
        Span<double> best = stackalloc double[Neighbours];
        best.Fill(None * None);
        Vec3 p = _in[i];
        var (x, y, z) = Key(p);
        for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!_first.TryGetValue((x + dx, y + dy, z + dz), out int k)) continue;
                    for (; k >= 0; k = _next[k])
                    {
                        if (k == i) continue;
                        Vec3 q = _in[k] - p;
                        double d = Vec3.Dot(q, q);
                        if (d >= best[Neighbours - 1]) continue;
                        int at = Neighbours - 1;
                        for (; at > 0 && best[at - 1] > d; at--) best[at] = best[at - 1];
                        best[at] = d;
                    }
                }
        double sum = 0;
        foreach (double d in best) sum += Math.Sqrt(d);
        return sum / Neighbours;
    }

    private Vec3 Settled(int i, float[] alone, double limit)
    {
        const double reach = 0.15;
        Vec3 p = _in[i], mean = Vec3.Zero;
        double xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
        int n = 0;
        var (x, y, z) = Key(p);
        for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!_first.TryGetValue((x + dx, y + dy, z + dz), out int k)) continue;
                    for (; k >= 0; k = _next[k])
                    {
                        Vec3 q = _in[k] - p;
                        if (Vec3.Dot(q, q) > reach * reach || alone[k] > limit) continue;
                        n++;
                        mean += q;
                        xx += q.X * q.X; xy += q.X * q.Y; xz += q.X * q.Z; yy += q.Y * q.Y; yz += q.Y * q.Z; zz += q.Z * q.Z;
                    }
                }
        if (n < 6) return p;
        double c = 1.0 / n;
        mean *= c;
        Span<double> m = stackalloc double[] { xx * c - mean.X * mean.X, xy * c - mean.X * mean.Y, xz * c - mean.X * mean.Z, xy * c - mean.X * mean.Y, yy * c - mean.Y * mean.Y, yz * c - mean.Y * mean.Z, xz * c - mean.X * mean.Z, yz * c - mean.Y * mean.Z, zz * c - mean.Z * mean.Z };
        var (val, vec) = LinearAlgebra.Eig3(m);
        if (val[0] > 0.25 * val[1]) return p; // (no plane: a corner, a cable)
        double off = MathUtil.Clamp(Smoothing * Vec3.Dot(mean, vec[0]), -Most, Most);
        return p + vec[0] * off;
    }
}
