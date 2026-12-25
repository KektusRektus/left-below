using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;

namespace LeftBelow.Base.Mapping;

/// <summary>
/// Things a unit can push about, as points on the picture and nowhere else: nothing is matched against them, no floor lies on
/// them, no way leads round them. Which return belongs to which thing the packets say, which no real sensor could (a cheat
/// on purpose, docs/DECISIONS.md). A thing that lies elsewhere now loses the points from where it lay.
/// </summary>
public sealed partial class Movables
{
    /// <summary>One point of a thing per cube of this size [m].</summary>
    private const double Cell = 0.03;

    /// <summary>What a look at things was measured from: the unit's own reckoning when it was taken.</summary>
    public sealed record Look(double Time, Vec3 Position, Quat Attitude, MapCorrection? Applied);

    private sealed class Thing
    {
        public ushort Tag;
        public double Seen;
        public readonly List<(Look From, Vec3 At)> Points = new();
        public readonly HashSet<(int, int, int)> Taken = new();
    }

    private readonly SortedDictionary<int, Thing> _things = new();

    /// <summary>Rises with every change.</summary>
    public int Version { get; private set; }

    /// <summary>Points there are.</summary>
    public int Count { get { int n = 0; foreach (Thing t in _things.Values) n += t.Points.Count; return n; } }

    /// <param name="at">Where the return lies as seen from the unit (its middle, its own axes) [m].</param>
    /// <param name="placed">Where that is on the map now.</param>
    public void Add(ushort tag, Look from, Vec3 at, Vec3 placed)
    {
        int which = Movable.IndexOf(tag);
        if (!_things.TryGetValue(which, out Thing? t)) _things[which] = t = new Thing { Tag = tag };
        if (tag != t.Tag)
        {
            if (from.Time < t.Seen) return; // (a late word of where it was)
            t.Points.Clear(); t.Taken.Clear();
            t.Tag = tag;
        }
        t.Seen = System.Math.Max(t.Seen, from.Time);
        if (!t.Taken.Add(((int)System.Math.Floor(placed.X / Cell), (int)System.Math.Floor(placed.Y / Cell), (int)System.Math.Floor(placed.Z / Cell)))) return;
        t.Points.Add((from, at));
        Version++;
    }

    /// <summary>What came in after <paramref name="time"/> never came.</summary>
    public void Forget(double time)
    {
        foreach (Thing t in _things.Values)
            if (t.Points.RemoveAll(p => p.From.Time > time) > 0) { t.Taken.Clear(); Version++; }
    }

    public void Clear()
    {
        _things.Clear();
        Version++;
    }

    /// <summary>The things of several units on one map: each as those who saw it last have it.</summary>
    internal static List<Vec3> Together(IReadOnlyList<BaseStation> stations)
    {
        var last = new SortedDictionary<int, (ushort Tag, double Seen)>();
        foreach (BaseStation s in stations)
            foreach (var (which, t) in s.Movables._things)
                if (!last.TryGetValue(which, out var l) || t.Seen > l.Seen) last[which] = (t.Tag, t.Seen);
        var pts = new List<Vec3>();
        foreach (BaseStation s in stations)
            foreach (var (which, t) in s.Movables._things)
            {
                if (last[which].Tag != t.Tag) continue;
                Look? from = null;
                Vec3 p = default;
                Mat3 r = Mat3.Identity;
                foreach (var (look, at) in t.Points)
                {
                    if (!ReferenceEquals(look, from))
                    {
                        from = look;
                        (p, Quat q) = s.PlaceAt(look.Time, look.Position, look.Attitude, look.Applied);
                        r = Mat3.FromQuat(q);
                    }
                    pts.Add(p + r * at);
                }
            }
        return pts;
    }
}
