using System;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Work;

/// <summary>Something to work on as the level was generated: what, where, and from what seed. Every world makes its own of it.</summary>
/// <param name="Kind">One of <see cref="WorkKinds.Machines"/>, "circuit" or "wall".</param>
/// <param name="Of">Circuit: which door; wall: on which side of it a locker stands (0: none).</param>
/// <param name="Cells">Wall: what one can walk through once it is open.</param>
public sealed record WorkSpec(string Key, string Kind, Vec3 At, double Yaw, int Seed, int Floor, int Of, int[] Cells)
{
    /// <summary>Its boxes are in the terrain from here on (-1: they are not in it yet).</summary>
    public int First { get; init; } = -1;

    public WorkPiece Make()
    {
        WorkPiece w = Kind switch { "wall" => WorkKinds.Wall(At, Yaw, Of), "circuit" => WorkKinds.Circuit(At, Yaw, Of), _ => WorkKinds.Machine(Kind, At, Yaw, Seed, Floor) };
        (w.Key, w.Cells) = (Key, Cells);
        return w;
    }
}
