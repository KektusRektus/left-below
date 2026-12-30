using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Robots.Locomotion;

/// <summary>A foot as the odometry needs it: where it is (world) and whether it stands.</summary>
public readonly record struct FootState(Vec3 World, bool Stands);

/// <summary>How the back of a unit with a joint in it is bent: the rear half tucked under (stretched back: less than nothing)
/// and turned to the left, and twisted to the right (its left side up), against the front half [rad].</summary>
public readonly record struct SpineBend(double Tuck, double Turn, double Twist = 0)
{
    public bool Straight => Tuck == 0 && Turn == 0 && Twist == 0;
    public Mat3 Turned => Mat3.FromQuat(Quat.FromAxisAngle(Vec3.UnitZ, Turn) * Quat.FromAxisAngle(Vec3.UnitY, -Tuck) * Quat.FromAxisAngle(Vec3.UnitX, Twist));
    /// <summary>Where a point of the straight body is now: behind the joint at <paramref name="joint"/> it moves with the rear half.</summary>
    public Vec3 Bent(Vec3 p, Vec3 joint) => Straight || p.X >= joint.X ? p : joint + Turned * (p - joint);
}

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

    /// <param name="below">It stands on what is under this height (null: on top of everything there).</param>
    void Reset(Vec2 spawn, double yaw, double? below = null);
    void Step();
    void Shove(Vec3 dv, Vec3 dw);
    /// <summary>Where the legs begin in the body frame and how long they are (none: wheels, tracks, rotors).</summary>
    IReadOnlyList<(Vec3 At, double Length)> Hips { get; }
    /// <summary>It is limp: its body and feet are where they are dragged. <see cref="Reset"/> gives it its will back.</summary>
    void Trail(LimpBody limp);

    // ---- what the unit's odometry and power meter read
    /// <summary>The feet (none: wheels, tracks, rotors).</summary>
    IReadOnlyList<FootState> Feet { get; }
    /// <summary>Without feet: the body velocity its own sensor measures (wheel encoders, optical flow), body frame
    /// [m/s], and its standard deviation; null while it has nothing to measure against.</summary>
    (Vec3 Velocity, double Sigma)? MeasureVelocity(Rng rng);
    /// <summary>What its motors push with (their current tells) is much more than what the accelerometer feels of it:
    /// something holds it. Wheels that turn all the same turn on the spot.</summary>
    bool HeldBack => false;
    /// <summary>How much higher than usual it stands, for rough ground [m] (set: as it was when the game was saved).</summary>
    double Raised { get => 0; set { } }
    /// <summary>Footfalls, metres rolled, seconds flown: whatever makes the noise; counts up.</summary>
    int Steps { get; }
    /// <summary>How much of a noise a creature hears one of those is (1 = every one).</summary>
    double StepLoudness { get; }
    /// <summary>The drive needs no power to hold (parked wheels, a landed drone).</summary>
    bool Resting { get; }
    /// <summary>How its back is bent (a body in one piece: never).</summary>
    SpineBend Spine => default;
    /// <summary>How many times more than usual holding on costs it now (on a wall).</summary>
    double Strain => 1;
    /// <summary>One line for the terminal: what it is doing.</summary>
    string Status { get; }
}

public enum PartShape { Box, Cylinder }

/// <summary>A simple shape of the unit's body in the body frame, for drawing (true view, map wireframe, editor):
/// a box centred on <paramref name="A"/> with full size <paramref name="Size"/>, or a cylinder from
/// <paramref name="A"/> to <paramref name="B"/>.</summary>
public readonly record struct BodyPart(PartShape Shape, Vec3 A, Vec3 B, double Radius, Vec3 Size)
{
    /// <summary>The catalogue part this box stands for ("" for a shape of its own).</summary>
    public string Of { get; init; } = "";

    public static BodyPart Box(Vec3 centre, Vec3 size) => new(PartShape.Box, centre, centre, 0, size);
    public static BodyPart Rod(Vec3 a, Vec3 b, double radius) => new(PartShape.Cylinder, a, b, radius, Vec3.Zero);
}

/// <summary>A leg with two segments in the body frame.</summary>
public readonly record struct LegLine(Vec3 Hip, Vec3 Knee, Vec3 Foot);

/// <summary>What every kind of undercarriage has in common: a data record per kind builds its own body.</summary>
public abstract record ChassisParams
{
    /// <summary>Display name of the unit.</summary>
    public virtual string Name { get; init; } = "Unit";
    /// <summary>Whole unit [kg] and its body box (length, width, height) [m].</summary>
    public double BodyMass { get; init; } = 1.5;
    /// <summary>What is left of its cells against their label: the depot has old stock, and only what flies gets fresh ones.
    /// (With all of it ground units went for one to two hours, and nobody had to look at the battery.)</summary>
    public double CellsLeft { get; init; } = 0.4;
    public Vec3 BodySize { get; init; } = new(0.30, 0.16, 0.08);
    /// <summary>What it carries on top of itself and still walks, drives or flies properly [kg].</summary>
    public double Payload { get; init; } = 0.45;
    /// <summary>How much of a blast gets through to what matters (a big unit's frame and plates take the rest).</summary>
    public double BlastShare { get; init; } = 1;
    /// <summary>Centre of mass over the middle of the body box [m] (a heavy payload on top raises it).</summary>
    public Vec3 CentreOfMass { get; init; } = Vec3.Zero;
    /// <summary>The joint in its back, in the body frame (null: a body in one piece).</summary>
    public virtual Vec3? SpineJoint => null;
    /// <summary>Body middle over the ground when standing [m].</summary>
    public abstract double RideHeight { get; }
    /// <summary>How far down it can go on its legs to work on something low [m].</summary>
    public virtual double Kneel => 0;

    /// <summary>Quick and careful speed [m/s], quick and careful turn [rad/s].</summary>
    public abstract double TopSpeed { get; }
    public abstract double CarefulSpeed { get; }
    /// <summary>Fastest on a long even stretch, by itself, when that much is asked for [m/s].</summary>
    public virtual double RunSpeed => TopSpeed;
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
    /// <summary>What is bolted onto it (body frame): drawn with it and bumps into things.</summary>
    public IReadOnlyList<BodyPart> Fittings { get; init; } = Array.Empty<BodyPart>();
    /// <summary>Its shapes with the feet at <paramref name="feet"/> (body frame; empty: as it stands), then what is
    /// bolted on.</summary>
    /// <param name="spine">How its back is bent.</param>
    public IEnumerable<BodyPart> Parts(IReadOnlyList<Vec3> feet, SpineBend spine = default)
    {
        foreach (BodyPart p in OwnParts(feet, spine)) yield return p;
        foreach (BodyPart p in Fittings) yield return p;
    }
    /// <summary>Its legs with the feet at <paramref name="feet"/> (body frame; empty: as it stands).</summary>
    public virtual IReadOnlyList<LegLine> LegLines(IReadOnlyList<Vec3> feet, SpineBend spine = default) => Array.Empty<LegLine>();
    protected abstract IEnumerable<BodyPart> OwnParts(IReadOnlyList<Vec3> feet, SpineBend spine);

    /// <summary>Points of the fittings that bump into things: corners of boxes, both ends of rods.</summary>
    public IEnumerable<Vec3> FittingPoints()
    {
        foreach (BodyPart p in Fittings)
        {
            if (p.Shape == PartShape.Cylinder)
            {
                Vec3 d = (p.B - p.A).Normalized(), u = Vec3.Cross(d, Math.Abs(d.X) < 0.9 ? Vec3.UnitX : Vec3.UnitY).Normalized() * p.Radius, v = Vec3.Cross(d, u);
                foreach (Vec3 c in new[] { p.A, p.B }) { yield return c + u; yield return c - u; yield return c + v; yield return c - v; }
                continue;
            }
            for (int i = 0; i < 8; i++)
                yield return p.A + new Vec3(((i & 1) - 0.5) * p.Size.X, (((i >> 1) & 1) - 0.5) * p.Size.Y, (((i >> 2) & 1) - 0.5) * p.Size.Z);
        }
    }
}
