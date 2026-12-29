using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Base.Mapping;

/// <summary>A robot pose with yaw only (roll and pitch come from gravity) [m, rad].</summary>
public readonly record struct Pose4(Vec3 P, double Yaw)
{
    /// <summary><paramref name="b"/> seen from <paramref name="a"/>: offset in a's heading frame and the yaw change.</summary>
    public static Pose4 Between(Pose4 a, Pose4 b)
    {
        double c = Math.Cos(a.Yaw), s = Math.Sin(a.Yaw), dx = b.P.X - a.P.X, dy = b.P.Y - a.P.Y;
        return new Pose4(new Vec3(c * dx + s * dy, -s * dx + c * dy, b.P.Z - a.P.Z), Wrap(b.Yaw - a.Yaw));
    }

    /// <summary>The pose at offset <paramref name="d"/> from <paramref name="a"/> (inverse of <see cref="Between"/>).</summary>
    public static Pose4 Compose(Pose4 a, Pose4 d)
    {
        double c = Math.Cos(a.Yaw), s = Math.Sin(a.Yaw);
        return new Pose4(new Vec3(a.P.X + c * d.P.X - s * d.P.Y, a.P.Y + s * d.P.X + c * d.P.Y, a.P.Z + d.P.Z), Wrap(a.Yaw + d.Yaw));
    }

    public static double Wrap(double a) => a - 2 * Math.PI * Math.Round(a / (2 * Math.PI));
}

/// <summary>Standard deviations of an edge: horizontal, vertical [m] and yaw [rad].</summary>
public readonly record struct PoseSigma(double Xy, double Z, double Yaw);

/// <summary>
/// A pose graph: robot poses (nodes) tied by measurements (edges) - relative ones between two poses (odometry,
/// loop closures) and priors on one pose (the start, anchors). <see cref="Optimize"/> finds the poses that
/// disagree least with all measurements, each weighted by its certainty (Gauss-Newton; the sparse normal equations
/// by preconditioned conjugate gradients). Every new kind of sensor can add its own edges. Not in the reference
/// (docs/LOCALIZATION.md).
/// </summary>
public sealed partial class PoseGraph
{
    private readonly List<Pose4> _x = new();
    private readonly List<(int I, int J, Pose4 Z, PoseSigma S, double[]? W)> _rel = new();
    private readonly List<(int I, Pose4 Z, PoseSigma S)> _prior = new();

    private readonly List<(int I, Vec3 Mark, Vec3 Seen, double S)> _sights = new();

    public int Count => _x.Count;
    private readonly List<(int I, Vec3 Mark, Vec3 From, double D, double S)> _ranges = new();
    public int Edges => _rel.Count + _prior.Count + _sights.Count + _ranges.Count;
    public Pose4 this[int i] => _x[i];

    public int AddNode(Pose4 pose)
    {
        _x.Add(pose);
        return _x.Count - 1;
    }

    /// <summary>Pose <paramref name="j"/> seen from pose <paramref name="i"/> was measured as <paramref name="z"/>
    /// (see <see cref="Pose4.Between"/>).</summary>
    public int AddRelative(int i, int j, Pose4 z, PoseSigma s)
    {
        _rel.Add((i, j, z, s, null));
        return _rel.Count - 1;
    }

    /// <summary>The same, held only as far as <paramref name="sure"/> says: the information of x, y, z and yaw in pose i's heading frame
    /// (row-major, 4x4, [1/m², 1/rad²]). A wall holds across itself and says nothing along.</summary>
    public void AddTie(int i, int j, Pose4 z, double[] sure) => _rel.Add((i, j, z, new PoseSigma(1, 1, 1), sure));

    /// <summary>Replaces the measurement of relative edge <paramref name="edge"/>.</summary>
    public void SetRelative(int edge, Pose4 z) => _rel[edge] = (_rel[edge].I, _rel[edge].J, z, _rel[edge].S, _rel[edge].W);

    public void AddPrior(int i, Pose4 z, PoseSigma s) => _prior.Add((i, z, s));

    /// <summary>From pose <paramref name="i"/> something whose place is known (<paramref name="mark"/>) was seen at
    /// <paramref name="seen"/> in the pose's heading frame, <paramref name="sigma"/> [m] off at most cases. One alone says nothing
    /// about the heading, several from different poses do.</summary>
    public void AddSight(int i, Vec3 mark, Vec3 seen, double sigma) => _sights.Add((i, mark, seen, sigma));

    /// <summary>From pose <paramref name="i"/> (from the place <paramref name="from"/> on it) it was so far to a thing whose place is known.
    /// One that contradicts the rest counts little: it came round a corner.</summary>
    public void AddRange(int i, Vec3 mark, Vec3 from, double distance, double sigma) => _ranges.Add((i, mark, from, distance, sigma));

    /// <summary>So many standard deviations off a distance counts half.</summary>
    private const double Doubt = 3;

    private double RangeResidual(int i, Vec3 mark, Vec3 from, double distance, out Vec3 way, out Vec3 arm)
    {
        Pose4 x = _x[i];
        Vec3 at = Pose4.Compose(x, new Pose4(from, 0)).P;
        arm = at - x.P;
        Vec3 d = at - mark;
        double l = Math.Max(1e-6, d.Length);
        way = d * (1 / l);
        return l - distance;
    }

    /// <summary>A copy to try things on.</summary>
    public PoseGraph Copy()
    {
        var g = new PoseGraph();
        g._x.AddRange(_x); g._rel.AddRange(_rel); g._prior.AddRange(_prior); g._sights.AddRange(_sights); g._ranges.AddRange(_ranges);
        return g;
    }

    /// <summary>Takes the poses of <paramref name="solved"/>, an earlier copy; what was added since moves along with its last one.</summary>
    public void Take(PoseGraph solved)
    {
        int n = solved.Count;
        if (n == 0) return;
        Pose4 was = _x[n - 1];
        for (int i = n; i < _x.Count; i++) _x[i] = Pose4.Compose(solved[n - 1], Pose4.Between(was, _x[i]));
        for (int i = 0; i < n; i++) _x[i] = solved[i];
    }

    /// <summary>Forgets the nodes from <paramref name="count"/> on and what was measured from or to them.</summary>
    public void Truncate(int count)
    {
        if (count < _x.Count) _x.RemoveRange(count, _x.Count - count);
        _rel.RemoveAll(e => e.I >= count || e.J >= count);
        _prior.RemoveAll(e => e.I >= count);
        _sights.RemoveAll(e => e.I >= count);
        _ranges.RemoveAll(e => e.I >= count);
    }

    /// <summary>Everything from node <paramref name="from"/> on turned out to lie elsewhere: it moves as one piece, with what
    /// was measured of it absolutely (but for sights of marks: those are where they are). What tied it to the nodes before was wrong: a loose tie of the step across the cut
    /// stays, as it is now.</summary>
    public void Move(int from, MapMove m)
    {
        for (int i = from; i < _x.Count; i++) _x[i] = new Pose4(m.Apply(_x[i].P), Pose4.Wrap(_x[i].Yaw + m.Turn));
        for (int k = 0; k < _prior.Count; k++)
            if (_prior[k].I >= from && _prior[k].I > 0) _prior[k] = (_prior[k].I, new Pose4(m.Apply(_prior[k].Z.P), Pose4.Wrap(_prior[k].Z.Yaw + m.Turn)), _prior[k].S);
        if (from == 0)
        {
            for (int k = 0; k < _prior.Count; k++) if (_prior[k].I == 0) _prior[k] = (0, _x[0], _prior[k].S);
            return;
        }
        _rel.RemoveAll(e => (e.I < from) != (e.J < from));
        _rel.Add((from - 1, from, Pose4.Between(_x[from - 1], _x[from]), new PoseSigma(0.5, 0.1, 30 * MathUtil.Deg), null));
    }

    /// <summary>Total weighted squared error.</summary>
    public double Cost()
    {
        double c = 0;
        Span<double> e = stackalloc double[4];
        foreach (var r in _rel) { RelResidual(r.I, r.J, r.Z, e); c += r.W is null ? Weighted(e, r.S) : Weighted(e, r.W); }
        foreach (var p in _prior) { PriorResidual(p.I, p.Z, e); c += Weighted(e, p.S); }
        foreach (var s in _sights) { RelResidual(_x[s.I], new Pose4(s.Mark, 0), new Pose4(s.Seen, 0), e); e[3] = 0; c += Weighted(e, new PoseSigma(s.S, s.S, 1)); }
        foreach (var (i, mark, from, d, s) in _ranges)
        {
            double k = RangeResidual(i, mark, from, d, out _, out _) / (Doubt * s);
            c += Doubt * Doubt * Math.Log(1 + k * k);
        }
        return c;
    }

    private static double Weighted(ReadOnlySpan<double> e, PoseSigma s) =>
        (e[0] * e[0] + e[1] * e[1]) / (s.Xy * s.Xy) + e[2] * e[2] / (s.Z * s.Z) + e[3] * e[3] / (s.Yaw * s.Yaw);

    private static double Weighted(ReadOnlySpan<double> e, double[] w)
    {
        double c = 0;
        for (int r = 0; r < 4; r++) for (int q = 0; q < 4; q++) c += e[r] * w[r * 4 + q] * e[q];
        return c;
    }

    private void RelResidual(int i, int j, Pose4 z, Span<double> e) => RelResidual(_x[i], _x[j], z, e);

    private static void RelResidual(Pose4 a, Pose4 b, Pose4 z, Span<double> e)
    {
        Pose4 d = Pose4.Between(a, b);
        e[0] = d.P.X - z.P.X; e[1] = d.P.Y - z.P.Y; e[2] = d.P.Z - z.P.Z; e[3] = Pose4.Wrap(d.Yaw - z.Yaw);
    }

    private void PriorResidual(int i, Pose4 z, Span<double> e)
    {
        Pose4 x = _x[i];
        e[0] = x.P.X - z.P.X; e[1] = x.P.Y - z.P.Y; e[2] = x.P.Z - z.P.Z; e[3] = Pose4.Wrap(x.Yaw - z.Yaw);
    }

    /// <summary>Gauss-Newton: returns the iterations run. Needs at least one prior (else the graph floats).</summary>
    public int Optimize(int maxIterations = 6, double tolerance = 1e-7)
    {
        int n = _x.Count;
        if (n == 0) return 0;
        var diag = new double[n * 16];
        var off = new double[_rel.Count * 16]; // block (I, J) of each relative edge
        var b = new double[n * 4];
        var dx = new double[n * 4];
        var ji = new double[16];
        var jj = new double[16];
        var e = new double[4];
        var w = new double[4];
        int it = 0;
        Span<double> row = stackalloc double[4];
        for (; it < maxIterations; it++)
        {
            Array.Clear(diag); Array.Clear(off); Array.Clear(b);
            for (int k = 0; k < _rel.Count; k++)
            {
                var (i, j, z, s, full) = _rel[k];
                RelResidual(i, j, z, e);
                Jacobians(_x[i], _x[j], ji, jj);
                if (full is not null)
                {
                    for (int r = 0; r < 4; r++)
                        for (int m = 0; m < 4; m++)
                            for (int q = 0; q < 4; q++)
                            {
                                double v = full[m * 4 + q], a = ji[m * 4 + r] * v, d = jj[m * 4 + r] * v;
                                b[i * 4 + r] -= a * e[q];
                                b[j * 4 + r] -= d * e[q];
                                for (int c = 0; c < 4; c++)
                                {
                                    diag[i * 16 + r * 4 + c] += a * ji[q * 4 + c];
                                    diag[j * 16 + r * 4 + c] += d * jj[q * 4 + c];
                                    off[k * 16 + r * 4 + c] += a * jj[q * 4 + c];
                                }
                            }
                    continue;
                }
                w[0] = w[1] = 1 / (s.Xy * s.Xy); w[2] = 1 / (s.Z * s.Z); w[3] = 1 / (s.Yaw * s.Yaw);
                for (int r = 0; r < 4; r++)
                    for (int c = 0; c < 4; c++)
                    {
                        double hii = 0, hjj = 0, hij = 0;
                        for (int m = 0; m < 4; m++)
                        {
                            hii += ji[m * 4 + r] * w[m] * ji[m * 4 + c];
                            hjj += jj[m * 4 + r] * w[m] * jj[m * 4 + c];
                            hij += ji[m * 4 + r] * w[m] * jj[m * 4 + c];
                        }
                        diag[i * 16 + r * 4 + c] += hii;
                        diag[j * 16 + r * 4 + c] += hjj;
                        off[k * 16 + r * 4 + c] += hij;
                    }
                for (int r = 0; r < 4; r++)
                    for (int m = 0; m < 4; m++)
                    {
                        b[i * 4 + r] -= ji[m * 4 + r] * w[m] * e[m];
                        b[j * 4 + r] -= jj[m * 4 + r] * w[m] * e[m];
                    }
            }
            foreach (var (i, z, s) in _prior)
            {
                PriorResidual(i, z, e);
                w[0] = w[1] = 1 / (s.Xy * s.Xy); w[2] = 1 / (s.Z * s.Z); w[3] = 1 / (s.Yaw * s.Yaw);
                for (int r = 0; r < 4; r++) { diag[i * 16 + r * 5] += w[r]; b[i * 4 + r] -= w[r] * e[r]; }
            }
            foreach (var (i, mark, seen, s) in _sights)
            {
                var at = new Pose4(mark, 0);
                RelResidual(_x[i], at, new Pose4(seen, 0), e);
                Jacobians(_x[i], at, ji, jj);
                double v = 1 / (s * s);
                for (int r = 0; r < 4; r++)
                    for (int m = 0; m < 3; m++)
                    {
                        b[i * 4 + r] -= ji[m * 4 + r] * v * e[m];
                        for (int c = 0; c < 4; c++) diag[i * 16 + r * 4 + c] += ji[m * 4 + r] * v * ji[m * 4 + c];
                    }
            }
            foreach (var (i, mark, from, d, s) in _ranges)
            {
                double res = RangeResidual(i, mark, from, d, out Vec3 way, out Vec3 arm), k = res / (Doubt * s), v = 1 / (s * s * (1 + k * k));
                (row[0], row[1], row[2], row[3]) = (way.X, way.Y, way.Z, -way.X * arm.Y + way.Y * arm.X);
                for (int r = 0; r < 4; r++)
                {
                    b[i * 4 + r] -= row[r] * v * res;
                    for (int c = 0; c < 4; c++) diag[i * 16 + r * 4 + c] += row[r] * v * row[c];
                }
            }
            for (int i = 0; i < n; i++)
                for (int r = 0; r < 4; r++) diag[i * 16 + r * 5] += 1e-9; // keeps it solvable while a part floats
            Conjugate(diag, off, b, dx, n);
            double step = 0;
            for (int i = 0; i < n; i++)
            {
                Pose4 x = _x[i];
                _x[i] = new Pose4(new Vec3(x.P.X + dx[i * 4], x.P.Y + dx[i * 4 + 1], x.P.Z + dx[i * 4 + 2]), Pose4.Wrap(x.Yaw + dx[i * 4 + 3]));
                for (int r = 0; r < 4; r++) step = Math.Max(step, Math.Abs(dx[i * 4 + r]));
            }
            if (step < tolerance) { it++; break; }
        }
        return it;
    }

    /// <summary>Jacobians of <see cref="Pose4.Between"/> by pose i and pose j (row-major, 4x4: x, y, z, yaw).</summary>
    private static void Jacobians(Pose4 a, Pose4 bb, double[] ji, double[] jj)
    {
        double c = Math.Cos(a.Yaw), s = Math.Sin(a.Yaw), dx = bb.P.X - a.P.X, dy = bb.P.Y - a.P.Y;
        Array.Clear(ji); Array.Clear(jj);
        // e0 = c dx + s dy, e1 = -s dx + c dy
        ji[0] = -c; ji[1] = -s; ji[3] = -s * dx + c * dy;
        ji[4] = s; ji[5] = -c; ji[7] = -c * dx - s * dy;
        ji[10] = -1; ji[15] = -1;
        jj[0] = c; jj[1] = s;
        jj[4] = -s; jj[5] = c;
        jj[10] = 1; jj[15] = 1;
    }

    /// <summary>Solves H dx = b (H from diagonal and edge blocks) by conjugate gradients in a fixed order (deterministic). A
    /// record is a chain with a few ties across it, so the chain alone, which can be solved exactly in one pass, is the
    /// preconditioner: what is left to iterate is only the ties, however long the record.</summary>
    private void Conjugate(double[] diag, double[] off, double[] b, double[] x, int n)
    {
        int m = n * 4;
        // block elimination along the chain: inv = inverted pivots, up = the block that ties node i to i + 1
        var inv = new double[n * 16];
        var up = new double[n * 16];
        for (int k = 0; k < _rel.Count; k++)
        {
            int i = _rel[k].I, j = _rel[k].J;
            if (j == i + 1) for (int q = 0; q < 16; q++) up[i * 16 + q] += off[k * 16 + q];
            else if (i == j + 1) for (int r = 0; r < 4; r++) for (int c = 0; c < 4; c++) up[j * 16 + r * 4 + c] += off[k * 16 + c * 4 + r];
        }
        var blk = new double[4, 4];
        var pivot = new double[16];
        var half = new double[16];
        for (int i = 0; i < n; i++)
        {
            Array.Copy(diag, i * 16, pivot, 0, 16);
            if (i > 0)
            {
                // pivot -= upᵀ inv up
                int u = (i - 1) * 16;
                for (int r = 0; r < 4; r++)
                    for (int c = 0; c < 4; c++)
                    {
                        double a = 0;
                        for (int q = 0; q < 4; q++) a += inv[u + r * 4 + q] * up[u + q * 4 + c];
                        half[r * 4 + c] = a;
                    }
                for (int r = 0; r < 4; r++)
                    for (int c = 0; c < 4; c++)
                        for (int q = 0; q < 4; q++) pivot[r * 4 + c] -= up[u + q * 4 + r] * half[q * 4 + c];
            }
            for (int c = 0; c < 4; c++)
            {
                for (int r = 0; r < 4; r++) for (int q = 0; q < 4; q++) blk[r, q] = pivot[r * 4 + q];
                var rhs = new double[4]; rhs[c] = 1;
                double[]? col = LinearAlgebra.Solve(blk, rhs);
                for (int r = 0; r < 4; r++) inv[i * 16 + r * 4 + c] = col is null ? (r == c ? 1 : 0) : col[r];
            }
        }
        Array.Clear(x);
        var r0 = (double[])b.Clone();
        var z = new double[m];
        var p = new double[m];
        var ap = new double[m];
        Precondition(inv, up, r0, z, n);
        Array.Copy(z, p, m);
        double rz = Dot(r0, z), bb = Math.Sqrt(Dot(b, b));
        if (bb == 0) return;
        for (int k = 0; k < 20 * m + 50; k++)
        {
            Multiply(diag, off, p, ap, n);
            double alpha = rz / Dot(p, ap);
            for (int i = 0; i < m; i++) { x[i] += alpha * p[i]; r0[i] -= alpha * ap[i]; }
            if (Math.Sqrt(Dot(r0, r0)) < 1e-12 * bb) break;
            Precondition(inv, up, r0, z, n);
            double rz2 = Dot(r0, z);
            double beta = rz2 / rz;
            rz = rz2;
            for (int i = 0; i < m; i++) p[i] = z[i] + beta * p[i];
        }
    }

    private void Multiply(double[] diag, double[] off, double[] v, double[] y, int n)
    {
        Array.Clear(y);
        for (int i = 0; i < n; i++)
            for (int r = 0; r < 4; r++)
            {
                double acc = 0;
                for (int c = 0; c < 4; c++) acc += diag[i * 16 + r * 4 + c] * v[i * 4 + c];
                y[i * 4 + r] += acc;
            }
        for (int k = 0; k < _rel.Count; k++)
        {
            int i = _rel[k].I, j = _rel[k].J;
            for (int r = 0; r < 4; r++)
                for (int c = 0; c < 4; c++)
                {
                    double h = off[k * 16 + r * 4 + c];
                    y[i * 4 + r] += h * v[j * 4 + c];
                    y[j * 4 + c] += h * v[i * 4 + r];
                }
        }
    }

    private static void Precondition(double[] inv, double[] up, double[] r, double[] z, int n)
    {
        Span<double> t = stackalloc double[4];
        for (int i = 0; i < n; i++)
        {
            for (int a = 0; a < 4; a++)
            {
                t[a] = r[i * 4 + a];
                if (i > 0) for (int c = 0; c < 4; c++) t[a] -= up[(i - 1) * 16 + c * 4 + a] * z[(i - 1) * 4 + c];
            }
            for (int a = 0; a < 4; a++)
            {
                double acc = 0;
                for (int c = 0; c < 4; c++) acc += inv[i * 16 + a * 4 + c] * t[c];
                z[i * 4 + a] = acc;
            }
        }
        for (int i = n - 2; i >= 0; i--)
        {
            for (int a = 0; a < 4; a++)
            {
                t[a] = 0;
                for (int c = 0; c < 4; c++) t[a] += up[i * 16 + a * 4 + c] * z[(i + 1) * 4 + c];
            }
            for (int a = 0; a < 4; a++) for (int c = 0; c < 4; c++) z[i * 4 + a] -= inv[i * 16 + a * 4 + c] * t[c];
        }
    }

    private static double Dot(double[] a, double[] b)
    {
        double s = 0;
        for (int i = 0; i < a.Length; i++) s += a[i] * b[i];
        return s;
    }
}
