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

/// <summary>Work on offer in one of the bunkers on the map, and what the client pays when it is done and somebody comes
/// back. On one's own account nobody pays for anything but finds and plans.</summary>
public sealed record Contract(Place Place, string Client, int Pay, PlaySetup Where)
{
    /// <summary>What every square metre pays that was not on the plan before; on a floor that is on no plan at all more.</summary>
    public const double PerSquareMetre = 0.5, PerUnknownMetre = 1.5;
    public string Site => Place.Name;
    public JobKind Kind => Where.Kind;
    /// <summary>What at least one of the team has to have (null: anything will do).</summary>
    public string? Needs => Kind switch { JobKind.Recover or JobKind.BlackBox => "ARM", JobKind.Evidence => "CAMERA", JobKind.Cabinet or JobKind.Survey => "LIDAR or LASER", JobKind.Clear => "WEAPON", _ => null };
    public bool Equipped(IReadOnlyList<Crew> team)
    {
        foreach (Crew c in team)
        {
            WalkerParams? p = Where.OutfitOf(c);
            if (Kind switch
            {
                JobKind.Recover or JobKind.BlackBox => p?.Loadout.Arm is not null,
                JobKind.Evidence => p is null || p.HasCamera,
                JobKind.Cabinet or JobKind.Survey => p is null || c.Unit.Lidar,
                JobKind.Clear => p is { Shotgun: not null } || p?.Loadout is { Turret: not null } or { Launcher: not null } or { Flamer: not null } or { Mines: > 0 } or { Charges: > 0 },
                _ => true,
            }) return true;
        }
        return false;
    }
}

/// <summary>Something bought once that makes every unit better, in steps.</summary>
public sealed record Upgrade(string Id, string Name, int[] Prices, string Note)
{
    public static readonly Upgrade Cells = new("cells", "Better cells", new[] { 90, 180, 340 }, "+20 % charge");
    public static readonly Upgrade Plating = new("plating", "Plating", new[] { 120, 240, 420 }, "+25 % hull");
    public static readonly Upgrade Basket = new("basket", "Bigger basket", new[] { 80, 160, 300 }, "+0.8 kg salvage");
    public static readonly Upgrade Hands = new("hands", "Faster arm", new[] { 100, 200 }, "-33 % arm time");
    public static readonly Upgrade Spool = new("spool", "Longer fibre", new[] { 70, 150, 280 }, "+30 m");
    public static readonly Upgrade Relays = new("relays", "More relays", new[] { 60, 120, 220 }, "+2 per unit");
    public static readonly Upgrade[] All = { Cells, Plating, Basket, Hands, Spool, Relays };
}

/// <summary>A unit in the depot: which kind, and how whole it is (1 = as new).</summary>
public sealed record Owned(string Unit, double Condition = 1)
{
    /// <summary>What it took along last time.</summary>
    public Pack? Pack { get; init; }
    /// <summary>What the operators call it.</summary>
    public string? Name { get; init; }
    public int Runs { get; init; }
    /// <summary>What happened to it, oldest first.</summary>
    public IReadOnlyList<string> Scars { get; init; } = Array.Empty<string>();
    /// <summary>Its name, or what it is.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string Called => Name ?? Unit;

    public bool Equals(Owned? o) => o is not null && Unit == o.Unit && Condition == o.Condition && Equals(Pack, o.Pack) && Name == o.Name && Runs == o.Runs && string.Join("|", Scars) == string.Join("|", o.Scars);
    public override int GetHashCode() => HashCode.Combine(Unit, Condition, Name, Runs);
}

/// <summary>What a run came to, line by line [scrap].</summary>
public sealed record Settlement(MissionResult Result, IReadOnlyList<(string What, double Scrap)> Lines, double Total);

/// <summary>
/// The operator's business between runs: scrap, units, equipment, upgrades, contracts. A plain record that is written to a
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
    /// <summary>Equipment bought (<see cref="PackItem.Id"/>): once, for every unit and as many as it carries.</summary>
    public IReadOnlyList<string> Items { get; init; } = Array.Empty<string>();
    /// <summary>Upgrade id and the step reached.</summary>
    public SortedDictionary<string, int> Upgrades { get; init; } = new(StringComparer.Ordinal);

    /// <summary>Bunkers on the map (<see cref="Place.Id"/>).</summary>
    public IReadOnlyList<int> Known { get; init; } = FirstKnown;
    private static readonly int[] FirstKnown = { 0, 1, 2 };
    /// <summary>What changed in those somebody has been to.</summary>
    public IReadOnlyList<PlaceState> Places { get; init; } = Array.Empty<PlaceState>();
    /// <summary>So many units have been given a name.</summary>
    public int Named { get; init; }

    public PlaceState StateOf(int place)
    {
        foreach (PlaceState p in Places) if (p.Id == place) return p;
        return new PlaceState(place);
    }
    public bool Knows(int place) { foreach (int k in Known) if (k == place) return true; return false; }

    private static readonly string[] UnitNames =
    {
        "Moss", "Pip", "Bolt", "Tansy", "Crumb", "Harrow", "Nettle", "Badger", "Tin", "Mole", "Ferret", "Dusty", "Clove", "Otter", "Rivet", "Pebble", "Bracken", "Shrew", "Smudge", "Thistle", "Magpie", "Wick", "Marrow", "Button",
    };

    /// <summary>Everybody in the depot has a name.</summary>
    public Career Christened()
    {
        int n = Named;
        var l = new List<Owned>(Units);
        for (int i = 0; i < l.Count; i++)
        {
            if (l[i].Name is not null) continue;
            int k = unchecked((int)((uint)(Seed * 7 + n) % UnitNames.Length)), round = n / UnitNames.Length;
            l[i] = l[i] with { Name = UnitNames[k] + (round > 0 ? $" {round + 1}" : "") };
            n++;
        }
        return n == Named ? this : this with { Units = l, Named = n };
    }

    public int StepOf(Upgrade u) => Upgrades.TryGetValue(u.Id, out int k) ? k : 0;
    public bool Has(PackItem i) => i.Price == 0 || Contains(Items, i.Id);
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

    public Career? Buy(UnitKind u) => PriceOf(u) > Scrap ? null : (this with { Scrap = Scrap - PriceOf(u), Units = Add(Units, new Owned(u.Name)) }).Christened();

    public Career? Buy(PackItem i) => Has(i) || i.Price > Scrap ? null : this with { Scrap = Scrap - i.Price, Items = Add(Items, i.Id) };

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

    private static readonly string[] Clients = { "Land Registry", "Meridian Insurance", "A museum", "Orlik Mining", "Somebody's family", "Ministry, Dept. 6", "A collector", "Client withheld" };
    /// <summary>So many bunkers have a client at once, at most.</summary>
    public const int Clientele = 4;

    /// <summary>One for every bunker on the map, in the order they became known. A few have a client; to the others one can
    /// go on one's own account. They stay the same until the next run.</summary>
    public IReadOnlyList<Contract> Offers()
    {
        IReadOnlyList<Place> all = Region.Of(Seed);
        var l = new List<Contract>();
        // somebody always wants something from the first three; of the rest whoever comes up
        var asked = new HashSet<int>();
        var draw = new Rng(unchecked(Seed * 6151 + Runs * 977 + 5));
        var left = new List<int>(Known);
        while (asked.Count < Clientele && left.Count > 0)
        {
            int k = (int)(draw.NextDouble() * left.Count);
            asked.Add(left[k]);
            left.RemoveAt(k);
        }
        foreach (int id in Known)
        {
            if (id < 0 || id >= all.Count) continue;
            Place p = all[id];
            PlaceState was = StateOf(id);
            var rng = new Rng(unchecked(Seed * 3571 + Runs * 1009 + 31 * id));
            PlaySetup where = p.Where with { Before = was, Job = 1 + Runs };
            if (!asked.Contains(id)) { l.Add(new Contract(p, "Nobody", 0, where with { Kind = JobKind.Own })); continue; }
            int hard = Array.IndexOf(Difficulty.All, where.Difficulty), traps = Array.IndexOf(HazardLevel.All, where.Hazards);
            double pay = (70 + 75 * p.Planned) * (1 + 0.25 * hard + 0.12 * (traps - 1)) * (where.Size.Rooms / 5.0) * (0.9 + 0.2 * rng.NextDouble());
            string client = Clients[(int)(rng.NextDouble() * Clients.Length)];
            // the first job is the plain one; without an arm nobody asks for what takes one
            var kinds = new List<JobKind> { JobKind.Cabinet, JobKind.Survey, JobKind.Power, JobKind.Evidence, JobKind.Clear };
            if (Contains(Items, PartCatalogue.Arm)) { kinds.Add(JobKind.Recover); kinds.Add(JobKind.BlackBox); }
            JobKind kind = Runs == 0 && id == 0 ? JobKind.Cabinet : kinds[(int)(rng.NextDouble() * kinds.Count)];
            // (what is nearly all on the plan needs no survey)
            if (kind == JobKind.Survey && was.On(p.Where.TargetFloor) is { Mapped: > 90 }) kind = JobKind.Power;
            pay *= kind switch { JobKind.Survey => 1.1, JobKind.Power => 1.2, JobKind.Evidence => 1.1, JobKind.Recover => 1.35, JobKind.BlackBox => 1.3, JobKind.Clear => 1.15 + 0.08 * where.ContactsAt(where.TargetFloor), _ => 1 };
            l.Add(new Contract(p, client, (int)(5 * Math.Round(pay / 5)), where with { Kind = kind }));
        }
        return l;
    }

    /// <summary>The run a contract makes with these units, with everything the depot has improved.</summary>
    public PlaySetup Go(Contract c, params Crew[] team) => c.Where.With(team) with { Improve = Improve, ExtraRelays = 2 * StepOf(Upgrade.Relays) };

    /// <summary>A unit with the depot's upgrades on it.</summary>
    public WalkerParams Improve(WalkerParams p)
    {
        Loadout l = p.Loadout;
        if (l.Arm is { } arm)
            l = l with { Arm = arm with { Basket = arm.Basket + 0.8 * StepOf(Upgrade.Basket), Turn = arm.Turn * Math.Pow(0.67, StepOf(Upgrade.Hands)), Grab = arm.Grab * Math.Pow(0.67, StepOf(Upgrade.Hands)) } };
        if (l.Fibre is { } f) l = l with { Fibre = f with { Length = f.Length + 30 * StepOf(Upgrade.Spool) } };
        return p with { Loadout = l, CapacityAh = p.CapacityAh * (1 + 0.2 * StepOf(Upgrade.Cells)), Toughness = p.Toughness * (1 + 0.25 * StepOf(Upgrade.Plating)) };
    }

    /// <summary>After a run: pay, finds, losses, what became known. <paramref name="used"/>: where each of the team's units
    /// stood in <see cref="Units"/>.</summary>
    /// <param name="mapped">Floor area on the base station's map of a floor, what was known before included [m²].</param>
    public (Career Next, Settlement Bill) Settle(Contract c, Expedition run, IReadOnlyList<int> used, Func<Site, double> mapped)
    {
        var lines = new List<(string, double)>();
        PlaceState was = StateOf(c.Place.Id);
        // whoever is still below when the operator walks away stays there
        bool back = false, all = true;
        var units = new List<Owned?>(Units);
        int lost = 0;
        for (int i = 0; i < run.Team.Count; i++)
        {
            TeamUnit u = run.Team[i];
            Owned o = units[used[i]]!;
            if (u.Out)
            {
                back = true;
                double whole = Math.Round(Math.Clamp(u.Robot.Integrity, 0.05, 1), 2);
                units[used[i]] = o with { Condition = whole, Runs = o.Runs + 1, Scars = o.Condition - whole >= 0.2 ? Add(o.Scars, $"{(o.Condition - whole) * 100:F0} %, left in {c.Site}") : o.Scars };
                continue;
            }
            all = false;
            units[used[i]] = null;
            lost++;
            lines.Add(($"{o.Called} lost, {c.Site} level {u.Site.Floor + 1}", 0));
        }
        foreach (TeamUnit w in run.Wrecks)
        {
            if (!w.Out || w.Was is not { Foreign: false } old) continue;
            units.Add(old.Unit with { Condition = 0.1, Scars = Add(old.Unit.Scars, $"recovered from {c.Site}") });
            lines.Add(($"{old.Unit.Called} recovered", 0));
        }
        bool done = run.GoalMet && back;
        if (done) lines.Add(($"{c.Site}: contract fulfilled", c.Pay));
        else if (run.GoalMet) lines.Add(($"{c.Site}: fulfilled, team lost. Half pay", c.Pay / 2));
        double plan = 0, unknown = 0;
        foreach (Site? s in run.Sites)
        {
            if (s is null) continue;
            double more = Math.Max(0, mapped(s) - (was.On(s.Floor)?.Mapped ?? 0));
            if (s.Floor > run.Setup.TargetFloor) unknown += more; else plan += more;
        }
        if (plan >= 1) lines.Add(($"{plan:F0} m² mapped", Math.Round(plan * Contract.PerSquareMetre)));
        if (unknown >= 1) lines.Add(($"{unknown:F0} m² uncharted", Math.Round(unknown * Contract.PerUnknownMetre)));
        if (run.Hauled.Count > 0) lines.Add(($"{run.Hauled.Count} salvage sold", run.HauledValue));
        if (done && all && run.Setup.TargetFloor > 0) lines.Add(("Full team returned", Math.Round(0.1 * c.Pay)));
        var known = new List<int>(Known);
        IReadOnlyList<Place> country = Region.Of(Seed);
        foreach (int _ in run.Read)
        {
            if (Region.Next(country, c.Place, known) is not { } next) { lines.Add(("Documents: no new sites", 0)); continue; }
            known.Add(next.Id);
            lines.Add(($"Site located: {next.Name}", 0));
        }
        double sum = 0;
        foreach (var (_, s) in lines) sum += s;
        var places = new List<PlaceState>();
        foreach (PlaceState p in Places) if (p.Id != was.Id) places.Add(p);
        places.Add(run.Keep(was, u => Units[used[u.Index]], mapped));
        units.RemoveAll(u => u is null);
        // the depot never stands empty
        if (units.Count == 0)
        {
            units.Add(new Owned(UnitKind.Rover.Name, 0.7));
            lines.Add(("Loan unit issued: rover. Condition: technically", 0));
        }
        bool well = done || (c.Kind == JobKind.Own && back);
        Career after = (this with
        {
            Scrap = Scrap + sum, Earned = Earned + sum, Runs = Runs + 1, Completed = Completed + (done ? 1 : 0), Lost = Lost + lost,
            Deepest = Math.Max(Deepest, run.Deepest + 1), Units = units!, Known = known, Places = places,
        }).Christened();
        return (after, new Settlement(well ? MissionResult.Complete : MissionResult.Failed, lines, sum));
    }

    // ---------------------------------------------------------------- file

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public string Write() => JsonSerializer.Serialize(this, Options);

    /// <summary>Null when the text is not a career.</summary>
    public static Career? Read(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<Career>(json, Options) is { Units: { Count: > 0 }, Items: not null, Upgrades: not null } c && c.Scrap >= 0 ? (c with { Items = WithOldKits(c.Items, json), Known = c.Known is { Count: > 0 } k ? k : FirstKnown, Places = c.Places ?? Array.Empty<PlaceState>() }).Christened() : null;
        }
        catch (JsonException) { return null; }
        catch (NotSupportedException) { return null; }
    }

    /// <summary>Until 2026-12-24 equipment was sold in kits: what was in them stays bought.</summary>
    private static readonly Dictionary<string, string[]> OldKits = new()
    {
        ["Watcher"] = new[] { "thermal", "radar" }, ["Trapper"] = new[] { PartCatalogue.Mine, PartCatalogue.Siren }, ["Assault"] = new[] { "radar", "thermal", PartCatalogue.Autoloader, PartCatalogue.Flamer, PartCatalogue.Turret },
        ["Breacher"] = new[] { PartCatalogue.Arm, PartCatalogue.Charge }, ["Salvager"] = new[] { PartCatalogue.Arm, PartCatalogue.Charge }, ["Tether"] = new[] { "thermal", PartCatalogue.Fibre },
        ["Pathfinder"] = new[] { PartCatalogue.Sounder, PartCatalogue.Utility, PartCatalogue.Flashbang }, ["Grenadier"] = new[] { "thermal", PartCatalogue.Launcher, PartCatalogue.Flashbang },
    };

    private static IReadOnlyList<string> WithOldKits(IReadOnlyList<string> items, string json)
    {
        using JsonDocument d = JsonDocument.Parse(json);
        if (!d.RootElement.TryGetProperty("kits", out JsonElement kits) || kits.ValueKind != JsonValueKind.Array) return items;
        var l = new List<string>(items);
        foreach (JsonElement k in kits.EnumerateArray())
            if (k.ValueKind == JsonValueKind.String && OldKits.TryGetValue(k.GetString()!, out string[]? had))
                foreach (string id in had) if (!l.Contains(id)) l.Add(id);
        return l;
    }
}
