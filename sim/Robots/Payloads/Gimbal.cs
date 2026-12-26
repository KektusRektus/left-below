using System;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Robots.Payloads;

/// <summary>
/// What looks ahead on a unit sits on joints that are driven together: the sensor head (camera, dToF, line laser), the small instruments
/// that look one way, and the weapons on the hull. The operator tilts them all at once; sideways the unit turns. The lidar, the
/// turret and what listens or sniffs have no part in it.
/// </summary>
public static class Gimbal
{
    /// <summary>Half the length of a barrel [m]: it turns about its middle.</summary>
    public const double HalfBarrel = 0.07;

    /// <summary>A tilt (positive: up) as a turn in the body frame.</summary>
    public static Mat3 Turn(double tilt) => tilt == 0 ? Mat3.Identity : Mat3.FromQuat(Quat.FromAxisAngle(Vec3.UnitY, -tilt));

    /// <summary>Where the end of a barrel is that is at <paramref name="level"/> when it looks straight ahead [m, body frame].</summary>
    public static Vec3 Muzzle(Vec3 level, double tilt) => tilt == 0 ? level : Turn(tilt) * new Vec3(HalfBarrel, 0, 0) + level - new Vec3(HalfBarrel, 0, 0);

    /// <summary>Whether a part from the catalogue tilts.</summary>
    public static bool Tilts(string part) => part is Design.PartCatalogue.Head or Design.PartCatalogue.Shotgun or Design.PartCatalogue.Autoloader
        or Design.PartCatalogue.Launcher or Design.PartCatalogue.Flamer or "sonar" or "rangefinder" or "thermal" or "radar" or "wallradar";
}
