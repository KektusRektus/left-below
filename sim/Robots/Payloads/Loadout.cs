using System;
using System.Collections.Generic;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Robots.Payloads;

public enum InstrumentKind { Sonar, Rangefinder, Radar, Microphone, Geiger, Environment, Thermal, Magnetometer, WallRadar }

/// <summary>A small instrument as a part: how often it measures, what it draws and weighs, and what it is good and bad
/// at (the editor and the menu show the note).</summary>
/// <param name="Period">Time between readings [s].</param>
/// <param name="Power">[W].</param>
/// <param name="Mass">[kg].</param>
public sealed record InstrumentParams(InstrumentKind Kind, string Name, double Period, double Power, double Mass, string Note)
{
    public static readonly InstrumentParams[] All =
    {
        new(InstrumentKind.Sonar, "Ultrasonic", 0.1, 0.08, 0.009, "distance to the nearest object ahead, to 4 m; also finds wires, roots and glass, misses slanted walls"),
        new(InstrumentKind.Rangefinder, "Rangefinder", 0.1, 0.3, 0.012, "one laser beam, to 40 m"),
        new(InstrumentKind.Radar, "Radar", 0.1, 1.1, 0.025, "detects movement, also through thin walls; unreliable while the unit moves, sometimes sees ghosts"),
        new(InstrumentKind.Microphone, "Microphones", 0.2, 0.05, 0.010, "hears footsteps and where they come from; works best standing still"),
        new(InstrumentKind.Geiger, "Geiger counter", 1.0, 0.05, 0.030, "radiation dose rate"),
        new(InstrumentKind.Environment, "Environment", 1.0, 0.1, 0.008, "temperature, humidity, pressure and explosive gas; reacts slowly"),
        new(InstrumentKind.Thermal, "Thermal camera", 0.25, 0.15, 0.010, "low-resolution heat image; needs no light"),
        new(InstrumentKind.Magnetometer, "Magnetometer", 0.2, 0.01, 0.004, "magnetic field strength; warns of places that disturb the gyro"),
        new(InstrumentKind.WallRadar, "Wall scanner", 0.25, 0.6, 0.060, "looks into the wall ahead, from less than a metre: how thick it is, bars, hollow places, what stands behind it"),
    };

    public static InstrumentParams Of(InstrumentKind k) => Array.Find(All, p => p.Kind == k)!;
}

/// <summary>How the operator has set one small instrument.</summary>
public sealed record InstrumentSetting
{
    public bool On { get; init; } = true;
    /// <summary>Readings against its usual pace: faster costs power and radio; slower, a counter counts longer and is
    /// steadier.</summary>
    public double Rate { get; init; } = 1;
    /// <summary>Its other way to work: ultrasonic in a narrow far cone, radar and microphones more sensitive (and more
    /// often wrong), the thermal camera with twice the pixels (and more noise). Nothing on the rest.</summary>
    public bool Alternative { get; init; }

    /// <summary>Power against the usual.</summary>
    public double Power => On ? 0.4 + 0.6 * Rate + (Alternative ? 0.2 : 0) : 0;
}

/// <summary>A single-use flamethrower: a tank, a valve and an igniter.</summary>
public sealed record FlamerParams
{
    public double Range { get; init; } = 2.6;
    /// <summary>Half-angle of the flame [rad] and how long the tank lasts [s].</summary>
    public double Spread { get; init; } = 0.30;
    public double Burn { get; init; } = 2.5;
    /// <summary>What it does to a creature each second.</summary>
    public double Harm { get; init; } = 450;
    public double Mass { get; init; } = 0.50;
}

/// <summary>A small turret that aims itself at what comes close. Each hit wounds; about ten put a stalker down.</summary>
public sealed record TurretParams
{
    public int Rounds { get; init; } = 24;
    public double Range { get; init; } = 6;
    /// <summary>Turn rate [rad/s] and time between shots [s].</summary>
    public double Slew { get; init; } = 2.5;
    public double Cycle { get; init; } = 0.3;
    /// <summary>What a round does to a creature, on average.</summary>
    public double Harm { get; init; } = 16;
    /// <summary>Aiming error, one standard deviation [rad].</summary>
    public double Scatter { get; init; } = 0.03;
    /// <summary>Power while it watches [W].</summary>
    public double Power { get; init; } = 2.5;
    public double Mass { get; init; } = 0.95;
}

/// <summary>A loud horn: drives creatures back while it sounds, and tells all the others where the unit is.</summary>
public sealed record SirenParams
{
    public double Range { get; init; } = 5;
    /// <summary>Everything this near hears it [m].</summary>
    public double HeardRange { get; init; } = 25;
    public double Power { get; init; } = 9;
    public double Mass { get; init; } = 0.12;
}

/// <summary>The manipulator: reaches out in front of the unit, works door wheels, cuts trip wires, picks things up into its
/// basket, puts fallen units back on their feet and repairs them with a utility pack. A little camera on its wrist
/// recognises what is worth having.</summary>
public sealed record ArmParams
{
    /// <summary>From the front of the body [m].</summary>
    public double Reach { get; init; } = 0.45;
    /// <summary>What the basket holds [kg].</summary>
    public double Basket { get; init; } = 2.5;
    /// <summary>How long a door wheel takes [s]; one that is rusted in, four times that.</summary>
    public double Turn { get; init; } = 3;
    /// <summary>How long a pick-up takes [s].</summary>
    public double Grab { get; init; } = 2.5;
    /// <summary>How long a trip wire takes [s].</summary>
    public double Cut { get; init; } = 4;
    /// <summary>How long putting a fallen unit upright takes [s].</summary>
    public double Lift { get; init; } = 3;
    /// <summary>How long hooking a unit on the tow strap takes [s]; one down a pit, twice that.</summary>
    public double Hook { get; init; } = 1.5;
    /// <summary>A utility pack this near the unit or the one it repairs will do, whoever carries it [m].</summary>
    public double PackWithin { get; init; } = 2;
    /// <summary>At work [W].</summary>
    public double Power { get; init; } = 5;
    /// <summary>Led by hand with nothing running [W] (null: the same).</summary>
    public double? Held { get; init; }
    public double Mass { get; init; } = 0.28;
    /// <summary>How it is drawn: "arm" (Patrik's), "rig" or "saw" (<see cref="Looks.RigModel"/>).</summary>
    public string Model { get; init; } = "arm";
    /// <summary>It turns door wheels and shuts grilles; what it does with other units (tows, rights, repairs).</summary>
    public bool Doors { get; init; } = true;
    public bool Helps { get; init; } = true;
    /// <summary>A unit that carries less does not take it [kg].</summary>
    public double LeastPayload { get; init; }
    /// <summary>What it can do when the operator leads it.</summary>
    public HandParams Hand { get; init; } = new();
    public bool Has(Work.HandTool t)
    {
        foreach (Work.HandTool h in Hand.Tools) if (h == t) return true;
        return false;
    }

    /// <summary>The one a part of the catalogue is (null: that is no arm).</summary>
    public static ArmParams? Of(string part) => part switch { Design.PartCatalogue.Arm => new(), Design.PartCatalogue.Rig => Dismantling, Design.PartCatalogue.Saw => ConcreteSaw, _ => null };
    public string Part => Model switch { "rig" => Design.PartCatalogue.Rig, "saw" => Design.PartCatalogue.Saw, _ => Design.PartCatalogue.Arm };

    /// <summary>The dismantling arm: gripper, driver, grinder and cutters on one head. Too coarse for a door wheel.</summary>
    public static ArmParams Dismantling { get; } = new()
    {
        Model = "rig", Mass = 0.75, Reach = 0.50, Basket = 4, Doors = false, LeastPayload = 1.0, Power = 9, Grab = 2, Cut = 2.5,
        Hand = new HandParams
        {
            Tools = new[] { Work.HandTool.Gripper, Work.HandTool.Driver, Work.HandTool.Grinder, Work.HandTool.Cutters }, Fingers = 0.092, Wrist = 0.335, Rise = 0.045, Least = 0.115, Swivel = 75 * Numerics.MathUtil.Deg, Torque = 7, Force = 30,
            Mass = 0.4, Stiffness = 1300, Damping = 45, Speed = 0.30, Unfold = 1.2, Lens = new Numerics.Vec3(-0.035, 0, 0.088), LooksDown = 27 * Numerics.MathUtil.Deg,
        },
    };

    /// <summary>The concrete saw: a chain on a bar that comes out of its head as far as the wall is thick, shears for the bars in it, and a hammer that breaks what was cut out. It carries nothing and opens nothing with a wheel.</summary>
    public static ArmParams ConcreteSaw { get; } = new()
    {
        Model = "saw", Mass = 1.3, Reach = 0.82, Basket = 0, Doors = false, Helps = false, LeastPayload = 1.3, Power = 45, Held = 8,
        Hand = new HandParams
        {
            Tools = new[] { Work.HandTool.Saw, Work.HandTool.Shears, Work.HandTool.Hammer }, Fingers = 0.225, Wrist = 0.52, Rise = 0.072, Least = 0.245, Swivel = 60 * Numerics.MathUtil.Deg, Torque = 24, Force = 60, Mass = 1.1, Stiffness = 2200, Damping = 95,
            Speed = 0.24, Unfold = 1.6, Swap = 0.9, Blade = 0.045, Bite = 1.4e-4, Slide = 0.13, Lens = new Numerics.Vec3(-0.06, 0.075, 0.13), LooksDown = 27 * Numerics.MathUtil.Deg,
        },
    };
}

/// <summary>A spool of optical fibre paid out behind the unit: while it holds, the link is perfect, and other units can
/// use this one as a base station.</summary>
public sealed record FibreParams
{
    public double Length { get; init; } = 60;
    public double Mass { get; init; } = 0.16;
    /// <summary>A unit that carries less does not haul one [kg].</summary>
    public const double LeastPayload = 0.2;
}

/// <summary>A spool of power cable: the unit that pays it out uses nothing of its battery, and others charge beside it. Only for the
/// heaviest units.</summary>
public sealed record CableParams
{
    public double Length { get; init; } = 60;
    public double Mass { get; init; } = 0.8;
    public const double LeastPayload = 1.0;
}

/// <summary>What a unit carries besides its sensor head. Data only: the world and the instruments do the rest.</summary>
public sealed record Loadout
{
    public IReadOnlyList<InstrumentKind> Instruments { get; init; } = Array.Empty<InstrumentKind>();
    /// <summary>Where each of them sits in the body frame [m], in the same order (empty: with the sensor head).</summary>
    public IReadOnlyList<Numerics.Vec3> Mounts { get; init; } = Array.Empty<Numerics.Vec3>();
    /// <summary>Lures to drop: they chirp for a minute and draw creatures away.</summary>
    public int Decoys { get; init; }
    /// <summary>Directional mines to set down, facing where the unit faces.</summary>
    public int Mines { get; init; }
    public FlamerParams? Flamer { get; init; }
    public TurretParams? Turret { get; init; }
    public SirenParams? Siren { get; init; }
    /// <summary>Breaching charges: set down, off after <see cref="World.ChargeDelay"/>.</summary>
    public int Charges { get; init; }
    public ArmParams? Arm { get; init; }
    public FibreParams? Fibre { get; init; }
    public CableParams? Cable { get; init; }
    /// <summary>Its spools can be connected to the end of a line that lies there.</summary>
    public bool Reconnector { get; init; }
    /// <summary>Flashbangs to throw ahead.</summary>
    public int Flashbangs { get; init; }
    public LauncherParams? Launcher { get; init; }
    public SounderParams? Sounder { get; init; }
    public UtilityParams? Utility { get; init; }

    /// <summary>What starts in the arm's basket (<see cref="SpareKind.Id"/>), each as often as there are of it. Not in <see cref="Mass"/>: it is
    /// weighed with what the basket holds.</summary>
    public IReadOnlyList<string> Spares { get; init; } = Array.Empty<string>();

    public const double DecoyMass = 0.06, MineMass = 0.18, ChargeMass = 0.30, FlashbangMass = 0.09;

    /// <summary>Other things that weigh [kg].</summary>
    public double Extra { get; init; }

    /// <summary>Everything here together [kg].</summary>
    public double Mass
    {
        get
        {
            double m = Extra + Decoys * DecoyMass + Mines * MineMass + Charges * ChargeMass + (Arm?.Mass ?? 0) + (Fibre?.Mass ?? 0) + (Cable?.Mass ?? 0) + Flashbangs * FlashbangMass + (Launcher?.Mass ?? 0) + (Sounder?.Mass ?? 0) + (Utility?.Mass ?? 0) + (Flamer?.Mass ?? 0) + (Turret?.Mass ?? 0) + (Siren?.Mass ?? 0);
            foreach (InstrumentKind k in Instruments) m += InstrumentParams.Of(k).Mass;
            return m;
        }
    }

    public bool Has(InstrumentKind k)
    {
        foreach (InstrumentKind i in Instruments) if (i == k) return true;
        return false;
    }
}
