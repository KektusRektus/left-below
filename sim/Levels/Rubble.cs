using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

/// <summary>
/// Makes broken things: irregular lumps, heaps of them, slabs that came down with their reinforcement torn open. Every
/// lump is its own convex solid, so light, feet and rays all find the same broken edges. No two are alike.
/// </summary>
public static class Rubble
{
    /// <summary>A lump of about <paramref name="size"/> [m] (length, width, height), turned by <paramref name="attitude"/>:
    /// a box with crooked faces and 2 to 6 of its corners and edges knocked off.</summary>
    public static (Vec3 Normal, double Distance)[] Lump(Rng rng, Vec3 size, Mat3 attitude)
    {
        var faces = new List<(Vec3, double)>(12);
        double R() => 2 * rng.NextDouble() - 1;
        Vec3 h = size * 0.5;
        foreach (var (axis, d) in new[] { (Vec3.UnitX, h.X), (-Vec3.UnitX, h.X), (Vec3.UnitY, h.Y), (-Vec3.UnitY, h.Y), (Vec3.UnitZ, h.Z), (-Vec3.UnitZ, h.Z) })
            faces.Add(((axis + new Vec3(R(), R(), R()) * 0.16).Normalized(), d * (0.85 + 0.15 * rng.NextDouble())));
        int cuts = 2 + (int)(rng.NextDouble() * 5);
        for (int i = 0; i < cuts; i++)
        {
            // a direction towards a corner or an edge; the cut takes off 5 to 35 % of the way in
            var toward = new Vec3(Math.Sign(R()) * h.X, Math.Sign(R()) * h.Y, rng.NextDouble() < 0.4 ? 0 : Math.Sign(R()) * h.Z);
            Vec3 n = new Vec3(toward.X / (h.X * h.X), toward.Y / (h.Y * h.Y), toward.Z / (h.Z * h.Z)).Normalized();
            n = (n + new Vec3(R(), R(), R()) * 0.25).Normalized();
            double reach = Math.Abs(n.X) * h.X + Math.Abs(n.Y) * h.Y + Math.Abs(n.Z) * h.Z;
            faces.Add((n, reach * (0.95 - 0.3 * rng.NextDouble())));
        }
        var world = new (Vec3, double)[faces.Count];
        for (int i = 0; i < world.Length; i++) world[i] = (attitude * faces[i].Item1, faces[i].Item2);
        return world;
    }

    /// <summary>What a heap is made of.</summary>
    public enum Stuff { Concrete, Brick, Rock }

    private static int MaterialOf(Stuff s, Rng rng) => s switch
    {
        Stuff.Brick => rng.NextDouble() < 0.8 ? Materials.Brick : Materials.Concrete,
        Stuff.Rock => rng.NextDouble() < 0.8 ? Materials.DarkRock : Materials.Dirt,
        _ => rng.NextDouble() < 0.9 ? Materials.Concrete : Materials.DarkRock,
    };

    /// <summary>A heap: fine stuff as a bump in the floor, lumps on and round it, big ones near the middle, small ones
    /// thrown far. Reinforcement sticks out of the big ones.</summary>
    /// <param name="radius">Of the bump [m].</param>
    /// <param name="height">Of the bump [m].</param>
    /// <param name="lumps">How many lumps.</param>
    /// <param name="biggest">Longest lump [m].</param>
    /// <param name="clear">False where nothing may lie (a wall, the way through).</param>
    public static void Heap(Terrain ter, Rng rng, Vec2 at, double radius, double height, int lumps, double biggest, Stuff stuff, Func<double, double, double, bool> clear, double piled = double.MaxValue)
    {
        if (height > 0.02) Bump(ter, rng, at, radius, height, clear);
        var lying = new List<(Vec2 At, double R, double Top)>();
        for (int i = 0; i < lumps; i++)
        {
            // sizes follow a power law, as rubble does: many small, few big; the big ones first (they lie at the bottom)
            double u = (i + 0.5) / lumps, l = Math.Max(0.035, biggest * Math.Pow(1 + 12 * u, -0.85) * (0.8 + 0.4 * rng.NextDouble()));
            double spread = radius * (0.25 + 1.0 * u + 0.35 * rng.NextDouble()), a = rng.NextDouble() * Math.Tau;
            var c = new Vec2(at.X + Math.Cos(a) * spread, at.Y + Math.Sin(a) * spread);
            bool brick = stuff == Stuff.Brick && l < 0.3;
            Vec3 size = brick ? new Vec3(0.24, 0.115, 0.07) : new Vec3(l, l * (0.45 + 0.45 * rng.NextDouble()), l * (0.25 + 0.4 * rng.NextDouble()));
            double r = 0.5 * Math.Max(size.X, size.Y);
            if (!clear(c.X, c.Y, r)) continue;
            double floor = ter.Height(c.X, c.Y);
            foreach (var (q, qr, top) in lying) if ((q - c).Length < 0.6 * qr) floor = Math.Max(floor, top);
            if (floor > piled) continue; // (it would only roll off)
            Mat3 rot = Mat3.FromYawPitchRoll(rng.NextDouble() * Math.Tau, (rng.NextDouble() - 0.5) * 0.7, (rng.NextDouble() - 0.5) * 0.7);
            // sunk in a little: nothing balances on a corner
            var centre = new Vec3(c.X, c.Y, floor + 0.32 * size.Z);
            ter.AddChunk(centre, Lump(rng, size, rot), MaterialOf(stuff, rng), "rubble");
            lying.Add((c, r, floor + 0.75 * size.Z));
            if (stuff == Stuff.Concrete && size.X > 0.22 && rng.NextDouble() < 0.6) Bars(ter, rng, centre, size, rot, 1 + (int)(rng.NextDouble() * 3));
        }
    }

    /// <summary>Reinforcing bars torn out of the end of a lump or slab, each bent its own way.</summary>
    public static void Bars(Terrain ter, Rng rng, Vec3 centre, Vec3 size, Mat3 rot, int bars)
    {
        double end = rng.NextDouble() < 0.5 ? 1 : -1;
        for (int i = 0; i < bars; i++)
        {
            Vec3 root = centre + rot * new Vec3(end * 0.42 * size.X, (rng.NextDouble() - 0.5) * 0.7 * size.Y, (rng.NextDouble() - 0.5) * 0.4 * size.Z);
            Vec3 dir = (rot * new Vec3(end, 0, 0) + new Vec3((rng.NextDouble() - 0.5) * 0.5, (rng.NextDouble() - 0.5) * 0.5, (rng.NextDouble() - 0.3) * 0.7)).Normalized();
            double l = 0.08 + 0.3 * rng.NextDouble() * rng.NextDouble() + 0.1 * size.X, r = 0.004 + 0.003 * rng.NextDouble();
            Vec3 knee = root + dir * l;
            if (knee.Z < ter.Height(knee.X, knee.Y) + 0.01) continue;
            ter.AddCylinder((root + knee) * 0.5, dir, r, l, Materials.RustySteel, "rebar");
            Vec3 bent = (dir + new Vec3((rng.NextDouble() - 0.5) * 1.6, (rng.NextDouble() - 0.5) * 1.6, (rng.NextDouble() - 0.4) * 1.2)).Normalized();
            double l2 = 0.05 + 0.15 * rng.NextDouble();
            ter.AddCylinder(knee + bent * (0.5 * l2), bent, r, l2, Materials.RustySteel, "rebar");
        }
    }

    /// <summary>A bump of fines with a ragged edge.</summary>
    private static void Bump(Terrain ter, Rng rng, Vec2 at, double r, double height, Func<double, double, double, bool> clear)
    {
        double res = ter.Resolution, o = ter.Origin, p1 = rng.NextDouble() * Math.Tau, p2 = rng.NextDouble() * Math.Tau;
        int m = (int)Math.Ceiling(1.3 * r / res), cx = (int)Math.Round((at.X - o) / res), cy = (int)Math.Round((at.Y - o) / res);
        for (int iy = Math.Max(0, cy - m); iy <= Math.Min(ter.N - 1, cy + m); iy++)
            for (int ix = Math.Max(0, cx - m); ix <= Math.Min(ter.N - 1, cx + m); ix++)
            {
                double x = o + ix * res, y = o + iy * res, dx = x - at.X, dy = y - at.Y, a = Math.Atan2(dy, dx);
                double edge = r * (1 + 0.18 * Math.Sin(3 * a + p1) + 0.1 * Math.Sin(7 * a + p2)), d = MathUtil.Hypot(dx, dy) / edge;
                if (d >= 1 || !clear(x, y, 0)) continue;
                int k = ter.Index(ix, iy);
                if (ter.Heights[k] < -0.05) continue; // not into a pit
                ter.Heights[k] = (float)Math.Max(ter.Heights[k], 0.01 + height * (1 - d * d) * (0.75 + 0.5 * rng.NextDouble()));
                ter.Materials[k] = (byte)(rng.NextDouble() < 0.65 ? Materials.Gravel : Materials.DarkRock);
            }
    }
}
