using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Protocol;

/// <summary>What the base station asks a unit to do by itself: go along these points (map frame), then look around.</summary>
/// <param name="Look">Heading to look at when it is there [rad] (null: as it comes).</param>
/// <param name="Sweep">How far to turn about that heading [rad] (0: not at all; 2π: once round).</param>
public sealed record FlightOrder(IReadOnlyList<Vec2> Path, double? Look = null, double Sweep = 0)
{
    /// <summary>The points before the last one are only corners: it does not stop at them.</summary>
    public bool Through { get; init; }
    /// <summary>Share of its top speed it goes at.</summary>
    public double Pace { get; init; } = 0.7;
}
