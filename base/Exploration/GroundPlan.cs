using System;
using System.Collections.Generic;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;

namespace LeftBelow.Base.Exploration;

/// <summary>
/// Where one unit can go on a floor as far as the shared map tells, in squares of <see cref="Cell"/>: made from the points of
/// the map when a way is asked for. What nobody has seen counts as open but dear, so the way goes over known ground when it can and into
/// the dark when it must.
/// </summary>
public sealed class GroundPlan
{
    public const double Cell = 0.1;
    /// <summary>A unit keeps this much more distance where there is room [m].</summary>
    private const double Berth = 0.2;
    private const double Hole = 0.13, Noise = 0.03;

    private readonly MapBounds _b;
    private readonly int _n;
    private readonly byte[] _hits;
    private readonly ushort[] _deep, _flat;
    private readonly bool[] _seen;
    private readonly double[] _off;
    private readonly double _half;
    /// <summary>How far each square is from the nearest closed zone (null: there is none).</summary>
    private double[]? _shut;
    private NoGoZone[] _zones = Array.Empty<NoGoZone>();
    /// <summary>Kept from the edge of a zone beside the unit's own half width [m], always and where there is room: it cuts corners a little.</summary>
    private const double Fence = 0.12, WideFence = 0.35;

    private GroundPlan(MapBounds bounds, double half)
    {
        _b = bounds;
        _half = half;
        _n = (int)Math.Ceiling(bounds.Size / Cell);
        _hits = new byte[_n * _n];
        (_deep, _flat) = (new ushort[_n * _n], new ushort[_n * _n]);
        _seen = new bool[_n * _n];
        _off = new double[_n * _n];
    }

    /// <param name="avoid">Places where units of this kind got stuck, whatever the map says.</param>
    public static GroundPlan? Of(SiteMap site, Footprint f, IReadOnlyList<(Vec2 At, double Reach)>? avoid = null)
    {
        if (site.Stations.Count == 0) return null;
        var g = new GroundPlan(site.Stations[0].Bounds, f.HalfWidth);
        foreach (BaseStation s in site.Stations)
        {
            Mapper m = s.Nav;
            var floor = new Ground(g._b, m, s.Map.FloorLevel() ?? 0);
            for (int c = 0; c < m.Count; c++)
                if (m.Occupied(c)) g.Add(m.Position(c), floor, f, 1);
                else if (m.CellCentre(c) is var p && p.Z - floor.At(p) < 0.5 && g.Index(new Vec2(p.X, p.Y)) is >= 0 and var free) g._seen[free] = true;
            LaserMap far = s.Sweeps;
            for (int c = 0; c < far.Count; c++) if (far.Hits(c) >= 2) g.Add(far[c], floor, f, 2);
        }
        if (avoid is not null)
            foreach (var (at, reach) in avoid)
                for (int s = 0; s < g._hits.Length; s++) if ((g.Centre(s) - at).Length < reach) g._hits[s] = 9;
        g.Measure();
        g.Shut(site.Zones);
        return g;
    }

    /// <summary>The height of the floor from place to place: a unit's own height drifts by some centimetres as it goes, and what was
    /// floor yesterday would stand up as an edge. In every square of <see cref="Wide"/> the height most points lie at.</summary>
    private sealed class Ground
    {
        private const double Wide = 0.4, Band = 0.18, Bin = 0.02;
        private const int Bins = 18;
        private readonly double _origin, _level;
        private readonly int _n;
        private readonly float[] _z;

        public Ground(MapBounds b, Mapper m, double level)
        {
            (_origin, _level, _n) = (b.Origin, level, (int)Math.Ceiling(b.Size / Wide));
            var count = new int[_n * _n * Bins];
            for (int c = 0; c < m.Count; c++)
            {
                if (!m.Occupied(c)) continue;
                Vec3 p = m.Position(c);
                int k = (int)Math.Floor((p.Z - level + Band) / Bin), s = Square(p);
                if (k >= 0 && k < Bins && s >= 0) count[s * Bins + k]++;
            }
            _z = new float[_n * _n];
            for (int s = 0; s < _z.Length; s++)
            {
                int most = 0, best = -1;
                for (int k = 0; k + 1 < Bins; k++)
                {
                    int here = count[s * Bins + k] + count[s * Bins + k + 1];
                    if (here > most) (most, best) = (here, k);
                }
                _z[s] = most >= 8 ? (float)(level - Band + (best + 1) * Bin) : float.NaN;
            }
        }

        private int Square(Vec3 p)
        {
            int i = (int)Math.Floor((p.X - _origin) / Wide), j = (int)Math.Floor((p.Y - _origin) / Wide);
            return i < 0 || j < 0 || i >= _n || j >= _n ? -1 : j * _n + i;
        }

        public double At(Vec3 p)
        {
            int s = Square(p);
            if (s < 0) return _level;
            if (!float.IsNaN(_z[s])) return _z[s];
            // as next to it
            double sum = 0;
            int n = 0;
            for (int j = Math.Max(0, s / _n - 1); j <= Math.Min(_n - 1, s / _n + 1); j++)
                for (int i = Math.Max(0, s % _n - 1); i <= Math.Min(_n - 1, s % _n + 1); i++)
                    if (!float.IsNaN(_z[j * _n + i])) { sum += _z[j * _n + i]; n++; }
            return n > 0 ? sum / n : _level;
        }
    }

    private void Add(Vec3 p, Ground floor, Footprint f, int weight)
    {
        int s = Index(new Vec2(p.X, p.Y));
        if (s < 0) return;
        double h = p.Z - floor.At(p);
        _seen[s] = true;
        if (h > f.Step + Noise && h < f.Top) _hits[s] = (byte)Math.Min(9, _hits[s] + weight);
        else if (h < -Hole && !f.Flies) _deep[s]++;
        else if (h < f.Step) _flat[s]++;
    }

    /// <summary>One point alone is noise more often than a thing.</summary>
    private bool Blocked(int s) => _hits[s] >= 2 || _deep[s] >= 2 && _flat[s] == 0;

    /// <summary>How far each square is from what stops the unit, up to where it does not matter any more.</summary>
    private void Measure()
    {
        double most = _half + Berth + Cell;
        int r = (int)Math.Ceiling(most / Cell);
        Array.Fill(_off, most);
        for (int s = 0; s < _hits.Length; s++)
        {
            if (!Blocked(s)) continue;
            int i0 = s % _n, j0 = s / _n;
            for (int j = Math.Max(0, j0 - r); j <= Math.Min(_n - 1, j0 + r); j++)
                for (int i = Math.Max(0, i0 - r); i <= Math.Min(_n - 1, i0 + r); i++)
                {
                    double d = Cell * Math.Sqrt((i - i0) * (i - i0) + (j - j0) * (j - j0));
                    if (d < _off[j * _n + i]) _off[j * _n + i] = d;
                }
        }
    }

    private void Shut(NoGoZone[] zones)
    {
        if (zones.Length == 0) return;
        _zones = zones;
        _shut = new double[_n * _n];
        for (int s = 0; s < _shut.Length; s++) _shut[s] = Edge(Centre(s));
    }

    /// <summary>How far a place is from the nearest zone [m].</summary>
    private double Edge(Vec2 p)
    {
        double d = double.PositiveInfinity;
        foreach (NoGoZone z in _zones) d = Math.Min(d, z.From(p));
        return d;
    }

    /// <summary>The unit would stick into a closed zone there.</summary>
    private bool Barred(int s) => _shut is not null && s >= 0 && _shut[s] < _half + Fence;

    /// <summary>Whether the straight line keeps out of the zones; out of one the unit stands in, or too close to, it may lead,
    /// but never through it.</summary>
    public bool Allowed(Vec2 a, Vec2 b)
    {
        if (_shut is null) return true;
        double was = Edge(a), least = _half + Fence;
        Vec2 d = b - a;
        int steps = Math.Max(1, (int)Math.Ceiling(d.Length / (0.4 * Cell)));
        for (int i = 1; i <= steps; i++)
        {
            double now = Edge(a + d * ((double)i / steps));
            if (now < least && (was >= least || now < was - 1e-9)) return false;
            was = now;
        }
        return was >= least;
    }

    public int Index(Vec2 p)
    {
        int i = (int)Math.Floor((p.X - _b.Origin) / Cell), j = (int)Math.Floor((p.Y - _b.Origin) / Cell);
        return i < 0 || j < 0 || i >= _n || j >= _n ? -1 : j * _n + i;
    }

    public Vec2 Centre(int s) => new(_b.Origin + (s % _n + 0.5) * Cell, _b.Origin + (s / _n + 0.5) * Cell);
    /// <summary>Somebody has seen the ground there.</summary>
    public bool Seen(Vec2 p) => Index(p) is >= 0 and var s && _seen[s];

    /// <summary>The unit fits there as far as anybody knows.</summary>
    public bool Fits(Vec2 p) => Index(p) is >= 0 and var s && _off[s] >= _half && !Barred(s);

    private double Cost(int s) => (_shut is null ? 0 : Barred(s) ? 8 : 4 * Math.Max(0, 1 - (_shut[s] - _half) / WideFence)) + (_seen[s] ? 1 : 2.5) + 3 * Math.Max(0, 1 - (_off[s] - _half) / Berth);

    /// <summary>Whether the straight line is free for the unit.</summary>
    public bool Free(Vec2 a, Vec2 b)
    {
        if (!Allowed(a, b)) return false;
        Vec2 d = b - a;
        int steps = Math.Max(1, (int)Math.Ceiling(d.Length / (0.4 * Cell)));
        for (int i = 0; i <= steps; i++)
        {
            Vec2 p = a + d * ((double)i / steps);
            if ((p - a).Length > 0.3 && !(Index(p) is >= 0 and var s && _off[s] >= _half)) return false; // (it stands where it stands)
        }
        return true;
    }

    /// <summary>The way from <paramref name="from"/> to <paramref name="to"/> as few corners as it takes; to a place the unit does
    /// not fit in it ends at the nearest one where it does. Null: there is none.</summary>
    public List<Vec2>? Way(Vec2 from, Vec2 to)
    {
        int start = Index(from);
        if (start < 0) return null;
        double near = double.PositiveInfinity;
        int goal = -1;
        var dist = new double[_n * _n];
        var back = new int[_n * _n];
        Array.Fill(dist, double.PositiveInfinity);
        Array.Fill(back, -1);
        var queue = new PriorityQueue<int, (double, int)>();
        dist[start] = 0;
        queue.Enqueue(start, (0, start));
        while (queue.TryDequeue(out int s, out var key))
        {
            if (key.Item1 > dist[s]) continue;
            double left = (Centre(s) - to).Length;
            if (left < near - 1e-9 && !Barred(s)) (near, goal) = (left, s);
            if (left < 0.75 * Cell && !Barred(s)) break;
            bool tight = _off[s] < _half;
            for (int k = 0; k < 8; k++)
            {
                int i = s % _n + Around[k].I, j = s / _n + Around[k].J;
                if (i < 0 || j < 0 || i >= _n || j >= _n) continue;
                int t = j * _n + i;
                // out of a tight spot it stands in it may go, not into another one
                if (_off[t] < _half && !(tight && !Blocked(t) && _off[t] >= _off[s] - 1e-9 && (Centre(t) - from).Length < 0.6)) continue;
                // the same with a zone: out by the shortest way, never deeper or into another one
                if (Barred(t) && !(Barred(s) && (_shut![t] >= _shut[s] - 1e-9 || _shut[t] > 0 && (Centre(t) - from).Length < 0.6))) continue;
                double d = dist[s] + ((k & 1) == 0 ? 1 : Math.Sqrt(2)) * Cell * Cost(t);
                if (d >= dist[t] - 1e-12) continue;
                dist[t] = d;
                back[t] = s;
                queue.Enqueue(t, (d, t));
            }
        }
        if (goal < 0 || goal == start && near > 0.5) return null;
        var squares = new List<int>();
        for (int s = goal; s >= 0 && s != start; s = back[s]) squares.Add(s);
        squares.Reverse();
        var way = new List<Vec2>();
        Vec2 at = from;
        for (int i = 0; i < squares.Count;)
        {
            // as far as the straight line is no worse than the way round
            int j = i;
            for (int k = i + 1; k < squares.Count && k < i + 80; k++) if (Straight(at, squares, i, k)) j = k;
            at = Centre(squares[j]);
            way.Add(at);
            i = j + 1;
        }
        if (near < 0.75 * Cell && way.Count > 0 && !Barred(Index(to))) way[^1] = to;
        return way;
    }

    private bool Straight(Vec2 a, List<int> squares, int i, int k)
    {
        Vec2 b = Centre(squares[k]), d = b - a;
        if (!Allowed(a, b)) return false;
        double round = 0, line = 0;
        for (int q = i; q <= k; q++) round += Cost(squares[q]);
        int steps = Math.Max(1, (int)Math.Ceiling(d.Length / Cell));
        for (int q = 1; q <= steps; q++)
        {
            int s = Index(a + d * ((double)q / steps));
            if (s < 0 || _off[s] < _half) return false;
            line += Cost(s);
        }
        return line <= 1.15 * round + 1;
    }

    private static readonly (int I, int J)[] Around = { (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1), (1, -1) };
}
