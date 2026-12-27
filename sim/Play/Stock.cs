using System;
using System.Collections.Generic;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Play;

/// <summary>Something the depot buys by the piece and keeps on a shelf: a module, a round, a battery. The tech tree says what may be
/// bought, this what one costs.</summary>
/// <param name="Id">A module's (<see cref="PackItem.Id"/>), or what a weapon fires (the id of its box, <see cref="SpareKind.Id"/>), counted in single rounds.</param>
/// <param name="Price">Of one [scrap].</param>
/// <param name="First">So many come with its box of the tech tree.</param>
/// <param name="Lot">So many are bought at a time.</param>
public sealed record Supply(string Id, string Group, int Price, int First = 1, int Lot = 1)
{
    public const string Modules = "Modules", Consumables = "Used up below", Ammunition = "Ammunition", Batteries = "Batteries";
    /// <summary>It does not come back once it was used.</summary>
    public bool Spent => Group is Consumables or Ammunition;
    public string Name => Id switch { "spare_shells" => "Shell", "spare_belt" => "Turret round", "spare_grenades" => "Grenade", "spare_fuel" => "Flamer fuel", _ => PackItem.Find(Id)!.Name };
    /// <summary>What the depot gives for one it has [scrap].</summary>
    public double Back => 0.5 * Price;

    private static Supply Module(string id, int price) => new(id, Modules, price);

    /// <summary>In the order they stand on the shelves.</summary>
    public static readonly IReadOnlyList<Supply> All = new[]
    {
        Module(PartCatalogue.Camera, 25), Module(PartCatalogue.Laser, 20), Module(PartCatalogue.Lidar, 60), Module("microphone", 10), Module("sonar", 10), Module("environment", 15), Module("magnetometer", 10), Module("geiger", 20),
        Module("rangefinder", 20), Module("thermal", 35), Module("radar", 45), Module("wallradar", 40), Module(PartCatalogue.Sounder, 70), Module(PartCatalogue.Strobe, 15), Module(PartCatalogue.Siren, 25),
        Module(PartCatalogue.Arm, 55), Module(PartCatalogue.Rig, 120), Module(PartCatalogue.Saw, 280),
        Module(PartCatalogue.Shotgun, 35), Module(PartCatalogue.Autoloader, 70), Module(PartCatalogue.Launcher, 120), Module(PartCatalogue.Flamer, 60), Module(PartCatalogue.Turret, 110),
        new("pack_s", Batteries, 5), new("pack_m", Batteries, 20), new("pack_l", Batteries, 40),
        new("spare_shells", Ammunition, 3, 5, 5), new("spare_belt", Ammunition, 1, 24, 12), new("spare_grenades", Ammunition, 10, 3), new("spare_fuel", Ammunition, 15, 1),
        new(PartCatalogue.Fibre, Consumables, 25), new(PartCatalogue.Cable, Consumables, 40), new(PartCatalogue.Utility, Consumables, 25, 2), new(PartCatalogue.Charge, Consumables, 15, 2), new(PartCatalogue.Mine, Consumables, 20, 2),
        new(PartCatalogue.Decoy, Consumables, 6, 3), new(PartCatalogue.Flashbang, Consumables, 8, 3),
    };

    /// <summary>Null: nobody counts it (relays are issued with the radio).</summary>
    public static Supply? Find(string id) { foreach (Supply s in All) if (s.Id == id) return s; return null; }

    /// <summary>What a weapon fires, and how many rounds go into it (null: it fires nothing).</summary>
    public static (string Id, int Rounds)? FiredBy(string part) => part switch
    {
        PartCatalogue.Shotgun => ("spare_shells", new ShotgunParams().Shells), PartCatalogue.Autoloader => ("spare_shells", ShotgunParams.Autoloader.Shells), PartCatalogue.Turret => ("spare_belt", new TurretParams().Rounds),
        PartCatalogue.Launcher => ("spare_grenades", new LauncherParams().Rounds), PartCatalogue.Flamer => ("spare_fuel", 1), _ => null,
    };

    /// <summary>What one of these takes off the shelf (null: nothing that is counted). A box for the basket is as many rounds as are in it.</summary>
    public static (Supply What, int Count)? Of(PackItem i) => i.Spare is { Battery: false } s ? (Find(s.For is PartCatalogue.Mine or PartCatalogue.Charge or PartCatalogue.Decoy or PartCatalogue.Flashbang ? s.For : s.Id)!, (int)s.Full) : Find(i.Id) is { } own ? (own, 1) : null;

    /// <summary>The box of the tech tree one has to have to buy it.</summary>
    public bool Offered(Career c) => Id switch
    {
        "spare_shells" => c.Has(PartCatalogue.Shotgun) || c.Has(PartCatalogue.Autoloader), "spare_belt" => c.Has(PartCatalogue.Turret), "spare_grenades" => c.Has(PartCatalogue.Launcher), "spare_fuel" => c.Has(PartCatalogue.Flamer), _ => c.Has(Id),
    };
}

/// <summary>What is on the depot's shelves, by the piece. Never changes; <see cref="With"/> makes another one.</summary>
public sealed record Stock
{
    public SortedDictionary<string, int> Items { get; init; } = new(StringComparer.Ordinal);
    public static readonly Stock Empty = new();

    public int Count(string id) => Items.TryGetValue(id, out int n) ? n : 0;
    public int Count(Supply s) => Count(s.Id);
    /// <summary>The same with so many more of it (fewer: a negative number; never below none).</summary>
    public Stock With(string id, int more)
    {
        var d = new SortedDictionary<string, int>(Items, StringComparer.Ordinal);
        int n = Math.Max(0, Count(id) + more);
        if (n == 0) d.Remove(id); else d[id] = n;
        return new Stock { Items = d };
    }
    public Stock And(IReadOnlyDictionary<string, int> more, int sign = 1)
    {
        Stock s = this;
        foreach (var (id, n) in more) s = s.With(id, sign * n);
        return s;
    }

    /// <summary>What it would cost to buy all of it again [scrap].</summary>
    public double Worth { get { double v = 0; foreach (var (id, n) in Items) v += n * (Supply.Find(id)?.Price ?? 0); return v; } }

    /// <summary>What a unit takes off the shelves with this pack: its modules and what is used up, and in <paramref name="rounds"/> what its
    /// weapons are loaded with (it may go with less of that).</summary>
    public static SortedDictionary<string, int> Needs(UnitKind unit, Pack pack, out SortedDictionary<string, int> rounds)
    {
        var d = new SortedDictionary<string, int>(StringComparer.Ordinal);
        rounds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        if (unit.AsBuilt) return d; // (what a design has is a part of the unit)
        Pack p = pack.For(unit.RackOf(true) with { Basket = double.MaxValue });
        foreach (PackItem i in PackItem.All)
        {
            int n = p.Count(i);
            if (n == 0) continue;
            if (Supply.Of(i) is var (what, count)) d[what.Id] = d.GetValueOrDefault(what.Id) + n * count;
            if (Supply.FiredBy(i.Id) is var (id, load)) rounds[id] = rounds.GetValueOrDefault(id) + n * load;
        }
        return d;
    }

    /// <summary>As much of a pack as there is on the shelves (what a unit has by itself stays as it is).</summary>
    public Pack Of(UnitKind unit, Pack pack)
    {
        if (unit.AsBuilt) return pack;
        var left = new SortedDictionary<string, int>(Items, StringComparer.Ordinal);
        Pack p = pack;
        foreach (PackItem i in PackItem.All)
        {
            int n = pack.Count(i);
            if (n == 0 || Supply.Of(i) is not var (what, count)) continue;
            int have = Math.Min(n, left.GetValueOrDefault(what.Id) / count);
            left[what.Id] = left.GetValueOrDefault(what.Id) - have * count;
            if (have < n) p = p.With(i, Math.Min(have, p.Count(i)));
        }
        return p;
    }

    public bool Equals(Stock? o) => o is not null && ToString() == o.ToString();
    public override int GetHashCode() => ToString().GetHashCode(StringComparison.Ordinal);
    public override string ToString()
    {
        var l = new List<string>();
        foreach (var (id, n) in Items) l.Add($"{id}:{n}");
        return string.Join(",", l);
    }
}

public sealed partial class Expedition
{
    /// <summary>What is left on the depot's shelves, which the way in is supplied from (null: nobody counts, there is enough of everything).</summary>
    public Stock? Stock { get; private set; }

    /// <summary>Takes from the shelves as many of it as are wanted, or as there are.</summary>
    private int Take(string id, int wanted)
    {
        if (Stock is not { } s) return wanted;
        int n = Math.Min(wanted, s.Count(id));
        Stock = s.With(id, -n);
        return n;
    }

    /// <summary>What a unit goes in with is taken off the shelves; there may be less to fire than its weapons hold.</summary>
    private void Issue(TeamUnit u)
    {
        if (Stock is null || u.Kind.AsBuilt) return;
        SortedDictionary<string, int> needs = Stock.Needs(u.Kind, Setup.Team[u.Index].Pack, out _);
        // (what it sets down, throws, fires and has in its basket is loaded below)
        foreach (var (id, n) in needs) if (Supply.Find(id) is { Group: Supply.Modules } or { Id: PartCatalogue.Fibre or PartCatalogue.Cable or PartCatalogue.Utility }) Take(id, n);
        if (u.Robot is WalkerRobot w) { w.Unload(); w.Rearm(Take); }
    }

    /// <summary>What comes back to the shelves with the units that are out (null: nobody counts).</summary>
    public Stock? Returned()
    {
        if (Stock is not { } s) return null;
        foreach (TeamUnit u in _team) if (u.Out && !u.Kind.AsBuilt) s = s.And(On(u));
        return s;
    }

    /// <summary>What a unit has on it now, by the piece.</summary>
    public SortedDictionary<string, int> On(TeamUnit u)
    {
        var d = new SortedDictionary<string, int>(StringComparer.Ordinal);
        void Add(string id, int n) { if (n > 0) d[id] = d.GetValueOrDefault(id) + n; }
        Pack pack = Setup.Team[u.Index].Pack.For(u.Kind.RackOf(true) with { Basket = double.MaxValue });
        foreach (PackItem i in PackItem.All) if (i.Spare is null && Supply.Find(i.Id) is { Group: Supply.Modules }) Add(i.Id, pack.Count(i));
        if (u.Robot is not WalkerRobot w) return d;
        Add(PartCatalogue.Mine, w.MinesLeft);
        Add(PartCatalogue.Charge, w.ChargesLeft);
        Add(PartCatalogue.Decoy, w.DecoysLeft);
        Add(PartCatalogue.Flashbang, w.FlashbangsLeft);
        Add("spare_grenades", w.GrenadesLeft);
        Add("spare_shells", w.Gun?.Shells ?? 0);
        Add("spare_belt", w.Turret?.Rounds ?? 0);
        if (w.Params.Loadout.Flamer is not null && !w.FlamerSpent) Add("spare_fuel", 1);
        if (w.Params.Loadout.Utility is not null && !w.UtilitySpent) Add(PartCatalogue.Utility, 1);
        // (a spool that was never opened)
        if (w.Fibre is { Tied: false }) Add(PartCatalogue.Fibre, 1);
        if (w.Cable is { Tied: false }) Add(PartCatalogue.Cable, 1);
        foreach (Spare p in w.Spares) if (Supply.Of(PackItem.Find(p.Kind.Id)!) is var (what, _)) Add(what.Id, p.Kind.Battery ? 1 : (int)p.Left);
        return d;
    }
}
