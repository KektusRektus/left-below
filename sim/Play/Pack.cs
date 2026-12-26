using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Play;

/// <summary>What a unit has on it already and how much more it carries: all a pack has to know about it.</summary>
/// <param name="Payload">[kg].</param>
/// <param name="Small">The hopper: nothing but small things can be strapped to it.</param>
public readonly record struct Rack(double Payload, bool Camera, bool Strobe, bool Laser, ShotgunParams? Gun, bool Small)
{
    public bool Lidar { get; init; }
    /// <summary>What an arm's basket on it holds [kg].</summary>
    public double Basket { get; init; } = new ArmParams().Basket;

    public static implicit operator Rack(WalkerParams p) => new(p.Chassis.Payload, p.HasCamera, p.Electronics.StrobeRange > 0, p.HasLaser, p.Shotgun, false) { Lidar = p.HasLidar };
    public static implicit operator Rack(HopperParams p) => new(p.Payload, p.HasCamera, p.StrobeRange > 0, p.HasLaser, null, true);
}

/// <summary>Something a unit can take along: a part of the workshop's catalogue, with what the depot asks for it.</summary>
/// <param name="Price">Once and for all units [scrap]; 0: everybody has it from the start.</param>
public sealed record PackItem(string Id, string Group)
{
    public CataloguePart Part { get; } = PartCatalogue.Find(Id) ?? throw new ArgumentException(Id);
    public string Name => Part.Name;
    public string Note => Part.Note;
    /// <summary>For a small key.</summary>
    public string Short => Id switch
    {
        PartCatalogue.Fibre => "Fibre 60 m", PartCatalogue.Cable => "Cable 60 m", PartCatalogue.Shotgun => "Gun, 1 shell", PartCatalogue.Autoloader => "Gun, 5 shells", PartCatalogue.Charge => "Charge",
        PartCatalogue.Mine => "Mine", PartCatalogue.Launcher => "Launcher", PartCatalogue.Flamer => "Flamer", "geiger" => "Geiger", PartCatalogue.Rig => "Dismantler", PartCatalogue.Saw => "Saw", "thermal" => "Thermal cam", _ => Name,
    };
    /// <summary>What one costs every time it goes in [scrap]: it stays down there (0: it is used again).</summary>
    public int PerRun => Id switch { PartCatalogue.Fibre => 25, PartCatalogue.Cable => 40, _ => 0 };
    /// <summary>How many of it one unit takes.</summary>
    public int Most => Part.Most;
    /// <summary>In the basket of the arm: it shares the room there with finds and is not part of the load.</summary>
    public SpareKind? Spare { get; } = SpareKind.Find(Id);
    private bool Gun => Id is PartCatalogue.Shotgun or PartCatalogue.Autoloader;
    /// <summary>There is one mount for an arm.</summary>
    public bool IsArm => Id is PartCatalogue.Arm or PartCatalogue.Rig or PartCatalogue.Saw;
    /// <summary>It has a basket.</summary>
    public bool Carries => Id is PartCatalogue.Arm or PartCatalogue.Rig;
    public bool Excludes(PackItem o) => (Gun && o.Gun || IsArm && o.IsArm) && o != this;

    /// <summary>What one adds to this unit [kg]; a gun goes in the place of the one it has.</summary>
    public double MassOn(Rack unit) => Spare is not null ? 0 : Part.Mass - (Gun ? unit.Gun?.Mass ?? 0 : 0);
    /// <summary>It would change something on this unit. The hopper has no mounts for anything but small instruments, and nobody
    /// else needs to carry relays: they have a rack for them.</summary>
    public bool Fits(Rack unit) => Id switch
    {
        PartCatalogue.Camera => !unit.Camera, PartCatalogue.Strobe => !unit.Strobe, PartCatalogue.Laser => !unit.Laser, PartCatalogue.Lidar => !unit.Lidar && !unit.Small && unit.Payload >= Part.Mass, PartCatalogue.Relay => unit.Small,
        PartCatalogue.Shotgun => unit.Gun is null && !unit.Small, PartCatalogue.Cable => !unit.Small && unit.Payload >= CableParams.LeastPayload,
        PartCatalogue.Rig or PartCatalogue.Saw => !unit.Small && unit.Payload >= ArmParams.Of(Id)!.LeastPayload, _ => !unit.Small || Part.Instrument is not null,
    };
    /// <summary>The unit comes with it: on until the pack leaves it out (<see cref="Pack.Out"/>). It weighs nothing extra.</summary>
    public bool Fitted(Rack unit) => Id switch
    {
        PartCatalogue.Camera => unit.Camera, PartCatalogue.Strobe => unit.Strobe, PartCatalogue.Laser => unit.Laser, PartCatalogue.Lidar => unit.Lidar,
        PartCatalogue.Shotgun => unit.Gun is { Shells: <= 1 }, _ => false,
    };
    /// <summary>It does nothing without this one.</summary>
    public string? Requires => Id == PartCatalogue.Laser ? PartCatalogue.Camera : Spare is not null ? PartCatalogue.Arm : null;

    public const string InBasket = "Basket";
    private static PackItem Instrument(InstrumentKind k) => new(k.ToString().ToLowerInvariant(), "Instruments");

    /// <summary>In the order they are listed, and taken when not all of them fit.</summary>
    public static readonly PackItem[] All =
    {
        new(PartCatalogue.Camera, "Instruments"), new(PartCatalogue.Laser, "Instruments"), new(PartCatalogue.Lidar, "Instruments"), Instrument(InstrumentKind.Microphone), Instrument(InstrumentKind.Sonar), Instrument(InstrumentKind.Environment), Instrument(InstrumentKind.Magnetometer),
        Instrument(InstrumentKind.Geiger), Instrument(InstrumentKind.Rangefinder), Instrument(InstrumentKind.Thermal), Instrument(InstrumentKind.Radar), Instrument(InstrumentKind.WallRadar),
        new(PartCatalogue.Relay, "Tools"), new(PartCatalogue.Strobe, "Tools"), new(PartCatalogue.Arm, "Tools"), new(PartCatalogue.Rig, "Tools"), new(PartCatalogue.Saw, "Tools"), new(PartCatalogue.Utility, "Tools"), new(PartCatalogue.Sounder, "Tools"), new(PartCatalogue.Fibre, "Tools"), new(PartCatalogue.Cable, "Tools"),
        new(PartCatalogue.Charge, "Tools"), new(PartCatalogue.Decoy, "Tools"), new(PartCatalogue.Siren, "Tools"),
        new(PartCatalogue.Shotgun, "Weapons"), new(PartCatalogue.Autoloader, "Weapons"), new(PartCatalogue.Flashbang, "Weapons"), new(PartCatalogue.Mine, "Weapons"),
        new(PartCatalogue.Launcher, "Weapons"), new(PartCatalogue.Flamer, "Weapons"), new(PartCatalogue.Turret, "Weapons"),
        new("pack_s", InBasket), new("pack_m", InBasket), new("pack_l", InBasket), new("spare_shells", InBasket), new("spare_belt", InBasket), new("spare_grenades", InBasket), new("spare_fuel", InBasket),
        new("spare_mine", InBasket), new("spare_charge", InBasket), new("spare_decoy", InBasket), new("spare_flashbang", InBasket),
    };

    public static PackItem? Find(string id) => Array.Find(All, i => i.Id == id);
}

/// <summary>What a unit takes along: any items, as long as it can carry them (<see cref="Robots.Locomotion.ChassisParams.Payload"/>).
/// Never changes; <see cref="With"/> makes another one.</summary>
public sealed record Pack
{
    /// <summary>Item id and how many.</summary>
    public SortedDictionary<string, int> Items { get; init; } = new(StringComparer.Ordinal);

    /// <summary>What the unit comes with and leaves at home (<see cref="PackItem.Fitted"/>).</summary>
    public SortedSet<string> Out { get; init; } = new(StringComparer.Ordinal);

    public static readonly Pack Empty = new();

    /// <summary>"arm", "charge:3"..., "-camera" for what stays at home; words it does not know are left out.</summary>
    public static Pack Of(params string[] items)
    {
        Pack p = Empty;
        foreach (string s in items)
        {
            if (s.Trim() is ['-', .. var off])
            {
                if (PackItem.Find(off.ToLowerInvariant()) is { } o) p = p with { Out = new(p.Out, StringComparer.Ordinal) { o.Id } };
                continue;
            }
            string[] w = s.Split(':');
            if (PackItem.Find(w[0].Trim().ToLowerInvariant()) is { } i) p = p.With(i, w.Length > 1 && int.TryParse(w[1], out int n) ? n : 1);
        }
        return p;
    }

    public int Count(string id) => Items.TryGetValue(id, out int n) ? n : 0;
    public int Count(PackItem i) => Count(i.Id);
    [JsonIgnore] public bool IsEmpty => Items.Count == 0 && Out.Count == 0;

    /// <summary>Whether this unit goes in with it, packed or its own. A gun of its own makes room for another one.</summary>
    public bool Wears(Rack unit, PackItem i)
    {
        if (!Meets(unit, i)) return false;
        if (!i.Fitted(unit)) return i.Fits(unit) && Count(i) > 0;
        if (Out.Contains(i.Id)) return false;
        foreach (PackItem o in PackItem.All) if (o.Excludes(i) && Count(o) > 0) return false;
        return true;
    }

    /// <summary>What it needs is there; for the basket any arm with one.</summary>
    public bool Meets(Rack unit, PackItem i) => i.Requires is not { } r || Wears(unit, PackItem.Find(r)!) || r == PartCatalogue.Arm && Wears(unit, PackItem.Find(PartCatalogue.Rig)!);

    /// <summary>The same with one more of it, or with the unit's own one back in its place.</summary>
    public Pack Add(Rack unit, PackItem i)
    {
        if (!i.Fitted(unit)) return With(i, Count(i) + 1);
        var stays = new SortedSet<string>(Out, StringComparer.Ordinal);
        stays.Remove(i.Id);
        Pack p = this with { Out = stays };
        foreach (PackItem o in PackItem.All) if (o.Excludes(i)) p = p.With(o, 0);
        return p;
    }

    /// <summary>The same with one less of it, or with the unit's own one left at home.</summary>
    public Pack Remove(Rack unit, PackItem i)
    {
        Pack p = With(i, Count(i) - 1);
        return i.Fitted(unit) ? p with { Out = new(Out, StringComparer.Ordinal) { i.Id } } : p;
    }

    /// <summary>Nothing on the unit that can be taken off.</summary>
    public static Pack Bare(Rack unit)
    {
        Pack p = Empty;
        foreach (PackItem i in PackItem.All) if (i.Fitted(unit)) p = p.Remove(unit, i);
        return p;
    }

    /// <summary>The same with <paramref name="count"/> of an item (0: none), within what one unit takes of it.</summary>
    public Pack With(PackItem i, int count)
    {
        var d = new SortedDictionary<string, int>(Items, StringComparer.Ordinal);
        count = Math.Clamp(count, 0, i.Most);
        if (count == 0)
        {
            d.Remove(i.Id);
            foreach (PackItem o in PackItem.All) if (o.Requires == i.Id && !i.IsArm) d.Remove(o.Id);
        }
        else
        {
            foreach (PackItem o in PackItem.All) if (i.Excludes(o)) d.Remove(o.Id);
            d[i.Id] = count;
        }
        if (i.IsArm && !d.ContainsKey(PartCatalogue.Arm) && !d.ContainsKey(PartCatalogue.Rig)) foreach (PackItem o in PackItem.All) if (o.Spare is not null) d.Remove(o.Id);
        return this with { Items = d };
    }

    /// <summary>What it adds to this unit [kg].</summary>
    public double MassOn(Rack unit)
    {
        double m = 0;
        foreach (PackItem i in PackItem.All) if (i.Fits(unit)) m += Count(i) * i.MassOn(unit);
        return m;
    }

    /// <summary>What it puts into the arm's basket [kg].</summary>
    public double InBasket()
    {
        double m = 0;
        foreach (PackItem i in PackItem.All) if (i.Spare is { } s) m += Count(i) * s.Mass;
        return m;
    }

    /// <summary>Whether this unit could carry one more of it.</summary>
    public bool CanAdd(Rack unit, PackItem i) => i.Fits(unit) && Count(i) < i.Most && Meets(unit, i)
        && With(i, Count(i) + 1).MassOn(unit) <= unit.Payload + 1e-9 && (i.Spare is not { } s || InBasket() + s.Mass <= BasketOn(unit) + 1e-9);

    /// <summary>What the basket of its arm holds [kg]: a bigger arm has a bigger one.</summary>
    public double BasketOn(Rack unit) => unit.Basket + (Count(PartCatalogue.Rig) > 0 ? ArmParams.Dismantling.Basket - new ArmParams().Basket : 0);

    /// <summary>As much of it as this unit carries, in the order of <see cref="PackItem.All"/>.</summary>
    public Pack For(Rack unit)
    {
        var stays = new SortedSet<string>(StringComparer.Ordinal);
        foreach (PackItem i in PackItem.All) if (i.Fitted(unit) && Out.Contains(i.Id)) stays.Add(i.Id);
        Pack p = Empty with { Out = stays };
        foreach (PackItem i in PackItem.All)
            for (int n = Count(i); n > 0 && p.CanAdd(unit, i); n--) p = p.With(i, p.Count(i) + 1);
        return p;
    }

    private List<InstrumentKind> Instruments()
    {
        var l = new List<InstrumentKind>();
        foreach (PackItem i in PackItem.All) if (i.Part.Instrument is { } k && Count(i) > 0) l.Add(k);
        return l;
    }

    /// <summary>What of it is a part of its own (camera, laser, lidar, strobe, relays) [kg].</summary>
    private double Loose(Rack unit)
    {
        double m = 0;
        foreach (string id in new[] { PartCatalogue.Camera, PartCatalogue.Laser, PartCatalogue.Lidar, PartCatalogue.Strobe, PartCatalogue.Relay })
            if (PackItem.Find(id) is { } i && i.Fits(unit)) m += Count(i) * i.Part.Mass;
        return m;
    }

    /// <summary>The hopper with it on.</summary>
    public HopperParams On(HopperParams unit)
    {
        Pack p = For(unit);
        bool Has(string id) => p.Wears(unit, PackItem.Find(id)!);
        var full = new HopperParams();
        bool camera = Has(PartCatalogue.Camera);
        return (unit with
        {
            RelaysPacked = p.Count(PartCatalogue.Relay), HasCamera = camera, HasLaser = Has(PartCatalogue.Laser), FpvOn = unit.FpvOn && camera,
            StrobeRange = !Has(PartCatalogue.Strobe) ? 0 : unit.StrobeRange > 0 ? unit.StrobeRange : full.StrobeRange, PowerCameraIdle = !camera ? 0 : unit.HasCamera ? unit.PowerCameraIdle : full.PowerCameraIdle,
        }).Carrying(new Loadout { Instruments = p.Instruments(), Extra = p.Loose(unit) });
    }

    /// <summary>The unit with it on (what is too much for it stays behind).</summary>
    public WalkerParams On(WalkerParams unit)
    {
        // (how much the basket holds depends on what the depot has done to its arms; the unit itself leaves out what is too much)
        Pack p = For((Rack)unit with { Basket = double.MaxValue });
        var spares = new List<string>();
        foreach (PackItem i in PackItem.All) if (i.Spare is not null) for (int n = p.Count(i); n > 0; n--) spares.Add(i.Id);
        bool Has(string id) => p.Count(id) > 0;
        bool Wears(string id) => p.Wears(unit, PackItem.Find(id)!);
        List<InstrumentKind> instruments = p.Instruments();
        var load = new Loadout
        {
            Instruments = instruments, Decoys = p.Count(PartCatalogue.Decoy), Mines = p.Count(PartCatalogue.Mine), Charges = p.Count(PartCatalogue.Charge), Flashbangs = p.Count(PartCatalogue.Flashbang),
            Arm = Has(PartCatalogue.Arm) ? new() : Has(PartCatalogue.Rig) ? ArmParams.Dismantling : Has(PartCatalogue.Saw) ? ArmParams.ConcreteSaw : null, Fibre = Has(PartCatalogue.Fibre) ? new() : null, Cable = Has(PartCatalogue.Cable) ? new() : null, Sounder = Has(PartCatalogue.Sounder) ? new() : null,
            Launcher = Has(PartCatalogue.Launcher) ? new() : null, Utility = Has(PartCatalogue.Utility) ? new() : null, Siren = Has(PartCatalogue.Siren) ? new() : null,
            Flamer = Has(PartCatalogue.Flamer) ? new() : null, Turret = Has(PartCatalogue.Turret) ? new() : null, Spares = spares,
        };
        ShotgunParams? gun = Has(PartCatalogue.Autoloader) ? ShotgunParams.Autoloader : Has(PartCatalogue.Shotgun) ? new ShotgunParams() : null;
        Vec3 s = unit.Chassis.BodySize;
        double strobe = !Wears(PartCatalogue.Strobe) ? 0 : unit.Electronics.StrobeRange > 0 ? unit.Electronics.StrobeRange : new HopperParams().StrobeRange;
        WalkerParams on = (unit with { HasCamera = Wears(PartCatalogue.Camera), HasLaser = Wears(PartCatalogue.Laser), HasLidar = Wears(PartCatalogue.Lidar), Electronics = unit.Electronics with { StrobeRange = strobe } }).Carrying(load with { Extra = p.Loose(unit) }, gun is null ? null : gun with { Muzzle = new Vec3(s.X / 2 - 0.02, -Math.Min(0.055, s.Y / 2), s.Z / 2 + 0.015) });
        if (load.Arm is not null) on = on.LidarBehind();
        return gun is null && p.Out.Contains(PartCatalogue.Shotgun) ? on with { Shotgun = null } : on;
    }

    public bool Equals(Pack? o) => o is not null && ToString() == o.ToString();
    public override int GetHashCode() => ToString().GetHashCode(StringComparison.Ordinal);
    /// <summary>As <see cref="Of"/> reads it, with commas.</summary>
    public override string ToString()
    {
        var l = new List<string>();
        foreach (var (id, n) in Items) l.Add(n == 1 ? id : $"{id}:{n}");
        foreach (string id in Out) l.Add("-" + id);
        return string.Join(",", l);
    }
}
