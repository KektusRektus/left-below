using System;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Sensors;

namespace LeftBelow.Sim.Robots.Walkers;

/// <summary>
/// The walker as a whole unit: the quadruped body plus the same electronics the hopper carries (ESP32, 6-axis IMU,
/// dToF, camera, strobe), a bigger battery and the leg servos' power. The dToF and camera sit on the body's nose.
/// </summary>
public sealed record WalkerParams
{
    /// <summary>The quadruped's body (when <see cref="Drive"/> is not set).</summary>
    public QuadrupedParams Body { get; init; } = new();
    /// <summary>Another undercarriage instead of the four legs (wheels, tracks, six legs, two legs, rotors).</summary>
    public Locomotion.ChassisParams? Drive { get; init; }
    /// <summary>What it moves on.</summary>
    public Locomotion.ChassisParams Chassis => Drive ?? Body;

    /// <summary>The hopper's electronics, reused part for part: IMU noise and biases, ESP32 and camera power, strobe.
    /// Its dToF mount is replaced by <see cref="Tof"/>.</summary>
    public HopperParams Electronics { get; init; } = new();

    /// <summary>dToF on the nose (front face, 2 cm above the body's middle), tilted 15° down.</summary>
    public TofParams Tof { get; init; } = new() { Position = new Vec3(0.15, 0, 0.02) };

    /// <summary>Two-axis rotating lidar on top of the nose.</summary>
    public LidarParams Lidar { get; init; } = new();

    /// <summary>The jerry-rigged shotgun on its back; null = none fitted.</summary>
    public ShotgunParams? Shotgun { get; init; } = new();

    /// <summary>Small instruments and what it can drop, throw or fire.</summary>
    public Payloads.Loadout Loadout { get; init; } = new();

    /// <summary>This unit carrying <paramref name="load"/> (and <paramref name="gun"/> instead of its own): the
    /// undercarriage gets heavier by it.</summary>
    public WalkerParams Carrying(Payloads.Loadout load, ShotgunParams? gun)
    {
        double m = Chassis.BodyMass + load.Mass + (gun is null ? 0 : gun.Mass - (Shotgun?.Mass ?? 0));
        WalkerParams p = this with { Loaded = Math.Max(0, m - Chassis.BodyMass), Loadout = load, Shotgun = gun is null ? Shotgun : gun with { Muzzle = (Shotgun ?? gun).Muzzle } };
        return Drive is { } d ? p with { Drive = d with { BodyMass = m } } : p with { Body = Body with { BodyMass = m } };
    }

    /// <summary>What it carries on top of itself [kg]: the more of what it can carry, the slower it goes and the more it draws.</summary>
    public double Loaded { get; init; }
    /// <summary>A camera is fitted.</summary>
    public bool HasCamera { get; init; } = true;
    /// <summary>A line laser is fitted next to the camera, which reads it.</summary>
    public bool HasLaser { get; init; }
    /// <summary>The spinning lidar is on it.</summary>
    public bool HasLidar { get; init; }
    /// <summary>The same with the lidar at the back of the deck: an arm stands where it would be otherwise. From there it looks out over
    /// the deck and past the arm (<see cref="Payloads.OwnBody"/>); on a short body the arm folds back under it, past its mast.</summary>
    public WalkerParams LidarBehind() => this with { Lidar = Lidar with { Position = new(-Chassis.BodySize.X / 2 + 0.018, Chassis.BodySize.X < 0.2 ? 0.036 : 0, Chassis.BodySize.X < 0.2 ? Chassis.BodySize.Z / 2 + 0.10 : Lidar.Position.Z + 0.01) } };
    public Sensors.LaserParams Laser { get; init; } = new();

    /// <summary>It goes back along its own track when the radio goes quiet (<see cref="Firmware.TrailPilot"/>).</summary>
    public bool RetraceOnLinkLoss { get; init; }

    /// <summary>How much it takes, against an ordinary unit.</summary>
    public double Toughness { get; init; } = 1;
    /// <summary>How much of its noise is heard.</summary>
    public double Hush { get; init; } = 1;

    /// <summary>Stills while it walks (it never flies): the blur limit decides.</summary>
    public CameraParams Camera { get; init; } = new() { When = CameraWhen.Stance, SpinPause = false };

    /// <summary>Battery pack, as an equivalent single cell [Ah] and its internal resistance [ohm].</summary>
    public double CapacityAh { get; init; } = 1.5;
    public double InternalResistance { get; init; } = 0.05;


    /// <summary>The four-legged ones put their feet by what they have seen and felt themselves (<see cref="Firmware.FeltFootholds"/>);
    /// without it they know the ground (tests that want to see the difference).</summary>
    public bool FeelsGround { get; init; } = true;
    /// <summary>Joint encoders: noise of a foot position worked out from the joint angles [m].</summary>
    public double EncoderNoise { get; init; } = 0.0005;
    /// <summary>Leg odometry runs at this period [s] (foot displacement over the period gives the body velocity).</summary>
    public double LegOdometryPeriod { get; init; } = 0.01;
    /// <summary>What the filter assumes for one leg-odometry velocity (slip, compliance, encoder noise) [m/s].</summary>
    public double LegVelocitySigma { get; init; } = 0.05;
    /// <summary>Walking drift the filter allows for: position [m/√m] and heading [rad/√m] uncertainty after one metre
    /// (grows with the square root of the distance). Sets how much a SLAM correction is believed.</summary>
    public double OdometryDrift { get; init; } = 0.05;
    public double OdometryYawDrift { get; init; } = 1.0 * MathUtil.Deg;
    /// <summary>What the filter assumes for the base station's scan-matched pose: position [m] and heading [rad].</summary>
    public double SlamPositionSigma { get; init; } = 0.03;
    public double SlamYawSigma { get; init; } = 1.0 * MathUtil.Deg;

}
