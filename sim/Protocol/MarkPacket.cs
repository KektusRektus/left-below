using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Protocol;

/// <summary>A relay in sight: which one, where it says it lies (site frame) [m], where the unit measured it in its body frame [m]
/// and how far off that may be [m].</summary>
public readonly record struct MarkSight(int Id, Vec3 At, Vec3 Seen, double Sigma);

/// <summary>The relays a unit sees, with the pose it believes it has. Every relay knows its own place, so these are fixed points
/// for the map. A few bytes, twice a second. Not in the reference.</summary>
public sealed class MarkPacket : Packet
{
    public required Vec3 EstimatedPosition { get; init; }
    public required Quat EstimatedAttitude { get; init; }
    public required MapCorrection? AppliedCorrection { get; init; }
    public required MarkSight[] Sights { get; init; }
    public override int Bytes => 26 + 13 * Sights.Length;
}
