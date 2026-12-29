using System;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;

namespace LeftBelow.Base.Mapping;

/// <summary>
/// How far a look is to be trusted, from what it says itself: the points of a unit that stands lie within a centimetre of what they
/// hit, those of a hopper that flies and turns two to six centimetres off, and all of one look by the same amount. The map is put
/// together by that: what is certain holds, what is not gives way. The numbers were measured (docs/LOCALIZATION.md,
/// <c>CabinetTripTests.Spread</c>), not guessed. Patrik's idea; not in the reference.
/// </summary>
public static class Certainty
{
    /// <summary>What a look is held against [m]: with a spread of this much it counts half.</summary>
    public const double Even = 0.01;

    /// <summary>Spread of a look's points beside what the sensor itself is off by [m].</summary>
    /// <param name="hops">The unit is a hopper: where it says nothing of its foot it is in the air, and knows its way by the IMU alone.</param>
    public static double Spread(TofPacket f, bool hops) =>
        f.StanceFoot is not null ? 0.004 + 0.003 * f.GyroRate
        : hops ? 0.022 + 0.008 * f.GyroRate
        : 0.004 + 0.007 * Math.Max(0, f.GyroRate - 0.3);

    /// <summary>What a look with so much spread counts, 0..1.</summary>
    public static double Weight(double spread) => 1 / (1 + spread * spread / (Even * Even));
}
