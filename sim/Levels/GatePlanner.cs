using System;
using System.Collections.Generic;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

/// <summary>The bunker's outer gate, in a wall of the first room.</summary>
/// <param name="At">Its middle, in the middle of the wall [m].</param>
/// <param name="Yaw">Its frame (<see cref="Entrance"/>): y of it goes in.</param>
public sealed record Gate(Vec2 At, double Yaw, Entrance Look)
{
    /// <summary>The way in.</summary>
    public Vec2 In => new(-Math.Sin(Yaw), Math.Cos(Yaw));
    /// <summary>To the right of who goes in.</summary>
    public Vec2 Right => new(Math.Cos(Yaw), Math.Sin(Yaw));
    /// <summary>A place <paramref name="side"/> to the right of its middle and <paramref name="inside"/> past the inner face of the wall.</summary>
    public Vec2 From(double side, double inside)
    {
        double y = inside + GatePlanner.Wall / 2;
        return new Vec2(At.X + Right.X * side + In.X * y, At.Y + Right.Y * side + In.Y * y);
    }
}

/// <summary>
/// Puts the gate into a finished top floor: the first room always has a side with nothing but rock behind it. The wall is
/// cut open there and what hung on it goes. Behind the gate the crew's folding grate is locked, so that nothing walks out
/// (a unit does not either: it is let out at the way in), and through it one sees outside. No random numbers: the look comes
/// from the bunker's seed, as it does outside.
/// </summary>
public static class GatePlanner
{
    /// <summary>Thickness of the outer wall [m].</summary>
    public const double Wall = 0.25;
    private const double Half = Entrance.Width / 2;
    /// <summary>From the middle of the wall to where the picture of the outside stands (a fort has 1 m of rock round it) [m].</summary>
    private const double Deep = 0.85;

    /// <summary>Null: no side of the room is an outer one, or something heavy stands at all of them.</summary>
    internal static Gate? Place(Terrain ter, bool[] open, int n, double g, Room room, int seed)
    {
        double o = ter.Origin;
        (int Cost, Gate Gate, List<int> Gone)? best = null;
        for (int k = 0; k < 4; k++)
        {
            // out of the room, and along the wall
            Vec2 d = k switch { 0 => new(1, 0), 1 => new(0, 1), 2 => new(-1, 0), _ => new(0, -1) };
            double deep = (k % 2 == 0 ? room.Width : room.Depth) / 2, wide = (k % 2 == 0 ? room.Depth : room.Width) / 2;
            if (wide < Half + 0.1 || !Outer(d, deep, wide)) continue;
            var gate = new Gate(new Vec2(room.Center.X + d.X * (deep + Wall / 2), room.Center.Y + d.Y * (deep + Wall / 2)), Math.Atan2(d.X, -d.Y), Entrance.Of(seed));
            var gone = new List<int>();
            int cost = 0;
            for (int i = 0; i < ter.Prims.Count; i++)
            {
                Prim p = ter.Prims[i];
                if (p.Kind is "wall" or "ceiling" || p.Bounds.Z0 > Entrance.Height || p.Bounds.Z1 < 0.15) continue;
                var (u0, u1, v0) = Before(gate, p.Bounds);
                // (v: so far into the room from the inner face)
                if (v0 > 0.35 || u0 > wide || u1 < -wide) continue;
                gone.Add(i);
                cost += p.Bounds.Z0 < 0.3 ? 20 : 1;
            }
            if (best is null || cost < best.Value.Cost) best = (cost, gate, gone);
        }
        if (best is not { Cost: < 60 } b) return null;
        foreach (int i in b.Gone) ter.MovePrim(i, ter.Prims[i].Center with { Z = DoorPlanner.Parked });
        Build(ter, b.Gate);
        return b.Gate;

        bool Outer(Vec2 d, double deep, double wide)
        {
            for (double u = -wide - 0.3; u <= wide + 0.3; u += g / 2)
                for (double v = deep + g / 2; ; v += g)
                {
                    int i = (int)Math.Floor((room.Center.X + d.X * v - d.Y * u - o) / g), j = (int)Math.Floor((room.Center.Y + d.Y * v + d.X * u - o) / g);
                    if (i < 0 || j < 0 || i >= n || j >= n) break;
                    if (open[j * n + i]) return false;
                }
            return true;
        }
    }

    /// <summary>Where a box is before the gate: from and to along the wall, and how near it comes to the wall's inner face.</summary>
    private static (double U0, double U1, double V0) Before(Gate gate, Aabb b)
    {
        double u0 = 1e9, u1 = -1e9, v0 = 1e9;
        foreach (double x in new[] { b.X0, b.X1 })
            foreach (double y in new[] { b.Y0, b.Y1 })
            {
                var r = new Vec2(x - gate.At.X, y - gate.At.Y);
                double u = r.X * gate.Right.X + r.Y * gate.Right.Y, v = r.X * gate.In.X + r.Y * gate.In.Y - Wall / 2;
                (u0, u1, v0) = (Math.Min(u0, u), Math.Max(u1, u), Math.Min(v0, v));
            }
        return (u0, u1, v0);
    }

    private static void Build(Terrain ter, Gate gate)
    {
        // the hole: a little deeper than the wall
        Vec2 a = gate.From(-Half, -Wall - 0.02), c = gate.From(Half, 0.02);
        ter.Cut(new Aabb(Math.Min(a.X, c.X), Math.Min(a.Y, c.Y), -1, Math.Max(a.X, c.X), Math.Max(a.Y, c.Y), Entrance.Height), "wall");
        var all = new Pieces();
        // the passage goes on for a step past the grate; what is outside begins there
        const double y0 = -Deep, y1 = -Wall / 2;
        foreach (int s in new[] { -1, 1 }) all.Box(s * (Half + 0.125), (y0 + y1) / 2, 1.2, 0.25, y1 - y0, 2.4, Stuff.Concrete);
        all.Box(0, (y0 + y1) / 2, Entrance.Height + 0.1, 2 * Half, y1 - y0, 0.2, Stuff.Concrete);
        Put(ter, all, gate, "wall");
        Put(ter, gate.Look.Beyond(Deep), gate, "outside");
        Put(ter, Entrance.Grate(1), gate, "grate");
        double back = Entrance.GrateAt + 0.02;
        Mat3 turn = Mat3.FromYawPitchRoll(gate.Yaw, 0, 0);
        ter.AddPane(turn * new Vec3(0, (back - Deep) / 2, Entrance.Height / 2) + new Vec3(gate.At.X, gate.At.Y, 0), new Vec3(2 * Half, back + Deep, Entrance.Height), turn, "grate");
        Put(ter, gate.Look.GateParts(inside: true), gate, "gate");
    }

    private static void Put(Terrain ter, Pieces pieces, Gate gate, string kind)
    {
        Mat3 turn = Mat3.FromYawPitchRoll(gate.Yaw, 0, 0);
        foreach (Piece p in pieces.All)
        {
            Vec3 at = turn * p.At + new Vec3(gate.At.X, gate.At.Y, 0);
            Mat3 r = turn * p.Turn;
            int material = p.Of switch
            {
                Stuff.Steel => Materials.PaintedSteel, Stuff.Rust => Materials.RustySteel, Stuff.Black => Materials.Rubber, Stuff.Timber => Materials.Wood,
                Stuff.Mud => Materials.DarkRock, Stuff.Sign => Materials.Sign, Stuff.Sky => Materials.Sky, Stuff.Lamp => Materials.Lamp, _ => Materials.Concrete,
            };
            if (p.Shape == PieceShape.Rod) ter.AddCylinder(at, r * Vec3.UnitZ, p.Size.X / 2, p.Size.Z, material, kind);
            else ter.AddBox(at, p.Size, r, material, kind);
        }
    }
}
