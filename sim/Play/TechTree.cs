using System;
using System.Collections.Generic;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Play;

public enum TechKind { Unit, Item, Upgrade, Tuning, Slot, Firmware }

/// <summary>One box of the tree: something the depot can have once what it needs is there and it is paid for.</summary>
/// <param name="Of">The unit's name, the item's, upgrade's or tuning's id, what a firmware works on ("" for a place in the team).</param>
/// <param name="Step">Upgrades and tunings: which step (from 1); a place in the team: which one.</param>
/// <param name="Column">Where it is drawn in its branch.</param>
/// <param name="Needs">Other boxes, all of them.</param>
/// <param name="Plans">Nobody sells it: its drawings are in an archive cabinet in one of the further bunkers.</param>
public sealed record Tech(string Id, TechKind Kind, string Of, int Step, string Branch, int Column, int Row, int Price, IReadOnlyList<string> Needs, bool Plans = false)
{
    public string Name => Kind switch
    {
        TechKind.Unit => Of,
        TechKind.Item => PackItem.Find(Of)!.Name,
        TechKind.Upgrade => Array.Find(Upgrade.All, u => u.Id == Of) is { Prices.Length: 1 } one ? one.Name : $"{Array.Find(Upgrade.All, u => u.Id == Of)!.Name} {Step}",
        TechKind.Tuning => $"{Tuning.Find(Of)!.Name} {Step}",
        TechKind.Firmware => Firmware.Find(Of)!.Name is var n ? char.ToUpperInvariant(n[0]) + n[1..] : "",
        _ => $"Team of {Step}",
    };
    /// <summary>One line: what it adds.</summary>
    public string Note => Kind switch
    {
        TechKind.Unit => Array.Find(UnitKind.All, u => u.Name == Of)!.Note,
        TechKind.Item => PackItem.Find(Of)!.Note,
        TechKind.Upgrade => Array.Find(Upgrade.All, u => u.Id == Of)!.Note,
        TechKind.Tuning => $"{Tuning.Find(Of)!.Note}, fitted machine by machine",
        TechKind.Firmware => "The arm does it by itself",
        _ => $"{Step} units in one run",
    };
}

/// <summary>
/// What the depot can unlock, in what order and for how much. Data only: what somebody has is in their <see cref="Career"/>.
/// It starts with a hopper with nothing on it.
/// </summary>
public static class TechTree
{
    public const string Chassis = "Chassis", Sensors = "Sensors", Tools = "Tools", Defence = "Defence", Machines = "Machine tuning", Depot = "Depot", Arms = "Arm firmware";
    public static readonly string[] Branches = { Chassis, Sensors, Tools, Defence, Machines, Depot, Arms };
    /// <summary>What everybody has from the start. (Without relays there is no signal at any target, not even in the first
    /// bunker: they are the one thing besides the bare hopper.)</summary>
    public static readonly IReadOnlyList<string> Start = new[] { "hopper", PartCatalogue.Relay };

    public static readonly IReadOnlyList<Tech> All = Make();

    /// <summary>What has to be found first, the mildest first: the further a bunker, the better what lies there.</summary>
    public static readonly IReadOnlyList<string> Hidden = new[] { "flamer", "autoloader", "sounder", "cells-3", "launcher", "turret", "plating-3", "heavy" };

    public static Tech? Find(string id) { foreach (Tech t in All) if (t.Id == id) return t; return null; }
    public static Tech? Of(UnitKind u) { foreach (Tech t in All) if (t.Kind == TechKind.Unit && t.Of == u.Name) return t; return null; }
    public static Tech? Of(PackItem i) => Find(i.Spare is { For: not null } ? Upgrade.Ammo.Id + "-1" : i.Id);

    private static List<Tech> Make()
    {
        var l = new List<Tech>();
        void Unit(string id, string name, int column, int row, params string[] needs) => l.Add(new(id, TechKind.Unit, name, 0, Chassis, column, row, Array.Find(UnitKind.All, u => u.Name == name)!.Price, needs, id == "heavy"));
        void Item(string id, string branch, int column, int row, int price, params string[] needs) => l.Add(new(id, TechKind.Item, id, 0, branch, column, row, price, needs, id is PartCatalogue.Flamer or PartCatalogue.Autoloader or PartCatalogue.Sounder or PartCatalogue.Launcher or PartCatalogue.Turret));
        void Steps(TechKind kind, string id, string branch, int column, int row, int[] prices, bool lastHidden, params string[] needs)
        {
            for (int i = 0; i < prices.Length; i++)
                l.Add(new($"{id}-{i + 1}", kind, id, i + 1, branch, column + i, row, prices[i], i == 0 ? needs : new[] { $"{id}-{i}" }, lastHidden && i == prices.Length - 1));
        }

        Unit("hopper", UnitKind.Hopper.Name, 0, 1);
        Unit("rover", UnitKind.Rover.Name, 1, 0, "hopper");
        Unit("scout", UnitKind.Scout.Name, 1, 2, "hopper", "camera");
        Unit("tracks", UnitKind.Tracks.Name, 2, 0, "rover");
        Unit("walker", UnitKind.Quadruped.Name, 2, 1, "rover", "camera");
        Unit("biped", UnitKind.Biped.Name, 2, 2, "rover", "camera");
        Unit("heavy", UnitKind.Heavy.Name, 3, 0, "tracks", "walker");
        Unit("hexapod", UnitKind.Hexapod.Name, 3, 1, "walker");

        Item(PartCatalogue.Camera, Sensors, 0, 0, 50);
        Item(PartCatalogue.Laser, Sensors, 1, 0, 40, "camera");
        Item("thermal", Sensors, 2, 0, 70, "camera");
        Item(PartCatalogue.Lidar, Sensors, 2, 4, 90, "rover");
        Item("sonar", Sensors, 0, 1, 20);
        Item("rangefinder", Sensors, 1, 1, 40, "sonar");
        Item("wallradar", Sensors, 2, 1, 80, "rangefinder", "rover");
        Item("microphone", Sensors, 0, 2, 30);
        Item("radar", Sensors, 1, 2, 90, "microphone");
        Item(PartCatalogue.Sounder, Sensors, 2, 2, 140, "radar", "rover");
        Item("magnetometer", Sensors, 0, 3, 25);
        Item("environment", Sensors, 1, 3, 35, "magnetometer");
        Item("geiger", Sensors, 2, 3, 45, "environment");

        Item(PartCatalogue.Relay, Tools, 0, 0, 0);
        Steps(TechKind.Upgrade, Upgrade.Relays.Id, Tools, 1, 0, Upgrade.Relays.Prices, false, "relay", "rover");
        Item(PartCatalogue.Fibre, Tools, 0, 1, 120, "relay", "rover");
        Steps(TechKind.Upgrade, Upgrade.Spool.Id, Tools, 1, 1, Upgrade.Spool.Prices, false, "fibre");
        Item(PartCatalogue.Arm, Tools, 0, 2, 110, "rover");
        Steps(TechKind.Upgrade, Upgrade.Basket.Id, Tools, 1, 2, Upgrade.Basket.Prices, false, "arm");
        Item(PartCatalogue.Utility, Tools, 0, 3, 60, "arm");
        Steps(TechKind.Upgrade, Upgrade.Hands.Id, Tools, 1, 3, Upgrade.Hands.Prices, false, "arm");
        Item(PartCatalogue.Charge, Tools, 3, 3, 70, "arm");

        Item(PartCatalogue.Rig, Tools, 0, 6, 180, "arm", "tracks");
        Item(PartCatalogue.Saw, Tools, 1, 6, 420, "rig");

        Item(PartCatalogue.Cable, Tools, 0, 5, 200, "fibre", "tracks");
        Steps(TechKind.Upgrade, Upgrade.Reconnector.Id, Tools, 1, 5, Upgrade.Reconnector.Prices, false, "cable");

        Item("pack_s", Tools, 0, 4, 20, "arm");
        Item("pack_m", Tools, 1, 4, 60, "pack_s");
        Item("pack_l", Tools, 2, 4, 120, "pack_m");
        Steps(TechKind.Upgrade, Upgrade.Ammo.Id, Tools, 3, 4, Upgrade.Ammo.Prices, false, "arm", "shotgun");

        Item(PartCatalogue.Strobe, Defence, 0, 0, 40);
        Item(PartCatalogue.Decoy, Defence, 1, 0, 30, "strobe", "rover");
        Item(PartCatalogue.Siren, Defence, 2, 0, 60, "decoy");
        Item(PartCatalogue.Flashbang, Defence, 1, 1, 50, "strobe", "rover");
        Item(PartCatalogue.Launcher, Defence, 2, 1, 240, "flashbang", "shotgun");
        Item(PartCatalogue.Shotgun, Defence, 0, 2, 80, "rover");
        Item(PartCatalogue.Autoloader, Defence, 1, 2, 140, "shotgun");
        Item(PartCatalogue.Turret, Defence, 2, 2, 220, "autoloader");
        Item(PartCatalogue.Flamer, Defence, 1, 3, 130, "shotgun");
        Item(PartCatalogue.Mine, Defence, 2, 3, 110, "shotgun", "charge");

        int[] tuning = { 40, 90, 160 };
        for (int i = 0; i < Tuning.All.Length; i++) Steps(TechKind.Tuning, Tuning.All[i].Id, Machines, 0, i, tuning, Tuning.All[i] == Tuning.Cells || Tuning.All[i] == Tuning.Plating);

        Steps(TechKind.Upgrade, Upgrade.WallFeet.Id, Machines, 0, Tuning.All.Length, Upgrade.WallFeet.Prices, false, "hexapod");

        int[] slots = { 120, 260, 480 };
        for (int i = 0; i < slots.Length; i++) l.Add(new($"team-{i + 2}", TechKind.Slot, "", i + 2, Depot, i, 0, slots[i], new[] { i == 0 ? "rover" : $"team-{i + 1}" }));
        // (what the arm in question is, is said by the box itself: it is in another branch)
        for (int i = 0; i < Firmware.All.Count; i++) l.Add(new(Firmware.All[i].Id, TechKind.Firmware, Firmware.All[i].Kind, 0, Arms, i % 3, i / 3, Firmware.All[i].Price, new[] { Firmware.All[i].Needs }));
        return l;
    }

    /// <summary>Whose drawings lie in a bunker (null: none). Never in the first few: they are found by going further.</summary>
    public static Tech? ArchiveAt(int seed, int place)
    {
        int k = place - Career.FirstPlaces;
        if (k < 0 || k >= Hidden.Count) return null;
        // neighbours may have changed places: no two countries are quite alike
        var order = new List<string>(Hidden);
        var rng = new Rng(unchecked(seed * 4391 + 71));
        for (int i = 0; i + 1 < order.Count; i += 2) if (rng.NextDouble() < 0.5) (order[i], order[i + 1]) = (order[i + 1], order[i]);
        return Find(order[k]);
    }

    /// <summary>What a unit out of the workshop is made of that the depot has not unlocked.</summary>
    public static IReadOnlyList<Tech> Lacks(UnitKind u, Func<string, bool> has)
    {
        var l = new List<Tech>();
        void Need(string id) { if (Find(id) is { } t && !has(id) && !l.Contains(t)) l.Add(t); }
        if (!u.AsBuilt || u.Design is not { } d) { if (Of(u) is { } own) Need(own.Id); return l; }
        Need(d.Chassis switch { RoverParams { Tracked: true } => "tracks", RoverParams => "rover", ScoutParams => "scout", HeavyParams => "heavy", StepperParams { Balancing: true } => "biped", StepperParams => "hexapod", _ => "walker" });
        Loadout o = d.Loadout;
        foreach (InstrumentKind k in o.Instruments) Need(k.ToString().ToLowerInvariant());
        void If(bool on, string id) { if (on) Need(id); }
        If(o.Decoys > 0, PartCatalogue.Decoy); If(o.Mines > 0, PartCatalogue.Mine); If(o.Charges > 0, PartCatalogue.Charge); If(o.Flashbangs > 0, PartCatalogue.Flashbang);
        if (o.Arm is { } arm) Need(arm.Part); If(o.Fibre is not null, PartCatalogue.Fibre); If(o.Cable is not null, PartCatalogue.Cable); If(o.Sounder is not null, PartCatalogue.Sounder); If(o.Launcher is not null, PartCatalogue.Launcher);
        If(o.Utility is not null, PartCatalogue.Utility); If(o.Siren is not null, PartCatalogue.Siren); If(o.Flamer is not null, PartCatalogue.Flamer); If(o.Turret is not null, PartCatalogue.Turret);
        If(d.Shotgun is not null, d.Shotgun is { Shells: > 1 } ? PartCatalogue.Autoloader : PartCatalogue.Shotgun);
        If(u.Lidar, PartCatalogue.Lidar);
        // the sensor head has a camera and a strobe in it
        Need(PartCatalogue.Camera);
        Need(PartCatalogue.Strobe);
        return l;
    }
}
