using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Protocol;

/// <summary>A place in the picture (0..1 from its left and top) for one of the tools; <paramref name="Now"/>: the one in front.</summary>
public readonly record struct HandMark(double X, double Y, int Tool, bool Now);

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

    /// <summary>The tool in front (which of them all), how fast it turns and how hot it is (0..1); it has switched itself off; it is
    /// stuck.</summary>
    public int Tool { get; init; }
    public double Spin { get; init; }
    public double Heat { get; init; }
    public bool Tripped { get; init; }
    public bool Stalled { get; init; }
    /// <summary>Its chain has caught on a reinforcing bar.</summary>
    public bool Jammed { get; init; }
    /// <summary>What it is at (empty: nothing), so many of so many steps done, and the next one.</summary>
    public string Work { get; init; } = "";
    public int Done { get; init; }
    public int Of { get; init; }
    public string Next { get; init; } = "";
    /// <summary>How far ahead of the tip it is [m], and whether the arm gets there from where the unit stands (1: too far off, -1: too
    /// near).</summary>
    public double? Ahead { get; init; }
    public int Range { get; init; }
    /// <summary>The wrist cannot turn square to what it is at: the saw does not go in.</summary>
    public bool Askew { get; init; }
    /// <summary>Where the recogniser sees something to do.</summary>
    public IReadOnlyList<HandMark> Marks { get; init; } = Array.Empty<HandMark>();

    public override int Bytes => 400;
}
