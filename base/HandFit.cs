using System;
using System.Collections.Generic;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Base;

/// <summary>What the operator's two lines have moved: a unit's record from one graph node to another (both included).</summary>
/// <param name="Fitted">The map there agreed, so it lies as exactly as any fit; otherwise it lies as it was drawn.</param>
/// <param name="ToEnd">It is all from there on, with what the unit sends since.</param>
public sealed record HandMove(BaseStation Station, int From, int To, MapMove Move, bool Fitted, bool ToEnd);

/// <summary>
/// A map that will not come together, put right by hand: the operator draws a line along something on the piece that lies wrong and
/// a second one where that is in truth. The lines give a rough move, and say which part of the record is wrong (what shows the first
/// line and not the second). From there on it is the usual fit (<see cref="MapFit"/>), only close round what was drawn.
/// </summary>
public sealed partial class SiteMap
{
    /// <summary>How far off the line things may lie [m] (it is drawn by hand).</summary>
    private const double Slack = 0.22;
    /// <summary>Graph nodes looked at together.</summary>
    private const int Chunk = 3;
    private (BaseStation Station, List<(int From, MapMove Move)> Steps)? _byHand;

    /// <summary>The move two lines ask for, as they are drawn (from start to end, so they can also turn a piece right round).</summary>
    public static MapMove Drawn(Vec2 a0, Vec2 a1, Vec2 b0, Vec2 b1)
    {
        double turn = Pose4.Wrap(Math.Atan2(b1.Y - b0.Y, b1.X - b0.X) - Math.Atan2(a1.Y - a0.Y, a1.X - a0.X));
        // (by their middles: nobody draws two lines of the same length)
        var mid = new Vec3((a0.X + a1.X) / 2, (a0.Y + a1.Y) / 2, 0);
        return MapMove.About(mid, turn, new Vec3((b0.X + b1.X) / 2 - mid.X, (b0.Y + b1.Y) / 2 - mid.Y, 0));
    }

    private static double Off(Vec3 p, Vec2 a, Vec2 b, out double along)
    {
        Vec2 d = b - a;
        double l = Math.Max(1e-6, d.X * d.X + d.Y * d.Y);
        along = MathUtil.Clamp(((p.X - a.X) * d.X + (p.Y - a.Y) * d.Y) / l, 0, 1);
        return MathUtil.Hypot(p.X - a.X - along * d.X, p.Y - a.Y - along * d.Y);
    }

    /// <summary>How much of a line there are points along, 0..1.</summary>
    private static double Along(List<Vec3> pts, Vec2 a, Vec2 b)
    {
        int n = Math.Max(2, (int)Math.Round((b - a).Length / 0.2));
        var there = new bool[n];
        foreach (Vec3 p in pts) if (Off(p, a, b, out double u) < Slack) there[Math.Min(n - 1, (int)(u * n))] = true;
        int got = 0;
        foreach (bool t in there) if (t) got++;
        return got / (double)n;
    }

    /// <summary>Whose map has something along a line: <paramref name="first"/> if it has, else the one that has most. The points round
    /// the line are those that would be moved (for the picture).</summary>
    public (BaseStation Station, List<Vec3> Points)? Under(Vec2 a, Vec2 b, BaseStation? first)
    {
        (BaseStation, List<Vec3>)? best = null;
        double most = 0.25;
        var order = new List<BaseStation>(_stations);
        if (first is not null && order.Remove(first)) order.Insert(0, first);
        foreach (BaseStation s in order)
        {
            if (s.Matcher.Graph is null || s.Matcher.LastNode < 0) continue;
            double floor = s.Map.FloorZ ?? 0;
            var near = new List<Vec3>();
            for (int c = 0; c < s.Nav.Count; c++) if (s.Nav.Occupied(c) && s.Nav.Position(c) is var p && p.Z > floor + 0.1 && Off(p, a, b, out _) < 3) near.Add(p);
            // (what the line laser drew is the clearest thing to draw along)
            for (int c = 0; c < s.Laser.Count; c++) if (s.Laser[c] is var p && p.Z > floor + 0.1 && Off(p, a, b, out _) < 3) near.Add(p);
            double share = Along(near, a, b);
            if (share <= most) continue;
            (best, most) = ((s, near), share);
            if (ReferenceEquals(s, first)) break;
        }
        if (best is not { } found) return null;
        // only what was seen when that was: the rest of its map lies right and stays
        double level = found.Item1.Map.FloorZ ?? 0;
        double[] says = Says(found.Item1, level, a, b, null);
        List<(int From, int To, double Sum)> runs = Runs(says);
        if (runs.Count == 0) return found;
        int last = found.Item1.Matcher.LastNode;
        var (one, two, _) = runs[0];
        return (found.Item1, found.Item1.Seen(one * Chunk, Math.Min(last, two * Chunk + Chunk - 1), level).FindAll(p => Off(p, a, b, out _) < 4));
    }

    /// <summary>For every <see cref="Chunk"/> of nodes: how much of the first line it shows, less how much of the second.</summary>
    private static double[] Says(BaseStation s, double floor, Vec2 a0, Vec2 a1, (Vec2 From, Vec2 To)? b)
    {
        int last = s.Matcher.LastNode;
        var says = new double[last / Chunk + 1];
        System.Threading.Tasks.Parallel.For(0, says.Length, i =>
        {
            List<Vec3> seen = s.Seen(i * Chunk, Math.Min(last, i * Chunk + Chunk - 1), floor);
            says[i] = Along(seen, a0, a1) - (b is { } l ? Along(seen, l.From, l.To) : 0);
            if (Math.Abs(says[i]) < 0.15) says[i] = 0;
        });
        return says;
    }

    /// <summary>What lies along the first line belongs along the second. Both are drawn in the same direction. Null: that unit has nothing along the first line.</summary>
    public HandMove? Align(BaseStation s, Vec2 a0, Vec2 a1, Vec2 b0, Vec2 b1)
    {
        if (s.Matcher.Graph is null || s.Matcher.LastNode < 0 || (a1 - a0).Length < 0.2 || (b1 - b0).Length < 0.2) return null;
        int last = s.Matcher.LastNode, chunks = last / Chunk + 1;
        double floor = s.Map.FloorZ ?? 0;

        // which part of the record shows the first line and not the second: the run of nodes with the most of that
        double[] says = Says(s, floor, a0, a1, (b0, b1));
        // (another part may have seen something there too, rightly: every such run is tried, and the one the move does most good wins)
        MapMove rough = Drawn(a0, a1, b0, b1);
        // (a short line says little about the turn)
        double loose = MathUtil.Clamp(2 * Math.Atan(0.15 / Math.Min((a1 - a0).Length, (b1 - b0).Length)), 16 * MathUtil.Deg, 40 * MathUtil.Deg);
        (int From, int To, MapMove Move, bool Fitted, double Good)? best = null;
        foreach (var (one, two, sum) in Runs(says))
        {
            int right = one - 1, again = two + 1;
            while (right >= 0 && says[right] >= 0) right--;
            while (again < chunks && says[again] >= 0) again++;
            // it went wrong somewhere after the last node that has it right
            int low = (right + 1) * Chunk, wrong = one * Chunk, sure = Math.Min(last, two * Chunk + Chunk - 1);
            var pts = new List<Vec3>();
            foreach (Vec3 p in s.Seen(wrong, sure, floor)) if (Off(p, a0, a1, out _) < 4) pts.Add(p);
            pts = Few(pts);
            MapFit reference = Certain(s, low, last, b0, b1);
            if (reference.Points <= 150 && again < chunks) reference = Certain(s, low, again * Chunk - 1, b0, b1); // (it was there only afterwards)
            FitResult? r = pts.Count >= 40 && reference.Points > 150 ? Close(reference, pts, rough, 0.45, loose) : null;
            (int from, int to) = (Leant(s, low, wrong), last);
            // (without a fit the longest of them, and the later one)
            double good = 0.2 * sum + (double)one / chunks;
            if (r is { } f)
            {
                (from, to) = (Since(s, reference, f.Move, low, wrong, floor), Until(s, reference, f.Move, sure, last, floor));
                // once more with all of the piece, only a little: a few points along a wall do not tell the turn well
                List<Vec3> all = Few(s.Seen(from, to, floor));
                if (Close(reference, all, f.Move, 0.15, 10 * MathUtil.Deg) is { } finer) r = f = finer;
                good = 10 + Gain(s, reference, f.Move, from, to, floor);
            }
            if (best is { } b && b.Good >= good) continue;
            best = (from, to, r?.Move ?? rough, r is not null, good);
        }
        if (best is not { } piece) return null;
        var done = new HandMove(s, piece.From, piece.To, piece.Move, piece.Fitted, piece.To >= last);
        _byHand = (s, new());
        Step(s, piece.From, piece.Move);
        if (!done.ToEnd) Step(s, piece.To + 1, piece.Move.Back()); // (what comes after was right: it goes back)
        else if (piece.Fitted && last - piece.From >= 2 * Tail && Settle(s, piece.From, last, b0, b1, floor) is { } more) Step(s, more.From, more.Move);
        _found.Remove(s);
        s.Fit = null;
        Replan();
        Fitted?.Invoke(s, piece.Move);
        return done;
    }

    /// <summary>So many of the last nodes are looked at once more.</summary>
    private const int Tail = 6;

    /// <summary>While it did not know where it was a unit may have turned its map on, so that the end lies otherwise than the beginning:
    /// a little move for the last nodes alone, when that agrees clearly better.</summary>
    private (int From, MapMove Move)? Settle(BaseStation s, int from, int last, Vec2 b0, Vec2 b1, double floor)
    {
        List<Vec3> pts = Few(s.Seen(last - Tail + 1, last, floor));
        if (pts.Count < 40) return null;
        Vec3 here = s.LastFrame?.Position ?? pts[0];
        MapFit reference = Certain(s, from, last, new Vec2(here.X, here.Y), new Vec2(here.X + 0.01, here.Y));
        if (reference.Points <= 150 || Close(reference, pts, default, 0.4, 14 * MathUtil.Deg) is not { } r || r.After < r.Before + 0.08) return null;
        return (Since(s, reference, r.Move, from + 1, last - Tail + 1, floor), r.Move);
    }

    /// <summary>Takes the last move by hand back. False: there is none.</summary>
    public bool TakeBack()
    {
        if (_byHand is not { } h) return false;
        _byHand = null;
        if (!_stations.Contains(h.Station)) return false;
        // (what came since lies where the moved piece lies)
        for (int i = h.Steps.Count - 1; i >= 0; i--) if (h.Steps[i].From <= h.Station.Matcher.LastNode) h.Station.MoveFrom(h.Steps[i].From, h.Steps[i].Move.Back());
        _found.Remove(h.Station);
        h.Station.Fit = null;
        Replan();
        return true;
    }

    private void Step(BaseStation s, int from, MapMove move)
    {
        s.MoveFrom(from, move);
        _byHand!.Value.Steps.Add((from, move));
    }

    /// <summary>Where the numbers are above nothing without a longer pause or anything below in between, with their sum; the
    /// strongest few.</summary>
    private static List<(int From, int To, double Sum)> Runs(double[] says)
    {
        const int pause = 5, most = 6;
        var runs = new List<(int From, int To, double Sum)>();
        (int from, int to, double sum) = (-1, -1, 0);
        for (int i = 0; i <= says.Length; i++)
        {
            if (from >= 0 && (i == says.Length || says[i] < 0 || i - to > pause)) { runs.Add((from, to, sum)); (from, sum) = (-1, 0); }
            if (i == says.Length || says[i] <= 0) continue;
            if (from < 0) from = i;
            (to, sum) = (i, sum + says[i]);
        }
        runs.Sort((a, b) => a.Sum != b.Sum ? b.Sum.CompareTo(a.Sum) : b.From.CompareTo(a.From));
        if (runs.Count > most) runs.RemoveRange(most, runs.Count - most);
        return runs;
    }

    /// <summary>What was drawn holds along a wall (the laser draws one wall with hundreds of points, and it slid 80 cm along it): so much
    /// more has to agree for every metre away from it, while searching and when places are held against each other.</summary>
    private const double Keep = 0.6, Slide = 0.4;
    /// <summary>The same for every radian it is turned otherwise than drawn; and what a point counts that lands where nobody has been: it
    /// says nothing, so neither for nor against (all of these measured with <c>HandFitTests</c>).</summary>
    private const double Twist = 0.5, Unknown = 0.5;

    /// <summary>Fits the points close round where a move puts them; null when nothing there agrees.</summary>
    private static FitResult? Close(MapFit reference, List<Vec3> pts, MapMove rough, double reach, double turn)
    {
        var put = pts.ConvertAll(rough.Apply);
        Vec3 mid = Vec3.Zero;
        foreach (Vec3 p in put) mid += p * (1.0 / put.Count);
        FitResult? best = null;
        double most = double.MinValue;
        void Try(double within, double keep)
        {
            FitResult r = reference.Find(put, within, turn, keep);
            // (what comes to lie where nobody has been says nothing; and along a plain wall many places are as good: the one nearest to what was drawn)
            var (agree, known) = reference.Agree(put, r.Move);
            if (known <= 0.2 || r.Near <= 0.4 * known || agree <= 0.45 * known) return;
            double good = agree + Unknown * (1 - known) - Slide * (r.Move.Apply(mid) - mid).Length - Twist * Math.Abs(r.Move.Turn);
            if (good > most) (best, most) = (r with { Move = rough.Then(r.Move) }, good);
        }
        foreach (double keep in new[] { Keep, 0 }) { Try(Math.Min(reach, 0.25), keep); if (reach > 0.25) Try(reach, keep); }
        return best;
    }

    /// <summary>The node from which on the map agrees better moved than as it lies. Between nodes that say nothing the one that leaned
    /// most (it fell), else the later one.</summary>
    private static int Since(BaseStation s, MapFit reference, MapMove move, int low, int wrong, double floor)
    {
        (int at, double lean) = (wrong, 0.05);
        (double sum, double best) = (0, 0);
        for (int n = wrong - 1; n >= low; n--)
        {
            List<Vec3> pts = Few(s.Seen(n, n, floor));
            double gain = pts.Count < 8 ? 0 : reference.Agree(pts, move).Agreement - reference.Agree(pts, default).Agreement;
            if (Math.Abs(gain) < 0.08) gain = 0;
            sum += gain;
            if (sum > best + 1e-9) (best, at, lean) = (sum, n, Math.Max(0.05, s.Lean(n)));
            else if (gain == 0 && sum > best - 1e-9 && s.Lean(n) > lean) (at, lean) = (n, s.Lean(n));
        }
        return at;
    }

    /// <summary>How far the piece goes: up to where the map agrees better as it lies than moved (the unit had found itself again).
    /// What nothing is known about goes with the piece.</summary>
    private static int Until(BaseStation s, MapFit reference, MapMove move, int from, int last, double floor)
    {
        (double sum, double best, int end, int turn) = (0, 0, last, -1);
        for (int n = from + 1; n <= last; n += Chunk)
        {
            int to = Math.Min(last, n + Chunk - 1);
            List<Vec3> pts = Few(s.Seen(n, to, floor));
            double gain = pts.Count < 20 ? 0 : reference.Agree(pts, move).Agreement - reference.Agree(pts, default).Agreement;
            if (Math.Abs(gain) < 0.15) continue;
            sum += gain;
            if (sum >= best) (best, end, turn) = (sum, last, -1);
            else if (turn < 0) turn = end = n - 1;
        }
        // (one odd look is no proof)
        return best - sum > 0.6 ? end : last;
    }

    /// <summary>How much better the nodes agree moved than as they lie, all of them together.</summary>
    private static double Gain(BaseStation s, MapFit reference, MapMove move, int from, int to, double floor)
    {
        double sum = 0;
        for (int n = from; n <= to; n += Chunk)
        {
            List<Vec3> pts = Few(s.Seen(n, Math.Min(to, n + Chunk - 1), floor));
            if (pts.Count >= 20) sum += reference.Agree(pts, move).Agreement - reference.Agree(pts, default).Agreement;
        }
        return sum;
    }

    /// <summary>The node it leaned most at, where nothing else tells when it went wrong.</summary>
    private static int Leant(BaseStation s, int from, int to)
    {
        (int at, double lean) = (to, 0.05);
        for (int n = to; n >= from; n--) if (s.Lean(n) > lean) (at, lean) = (n, s.Lean(n));
        return at;
    }

    /// <summary>The maps of all the others and of the unit itself outside of the nodes in question, round a line.</summary>
    private MapFit Certain(BaseStation s, int low, int high, Vec2 a, Vec2 b)
    {
        const double round = 4.5;
        var fit = new MapFit(s.Bounds);
        var points = new List<Vec3>();
        foreach (BaseStation o in _stations)
        {
            if (ReferenceEquals(o, s)) continue;
            Mapper m = o.Nav;
            for (int c = 0; c < m.Count; c++)
            {
                if (m.Occupied(c)) { if (m.Position(c) is var p && Off(p, a, b, out _) < round) points.Add(p); }
                else if (m.CellCentre(c) is var q && Off(q, a, b, out _) < round) fit.AddFree(q);
            }
            LaserMap far = o.Sweeps;
            for (int c = 0; c < far.Count; c++) if (far.Hits(c) >= 2 && far[c] is var p && Off(p, a, b, out _) < round) points.Add(p);
        }
        for (int n = 0; n <= s.Matcher.LastNode; n++)
        {
            if (n == low) n = high + 1;
            if (n > s.Matcher.LastNode) break;
            List<(Vec3 From, Vec3 To)> rays = s.Rays(n);
            if (rays.Count == 0 || Off(rays[0].From, a, b, out _) > round + 2) continue;
            fit.SeeFree(rays);
            foreach (var (_, to) in rays) if (Off(to, a, b, out _) < round) points.Add(to);
        }
        foreach (Vec3 p in points) fit.AddEnd(p);
        return fit;
    }
}
