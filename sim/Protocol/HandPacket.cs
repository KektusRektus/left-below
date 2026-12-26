using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Protocol;

/// <summary>One picture of the arm's camera while the operator leads it, with what the arm knows of itself from its joints and
/// currents.</summary>
public sealed class HandPacket : Packet
{
    public required int Sequence { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    /// <summary>8-bit RGB, row 0 at the top. A moving picture is sent as what changed: far less than a still.</summary>
    public required byte[] Rgb { get; init; }
    /// <summary>The tip from the arm's base in the unit's frame [m].</summary>
    public required Vec3 Tip { get; init; }
    /// <summary>How far it is stretched out, how much of its strength it uses, how far the fingers are closed (0..1).</summary>
    public required double Stretch { get; init; }
    public required double Load { get; init; }
    public required double Grip { get; init; }
    /// <summary>It has hold of something; it touches something.</summary>
    public required bool Holding { get; init; }
    public required bool Touching { get; init; }

    public override int Bytes => 400;
}
