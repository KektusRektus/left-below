using System;
using System.Collections.Generic;
using LeftBelow.Base.Exploration;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Base;

/// <summary>
/// The one map of a site: what every unit on it has seen, whichever sensor saw it (dToF cells, lidar, a sounder's
/// echoes, the laser line), as one point cloud with one point per <see cref="Cell"/>. The units' base stations keep
/// their own evidence and their own drift correction. One of them is the <see cref="Master"/>: nobody moves its map, and
/// the others are fitted to it (<see cref="Matcher.Mates"/> batch by batch, <see cref="MapFit"/> when they are far off).
/// Not in the reference.
/// </summary>
public sealed partial class SiteMap
{
    /// <summary>One point per cube of this size [m].</summary>
    public const double Cell = 0.05;

    private readonly List<BaseStation> _stations = new();
    private long _seen = -1;

    public IReadOnlyList<BaseStation> Stations => _stations;
    /// <summary>The points (3 floats each) after the last <see cref="Refresh"/>.</summary>
    public float[] Points { get; private set; } = Array.Empty<float>();
    public int Count => Points.Length / 3;
    /// <summary>What can be pushed about, for the picture only: no unit's place and no plan depends on it.</summary>
    public List<Vec3> Movables() => Mapping.Movables.Together(_stations);
    /// <summary>Changes when there is something new to be seen of them.</summary>
    public int MovablesVersion { get { int v = 0; foreach (BaseStation s in _stations) v += s.Movables.Version; return v; } }
    /// <summary>Points that hang alone are left out and walls evened a little (<see cref="CloudFilter"/>).</summary>
    public bool Clean { get; set; } = true;
    /// <summary>So many points the cleaning left out of the last cloud.</summary>
    public int Dropped { get; private set; }
    /// <summary>Goes up with every new cloud.</summary>
    public int Serial { get; private set; }

    /// <summary>What is open, blocked and unknown on this floor (null before the first unit).</summary>
    public FloorPlan? Plan { get; private set; }

    /// <summary>The unit whose map everybody else's is fitted to: the one chosen to lead, or the first with a lidar if that one
    /// has none (without one a unit drifts far more, and all the others would with it).</summary>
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
        Plan ??= Blank(s.Bounds);
        s.Looked += Look;
        s.Erased += Replan;
        s.Committed += () => { _now = Math.Max(_now, s.Now); SavePlan(); Check(s); };
    }

    /// <summary>Makes another unit's map the master.</summary>
    public void Lead(BaseStation s)
    {
        if (!_stations.Remove(s)) return;
        _stations.Insert(0, s);
        _lidars = 0;
        Rank();
        Bind();
        foreach (BaseStation o in _stations) o.Fit = null;
        _seen = -1;
    }

    private int _lidars;

    /// <summary>Those with a lidar first, otherwise as they were. True: one more or less has one.</summary>
    private bool Rank()
    {
        int lidars = 0;
        foreach (BaseStation o in _stations) if (o.Surveys) lidars++;
        if (lidars == _lidars) return false;
        _lidars = lidars;
        var order = new List<BaseStation>(_stations.Count);
        foreach (BaseStation o in _stations) if (o.Surveys) order.Add(o);
        foreach (BaseStation o in _stations) if (!o.Surveys) order.Add(o);
        _stations.Clear();
        _stations.AddRange(order);
        return true;
    }

    /// <summary>Everybody fits to those before them, nobody to those behind: with no circle two units cannot pull each other
    /// about.</summary>
    private void Bind()
    {
        _found.Clear();
        for (int i = 0; i < _stations.Count; i++)
        {
            _stations[i].Matcher.Mates.Clear();
            _stations[i].Ahead.Clear();
            for (int j = 0; j < i; j++)
            {
                BaseStation o = _stations[j];
                _stations[i].Ahead.Add(o);
                // batch by batch a unit without a lidar does worse on the lidar units' maps than on its own (what its few zones see
                // of a wall and what stands by it is not the same); its pieces are fitted when they are off (Check)
                if (_stations[i].Surveys || !o.Surveys) _stations[i].Matcher.Mates.Add(() => o.Nav);
            }
        }
    }

    // ---- fitting a unit's map to the master map

    /// <summary>Batches between two checks, and in the piece that is checked (about 3 s and 7 s).</summary>
    private const int Every = 8, Piece = 18;
    /// <summary>So many of a unit's last batches are held against its own map from before them.</summary>
    private const int Fresh = 36;
    private readonly Dictionary<BaseStation, (int Count, int Round, MapMove? Pending, int Stop, int Agreed)> _found = new();
    /// <summary>Less than this the batch by batch matching mends by itself.</summary>
    private const double Slight = 0.14, SlightTurn = 5 * MathUtil.Deg;
    /// <summary>Raised when a unit's map was moved to fit.</summary>
    public event Action<BaseStation, MapMove>? Fitted;

    /// <summary>Does what a unit saw agree with the maps before it? If not, and it fits clearly better elsewhere, twice in a row,
    /// that part of its record is moved there.</summary>
    private void Check(BaseStation s)
    {
        if (Rank()) Bind();
        int rank = _stations.IndexOf(s);
        if (rank < 0 || s.Matcher.Graph is null || !s.Shifts) return;
        _found.TryGetValue(s, out var f);
        f.Count++;
        if (s.Held && (rank == 0 || s.LastSweep is { Mates: > 0.3 })) { f.Pending = null; _found[s] = f; return; } // (its lidar lies on the map)
        if (s.Marked) { f.Pending = null; _found[s] = f; return; } // (a relay that knows its place says it is where it thinks it is)
        int last = s.Matcher.LastNode;
        if (s.LostSince is int since && last - since >= 4)
        {
            // its scans fit no more: at once, before it is out of reach, and with nothing from before
            f.Pending = f.Count % 3 == 0 ? Find(s, rank, since, last, f.Pending) : f.Pending;
            _found[s] = f;
            return;
        }
        if (f.Count % Every != 0) { _found[s] = f; return; }
        f.Round++;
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
            if (to == last && agree >= 0.55) f.Agreed = last;
            // against its own map only what tipped over since it last lay right there: on its feet a unit drifts by little, which relays,
            // loops and sweeps mend, and rooms look alike, so a place that fits better is nearly always the wrong one
            if (agree < 0.55 && (from == 0 ? known > KnownGround || Fell(s, last - Fresh, last) : Fell(s, f.Agreed, last)))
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

    /// <summary>Looks for a unit that does not know where it is since graph node <paramref name="since"/>, on the maps of those
    /// before it or on its own from before. Found twice in the same place it is moved there; returns the place found once.</summary>
    private MapMove? Find(BaseStation s, int rank, int since, int last, MapMove? was)
    {
        double floor = s.Map.FloorZ ?? 0;
        List<Vec3> pts = Few(s.Seen(Math.Max(since, last - Piece + 1), last, floor));
        if (pts.Count < 60) return null;
        for (int own = rank > 0 ? 0 : 1; own < 2; own++)
        {
            MapFit reference = own == 0 ? Reference(rank, pts) : s.Before(since);
            if (reference.Points <= 300) continue;
            FitResult r = reference.Find(pts, 1.2, 60 * MathUtil.Deg);
            if (!Good(r)) r = reference.Find(pts, 3, Math.PI);
            if (!Good(r)) continue;
            Vec3 mid = pts[pts.Count / 2];
            if (was is not MapMove w || (w.Apply(mid) - r.Move.Apply(mid)).Length > 0.2 || Math.Abs(Pose4.Wrap(w.Turn - r.Move.Turn)) > 5 * MathUtil.Deg) return r.Move;
            s.MoveFrom(since, r.Move);
            Replan();
            Fitted?.Invoke(s, r.Move);
            return null;
        }
        return null;
    }

    /// <summary>With less than this share of what a unit sees on any map it has come somewhere new.</summary>
    private const double KnownGround = 0.2;

    /// <summary>It tipped over between two nodes of its record: it may be anywhere.</summary>
    private static bool Fell(BaseStation s, int first, int last)
    {
        for (int n = Math.Max(0, first); n <= last; n++) if (s.Lean(n) > 0.3) return true;
        return false;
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

    /// <summary>A unit's record was moved or cut: the plan again from what all of them have on record. When that is much it is made
    /// on another thread and takes over some seconds later.</summary>
    private void Replan()
    {
        // from the last save before anything that changed
        while (_plans.Count > 0 && !Holds(_plans[^1])) _plans.RemoveAt(_plans.Count - 1);
        foreach (BaseStation s in _stations) (s.ChangedFrom, s.Stale) = ((int.MaxValue, int.MaxValue), false);
        _planning = null;
        _planned = _now;
        FloorPlan? save = _plans.Count > 0 ? _plans[^1].Plan : null;
        var looks = new List<Func<(Vec3 From, IReadOnlyList<Vec3> Ends)>>();
        double? floor = FloorZ;
        if (floor is not null)
            foreach (BaseStation s in _stations) s.EveryLook(looks, _plans.Count > 0 ? _plans[^1].Seen.GetValueOrDefault(s) : default);
        FloorPlan Make()
        {
            FloorPlan plan = save?.Copy() ?? Blank(_stations[0].Bounds);
            foreach (var look in looks) { var (from, ends) = look(); plan.See(from, ends, floor!.Value); }
            return plan;
        }
        if (looks.Count < PlanAside) { Plan!.Restore(Make()); return; }
        int due = PlanBatches + looks.Count / PlanLooks;
        _planning = new Planning(System.Threading.Tasks.Task.Run(Make), _batches + due * _stations.Count, _now + due * BaseStation.BatchTime, new());
    }

    private double _now, _planned = double.NegativeInfinity;
    /// <summary>When relays or a loop moved a record the plan follows, but is made anew no more often than this [s].</summary>
    public double PlanRest { get; set; } = 10;
    /// <summary>A plan in the making, the batch it takes over with, not before when [s], and what was looked at since it was begun.</summary>
    private sealed record Planning(System.Threading.Tasks.Task<FloorPlan> Plan, int Due, double Until, List<(Vec3 From, IReadOnlyList<Vec3> Ends)> Since);
    private Planning? _planning;
    /// <summary>From so many looks on the plan is made aside.</summary>
    public int PlanAside { get; set; } = 1000;
    /// <summary>It takes over after so many batches of every unit (about 3 s), one more for every so many looks: counted, so that a
    /// run is the same however fast the computer is.</summary>
    private const int PlanBatches = 8, PlanLooks = 2000;
    /// <summary>Plans made that way so far.</summary>
    public int PlansAside { get; private set; }

    private void Look(Vec3 from, IReadOnlyList<Vec3> ends)
    {
        if (FloorZ is not double z) return;
        Plan!.See(from, ends, z);
        _planning?.Since.Add((from, ends));
    }

    /// <summary>The plan as it was, and how much of each unit's record was in it.</summary>
    private readonly List<(int Batch, FloorPlan Plan, Dictionary<BaseStation, (int Frames, int Scans)> Seen)> _plans = new();
    private int _batches;
    /// <summary>Batches of all units between two saves of the plan.</summary>
    private const int PlanEvery = 160;

    private static bool Holds((int Batch, FloorPlan Plan, Dictionary<BaseStation, (int Frames, int Scans)> Seen) save)
    {
        foreach (var (s, n) in save.Seen) if (n.Frames > s.ChangedFrom.Frames || n.Scans > s.ChangedFrom.Scans) return false; // (the order does not matter)
        return true;
    }

    private void SavePlan()
    {
        if (FloorZ is not double z) return;
        _batches++;
        if (_planning is { } p)
        {
            if (_batches < p.Due || _now < p.Until) return; // (the plan that serves is out of date: not to be kept)
            _planning = null;
            Plan!.Restore(p.Plan.Result);
            foreach (var (from, ends) in p.Since) Plan.See(from, ends, z);
            PlansAside++;
        }
        foreach (BaseStation s in _stations)
        {
            if (!s.Stale) continue;
            if (_now >= _planned + PlanRest) Replan();
            return;
        }
        if (_batches - (_plans.Count > 0 ? _plans[^1].Batch : 0) < PlanEvery) return;
        var seen = new Dictionary<BaseStation, (int, int)>();
        foreach (BaseStation s in _stations) seen[s] = s.OnRecord;
        _plans.Add((_batches, Plan!.Copy(), seen));
        for (int i = _plans.Count - 2; i >= 1; i--)
            if (_plans[i + 1].Batch - _plans[i - 1].Batch < 0.7 * (_batches - _plans[i - 1].Batch)) _plans.RemoveAt(i);
    }

    /// <summary>The floor's height, from the first unit that knows it.</summary>
    public double? FloorZ
    {
        get
        {
            foreach (BaseStation s in _stations) if (s.Map.FloorZ is double z) return z;
            return _oldFloor;
        }
    }

    /// <summary>Floor on the map [m²], every square once however many units saw it.</summary>
    public double FloorArea(double cell = 0.25) => FloorSquares(cell).Count * cell * cell;

    /// <summary>The squares <see cref="FloorArea"/> counts.</summary>
    public HashSet<long> FloorSquares(double cell = 0.25)
    {
        var squares = cell == OldCell ? new HashSet<long>(_oldSquares) : new HashSet<long>();
        foreach (BaseStation s in _stations) s.FloorSquares(squares, cell);
        return squares;
    }

    /// <summary>How much of such squares lies between two corners [m²].</summary>
    public static double AreaIn(HashSet<long> squares, Vec2 min, Vec2 max, double cell = 0.25)
    {
        int n = 0;
        for (long i = (long)Math.Floor(min.X / cell); i * cell < max.X; i++)
            for (long j = (long)Math.Floor(min.Y / cell); j * cell < max.Y; j++) if (squares.Contains(i * 1_000_003L + j)) n++;
        return n * cell * cell;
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
        bool any = false;
        foreach (bool made in Refreshing()) any |= made;
        return any;
    }

    /// <summary>The same in small pieces, for a view that has pictures to draw in between: goes on a little with every step and
    /// yields true once the new cloud is there (nothing when nothing came in). What arrives meanwhile is in the next one.</summary>
    public IEnumerable<bool> Refreshing()
    {
        int done = 0;
        const int piece = 400;
        long now = 0;
        foreach (BaseStation s in _stations) now += s.DisplaySerial + (long)s.Laser.Version;
        if (now == _seen) yield break;
        _seen = now;
        var taken = new Dictionary<(int, int, int), Vec3>();
        var pts = new List<Vec3>();
        void Put(Vec3 p) => pts.Add(p);
        // where the lidars saw something standing, a unit without one adds nothing: it would be the same wall a little off
        var walls = new HashSet<(int, int, int)>();
        foreach (BaseStation s in _stations.ToArray())
        {
            if (!s.Surveys) continue;
            for (int i = 0; i < s.Sweeps.Count; i++)
            {
                if (++done % (4 * piece) == 0) yield return false;
                if (i < s.Sweeps.Count && s.Sweeps.Hits(i) >= 2)
                {
                    var c = Rough(s.Sweeps[i]);
                    for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) walls.Add((c.X + dx, c.Y + dy, c.Z));
                }
            }
        }
        // the dToF maps first: they are filtered and drift-corrected cell by cell. The master's as it is, from the others what
        // is not there yet: not a second wall next to the first, nor one where those before looked through
        BaseStation[] stations = _stations.ToArray(); // (somebody may join or lead in between)
        for (int k = 0; k < stations.Length; k++)
        {
            if (stations[k].DisplayPoints is not { } pc) continue;
            var mine = new List<Vec3>();
            bool surveys = stations[k].Surveys || walls.Count == 0;
            for (int i = 0; i < pc.Count; i++)
            {
                if (++done % piece == 0) yield return false;
                var p = new Vec3(pc.Positions[i * 3], pc.Positions[i * 3 + 1], pc.Positions[i * 3 + 2]);
                if (!surveys && walls.Contains(Rough(p))) continue;
                if (taken.ContainsKey(CellOf(p)) || (k > 0 && (Beside(taken, CellOf(p), p, Doubled) || LookedThrough(p, k)))) continue;
                if (k > 0) mine.Add(p);
                else if (taken.TryAdd(CellOf(p), p)) Put(p);
            }
            foreach (Vec3 p in mine) if (taken.TryAdd(CellOf(p), p)) Put(p);
        }
        // then what only the lidars and the sounders saw: where the dToF has no point next to it and did not look through
        for (int k = 0; k < stations.Length; k++)
        {
            BaseStation s = stations[k];
            LaserMap far = s.Sweeps;
            var mine = new List<Vec3>();
            for (int i = 0; i < far.Count; i++)
            {
                if (++done % piece == 0) yield return false;
                if (i >= far.Count) break; // (the map was made anew)
                if (far.Hits(i) < 2) continue;
                Vec3 p = far[i];
                var c = CellOf(p);
                if (taken.ContainsKey(c) || Beside(taken, c, p, k > 0 ? Doubled : 0.8 * Cell) || LookedThrough(p, _stations.Count)) continue;
                if (k > 0) { mine.Add(p); continue; }
                taken[c] = p;
                Put(p);
            }
            foreach (Vec3 p in mine) if (taken.TryAdd(CellOf(p), p)) Put(p);
        }
        if (Clean)
        {
            var filter = new CloudFilter(pts);
            foreach (int _ in filter.Run(piece / 2)) yield return false;
            pts = filter.Points;
            Dropped = filter.Dropped;
        }
        // the laser line is there for its detail: all of it, as it is
        foreach (BaseStation s in stations) if (s.LaserFramesReceived > 0) for (int i = 0; i < s.Laser.Count; i++) pts.Add(s.Laser[i]);
        OldFrom = pts.Count;
        for (int i = 0; i < _old.Length; i++)
        {
            if (++done % piece == 0) yield return false;
            Vec3 p = _old[i];
            // what was there the last time stays until somebody sees better
            if (!taken.ContainsKey(CellOf(p)) && !Beside(taken, CellOf(p), p, Doubled) && !LookedThrough(p, _stations.Count)) pts.Add(p);
        }
        var floats = new float[pts.Count * 3];
        for (int i = 0; i < pts.Count; i++) (floats[i * 3], floats[i * 3 + 1], floats[i * 3 + 2]) = ((float)pts[i].X, (float)pts[i].Y, (float)pts[i].Z);
        Points = floats;
        Serial++;
        yield return true;
    }

    private static (int X, int Y, int Z) Rough(Vec3 p) => ((int)Math.Floor(p.X / 0.25), (int)Math.Floor(p.Y / 0.25), (int)Math.Floor(p.Z / 0.25));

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
