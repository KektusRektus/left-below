using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Base.Exploration;

/// <summary>A piece of floor the operator has closed: no unit that finds its own way goes in, whatever the map shows there. By hand it
/// can be driven anywhere. A rectangle along the map's axes [m, map frame].</summary>
public readonly record struct NoGoZone(Vec2 Low, Vec2 High)
{
    /// <summary>A smaller one is a slip of the hand [m].</summary>
    public const double Least = 0.2;

    public static NoGoZone Between(Vec2 a, Vec2 b) => new(new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y)), new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)));

    public Vec2 Size => High - Low;
    public bool Has(Vec2 p) => p.X >= Low.X && p.X <= High.X && p.Y >= Low.Y && p.Y <= High.Y;
    /// <summary>How far a place is from it [m] (0: inside).</summary>
    public double From(Vec2 p) => MathUtil.Hypot(Math.Max(0, Math.Max(Low.X - p.X, p.X - High.X)), Math.Max(0, Math.Max(Low.Y - p.Y, p.Y - High.Y)));

    public static bool Any(IReadOnlyList<NoGoZone> all, Vec2 p)
    {
        foreach (NoGoZone z in all) if (z.Has(p)) return true;
        return false;
    }
}
