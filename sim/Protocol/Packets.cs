using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Protocol;

/// <summary>
/// Pose correction from the base station's map: x' = Rz(<see cref="Theta"/>) x + <see cref="Translation"/>, applied to the
/// robot's raw odometry. Reference: <c>corrA</c> / <c>matcher.t, matcher.th</c>.
/// </summary>
public readonly record struct MapCorrection(Vec3 Translation, double Theta)
{
    public static readonly MapCorrection Zero = new(Vec3.Zero, 0);
    public bool IsZero => Theta == 0 && Translation.X == 0 && Translation.Y == 0 && Translation.Z == 0;
}

/// <summary>Anything that goes over the radio. <see cref="Bytes"/> sets the airtime.</summary>
public abstract class Packet
{
    /// <summary>Robot time when the packet was made [s].</summary>
    public required double Time { get; init; }
    public abstract int Bytes { get; }
}

/// <summary>
/// One dToF frame as sent by the robot: per zone a status byte and ~5 bytes per target, plus the robot's own pose
/// estimate. No truth. Reference: the frame object of <c>ToF.capture</c> minus its truth fields.
/// </summary>
public sealed class TofPacket : Packet
{
    public const int MaxTargets = 4;

    public required int Sequence { get; init; }
    public required int Zones { get; init; }
    public required double FieldOfView { get; init; }
    public required double Depression { get; init; }
    /// <summary>Sensor position in the body frame [m].</summary>
    public required Vec3 MountPosition { get; init; }
    public required float[] Ranges { get; init; }
    /// <summary>1: the zone measured something, 0: no return.</summary>
    public required byte[] Valid { get; init; }
    /// <summary>In <see cref="Valid"/>, set by the base station: the return came from another unit of the team, so it says
    /// nothing about the place.</summary>
    public const byte OnUnit = 2;

    /// <summary>What was in the way that can be pushed about, for the picture: which thing (<see cref="Movable"/>), in which zone, how
    /// far. The rest of the frame is as if it were not there. Null: nothing. (No part of what is counted as sent.)</summary>
    public (ushort Thing, byte Zone, float Range)[]? Movables { get; init; }

    /// <summary>The same frame with other validity.</summary>
    public TofPacket With(byte[] valid) => new()
    {
        Time = Time, Sequence = Sequence, Zones = Zones, FieldOfView = FieldOfView, Depression = Depression, MountPosition = MountPosition, Ranges = Ranges,
        Valid = valid, TargetCount = TargetCount, TargetDistance = TargetDistance, TargetSigma = TargetSigma, TargetSignal = TargetSignal,
        TargetReflectance = TargetReflectance, EstimatedPosition = EstimatedPosition, EstimatedAttitude = EstimatedAttitude, GyroRate = GyroRate,
        ResetCount = ResetCount, AppliedCorrection = AppliedCorrection, StanceFoot = StanceFoot, Feet = Feet, FeetStance = FeetStance, Wander = Wander,
    };
    public required byte[] TargetCount { get; init; }
    public required float[] TargetDistance { get; init; }
    public required float[] TargetSigma { get; init; }
    public required float[] TargetSignal { get; init; }
    public required float[] TargetReflectance { get; init; }
    /// <summary>The robot's estimate when the frame was taken (with <see cref="AppliedCorrection"/> already in it).</summary>
    public required Vec3 EstimatedPosition { get; init; }
    public required Quat EstimatedAttitude { get; init; }
    /// <summary>Gyro rate magnitude [rad/s]: a spinning robot smears its zones.</summary>
    public required double GyroRate { get; init; }
    /// <summary>How often the robot's estimator was restarted (it then starts again from scratch).</summary>
    public required int ResetCount { get; init; }
    /// <summary>The base station's correction the robot had applied to its estimate, if any.</summary>
    public required MapCorrection? AppliedCorrection { get; init; }
    /// <summary>In stance: where the robot believes its foot is, relative to <see cref="EstimatedPosition"/> (leg
    /// encoder and attitude, the foot pinned at touchdown) [m]. Null in flight. Not in the reference.</summary>
    public Vec3? StanceFoot { get; init; }
    /// <summary>A walker's feet in the body frame from its joint encoders (FL, FR, HL, HR) [m], for the operator's
    /// picture of the robot. Null on a hopper. Not in the reference.</summary>
    public Vec3[]? Feet { get; init; }
    /// <summary>Bit i: walker leg i stands.</summary>
    public byte FeetStance { get; init; }
    /// <summary>How far off a walker's own reckoning may have gone since it started [m] (<see cref="LidarPacket.Wander"/>).</summary>
    public double Wander { get; init; }

    /// <summary>Header (pose, time) 36 bytes, a status byte per zone and 5 bytes per target. Reference: <c>Link.push</c>.</summary>
    public override int Bytes
    {
        get
        {
            int b = 36 + Zones * Zones;
            for (int k = 0; k < Zones * Zones; k++) b += 5 * TargetCount[k];
            if (StanceFoot is not null) b += 13; // a flag byte and three floats
            if (Feet is not null) b += 1 + 6 * Feet.Length; // stance bits and three int16 mm per foot
            if (Wander > 0) b += 2;
            return b;
        }
    }
}

/// <summary>What the picture's recogniser says it sees.</summary>
public enum Sighting { Unit, Hostile, Objective, Item, Note, Work }

/// <summary>Something recognised in a still. The recogniser is sometimes wrong about what it is.</summary>
/// <param name="Confidence">How sure it is, 0..1.</param>
/// <param name="X0">The box around it, as parts of the picture's width and height, from the top left.</param>
/// <param name="Of">Something an arm works on: which sort (<see cref="Work.WorkKinds.Sorts"/>).</param>
public readonly record struct Detection(Sighting What, float Confidence, float X0, float Y0, float X1, float Y1, byte Of = 0);

/// <summary>
/// One camera still as sent by the robot: the 80x60 thumbnail (a ~2.5 kB JPEG on the air), the on-board vegetation
/// label and confidence per tile, how it was exposed, and the robot's pose estimate when it was taken. The full
/// picture stays on the robot's microSD card. Reference: the packet of <c>Camera.capture</c>.
/// </summary>
public sealed class CameraPacket : Packet
{
    /// <summary>Still number on the robot (1, 2, ...).</summary>
    public required int Sequence { get; init; }
    public required int ThumbWidth { get; init; }
    public required int ThumbHeight { get; init; }
    /// <summary>8-bit RGB, row 0 at the top.</summary>
    public required byte[] Thumb { get; init; }
    public required int TilesX { get; init; }
    public required int TilesY { get; init; }
    /// <summary>Per tile: 1 vegetation, 0 not, -1 cannot say.</summary>
    public required sbyte[] Labels { get; init; }
    public required float[] Confidence { get; init; }
    /// <summary>Total gain (1 = 2 ms at unity analog gain).</summary>
    public required double Gain { get; init; }
    public required bool Led { get; init; }
    /// <summary>Expected motion blur [px].</summary>
    public required double BlurPx { get; init; }
    public required double HorizontalFov { get; init; }
    /// <summary>Rolling-shutter readout time [s].</summary>
    public required double Readout { get; init; }
    /// <summary>Taken at the top of a hop (else standing).</summary>
    public required bool AtApex { get; init; }
    /// <summary>Camera position in the body frame [m] and downward tilt [rad] (it sits with the dToF).</summary>
    public required Vec3 MountPosition { get; init; }
    public required double Depression { get; init; }
    public required Vec3 EstimatedPosition { get; init; }
    public required Quat EstimatedAttitude { get; init; }
    /// <summary>Gyro [rad/s, body frame] when it was taken.</summary>
    public required Vec3 Gyro { get; init; }
    public required int ResetCount { get; init; }
    public required MapCorrection? AppliedCorrection { get; init; }

    /// <summary>One of the moving picture: only what changed since the one before is sent (a quarter of a bit per pixel), no tiles.</summary>
    public bool Live { get; init; }
    /// <summary>With a moving picture: a walker's feet and which of them stand (<see cref="TofPacket.Feet"/>).</summary>
    public Vec3[]? Feet { get; init; }
    public byte FeetStance { get; init; }

    /// <summary>Header, two bytes per tile and the thumbnail. Reference: <c>bytes: 16 + GX * GY * 2 + 2500</c>. A moving picture: header
    /// with pose, the change, feet as in <see cref="TofPacket"/>.</summary>
    public override int Bytes => (Live ? 36 + ThumbWidth * ThumbHeight / 32 + (Feet is null ? 0 : 1 + 6 * Feet.Length) : 16 + TilesX * TilesY * 2 + 2500) + 6 * Detections.Length;

    /// <summary>Where a point of the body frame is in the picture: 0..1 to the right and down, more or less when it is outside of it;
    /// null behind the camera.</summary>
    public Vec2? Place(Vec3 body)
    {
        Vec3 d = body - MountPosition;
        double c = System.Math.Cos(Depression), s = System.Math.Sin(Depression), ahead = d.X * c - d.Z * s, up = d.X * s + d.Z * c;
        if (ahead < 0.05) return null;
        double th = System.Math.Tan(HorizontalFov / 2), tv = th * ThumbHeight / ThumbWidth;
        return new Vec2(0.5 - 0.5 * d.Y / (ahead * th), 0.5 - 0.5 * up / (ahead * tv));
    }

    /// <summary>What the unit's own recogniser made out in the picture.</summary>
    public Detection[] Detections { get; init; } = System.Array.Empty<Detection>();
}

/// <summary>A unit on standby or in deep sleep is still there.</summary>
public sealed class BeatPacket : Packet
{
    public required bool Asleep { get; init; }
    public override int Bytes => 16;
}

/// <summary>Something else that calls on the network: its number, where it says it is, how strong it comes in [dBm].</summary>
public sealed class StrayPacket : Packet
{
    public required int Number { get; init; }
    public required Vec3 At { get; init; }
    public required double Rssi { get; init; }
    public override int Bytes => 24;
}

/// <summary>
/// One laser line frame: for every camera row the column of the line's peak (sub-pixel, NaN = no line in that row),
/// with the geometry as calibrated and the robot's own pose estimate. The base station triangulates the points.
/// Reference: the <c>kind: 'laser'</c> packet of <c>LaserLine.capture</c>.
/// </summary>
public sealed class LaserPacket : Packet
{
    public required int Sequence { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    /// <summary>Peak column per row [px], NaN where the row saw no line.</summary>
    public required float[] Rows { get; init; }
    public required double HorizontalFov { get; init; }
    /// <summary>Rolling shutter readout of the frame [s].</summary>
    public required double Readout { get; init; }
    /// <summary>The laser and camera as calibrated (what the base triangulates with).</summary>
    public required LaserGeometry Geometry { get; init; }
    public required Vec3 EstimatedPosition { get; init; }
    public required Quat EstimatedAttitude { get; init; }
    public required Vec3 EstimatedVelocity { get; init; }
    /// <summary>Gyro [rad/s, body frame].</summary>
    public required Vec3 Gyro { get; init; }
    public required int ResetCount { get; init; }
    public required MapCorrection? AppliedCorrection { get; init; }
    public override int Bytes => 40 + Height * 2;
}
