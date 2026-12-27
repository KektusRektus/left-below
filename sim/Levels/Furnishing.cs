using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

/// <summary>One piece of furniture as it was put into a room: which shapes of the terrain it is made of.</summary>
/// <param name="First">Its first shape, and <paramref name="Count"/> of them.</param>
/// <param name="At">On the floor in the middle of its back edge.</param>
/// <param name="Yaw">Its x axis; its front looks along y [rad].</param>
/// <param name="Cells">The open cells it closed, being too tall to step over.</param>
public sealed record Furnishing(string Name, int First, int Count, Vec3 At, double Yaw, int[] Cells);
