using System;
using System.Collections.Generic;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Robots.Payloads;
using Saltopto.Sim.Robots.Walkers;

namespace Saltopto.Sim.Design;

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
        Charge = "charge", UtilityArm = "arm_utility", SalvageArm = "arm_salvage", Fibre = "fibre", Flashbang = "flashbang", Launcher = "launcher", Sounder = "sounder", Utility = "utility";

    public static readonly IReadOnlyList<CataloguePart> All = Make();

    private static List<CataloguePart> Make()
    {
        var l = new List<CataloguePart>
        {
            new(Head, "Sensors", "Sensor head", 0.028, 1.3, new Vec3(0.022, 0.05, 0.03), "ESP32, dToF, camera, LED and strobe; every unit needs one, looking forward"),
            new(Lidar, "Sensors", "Lidar", 0.18, 4.5, new Vec3(0.065, 0.065, 0.06), "10 m all round; wants a free view, so high up"),
        };
        foreach (InstrumentParams p in InstrumentParams.All)
            l.Add(new(p.Kind.ToString().ToLowerInvariant(), "Sensors", p.Name, p.Mass, p.Power, new Vec3(0.016, 0.03, 0.02), p.Note) { Instrument = p.Kind });
        l.Add(new("cell_300", "Power", "Cell 0.3 Ah", 0.008, 0, new Vec3(0.04, 0.012, 0.007), "for something that flies", 6) { CapacityAh = 0.3 });
        l.Add(new("cell_600", "Power", "Cell 0.6 Ah", 0.015, 0, new Vec3(0.055, 0.02, 0.008), "a small lithium pouch", 6) { CapacityAh = 0.6 });
        l.Add(new("cell_1500", "Power", "Pack 1.5 Ah", 0.032, 0, new Vec3(0.06, 0.034, 0.010), "an ordinary walk", 6) { CapacityAh = 1.5 });
        l.Add(new("cell_3000", "Power", "Pack 3 Ah", 0.048, 0, new Vec3(0.065, 0.018, 0.018), "one 18650 cell", 8) { CapacityAh = 3.0 });
        l.Add(new("cell_5000", "Power", "Pack 5 Ah", 0.070, 0, new Vec3(0.07, 0.021, 0.021), "one 21700 cell", 8) { CapacityAh = 5.0 });
        l.Add(new(Relay, "Payload", "Relay", 0.016, 0, new Vec3(0.03, 0.03, 0.02), "a radio repeater to drop", 12));
        l.Add(new(Decoy, "Payload", "Decoy", Loadout.DecoyMass, 0, new Vec3(0.045, 0.045, 0.03), "chirps for a minute and draws creatures away", 6));
        l.Add(new(Mine, "Payload", "Directional mine", Loadout.MineMass, 0, new Vec3(0.03, 0.09, 0.05), "set down facing forward, live after 4 s", 4));
        l.Add(new(Siren, "Payload", "Siren", new SirenParams().Mass, 0, new Vec3(0.05, 0.06, 0.05), "keeps creatures off while it howls; everything knows where you are"));
        l.Add(new(Charge, "Payload", "Breaching charge", Loadout.ChargeMass, 0, new Vec3(0.07, 0.07, 0.04), "goes off 8 s after it is set down; takes doors and barricades out", 4));
        l.Add(new(UtilityArm, "Payload", "Utility arm", ArmParams.Utility.Mass, 0.4, new Vec3(0.09, 0.05, 0.05), "opens doors, cuts trip wires, a pocket for small finds; at the front"));
        l.Add(new(SalvageArm, "Payload", "Salvage arm", ArmParams.Salvage.Mass, 0.4, new Vec3(0.12, 0.09, 0.07), "long reach and a basket for 2.5 kg; at the front"));
        l.Add(new(Fibre, "Payload", "Fibre spool, 60 m", new FibreParams().Mass, 0, new Vec3(0.07, 0.05, 0.07), "paid out behind the unit: a perfect link, and a base station for a second unit"));
        l.Add(new(Flashbang, "Payload", "Flashbang", Loadout.FlashbangMass, 0, new Vec3(0.035, 0.035, 0.07), "thrown ahead, 1.6 s; blinds what sees it", 6));
        l.Add(new(Sounder, "Payload", "Sounder", new SounderParams().Mass, 0.4, new Vec3(0.05, 0.05, 0.03), "one loud chirp maps the room round the unit, in the dark and in smoke; everything hears it"));
        l.Add(new(Utility, "Payload", "Utility pack", new UtilityParams().Mass, 0, new Vec3(0.08, 0.06, 0.05), "a spare cell and patches: one repair while the unit stands"));
        l.Add(new(Launcher, "Weapons", "Grenade launcher", new LauncherParams().Mass, 0, new Vec3(0.16, 0.05, 0.06), "three grenades; they arm after 2 m"));
        l.Add(new(Shotgun, "Weapons", "Shotgun, one shell", new ShotgunParams().Mass, 0, new Vec3(0.14, 0.022, 0.022), "aimed with the whole unit; kicks"));
        l.Add(new(Autoloader, "Weapons", "Shotgun, five shells", ShotgunParams.Autoloader.Mass, 0, new Vec3(0.18, 0.05, 0.045), "1.6 s between shots"));
        l.Add(new(Flamer, "Weapons", "Flamethrower", new FlamerParams().Mass, 0, new Vec3(0.12, 0.05, 0.05), "one burn of 2.5 s; not in gas"));
        l.Add(new(Turret, "Weapons", "Turret", new TurretParams().Mass, 0, new Vec3(0.10, 0.08, 0.09), "aims itself, 24 rounds"));
        return l;
    }

    public static CataloguePart? Find(string id)
    {
        foreach (CataloguePart p in All) if (p.Id == id) return p;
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
