using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Saltopto.Sim.Design;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Robots.Payloads;
using Saltopto.Sim.Robots.Walkers;

namespace Saltopto.Sim.Play;

/// <summary>Something a unit can take along: a part of the workshop's catalogue, with what the depot asks for it.</summary>
/// <param name="Price">Once and for all units [scrap]; 0: everybody has it from the start.</param>
public sealed record PackItem(string Id, string Group, int Price)
{
    public CataloguePart Part { get; } = PartCatalogue.Find(Id) ?? throw new ArgumentException(Id);
    public string Name => Part.Name;
    public string Note => Part.Note;
    /// <summary>For a small key.</summary>
    public string Short => Id switch
    {
        PartCatalogue.Fibre => "Fibre 60 m", PartCatalogue.Shotgun => "Gun, 1 shell", PartCatalogue.Autoloader => "Gun, 5 shells", PartCatalogue.Charge => "Charge",
        PartCatalogue.Mine => "Mine", PartCatalogue.Launcher => "Launcher", PartCatalogue.Flamer => "Flamer", "geiger" => "Geiger", "thermal" => "Thermal cam", _ => Name,
    };
    /// <summary>How many of it one unit takes.</summary>
    public int Most => Part.Most;
    private bool Gun => Id is PartCatalogue.Shotgun or PartCatalogue.Autoloader;
    public bool Excludes(PackItem o) => Gun && o.Gun && o != this;

    /// <summary>What one adds to this unit [kg]; a gun goes in the place of the one it has.</summary>
    public double MassOn(WalkerParams unit) => Part.Mass - (Gun ? unit.Shotgun?.Mass ?? 0 : 0);
    /// <summary>It would change something on this unit.</summary>
    public bool Fits(WalkerParams unit) => Id switch { PartCatalogue.Shotgun => unit.Shotgun is null, PartCatalogue.Camera => !unit.HasCamera, _ => true };

    private static PackItem Instrument(InstrumentKind k, int price) => new(k.ToString().ToLowerInvariant(), "Instruments", price);

    /// <summary>In the order they are listed, and taken when not all of them fit.</summary>
    public static readonly PackItem[] All =
    {
        new(PartCatalogue.Camera, "Instruments", 0), Instrument(InstrumentKind.Microphone, 0), Instrument(InstrumentKind.Sonar, 0), Instrument(InstrumentKind.Environment, 0), Instrument(InstrumentKind.Magnetometer, 0),
        Instrument(InstrumentKind.Geiger, 0), Instrument(InstrumentKind.Rangefinder, 0), Instrument(InstrumentKind.Thermal, 60), Instrument(InstrumentKind.Radar, 60),
        new(PartCatalogue.Arm, "Tools", 80), new(PartCatalogue.Utility, "Tools", 60), new(PartCatalogue.Sounder, "Tools", 70), new(PartCatalogue.Fibre, "Tools", 110),
        new(PartCatalogue.Charge, "Tools", 60), new(PartCatalogue.Decoy, "Tools", 0), new(PartCatalogue.Siren, "Tools", 60),
        new(PartCatalogue.Shotgun, "Weapons", 60), new(PartCatalogue.Autoloader, "Weapons", 120), new(PartCatalogue.Flashbang, "Weapons", 40), new(PartCatalogue.Mine, "Weapons", 90),
        new(PartCatalogue.Launcher, "Weapons", 220), new(PartCatalogue.Flamer, "Weapons", 110), new(PartCatalogue.Turret, "Weapons", 170),
    };

    public static PackItem? Find(string id) => Array.Find(All, i => i.Id == id);
}

/// <summary>What a unit takes along: any items, as long as it can carry them (<see cref="Robots.Locomotion.ChassisParams.Payload"/>).
/// Never changes; <see cref="With"/> makes another one.</summary>
public sealed record Pack
{
    /// <summary>Item id and how many.</summary>
    public SortedDictionary<string, int> Items { get; init; } = new(StringComparer.Ordinal);

    public static readonly Pack Empty = new();

    /// <summary>"arm", "charge:3"...; words it does not know are left out.</summary>
    public static Pack Of(params string[] items)
    {
        Pack p = Empty;
        foreach (string s in items)
        {
            string[] w = s.Split(':');
            if (PackItem.Find(w[0].Trim().ToLowerInvariant()) is { } i) p = p.With(i, w.Length > 1 && int.TryParse(w[1], out int n) ? n : 1);
        }
        return p;
    }

    public int Count(string id) => Items.TryGetValue(id, out int n) ? n : 0;
    public int Count(PackItem i) => Count(i.Id);
    [JsonIgnore] public bool IsEmpty => Items.Count == 0;

    /// <summary>The same with <paramref name="count"/> of an item (0: none), within what one unit takes of it.</summary>
    public Pack With(PackItem i, int count)
    {
        var d = new SortedDictionary<string, int>(Items, StringComparer.Ordinal);
        count = Math.Clamp(count, 0, i.Most);
        if (count == 0) d.Remove(i.Id);
        else
        {
            foreach (PackItem o in PackItem.All) if (i.Excludes(o)) d.Remove(o.Id);
            d[i.Id] = count;
        }
        return new Pack { Items = d };
    }

    /// <summary>What it adds to this unit [kg].</summary>
    public double MassOn(WalkerParams unit)
    {
        double m = 0;
        foreach (PackItem i in PackItem.All) if (i.Fits(unit)) m += Count(i) * i.MassOn(unit);
        return m;
    }

    /// <summary>Whether this unit could carry one more of it.</summary>
    public bool CanAdd(WalkerParams unit, PackItem i) => i.Fits(unit) && Count(i) < i.Most && With(i, Count(i) + 1).MassOn(unit) <= unit.Chassis.Payload + 1e-9;

    /// <summary>As much of it as this unit carries, in the order of <see cref="PackItem.All"/>.</summary>
    public Pack For(WalkerParams unit)
    {
        Pack p = Empty;
        foreach (PackItem i in PackItem.All)
            for (int n = Count(i); n > 0 && p.CanAdd(unit, i); n--) p = p.With(i, p.Count(i) + 1);
        return p;
    }

    /// <summary>The unit with it on (what is too much for it stays behind).</summary>
    public WalkerParams On(WalkerParams unit)
    {
        Pack p = For(unit);
        bool Has(string id) => p.Count(id) > 0;
        var instruments = new List<InstrumentKind>();
        foreach (PackItem i in PackItem.All) if (i.Part.Instrument is { } k && p.Count(i) > 0) instruments.Add(k);
        var load = new Loadout
        {
            Instruments = instruments, Decoys = p.Count(PartCatalogue.Decoy), Mines = p.Count(PartCatalogue.Mine), Charges = p.Count(PartCatalogue.Charge), Flashbangs = p.Count(PartCatalogue.Flashbang),
            Arm = Has(PartCatalogue.Arm) ? new() : null, Fibre = Has(PartCatalogue.Fibre) ? new() : null, Sounder = Has(PartCatalogue.Sounder) ? new() : null,
            Launcher = Has(PartCatalogue.Launcher) ? new() : null, Utility = Has(PartCatalogue.Utility) ? new() : null, Siren = Has(PartCatalogue.Siren) ? new() : null,
            Flamer = Has(PartCatalogue.Flamer) ? new() : null, Turret = Has(PartCatalogue.Turret) ? new() : null,
        };
        ShotgunParams? gun = Has(PartCatalogue.Autoloader) ? ShotgunParams.Autoloader : Has(PartCatalogue.Shotgun) ? new ShotgunParams() : null;
        Vec3 s = unit.Chassis.BodySize;
        return (unit with { HasCamera = unit.HasCamera || Has(PartCatalogue.Camera) }).Carrying(load with { Extra = Has(PartCatalogue.Camera) && !unit.HasCamera ? PartCatalogue.Find(PartCatalogue.Camera)!.Mass : 0 }, gun is null ? null : gun with { Muzzle = new Vec3(s.X / 2 - 0.02, -Math.Min(0.055, s.Y / 2), s.Z / 2 + 0.015) });
    }

    public bool Equals(Pack? o) => o is not null && ToString() == o.ToString();
    public override int GetHashCode() => ToString().GetHashCode(StringComparison.Ordinal);
    /// <summary>As <see cref="Of"/> reads it, with commas.</summary>
    public override string ToString()
    {
        var l = new List<string>();
        foreach (var (id, n) in Items) l.Add(n == 1 ? id : $"{id}:{n}");
        return string.Join(",", l);
    }
}
