using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

/// <summary>A grille low in a wall. Every one leads to every other: what is small enough gets through (<see
/// cref="Creatures.Breed.Tick"/>).</summary>
/// <param name="At">On the floor in front of it.</param>
/// <param name="Into">Out of the wall, into the room.</param>
public sealed record Vent(int Number, Vec2 At, Vec2 Into, Vec3 Middle)
{
    /// <summary>Somebody has shut it for good.</summary>
    public bool Sealed { get; set; }
}

/// <summary>Puts grilles into the rooms of a finished bunker, from their own random stream. Rooms behind doors get them too.</summary>
public static class VentPlanner
{
    private const double Width = 0.46, Height = 0.32, Z = 0.26;

    public static List<Vent> Place(Terrain ter, bool[] open, int n, double g, IReadOnlyList<Room> rooms, Room start, int count, int seed)
    {
        var made = new List<Vent>();
        if (count <= 0) return made;
        var rng = new Rng(unchecked(seed * 7919 + 83));
        var order = new List<Room>();
        foreach (Room r in rooms) if (r.Big && !ReferenceEquals(r, start)) order.Add(r);
        for (int i = order.Count - 1; i > 0; i--)
        {
            int j = (int)(rng.NextDouble() * (i + 1));
            (order[i], order[j]) = (order[j], order[i]);
        }
        foreach (Room rm in order)
        {
            if (made.Count >= count) break;
            for (int k = 0; k < 40; k++)
            {
                int side = (int)(4 * rng.NextDouble());
                var to = new Vec2(side == 0 ? 1 : side == 1 ? -1 : 0, side == 2 ? 1 : side == 3 ? -1 : 0);
                double along = (rng.NextDouble() - 0.5) * ((side < 2 ? rm.Depth : rm.Width) - 0.9);
                var from = side < 2 ? new Vec2(rm.Center.X, rm.Center.Y + along) : new Vec2(rm.Center.X + along, rm.Center.Y);
                var way = new Vec3(to.X, to.Y, 0);
                // the wall itself, not what stands in front of it, and flat over the whole grille
                double reach = Math.Max(rm.Width, rm.Depth);
                if (ter.RayAll(new Vec3(from.X, from.Y, Z), way, reach, null) is not { } hit) continue;
                Vec3 p = new Vec3(from.X, from.Y, Z) + way * hit.T;
                if (!ter.Inside(p + way * 0.02, q => q.Kind == "wall")) continue;
                bool flat = true;
                foreach (double s in new[] { -0.27, 0.27 })
                    foreach (double z in new[] { 0.06, 0.45 })
                        flat &= ter.RayAll(new Vec3(p.X, p.Y, z) - way * 0.35 + new Vec3(-to.Y, to.X, 0) * s, way, 0.5, null) is { } h && Math.Abs(h.T - 0.35) < 0.02;
                var at = new Vec2(p.X - to.X * 0.14, p.Y - to.Y * 0.14);
                int c = (int)Math.Floor((at.Y - ter.Origin) / g) * n + (int)Math.Floor((at.X - ter.Origin) / g);
                if (!flat || c < 0 || c >= open.Length || !open[c]) continue;
                Grille(ter, p, way, rng);
                made.Add(new Vent(made.Count + 1, at, new Vec2(-to.X, -to.Y), p));
                break;
            }
        }
        return made;
    }

    private static void Grille(Terrain ter, Vec3 p, Vec3 way, Rng rng)
    {
        double yaw = Math.Atan2(way.Y, way.X);
        var side = new Vec3(-way.Y, way.X, 0);
        int stuff = rng.NextDouble() < 0.5 ? Materials.RustySteel : Materials.PaintedSteel;
        ter.AddBox(p - way * 0.003, new Vec3(0.006, Width - 0.04, Height - 0.04), Materials.Rubber, "vent", yaw); // the dark behind
        foreach (int s in new[] { -1, 1 })
        {
            ter.AddBox(p - way * 0.012 + side * (s * (Width / 2 - 0.012)), new Vec3(0.024, 0.024, Height), stuff, "vent", yaw);
            ter.AddBox(p - way * 0.012 + new Vec3(0, 0, s * (Height / 2 - 0.012)), new Vec3(0.024, Width, 0.024), stuff, "vent", yaw);
        }
        int bent = rng.NextDouble() < 0.5 ? (int)(5 * rng.NextDouble()) : -1; // one has been pushed out from inside
        for (int i = 0; i < 5; i++)
            ter.AddBox(p - way * (i == bent ? 0.035 : 0.012) + new Vec3(0, 0, (i - 2) * 0.052), new Vec3(0.012, Width - 0.05, 0.022), stuff, "vent", yaw + (i == bent ? 0.09 : 0), 0.6);
    }
}
