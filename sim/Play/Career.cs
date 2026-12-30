using System;
using System.Collections.Generic;
using System.Text.Json;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Play;

/// <summary>Work on offer in one of the bunkers on the map, and what the client pays when it is done and somebody comes
/// back. On one's own account nobody pays for anything but finds and plans.</summary>
public sealed record Contract(Place Place, string Client, int Pay, PlaySetup Where)
{
    /// <summary>What every square metre pays that was not on the plan before; on a floor that is on no plan at all more.</summary>
    public const double PerSquareMetre = 0.5, PerUnknownMetre = 1.5;
    public string Site => Place.Name;
    public JobKind Kind => Where.Kind;
    /// <summary>What at least one of the team has to have (null: anything will do).</summary>
    public string? Needs
    {
        get
        {
            if (Kind != JobKind.Signal) return Kind switch { JobKind.Recover or JobKind.BlackBox or JobKind.Power => "ARM", JobKind.Evidence => "CAMERA", JobKind.Survey => "LIDAR or LASER", JobKind.Clear => "WEAPON", _ => null };
            if (Where.Wanted.Count == 0) return null;
            var l = new List<string>();
            foreach (HazardKind h in Where.Wanted) l.Add(InstrumentParams.Of(ProbeOf(h)).Name.ToUpperInvariant());
            return string.Join(" and ", l);
        }
    }

    /// <summary>The instrument that measures a kind of hazard.</summary>
    public static InstrumentKind ProbeOf(HazardKind h) => h switch { HazardKind.Radiation => InstrumentKind.Geiger, HazardKind.Gas => InstrumentKind.Environment, _ => InstrumentKind.Magnetometer };

    public bool Equipped(IReadOnlyList<Crew> team)
    {
        bool Anybody(Func<Crew, bool> what) { foreach (Crew c in team) if (what(c)) return true; return false; }
        if (Kind == JobKind.Signal)
        {
            foreach (HazardKind h in Where.Wanted) if (!Anybody(c => Has(Where.InstrumentsOf(c), ProbeOf(h)))) return false;
            return true;
        }
        return Kind switch
        {
            JobKind.Recover or JobKind.BlackBox or JobKind.Power => Anybody(c => Where.OutfitOf(c)?.Loadout.Arm is { Basket: > 0 }),
            JobKind.Evidence => Anybody(Where.CameraOn),
            JobKind.Survey => Anybody(Where.Sweeps),
            JobKind.Clear => Anybody(c => Where.OutfitOf(c) is { } p && (p.Shotgun is not null || p.Loadout is { Turret: not null } or { Launcher: not null } or { Flamer: not null } or { Mines: > 0 } or { Charges: > 0 })),
            _ => true,
        };
    }

    private static bool Has(IReadOnlyList<InstrumentKind> l, InstrumentKind k) { foreach (InstrumentKind i in l) if (i == k) return true; return false; }
}

/// <summary>Better equipment, in steps: every unit that carries it has it. What is done to an undercarriage is a
/// <see cref="Tuning"/> and stays with one machine.</summary>
public sealed record Upgrade(string Id, string Name, int[] Prices, string Note)
{
    public static readonly Upgrade Basket = new("basket", "Bigger basket", new[] { 80, 160, 300 }, "+0.8 kg salvage");
    public static readonly Upgrade Hands = new("hands", "Faster arm", new[] { 100, 200 }, "-33 % arm time");
    public static readonly Upgrade Spool = new("spool", "Longer spools", new[] { 70, 150, 280 }, "+30 m");
    public static readonly Upgrade Relays = new("relays", "More relays", new[] { 60, 120, 220 }, "+2 per unit");
    public static readonly Upgrade Ammo = new("ammo", "Spare ammunition", new[] { 90 }, "to take along in the basket");
    public static readonly Upgrade Reconnector = new("reconnector", "Reconnector", new[] { 900 }, "spools connect to one another");
    public static readonly Upgrade WallFeet = new("wallfeet", "Wall feet", new[] { 380 }, "hexapods climb walls, much more power there");
    public static readonly Upgrade[] All = { Basket, Hands, Spool, Relays, Ammo, Reconnector, WallFeet };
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
    /// <summary>What was done to this very machine.</summary>
    public Tune? Tune { get; init; }
    /// <summary>Its name, or what it is.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string Called => Name ?? Unit;

    public bool Equals(Owned? o) => o is not null && Unit == o.Unit && Condition == o.Condition && Equals(Pack, o.Pack) && Name == o.Name && Runs == o.Runs && (Tune ?? Tune.None).Equals(o.Tune ?? Tune.None) && string.Join("|", Scars) == string.Join("|", o.Scars);
    public override int GetHashCode() => HashCode.Combine(Unit, Condition, Name, Runs);
}

/// <summary>What a run came to, line by line [scrap].</summary>
/// <param name="Mail">What lay in the depot (<see cref="Note.Id"/>; null: nothing).</param>
public sealed record Settlement(MissionResult Result, IReadOnlyList<(string What, double Scrap)> Lines, double Total, string? Mail = null);

/// <summary>
/// The operator's business between runs: scrap, units, equipment, upgrades, contracts. A plain record that is written to a
/// file; every change makes a new one. The offers follow from the seed and the number of runs, so reloading does not
/// change them.
/// </summary>
public sealed record Career
{
    public int Seed { get; init; } = 1;
    public double Scrap { get; init; } = 40;
    public int Runs { get; init; }
    public int Completed { get; init; }
    public int Lost { get; init; }
    public int Deepest { get; init; }
    public double Earned { get; init; }
    public IReadOnlyList<Owned> Units { get; init; } = new[] { Loan };
    /// <summary>What the depot gives to somebody who has nothing: a bare hopper, and two relays to take along.</summary>
    private static Owned Loan => new(UnitKind.Hopper.Name) { Pack = Pack.Of("relay:2") };
    /// <summary>What was unlocked (<see cref="Tech.Id"/>): equipment is there for every unit and as many as it carries.</summary>
    public IReadOnlyList<string> Techs { get; init; } = TechTree.Start;
    /// <summary>What the depot has by the piece: modules, ammunition, batteries. What a unit took along last time is its <see cref="Owned.Pack"/>, and
    /// stands on these shelves between runs.</summary>
    public Stock Stock { get; init; } = Stock.Empty;
    /// <summary>Drawings that were found: these boxes of the tree can be paid for.</summary>
    public IReadOnlyList<string> Plans { get; init; } = Array.Empty<string>();

    /// <summary>How often something was taken apart, cut open or put right by hand, by its kind (<see cref="Firmware"/>).</summary>
    public SortedDictionary<string, int> Practice { get; init; } = new(StringComparer.Ordinal);
    public int Practised(string kind) => Practice.TryGetValue(kind, out int n) ? n : 0;
    /// <summary>Done by hand often enough for a firmware to be made of it (anything else needs none).</summary>
    public bool Practised(Tech t) => t.Kind != TechKind.Firmware || Firmware.Find(t.Of) is not { } f || Practised(f.Kind) >= f.Times;
    private string[] Taught { get { var l = new List<string>(); foreach (Firmware f in Firmware.All) if (Has(f.Id)) l.Add(f.Kind); return l.ToArray(); } }

    /// <summary>So many bunkers are on the map from the start.</summary>
    public const int FirstPlaces = 3;
    /// <summary>Bunkers on the map (<see cref="Place.Id"/>).</summary>
    public IReadOnlyList<int> Known { get; init; } = FirstKnown;
    private static readonly int[] FirstKnown = { 0, 1, 2 };
    /// <summary>What changed in those somebody has been to.</summary>
    public IReadOnlyList<PlaceState> Places { get; init; } = Array.Empty<PlaceState>();
    /// <summary>The course on the training ground was finished once.</summary>
    public bool Trained { get; init; }
    /// <summary>What was read of what the dead wrote (<see cref="Note.Id"/>), in that order.</summary>
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
    /// <summary>So many times a unit went in.</summary>
    public int Sent { get; init; }
    /// <summary>So many of the units that went in are still there.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int Below { get { int n = 0; foreach (PlaceState p in Places) foreach (Wreck w in p.Wrecks) if (!w.Foreign) n++; return n; } }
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

    public bool Has(string tech) => Contains(Techs, tech);
    public bool Has(PackItem i) => i.Spare is { For: { } part } ? StepOf(Upgrade.Ammo) > 0 && (Has(part) || part == PartCatalogue.Shotgun && Has(PartCatalogue.Autoloader)) : Has(i.Id);
    /// <summary>What the basket of every arm holds [kg].</summary>
    public double Basket => PlaySetup.BasketWith(StepOf(Upgrade.Basket));
    /// <summary>The step an upgrade or a tuning is unlocked to.</summary>
    public int StepOf(Upgrade u) => Reached(u.Id);
    public int StepOf(Tuning t) => Reached(t.Id);
    private int Reached(string id) { int n = 0; while (Has($"{id}-{n + 1}")) n++; return n; }
    /// <summary>How many units can go in at once.</summary>
    public int Slots => Math.Min(PlaySetup.MaxTeam, 1 + (Has("team-2") ? 1 : 0) + (Has("team-3") ? 1 : 0) + (Has("team-4") ? 1 : 0));
    private static bool Contains(IReadOnlyList<string> l, string s) { foreach (string x in l) if (x == s) return true; return false; }

    /// <summary>What a run has to know of the depot's equipment.</summary>
    private SortedDictionary<string, int> Equipment
    {
        get
        {
            var d = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (Upgrade u in Upgrade.All) if (StepOf(u) is > 0 and var n) d[u.Id] = n;
            return d;
        }
    }

    // ---------------------------------------------------------------- prices

    public static int PriceOf(UnitKind u)
    {
        if (!u.AsBuilt || u.Design is not { } d) return u.Price;
        // out of the workshop: by weight and by what is bolted on
        Loadout l = d.Loadout;
        double parts = 25 * l.Instruments.Count + 15 * (l.Decoys + l.Mines) + 30 * l.Charges + (u.Lidar ? 70 : 0) + 4 * u.Relays + (d.Shotgun is null ? 0 : 30 * d.Shotgun.Shells)
            + (l.Arm is null ? 0 : l.Arm.Model switch { "rig" => 200, "saw" => 320, _ => 90 }) + (l.Flamer is null ? 0 : 120) + (l.Turret is null ? 0 : 180) + (l.Siren is null ? 0 : 60) + (l.Fibre is null ? 0 : 90) + (l.Cable is null ? 0 : 150) + 20 * l.Flashbangs + (l.Launcher is null ? 0 : 160) + (l.Sounder is null ? 0 : 70) + (l.Utility is null ? 0 : 50);
        return (int)(10 * Math.Round((60 + 70 * d.Chassis.BodyMass + parts) / 10));
    }

    /// <summary>What is not on the shelves of what a team would take (empty: all of it is there), and in <paramref name="rounds"/> what its
    /// weapons would go without: they may.</summary>
    public SortedDictionary<string, int> Short(IEnumerable<(UnitKind Unit, Pack Pack)> team, out SortedDictionary<string, int> rounds)
    {
        Stock left = Stock;
        var none = new SortedDictionary<string, int>(StringComparer.Ordinal);
        void Out(IReadOnlyDictionary<string, int> what, SortedDictionary<string, int> into)
        {
            foreach (var (id, n) in what) if (n > left.Count(id)) into[id] = into.GetValueOrDefault(id) + n - left.Count(id);
            left = left.And(what, -1);
        }
        var loads = new List<SortedDictionary<string, int>>();
        foreach (var (unit, pack) in team) { Out(Stock.Needs(unit, pack, out var fires), none); loads.Add(fires); }
        rounds = new(StringComparer.Ordinal);
        foreach (var load in loads) Out(load, rounds);
        return none;
    }

    public static int CostOf(IReadOnlyDictionary<string, int> what) { int sum = 0; foreach (var (id, n) in what) sum += n * Supply.Find(id)!.Price; return sum; }

    /// <summary>Buys by the piece (null: too poor, or nobody sells that here yet).</summary>
    public Career? Buy(IReadOnlyDictionary<string, int> what)
    {
        foreach (var (id, _) in what) if (Supply.Find(id) is not { } s || !s.Offered(this)) return null;
        return CostOf(what) is var cost && cost > Scrap ? null : this with { Scrap = Scrap - cost, Stock = Stock.And(what) };
    }
    public Career? Buy(Supply s, int count) => Buy(new SortedDictionary<string, int>(StringComparer.Ordinal) { [s.Id] = count });

    /// <summary>Sells what it has, for half (null: there are not so many).</summary>
    public Career? Sell(Supply s, int count) => Stock.Count(s) < count || count <= 0 ? null : this with { Scrap = Scrap + Math.Floor(count * s.Back), Stock = Stock.With(s.Id, -count) };

    /// <summary>What making it whole again costs.</summary>
    public static int RepairOf(Owned o, UnitKind u) => (int)Math.Ceiling((1 - o.Condition) * 0.6 * PriceOf(u));

    // ---------------------------------------------------------------- the tree (null: cannot be done)

    /// <summary>Everything a box needs is there (its drawings too).</summary>
    public bool Open(Tech t) => !Has(t.Id) && Found(t) && Practised(t) && Missing(t).Count == 0;
    public bool Found(Tech t) => !t.Plans || Contains(Plans, t.Id);
    /// <summary>The boxes that have to come first.</summary>
    public IReadOnlyList<Tech> Missing(Tech t)
    {
        var l = new List<Tech>();
        foreach (string id in t.Needs) if (!Has(id) && TechTree.Find(id) is { } o) l.Add(o);
        return l;
    }

    /// <summary>What lies on the shelves with a box of the tree: the first piece, and something to fire.</summary>
    public static SortedDictionary<string, int> ComesWith(Tech t)
    {
        var d = new SortedDictionary<string, int>(StringComparer.Ordinal);
        if (t.Kind != TechKind.Item) return d;
        if (Supply.Find(t.Of) is { } s) d[s.Id] = s.First;
        if (Supply.FiredBy(t.Of) is var (fired, load)) d[fired] = Math.Max(load, Supply.Find(fired)!.First);
        return d;
    }

    /// <summary>Pays for a box. The first unit of a new kind comes with it, and so does the first of an item.</summary>
    public Career? Unlock(Tech t)
    {
        if (!Open(t) || t.Price > Scrap) return null;
        Career c = this with { Scrap = Scrap - t.Price, Techs = Add(Techs, t.Id), Stock = Stock.And(ComesWith(t)) };
        return t.Kind == TechKind.Unit ? (c with { Units = Add(Units, new Owned(t.Of)) }).Christened() : c;
    }

    // ---------------------------------------------------------------- the shop (null: cannot be done)

    public Career? Buy(UnitKind u) => TechTree.Lacks(u, Has).Count > 0 || PriceOf(u) > Scrap ? null : (this with { Scrap = Scrap - PriceOf(u), Units = Add(Units, new Owned(u.Name)) }).Christened();

    /// <summary>What the next step of a tuning costs on one machine (null: nothing more to be done there, or not unlocked).</summary>
    public int? CostOf(int index, UnitKind kind, Tuning t)
    {
        int step = (Units[index].Tune ?? Tune.None).StepOf(t);
        return step >= Math.Min(Tuning.Steps, StepOf(t)) ? null : Tuning.CostOf(PriceOf(kind), step);
    }

    /// <summary>Works on one machine; no other of its kind changes.</summary>
    public Career? Fit(int index, UnitKind kind, Tuning t)
    {
        if (CostOf(index, kind, t) is not { } cost || cost > Scrap) return null;
        Tune was = Units[index].Tune ?? Tune.None;
        return this with { Scrap = Scrap - cost, Units = new List<Owned>(Units) { [index] = Units[index] with { Tune = was.With(t, was.StepOf(t) + 1) } } };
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
        IReadOnlyList<Place> all = Region.All(Seed);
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
        var laid = new HashSet<string>();
        foreach (PlaceState p in Places) if (p.Letters is { } known) laid.UnionWith(known);
        // the posts somebody has been in and the next ones; somebody wants something from the nearest new one
        var ids = new List<int>(Known);
        int ahead = 0;
        for (int id = Region.Count; id < all.Count && ahead < Region.PostsAhead; id++)
        {
            ids.Add(id);
            if (StateOf(id).Runs == 0 && ahead++ == 0) asked.Add(id);
        }
        if (ahead == 0) asked.Add(Region.Count + (int)(draw.NextDouble() * Region.Posts));
        foreach (int id in ids)
        {
            if (id < 0 || id >= all.Count) continue;
            Place p = all[id];
            PlaceState was = StateOf(id);
            var rng = new Rng(unchecked(Seed * 3571 + Runs * 1009 + 31 * id));
            Tech? archive = TechTree.ArchiveAt(Seed, id) is { } a && !Has(a.Id) && !Found(a) ? a : null;
            Fate fate = FateOf(p, was);
            PlaySetup where = p.Where with { Fate = fate, Before = was, Job = 1 + Runs, Bare = true, Depot = Equipment, Practice = Practice, Taught = Taught, Archive = archive?.Id, Notes = Plot.Next(Seed, Runs, id, Notes, !p.Where.Fauna.Mixed, fate, was, p.Planned, laid) };
            if (!asked.Contains(id)) { l.Add(new Contract(p, "Nobody", 0, where with { Kind = JobKind.Own })); continue; }
            int hard = Array.IndexOf(Difficulty.All, where.Difficulty), traps = Array.IndexOf(HazardLevel.All, where.Hazards);
            double pay = (70 + 75 * p.Planned) * (1 + 0.25 * hard + 0.12 * (traps - 1)) * (where.Size.Rooms / 5.0) * (0.9 + 0.2 * rng.NextDouble());
            string client = Clients[(int)(rng.NextDouble() * Clients.Length)];
            // the first job is the plain one, and nobody asks for what the depot has nothing for
            List<JobKind> kinds = Jobs();
            JobKind kind = Runs == 0 && id == 0 ? JobKind.Cabinet : kinds[(int)(rng.NextDouble() * kinds.Count)];
            // (what is nearly all on the plan needs no survey)
            if (kind == JobKind.Survey && was.On(p.Where.TargetFloor) is { Mapped: > 90 }) kind = kinds.Contains(JobKind.Power) ? JobKind.Power : JobKind.Cabinet;
            pay *= kind switch { JobKind.Survey => 1.1, JobKind.Power => 1.2, JobKind.Evidence => 1.1, JobKind.Recover => 1.35, JobKind.BlackBox => 1.3, JobKind.Clear => 1.15 + 0.08 * where.ContactsAt(where.TargetFloor), JobKind.Signal => 1.1, _ => 1 };
            if (kind == JobKind.Signal)
            {
                where = where with { Wanted = Hazards(rng) };
                pay *= 1 + 0.15 * where.Wanted.Count;
            }
            l.Add(new Contract(p, client, (int)(5 * Math.Round(pay / 5)), where with { Kind = kind }));
        }
        return l;
    }

    /// <summary>The training ground: always there, paid for once.</summary>
    public Contract Course() => new(Drill.Ground, "Depot", Trained ? 0 : Drill.Pay, Drill.Ground.Where with { Bare = true, Depot = Equipment, Practice = Practice, Taught = Taught });

    private static readonly string[] Weapons = { PartCatalogue.Shotgun, PartCatalogue.Autoloader, PartCatalogue.Flamer, PartCatalogue.Launcher, PartCatalogue.Turret, PartCatalogue.Mine };

    /// <summary>The jobs the depot has the means for: what is unlocked, on a unit that can carry it.</summary>
    public List<JobKind> Jobs()
    {
        bool arm = Can(PartCatalogue.Arm);
        var l = new List<JobKind> { JobKind.Cabinet };
        if (arm) l.Add(JobKind.Power); // (a lever takes a hand)
        l.Add(JobKind.Signal);
        if (Can(PartCatalogue.Lidar) || Can(PartCatalogue.Laser)) l.Add(JobKind.Survey);
        if (Can(PartCatalogue.Camera) || Someone(u => u.RackOf(true).Camera)) l.Add(JobKind.Evidence);
        if (Array.Exists(Weapons, Can)) l.Add(JobKind.Clear);
        if (arm) { l.Add(JobKind.Recover); l.Add(JobKind.BlackBox); }
        return l;
    }

    private bool Someone(Func<UnitKind, bool> what)
    {
        foreach (Owned o in Units)
            if (Array.Find(UnitKind.All, k => k.Name == o.Unit) is { } u ? what(u) : what(UnitKind.Rover)) return true; // (one of the workshop: like a rover)
        return false;
    }

    /// <summary>It is unlocked, and a unit there can carry it.</summary>
    private bool Can(string item) => Has(item) && Someone(u => u.RackOf(true) is var r && PackItem.Find(item) is { } i && (!i.Fits(r) ? !r.Small : i.MassOn(r) <= r.Payload + 1e-9));

    /// <summary>What a client who looks for a signal wants measured on the way: up to two kinds the depot has an instrument for.</summary>
    private List<HazardKind> Hazards(Rng rng)
    {
        var l = new List<HazardKind>();
        foreach (HazardKind h in new[] { HazardKind.Magnetic, HazardKind.Gas, HazardKind.Radiation }) if (Can(Contract.ProbeOf(h).ToString().ToLowerInvariant())) l.Add(h);
        while (l.Count > 2) l.RemoveAt((int)(rng.NextDouble() * l.Count));
        return l;
    }

    /// <summary>What a bunker looks like inside: as it was the first time somebody went in. Once it is known what happened, those nobody has
    /// been to yet tell of nothing else.</summary>
    private Fate FateOf(Place p, PlaceState was) => was.Runs > 0 ? was.Fate ?? Fate.None : Plot.Level(Seed, Notes) >= 3 ? Plot.FateOf(Plot.CauseOf(Seed)) : p.Where.Fate;

    /// <summary>The run a contract makes with these units, with everything the depot has improved. Nobody takes what is not on the shelves.</summary>
    public PlaySetup Go(Contract c, params Crew[] team)
    {
        if (c.Kind == JobKind.Training) return c.Where.With(new[] { Drill.Loan });
        Stock left = Stock;
        var go = new Crew[team.Length];
        for (int i = 0; i < go.Length; i++)
        {
            go[i] = team[i] with { Pack = left.Of(team[i].Unit, team[i].Pack) };
            left = left.And(Stock.Needs(go[i].Unit, go[i].Pack, out _), -1);
        }
        return c.Where.With(go) with { Stock = Stock };
    }

    /// <summary>After a run: pay, finds, losses, what became known. <paramref name="used"/>: where each of the team's units
    /// stood in <see cref="Units"/>.</summary>
    /// <param name="mapped">Floor area on the base station's map of a floor, what was known before included [m²].</param>
    public (Career Next, Settlement Bill) Settle(Contract c, Expedition run, IReadOnlyList<int> used, Func<Site, double> mapped)
    {
        if (c.Kind == JobKind.Training) return Train(c, run);
        var lines = new List<(string, double)>();
        PlaceState was = StateOf(c.Place.Id);
        // whoever is still below when the operator walks away stays there
        bool back = false, all = true;
        var units = new List<Owned?>(Units);
        int lost = 0;
        Stock stock = run.Returned() ?? Stock;
        if (Used(run) is { Length: > 0 } fired) lines.Add(($"Used up: {fired}", 0));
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
            if (Modules(u.Kind, run.Setup.Team[i].Pack) is { Worth: > 0 } gone)
            {
                lines.Add(($"Equipment on it: worth {gone.Worth:F0}", 0));
                if (run.Stock is null) stock = stock.And(gone.Items, -1); // (a run from before there were shelves)
            }
        }
        foreach (TeamUnit w in run.Wrecks)
        {
            if (!w.Out || w.Was is not { Foreign: false } old) continue;
            if (old.Unit.Name is { } name && units.Exists(o => o?.Name == name)) continue; // (it was back already, see Unhaunted)
            if (Array.Find(UnitKind.All, k => k.Name == old.Unit.Unit) is { } was_) stock = stock.And(Modules(was_, old.Unit.Pack ?? Pack.Empty).Items);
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
        SortedDictionary<string, int> practice = Firmware.Add(Practice, run.Practised);
        foreach (Firmware f in Firmware.All)
            if (Practised(f.Kind) < f.Times && practice.TryGetValue(f.Kind, out int times) && times >= f.Times) lines.Add(($"Firmware on offer: {f.Name}", 0));
        var notes = new List<string>(Notes);
        foreach (string id in run.Noted) if (!notes.Contains(id)) notes.Add(id);
        if (notes.Count > Notes.Count) lines.Add(($"Notes filed: {notes.Count - Notes.Count}", 0));
        // (what was found below today is answered next time)
        string? mail = Plot.Own(Notes) is { Mail: true } m ? m.Id : null;
        if (mail is not null) notes.Add(mail);
        // (what was swept is on the base station's map, whoever swept it)
        var plans = new List<string>(Plans);
        if (run.Archived is { } drawings && TechTree.Find(drawings) is { } tech && !plans.Contains(drawings))
        {
            plans.Add(drawings);
            lines.Add(($"Plans recovered: {tech.Name}", 0));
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
            units.Add(Loan);
            lines.Add(("Loan unit issued: hopper. Condition: technically", 0));
        }
        bool well = done || (c.Kind == JobKind.Own && back);
        Career after = (this with
        {
            Scrap = Scrap + sum, Earned = Earned + sum, Runs = Runs + 1, Completed = Completed + (done ? 1 : 0), Lost = Lost + lost,
            Deepest = Math.Max(Deepest, run.Deepest + 1), Units = units!, Known = known, Places = places, Plans = plans, Notes = notes, Practice = practice, Sent = Sent + run.Team.Count, Stock = stock,
        }).Christened();
        return (after, new Settlement(well ? MissionResult.Complete : MissionResult.Failed, lines, sum, mail));
    }

    /// <summary>What lasts of a pack: it comes back with the wreck.</summary>
    private static Stock Modules(UnitKind u, Pack p)
    {
        Stock s = Stock.Empty;
        foreach (var (id, n) in Stock.Needs(u, p, out _)) if (Supply.Find(id) is { Group: Supply.Modules }) s = s.With(id, n);
        return s;
    }

    /// <summary>What was fired, thrown, set down or paid out by those who came back (what a lost one had is lost with it).</summary>
    private string Used(Expedition run)
    {
        if (run.Stock is null || run.Setup.Stock is not { } had) return "";
        Stock now = run.Returned()!;
        foreach (TeamUnit u in run.Team) if (!u.Out && !u.Kind.AsBuilt) now = now.And(run.On(u));
        var l = new List<string>();
        foreach (Supply s in Supply.All) if (s.Spent && had.Count(s) - now.Count(s) is > 0 and var n) l.Add($"{n}× {s.Name.ToLowerInvariant()}");
        return string.Join(", ", l);
    }

    // ---------------------------------------------------------------- file

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public string Write() => JsonSerializer.Serialize(this, Options);

    /// <summary>Nothing is lost on the training ground, and whoever finishes the course is paid once.</summary>
    private (Career, Settlement) Train(Contract c, Expedition run)
    {
        bool done = run.GoalMet && run.Team[0].Out;
        var lines = new List<(string, double)> { (done ? "Training completed" : "Training aborted. Units returned", done ? c.Pay : 0) };
        Career next = this;
        if (done) next = this with { Scrap = Scrap + c.Pay, Earned = Earned + c.Pay, Trained = true };
        return (next, new Settlement(run.Result, lines, done ? c.Pay : 0));
    }

    /// <summary>Null when the text is not a career.</summary>
    public static Career? Read(string json)
    {
        try
        {
            if (JsonSerializer.Deserialize<Career>(json, Options) is not { Units: { Count: > 0 }, Techs: not null, Plans: not null } c || !(c.Scrap >= 0)) return null;
            using JsonDocument d = JsonDocument.Parse(json);
            c = c with { Known = c.Known is { Count: > 0 } ? c.Known : FirstKnown, Places = c.Places ?? Array.Empty<PlaceState>(), Notes = c.Notes ?? Array.Empty<string>(), Practice = c.Practice ?? new(StringComparer.Ordinal) };
            if (c.Sent == 0) c = c with { Sent = c.Runs + c.Lost }; // (until v0.11 nobody counted)
            if (!d.RootElement.TryGetProperty("techs", out _)) c = BeforeTheTree(c, d.RootElement);
            if (!d.RootElement.TryGetProperty("practice", out _)) c = c.WithLidars();
            c = d.RootElement.TryGetProperty("stock", out JsonElement shelves) && shelves.ValueKind == JsonValueKind.Object && c.Stock?.Items is not null ? c : c.Stocked();
            return c.Unhaunted().Christened();
        }
        catch (JsonException) { return null; }
        catch (NotSupportedException) { return null; }
    }

    /// <summary>Until v0.21 whatever was unlocked was there for every unit: what all of them took along last time stays, with one of
    /// everything at least, and enough to fire.</summary>
    private Career Stocked()
    {
        Stock s = Stock.Empty;
        foreach (Owned o in Units)
            if (Array.Find(UnitKind.All, k => k.Name == o.Unit) is { } u) s = s.And(Stock.Needs(u, o.Pack ?? Pack.Empty, out var fires)).And(fires);
        foreach (Tech t in TechTree.All)
            if (Has(t.Id)) foreach (var (id, n) in ComesWith(t)) if (s.Count(id) < n) s = s.With(id, n - s.Count(id));
        return this with { Stock = s };
    }

    /// <summary>Until v0.6.1 a unit that was brought back stayed on the list of its bunker when the run had been loaded from a save.
    /// Names are given once: one that stands in the depot does not lie anywhere.</summary>
    private Career Unhaunted()
    {
        bool Back(Wreck w) => !w.Foreign && w.Unit.Name is { } name && new List<Owned>(Units).Exists(o => o.Name == name);
        var places = new List<PlaceState>();
        bool any = false;
        foreach (PlaceState p in Places)
        {
            var still = new List<Wreck>(p.Wrecks);
            bool some = still.RemoveAll(Back) > 0;
            any |= some;
            places.Add(some ? p with { Wrecks = still } : p);
        }
        return any ? this with { Places = places } : this;
    }

    /// <summary>Until v0.16 every bigger unit had a lidar built in: whoever had one keeps it.</summary>
    private Career WithLidars()
    {
        static Owned Keep(Owned o) => Array.Find(UnitKind.All, k => k.Name == o.Unit) is { } u ? o with { Pack = u.LidarKept(o.Pack) } : o;
        var units = new List<Owned>();
        foreach (Owned o in Units) units.Add(Keep(o));
        var places = new List<PlaceState>();
        foreach (PlaceState p in Places)
        {
            var lie = new List<Wreck>();
            foreach (Wreck w in p.Wrecks) lie.Add(w.Foreign ? w : w with { Unit = Keep(w.Unit) });
            places.Add(p with { Wrecks = lie });
        }
        bool had = Has(PartCatalogue.Lidar);
        foreach (UnitKind u in UnitKind.All) had |= u.Lidar && TechTree.Of(u) is { } t && Has(t.Id);
        return this with { Units = units, Places = places, Techs = had && !Has(PartCatalogue.Lidar) ? new List<string>(Techs) { PartCatalogue.Lidar } : Techs };
    }

    /// <summary>Until 2026-12-24 equipment was sold in kits: what was in them stays bought.</summary>
    private static readonly Dictionary<string, string[]> OldKits = new()
    {
        ["Watcher"] = new[] { "thermal", "radar" }, ["Trapper"] = new[] { PartCatalogue.Mine, PartCatalogue.Siren }, ["Assault"] = new[] { "radar", "thermal", PartCatalogue.Autoloader, PartCatalogue.Flamer, PartCatalogue.Turret },
        ["Breacher"] = new[] { PartCatalogue.Arm, PartCatalogue.Charge }, ["Salvager"] = new[] { PartCatalogue.Arm, PartCatalogue.Charge }, ["Tether"] = new[] { "thermal", PartCatalogue.Fibre },
        ["Pathfinder"] = new[] { PartCatalogue.Sounder, PartCatalogue.Utility, PartCatalogue.Flashbang }, ["Grenadier"] = new[] { "thermal", PartCatalogue.Launcher, PartCatalogue.Flashbang },
    };
    /// <summary>What was free, or on every unit, until the tree came (2026-12-25).</summary>
    private static readonly string[] OnceFree =
    {
        PartCatalogue.Camera, PartCatalogue.Laser, PartCatalogue.Strobe, PartCatalogue.Relay, PartCatalogue.Decoy, PartCatalogue.Shotgun, "microphone", "sonar", "environment", "magnetometer", "geiger", "rangefinder", "rover", "team-2", "team-3", "team-4",
    };

    /// <summary>A career from before the tree keeps all it had: its equipment, its kinds of units, a full team. Better cells and
    /// plating were on every unit, so each machine it owns has them.</summary>
    private static Career BeforeTheTree(Career c, JsonElement old)
    {
        var l = new List<string>(TechTree.Start);
        void Have(string id) { if (!l.Contains(id) && TechTree.Find(id) is not null) l.Add(id); }
        foreach (string id in OnceFree) Have(id);
        if (old.TryGetProperty("items", out JsonElement items) && items.ValueKind == JsonValueKind.Array)
            foreach (JsonElement i in items.EnumerateArray()) if (i.ValueKind == JsonValueKind.String) Have(i.GetString()!);
        if (old.TryGetProperty("kits", out JsonElement kits) && kits.ValueKind == JsonValueKind.Array)
            foreach (JsonElement k in kits.EnumerateArray())
                if (k.ValueKind == JsonValueKind.String && OldKits.TryGetValue(k.GetString()!, out string[]? had)) foreach (string id in had) Have(id);
        Tune tune = Tune.None;
        if (old.TryGetProperty("upgrades", out JsonElement ups) && ups.ValueKind == JsonValueKind.Object)
            foreach (JsonProperty p in ups.EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetInt32(out int n)) continue;
                for (int i = 1; i <= n; i++) Have($"{p.Name}-{i}");
                if (Tuning.Find(p.Name) is { } t) tune = tune.With(t, Math.Clamp(n, 0, Tuning.Steps));
            }
        var units = new List<Owned>();
        foreach (Owned o in c.Units)
        {
            UnitKind? kind = Array.Find(UnitKind.All, k => k.Name == o.Unit);
            if (kind is not null && TechTree.Of(kind) is { } own) Have(own.Id);
            // what it had on it by itself is in its pack now
            Pack pack = o.Pack ?? Pack.Empty;
            if (kind is not null)
                foreach (string id in new[] { PartCatalogue.Strobe, PartCatalogue.Camera, PartCatalogue.Laser, PartCatalogue.Shotgun })
                    if (PackItem.Find(id) is { } i && pack.CanAdd(kind.RackOf(true), i) && (id != PartCatalogue.Laser || kind.Design is null) && (id != PartCatalogue.Shotgun || pack.Count(PartCatalogue.Autoloader) == 0 && kind.Design?.Shotgun is not null)) pack = pack.With(i, 1);
            units.Add(o with { Pack = pack, Tune = tune });
        }
        return c with { Techs = l, Units = units };
    }
}
