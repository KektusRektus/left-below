using System;
using System.Collections.Generic;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Sensors;

namespace LeftBelow.Sim.Play;

/// <summary>Difficulty of a run: how many Things live in the bunker and how dangerous each one is.</summary>
public sealed record Difficulty(string Name, int Things, ThingParams Thing)
{
    public static readonly Difficulty Calm = new("Calm", 1, new ThingParams(Speed: 0.75, Cooldown: 1.6));
    public static readonly Difficulty Normal = new("Normal", 1, new ThingParams());
    public static readonly Difficulty Hard = new("Hard", 2, new ThingParams(Speed: 1.15, Cooldown: 0.7));
    public static readonly Difficulty Dread = new("Dread", 3, new ThingParams(Speed: 1.3, Cooldown: 0.5));
    /// <summary>Nothing lives there: the training ground.</summary>
    public static readonly Difficulty Empty = new("Empty", 0, new ThingParams());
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
/// <param name="Lidar">It has a place for the spinning lidar.</param>
/// <param name="Note">One line for the menu: what it is good and bad at.</param>
public sealed record UnitKind(string Name, string Code, WalkerParams? Design, int Relays, bool Lidar, string Note)
{
    /// <summary>Built in the editor: goes in with what is on it.</summary>
    public bool AsBuilt { get; init; }
    /// <summary>In the depot [scrap].</summary>
    public int Price { get; init; }
    /// <summary>Small units it can take on its back.</summary>
    public int Berths => Design?.Chassis switch { HeavyParams => 2, StepperParams { Balancing: false } or RoverParams { Tracked: true } => 1, _ => 0 };
    /// <summary>What such a unit took along when its lidar was still built in, with the lidar as a part of it.</summary>
    internal Pack? LidarKept(Pack? p) => Lidar && !AsBuilt && PackItem.Find(LeftBelow.Sim.Design.PartCatalogue.Lidar)! is var l && (p ?? Pack.Empty).CanAdd(RackOf(true), l) ? (p ?? Pack.Empty).With(l, 1) : p;
    /// <summary>Small enough to be carried.</summary>
    public bool Rides => Design is null || Design.Chassis is ScoutParams;
    /// <summary>Its undercarriage and its eyes (dToF, a camera if it is built around one): a lidar, a gun, a strobe and all else
    /// has to be put on it.</summary>
    public WalkerParams? BareDesign => Design is not { } d ? null : AsBuilt ? d : d with { Shotgun = null, HasLidar = false, Electronics = d.Electronics with { StrobeRange = 0 } };
    /// <summary>What it has on it before anything is packed.</summary>
    public Rack RackOf(bool bare) => Design is null ? bare ? HopperParams.Bare : new HopperParams() : bare ? BareDesign! : Design;
    /// <summary>Anything but the hopper: driven in its own frame, no hop drive.</summary>
    public bool Walker => Design is not null;

    public static readonly UnitKind Hopper = new("Hopper", "H-01", null, 4, false, "Jumps obstacles. Line laser, camera. Fast, loud. Dockable.") { Price = 60 };
    public static readonly UnitKind Quadruped = new("Walker", "Q-01", new WalkerParams { HasLidar = true, CapacityAh = 1.5 * new QuadrupedParams().CellsLeft }, 8, true, "Quadruped. Climbs steps, fits narrow gaps. Camera.") { Price = 300 };
    public static readonly UnitKind Rover = new("Rover", "R-01", Mounted(RoverParams.Wheeled, 1.8, 0.07) with { HasCamera = false }, 6, true, "4 wheels. Quick, quiet, long range. Max step 3 cm. No camera.") { Price = 110 };
    public static readonly UnitKind Tracks = new("Tracks", "T-01", Mounted(RoverParams.TrackedUnit, 3.0, 0.07) with { HasCamera = false }, 8, true, "Tracked. Crosses rubble, stable weapon platform. Slow, loud. 1 berth. No camera.") { Price = 380 };
    public static readonly UnitKind Hexapod = new("Hexapod", "X-01", Mounted(StepperParams.Hexapod, 3.0, 0.07) with { HasCamera = false }, 8, true, "6 legs. Very stable, high payload. Wide, slow. 1 berth. No camera.") { Price = 340 };
    public static readonly UnitKind Biped = new("Biped", "B-01", Mounted(StepperParams.Biped, 1.6, 0.10) with { Shotgun = null }, 4, true, "2 legs. Tall, narrow, high viewpoint. Easily toppled, no strafe. Camera.") { Price = 190 };
    public static readonly UnitKind Scout = new("Scout", "S-01", Mounted(ScoutParams.Whoop, 0.6, 0) with { Shotgun = null }, 1, false, "Drone. Autonomous exploration. 10 min endurance. Audible everywhere. Camera. Dockable.") { Price = 190 };
    public static readonly UnitKind Heavy = new("Heavy", "K-01", Mounted(HeavyParams.Standard, 10, 0.07) with { HasCamera = false }, 10, true, "Large quadruped. Survives one mine, highest payload. Loud, wide, expensive. 2 berths. No camera.") { Price = 600 };
    public static readonly UnitKind[] All = { Hopper, Quadruped, Rover, Tracks, Hexapod, Biped, Scout, Heavy };

    /// <summary>The standard sensor head on an undercarriage: dToF in the front face, lidar <paramref name="mast"/>
    /// over the middle of the body near the front.</summary>
    public static WalkerParams Mounted(ChassisParams c, double capacityAh, double mast)
    {
        double x = c.BodySize.X / 2, z = c.BodySize.Z / 2;
        return new WalkerParams
        {
            HasLidar = c is not ScoutParams, Drive = c, CapacityAh = capacityAh * c.CellsLeft,
            Tof = new TofParams { Position = new Vec3(x, 0, Math.Min(0.02, 0.5 * z)) },
            Lidar = new LidarParams { Position = new Vec3(x - 0.03, 0, z + 0.03 + Math.Max(0, mast - 0.07)) },
            Shotgun = new ShotgunParams { Muzzle = new Vec3(x - 0.02, -0.055, z + 0.015) },
        };
    }
}

/// <summary>One of the team: which unit, what it takes along, how whole it is.</summary>
public sealed record Crew(UnitKind Unit, Pack Pack)
{
    public double Condition { get; init; } = 1;
    public string? Name { get; init; }
    /// <summary>What was done to this very machine.</summary>
    public Tune Tune { get; init; } = Tune.None;
    /// <summary>It goes in on the back of this one: its place in the team, before its own (null: it goes by itself).</summary>
    public int? On { get; init; }
}

/// <summary>Who rides on whom before a run. A big unit's berths are places on top of those of the team, for small units only.
/// Whoever rides stands behind its carrier in the list, so the first of the team always goes by itself.</summary>
public static class Boarding
{
    public static int Aboard(IReadOnlyList<Crew> team, int carrier)
    {
        int n = 0;
        foreach (Crew c in team) if (c.On == carrier) n++;
        return n;
    }

    /// <summary>Another small unit on the back of the one at <paramref name="carrier"/> (the same team: no room).</summary>
    public static IReadOnlyList<Crew> Load(IReadOnlyList<Crew> team, int carrier, Crew small)
    {
        if (!small.Unit.Rides || team[carrier].On is not null || Aboard(team, carrier) >= team[carrier].Unit.Berths || team.Count >= PlaySetup.MaxTeam) return team;
        return new List<Crew>(team) { small with { On = carrier } };
    }

    /// <summary>The team without one. What rode on it goes by itself.</summary>
    public static IReadOnlyList<Crew> Without(IReadOnlyList<Crew> team, int at)
    {
        var l = new List<Crew>();
        for (int i = 0; i < team.Count; i++)
            if (i != at) l.Add(team[i] with { On = team[i].On == at ? null : team[i].On > at ? team[i].On - 1 : team[i].On });
        return l;
    }

    /// <summary>Whoever cannot ride where it is said to goes by itself.</summary>
    public static IReadOnlyList<Crew> Checked(IReadOnlyList<Crew> team)
    {
        var l = new List<Crew>();
        foreach (Crew c in team)
            l.Add(c.On is int on && !(on >= 0 && on < l.Count && c.Unit.Rides && l[on].On is null && Aboard(l, on) < l[on].Unit.Berths) ? c with { On = null } : c);
        return l;
    }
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
    /// <summary>What lives there sleeps until there is too much noise (false: it roams from the start).</summary>
    public bool Unrest { get; init; } = true;
    /// <summary>Now and then the data shows what cannot be there (<see cref="World.AddHaunt"/>).</summary>
    public bool Haunted { get; init; } = true;
    /// <summary>Now and then a piece of the ceiling comes down, or a length of duct (<see cref="World.AddFalls"/>).</summary>
    public bool Falls { get; init; } = true;
    /// <summary>Which creatures.</summary>
    public Fauna Fauna { get; init; } = Fauna.Mix;
    /// <summary>The other breeds on a floor: a rigger first, then ticks, a sentry, a loader; more of them the harder and the
    /// deeper it is. Calm has none on the top floor.</summary>
    public IReadOnlyList<Breed> Others(int floor)
    {
        var l = new List<Breed>();
        if (!Fauna.Mixed) return l;
        int hard = Math.Max(0, Array.IndexOf(Difficulty.All, Difficulty)), n = hard + floor;
        Breed[] order = { Breed.Rigger, Breed.Tick, Breed.Sentry, Breed.Loader, Breed.Sentry, Breed.Tick, Breed.Rigger, Breed.Loader };
        for (int i = 0; i < Math.Min(n, order.Length); i++) l.Add(order[i]);
        return l;
    }

    /// <summary>The unit sent in.</summary>
    public UnitKind Unit { get; init; } = UnitKind.Hopper;

    /// <summary>What it takes along (the hopper has no mounts for it).</summary>
    public Pack Pack { get; init; } = Pack.Empty;
    /// <summary>The unit with its pack on, as it is sent in (null: the hopper).</summary>
    public WalkerParams? Outfit => OutfitOf(new Crew(Unit, Pack));
    /// <summary>Units have nothing on them but what is packed (false, a quick run: they come as they are drawn).</summary>
    public bool Bare { get; init; }
    /// <summary>What the depot has done to its equipment (<see cref="Upgrade.Id"/> and the step): better on every unit.</summary>
    public SortedDictionary<string, int> Depot { get; init; } = new(StringComparer.Ordinal);
    /// <summary>What the operator has done by hand so far and what the arms have learnt of it (<see cref="Firmware.Kind"/>). Null: nobody
    /// counts, and every arm does everything by itself.</summary>
    public SortedDictionary<string, int>? Practice { get; init; }
    public IReadOnlyList<string> Taught { get; init; } = Array.Empty<string>();
    /// <summary>What is on the depot's shelves before the team takes its things (null: there is enough of everything).</summary>
    public Stock? Stock { get; init; }
    private int StepOf(Upgrade u) => Depot.TryGetValue(u.Id, out int n) ? n : 0;
    /// <summary>Another change to every unit, for tests and tools (a save does not keep it).</summary>
    public Func<WalkerParams, WalkerParams>? Improve { get; init; }

    /// <summary>What an arm's basket holds after so many steps [kg].</summary>
    public static double BasketWith(int steps) => new ArmParams().Basket + 0.8 * steps;

    private WalkerParams Better(WalkerParams p)
    {
        Loadout l = p.Loadout;
        double hands = Math.Pow(0.67, StepOf(Upgrade.Hands));
        if (l.Arm is { } arm && Depot.Count > 0) l = l with { Arm = arm with { Basket = arm.Basket <= 0 ? 0 : arm.Basket - new ArmParams().Basket + BasketWith(StepOf(Upgrade.Basket)), Turn = arm.Turn * hands, Grab = arm.Grab * hands } };
        if (l.Fibre is { } f && Depot.Count > 0) l = l with { Fibre = f with { Length = f.Length + 30 * StepOf(Upgrade.Spool) } };
        if (l.Cable is { } c && Depot.Count > 0) l = l with { Cable = c with { Length = c.Length + 30 * StepOf(Upgrade.Spool) } };
        // (a quick run has everything)
        if ((l.Fibre is not null || l.Cable is not null) && (!Bare || StepOf(Upgrade.Reconnector) > 0)) l = l with { Reconnector = true };
        if (!ReferenceEquals(l, p.Loadout)) p = p with { Loadout = l };
        // (what somebody built stays as it was built)
        if (p.Drive is Robots.Locomotion.StepperParams { MostRise: > 0 } legs && (!Bare && Array.IndexOf(UnitKind.All, Unit) >= 0 || StepOf(Upgrade.WallFeet) > 0)) p = p with { Drive = legs with { WallFeet = true } };
        return Improve?.Invoke(p) ?? p;
    }
    /// <summary>Relays are fixed points for the map.</summary>
    public bool Marks { get; init; } = true;
    /// <summary>A unit's radio here. A fort's walls are two shells of concrete, long dry: one of them takes away as much as the
    /// thin walls of the maze.</summary>
    public Radio.LinkParams RadioOf(Crew c)
    {
        // (a hopper of the depot has no rack: it takes the relays it was given)
        bool rack = !Bare || c.Unit.Design is not null;
        int packed = c.Unit.Design is null ? c.Pack.For(c.Unit.RackOf(Bare)).Count(LeftBelow.Sim.Design.PartCatalogue.Relay) : 0;
        // (the course is about them as well: whoever forgot them gets two, as many as it takes)
        if (Kind == Missions.JobKind.Training && !rack) packed = Math.Max(2, packed);
        return RadioOf(c.Unit) with { MaxRelays = (rack ? c.Unit.Relays + 2 * StepOf(Upgrade.Relays) : 0) + packed };
    }

    public Radio.LinkParams RadioOf(UnitKind u)
    {
        var p = new Radio.LinkParams { MaxRelays = u.Relays, Marks = Marks, CatchUp = 1.5 };
        if (DearData) p = p with { DataCost = 7, OverloadFor = 6 };
        if (Kind == Missions.JobKind.Lab) return p with { WallLossPerMetre = 12 }; // (every corner of it has a link)
        return Fort ? p with { WallLossPerMetre = 55 } : p;
    }
    /// <summary>What a floor takes of the signal that comes down the lift shaft [dB].</summary>
    public const double ShaftLossPerFloor = 15;
    public static double ShaftLoss(int floor) => ShaftLossPerFloor * floor;
    /// <summary>The radio is slow: what a unit sends is a choice, and too much of it brings its network down.</summary>
    public bool DearData { get; init; } = true;
    /// <summary>What a unit goes in with: settings that leave a third of the channel free.</summary>
    public Robots.ModuleSettings Thrifty(Robots.ModuleSettings m)
    {
        if (!DearData) return m;
        if (m.Lidar is { } l) m = m with { Lidar = l with { SendRate = 1000, PacketPeriod = 0.1 }, Tof = m.Tof is { } t ? t with { Rate = 5 } : null, Camera = m.Camera is { } c ? c with { Period = 2 } : null };
        return m;
    }
    public string? Name { get; init; }
    public Tune Tune { get; init; } = Tune.None;
    /// <summary>How whole each unit is when it goes in.</summary>
    public double Condition { get; init; } = 1;

    public static PlaySetup Default(int seed = 1) => new(seed, Difficulty.Normal, DebrisLevel.Normal, BunkerSize.Medium);

    /// <summary>Floors one under another; the target is on the last one.</summary>
    public int Floors { get; init; } = 1;
    /// <summary>The floor with the target (null: the last one). Floors under it are on no plan, and the lift goes there only when
    /// the target is done.</summary>
    public int? Target { get; init; }
    public int TargetFloor => Math.Min(Target ?? Floors - 1, Floors - 1);
    /// <summary>The floor of the job, and one had to go down to it. (Bunkers have a floor more than the job says, so their number tells
    /// nothing.)</summary>
    public bool DownAt(int floor) => TargetFloor > 0 && floor == TargetFloor;
    /// <summary>What earlier runs left behind there (null: a bunker for one run only).</summary>
    public PlaceState? Before { get; init; }
    /// <summary>Every kind of unit there is, with those of the workshop: what a wreck once was is looked up here.</summary>
    public IReadOnlyList<UnitKind> Kinds { get; init; } = UnitKind.All;
    public Missions.JobKind Kind { get; init; } = Missions.JobKind.Cabinet;
    /// <summary>How the garrison ended there: what lies about, who has what on, what is written on the walls.</summary>
    public Fate Fate { get; init; }
    /// <summary>The box of the tech tree whose drawings lie on the target floor (null: none).</summary>
    public string? Archive { get; init; }
    /// <summary>What was written down and lies in the bunker this time (<see cref="Note.Id"/>, see <see cref="Plot"/>).</summary>
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
    /// <summary>What a client who looks for a signal wants measured.</summary>
    public IReadOnlyList<HazardKind> Wanted { get; init; } = Array.Empty<HazardKind>();
    /// <summary>Changes from job to job in the same bunker: where the target is.</summary>
    public int Job { get; init; }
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
            var l = new List<Crew> { new(Unit, Pack) { Condition = Condition, Name = Name, Tune = Tune } };
            foreach (Crew c in Mates) if (l.Count < MaxTeam) l.Add(c);
            return Boarding.Checked(l);
        }
    }
    /// <summary>The same run with these units.</summary>
    public PlaySetup With(IReadOnlyList<Crew> team)
    {
        var rest = new List<Crew>();
        for (int i = 1; i < team.Count; i++) rest.Add(team[i]);
        return this with { Unit = team[0].Unit, Pack = team[0].Pack, Condition = team[0].Condition, Name = team[0].Name, Tune = team[0].Tune, Mates = rest };
    }
    /// <summary>A unit with its pack on, as it is sent in (null: the hopper).</summary>
    public WalkerParams? OutfitOf(Crew c) => (Bare ? c.Unit.BareDesign : c.Unit.Design) is { } d ? c.Tune.On(Better(c.Unit.AsBuilt ? d : c.Pack.On(d))) : null;
    /// <summary>The hopper as it is sent in (null: another unit).</summary>
    public HopperParams? HopperOf(Crew c) => c.Unit.Design is null ? c.Tune.On(c.Pack.On(Bare ? HopperParams.Bare : new HopperParams())) : null;
    /// <summary>The small instruments on it.</summary>
    public IReadOnlyList<InstrumentKind> InstrumentsOf(Crew c) => (OutfitOf(c)?.Loadout ?? HopperOf(c)!.Loadout).Instruments;
    public bool CameraOn(Crew c) => OutfitOf(c)?.HasCamera ?? HopperOf(c)!.HasCamera;
    /// <summary>It can sweep something with a laser or a lidar (false: it has its dToF only).</summary>
    public bool Sweeps(Crew c) => LidarOn(c) || LaserOn(c);
    public bool LidarOn(Crew c) => OutfitOf(c) is { HasLidar: true };
    public bool LaserOn(Crew c) => OutfitOf(c)?.HasLaser ?? HopperOf(c)!.HasLaser;
    /// <summary>Whether anybody's outfit is like that.</summary>
    public bool Anybody(Func<WalkerParams, bool> what)
    {
        foreach (Crew c in Team) if (OutfitOf(c) is { } o && what(o)) return true;
        return false;
    }

    public BunkerOptions Bunker => BunkerAt(0);
    /// <summary>There are machines to take apart, bricked-up doorways and doors without current.</summary>
    public bool Works { get; init; } = true;

    /// <summary>Laid out like a real fort (false: the reference's maze).</summary>
    public bool Fort { get; init; } = true;
    /// <summary>What a floor is mostly for: the way in and the machines on top, quarters under it, command below them, works
    /// at the bottom.</summary>
    public FortTheme ThemeOf(int floor) => Floors == 1 ? FortTheme.Whole : floor == 0 ? FortTheme.Entrance : Floors == 2 ? FortTheme.Command
        : floor == 1 ? FortTheme.Quarters : floor == 2 ? FortTheme.Command : FortTheme.Works;

    /// <summary>A floor's own seed (the top one: the seed itself).</summary>
    public int SeedOf(int floor) => unchecked(Seed + 100003 * floor);
    /// <summary>Every second floor down has one creature more.</summary>
    /// <summary>Hostiles on a floor, a swarm counted as one.</summary>
    public int ContactsAt(int floor) => ThingsAt(floor) + Others(floor).Count;
    public int ThingsAt(int floor) => Difficulty.Things + (floor + 1) / 2;
    private bool Working => Works && Dressing > 0 && Kind != Missions.JobKind.Training;
    /// <summary>Further down: more broken, more traps, better finds.</summary>
    public BunkerOptions BunkerAt(int floor) => new(Size.Rooms, Debris.Factor * (1 + 0.2 * floor), Pits.Count + (Pits.Count > 0 ? floor / 2 : 0), Hazards.Count + (Hazards.Count > 0 ? 3 * floor : 0))
    {
        Dressing = Dressing, Doors = Doors, Salvage = Salvage + (Salvage > 0 ? 2 * floor + (floor > TargetFloor ? 4 : 0) : 0), Floor = floor, Extra = Dressing, Machines = Working ? 3 + floor / 2 : 0, Walls = Working ? 1 + (floor > 0 ? 1 : 0) : 0, Circuits = Working && Doors > 0 ? 1 : 0, Dead = Kind == Missions.JobKind.Training ? 0 : Dressing, Paint = Fort, Fate = Fate, Vents = Dressing > 0 ? 3 + Size.Rooms : 0, Air = Hazards.Count == 0 ? 0 : 1 + (Hazards.Count + 3 * floor) / 4, Lift = floor < Floors - 1, Fort = Fort, Theme = ThemeOf(floor), Gate = Fort && floor == 0,
    };
}
