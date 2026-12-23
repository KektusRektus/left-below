using System;
using System.Collections.Generic;
using Saltopto.Sim.Creatures;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Robots.Locomotion;
using Saltopto.Sim.Robots.Payloads;
using Saltopto.Sim.Robots.Walkers;
using Saltopto.Sim.Sensors;

namespace Saltopto.Sim.Play;

/// <summary>Difficulty of a run: how many Things live in the bunker and how dangerous each one is.</summary>
public sealed record Difficulty(string Name, int Things, ThingParams Thing)
{
    public static readonly Difficulty Calm = new("Calm", 1, new ThingParams(Speed: 0.75, Cooldown: 1.6));
    public static readonly Difficulty Normal = new("Normal", 1, new ThingParams());
    public static readonly Difficulty Hard = new("Hard", 2, new ThingParams(Speed: 1.15, Cooldown: 0.7));
    public static readonly Difficulty Dread = new("Dread", 3, new ThingParams(Speed: 1.3, Cooldown: 0.5));
    public static readonly Difficulty[] All = { Calm, Normal, Hard, Dread };
}

/// <summary>What else lives there besides the stalkers.</summary>
public sealed record Fauna(string Name, bool Mixed)
{
    public static readonly Fauna Stalkers = new("Stalkers", false);
    public static readonly Fauna Mix = new("All kinds", true);
    public static readonly Fauna[] All = { Stalkers, Mix };
}

/// <summary>How much of the bunker came down.</summary>
public sealed record DebrisLevel(string Name, double Factor)
{
    public static readonly DebrisLevel Light = new("Light", 0.35);
    public static readonly DebrisLevel Normal = new("Normal", 1.0);
    public static readonly DebrisLevel Heavy = new("Heavy", 2.2);
    public static readonly DebrisLevel[] All = { Light, Normal, Heavy };
}

/// <summary>How many rebar pits are dug into the floor.</summary>
public sealed record PitLevel(string Name, int Count)
{
    public static readonly PitLevel None = new("None", 0);
    public static readonly PitLevel Few = new("Few", 1);
    public static readonly PitLevel Many = new("Many", 3);
    public static readonly PitLevel[] All = { None, Few, Many };
}

/// <summary>How many traps and bad places the bunker has (tripwires, roots, radiation, oil, gas, anomalies...).</summary>
public sealed record HazardLevel(string Name, int Count)
{
    public static readonly HazardLevel None = new("None", 0);
    public static readonly HazardLevel Few = new("Few", 5);
    public static readonly HazardLevel Many = new("Many", 11);
    public static readonly HazardLevel Cursed = new("Cursed", 20);
    public static readonly HazardLevel[] All = { None, Few, Many, Cursed };
}

/// <summary>Which unit goes in: the hopper (its own body and firmware) or any unit built on an undercarriage.</summary>
/// <param name="Code">Its designation on the terminal.</param>
/// <param name="Design">Null: the hopper.</param>
/// <param name="Note">One line for the menu: what it is good and bad at.</param>
public sealed record UnitKind(string Name, string Code, WalkerParams? Design, int Relays, bool Lidar, string Note)
{
    /// <summary>Built in the editor: goes in with what is on it, no kit.</summary>
    public bool AsBuilt { get; init; }
    /// <summary>In the depot [scrap].</summary>
    public int Price { get; init; }
    /// <summary>Small units it can take on its back.</summary>
    public int Berths => Design?.Chassis switch { HeavyParams => 2, StepperParams { Balancing: false } or RoverParams { Tracked: true } => 1, _ => 0 };
    /// <summary>Small enough to be carried.</summary>
    public bool Rides => Design is null || Design.Chassis is ScoutParams;
    /// <summary>Anything but the hopper: driven in its own frame, no hop drive.</summary>
    public bool Walker => Design is not null;

    public static readonly UnitKind Hopper = new("Hopper", "H-01", null, 4, false, "small, fast and loud; jumps over obstacles; carries a line laser. Big units can carry it") { Price = 110 };
    public static readonly UnitKind Quadruped = new("Walker", "Q-01", new WalkerParams(), 8, true, "four legs; steady, climbs steps and squeezes through small gaps; lidar and shotgun") { Price = 340 };
    public static readonly UnitKind Rover = new("Rover", "R-01", Mounted(RoverParams.Wheeled, 1.8, 0.07), 6, true, "four wheels; quick, quiet, runs for hours; stopped by anything higher than a few centimetres") { Price = 150 };
    public static readonly UnitKind Tracks = new("Tracks", "T-01", Mounted(RoverParams.TrackedUnit, 3.0, 0.07), 8, true, "rubber tracks; climbs rubble and is a steady base for weapons; slow and loud. Carries one small unit") { Price = 420 };
    public static readonly UnitKind Hexapod = new("Hexapod", "X-01", Mounted(StepperParams.Hexapod, 3.0, 0.07), 8, true, "six legs, three always on the ground; very stable, high payload; wide and slow. Carries one small unit") { Price = 380 };
    public static readonly UnitKind Biped = new("Biped", "B-01", Mounted(StepperParams.Biped, 1.6, 0.10) with { Shotgun = null }, 4, true, "two legs; tall and narrow, sees over obstacles; easily knocked over, cannot sidestep") { Price = 230 };
    public static readonly UnitKind Scout = new("Scout", "S-01", Mounted(ScoutParams.Whoop, 0.6, 0) with { Shotgun = null }, 1, false, "small drone; flies over obstacles and explores by itself; about ten minutes of flight, and everything hears it. Big units can carry it") { Price = 190 };
    public static readonly UnitKind Heavy = new("Heavy", "K-01", Mounted(HeavyParams.Standard, 10, 0.07), 10, true, "large four-legged unit; steps over rubble, survives mines, highest payload; loud, wide and expensive. Carries two small units") { Price = 640 };
    public static readonly UnitKind[] All = { Hopper, Quadruped, Rover, Tracks, Hexapod, Biped, Scout, Heavy };

    /// <summary>The standard sensor head on an undercarriage: dToF in the front face, lidar <paramref name="mast"/>
    /// over the middle of the body near the front.</summary>
    public static WalkerParams Mounted(ChassisParams c, double capacityAh, double mast)
    {
        double x = c.BodySize.X / 2, z = c.BodySize.Z / 2;
        return new WalkerParams
        {
            Drive = c, CapacityAh = capacityAh,
            Tof = new TofParams { Position = new Vec3(x, 0, Math.Min(0.02, 0.5 * z)) },
            Lidar = new LidarParams { Position = new Vec3(x - 0.03, 0, z + 0.03 + Math.Max(0, mast - 0.07)) },
            Shotgun = new ShotgunParams { Muzzle = new Vec3(x - 0.02, -0.055, z + 0.015) },
        };
    }
}

/// <summary>What a unit takes along. Items are listed by importance: a unit too weak for all of them takes the first ones
/// it can carry (<see cref="Fit"/>).</summary>
public sealed record Kit(string Name, IReadOnlyList<InstrumentKind> Instruments, string Note)
{
    /// <summary>In the depot, once and for all units [scrap].</summary>
    public int Price { get; init; }
    public int Decoys { get; init; }
    public int Mines { get; init; }
    public bool Flamer { get; init; }
    public bool Turret { get; init; }
    public bool Siren { get; init; }
    public bool Autoloader { get; init; }
    /// <summary>A manipulator; it goes on before anything else.</summary>
    public ArmParams? Arm { get; init; }
    public int Charges { get; init; }
    public FibreParams? Fibre { get; init; }
    public int Flashbangs { get; init; }
    public bool Launcher { get; init; }
    public bool Sounder { get; init; }
    public bool Utility { get; init; }

    public static readonly Kit Bare = new("Bare", Array.Empty<InstrumentKind>(), "nothing extra");
    public static readonly Kit Recon = new("Recon", new[] { InstrumentKind.Microphone, InstrumentKind.Sonar, InstrumentKind.Environment, InstrumentKind.Magnetometer, InstrumentKind.Geiger, InstrumentKind.Rangefinder }, "microphones, ultrasonic, rangefinder; gas, radiation and magnetic field sensors; a decoy") { Price = 50, Decoys = 1 };
    public static readonly Kit Watcher = new("Watcher", new[] { InstrumentKind.Thermal, InstrumentKind.Microphone, InstrumentKind.Radar, InstrumentKind.Sonar }, "thermal camera, microphones, radar, ultrasonic: finds creatures before they find you") { Price = 140, Decoys = 2 };
    public static readonly Kit Trapper = new("Trapper", new[] { InstrumentKind.Microphone, InstrumentKind.Sonar }, "decoys, directional mines and a siren: for holding a position") { Price = 210, Decoys = 3, Mines = 2, Siren = true };
    public static readonly Kit Assault = new("Assault", new[] { InstrumentKind.Radar, InstrumentKind.Thermal }, "five-shot shotgun, flamethrower and turret; heavy") { Price = 390, Autoloader = true, Flamer = true, Turret = true };
    public static readonly Kit Breacher = new("Breacher", new[] { InstrumentKind.Microphone }, "utility arm for doors and trip wires, and three breaching charges") { Price = 150, Arm = ArmParams.Utility, Charges = 3 };
    public static readonly Kit Salvager = new("Salvager", new[] { InstrumentKind.Microphone, InstrumentKind.Environment }, "long arm and a large basket for finds, and one breaching charge") { Price = 90, Arm = ArmParams.Salvage, Charges = 1 };
    public static readonly Kit Tether = new("Tether", new[] { InstrumentKind.Microphone, InstrumentKind.Thermal }, "optical fibre back to the entrance: a perfect link that also relays for the other units") { Price = 130, Fibre = new FibreParams(), Decoys = 1 };
    public static readonly Kit Pathfinder = new("Pathfinder", new[] { InstrumentKind.Microphone, InstrumentKind.Sonar }, "sounder that maps a whole room with one loud chirp, a repair pack and a flashbang") { Price = 160, Sounder = true, Utility = true, Flashbangs = 1 };
    public static readonly Kit Grenadier = new("Grenadier", new[] { InstrumentKind.Thermal }, "grenade launcher and three flashbangs; use them from a distance") { Price = 320, Launcher = true, Flashbangs = 3 };
    public static readonly Kit[] All = { Bare, Recon, Watcher, Trapper, Assault, Breacher, Salvager, Tether, Pathfinder, Grenadier };

    /// <summary>The unit with as much of this as it carries: instruments first, then the heavier things.</summary>
    public WalkerParams Fit(WalkerParams unit)
    {
        double left = unit.Chassis.Payload + 1e-9;
        bool Take(double kg)
        {
            if (kg > left) return false;
            left -= kg;
            return true;
        }
        ArmParams? arm = Arm is null ? null : Take(Arm.Mass) ? Arm : Take(ArmParams.Utility.Mass) ? ArmParams.Utility : null;
        FibreParams? fibre = Fibre is { } line && Take(line.Mass) ? line : null;
        SounderParams sounder = new();
        UtilityParams utility = new();
        LauncherParams launcher = new();
        SounderParams? ears = Sounder && Take(sounder.Mass) ? sounder : null;
        LauncherParams? tube = Launcher && Take(launcher.Mass) ? launcher : null;
        int flash = 0;
        for (int i = 0; i < Flashbangs; i++) if (Take(Loadout.FlashbangMass)) flash++;
        UtilityParams? pack = Utility && Take(utility.Mass) ? utility : null;
        var fitted = new List<InstrumentKind>();
        foreach (InstrumentKind k in Instruments) if (Take(InstrumentParams.Of(k).Mass)) fitted.Add(k);
        int decoys = 0, mines = 0, charges = 0;
        for (int i = 0; i < Charges; i++) if (Take(Loadout.ChargeMass)) charges++;
        for (int i = 0; i < Decoys; i++) if (Take(Loadout.DecoyMass)) decoys++;
        for (int i = 0; i < Mines; i++) if (Take(Loadout.MineMass)) mines++;
        SirenParams siren = new();
        FlamerParams flamer = new();
        TurretParams turret = new();
        ShotgunParams auto = ShotgunParams.Autoloader;
        var load = new Loadout
        {
            Instruments = fitted, Decoys = decoys, Mines = mines, Charges = charges, Arm = arm, Fibre = fibre, Sounder = ears, Launcher = tube, Flashbangs = flash, Utility = pack,
            Siren = Siren && Take(siren.Mass) ? siren : null,
            Flamer = Flamer && Take(flamer.Mass) ? flamer : null,
            Turret = Turret && Take(turret.Mass) ? turret : null,
        };
        ShotgunParams? gun = Autoloader && unit.Shotgun is { } own && Take(auto.Mass - own.Mass) ? auto : null;
        return unit.Carrying(load, gun);
    }
}

/// <summary>One of the team: which unit, what it takes along, how whole it is.</summary>
public sealed record Crew(UnitKind Unit, Kit Kit)
{
    public double Condition { get; init; } = 1;
}

/// <summary>Rooms per side of the bunker grid.</summary>
public sealed record BunkerSize(string Name, int Rooms)
{
    public static readonly BunkerSize Small = new("Small", 4);
    public static readonly BunkerSize Medium = new("Medium", 5);
    public static readonly BunkerSize Large = new("Large", 7);
    public static readonly BunkerSize[] All = { Small, Medium, Large };
}

/// <summary>Everything the Play menu chooses for one run. The three settings are independent of each other.
/// Passed explicitly from the menu to the game (no global state).</summary>
public sealed record PlaySetup(int Seed, Difficulty Difficulty, DebrisLevel Debris, BunkerSize Size)
{
    /// <summary>Rebar pits (an init property so older call sites keep working).</summary>
    public PitLevel Pits { get; init; } = PitLevel.Few;
    /// <summary>Traps and bad places.</summary>
    public HazardLevel Hazards { get; init; } = HazardLevel.Few;
    /// <summary>Furniture, rubble, pipework and litter (0 = the bare bunker of the reference).</summary>
    public double Dressing { get; init; } = 1;
    /// <summary>Doors across corridors and things to carry out.</summary>
    public int Doors { get; init; } = 5;
    public int Salvage { get; init; } = 8;
    /// <summary>Which creatures.</summary>
    public Fauna Fauna { get; init; } = Fauna.Mix;
    /// <summary>The other breeds on a floor: a spider first, then a swarm, then a husk; more of them the harder and the
    /// deeper it is. Calm has none on the top floor.</summary>
    public IReadOnlyList<Breed> Others(int floor)
    {
        var l = new List<Breed>();
        if (!Fauna.Mixed) return l;
        int hard = Math.Max(0, Array.IndexOf(Difficulty.All, Difficulty)), n = hard + floor;
        Breed[] order = { Breed.Spider, Breed.Swarm, Breed.Husk, Breed.Spider, Breed.Swarm, Breed.Husk };
        for (int i = 0; i < Math.Min(n, order.Length); i++) l.Add(order[i]);
        return l;
    }

    /// <summary>The unit sent in.</summary>
    public UnitKind Unit { get; init; } = UnitKind.Hopper;

    /// <summary>What it takes along (the hopper has no mounts for it).</summary>
    public Kit Kit { get; init; } = Kit.Recon;
    /// <summary>The unit with its kit on, as it is sent in (null: the hopper).</summary>
    public WalkerParams? Outfit => OutfitOf(new Crew(Unit, Kit));
    /// <summary>What the depot does to every unit (null: nothing).</summary>
    public Func<WalkerParams, WalkerParams>? Improve { get; init; }
    private WalkerParams Better(WalkerParams p) => Improve?.Invoke(p) ?? p;
    public int ExtraRelays { get; init; }
    /// <summary>Relays are fixed points for the map.</summary>
    public bool Marks { get; init; } = true;
    /// <summary>How whole each unit is when it goes in.</summary>
    public double Condition { get; init; } = 1;

    public static PlaySetup Default(int seed = 1) => new(seed, Difficulty.Normal, DebrisLevel.Normal, BunkerSize.Medium);

    /// <summary>Floors one under another; the target is on the last one.</summary>
    public int Floors { get; init; } = 1;
    /// <summary>The unit has to come back out with what it found (false: the target ends the run).</summary>
    public bool Return { get; init; }
    /// <summary>Units in one run, at most.</summary>
    public const int MaxTeam = 4;
    /// <summary>The other units on the same radio network, up to three.</summary>
    public IReadOnlyList<Crew> Mates { get; init; } = Array.Empty<Crew>();
    /// <summary>Everybody who goes in, the first one first.</summary>
    public IReadOnlyList<Crew> Team
    {
        get
        {
            var l = new List<Crew> { new(Unit, Kit) { Condition = Condition } };
            foreach (Crew c in Mates) if (l.Count < MaxTeam) l.Add(c);
            return l;
        }
    }
    /// <summary>The same run with these units.</summary>
    public PlaySetup With(IReadOnlyList<Crew> team)
    {
        var rest = new List<Crew>();
        for (int i = 1; i < team.Count; i++) rest.Add(team[i]);
        return this with { Unit = team[0].Unit, Kit = team[0].Kit, Condition = team[0].Condition, Mates = rest };
    }
    /// <summary>A unit with its kit on, as it is sent in (null: the hopper).</summary>
    public WalkerParams? OutfitOf(Crew c) => c.Unit.Design is { } d ? Better(c.Unit.AsBuilt ? d : c.Kit.Fit(d)) : null;
    /// <summary>Whether anybody's outfit is like that.</summary>
    public bool Anybody(Func<WalkerParams, bool> what)
    {
        foreach (Crew c in Team) if (OutfitOf(c) is { } o && what(o)) return true;
        return false;
    }

    public BunkerOptions Bunker => BunkerAt(0);

    /// <summary>A floor's own seed (the top one: the seed itself).</summary>
    public int SeedOf(int floor) => unchecked(Seed + 100003 * floor);
    /// <summary>Every second floor down has one creature more.</summary>
    public int ThingsAt(int floor) => Difficulty.Things + (floor + 1) / 2;
    /// <summary>Further down: more broken, more traps, better finds.</summary>
    public BunkerOptions BunkerAt(int floor) => new(Size.Rooms, Debris.Factor * (1 + 0.2 * floor), Pits.Count + (Pits.Count > 0 ? floor / 2 : 0), Hazards.Count + (Hazards.Count > 0 ? 3 * floor : 0))
    {
        Dressing = Dressing, Doors = Doors, Salvage = Salvage + (Salvage > 0 ? 2 * floor : 0), Floor = floor, Lift = floor < Floors - 1,
    };
}
