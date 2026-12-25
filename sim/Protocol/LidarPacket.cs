using System;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Protocol;

/// <summary>
/// How a two-axis rotating lidar points its beam: a mirror spins the beam fast in a plane (the fast axis is tilted
/// <c>tilt</c> up from horizontal, so the plane leans off vertical), and the whole head turns slowly about the body's
/// vertical axis. Both encoder angles go into the packet; robot and base station use the same arithmetic.
/// </summary>
public static class LidarGeometry
{
    /// <summary>Beam direction in the body frame for head angle <paramref name="head"/> (about body z) and mirror angle
    /// <paramref name="fast"/> (0 = straight ahead of the head) [rad].</summary>
    public static Vec3 Direction(double head, double fast, double tilt)
    {
        // in the head frame: u = forward, v = (fast axis) x u, the fast axis a = (0, cos tilt, sin tilt)
        double cf = Math.Cos(fast), sf = Math.Sin(fast), ct = Math.Cos(tilt), st = Math.Sin(tilt);
        double x = cf, y = sf * st, z = -sf * ct;
        double ch = Math.Cos(head), sh = Math.Sin(head);
        return new Vec3(ch * x - sh * y, sh * x + ch * y, z);
    }
}

/// <summary>
/// Points of the two-axis lidar from one short window (the ESP32 forwards a thinned share of what the lidar measures):
/// per point its time in the window, both encoder angles and the range. With the robot's pose estimate, velocity and
/// gyro at the end of the window the base station places every point (de-skewed for the motion in the window).
/// </summary>
public sealed class LidarPacket : Packet
{
    public required int Sequence { get; init; }
    /// <summary>The echoes of a sounder's chirp, not a lidar's beam.</summary>
    public bool Echo { get; init; }
    /// <summary>Per point: time before <see cref="Packet.Time"/> [s], head and mirror angle [rad], range [m].</summary>
    public required float[] Age { get; init; }
    public required float[] Head { get; init; }
    public required float[] Fast { get; init; }
    public required float[] Range { get; init; }
    /// <summary>Optical centre in the body frame [m] and the fast axis' tilt [rad].</summary>
    public required Vec3 MountPosition { get; init; }
    public required double Tilt { get; init; }
    public required Vec3 EstimatedPosition { get; init; }
    public required Quat EstimatedAttitude { get; init; }
    public required Vec3 EstimatedVelocity { get; init; }
    /// <summary>Gyro [rad/s, body frame].</summary>
    public required Vec3 Gyro { get; init; }
    public required int ResetCount { get; init; }
    public required MapCorrection? AppliedCorrection { get; init; }
    /// <summary>How far off the unit's own reckoning may have gone since it started [m]: it only grows, fast when it is hit or slides.</summary>
    public double Wander { get; init; }
    /// <summary>What was in the way that can be pushed about, for the picture: points of the same window, each with its thing
    /// (<see cref="Movable"/>). The packet's own points are as if it were not there. Null: nothing. (No part of what is counted as sent.)</summary>
    public (LidarPacket Points, ushort[] Things)? Movables { get; set; }
    public int Count => Range.Length;
    /// <summary>Header and pose, how sure it is of it, then 7 bytes a point (age 1, two angles 2 each, range 2).</summary>
    public override int Bytes => 66 + Count * 7;

    /// <summary>The same window with only the points <paramref name="keep"/> says.</summary>
    public LidarPacket With(bool[] keep)
    {
        float[] Of(float[] a)
        {
            var l = new System.Collections.Generic.List<float>(a.Length);
            for (int i = 0; i < a.Length; i++) if (keep[i]) l.Add(a[i]);
            return l.ToArray();
        }
        return new LidarPacket
        {
            Time = Time, Sequence = Sequence, Echo = Echo, Age = Of(Age), Head = Of(Head), Fast = Of(Fast), Range = Of(Range), MountPosition = MountPosition, Tilt = Tilt,
            EstimatedPosition = EstimatedPosition, EstimatedAttitude = EstimatedAttitude, EstimatedVelocity = EstimatedVelocity, Gyro = Gyro, ResetCount = ResetCount,
            AppliedCorrection = AppliedCorrection, Wander = Wander,
        };
    }

    /// <summary>The points in the world, for a robot pose <paramref name="p"/>, <paramref name="q"/> at the end of the
    /// window: each moved back along the velocity and gyro by its age.</summary>
    public Vec3[] Place(Vec3 p, Quat q)
    {
        var pts = new Vec3[Count];
        Mat3 r = Mat3.FromQuat(q);
        Vec3 vw = EstimatedVelocity;
        Vec3 ww = r * Gyro;
        for (int i = 0; i < pts.Length; i++)
        {
            double a = Age[i];
            Quat qi = a > 0 && ww.Length > 1e-9 ? (Quat.FromAxisAngle(ww, -ww.Length * a) * q) : q;
            Mat3 ri = Mat3.FromQuat(qi);
            Vec3 o = p - vw * a + ri * MountPosition;
            pts[i] = o + ri * LidarGeometry.Direction(Head[i], Fast[i], Tilt) * Range[i];
        }
        return pts;
    }
}
