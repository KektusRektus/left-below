using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Base.Mapping;

/// <summary>A rigid move of a piece of map: a turn about the vertical through the origin, then a shift. (Which way is up
/// every unit knows from gravity.)</summary>
public readonly record struct MapMove(Vec3 Shift, double Turn)
{
    public Vec3 Apply(Vec3 p)
    {
        double c = Math.Cos(Turn), s = Math.Sin(Turn);
        return new Vec3(c * p.X - s * p.Y + Shift.X, s * p.X + c * p.Y + Shift.Y, p.Z + Shift.Z);
    }

    /// <summary>This one, then another.</summary>
    public MapMove Then(MapMove next) => new(next.Apply(Shift), Pose4.Wrap(Turn + next.Turn));

    /// <summary>What undoes it.</summary>
    public MapMove Back() => new(new MapMove(Vec3.Zero, -Turn).Apply(Shift) * -1, -Turn);

    /// <summary>A turn about <paramref name="centre"/>, then a shift.</summary>
    public static MapMove About(Vec3 centre, double turn, Vec3 shift)
    {
        var turned = new MapMove(Vec3.Zero, turn).Apply(centre);
        return new MapMove(new Vec3(centre.X - turned.X + shift.X, centre.Y - turned.Y + shift.Y, shift.Z), turn);
    }
}

/// <summary>What a fit found: how well the piece agrees as it lies and as it would lie moved.</summary>
/// <param name="Before">Agreement now, -0.7 (all of it where the map is empty) to 1 (all of it on what the map shows).</param>
/// <param name="Near">Share of the points within 10 cm of the map's after the move.</param>
/// <param name="Rival">Agreement of the best quite different place.</param>
public readonly record struct FitResult(MapMove Move, double Before, double After, double Near, double Rival);

/// <summary>
/// Fits a piece of map to another without a good first guess, the way scanner software joins scans: first every place and
/// heading within reach is tried on a coarse grid that also knows where the map is empty, then the best is refined on the
/// points themselves. As gravity gives roll and pitch, only a shift and a heading are looked for. A piece that would fit
/// about as well somewhere else (a plain corridor) is not a fit. Not in the reference (docs/LOCALIZATION.md).
/// </summary>
public sealed class MapFit
{
    private const double Cell = 0.10;
    /// <summary>What a point is worth in a cell, in tenths: on what the map shows, beside it, where the map is empty (unknown: 0).</summary>
    private const sbyte On = 10, Beside = 5, Free = -7;
    /// <summary>Higher up nothing is compared [m].</summary>
    private const double Top = 3.2;
    private readonly double _x0, _y0, _z0;
    private readonly int _n, _nz;
    private readonly sbyte[] _grid;
    private readonly Dictionary<(int, int, int), List<Vec3>> _points = new();

    public MapFit(MapBounds bounds)
    {
        (_x0, _y0, _z0) = (bounds.Origin, bounds.Origin, bounds.ZOrigin);
        _n = (int)Math.Ceiling(bounds.Size / Cell);
        _nz = (int)Math.Ceiling(Math.Min(Top, bounds.Height) / Cell);
        _grid = new sbyte[_n * _n * _nz];
    }

    public int Points { get; private set; }

    private int Index(Vec3 p)
    {
        int i = (int)Math.Floor((p.X - _x0) / Cell), j = (int)Math.Floor((p.Y - _y0) / Cell), k = (int)Math.Floor((p.Z - _z0) / Cell);
        return i < 0 || j < 0 || k < 0 || i >= _n || j >= _n || k >= _nz ? -1 : (k * _n + j) * _n + i;
    }

    /// <summary>The map was seen to be empty here (before the points are added).</summary>
    public void AddFree(Vec3 p)
    {
        int i = Index(p);
        if (i >= 0 && _grid[i] <= 0) _grid[i] = Free;
    }

    /// <summary>Nothing was on the way of these measurements. May run on several threads at once, but not while points are added:
    /// all it does is mark a cell where nothing is known as empty.</summary>
    public void SeeFree(List<(Vec3 From, Vec3 To)> rays)
    {
        foreach (var (from, to) in rays)
        {
            Vec3 d = to - from;
            double l = d.Length;
            for (double t = Cell; t < l - 0.2; t += Cell) AddFree(from + d * (t / l));
        }
    }

    /// <summary>Where a measurement ended.</summary>
    public void AddEnd(Vec3 to)
    {
        // (one point per 5 cm will do)
        if (_seen.Add(((int)Math.Floor(to.X / 0.05), (int)Math.Floor(to.Y / 0.05), (int)Math.Floor(to.Z / 0.05)))) AddPoint(to);
    }

    private readonly HashSet<(int, int, int)> _seen = new();

    public void AddPoint(Vec3 p)
    {
        var key = Key(p);
        if (!_points.TryGetValue(key, out var l)) _points[key] = l = new List<Vec3>();
        l.Add(p);
        Points++;
        int at = Index(p);
        if (at < 0) return;
        _grid[at] = On;
        for (int dj = -1; dj <= 1; dj++)
            for (int di = -1; di <= 1; di++)
            {
                int i = Index(p + new Vec3(di * Cell, dj * Cell, 0));
                if (i >= 0 && _grid[i] < Beside) _grid[i] = Beside;
            }
    }

    private static (int, int, int) Key(Vec3 p) => ((int)Math.Floor(p.X / 0.15), (int)Math.Floor(p.Y / 0.15), (int)Math.Floor(p.Z / 0.15));

    private double Distance(Vec3 p)
    {
        var (i, j, k) = Key(p);
        double best = 0.15 * 0.15;
        for (int dk = -1; dk <= 1; dk++)
            for (int dj = -1; dj <= 1; dj++)
                for (int di = -1; di <= 1; di++)
                    if (_points.TryGetValue((i + di, j + dj, k + dk), out var l))
                        foreach (Vec3 q in l) best = Math.Min(best, Vec3.Dot(q - p, q - p));
        return Math.Sqrt(best);
    }

    /// <summary>How well points agree with the map, and which share of them it knows anything about.</summary>
    public (double Agreement, double Known) Agree(IReadOnlyList<Vec3> pts, MapMove move)
    {
        double sum = 0;
        int known = 0;
        foreach (Vec3 p in pts)
        {
            int i = Index(move.Apply(p));
            if (i < 0 || _grid[i] == 0) continue;
            sum += _grid[i];
            known++;
        }
        return (0.1 * sum / Math.Max(1, pts.Count), known / (double)Math.Max(1, pts.Count));
    }

    /// <summary>The best place for the points within <paramref name="reach"/> [m] and <paramref name="turn"/> [rad].</summary>
    /// <param name="keep">So much more of the points has to agree for every metre it is moved: along a plain wall many places are as
    /// good, and what is there already is likelier.</param>
    public FitResult Find(IReadOnlyList<Vec3> pts, double reach, double turn, double keep = 0)
    {
        Vec3 c = Vec3.Zero;
        foreach (Vec3 p in pts) c += p;
        c *= 1.0 / pts.Count;
        // some of the points will do for the coarse look
        var few = new List<Vec3>();
        for (int i = 0; i < pts.Count; i += 1 + pts.Count / 160) few.Add(pts[i] - c);
        const double yawStep = 4 * MathUtil.Deg;
        int m = (int)Math.Ceiling(turn / yawStep), n = (int)Math.Ceiling(reach / Cell), w = 2 * n + 1;
        int yaws = turn >= Math.PI - 1e-6 ? 90 : 2 * m + 1;
        double Yaw(int a) => (a - yaws / 2) * yawStep;
        var score = new int[yaws * w * w];
        Parallel.For(0, yaws, a =>
        {
            double cs = Math.Cos(Yaw(a)), sn = Math.Sin(Yaw(a));
            // the points as grid cells once; then every shift is whole cells
            foreach (Vec3 p in few)
            {
                int i0 = (int)Math.Floor((c.X + cs * p.X - sn * p.Y - _x0) / Cell), j0 = (int)Math.Floor((c.Y + sn * p.X + cs * p.Y - _y0) / Cell), k = (int)Math.Floor((c.Z + p.Z - _z0) / Cell);
                if (k < 0 || k >= _nz) continue;
                for (int y = 0; y < w; y++)
                {
                    int j = j0 + y - n;
                    if (j < 0 || j >= _n) continue;
                    int row = (k * _n + j) * _n, at = (a * w + y) * w;
                    for (int x = Math.Max(0, n - i0), end = Math.Min(w, _n - i0 + n); x < end; x++) score[at + x] += _grid[row + i0 + x - n];
                }
            }
        });
        if (keep > 0)
            for (int i = 0; i < score.Length; i++) score[i] -= (int)(10 * keep * few.Count * Cell * MathUtil.Hypot(i % w - n, i / w % w - n));
        int top = 0;
        for (int i = 1; i < score.Length; i++) if (score[i] > score[top]) top = i;
        (double Yaw, double X, double Y) Of(int i) => (Yaw(i / (w * w)), (i % w - n) * Cell, (i / w % w - n) * Cell);
        var best = Of(top);
        double rival = -1;
        for (int i = 0; i < score.Length; i++)
        {
            if (0.1 * score[i] / few.Count <= rival) continue;
            var o = Of(i);
            if (MathUtil.Hypot(o.X - best.X, o.Y - best.Y) > 0.45 || Math.Abs(Pose4.Wrap(o.Yaw - best.Yaw)) > 14 * MathUtil.Deg) rival = 0.1 * score[i] / few.Count;
        }

        // the points themselves: smaller and smaller steps while it gets better
        // (not up and down: walls do not tell, and every unit knows its height from the floor)
        double[] at3 = { best.X, best.Y, best.Yaw };
        double Closeness(double[] v)
        {
            MapMove mv = MapMove.About(c, v[2], new Vec3(v[0], v[1], 0));
            double s = -0.15 * keep * pts.Count * MathUtil.Hypot(v[0], v[1]);
            foreach (Vec3 p in pts) s += 0.15 - Distance(mv.Apply(p));
            return s;
        }
        double now = Closeness(at3);
        foreach (double step in new[] { 0.06, 0.03, 0.015 })
            for (int round = 0; round < 8; round++)
            {
                bool better = false;
                for (int k = 0; k < 3; k++)
                    foreach (int sign in new[] { 1, -1 })
                    {
                        var v = (double[])at3.Clone();
                        v[k] += sign * (k == 2 ? step * 0.6 : step);
                        double s = Closeness(v);
                        if (s <= now) continue;
                        (at3, now, better) = (v, s, true);
                    }
                if (!better) break;
            }
        MapMove move = MapMove.About(c, at3[2], new Vec3(at3[0], at3[1], 0));
        int near = 0;
        foreach (Vec3 p in pts) if (Distance(move.Apply(p)) < 0.10) near++;
        return new FitResult(move, Agree(pts, default).Agreement, Agree(pts, move).Agreement, near / (double)pts.Count, rival);
    }
}
