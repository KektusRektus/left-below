using System;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

/// <summary>Deepest penetration of a point into the ground or a solid primitive.</summary>
/// <param name="Depth">Penetration depth [m], positive.</param>
/// <param name="Normal">Outward unit normal (direction to push the point out).</param>
public readonly record struct Contact(double Depth, Vec3 Normal);

/// <param name="T">Distance along the (unit) ray direction [m].</param>
/// <param name="Normal">Surface normal at the hit.</param>
/// <param name="Material">Index into <see cref="Materials.All"/>.</param>
/// <param name="Leaf">True for hits in porous vegetation.</param>
/// <param name="Paint">A colour of its own instead of the material's (<see cref="Looks.Paints"/>), 0 = none.</param>
public readonly record struct RayHit(double T, Vec3 Normal, int Material, bool Leaf, int Paint = 0, ushort Movable = 0);

/// <summary>
/// Everything the simulation may ask about the static (and slowly moving) world. All terrain queries go through
/// this interface (docs/ARCHITECTURE.md), so a different backend can be swapped in later.
/// </summary>
public interface ITerrain
{
    /// <summary>Ground height of the heightfield at (x, y) [m] (bilinear).</summary>
    double Height(double x, double y);
    /// <summary>Unit normal of the heightfield at (x, y).</summary>
    Vec3 Normal(double x, double y);
    /// <summary>Material index of the heightfield at (x, y).</summary>
    int MaterialAt(double x, double y);
    /// <summary>Deepest contact of point p with the ground or any solid primitive, or null if free.</summary>
    Contact? Contact(Vec3 p);
    /// <summary>True if p is below the ground or inside a solid primitive.</summary>
    bool SolidAt(Vec3 p);
    /// <summary>
    /// First hit along a ray from <paramref name="origin"/> in unit direction <paramref name="dir"/> up to <paramref name="tMax"/>.
    /// <paramref name="rng"/> drives porous vegetation; with null, vegetation behaves as its mean.
    /// </summary>
    RayHit? RayAll(Vec3 origin, Vec3 dir, double tMax, Rng? rng);

    /// <summary>The same for a body on its way: what is loose and gives way to it does not count.</summary>
    RayHit? RayFirm(Vec3 origin, Vec3 dir, double tMax) => RayAll(origin, dir, tMax, null);
    /// <summary>Top surface (ground or solid/leafy primitive, ignoring the ceiling) at (x, y) [m].</summary>
    double TopAt(double x, double y);
    /// <summary>The same, but only what is under <paramref name="below"/> [m]: under a duct or a table that is the floor.</summary>
    double TopAt(double x, double y, double? below) => below is not double z ? TopAt(x, y)
        : RayAll(new Vec3(x, y, z), -Vec3.UnitZ, z + 6, null) is { } hit ? Math.Max(z - hit.T, Height(x, y)) : Height(x, y);
    /// <summary>For very many rays at one moment (a camera picture), from several threads: gives the same hits as
    /// <see cref="RayAll"/>. Null when rays need random numbers here (vegetation) and have to be cast one after
    /// another. Good only until something in the world moves.</summary>
    IRayBatch? Batch() => null;
}

/// <summary>See <see cref="ITerrain.Batch"/>.</summary>
public interface IRayBatch
{
    /// <summary>Like <see cref="ITerrain.RayAll"/>; every thread brings its own <paramref name="notes"/>.</summary>
    RayHit? Cast(Vec3 origin, Vec3 dir, double tMax, RayNotes notes);
}

/// <summary>What one thread remembers while it casts: which primitives this ray has already been tested against.</summary>
public sealed class RayNotes
{
    internal int[] Stamp = System.Array.Empty<int>();
    internal int Id;
}
