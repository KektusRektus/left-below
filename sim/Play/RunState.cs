using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Play;

/// <summary>
/// A run in progress, as it goes into a save: not a picture of the memory but what the run is made of. The levels are generated
/// again from the seed; written down is what is different since. Old saves stay readable: what is new gets its default.
/// What takes a second or two is not kept: a grenade in the air, the arm's job, a leg's step (docs/SAVES.md).
/// </summary>
public sealed record RunState
{
    /// <summary>Raised when an older save can no longer be understood.</summary>
    public const int Current = 1;
    public int Version { get; init; } = Current;
    public required SetupState Setup { get; init; }
    /// <summary>What is left on the depot's shelves (null: nobody counts, or the save is from before there were any).</summary>
    public SortedDictionary<string, int>? Stock { get; init; }
    public bool GoalMet { get; init; }
    public int Deepest { get; init; }
    /// <summary>What was handed over at the entry, and the floors whose papers were read.</summary>
    public IReadOnlyList<string> Hauled { get; init; } = Array.Empty<string>();
    public IReadOnlyList<int> Read { get; init; } = Array.Empty<int>();
    /// <summary>The notes scanned so far, and those that were seen.</summary>
    public IReadOnlyList<string> Noted { get; init; } = Array.Empty<string>();
    /// <summary>What was done by hand on this run.</summary>
    public SortedDictionary<string, int> Practised { get; init; } = new(StringComparer.Ordinal);
    public IReadOnlyList<string> NotesSeen { get; init; } = Array.Empty<string>();
    public IReadOnlyList<SiteState> Floors { get; init; } = Array.Empty<SiteState>();
    public IReadOnlyList<UnitState> Team { get; init; } = Array.Empty<UnitState>();
    public IReadOnlyList<UnitState> Wrecks { get; init; } = Array.Empty<UnitState>();

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }, IgnoreReadOnlyProperties = true,
    };

    public string Write() => JsonSerializer.Serialize(this, Options);

    /// <summary>Null when the text is no run, or one this version cannot read.</summary>
    public static RunState? Parse(string json)
    {
        try { return JsonSerializer.Deserialize<RunState>(json, Options) is { Version: Current, Setup.Team.Count: > 0, Floors.Count: > 0, Team.Count: > 0 } s ? WithLidars(s, json) : null; }
        catch (JsonException) { return null; }
        catch (NotSupportedException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    /// <summary>Until v0.16 every bigger unit had a lidar built in.</summary>
    private static RunState WithLidars(RunState s, string json)
    {
        using JsonDocument d = JsonDocument.Parse(json);
        if (d.RootElement.TryGetProperty("practised", out _) || !s.Setup.Bare) return s;
        var team = new List<CrewState>();
        foreach (CrewState c in s.Setup.Team) team.Add(Array.Find(UnitKind.All, k => k.Name == c.Unit) is { } u ? c with { Pack = u.LidarKept(c.Pack) } : c);
        return s with { Setup = s.Setup with { Team = team } };
    }
}

/// <summary>A <see cref="PlaySetup"/> by the names of what was chosen.</summary>
public sealed record SetupState
{
    public int Seed { get; init; }
    public string Difficulty { get; init; } = "";
    public string Debris { get; init; } = "";
    public string Size { get; init; } = "";
    public string Pits { get; init; } = "";
    public string Hazards { get; init; } = "";
    public string Fauna { get; init; } = "";
    public double Dressing { get; init; } = 1;
    public int Doors { get; init; }
    public int Salvage { get; init; }
    public bool Unrest { get; init; }
    public bool Haunted { get; init; }
    public bool Falls { get; init; } = true;
    public bool Marks { get; init; } = true;
    public bool DearData { get; init; } = true;
    public bool Fort { get; init; } = true;
    /// <summary>(Runs saved before there was such a thing are without.)</summary>
    public bool Works { get; init; }
    public bool Return { get; init; }
    public int Floors { get; init; } = 1;
    public int? Target { get; init; }
    public JobKind Kind { get; init; }
    public int Job { get; init; }
    public PlaceState? Before { get; init; }
    public bool Bare { get; init; }
    public string? Archive { get; init; }
    /// <summary>(Runs saved before there was such a thing: none.)</summary>
    public Fate Fate { get; init; }
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
    public IReadOnlyList<HazardKind> Wanted { get; init; } = Array.Empty<HazardKind>();
    public SortedDictionary<string, int> Depot { get; init; } = new(StringComparer.Ordinal);
    /// <summary>(Runs saved before there was such a thing: every arm does everything by itself.)</summary>
    public SortedDictionary<string, int>? Practice { get; init; }
    public IReadOnlyList<string> Taught { get; init; } = Array.Empty<string>();
    public IReadOnlyList<CrewState> Team { get; init; } = Array.Empty<CrewState>();
    /// <summary>What was on the shelves before the team took its things (null: nobody counted).</summary>
    public SortedDictionary<string, int>? Stock { get; init; }

    public static SetupState Of(PlaySetup s)
    {
        var team = new List<CrewState>();
        foreach (Crew c in s.Team) team.Add(new CrewState(c.Unit.Name, c.Pack, c.Condition, c.Name, c.Tune, c.On));
        return new SetupState
        {
            Seed = s.Seed, Difficulty = s.Difficulty.Name, Debris = s.Debris.Name, Size = s.Size.Name, Pits = s.Pits.Name, Hazards = s.Hazards.Name, Fauna = s.Fauna.Name, Dressing = s.Dressing,
            Doors = s.Doors, Salvage = s.Salvage, Unrest = s.Unrest, Haunted = s.Haunted, Falls = s.Falls, Marks = s.Marks, DearData = s.DearData, Fort = s.Fort, Works = s.Works, Return = s.Return,
            Floors = s.Floors, Target = s.Target, Kind = s.Kind, Job = s.Job, Before = s.Before, Bare = s.Bare, Fate = s.Fate, Archive = s.Archive, Notes = s.Notes, Wanted = s.Wanted, Depot = s.Depot, Stock = s.Stock?.Items, Practice = s.Practice, Taught = s.Taught, Team = team,
        };
    }

    /// <summary>The setup again. <paramref name="kinds"/>: every unit there is, with those of the workshop.</summary>
    /// <param name="missing">Null, or what it needs that is not there any more.</param>
    public PlaySetup? Build(IReadOnlyList<UnitKind> kinds, out string? missing)
    {
        missing = null;
        var team = new List<Crew>();
        foreach (CrewState c in Team)
        {
            UnitKind? kind = null;
            foreach (UnitKind k in kinds) if (k.Name == c.Unit) kind = k;
            if (kind is null) { missing = c.Unit; return null; }
            team.Add(new Crew(kind, c.Pack ?? Pack.Empty) { Condition = c.Condition, Name = c.Name, Tune = c.Tune ?? Tune.None, On = c.On });
        }
        static T Named<T>(T[] all, string name, Func<T, string> of, T other)
        {
            foreach (T t in all) if (of(t) == name) return t;
            return other;
        }
        var s = new PlaySetup(Seed, Difficulty == Play.Difficulty.Empty.Name ? Play.Difficulty.Empty : Named(Play.Difficulty.All, Difficulty, x => x.Name, Play.Difficulty.Normal), Named(DebrisLevel.All, Debris, x => x.Name, DebrisLevel.Normal), Named(BunkerSize.All, Size, x => x.Name, BunkerSize.Medium))
        {
            Pits = Named(PitLevel.All, Pits, x => x.Name, PitLevel.None), Hazards = Named(HazardLevel.All, Hazards, x => x.Name, HazardLevel.None), Fauna = Named(Play.Fauna.All, Fauna, x => x.Name, Play.Fauna.Mix),
            Dressing = Dressing, Doors = Doors, Salvage = Salvage, Unrest = Unrest, Haunted = Haunted, Falls = Falls, Marks = Marks, DearData = DearData, Fort = Fort, Works = Works, Return = Return,
            Floors = Floors, Target = Target, Kind = Kind, Job = Job, Before = Before, Bare = Bare, Fate = Fate, Archive = Archive, Notes = Notes, Wanted = Wanted, Depot = Depot, Practice = Practice, Taught = Taught, Kinds = kinds,
            Stock = Stock is null ? null : new Stock { Items = new(Stock, StringComparer.Ordinal) },
        };
        return s.With(team);
    }
}

public sealed record CrewState(string Unit, Pack? Pack, double Condition, string? Name, Tune? Tune = null, int? On = null);

/// <summary>A floor of the run: what lasts anyway (<see cref="FloorState"/>, its relays are with the units that dropped them), its
/// clock, and what lives there.</summary>
public sealed record SiteState(FloorState Floor)
{
    public double Time { get; init; }
    public long Steps { get; init; }
    public bool PapersRead { get; init; }
    /// <summary>What of the job has been seen (<see cref="Site.Spotted"/>).</summary>
    public IReadOnlyList<string> Spotted { get; init; } = Array.Empty<string>();
    public MissionState Mission { get; init; } = new();
    public UnrestState? Unrest { get; init; }
    public HauntState? Haunt { get; init; }
    /// <summary>How much the place was shaken lately.</summary>
    public double Shake { get; init; }
    /// <summary>Until then the units are left alone [s] (<see cref="World.Hush"/>).</summary>
    public double Hush { get; init; }
    public IReadOnlyList<CreatureState> Things { get; init; } = Array.Empty<CreatureState>();
    public IReadOnlyList<LaidState> Mines { get; init; } = Array.Empty<LaidState>();
    public IReadOnlyList<LaidState> Charges { get; init; } = Array.Empty<LaidState>();
    public IReadOnlyList<LaidState> Decoys { get; init; } = Array.Empty<LaidState>();
    /// <summary>Blows each door has taken.</summary>
    public IReadOnlyList<int> Blows { get; init; } = Array.Empty<int>();
}

public sealed record MissionState
{
    public bool GoalMet { get; init; }
    public bool Handed { get; init; }
    public MissionResult Result { get; init; }
    public string? FailReason { get; init; }
    public double? EndTime { get; init; }
    public IReadOnlyList<bool> Switches { get; init; } = Array.Empty<bool>();
    public bool ArchiveRead { get; init; }
    public bool Traced { get; init; }
    /// <summary>How far the training is.</summary>
    public int Step { get; init; }
    /// <summary>The most the base ever had of the job's cabinet and of the archive, and whether it had floor enough.</summary>
    public int Swept { get; init; }
    public int SweptArchive { get; init; }
    public bool Mapped { get; init; }
}

public sealed record UnrestState
{
    public double Level { get; init; }
    public Creatures.Mood Mood { get; init; }
    public Vec3? Heard { get; init; }
    public double HeardAt { get; init; } = -99;
    public double? HuntSince { get; init; }
    public int Hunts { get; init; }
    public double Loud { get; init; } = -99;
    /// <summary>When the next door moves, the next one is sent out, the next knock comes [s].</summary>
    public double DoorDue { get; init; }
    public double SendDue { get; init; }
    public double KnockDue { get; init; }
}

public sealed record HauntState(double NextStray, double NextStill, bool Strayed, bool Pictured)
{
    /// <summary>When the next of the dead leaves, when one is seen (0: nobody has left yet), and how many were.</summary>
    public double NextLeave { get; init; } = World.LeaveFrom;
    public double NextFigure { get; init; }
    public int Figures { get; init; }
    /// <summary>The dead that units went by.</summary>
    public IReadOnlyList<int> Passed { get; init; } = Array.Empty<int>();
}

/// <summary>A mine, a charge or a decoy that lies there. <see cref="Until"/>: live, fires or runs out then [s].</summary>
public sealed record LaidState(Vec3 At, double Yaw, double Until, bool Spent);

/// <summary>One of the hostiles: where it is, what it is about, and until when.</summary>
public sealed record CreatureState(string Breed)
{
    public Vec3 At { get; init; }
    public double Z { get; init; }
    public double Health { get; init; }
    public Creatures.ThingState State { get; init; }
    public bool Asleep { get; init; }
    public Vec2? Goal { get; init; }
    public Vec2 LastSeenAt { get; init; }
    public Vec2 Feet { get; init; }
    public Vec3 Ahead { get; init; }
    public double StunUntil { get; init; }
    public double FleeUntil { get; init; }
    public double CooldownUntil { get; init; }
    public double PhaseUntil { get; init; }
    public double LuredUntil { get; init; }
    public double StalkSince { get; init; }
    public double LastSight { get; init; }
    public double Seen { get; init; }
    public double HitAt { get; init; }
    public double? StrikeAt { get; init; }
    public double AttackAfter { get; init; }
    public bool Peeking { get; init; }
    public int Attacks { get; init; }
    public int SeenCount { get; init; }
    public double Perch { get; init; }
    public double Walked { get; init; }
    // a sentry
    public double Aim { get; init; }
    public double? FireAt { get; init; }
    public int Shots { get; init; }
    public double BurstSince { get; init; }
    // its swarm
    public Vec2? PackGoal { get; init; }
    public double PackUntil { get; init; }
    public bool PackHunting { get; init; }
}

/// <summary>One of the team, or a wreck: on which floor it is, and its body on every floor it has been on.</summary>
public sealed record UnitState(int Floor)
{
    public bool Out { get; init; }
    /// <summary>The unit it rides on, and the one on its strap (<see cref="TeamUnit.Index"/>).</summary>
    public int? Carrier { get; init; }
    public int? Towing { get; init; }
    /// <summary>The lift under it moves: to which floor, when it is there, and where it stood.</summary>
    public LiftState? Lift { get; init; }
    public IReadOnlyList<BodyState> Bodies { get; init; } = Array.Empty<BodyState>();
}

public sealed record LiftState(int To, double Done, Vec3 From);

/// <summary>A unit's body on a floor: where it really is and where it believes it is, and all it has on it there.</summary>
public sealed record BodyState
{
    public int Floor { get; init; }
    public Vec3 At { get; init; }
    public Quat Attitude { get; init; } = Quat.Identity;
    /// <summary>What its odometry says.</summary>
    public Vec3 Believed { get; init; }
    public double BelievedYaw { get; init; }
    /// <summary>How unsure it has become of that so far [m].</summary>
    public double Wander { get; init; }
    public MapCorrection? Correction { get; init; }
    public int Resets { get; init; }
    public bool Fallen { get; init; }
    /// <summary>It lies there without power in its joints; folded to be towed.</summary>
    public bool Limp { get; init; }
    public bool Folds { get; init; }
    /// <summary>Folded, and only its network on.</summary>
    public bool Asleep { get; init; }
    /// <summary>A drone in the air; one told to stay down.</summary>
    public bool Aloft { get; init; }
    public bool Sits { get; init; }
    /// <summary>How much higher than usual it stands, for rough ground [m].</summary>
    public double Raised { get; init; }

    public double Charge { get; init; }
    public double Integrity { get; init; } = 1;
    public bool Armed { get; init; } = true;
    public bool Broken { get; init; }
    public ModuleSettings? Modules { get; init; }
    public double StrobeReadyAt { get; init; }

    public int Decoys { get; init; }
    public int Mines { get; init; }
    public int Charges { get; init; }
    public int Flashbangs { get; init; }
    public int Grenades { get; init; }
    public int Shells { get; init; }
    public int Rounds { get; init; }
    public bool FlamerSpent { get; init; }
    public bool UtilitySpent { get; init; }
    public bool TurretOn { get; init; }
    public bool SirenOn { get; init; }
    public double LauncherReadyAt { get; init; }
    public double SounderReadyAt { get; init; }
    public IReadOnlyList<string> Basket { get; init; } = Array.Empty<string>();
    /// <summary>Spares in the basket, by id, and what is left in each.</summary>
    public IReadOnlyList<SpareState> Spares { get; init; } = Array.Empty<SpareState>();
    /// <summary>The spools on it.</summary>
    public IReadOnlyList<SpoolState> Spools { get; init; } = Array.Empty<SpoolState>();
    /// <summary>Until v0.8.0 a unit had its fibre to itself.</summary>
    public FibreState? Fibre { get; init; }
    /// <summary>Its track, for the way back without a radio.</summary>
    public IReadOnlyList<Vec2> Track { get; init; } = Array.Empty<Vec2>();

    public RadioState? Radio { get; init; }
}

public sealed record SpareState(string Id, double Left);

/// <param name="Line">Which of the floor's lines it pays out (0: it is still closed).</param>
public sealed record SpoolState(Robots.Payloads.LineKind Kind, int Line, double Left);

public sealed record FibreState(IReadOnlyList<Vec3> Path, double Left, bool Whole, string? Cut);

/// <summary>A radio: which one of its floor, the relays dropped with it and those still on board, and whether its network is down.</summary>
public sealed record RadioState(int Number, IReadOnlyList<Vec3> Relays, int Left, double DownUntil, int Falls);
