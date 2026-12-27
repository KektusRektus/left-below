using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Design;

/// <summary>A part that can be bolted on: what it weighs [kg], draws [W], how big it is [m] and what it is for.</summary>
/// <param name="Most">How many of it make sense on one unit.</param>
public sealed record CataloguePart(string Id, string Group, string Name, double Mass, double Power, Vec3 Size, string Note, int Most = 1)
{
    /// <summary>Battery: capacity as an equivalent single cell [Ah].</summary>
    public double CapacityAh { get; init; }
    public InstrumentKind? Instrument { get; init; }
}

public static class PartCatalogue
{
    public const string Head = "head", Lidar = "lidar", Shotgun = "shotgun", Autoloader = "autoloader", Relay = "relay", Decoy = "decoy", Mine = "mine",
        Siren = "siren", Flamer = "flamer", Turret = "turret",
        Charge = "charge", Arm = "arm", Rig = "rig", Saw = "saw", Fibre = "fibre", Cable = "cable", Flashbang = "flashbang", Camera = "camera", Launcher = "launcher", Sounder = "sounder", Utility = "utility",
        Strobe = "strobe", Laser = "laser";

    public static readonly IReadOnlyList<CataloguePart> All = Make();
    /// <summary>Two of them are all a hopper lifts.</summary>
    public const double RelayMass = 0.015;
    /// <summary>For the units of the depot that come without one; the workshop's sensor head has its own.</summary>
    private static readonly CataloguePart CameraPart = new(Camera, "Sensors", "Camera", 0.014, 0.15, new Vec3(0.012, 0.03, 0.02), "stills with a light, and boxes round what it recognises; the light can be seen"),
        LaserPart = new(Laser, "Sensors", "Line laser", 0.006, 0.1, new Vec3(0.01, 0.01, 0.02), "a line swept over a surface and read by the camera: hundreds of points on what stands in front"),
        StrobePart = new(Strobe, "Payload", "Strobe", 0.008, 0, new Vec3(0.02, 0.02, 0.012), "a flash that blinds what is within 4 m; 6 s to charge again; sets off gas");

    private static List<CataloguePart> Make()
    {
        var l = new List<CataloguePart>
        {
            new(Head, "Sensors", "Sensor head", 0.028, 1.3, new Vec3(0.022, 0.05, 0.03), "computer, radio, dToF, camera, LED and strobe; every unit needs one, facing forward"),
            new(Lidar, "Sensors", "Lidar", 0.18, 4.5, new Vec3(0.065, 0.065, 0.06), "maps 10 m all round; mount it high, with a clear view"),
        };
        foreach (InstrumentParams p in InstrumentParams.All)
            l.Add(new(p.Kind.ToString().ToLowerInvariant(), "Sensors", p.Name, p.Mass, p.Power, new Vec3(0.016, 0.03, 0.02), p.Note) { Instrument = p.Kind });
        l.Add(new("cell_300", "Power", "Cell 0.3 Ah", 0.008, 0, new Vec3(0.04, 0.012, 0.007), "for flying units", 6) { CapacityAh = 0.3 });
        l.Add(new("cell_600", "Power", "Cell 0.6 Ah", 0.015, 0, new Vec3(0.055, 0.02, 0.008), "a small lithium pouch", 6) { CapacityAh = 0.6 });
        l.Add(new("cell_1500", "Power", "Pack 1.5 Ah", 0.032, 0, new Vec3(0.06, 0.034, 0.010), "for small ground units", 6) { CapacityAh = 1.5 });
        l.Add(new("cell_3000", "Power", "Pack 3 Ah", 0.048, 0, new Vec3(0.065, 0.018, 0.018), "for medium ground units", 8) { CapacityAh = 3.0 });
        l.Add(new("cell_5000", "Power", "Pack 5 Ah", 0.070, 0, new Vec3(0.07, 0.021, 0.021), "for long runs", 8) { CapacityAh = 5.0 });
        l.Add(new(Relay, "Payload", "Relay", RelayMass, 0, new Vec3(0.03, 0.03, 0.027), "radio repeater, dropped on the way", 12));
        l.Add(new(Decoy, "Payload", "Decoy", Loadout.DecoyMass, 0, new Vec3(0.045, 0.045, 0.03), "chirps for a minute and draws creatures away", 6));
        l.Add(new(Mine, "Payload", "Directional mine", Loadout.MineMass, 0, new Vec3(0.038, 0.09, 0.073), "set down facing forward, live after 4 s", 4));
        l.Add(new(Siren, "Payload", "Siren", new SirenParams().Mass, 0, new Vec3(0.05, 0.05, 0.036), "keeps creatures away while it sounds; everything hears where the unit is"));
        l.Add(new(Charge, "Payload", "Breaching charge", Loadout.ChargeMass, 0, new Vec3(0.057, 0.07, 0.07), "explodes 8 s after it is set down; destroys doors and barricades", 4));
        l.Add(new(Arm, "Payload", "Arm", new ArmParams().Mass, 0.4, new Vec3(0.20, 0.055, 0.075), "opens doors, cuts trip wires, carries finds in a basket for 2.5 kg, puts fallen units upright and repairs them with a utility pack; mount it at the front"));
        l.Add(new(Rig, "Payload", "Dismantling arm", ArmParams.Dismantling.Mass, 0.6, new Vec3(0.27, 0.10, 0.14), "gripper, driver, grinder and cutters on one head: takes machines apart for what is in them; too coarse for a door wheel; mount it at the front"));
        l.Add(new(Saw, "Payload", "Concrete saw", ArmParams.ConcreteSaw.Mass, 1.0, new Vec3(0.34, 0.14, 0.20), "cuts a way through walls: a chain saw, shears for the bars and a hammer on one head; very loud, carries nothing; mount it at the front"));
        l.Add(new(Fibre, "Payload", "Fibre spool, 60 m", new FibreParams().Mass, 0, new Vec3(0.07, 0.05, 0.07), "unrolls behind the unit: a perfect link that also relays for the other units"));
        l.Add(new(Cable, "Payload", "Power cable", new CableParams().Mass, 0, new Vec3(0.14, 0.1, 0.14), "unrolls behind a heavy unit: it uses no battery, and units that fold beside it charge"));
        l.Add(new(Flashbang, "Payload", "Flashbang", Loadout.FlashbangMass, 0, new Vec3(0.035, 0.035, 0.07), "thrown ahead, goes off after 1.6 s; blinds creatures that see it", 6));
        l.Add(new(Sounder, "Payload", "Sounder", new SounderParams().Mass, 0.4, new Vec3(0.05, 0.05, 0.03), "one loud chirp maps the room around the unit; everything hears it"));
        l.Add(new(Utility, "Payload", "Utility pack", new UtilityParams().Mass, 0, new Vec3(0.08, 0.06, 0.05), "spare cell and patches: one repair and recharge, standing still"));
        l.Add(new(Launcher, "Weapons", "Grenade launcher", new LauncherParams().Mass, 0, new Vec3(0.16, 0.05, 0.06), "three grenades; they arm after 1.2 m of flight. Splinters go through everything alive, your own units too"));
        l.Add(new(Shotgun, "Weapons", "Shotgun, one shell", new ShotgunParams().Mass, 0, new Vec3(0.14, 0.022, 0.022), "aimed by turning the unit; strong recoil"));
        l.Add(new(Autoloader, "Weapons", "Shotgun, five shells", ShotgunParams.Autoloader.Mass, 0, new Vec3(0.18, 0.05, 0.045), "1.6 s between shots"));
        l.Add(new(Flamer, "Weapons", "Flamethrower", new FlamerParams().Mass, 0, new Vec3(0.12, 0.05, 0.05), "one burst of 2.5 s; explodes in gas"));
        l.Add(new(Turret, "Weapons", "Turret", new TurretParams().Mass, 0, new Vec3(0.099, 0.055, 0.076), "aims itself, 24 rounds"));
        return l;
    }

    /// <summary>What goes into an arm's basket. Nothing that is bolted on: the workshop does not have it.</summary>
    public static readonly IReadOnlyList<CataloguePart> Spares = MakeSpares();

    private static List<CataloguePart> MakeSpares()
    {
        var l = new List<CataloguePart>();
        foreach (SpareKind k in SpareKind.All) l.Add(new(k.Id, "Basket", k.Name, k.Mass, 0, k.Size, k.Note, k.Battery ? 6 : 4));
        return l;
    }

    public static CataloguePart? Find(string id)
    {
        if (id is "arm_utility" or "arm_salvage") id = Arm; // two kinds until 2026-12-24
        if (id == Camera) return CameraPart;
        if (id == Laser) return LaserPart;
        if (id == Strobe) return StrobePart;
        foreach (CataloguePart p in All) if (p.Id == id) return p;
        foreach (CataloguePart p in Spares) if (p.Id == id) return p;
        return null;
    }

    /// <summary>[kg/m³]; printed parts are mostly air inside.</summary>
    public static double Density(StructureMaterial m) => m switch
    {
        StructureMaterial.PrintedPlastic => 500, StructureMaterial.Carbon => 1550, StructureMaterial.Aluminium => 2700, StructureMaterial.Steel => 7850, _ => 45,
    };

    public static string NameOf(StructureMaterial m) => m switch
    {
        StructureMaterial.PrintedPlastic => "Printed plastic", StructureMaterial.Carbon => "Carbon plate", StructureMaterial.Aluminium => "Aluminium", StructureMaterial.Steel => "Steel", _ => "Foam",
    };
}
