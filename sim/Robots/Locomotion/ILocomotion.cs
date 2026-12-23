using System;
using System.Collections.Generic;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Robots.Walkers;

namespace Saltopto.Sim.Robots.Locomotion;

/// <summary>A foot as the odometry needs it: where it is (world) and whether it stands.</summary>
public readonly record struct FootState(Vec3 World, bool Stands);

/// <summary>
/// How a unit moves: legs, wheels, tracks, rotors. The unit (<see cref="WalkerRobot"/>) carries the electronics, the
/// sensors, the filter and the battery and does not care what is underneath. Steps at 1 kHz.
/// </summary>
public interface ILocomotion
{
    ChassisParams Chassis { get; }
    WalkerInput Input { get; }

    // ---- true state
    Vec3 Position { get; }
    Vec3 Velocity { get; }
    Quat Attitude { get; }
    /// <summary>Body frame [rad/s].</summary>
    Vec3 AngularVelocity { get; }
    bool Fallen { get; }
    bool Trapped { get; }
    /// <summary>It wants to go on but cannot (no foothold, a wall, a drop).</summary>
    bool Stalled { get; }
    int Recoveries { get; }

    void Reset(Vec2 spawn, double yaw);
    void Step();
    void Shove(Vec3 dv, Vec3 dw);

    // ---- what the unit's odometry and power meter read
    /// <summary>The feet (none: wheels, tracks, rotors).</summary>
    IReadOnlyList<FootState> Feet { get; }
    /// <summary>Without feet: the body velocity its own sensor measures (wheel encoders, optical flow), body frame
    /// [m/s], and its standard deviation; null while it has nothing to measure against.</summary>
    (Vec3 Velocity, double Sigma)? MeasureVelocity(Rng rng);
    /// <summary>Footfalls, metres rolled, seconds flown: whatever makes the noise; counts up.</summary>
    int Steps { get; }
    /// <summary>How much of a noise a creature hears one of those is (1 = every one).</summary>
    double StepLoudness { get; }
    /// <summary>The drive needs no power to hold (parked wheels, a landed drone).</summary>
    bool Resting { get; }
    /// <summary>One line for the terminal: what it is doing.</summary>
    string Status { get; }
}

public enum PartShape { Box, Cylinder }

/// <summary>A simple shape of the unit's body in the body frame, for drawing (true view, map wireframe, editor):
/// a box centred on <paramref name="A"/> with full size <paramref name="Size"/>, or a cylinder from
/// <paramref name="A"/> to <paramref name="B"/>.</summary>
public readonly record struct BodyPart(PartShape Shape, Vec3 A, Vec3 B, double Radius, Vec3 Size)
{
    public static BodyPart Box(Vec3 centre, Vec3 size) => new(PartShape.Box, centre, centre, 0, size);
    public static BodyPart Rod(Vec3 a, Vec3 b, double radius) => new(PartShape.Cylinder, a, b, radius, Vec3.Zero);
}

/// <summary>What every kind of undercarriage has in common: a data record per kind builds its own body.</summary>
public abstract record ChassisParams
{
    /// <summary>Display name of the unit.</summary>
    public virtual string Name { get; init; } = "Unit";
    /// <summary>Whole unit [kg] and its body box (length, width, height) [m].</summary>
    public double BodyMass { get; init; } = 1.5;
    public Vec3 BodySize { get; init; } = new(0.30, 0.16, 0.08);
    /// <summary>What it carries on top of itself and still walks, drives or flies properly [kg].</summary>
    public double Payload { get; init; } = 0.6;
    /// <summary>Centre of mass over the middle of the body box [m] (a heavy payload on top raises it).</summary>
    public Vec3 CentreOfMass { get; init; } = Vec3.Zero;
    /// <summary>Body middle over the ground when standing [m].</summary>
    public abstract double RideHeight { get; }

    /// <summary>Quick and careful speed [m/s], quick and careful turn [rad/s].</summary>
    public abstract double TopSpeed { get; }
    public abstract double CarefulSpeed { get; }
    public abstract double TopTurn { get; }
    public abstract double CarefulTurn { get; }
    /// <summary>It can move sideways.</summary>
    public virtual bool Strafes => true;

    /// <summary>Drive power holding still, extra at top speed, and getting up [W].</summary>
    public virtual double PowerHold { get; init; } = 1.5;
    public virtual double PowerMove { get; init; } = 5.0;
    public virtual double PowerRecover { get; init; } = 8.0;

    /// <summary>Moments of inertia of the body as a box [kg·m²].</summary>
    public Vec3 Inertia
    {
        get
        {
            Vec3 s = BodySize;
            double k = BodyMass / 12;
            return new Vec3(k * (s.Y * s.Y + s.Z * s.Z), k * (s.X * s.X + s.Z * s.Z), k * (s.X * s.X + s.Y * s.Y));
        }
    }

    public abstract ILocomotion Create(ITerrain terrain, Vec2 spawn, double yaw);
    /// <summary>Its shapes with the feet at <paramref name="feet"/> (body frame; empty: as it stands).</summary>
    public abstract IEnumerable<BodyPart> Parts(IReadOnlyList<Vec3> feet);
}
