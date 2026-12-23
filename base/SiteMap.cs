using System;
using System.Collections.Generic;
using Saltopto.Base.Exploration;
using Saltopto.Base.Mapping;
using Saltopto.Sim.Numerics;

namespace Saltopto.Base;

/// <summary>
/// The one map of a site: what every unit on it has seen, whichever sensor saw it (dToF cells, lidar, a sounder's
/// echoes, the laser line), as one point cloud with one point per <see cref="Cell"/>. The units' base stations keep
/// their own evidence and their own drift correction. One of them is the <see cref="Master"/>: nobody moves its map, and
/// the others are fitted to it (<see cref="Matcher.Mates"/> batch by batch, <see cref="MapFit"/> when they are far off).
/// Not in the reference.
/// </summary>
public sealed class SiteMap
{
    /// <summary>One point per cube of this size [m].</summary>
    public const double Cell = 0.05;

    private readonly List<BaseStation> _stations = new();
    private long _seen = -1;

    public IReadOnlyList<BaseStation> Stations => _stations;
    /// <summary>The points (3 floats each) after the last <see cref="Refresh"/>.</summary>
    public float[] Points { get; private set; } = Array.Empty<float>();
    public int Count => Points.Length / 3;
    /// <summary>Goes up with every new cloud.</summary>
    public int Serial { get; private set; }

    /// <summary>What is open, blocked and unknown on this floor (null before the first unit).</summary>
    public FloorPlan? Plan { get; private set; }

    /// <summary>The unit whose map everybody else's is fitted to.</summary>
    public BaseStation? Master => _stations.Count > 0 ? _stations[0] : null;

    public void Join(BaseStation s)
    {
        foreach (BaseStation o in _stations)
        {
            o.Others.Add(s);
            s.Others.Add(o);
        }
        _stations.Add(s);
        Bind();
        Plan ??= new FloorPlan(s.Bounds);
        s.Looked += (from, ends) => { if (FloorZ is double z) Plan.See(from, ends, z); };
        s.Erased += Replan;
        s.Committed += () => Check(s);
    }

    /// <summary>Makes another unit's map the master.</summary>
    public void Lead(BaseStation s)
    {
        if (!_stations.Remove(s)) return;
        _stations.Insert(0, s);
        Bind();
        foreach (BaseStation o in _stations) o.Fit = null;
        _seen = -1;
    }

    /// <summary>Everybody fits to those before them, nobody to those behind: with no circle two units cannot pull each other
    /// about.</summary>
    private void Bind()
    {
        _found.Clear();
        for (int i = 0; i < _stations.Count; i++)
        {
            _stations[i].Matcher.Mates.Clear();
            for (int j = 0; j < i; j++)
            {
                BaseStation o = _stations[j];
                _stations[i].Matcher.Mates.Add(() => o.Nav);
            }
        }
    }

    // ---- fitting a unit's map to the master map

    /// <summary>Batches between two checks, and in the piece that is checked (about 3 s and 7 s).</summary>
    private const int Every = 8, Piece = 18;
    /// <summary>So many of a unit's last batches are held against its own map from before them.</summary>
    private const int Fresh = 36;
    private readonly Dictionary<BaseStation, (int Count, int Round, MapMove? Pending, int Stop)> _found = new();
    /// <summary>Less than this the batch by batch matching mends by itself.</summary>
    private const double Slight = 0.14, SlightTurn = 5 * MathUtil.Deg;
    /// <summary>Raised when a unit's map was moved to fit.</summary>
    public event Action<BaseStation, MapMove>? Fitted;

    /// <summary>Does what a unit saw agree with the maps before it? If not, and it fits clearly better elsewhere, twice in a row,
    /// that part of its record is moved there.</summary>
    private void Check(BaseStation s)
    {
        int rank = _stations.IndexOf(s);
        if (rank < 0 || s.Matcher.Graph is null) return;
        _found.TryGetValue(s, out var f);
        f.Count++;
        if (f.Count % Every != 0) { _found[s] = f; return; }
        f.Round++;
        int last = s.Matcher.LastNode;
        double floor = s.Map.FloorZ ?? 0;
        // mostly the last seconds; every third time an older piece, where the master may have come by since
        int to = f.Pending is not null ? Math.Min(f.Stop, last) : f.Round % 3 == 0 && last > 2 * Piece ? Piece - 1 + f.Round / 3 * Piece % (last - Piece + 1) : last;
        if (f.Pending is not null && f.Stop >= last - Every) to = last;
        List<Vec3> pts = Few(s.Seen(Math.Max(0, to - Piece + 1), to, floor));
        MapFit? reference = rank > 0 && pts.Count > 0 ? Reference(rank, pts) : null;
        int from = 0;
        if (reference is not null && (reference.Points <= 300 || reference.Agree(pts, default).Known < 0.3)) { if (to == last) s.Fit = null; reference = to == last ? null : reference; }
        // the master, and who is where the master has not been: the last seconds against what it had mapped itself before
        if (reference is null)
        {
            to = last;
            from = Math.Max(0, last - Fresh);
            if (from < Piece) { f.Pending = null; _found[s] = f; return; }
            pts = Few(s.Seen(last - Piece + 1, last, floor));
            reference = s.Before(from);
        }
        MapMove? was = f.Pending;
        f.Pending = null;
        if (pts.Count >= 60 && reference.Points > 300)
        {
            var (agree, known) = reference.Agree(pts, default);
            if (to == last && from == 0) s.Fit = known > 0.3 ? MathUtil.Clamp(agree / known, 0, 1) : null;
            if (agree < 0.55)
            {
                FitResult r = reference.Find(pts, 1.2, 60 * MathUtil.Deg);
                if (!Good(r)) r = reference.Find(pts, 3, Math.PI);
                Vec3 mid = pts[pts.Count / 2];
                double moved = (r.Move.Apply(mid) - mid).Length;
                if (Good(r) && (moved > Slight || Math.Abs(r.Move.Turn) > SlightTurn))
                {
                    if (was is MapMove w && (w.Apply(mid) - r.Move.Apply(mid)).Length < 0.15 && Math.Abs(Pose4.Wrap(w.Turn - r.Move.Turn)) < 4 * MathUtil.Deg)
                    {
                        int cut = Cut(s, reference, r.Move, from, to, floor);
                        s.MoveFrom(cut, r.Move);
                        if (from == 0) s.Fit = MathUtil.Clamp(r.After, 0, 1);
                        Replan();
                        _found[s] = f;
                        Fitted?.Invoke(s, r.Move);
                        return;
                    }
                    (f.Pending, f.Stop) = (r.Move, to);
                }
            }
        }
        _found[s] = f;
    }

    private static bool Good(FitResult r) => r.Near > 0.6 && r.After > 0.5 && r.After > r.Before + 0.15 && r.Rival < 0.85 * r.After;

    private static List<Vec3> Few(List<Vec3> pts)
    {
        const int most = 500;
        if (pts.Count <= most) return pts;
        var few = new List<Vec3>(most);
        for (int i = 0; i < most; i++) few.Add(pts[(int)((long)i * pts.Count / most)]);
        return few;
    }

    /// <summary>From where on the record is to be moved: everything before agrees better as it lies, everything after moved.
    /// Where the master map says nothing about it, the cut goes where the unit leaned most (it fell).</summary>
    private static int Cut(BaseStation s, MapFit reference, MapMove move, int from, int upTo, double floor)
    {
        const int step = 6;
        int n = (upTo - from) / step + 1;
        var gain = new double[n];
        for (int i = 0; i < n; i++)
        {
            List<Vec3> pts = Few(s.Seen(from + i * step, Math.Min(upTo, from + i * step + step - 1), floor));
            if (pts.Count >= 20) gain[i] = reference.Agree(pts, move).Agreement - reference.Agree(pts, default).Agreement;
            if (Math.Abs(gain[i]) < 0.08) gain[i] = 0;
        }
        double sum = 0, best = double.NegativeInfinity;
        var after = new double[n];
        for (int i = n - 1; i >= 0; i--) { sum += gain[i]; after[i] = sum; best = Math.Max(best, sum); }
        int cut = from;
        double lean = -1;
        for (int i = 0; i < n; i++)
        {
            if (after[i] < best - 1e-9) continue;
            for (int k = from + i * step; k < Math.Min(upTo + 1, from + i * step + step); k++)
            {
                double l = s.Lean(k);
                if (l > lean + 0.05) (lean, cut) = (l, k);
            }
        }
        return cut;
    }

    /// <summary>What the units before <paramref name="rank"/> have mapped, as far round <paramref name="pts"/> as they may belong.</summary>
    private MapFit Reference(int rank, List<Vec3> pts)
    {
        double x0 = 1e9, x1 = -1e9, y0 = 1e9, y1 = -1e9;
        foreach (Vec3 p in pts) (x0, x1, y0, y1) = (Math.Min(x0, p.X), Math.Max(x1, p.X), Math.Min(y0, p.Y), Math.Max(y1, p.Y));
        const double round = 4.5;
        bool Near(Vec3 p) => p.X > x0 - round && p.X < x1 + round && p.Y > y0 - round && p.Y < y1 + round;
        var fit = new MapFit(_stations[0].Bounds);
        for (int i = 0; i < rank; i++)
        {
            Mapper m = _stations[i].Nav;
            for (int c = 0; c < m.Count; c++) if (!m.Occupied(c) && m.CellCentre(c) is var p && Near(p)) fit.AddFree(p);
        }
        var taken = new HashSet<(int, int, int)>();
        for (int i = 0; i < rank; i++)
        {
            Mapper m = _stations[i].Nav;
            for (int c = 0; c < m.Count; c++)
                if (m.Occupied(c) && m.Position(c) is var p && Near(p) && taken.Add(CellOf(p))) fit.AddPoint(p);
            LaserMap far = _stations[i].Sweeps;
            for (int c = 0; c < far.Count; c++)
                if (far.Hits(c) >= 2 && far[c] is var p && Near(p) && taken.Add(CellOf(p))) fit.AddPoint(p);
        }
        return fit;
    }

    /// <summary>A unit's last seconds were erased: the plan again from what all of them have left.</summary>
    private void Replan()
    {
        Plan!.Clear();
        if (FloorZ is not double z) return;
        foreach (BaseStation s in _stations) s.EveryLook((from, ends) => Plan.See(from, ends, z));
    }

    /// <summary>The floor's height, from the first unit that knows it.</summary>
    public double? FloorZ
    {
        get
        {
            foreach (BaseStation s in _stations) if (s.Map.FloorZ is double z) return z;
            return null;
        }
    }

    /// <summary>Floor on the map [m²], every square once however many units saw it.</summary>
    public double FloorArea(double cell = 0.25)
    {
        var squares = new HashSet<long>();
        foreach (BaseStation s in _stations) s.Map.FloorSquares(squares, cell);
        return squares.Count * cell * cell;
    }

    /// <summary>The nearest cell of any unit's map.</summary>
    public Vec3? Nearest(Vec3 p, double reach)
    {
        Vec3? best = null;
        foreach (BaseStation s in _stations)
            if (s.Map.Nearest(p, reach, out Vec3 at) >= 0 && (best is not Vec3 b || (at - p).Length < (b - p).Length)) best = at;
        return best;
    }

    private static (int, int, int) CellOf(Vec3 p) => ((int)Math.Floor(p.X / Cell), (int)Math.Floor(p.Y / Cell), (int)Math.Floor(p.Z / Cell));

    /// <summary>Makes the cloud again if anything came in since; false when it is as it was. Reads the stations only
    /// (their display snapshots), so when it is called changes nothing in a run.</summary>
    public bool Refresh()
    {
        long now = 0;
        foreach (BaseStation s in _stations) now += s.DisplaySerial + (long)s.Laser.Version;
        if (now == _seen) return false;
        _seen = now;
        var taken = new Dictionary<(int, int, int), Vec3>();
        var pts = new List<float>();
        void Put(Vec3 p)
        {
            pts.Add((float)p.X); pts.Add((float)p.Y); pts.Add((float)p.Z);
        }
        // the dToF maps first: they are filtered and drift-corrected cell by cell. The master's as it is, from the others what
        // is not there yet: not a second wall next to the first, nor one where those before looked through
        for (int k = 0; k < _stations.Count; k++)
        {
            if (_stations[k].DisplayPoints is not { } pc) continue;
            var mine = new List<Vec3>();
            for (int i = 0; i < pc.Count; i++)
            {
                var p = new Vec3(pc.Positions[i * 3], pc.Positions[i * 3 + 1], pc.Positions[i * 3 + 2]);
                if (taken.ContainsKey(CellOf(p)) || (k > 0 && (Beside(taken, CellOf(p), p, Doubled) || LookedThrough(p, k)))) continue;
                if (k > 0) mine.Add(p);
                else if (taken.TryAdd(CellOf(p), p)) Put(p);
            }
            foreach (Vec3 p in mine) if (taken.TryAdd(CellOf(p), p)) Put(p);
        }
        // then what only the lidars and the sounders saw: where the dToF has no point next to it and did not look through
        for (int k = 0; k < _stations.Count; k++)
        {
            BaseStation s = _stations[k];
            LaserMap far = s.Sweeps;
            var mine = new List<Vec3>();
            for (int i = 0; i < far.Count; i++)
            {
                if (far.Hits(i) < 2) continue;
                Vec3 p = far[i];
                var c = CellOf(p);
                if (taken.ContainsKey(c) || Beside(taken, c, p, k > 0 ? Doubled : 0.8 * Cell) || LookedThrough(p, _stations.Count)) continue;
                if (k > 0) { mine.Add(p); continue; }
                taken[c] = p;
                Put(p);
            }
            foreach (Vec3 p in mine) if (taken.TryAdd(CellOf(p), p)) Put(p);
            // the laser line is there for its detail: all of it
            if (s.LaserFramesReceived > 0) for (int i = 0; i < s.Laser.Count; i++) Put(s.Laser[i]);
        }
        Points = pts.ToArray();
        Serial++;
        return true;
    }

    /// <summary>A point this near to one of a unit before is the same wall again [m].</summary>
    private const double Doubled = 0.11;

    private static bool Beside(Dictionary<(int, int, int), Vec3> taken, (int X, int Y, int Z) c, Vec3 p, double reach)
    {
        bool At(int x, int y, int z) => taken.TryGetValue((c.X + x, c.Y + y, c.Z + z), out Vec3 q) && (q - p).Length < reach;
        if (At(1, 0, 0) || At(-1, 0, 0) || At(0, 1, 0) || At(0, -1, 0) || At(0, 0, 1) || At(0, 0, -1)) return true;
        if (reach <= Cell) return false;
        for (int z = -2; z <= 2; z++)
            for (int y = -2; y <= 2; y++)
                for (int x = -2; x <= 2; x++) if (At(x, y, z)) return true;
        return false;
    }

    /// <summary>One of the first <paramref name="ranks"/> units saw that there is nothing here.</summary>
    private bool LookedThrough(Vec3 p, int ranks)
    {
        for (int i = 0; i < ranks; i++) if (_stations[i].Map.KnownFree(p)) return true;
        return false;
    }
}
