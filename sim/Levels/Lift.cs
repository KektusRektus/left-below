using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

/// <summary>Where the freight lift comes through a floor: a flat pad between four posts.</summary>
public static class LiftPlanner
{
    /// <summary>A unit this close to the pad's middle stands on it [m].</summary>
    public const double Reach = 0.6;
    private const double Post = 0.62;

    /// <summary>The way further down: a clear spot in a big room far from the way in that can be reached without opening
    /// anything. Null: none found.</summary>
    public static Vec2? Place(Terrain ter, bool[] lanes, IReadOnlyList<Room> rooms, bool[] locked, Room start, Vec2 spawn, IReadOnlyList<Hazard> hazards, int seed, Room? hall = null)
    {
        var rng = new Rng(unchecked(seed * 7919 + 71));
        int m = (int)Math.Round(Math.Sqrt(lanes.Length));
        double q = ter.Size / m;
        // cells a unit reaches from the way in
        var got = new bool[m * m];
        var next = new Queue<int>();
        int at = (int)((spawn.Y - ter.Origin) / q) * m + (int)((spawn.X - ter.Origin) / q);
        got[at] = true;
        next.Enqueue(at);
        while (next.Count > 0)
        {
            int c = next.Dequeue();
            foreach (int d in new[] { 1, -1, m, -m })
            {
                int k = c + d;
                if (k < 0 || k >= got.Length || got[k] || !lanes[k]) continue;
                got[k] = true;
                next.Enqueue(k);
            }
        }
        var order = new List<(double Rank, Room Room)>();
        for (int i = 0; i < rooms.Count; i++)
        {
            if (locked[i] || ReferenceEquals(rooms[i], start)) continue;
            double away = MathUtil.Hypot(rooms[i].Center.X - spawn.X, rooms[i].Center.Y - spawn.Y);
            order.Add(((ReferenceEquals(rooms[i], hall) ? -1000 : 0) + (rooms[i].Big ? 0 : 100) + (away > 8 ? 0 : 50 - away) + 10 * rng.NextDouble(), rooms[i]));
        }
        order.Sort((a, b) => a.Rank.CompareTo(b.Rank));
        foreach (double clear in new[] { 0.72, 0.5 }) // a cluttered bunker: a tighter spot
            foreach (var (_, rm) in order)
                for (double y = rm.Center.Y - rm.Depth / 2 + clear; y <= rm.Center.Y + rm.Depth / 2 - clear + 1e-9; y += 0.12)
                    for (double x = rm.Center.X - rm.Width / 2 + clear; x <= rm.Center.X + rm.Width / 2 - clear + 1e-9; x += 0.12)
                    {
                        int i = (int)((x - ter.Origin) / q), j = (int)((y - ter.Origin) / q);
                        if (!got[j * m + i] || !Free(ter, x, y, clear)) continue;
                        bool bad = false;
                        foreach (Hazard h in hazards) bad |= MathUtil.Hypot(h.At.X - x, h.At.Y - y) < Math.Min(h.Radius, 1.5) + 0.8;
                        if (bad) continue;
                        Posts(ter, new Vec2(x, y), Math.Min(Post, clear - 0.08));
                        return new Vec2(x, y);
                    }
        return null;
    }

    private static bool Free(Terrain ter, double x, double y, double r)
    {
        for (double a = -r; a <= r + 1e-9; a += 0.09)
            for (double b = -r; b <= r + 1e-9; b += 0.09)
            {
                if (Math.Abs(ter.Height(x + a, y + b)) > 0.04) return false;
                foreach (double z in new[] { 0.06, 0.25, 0.6, 1.2, 1.9 }) if (ter.SolidAt(new Vec3(x + a, y + b, z))) return false;
            }
        return true;
    }

    /// <summary>The frame: four posts, a beam round the top, a box with the button on one of them.</summary>
    private static void Posts(Terrain ter, Vec2 c, double r)
    {
        foreach (int a in new[] { -1, 1 })
            foreach (int b in new[] { -1, 1 }) ter.AddCylinder(new Vec3(c.X + a * r, c.Y + b * r, 1.15), Vec3.UnitZ, 0.03, 2.3, Materials.RustySteel, "lift");
        foreach (int a in new[] { -1, 1 })
        {
            ter.AddBox(new Vec3(c.X + a * r, c.Y, 2.27), new Vec3(0.06, 2 * r, 0.06), Materials.RustySteel, "lift");
            ter.AddBox(new Vec3(c.X, c.Y + a * r, 2.27), new Vec3(2 * r, 0.06, 0.06), Materials.RustySteel, "lift");
        }
        ter.AddBox(new Vec3(c.X + r, c.Y + r, 0.9), new Vec3(0.09, 0.09, 0.14), Materials.PaintedSteel, "lift");
    }
}
