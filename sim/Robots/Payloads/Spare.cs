using System;
using System.Collections.Generic;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Robots.Payloads;

public enum SpareUse { Battery, Shells, Belt, Grenades, Fuel, Decoy, Mine, Charge, Flashbang }

/// <summary>What an arm's basket can hold beside finds: a battery for a unit of one size, or something to load a weapon with.
/// Data only.</summary>
/// <param name="Full">A battery: 1 (all of its charge); the rest: how many pieces are in one.</param>
/// <param name="For">The part it is for (null: a battery).</param>
public sealed record SpareKind(string Id, string Name, SpareUse Use, double Full, double Mass, Vec3 Size, string Note, string? For = null)
{
    public static readonly SpareKind Small = new("pack_s", "Battery S", SpareUse.Battery, 1, 0.02, new(0.055, 0.03, 0.012), "full charge for a hopper or a scout"),
        Medium = new("pack_m", "Battery M", SpareUse.Battery, 1, 0.30, new(0.11, 0.06, 0.045), "full charge for a walker, a rover or a biped"),
        Large = new("pack_l", "Battery L", SpareUse.Battery, 1, 0.60, new(0.15, 0.08, 0.06), "full charge for tracks, a hexapod or a heavy unit");

    public static readonly SpareKind[] All =
    {
        Small, Medium, Large,
        new("spare_shells", "Shells", SpareUse.Shells, 5, 0.20, new(0.09, 0.06, 0.03), "five shells for a shotgun", PartCatalogue.Shotgun),
        new("spare_belt", "Turret belt", SpareUse.Belt, 24, 0.30, new(0.10, 0.07, 0.05), "24 rounds for a turret", PartCatalogue.Turret),
        new("spare_grenades", "Grenades", SpareUse.Grenades, 3, 0.30, new(0.12, 0.05, 0.05), "three grenades for a launcher", PartCatalogue.Launcher),
        new("spare_fuel", "Flamer tank", SpareUse.Fuel, 1, 0.35, new(0.12, 0.05, 0.05), "one more burst for a flamethrower", PartCatalogue.Flamer),
        new("spare_mine", "Spare mine", SpareUse.Mine, 1, Loadout.MineMass, new(0.09, 0.073, 0.038), "refills a unit that carries mines", PartCatalogue.Mine),
        new("spare_charge", "Spare charge", SpareUse.Charge, 1, Loadout.ChargeMass, new(0.07, 0.07, 0.057), "refills a unit that carries charges", PartCatalogue.Charge),
        new("spare_decoy", "Spare decoy", SpareUse.Decoy, 1, Loadout.DecoyMass, new(0.045, 0.045, 0.03), "refills a unit that carries decoys", PartCatalogue.Decoy),
        new("spare_flashbang", "Spare flashbang", SpareUse.Flashbang, 1, Loadout.FlashbangMass, new(0.07, 0.035, 0.035), "refills a unit that carries flashbangs", PartCatalogue.Flashbang),
    };

    public static SpareKind? Find(string id) => Array.Find(All, k => k.Id == id);
    public bool Battery => Use == SpareUse.Battery;

    /// <summary>The battery a unit takes: by how big its undercarriage is.</summary>
    public static SpareKind Of(IRobot r) => r is WalkerRobot { Params.Chassis: { } c } ? c.BodyMass < 0.3 ? Small : c.Payload >= 1 ? Large : Medium : Small;
}

/// <summary>One of them: how full it is (a battery 0..1, the rest in pieces).</summary>
public sealed class Spare
{
    public required SpareKind Kind { get; init; }
    public double Left { get; set; }

    public static Spare New(SpareKind k) => new() { Kind = k, Left = k.Full };

    /// <summary>How many of what it holds this unit could take now (a battery: how much more charge it would have).</summary>
    public double Missing(IRobot r)
    {
        if (Kind.Battery) return ReferenceEquals(SpareKind.Of(r), Kind) ? Left - r.Battery.Soc : 0;
        if (r is not WalkerRobot w) return 0;
        Loadout l = w.Params.Loadout;
        return Kind.Use switch
        {
            SpareUse.Shells => w.Gun is { } g ? g.Params.Shells - g.Shells : 0,
            SpareUse.Belt => w.Turret is { } t ? t.Params.Rounds - t.Rounds : 0,
            SpareUse.Grenades => (l.Launcher?.Rounds ?? 0) - w.GrenadesLeft,
            SpareUse.Fuel => l.Flamer is not null && w.FlamerSpent ? 1 : 0,
            SpareUse.Mine => l.Mines - w.MinesLeft,
            SpareUse.Charge => l.Charges - w.ChargesLeft,
            SpareUse.Decoy => l.Decoys - w.DecoysLeft,
            _ => l.Flashbangs - w.FlashbangsLeft,
        };
    }

    /// <summary>Into the unit: a battery changes places with the one it has, of the rest as much as goes in.</summary>
    internal void Into(IRobot r)
    {
        if (Kind.Battery)
        {
            double was = r.Battery.Soc;
            r.Battery.Set(Left);
            Left = was;
            return;
        }
        var w = (WalkerRobot)r;
        int n = (int)Math.Min(Left, Missing(r));
        if (n <= 0) return;
        switch (Kind.Use)
        {
            case SpareUse.Shells: w.Gun!.Shells += n; break;
            case SpareUse.Belt: w.Turret!.Rounds += n; break;
            case SpareUse.Grenades: w.GrenadesLeft += n; break;
            case SpareUse.Fuel: w.FlamerSpent = false; break;
            case SpareUse.Mine: w.MinesLeft += n; break;
            case SpareUse.Charge: w.ChargesLeft += n; break;
            case SpareUse.Decoy: w.DecoysLeft += n; break;
            default: w.FlashbangsLeft += n; break;
        }
        Left -= n;
    }
}
