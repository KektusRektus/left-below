using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;

namespace LeftBelow.Base;

/// <summary>
/// What the line laser swept is the gauge of the map: the unit stands and turns slowly, so all of a sweep lies true to a few
/// millimetres. A later sweep of the same place is laid on it, and every piece of record that saw something of it is tied to it, the
/// firmer the more certain its looks are (<see cref="Certainty"/>). The pose graph then bends the uncertain pieces to the certain
/// ones. Not in the reference (docs/LOCALIZATION.md).
/// </summary>
public sealed partial class BaseStation
{
    /// <summary>The surfaces of the finished sweeps.</summary>
    internal PlaneMap Gauge { get; private set; } = new();
    /// <summary>Laser frames that belong to finished sweeps.</summary>
    private int _swept;
    /// <summary>The node that was tied last.</summary>
    private int _tiedAt = -1000;
    /// <summary>Sweeps laid on earlier ones, and pieces of record tied to a sweep.</summary>
    public int SweepsLaid { get; private set; }
    public int Tied { get; private set; }

    /// <summary>A pause this long ends a sweep [s]; fewer frames are none; rows used of a frame.</summary>
    private const double SweepPause = 0.8;
    private const int SweepLeast = 12, GaugeRows = 60;
    /// <summary>What saw the gauge from farther than this is not tied to it [m].</summary>
    private const double GaugeNear = 3;
    /// <summary>Nodes between two ties of what comes in, most ties back into the record after one sweep.</summary>
    private const int TieEvery = 4, TiesBack = 40;

    /// <summary>The finished sweeps, as frames of the laser record (the pauses tell them apart).</summary>
    private List<(int From, int To)> Swept()
    {
        var l = new List<(int, int)>();
        int from = 0;
        for (int i = 1; i <= _swept; i++)
        {
            if (i < _swept && _laserLog[i].Time - _laserLog[i - 1].Time < SweepPause) continue;
            if (i - from >= SweepLeast) l.Add((from, i - 1));
            from = i;
        }
        return l;
    }

    private void RebuildGauge()
    {
        Gauge = new PlaneMap();
        _parts.Clear();
        _swept = Math.Min(_swept, _laserLog.Count);
        if (!_p.LaserMatch) return;
        foreach (var (from, to) in Swept()) foreach (Part x in Parts(from, to)) Put(x, default);
    }

    /// <summary>A piece of a sweep: the unit turns so slowly that its heading wanders by some degrees on the way round, so each piece is
    /// true by itself and the whole only when the pieces are held to something.</summary>
    /// <param name="Node">The graph node it hangs on.</param>
    private readonly record struct Part(int Node, Vec3 Centre, List<Vec3> Points);
    private readonly List<(int Node, Vec3 Centre)> _parts = new();
    private const int PartFrames = 24;

    private List<Part> Parts(int from, int to)
    {
        var l = new List<Part>();
        int n = Math.Max(1, (int)Math.Round((to - from + 1) / (double)PartFrames));
        for (int k = 0; k < n; k++)
        {
            int a = from + (to - from + 1) * k / n, b = from + (to - from + 1) * (k + 1) / n;
            var pts = new List<Vec3>();
            for (int i = a; i < b; i++) pts.AddRange(Line(_laserLog[i], GaugeRows));
            if (pts.Count < 40) continue;
            Vec3 sum = Vec3.Zero;
            foreach (Vec3 v in pts) sum += v;
            l.Add(new Part(NodeAt(_laserLog[(a + b) / 2].Time), sum * (1.0 / pts.Count), pts));
        }
        return l;
    }

    /// <summary>Some of a piece's points to be fitted: nine of ten fall on the floor before the unit, which says only how high it
    /// stands, so three of four are taken from what stands on it.</summary>
    private static List<SweepPoint> ToFit(Part x, double floor, int most, MapMove move)
    {
        var (walls, low, l) = (new List<Vec3>(), new List<Vec3>(), new List<SweepPoint>());
        foreach (Vec3 v in x.Points) (v.Z > floor + 0.08 ? walls : low).Add(v);
        for (int i = 0; i < walls.Count; i += 1 + walls.Count * 4 / (3 * most)) l.Add(new SweepPoint(move.Apply(walls[i]), 1));
        for (int i = 0; i < low.Count; i += 1 + low.Count * 4 / most) l.Add(new SweepPoint(move.Apply(low[i]), 1));
        return l;
    }

    private void Put(Part x, MapMove move)
    {
        foreach (Vec3 v in x.Points) Gauge.Add(move.Apply(v));
        _parts.Add((x.Node, move.Apply(x.Centre)));
    }

    /// <summary>A laser frame's points as they lie now, so many rows of them.</summary>
    private List<Vec3> Line(LaserPacket l, int rows)
    {
        var (p, q) = PlaceAt(l);
        return LaserMap.Triangulate(l, p, q, Math.Max(1, l.Height / rows));
    }

    /// <summary>After a batch went on record: is a sweep over, does this batch see one?</summary>
    private void Lay()
    {
        if (!_p.LaserMatch || Matcher.Graph is null || Matcher.LastNode < 1 || Shifting) return;
        if (_laserLog.Count > _swept && _newest - _laserLog[^1].Time > SweepPause) LaySweep();
        else if (!Held && Gauge.Planes > 0 && Matcher.LastNode - _tiedAt >= TieEvery && Near(Matcher.LastNode))
        {
            _tiedAt = Matcher.LastNode;
            if (Fits(Matcher.LastNode, Seen(Matcher.LastNode)) is { } fit) Tie(Matcher.LastNode, fit, SpreadOf(Matcher.LastNode));
        }
    }

    private void LaySweep()
    {
        int from = _swept, to = from;
        while (to + 1 < _laserLog.Count && _laserLog[to + 1].Time - _laserLog[to].Time < SweepPause) to++;
        _swept = to + 1;
        if (to - from + 1 < SweepLeast) return;
        List<Part> parts = Parts(from, to);
        var moves = new MapMove[parts.Count];
        if (_parts.Count > 0 && !Held)
        {
            // all of it first, it may lie far off; then each piece by itself
            double floor = Map.FloorLevel() ?? 0;
            var pts = new List<SweepPoint>();
            foreach (Part x in parts) pts.AddRange(ToFit(x, floor, 100, default));
            var maps = new[] { Gauge };
            SweepFit whole = PlaneMap.Fit(maps, 0, pts);
            if (whole is not { Known: > 0.3, On: > 0.6 } && PlaneMap.Search(maps, 0, pts, 0.8) is { } far) whole = far;
            if (whole is { Known: > 0.3, On: > 0.7, Free: < 3, Rms: < 0.03 })
            {
                var fits = new SweepFit?[parts.Count];
                Parallel.For(0, fits.Length, i =>
                {
                    SweepFit f = PlaneMap.Fit(maps, 0, ToFit(parts[i], floor, 400, whole.Move));
                    if (f is { Known: > 0.4, On: > 0.8, Free: < 3, Rms: < 0.016 }) fits[i] = f with { Move = whole.Move.Then(f.Move) };
                });
                for (int i = 0; i < fits.Length; i++)
                {
                    moves[i] = fits[i]?.Move ?? whole.Move;
                    if (fits[i] is { } f) Tie(parts[i].Node, f, LaserSpread);
                }
                SweepsLaid++;
            }
        }
        for (int i = 0; i < parts.Count; i++) Put(parts[i], moves[i]);
        if (Held) return;
        // what saw it before it was swept
        double t0 = _laserLog[from].Time, t1 = _laserLog[to].Time;
        Vec3 at = Matcher.Graph![NodeAt((t0 + t1) / 2)].P;
        var near = new List<int>();
        for (int n = 0; n <= Matcher.LastNode; n++) if ((Matcher.Graph[n].P - at).Length < GaugeNear && (NodeTime(n) < t0 - 1 || NodeTime(n) > t1 + 1)) near.Add(n);
        var some = new List<int>();
        for (int i = 0; i < near.Count; i += 1 + near.Count / TiesBack) some.Add(near[i]);
        var ties = new SweepFit?[some.Count];
        Parallel.For(0, ties.Length, i => ties[i] = Fits(some[i], Seen(some[i])));
        for (int i = 0; i < ties.Length; i++) if (ties[i] is { } f) Tie(some[i], f, SpreadOf(some[i]));
        _tiedAt = Matcher.LastNode;
    }

    /// <summary>What a piece of a sweep is uncertain by [m].</summary>
    private const double LaserSpread = 0.003;

    private static Pose4 Moved(Pose4 x, MapMove m) => new(m.Apply(x.P), Pose4.Wrap(x.Yaw + m.Turn));
    private double Far(int node, MapMove m) => (m.Apply(Matcher.Graph![node].P) - Matcher.Graph[node].P).Length + Math.Abs(m.Turn);

    /// <summary>Something was swept near a node.</summary>
    private bool Near(int node)
    {
        Vec3 at = Matcher.Graph![node].P;
        foreach (var (_, centre) in _parts) if ((centre - at).Length < GaugeNear) return true;
        return false;
    }

    private List<SweepPoint> Seen(int node)
    {
        var pts = new List<SweepPoint>();
        var (first, count) = Matcher.NodeFrames(node);
        for (int k = first; k < first + count; k++)
        {
            PlacedFrame g = Matcher.Place(Matcher.Log[k]);
            foreach (var (p, r) in Mapper.FramePoints(g.Packet, g.Position, g.Attitude)) if (r < 2.5) pts.Add(new SweepPoint(p, r));
        }
        return pts;
    }

    private double SpreadOf(int node)
    {
        var (first, count) = Matcher.NodeFrames(node);
        double spread = 0;
        for (int k = first; k < first + count; k++) spread += Certainty.Spread(Matcher.Log[k].Frame, _hops) / count;
        return spread;
    }

    /// <summary>Where the gauge puts what a node saw; null: it did not see enough of it to tell.</summary>
    private SweepFit? Fits(int node, List<SweepPoint> pts) =>
        PlaneMap.Fit(new[] { Gauge }, 0, pts) is { Known: > 0.15, On: > 0.6, Free: < 3, Rms: < 0.035, Used: >= 40 } fit && Far(node, fit.Move) < 0.5 ? fit : null;

    /// <summary>A node is held to the piece of a sweep that its points lie on.</summary>
    private void Tie(int node, SweepFit fit, double spread)
    {
        int sweep = -1;
        double least = double.MaxValue;
        foreach (var (n, centre) in _parts) if ((centre - fit.Centre).Length is var d && d < least) (sweep, least) = (n, d);
        if (sweep < 0 || sweep == node) return;
        // (the points of one look are all off together, so many of them do not make it better)
        double off = 0.008 + spread;
        Matcher.Graph!.AddTie(sweep, node, Pose4.Between(Matcher.Graph[sweep], Moved(Matcher.Graph[node], fit.Move)), Sure(sweep, node, fit, Math.Min(1, fit.Used / 120.0) / (off * off)));
        if (Far(node, fit.Move) > 0.02 + spread) _solve = true;
        Tied++;
    }

    /// <summary>What a fit says of a node's pose, seen from a sweep's node: held across the walls it saw, free along them.</summary>
    private double[] Sure(int sweep, int node, SweepFit fit, double much)
    {
        // a move of the node by (x, y) in the sweep's heading and a turn about itself, as a move and turn about the middle of the points
        Vec3 arm = fit.Centre - Matcher.Graph![node].P;
        double yaw = Matcher.Graph[sweep].Yaw, c = Math.Cos(yaw), s = Math.Sin(yaw);
        var a = new[] { c, -s, 0, -arm.Y, s, c, 0, arm.X, 0, 0, 1, 0, 0, 0, 0, 1 };
        var w = new double[16];
        for (int i = 0; i < 4; i++)
            for (int j = 0; j < 4; j++)
                for (int m = 0; m < 4; m++)
                    for (int n = 0; n < 4; n++) w[i * 4 + j] += much * a[m * 4 + i] * fit.Says![m * 4 + n] * a[n * 4 + j];
        return w;
    }
}
