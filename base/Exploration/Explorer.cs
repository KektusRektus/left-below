using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;

namespace LeftBelow.Base.Exploration;

/// <summary>What became of the last order.</summary>
public enum LegOutcome { Done, Blocked, LostSignal }

public enum ExplorerStep
{
    /// <summary>Fly <see cref="Explorer.Order"/>.</summary>
    Fly,
    /// <summary>The signal thins out: leave a relay here, then ask again.</summary>
    DropRelay,
    /// <summary>Nothing left to look at within reach, or the battery says so: back to the start.</summary>
    Home,
}

/// <summary>
/// Frontier exploration: the base station sends a small drone to the edges of what the shared map knows, the big near
/// ones first, to look over them; leaves its relay when the signal thins out, does not go again where it lost the
/// radio or could not get through, and calls it home when nothing is left or the battery is low. Decides only from the
/// map and what the unit reported.
/// </summary>
public sealed class Explorer
{
    /// <summary>Free space it wants around its path, in squares [m / <see cref="FloorPlan.Cell"/>].</summary>
    private const double Clearance = 1.6;
    /// <summary>Kept from a closed zone [m].</summary>
    private const double Fence = 0.25;
    /// <summary>A shorter edge is a gap between two rays, not a way on [squares].</summary>
    private const int SmallestEdge = 4;
    public const double RelayRssi = -74, LowBattery = 0.3;

    private readonly SiteMap _site;
    private readonly List<(Vec2 At, double Reach)> _skip = new();
    private Vec2? _goal;

    public Explorer(SiteMap site) => _site = site;

    public FlightOrder? Order { get; private set; }
    /// <summary>Where it is going, for the map.</summary>
    public Vec2? Goal => _goal;
    /// <summary>Edges looked over so far, and those found open the last time it planned.</summary>
    public int Looked { get; private set; }
    public int Edges { get; private set; }
    /// <summary>Why it went home.</summary>
    public string Why { get; private set; } = "";

    /// <summary>The unit is free at <paramref name="at"/> (map frame): what next?</summary>
    public ExplorerStep Next(Vec2 at, LegOutcome last, double rssi, int relays, double battery)
    {
        if (_goal is Vec2 g)
        {
            // an edge that is still one after a look from there will stay one
            _skip.Add(last == LegOutcome.LostSignal ? (g, 1.2) : (g, 0.35));
            if (last == LegOutcome.Done) Looked++;
            _goal = null;
        }
        Order = null;
        if (battery < LowBattery) { Why = "battery low"; return ExplorerStep.Home; }
        if (relays > 0 && rssi < RelayRssi) return ExplorerStep.DropRelay;
        if (_site.Plan is not { } plan || Choose(plan, at) is not { } o) { Why = Edges > 0 ? "no edge it can reach" : "nothing left to look at"; return ExplorerStep.Home; }
        Order = o;
        return ExplorerStep.Fly;
    }

    private FlightOrder? Choose(FloorPlan plan, Vec2 at)
    {
        int n = plan.Side, start = plan.Index(at);
        Edges = 0;
        if (start < 0) return null;
        bool[] clear = Clear(plan);
        // closed zones; one it stands in it may leave, but looks at nothing there
        NoGoZone[] zones = _site.Zones;
        bool inside = NoGoZone.Any(zones, at);
        if (!inside)
            for (int s = 0; s < clear.Length && zones.Length > 0; s++) if (clear[s]) foreach (NoGoZone z in zones) clear[s] &= z.From(plan.Centre(s)) > Fence;
        // distances over open squares with room around them; from where it is, also out of a tight spot
        var dist = new double[n * n];
        var from = new int[n * n];
        Array.Fill(dist, double.PositiveInfinity);
        Array.Fill(from, -1);
        var queue = new PriorityQueue<int, (double, int)>();
        dist[start] = 0;
        queue.Enqueue(start, (0, start));
        while (queue.TryDequeue(out int s, out var key))
        {
            if (key.Item1 > dist[s]) continue;
            bool tight = !clear[s];
            for (int k = 0; k < 8; k++)
            {
                int t = Beside(s, k, n);
                if (t < 0) continue;
                bool nearStart = (plan.Centre(t) - at).Length < 0.45;
                if (!clear[t] && !(nearStart && (inside || !NoGoZone.Any(zones, plan.Centre(t))) && !plan.Blocked(t) && (tight || s == start))) continue;
                double d = dist[s] + ((k & 1) == 0 ? 1 : Math.Sqrt(2)) * FloorPlan.Cell;
                if (d >= dist[t] - 1e-12) continue;
                dist[t] = d;
                from[t] = s;
                queue.Enqueue(t, (d, t));
            }
        }
        // the edges: open squares it can get to, next to unknown ones, in connected pieces
        var edge = new bool[n * n];
        for (int s = 0; s < edge.Length; s++)
        {
            if (!clear[s] || double.IsInfinity(dist[s]) || inside && NoGoZone.Any(zones, plan.Centre(s))) continue;
            for (int k = 0; k < 8 && !edge[s]; k++) edge[s] = Beside(s, k, n) is var t && t >= 0 && NearUnknown(plan, t, k, n);
        }
        double best = 0;
        int goal = -1;
        var piece = new List<int>();
        for (int s = 0; s < edge.Length; s++)
        {
            if (!edge[s]) continue;
            piece.Clear();
            piece.Add(s);
            edge[s] = false;
            for (int i = 0; i < piece.Count; i++)
                for (int k = 0; k < 8; k++)
                    if (Beside(piece[i], k, n) is var t && t >= 0 && edge[t]) { edge[t] = false; piece.Add(t); }
            if (piece.Count < SmallestEdge) continue;
            Edges++;
            // look over it from its middle; a long one is looked at in parts
            var mid = new Vec2(0, 0);
            foreach (int q in piece) mid += plan.Centre(q) * (1.0 / piece.Count);
            int here = -1;
            double near = double.PositiveInfinity;
            foreach (int q in piece)
            {
                if (Skipped(plan.Centre(q))) continue;
                double m = (plan.Centre(q) - mid).Length + 0.3 * dist[q];
                if (m < near) { near = m; here = q; }
            }
            if (here < 0) continue;
            double worth = Math.Min(piece.Count, 20) / (1.0 + dist[here]);
            if (worth > best) { best = worth; goal = here; }
        }
        if (goal < 0) return null;
        _goal = plan.Centre(goal);
        return new FlightOrder(Path(plan, clear, from, start, goal), Look(plan, goal), 1.6);
    }

    private bool Skipped(Vec2 p)
    {
        foreach (var (at, reach) in _skip) if ((p - at).Length < reach) return true;
        return false;
    }

    /// <summary>Two squares on in that direction there is something unknown and nothing in between.</summary>
    private static bool NearUnknown(FloorPlan plan, int t, int k, int n)
    {
        for (int i = 0; i < 3; i++)
        {
            if (plan.Blocked(t)) return false;
            if (plan.Unknown(t)) return true;
            t = Beside(t, k, n);
            if (t < 0) return false;
        }
        return false;
    }

    /// <summary>The way the unknown lies.</summary>
    private static double Look(FloorPlan plan, int goal)
    {
        int n = plan.Side, gi = goal % n, gj = goal / n;
        double x = 0, y = 0;
        for (int j = -8; j <= 8; j++)
            for (int i = -8; i <= 8; i++)
            {
                if (gi + i < 0 || gj + j < 0 || gi + i >= n || gj + j >= n || i * i + j * j > 64 || (i == 0 && j == 0)) continue;
                if (!plan.Unknown((gj + j) * n + gi + i)) continue;
                double l = Math.Sqrt(i * i + j * j);
                x += i / l;
                y += j / l;
            }
        return Math.Atan2(y, x);
    }

    private static bool[] Clear(FloorPlan plan)
    {
        int n = plan.Side, r = (int)Clearance;
        var clear = new bool[n * n];
        for (int s = 0; s < clear.Length; s++) clear[s] = plan.Open(s);
        for (int s = 0; s < clear.Length; s++)
        {
            if (!plan.Blocked(s)) continue;
            for (int j = -r; j <= r; j++)
                for (int i = -r; i <= r; i++)
                {
                    int a = s % n + i, b = s / n + j;
                    if (a >= 0 && b >= 0 && a < n && b < n && i * i + j * j <= Clearance * Clearance) clear[b * n + a] = false;
                }
        }
        return clear;
    }

    /// <summary>The way there with as few corners as the open squares allow.</summary>
    private static List<Vec2> Path(FloorPlan plan, bool[] clear, int[] from, int start, int goal)
    {
        var way = new List<int>();
        for (int s = goal; s >= 0 && s != start; s = from[s]) way.Add(s);
        way.Add(start);
        way.Reverse();
        var path = new List<Vec2>();
        int i = 0;
        while (i < way.Count - 1)
        {
            int j = way.Count - 1;
            while (j > i + 1 && !Straight(plan, clear, way[i], way[j])) j--;
            path.Add(plan.Centre(way[j]));
            i = j;
        }
        if (path.Count == 0) path.Add(plan.Centre(goal));
        return path;
    }

    private static bool Straight(FloorPlan plan, bool[] clear, int a, int b)
    {
        Vec2 p = plan.Centre(a), d = plan.Centre(b) - p;
        int steps = (int)Math.Ceiling(d.Length / (0.4 * FloorPlan.Cell));
        for (int i = 1; i < steps; i++) if (plan.Index(p + d * ((double)i / steps)) is var s && (s < 0 || !clear[s])) return false;
        return true;
    }

    private static readonly (int I, int J)[] Around = { (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1), (1, -1) };

    private static int Beside(int s, int k, int n)
    {
        int i = s % n + Around[k].I, j = s / n + Around[k].J;
        return i < 0 || j < 0 || i >= n || j >= n ? -1 : j * n + i;
    }
}
