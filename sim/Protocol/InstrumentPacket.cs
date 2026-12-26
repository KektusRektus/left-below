using System;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Protocol;

/// <summary>Something the radar saw move: range [m], bearing in the body frame (left +) [rad], speed toward the unit [m/s].</summary>
public readonly record struct RadarTarget(double Range, double Bearing, double Closing);

/// <summary>What the wall scanner makes of the wall ahead: how far it is and how thick [m] (null: thicker than it can see through),
/// how many bars are in it (-1: a whole mesh), whether there is a space behind it, and something standing right behind.</summary>
public readonly record struct WallReading(double Distance, double? Thick, int Bars, bool Hollow, bool Behind);

public enum FindKind { Salvage, Door }

/// <summary>Something the arm's camera recognised: where in the body frame [m], what it is, its worth [scrap] (a door: how
/// it is shut, 0 to 2).</summary>
public readonly record struct Find(FindKind Kind, Vec3 At, double Value, string Name);

/// <summary>
/// Readings of the small instruments, whatever was due since the last one (null: nothing new from it), with the pose
/// they were taken at. A few tens of bytes, several times a second.
/// </summary>
public sealed class InstrumentPacket : Packet
{
    public required int Sequence { get; init; }
    public required Vec3 EstimatedPosition { get; init; }
    public required Quat EstimatedAttitude { get; init; }
    public required MapCorrection? AppliedCorrection { get; init; }

    /// <summary>Ultrasonic: nearest echo in its cone [m]; +∞: no echo.</summary>
    public double? Sonar { get; init; }
    /// <summary>Laser rangefinder straight ahead [m]; +∞: no return.</summary>
    public double? Rangefinder { get; init; }
    /// <summary>Wall scanner (a distance of +∞: no wall in reach).</summary>
    public WallReading? Wall { get; init; }
    /// <summary>Radar: what moves (empty: nothing).</summary>
    public RadarTarget[]? Radar { get; init; }
    /// <summary>Microphones: level [dB] and, when a sound stands out, its bearing in the body frame [rad].</summary>
    public double? SoundLevel { get; init; }
    public double? SoundBearing { get; init; }
    /// <summary>Geiger tube: counts per second.</summary>
    public double? Counts { get; init; }
    /// <summary>Environment: temperature [°C], humidity [%], pressure [hPa], explosive gas [% of the lower limit].</summary>
    public double? Temperature { get; init; }
    /// <summary>How far up what looks ahead was turned [rad].</summary>
    public double Tilt { get; init; }
    public double? Humidity { get; init; }
    public double? Pressure { get; init; }
    public double? Gas { get; init; }
    /// <summary>Magnetic field strength [µT].</summary>
    public double? Magnetic { get; init; }
    /// <summary>How strong the radio hears a transmitter that is not one of ours [dBm].</summary>
    public double? Beacon { get; init; }
    /// <summary>Thermal picture, row by row from the top left [°C].</summary>
    public float[]? Thermal { get; init; }
    public int ThermalWidth { get; init; }

    /// <summary>What the arm's camera recognises now (empty: nothing; null: did not look).</summary>
    public Find[]? Finds { get; init; }

    public override int Bytes => 30 + (Sonar is null ? 0 : 2) + (Rangefinder is null ? 0 : 2) + (Wall is null ? 0 : 4) + (Radar is null ? 0 : 1 + 5 * Radar.Length)
        + (SoundLevel is null ? 0 : 1) + (SoundBearing is null ? 0 : 2) + (Counts is null ? 0 : 2) + (Temperature is null ? 0 : 7)
        + (Magnetic is null ? 0 : 2) + (Beacon is null ? 0 : 1) + (Thermal is null ? 0 : 2 * Thermal.Length) + (Finds is null ? 0 : 1 + 8 * Finds.Length);
}
