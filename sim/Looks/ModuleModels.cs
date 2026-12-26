using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Looks;

/// <summary>The lidar's drawing (assets-src/LIDAR.obj): how its two bodies turn.</summary>
public static class LidarModel
{
    /// <summary>Where the head's axis goes through the tower's, over the bottom [m], and its angle to the floor.</summary>
    public const double AxisHeight = 0.036, AxisAngle = 53.5 * MathUtil.Deg;
    /// <summary>Turns a second to look at. The real ones (11 and 180) would only flicker on a screen.</summary>
    private const double TowerTurns = 1.1, HeadTurns = 3.7;
    public static readonly Vec3 Axis = new(0, -Math.Cos(AxisAngle), Math.Sin(AxisAngle));
    public static readonly Dictionary<string, MeshLook> Bodies = MeshLook.Load("lidar", Paints.Lidar);

    /// <summary>What it stands on when it is not on the deck itself.</summary>
    public static BodyPart? Post(WalkerParams p)
    {
        double deck = p.Chassis.BodySize.Z / 2, foot = p.Lidar.Position.Z - AxisHeight;
        return foot - deck < 0.012 ? null : BodyPart.Rod(p.Lidar.Position with { Z = deck }, p.Lidar.Position with { Z = foot + 0.002 }, 0.009);
    }

    public static double Tower(double time) => time * TowerTurns % 1 * Math.Tau;
    public static double Head(double time) => time * HeadTurns % 1 * Math.Tau;
}

/// <summary>The turret's drawing (assets-src/Turret_.obj). The whole of it turns about the vertical through its origin, the
/// head with the gun about a level axis. The gun points along -y in the file, along +x on the unit.</summary>
public static class TurretModel
{
    public const string Base = "turret_base", HeadBody = "Turret head";
    /// <summary>A point on the head's level axis, in the file's axes [m].</summary>
    public static readonly Vec3 Pivot = new(-0.020, 0.035, 0.060);
    /// <summary>The end of the barrel, seen from there.</summary>
    private static readonly Vec3 Tip = new Vec3(0, -0.0494, 0.0703) - Pivot;
    public const double Lowest = -25 * MathUtil.Deg, Highest = 55 * MathUtil.Deg;
    public static readonly Dictionary<string, MeshLook> Bodies = MeshLook.Load("turret", Paints.Turret);

    /// <summary>Where it stands on the deck of a body this big.</summary>
    public static Vec3 Mount(Vec3 bodySize) => new(-0.05, 0, bodySize.Z / 2);

    /// <summary>File axes to the unit's, for a gun that points <paramref name="bearing"/> to the left.</summary>
    public static Mat3 Turn(double bearing) => Mat3.FromQuat(Quat.FromAxisAngle(Vec3.UnitZ, bearing + Math.PI / 2));
    /// <summary>The head about its axis: + is up.</summary>
    public static Mat3 Raise(double elevation) => Mat3.FromQuat(Quat.FromAxisAngle(Vec3.UnitX, -elevation));

    /// <summary>The muzzle in the unit's frame.</summary>
    public static Vec3 Muzzle(Vec3 bodySize, double bearing, double elevation) => Mount(bodySize) + Turn(bearing) * (Pivot + Raise(elevation) * Tip);
    /// <summary>Where the gun points in the unit's frame.</summary>
    public static Vec3 Aim(double bearing, double elevation) => Turn(bearing) * (Raise(elevation) * new Vec3(0, -1, 0));
}
