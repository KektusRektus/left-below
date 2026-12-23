using System;
using System.Collections.Generic;
using System.Text.Json;
using Saltopto.Sim.Design;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Missions;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Robots;
using Saltopto.Sim.Robots.Payloads;
using Saltopto.Sim.Robots.Walkers;

namespace Saltopto.Sim.Play;

/// <summary>Work on offer: a bunker, how deep, and what the client pays when the target is done and somebody comes back.</summary>
public sealed record Contract(string Site, string Client, int Pay, PlaySetup Where)
{
    /// <summary>What the client pays for every square metre of plan, done or not.</summary>
    public const double PerSquareMetre = 0.5;
}

/// <summary>Something bought once that makes every unit better, in steps.</summary>
public sealed record Upgrade(string Id, string Name, int[] Prices, string Note)
{
    public static readonly Upgrade Cells = new("cells", "Better cells", new[] { 90, 180, 340 }, "+20 % charge");
    public static readonly Upgrade Plating = new("plating", "Plating", new[] { 120, 240, 420 }, "takes 25 % more damage");
    public static readonly Upgrade Basket = new("basket", "Bigger basket", new[] { 80, 160, 300 }, "+0.8 kg for finds");
    public static readonly Upgrade Hands = new("hands", "Faster arm", new[] { 100, 200 }, "a third less time at doors and finds");
    public static readonly Upgrade Spool = new("spool", "Longer fibre", new[] { 70, 150, 280 }, "+30 m on the spool");
    public static readonly Upgrade Relays = new("relays", "More relays", new[] { 60, 120, 220 }, "+2 on every unit");
    public static readonly Upgrade[] All = { Cells, Plating, Basket, Hands, Spool, Relays };
}

/// <summary>A unit in the depot: which kind, and how whole it is (1 = as new).</summary>
public sealed record Owned(string Unit, double Condition = 1);

/// <summary>What a run came to, line by line [scrap].</summary>
public sealed record Settlement(MissionResult Result, IReadOnlyList<(string What, double Scrap)> Lines, double Total);

/// <summary>
/// The operator's business between runs: scrap, units, kits, upgrades, contracts. A plain record that is written to a
/// file; every change makes a new one. The offers follow from the seed and the number of runs, so reloading does not
/// change them.
/// </summary>
public sealed record Career
{
    public int Seed { get; init; } = 1;
    public double Scrap { get; init; } = 120;
    public int Runs { get; init; }
    public int Completed { get; init; }
    public int Lost { get; init; }
    public int Deepest { get; init; }
    public double Earned { get; init; }
    public IReadOnlyList<Owned> Units { get; init; } = new[] { new Owned(UnitKind.Hopper.Name), new Owned(UnitKind.Rover.Name) };
    public IReadOnlyList<string> Kits { get; init; } = new[] { Kit.Bare.Name, Kit.Recon.Name };
    /// <summary>Upgrade id and the step reached.</summary>
    public SortedDictionary<string, int> Upgrades { get; init; } = new(StringComparer.Ordinal);

    public int StepOf(Upgrade u) => Upgrades.TryGetValue(u.Id, out int k) ? k : 0;
    public bool Has(Kit k) => Contains(Kits, k.Name);
    private static bool Contains(IReadOnlyList<string> l, string s) { foreach (string x in l) if (x == s) return true; return false; }

    // ---------------------------------------------------------------- prices

    public static int PriceOf(UnitKind u)
    {
        if (!u.AsBuilt || u.Design is not { } d) return u.Price;
        // out of the workshop: by weight and by what is bolted on
        Loadout l = d.Loadout;
        double parts = 25 * l.Instruments.Count + 15 * (l.Decoys + l.Mines) + 30 * l.Charges + (u.Lidar ? 70 : 0) + 4 * u.Relays + (d.Shotgun is null ? 0 : 30 * d.Shotgun.Shells)
            + (l.Arm is null ? 0 : 90) + (l.Flamer is null ? 0 : 120) + (l.Turret is null ? 0 : 180) + (l.Siren is null ? 0 : 60) + (l.Fibre is null ? 0 : 90) + 20 * l.Flashbangs + (l.Launcher is null ? 0 : 160) + (l.Sounder is null ? 0 : 70) + (l.Utility is null ? 0 : 50);
        return (int)(10 * Math.Round((60 + 70 * d.Chassis.BodyMass + parts) / 10));
    }

    /// <summary>What making it whole again costs.</summary>
    public static int RepairOf(Owned o, UnitKind u) => (int)Math.Ceiling((1 - o.Condition) * 0.6 * PriceOf(u));

    // ---------------------------------------------------------------- the shop (null: cannot be done)

    public Career? Buy(UnitKind u) => PriceOf(u) > Scrap ? null : this with { Scrap = Scrap - PriceOf(u), Units = Add(Units, new Owned(u.Name)) };

    public Career? Buy(Kit k) => Has(k) || k.Price > Scrap ? null : this with { Scrap = Scrap - k.Price, Kits = Add(Kits, k.Name) };

    public Career? Buy(Upgrade u)
    {
        int step = StepOf(u);
        if (step >= u.Prices.Length || u.Prices[step] > Scrap) return null;
        return this with { Scrap = Scrap - u.Prices[step], Upgrades = new SortedDictionary<string, int>(Upgrades, StringComparer.Ordinal) { [u.Id] = step + 1 } };
    }

    public Career? Repair(int index, UnitKind kind)
    {
        int cost = RepairOf(Units[index], kind);
        if (cost <= 0 || cost > Scrap) return null;
        var l = new List<Owned>(Units) { [index] = Units[index] with { Condition = 1 } };
        return this with { Scrap = Scrap - cost, Units = l };
    }

    private static List<T> Add<T>(IReadOnlyList<T> l, T x) => new(l) { x };

    // ---------------------------------------------------------------- work

    private static readonly string[] Names = { "Kestrel", "Orlik", "Vrba", "Anvil", "Marl", "Tarn", "Hollow", "Sorrel", "Drift", "Cinder", "Lantern", "Quarry", "Bramble", "Osier", "Flint", "Wren" };
    private static readonly string[] Clients = { "Land registry", "An insurer", "A museum", "A mining company", "Somebody's family", "The ministry", "A collector", "A client who gives no name" };

    /// <summary>Three offers: a short one, a middling one and a deep one, harder as the career goes on.</summary>
    public IReadOnlyList<Contract> Offers()
    {
        var rng = new Rng(unchecked(Seed * 6151 + Runs * 977 + 5));
        var l = new List<Contract>();
        int grown = Math.Min(4, Completed / 2);
        for (int tier = 0; tier < 3; tier++)
        {
            int floors = tier == 0 ? 1 : tier == 1 ? 2 : grown >= 3 ? 5 : 3;
            int hard = Math.Clamp((tier + grown) / 2 + (rng.NextDouble() < 0.3 ? 1 : 0), 0, Difficulty.All.Length - 1);
            int traps = Math.Clamp(1 + (tier + grown) / 3 + (rng.NextDouble() < 0.3 ? 1 : 0), 1, HazardLevel.All.Length - 1);
            BunkerSize size = BunkerSize.All[tier == 0 ? 0 : rng.NextDouble() < 0.75 ? 1 : 2];
            var where = new PlaySetup((int)(rng.NextDouble() * 100000), Difficulty.All[hard], DebrisLevel.All[(int)(rng.NextDouble() * 3)], size)
            {
                Floors = floors, Return = true, Salvage = 4 + 2 * tier, Hazards = HazardLevel.All[traps], Pits = PitLevel.All[(int)(rng.NextDouble() * 3)],
            };
            double pay = (70 + 75 * floors) * (1 + 0.25 * hard + 0.12 * (traps - 1)) * (size.Rooms / 5.0) * (0.9 + 0.2 * rng.NextDouble());
            string name = $"{Names[(int)(rng.NextDouble() * Names.Length)]} {(char)('A' + (int)(rng.NextDouble() * 6))}{1 + (int)(rng.NextDouble() * 9)}";
            l.Add(new Contract(name, Clients[(int)(rng.NextDouble() * Clients.Length)], (int)(5 * Math.Round(pay / 5)), where));
        }
        return l;
    }

    /// <summary>The run a contract makes with these units, with everything the depot has improved.</summary>
    public PlaySetup Go(Contract c, UnitKind unit, double condition, Kit kit, UnitKind? second = null, double secondCondition = 1, Kit? secondKit = null) =>
        c.Where with
        {
            Unit = unit, Kit = kit, Second = second, SecondKit = secondKit ?? Kit.Bare, Improve = Improve, ExtraRelays = 2 * StepOf(Upgrade.Relays),
            Condition = condition, SecondCondition = secondCondition,
        };

    /// <summary>A unit with the depot's upgrades on it.</summary>
    public WalkerParams Improve(WalkerParams p)
    {
        Loadout l = p.Loadout;
        if (l.Arm is { } arm)
            l = l with { Arm = arm with { Basket = arm.Basket + 0.8 * StepOf(Upgrade.Basket), Turn = arm.Turn * Math.Pow(0.67, StepOf(Upgrade.Hands)), Grab = arm.Grab * Math.Pow(0.67, StepOf(Upgrade.Hands)) } };
        if (l.Fibre is { } f) l = l with { Fibre = f with { Length = f.Length + 30 * StepOf(Upgrade.Spool) } };
        return p with { Loadout = l, CapacityAh = p.CapacityAh * (1 + 0.2 * StepOf(Upgrade.Cells)), Toughness = p.Toughness * (1 + 0.25 * StepOf(Upgrade.Plating)) };
    }

    /// <summary>After a run: pay, finds, losses. <paramref name="used"/>: where each of the team's units stood in <see cref="Units"/>.</summary>
    /// <param name="mapped">Floor area on the base station's maps, all floors together [m²].</param>
    public (Career Next, Settlement Bill) Settle(Contract c, Expedition run, IReadOnlyList<int> used, double mapped)
    {
        var lines = new List<(string, double)>();
        // whoever is still below when the operator walks away is gone
        bool back = false, all = true;
        var units = new List<Owned?>(Units);
        int lost = 0;
        for (int i = 0; i < run.Team.Count; i++)
        {
            TeamUnit u = run.Team[i];
            if (u.Out)
            {
                back = true;
                units[used[i]] = units[used[i]]! with { Condition = Math.Round(Math.Clamp(u.Robot.Integrity, 0.05, 1), 2) };
                continue;
            }
            all = false;
            units[used[i]] = null;
            lost++;
            lines.Add(($"{u.Kind.Name} lost", 0));
        }
        bool done = run.GoalMet && back;
        if (done) lines.Add(($"{c.Site}: target done", c.Pay));
        else if (run.GoalMet) lines.Add(($"{c.Site}: target done, nobody came back: half pay", c.Pay / 2));
        double plan = Math.Round(mapped * Contract.PerSquareMetre);
        if (plan > 0) lines.Add(($"{mapped:F0} m² of plan", plan));
        if (run.Hauled.Count > 0) lines.Add(($"{run.Hauled.Count} finds sold", run.HauledValue));
        if (done && all && run.Floors > 1) lines.Add(("Everybody home", Math.Round(0.1 * c.Pay)));
        double sum = 0;
        foreach (var (_, s) in lines) sum += s;
        units.RemoveAll(u => u is null);
        // the depot never stands empty
        if (units.Count == 0)
        {
            units.Add(new Owned(UnitKind.Rover.Name, 0.7));
            lines.Add(("The depot lends an old rover", 0));
        }
        Career next = this with
        {
            Scrap = Scrap + sum, Earned = Earned + sum, Runs = Runs + 1, Completed = Completed + (done ? 1 : 0), Lost = Lost + lost,
            Deepest = Math.Max(Deepest, run.Deepest + 1), Units = units!,
        };
        return (next, new Settlement(done ? MissionResult.Complete : MissionResult.Failed, lines, sum));
    }

    // ---------------------------------------------------------------- file

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public string Write() => JsonSerializer.Serialize(this, Options);

    /// <summary>Null when the text is not a career.</summary>
    public static Career? Read(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<Career>(json, Options) is { Units: { Count: > 0 }, Kits: not null, Upgrades: not null } c && c.Scrap >= 0 ? c : null;
        }
        catch (JsonException) { return null; }
        catch (NotSupportedException) { return null; }
    }
}
