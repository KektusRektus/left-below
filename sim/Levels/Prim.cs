using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

public enum PrimType
{
    /// <summary>Oriented box: centre, half extents, rotation.</summary>
    Box,
    /// <summary>Solid cylinder: centre, unit axis, radius, half length.</summary>
    Cylinder,
    /// <summary>Hollow cylinder (tyre): like a cylinder with an inner radius.</summary>
    Ring,
    /// <summary>Porous sphere of foliage: rays pass with a probability given by the density.</summary>
    Leaf,
    /// <summary>Irregular convex lump (a piece of broken concrete): the inside of a handful of planes.</summary>
    Chunk,
}

/// <summary>Axis-aligned bounding box [m].</summary>
public readonly record struct Aabb(double X0, double Y0, double Z0, double X1, double Y1, double Z1)
{
    public bool Contains(Vec3 p) => !(p.X < X0 || p.X > X1 || p.Y < Y0 || p.Y > Y1 || p.Z < Z0 || p.Z > Z1);
}

/// <summary>
/// A solid (or porous) 3D primitive in the level: walls, crates, barrels, pipes... Reference: the objects in
/// <c>Terrain.prims</c>. After creation only the centre can change (<see cref="Terrain.MovePrim"/>), the way a cylinder
/// points (<see cref="Terrain.TurnPrim"/>) and how a box that falls is turned (<see cref="Terrain.PosePrim"/>).
/// </summary>
public sealed class Prim
{
    public PrimType Type { get; init; }
    /// <summary>What it is ("wall", "crate", "thing", ...). Used by game logic and the review screen.</summary>
    public string Kind { get; init; } = "";
    public int Material { get; init; }
    public Vec3 Center { get; internal set; }

    /// <summary>Box: half extents along its local axes [m].</summary>
    public Vec3 HalfExtents { get; init; }
    /// <summary>Box, chunk: rotation local -> world.</summary>
    public Mat3 Rotation { get; internal set; } = Mat3.Identity;
    /// <summary>It was turned since it was put there (<see cref="Terrain.PosePrim"/>), and how it stood then.</summary>
    public bool Turns => Stood is not null;
    internal Mat3? Stood { get; set; }

    /// <summary>Cylinder/ring: unit axis.</summary>
    public Vec3 Axis { get; internal set; }
    /// <summary>Cylinder/ring: outer radius; leaf: sphere radius [m].</summary>
    public double Radius { get; init; }
    /// <summary>Ring: inner radius [m].</summary>
    public double InnerRadius { get; init; }
    /// <summary>Cylinder/ring: half length along the axis [m].</summary>
    public double HalfLength { get; init; }
    /// <summary>Leaf: density [1/m] (probability of a ray hit per metre of path).</summary>
    public double Density { get; init; }
    /// <summary>Chunk: its faces as outward unit normals and distances from the centre [m] (world axes).</summary>
    public (Vec3 Normal, double Distance)[] Faces { get; internal set; } = System.Array.Empty<(Vec3, double)>();
    /// <summary>Chunk: its corners, relative to the centre [m].</summary>
    public Vec3[] Corners { get; internal set; } = System.Array.Empty<Vec3>();
    /// <summary>Chunk: the same as it was made, before <see cref="Rotation"/> (it can be turned after that).</summary>
    public (Vec3 Normal, double Distance)[] MadeFaces { get; init; } = System.Array.Empty<(Vec3, double)>();
    public Vec3[] MadeCorners { get; init; } = System.Array.Empty<Vec3>();
    /// <summary>Porous prims (foliage) do not collide; rays may pass through.</summary>
    public bool Porous { get; internal set; }
    /// <summary>The kind of whatever a saw made of something.</summary>
    public const string Cut = "piece";
    /// <summary>What it is a piece of, once a saw got at that.</summary>
    internal Work.Body? Body { get; set; }
    /// <summary>What falls knocks against this, and where it was then.</summary>
    internal (Work.Placed Solid, Vec3 Center, Mat3 Rotation, Vec3 Axis)? Knocked { get; set; }
    /// <summary>The other way round: bodies stop at it, light goes through (what closes the gaps of a grate).</summary>
    public bool Clear { get; init; }

    /// <summary>Only what bodies and ranging sensors meet of something that is drawn in detail elsewhere (<see cref="Work.WorkLook"/>):
    /// a camera looks through it.</summary>
    public bool Drawn { get; init; }

    public Aabb Bounds { get; internal set; }
}
