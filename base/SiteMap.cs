using System;
using System.Collections.Generic;
using Saltopto.Base.Exploration;
using Saltopto.Base.Mapping;
using Saltopto.Sim.Numerics;

namespace Saltopto.Base;

/// <summary>
/// The one map of a site: what every unit on it has seen, whichever sensor saw it (dToF cells, lidar, a sounder's
/// echoes, the laser line), as one point cloud with one point per <see cref="Cell"/>. The units' base stations keep
/// their own evidence and their own drift correction; joined here, they also register to each other's maps
/// (<see cref="Matcher.Mates"/>), so the parts fit. Not in the reference.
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

    public void Join(BaseStation s)
    {
        foreach (BaseStation o in _stations)
        {
            o.Matcher.Mates.Add(() => s.Nav);
            s.Matcher.Mates.Add(() => o.Nav);
            o.Others.Add(s);
            s.Others.Add(o);
        }
        _stations.Add(s);
        Plan ??= new FloorPlan(s.Bounds);
        s.Looked += (from, ends) => { if (FloorZ is double z) Plan.See(from, ends, z); };
        s.Erased += Replan;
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
        // the dToF maps first: they are filtered and drift-corrected cell by cell
        foreach (BaseStation s in _stations)
        {
            if (s.DisplayPoints is not { } pc) continue;
            for (int i = 0; i < pc.Count; i++)
            {
                var p = new Vec3(pc.Positions[i * 3], pc.Positions[i * 3 + 1], pc.Positions[i * 3 + 2]);
                if (taken.TryAdd(CellOf(p), p)) Put(p);
            }
        }
        // then what only the lidars and the sounders saw: where the dToF has no point next to it and did not look through
        foreach (BaseStation s in _stations)
        {
            LaserMap far = s.Sweeps;
            for (int i = 0; i < far.Count; i++)
            {
                if (far.Hits(i) < 2) continue;
                Vec3 p = far[i];
                var c = CellOf(p);
                if (taken.ContainsKey(c) || Beside(taken, c, p) || LookedThrough(p)) continue;
                taken[c] = p;
                Put(p);
            }
            // the laser line is there for its detail: all of it
            if (s.LaserFramesReceived > 0) for (int i = 0; i < s.Laser.Count; i++) Put(s.Laser[i]);
        }
        Points = pts.ToArray();
        Serial++;
        return true;
    }

    private static bool Beside(Dictionary<(int, int, int), Vec3> taken, (int X, int Y, int Z) c, Vec3 p)
    {
        bool At(int x, int y, int z) => taken.TryGetValue((c.X + x, c.Y + y, c.Z + z), out Vec3 q) && (q - p).Length < 0.8 * Cell;
        return At(1, 0, 0) || At(-1, 0, 0) || At(0, 1, 0) || At(0, -1, 0) || At(0, 0, 1) || At(0, 0, -1);
    }

    private bool LookedThrough(Vec3 p)
    {
        foreach (BaseStation s in _stations) if (s.Map.KnownFree(p)) return true;
        return false;
    }
}
