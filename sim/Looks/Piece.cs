using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Looks;

public enum PieceShape { Box, Rod, Ball }

/// <summary>What a piece of a building is made of (Dark: a hole one cannot see into).</summary>
public enum Stuff { Concrete, Stain, Steel, Rust, Black, Dark, Earth, Mud, Timber, Sack, Sign, Glass, Sky, Lamp }

/// <summary>One simple shape of something that stands still.</summary>
/// <param name="Size">Box: its sides. Rod: twice the radius, twice the radius, its length (along its own z). Ball: its three
/// diameters.</param>
public readonly record struct Piece(PieceShape Shape, Vec3 At, Vec3 Size, Mat3 Turn, Stuff Of)
{
    /// <summary>Whether a point is inside.</summary>
    public bool Holds(Vec3 p)
    {
        Vec3 d = Turn.TransposeMultiply(p - At);
        double x = 2 * d.X / Size.X, y = 2 * d.Y / Size.Y, z = 2 * d.Z / Size.Z;
        return Shape switch
        {
            PieceShape.Box => Math.Abs(x) < 1 && Math.Abs(y) < 1 && Math.Abs(z) < 1,
            PieceShape.Rod => x * x + y * y < 1 && Math.Abs(z) < 1,
            _ => x * x + y * y + z * z < 1,
        };
    }
}

/// <summary>Pieces as they are put together.</summary>
public sealed class Pieces
{
    private readonly List<Piece> _all = new();
    public IReadOnlyList<Piece> All => _all;

    public void Box(double x, double y, double z, double w, double d, double h, Stuff of, double yaw = 0, double pitch = 0, double roll = 0) =>
        _all.Add(new Piece(PieceShape.Box, new Vec3(x, y, z), new Vec3(w, d, h), Mat3.FromYawPitchRoll(yaw, pitch, roll), of));

    /// <summary>From one corner to the other.</summary>
    public void Block(double x0, double x1, double y0, double y1, double z0, double z1, Stuff of) =>
        Box((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2, x1 - x0, y1 - y0, z1 - z0, of);

    public void Rod(Vec3 a, Vec3 b, double radius, Stuff of)
    {
        Vec3 z = (b - a).Normalized();
        Vec3 x = (Math.Abs(z.X) < 0.9 ? Vec3.UnitX - z * z.X : Vec3.UnitY - z * z.Y).Normalized(), y = Vec3.Cross(z, x);
        _all.Add(new Piece(PieceShape.Rod, (a + b) * 0.5, new Vec3(2 * radius, 2 * radius, (b - a).Length), new Mat3(x.X, y.X, z.X, x.Y, y.Y, z.Y, x.Z, y.Z, z.Z), of));
    }

    public void Ball(double x, double y, double z, double w, double d, double h, Stuff of, double yaw = 0) =>
        _all.Add(new Piece(PieceShape.Ball, new Vec3(x, y, z), new Vec3(w, d, h), Mat3.FromYawPitchRoll(yaw, 0, 0), of));

    /// <summary>Another set, turned about z and moved.</summary>
    public void Add(Pieces other, Vec3 at, double yaw)
    {
        Mat3 r = Mat3.FromYawPitchRoll(yaw, 0, 0);
        foreach (Piece p in other._all) _all.Add(p with { At = at + r * p.At, Turn = r * p.Turn });
    }
}
