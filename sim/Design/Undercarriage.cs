using System;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Design;

/// <summary>What a dimension of an undercarriage may be [m] (what its firmware was tuned for).</summary>
public readonly record struct SizeRange(double Low, double Standard, double High)
{
    public bool Holds(double v) => v >= Low - 1e-6 && v <= High + 1e-6;
}

/// <summary>An undercarriage kind that can be stretched: its ranges, its bare weight and how to build it.</summary>
/// <param name="SizeName">What its fourth dimension is.</param>
/// <param name="FrameMass">Frame, motors and legs at the standard size, without anything mounted [kg].</param>
public sealed record UndercarriageType(UndercarriageKind Kind, string Name, string SizeName, SizeRange Length, SizeRange Width, SizeRange Height, SizeRange Size,
    double FrameMass, ChassisParams Standard, string Note)
{
    public static readonly UndercarriageType[] All =
    {
        new(UndercarriageKind.Wheels, "Four wheels", "Wheel diameter", new(0.18, 0.26, 0.40), new(0.10, 0.15, 0.24), new(0.05, 0.07, 0.12), new(0.08, 0.12, 0.17),
            1.316, RoverParams.Wheeled, "quick, quiet, frugal; a brick stops it"),
        new(UndercarriageKind.Tracks, "Tracks", "Ground clearance", new(0.22, 0.28, 0.42), new(0.10, 0.13, 0.22), new(0.05, 0.07, 0.12), new(0.02, 0.03, 0.045),
            2.036, RoverParams.TrackedUnit, "climbs rubble, carries much; slow and loud"),
        new(UndercarriageKind.Quadruped, "Four legs", "Standing height", new(0.28, 0.30, 0.36), new(0.15, 0.16, 0.19), new(0.06, 0.08, 0.10), new(0.17, 0.18, 0.19),
            0.952, new QuadrupedParams(), "a jointed back: gallops, steps over things, squeezes through holes"),
        new(UndercarriageKind.Heavy, "Four legs, large", "Standing height", new(0.45, 0.48, 0.576), new(0.24, 0.256, 0.304), new(0.096, 0.128, 0.16), new(0.272, 0.288, 0.304),
            4.9, HeavyParams.Standard, "a big walker: strides over rubble, gallops, carries much; loud and wide"),
        new(UndercarriageKind.Hexapod, "Six legs", "Standing height", new(0.30, 0.34, 0.44), new(0.12, 0.14, 0.20), new(0.05, 0.07, 0.11), new(0.11, 0.13, 0.15),
            2.236, StepperParams.Hexapod, "always on three legs, carries much; wide and slow"),
        new(UndercarriageKind.Biped, "Two legs", "Standing height", new(0.12, 0.14, 0.17), new(0.12, 0.13, 0.15), new(0.10, 0.13, 0.17), new(0.27, 0.30, 0.31),
            1.096, StepperParams.Biped, "tall and narrow, sprints; easily knocked over"),
        new(UndercarriageKind.Rotors, "Four rotors", "Rotor diameter", new(0.10, 0.11, 0.26), new(0.10, 0.11, 0.26), new(0.03, 0.035, 0.06), new(0.031, 0.04, 0.10),
            0.041, ScoutParams.Whoop, "flies over everything, not for long; everything hears it"),
    };

    public static UndercarriageType Of(UndercarriageKind k) => Array.Find(All, t => t.Kind == k)!;

    /// <summary>Its own weight at these dimensions [kg]: motors stay, the frame grows with its size.</summary>
    public double MassAt(double length, double width, double height, double size)
    {
        double area = length * width / (Length.Standard * Width.Standard), k = size / Size.Standard;
        return Kind == UndercarriageKind.Rotors
            ? FrameMass * (0.35 * area + 0.65 * k * k)
            : FrameMass * (0.55 + 0.30 * area * (0.6 + 0.4 * height / Height.Standard) + 0.15 * k);
    }

    /// <summary>How much it carries on top of its standard outfit at these dimensions [kg].</summary>
    public double PayloadAt(double size) => Kind == UndercarriageKind.Rotors ? Standard.Payload * Math.Pow(size / Size.Standard, 3) : Standard.Payload;

    /// <summary>The undercarriage at these dimensions weighing <paramref name="mass"/> in all, its middle of mass at
    /// <paramref name="com"/>.</summary>
    public ChassisParams Build(double length, double width, double height, double size, double mass, Vec3 com)
    {
        var body = new Vec3(length, width, height);
        double load = mass / Standard.BodyMass;
        switch (Standard)
        {
            case RoverParams { Tracked: false } r:
            {
                double x = length / 2 - 0.03, rad = size / 2;
                return r with
                {
                    BodyMass = mass, BodySize = body, CentreOfMass = com, Payload = PayloadAt(size), PowerMove = r.PowerMove * load,
                    Wheels = RoverParams.Pairs(rad, 0.035, width / 2 + 0.03, (x, -0.01), (-x, -0.01)),
                    Stiff = r.Stiff * load, Damp = r.Damp * load, SideForce = r.SideForce * Math.Max(1, load) * 0.12 / size,
                };
            }
            case RoverParams r:
            {
                double k = length / 0.28, low = -height / 2 - size + 0.035;
                return r with
                {
                    BodyMass = mass, BodySize = body, CentreOfMass = com, Payload = PayloadAt(size), PowerMove = r.PowerMove * load,
                    Wheels = RoverParams.Pairs(0.035, 0.05, width / 2 + 0.035, (0.17 * k, low + 0.055), (0.115 * k, low), (0.06 * k, low), (0, low), (-0.06 * k, low), (-0.115 * k, low), (-0.17 * k, low + 0.055)),
                    Stiff = r.Stiff * load, Damp = r.Damp * load, SideForce = r.SideForce * Math.Max(1, load),
                };
            }
            case QuadrupedParams q:
                return q with { BodyMass = mass, BodySize = body, Hip = new Vec3(length / 2 - 0.03, width / 2, -height / 2 + 0.01), StandHeight = size, Payload = PayloadAt(size) };
            case HeavyParams h:
            {
                double k = 1 / h.Scale;
                QuadrupedParams small = h.Small with { BodySize = body * k, Hip = new Vec3(length * k / 2 - 0.03, width * k / 2, -height * k / 2 + 0.01), StandHeight = size * k };
                return h with { Small = small, BodyMass = mass, BodySize = body, Payload = PayloadAt(size), PowerHold = h.PowerHold * load, PowerMove = h.PowerMove * load };
            }
            case StepperParams { Balancing: false } s:
            {
                double kx = length / 0.34, out_ = (width - 0.14) / 2;
                var legs = new StepLeg[s.Legs.Count];
                for (int i = 0; i < legs.Length; i++)
                {
                    StepLeg l = s.Legs[i];
                    double side = Math.Sign(l.Hip.Y);
                    legs[i] = new StepLeg(new Vec3(l.Hip.X * kx, side * width / 2, 0), new Vec2(l.Home.X * kx, l.Home.Y + side * out_), l.Group);
                }
                return s with { BodyMass = mass, BodySize = body, CentreOfMass = com, Legs = legs, Stand = size, Payload = PayloadAt(size), PowerHold = s.PowerHold * load, PowerMove = s.PowerMove * load };
            }
            case StepperParams s:
            {
                var legs = new StepLeg[2];
                double y = width / 2 - 0.015;
                for (int i = 0; i < 2; i++)
                {
                    double side = i == 0 ? 1 : -1;
                    legs[i] = new StepLeg(new Vec3(0, side * y, -height / 2 + 0.015), new Vec2(0, side * (y + 0.005)), i);
                }
                return s with { BodyMass = mass, BodySize = body, CentreOfMass = com, Legs = legs, Stand = size, Payload = PayloadAt(size), PowerHold = s.PowerHold * load, PowerMove = s.PowerMove * load };
            }
            case ScoutParams w:
            {
                // momentum theory: hover power goes with weight^1.5 over the rotors' size, thrust with its square
                double k = size / Size.Standard;
                return w with
                {
                    BodyMass = mass, BodySize = body, CentreOfMass = com, RotorRadius = size / 2, Payload = PayloadAt(size),
                    PowerHold = w.PowerHold * Math.Pow(load, 1.5) / k, ThrustToWeight = w.ThrustToWeight * k * k * k / load,
                };
            }
            default: throw new InvalidOperationException();
        }
    }
}
