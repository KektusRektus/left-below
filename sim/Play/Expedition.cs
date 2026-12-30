using System;
using System.Collections.Generic;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Radio;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Play;

/// <summary>One floor of a bunker: its level, what lives in it, and its own clock. It stands still while no unit is on
/// it, and is as it was left when one comes back.</summary>
public sealed partial class Site
{
    private const int ThingRngSeed = 1313;

    public Site(PlaySetup setup, int floor, bool laser, string scanner)
    {
        Setup = setup;
        Floor = floor;
        Level = BunkerGenerator.Generate(setup.SeedOf(floor), setup.BunkerAt(floor));
        // (what the client wants measured is there to be measured)
        if (setup.Kind == JobKind.Signal && floor == setup.TargetFloor)
        {
            var more = new Rng(unchecked(Level.Seed * 97 + 41 + 7001 * setup.Job));
            foreach (HazardKind h in setup.Wanted) { bool has = false; foreach (Hazard o in Level.Hazards) has |= o.Kind == h; if (!has) Level.Plant(h, more); }
        }
        World = new World(Level.Terrain);
        World.AddFixtures(Level);
        World.AddHazards(Level, new Rng(Level.Seed * 37 + 11));
        int again = 977 * (setup.Before?.Runs ?? 0); // (they have moved since the last time)
        var rng = new Rng(ThingRngSeed + 17 * floor + again);
        for (int i = 0; i < setup.ThingsAt(floor); i++) World.AddThing(Level, rng, p: setup.Difficulty.Thing);
        var otherRng = new Rng(unchecked(Level.Seed * 41 + 19 + again));
        foreach (Creatures.Breed b in setup.Others(floor)) World.AddPack(Level, otherRng, setup.Difficulty.Thing with { Breed = b });
        Mission = new Mission(Level, new Rng(unchecked(Level.Seed * 31 + 5 + 7001 * setup.Job)), laser, scanner, final: floor == setup.TargetFloor, back: setup.Return, beyond: floor > setup.TargetFloor, kind: setup.Kind, wanted: setup.Wanted);
        if (Mission is { Kind: JobKind.Signal, Goal: { } sends }) World.AddBeacon(sends, new Rng(unchecked(Level.Seed * 101 + 3)));
        foreach (Mission.Switch s in Mission.Switches)
        {
            World.AddLever(s.Lever);
            s.Lever.Thrown = (on, loud) => Expedition.Thrown(this, s, on, loud);
        }
        foreach (Work.WorkPiece w in Mission.Bench) World.AddWork(w);
        World.Marked = Marks;
        World.Written = () => _notes.FindAll(n => !n.Read).ConvertAll(n => n.Mark);
        Mains = Mission is { Kind: JobKind.Power, Final: true } ? false : setup.Before?.On(floor)?.Mains ?? new Rng(unchecked(Level.Seed * 83 + 29)).NextDouble() < 0.5;
        if (Mission is { Kind: JobKind.BlackBox, Goal: { } spot })
        {
            var at = spot + new Vec3(0, 0, Recorder.Size.Z / 2);
            World.AddSalvage(new SalvageItem(Recorder, at, Level.Terrain.AddBox(at, Recorder.Size, Recorder.Material, "salvage", Level.Seed % 3), false));
        }
        if (setup.Archive is not null && floor == setup.TargetFloor) Mission.LayArchive(Level, new Rng(unchecked(Level.Seed * 103 + 57)));
        if (setup.Unrest) World.AddUnrest(12 * Math.Max(0, Array.IndexOf(Difficulty.All, setup.Difficulty)) + 8 * floor, new Rng(unchecked(Level.Seed * 59 + 3 + again)));
        if (setup.Haunted) World.AddHaunt(new Rng(unchecked(Level.Seed * 67 + 9 + again)), setup.Team.Count + 1);
        if (setup.Haunted) World.AddFigures(new Rng(unchecked(Level.Seed * 79 + 17 + again)));
        if (setup.Falls) World.AddFalls(new Rng(unchecked(Level.Seed * 73 + 31 + again)), Matters());
        if (setup.Before is not { } was) return;
        if (floor >= setup.TargetFloor) LayPapers();
        if (was.On(floor) is not { } left) return;
        World.Recall(left, setup.RadioOf(setup.Team[0]), new Rng(unchecked(Level.Seed * 43 + 7)), Level);
        PapersRead = left.Read;
        if (PapersRead && Cabinet is { } leafed) World.Leaf(leafed);
        // it is not quite as they left it
        var odd = new Rng(unchecked(Level.Seed * 71 + 13 + again));
        if (!setup.Haunted || odd.NextDouble() > 0.4) return;
        List<Vec3> keep = Matters();
        if (Papers is { } p) keep.Add(p);
        foreach (Spot r in left.Relays) keep.Add(new Vec3(r.X, r.Y, 0));
        foreach (DroppedState d in left.Dropped) keep.Add(d.At with { Z = 0 });
        foreach (Wreck k in was.Wrecks) if (k.Floor == floor) keep.Add(new Vec3(k.X, k.Y, 0));
        NewWall = World.WallUp(Level, odd, keep);
    }

    /// <summary>What has to stay in reach: the ways in and out and what the job is about.</summary>
    private List<Vec3> Matters()
    {
        var keep = new List<Vec3> { new(Level.Spawn.X, Level.Spawn.Y, 0), new(Level.Base.X, Level.Base.Y, 0) };
        if (Level.Lift is { } lift) keep.Add(new Vec3(lift.X, lift.Y, 0));
        if (Mission.Goal is { } goal) keep.Add(goal);
        foreach (Mission.Switch s in Mission.Switches) keep.Add(s.At);
        return keep;
    }

    /// <summary>The floor in the middle of a run, for a save.</summary>
    internal SiteState Save() => World.Save(Floor) with { PapersRead = PapersRead, Mission = Mission.Save(), Spotted = new List<string>(Spotted) };

    internal void Resume(SiteState s)
    {
        World.Resume(s, Level, Setup.Before?.On(Floor)?.Blasts.Count ?? 0);
        PapersRead = s.PapersRead;
        if (PapersRead && Cabinet is { } leafed) World.Leaf(leafed);
        Spotted.UnionWith(s.Spotted);
        Mission.Load(s.Mission);
    }

    /// <summary>The rooms of it that are on the map (from the first look on).</summary>
    internal Charting? Charting { get; set; }

    /// <summary>The breakers are closed: what hangs in the water is live. A job about the breakers finds them open.</summary>
    public bool Mains { get => World.Mains; internal set => World.Mains = value; }

    /// <summary>What still stands to be done on this floor, with a box round each.</summary>
    public IEnumerable<ObjectiveMark> Marks()
    {
        foreach (ObjectiveMark m in Mission.Marks()) yield return m;
        if (Papers is { } p && !PapersRead) yield return new ObjectiveMark("DOCUMENTS", new Vec3(p.X, p.Y, p.Z), new Vec3(0.28, 0.28, MissionProps.FileSize.Z / 2 + 0.02));
    }

    /// <summary>A wall that was not there the last time, and will not be the next (truth).</summary>
    public Vec3? NewWall { get; }

    /// <summary>What a client wants out of a bunker where it went wrong. It is worth nothing to anybody else.</summary>
    public static readonly SalvageKind Recorder = new("recorder", 0, 2.0, new Vec3(0.30, 0.20, 0.16), Materials.PaintedSteel, 0);

    /// <summary>Papers with other bunkers in them lie where people worked with maps.</summary>
    private void LayPapers()
    {
        var rng = new Rng(unchecked(Level.Seed * 53 + 23));
        RoomUse[] likely = { RoomUse.Signals, RoomUse.Briefing, RoomUse.Archive, RoomUse.Control, RoomUse.Office, RoomUse.Observation, RoomUse.Laboratory, RoomUse.Guard, RoomUse.Mess, RoomUse.Barracks };
        Room? room = null;
        foreach (RoomUse use in likely)
        {
            var those = new List<Room>();
            for (int i = 0; i < Level.Rooms.Count && i < Level.Uses.Count; i++)
                if (Level.Uses[i] == use && !Level.IsSealed(Level.Rooms[i]) && i != Level.StartRoom && Level.CanWalkIn(Level.Rooms[i])) those.Add(Level.Rooms[i]);
            if (those.Count == 0) continue;
            room = those[(int)(rng.NextDouble() * those.Count)];
            PapersIn = use.ToString().ToLowerInvariant();
            break;
        }
        if (room is null) return;
        Vec2 at = Mission.FreeSpot(Level, new Vec2(room.Center.X + 0.8 * (rng.NextDouble() - 0.5), room.Center.Y + 0.8 * (rng.NextDouble() - 0.5)));
        double z = Level.Terrain.Height(at.X, at.Y);
        Papers = new Vec3(at.X, at.Y, z + MissionProps.FileSize.Z / 2);
        var foot = new Vec3(at.X, at.Y, z);
        Cabinet = World.AddWork(Work.WorkKinds.Cabinet(foot, MissionProps.Front(Level.Terrain, foot, rng.NextDouble() * Math.PI)));
        Cabinet.Key = "papers";
    }

    /// <summary>A filing cabinet with papers that tell of another bunker (null: none on this floor), and in what kind of room it is.</summary>
    public Vec3? Papers { get; private set; }
    /// <summary>The cabinet itself: its lowest drawer comes out, and the folder out of that.</summary>
    internal Work.WorkPiece? Cabinet { get; private set; }
    /// <summary>Where a hand goes through them.</summary>
    internal Vec3 Drawer => Cabinet!.World(new Vec3(0, 0.24, 0.17));
    public string PapersIn { get; private set; } = "";
    public bool PapersRead { get; internal set; }
    /// <summary>The names of the <see cref="Marks"/> a unit has had before it: from then on the operator knows exactly where they are.</summary>
    public SortedSet<string> Spotted { get; } = new(StringComparer.Ordinal);

    /// <summary>Somebody is there who can do something: its clock runs.</summary>
    public bool Peopled => World.Peopled;

    public PlaySetup Setup { get; }
    /// <summary>0 = the top one.</summary>
    public int Floor { get; }
    public BunkerLevel Level { get; }
    public World World { get; }
    public Mission Mission { get; }
}

/// <summary>One unit of the team, on whichever floor it is. Each floor it has been on keeps its own body, radio and
/// odometry for it; what it carries moves along.</summary>
public sealed class TeamUnit
{
    internal readonly Dictionary<int, IRobot> Bodies = new();

    public required UnitKind Kind { get; init; }
    public WalkerParams? Outfit { get; init; }
    /// <summary>The hopper as it goes in (null: another unit).</summary>
    public HopperParams? Hopper { get; init; }
    public LinkParams Radio { get; init; } = new();
    public required int Index { get; init; }
    /// <summary>What the operators call it (null: just what it is).</summary>
    public string? Name { get; init; }
    /// <summary>How whole it went in.</summary>
    public double Condition { get; init; } = 1;
    public required Site Site { get; set; }
    public IRobot Robot => Bodies[Site.Floor];
    public RadioLink Link => Robot.Radio!;
    /// <summary>What there is of it on a floor (null: it has not been there).</summary>
    public IRobot? On(int floor) => Bodies.GetValueOrDefault(floor);
    /// <summary>The lift under it moves: to which floor, and when it is there (its floor's clock).</summary>
    public (int To, double Done, Vec3 From)? Ride { get; internal set; }
    /// <summary>The unit it rides on (null: it goes by itself).</summary>
    public TeamUnit? Carrier { get; internal set; }
    internal double ChargedAt { get; set; }
    /// <summary>It was left behind by an earlier run (null: one of the team).</summary>
    public Wreck? Was { get; init; }
    /// <summary>Out of the bunker.</summary>
    public bool Out { get; internal set; }
    public bool Lost => !Out && ((!Robot.Armed && !(Robot.Limp is { Folds: true } && World.CanRun(Robot))) || Robot.Integrity <= 0 || Robot.Trapped);
}

/// <summary>What the lift or the way in does for a unit that stands there.</summary>
public enum LiftUse { None, Down, Up, Out }

/// <summary>
/// One run into a bunker with up to four units: its floors (made when first reached), rides between them, what was
/// brought out, and how it ended. No engine, no operator's view: the game asks and shows.
/// </summary>
public sealed partial class Expedition
{
    /// <summary>The lift takes this long [s].</summary>
    public const double RideTime = 5;
    private const int RngSeed = 4242, TofRngSeed = 5150, LinkRngSeed = 777, CameraRngSeed = 6060, LaserRngSeed = 3030, LidarRngSeed = 8080, InstrumentRngSeed = 9091;

    private readonly Site?[] _sites;
    private readonly List<TeamUnit> _team = new();
    private readonly List<TeamUnit> _wrecks = new();
    private readonly List<SalvageKind> _hauled = new();

    public Expedition(PlaySetup setup)
    {
        Setup = setup;
        _sites = new Site?[Math.Max(1, setup.Floors)];
        foreach (Crew c in setup.Team) _team.Add(new TeamUnit { Kind = c.Unit, Outfit = setup.OutfitOf(c), Hopper = setup.HopperOf(c), Radio = setup.RadioOf(c), Condition = c.Condition, Name = c.Name, Index = _team.Count, Site = At(0) });
        Stock = setup.Stock;
        foreach (TeamUnit u in _team) { Enter(u, At(0)); Issue(u); }
        for (int i = 0; i < _team.Count; i++) if (setup.Team[i].On is int on) TakeOn(_team[on], _team[i], quietly: true);
    }

    public PlaySetup Setup { get; }
    public int Floors => _sites.Length;
    public IReadOnlyList<Site?> Sites => _sites;
    public IReadOnlyList<TeamUnit> Team => _team;
    /// <summary>What the units still in there have in their baskets.</summary>
    public (int Items, double Value) Loaded
    {
        get
        {
            (int n, double v) = (0, 0);
            foreach (TeamUnit u in _team) if (!u.Out && !u.Lost && u.Robot is WalkerRobot w) (n, v) = (n + w.Basket.Count, v + w.CarriedValue);
            return (n, v);
        }
    }

    /// <summary>Salvage brought to the way in.</summary>
    public IReadOnlyList<SalvageKind> Hauled => _hauled;
    public double HauledValue { get { double v = 0; foreach (SalvageKind k in _hauled) v += k.Value; return v; } }
    /// <summary>The target on the last floor is done.</summary>
    public bool GoalMet { get; private set; }
    /// <summary>Deepest floor reached.</summary>
    public int Deepest { get; private set; }
    public MissionResult Result { get; private set; }
    public string? FailReason { get; private set; }

    /// <summary>Somebody can sweep the cabinet with a laser or a lidar.</summary>
    private bool Laser { get { foreach (Crew c in Setup.Team) if (Setup.Sweeps(c)) return true; return false; } }

    public Site At(int floor)
    {
        if (_sites[floor] is { } there) return there;
        Site site = _sites[floor] = new Site(Setup, floor, Laser, Setup.Unit.Walker && !Setup.LaserOn(Setup.Team[0]) ? "lidar" : "laser");
        (site.World.Untaught, site.World.ByHand) = (Untaught, ByHand);
        site.World.Storey = floor;
        site.LayNotes();
        foreach (LaidNote note in site.Notes)
            if (note.On is { } body) site.World.AddLetter(body, () => { if (!note.Read) Take(site, note); });
        site.Cabinet?.OnOutOf(p => { if (p.Role == Work.PartRole.Paper && !site.PapersRead) Scan(site); });
        if (floor == 0) site.World.LineSource = new Vec3(site.Level.Base.X, site.Level.Base.Y, 0);
        site.World.HangLines(LineOf);
        // (a letter was read just now on another floor)
        double left = 0;
        foreach (Site? o in _sites) if (o is not null) left = Math.Max(left, o.World.HushUntil - o.World.Time);
        if (left > 0) site.World.Hush(left);
        if (Setup.Before is { } was)
            foreach (Wreck w in was.Wrecks)
            {
                if (w.Floor != floor) continue;
                UnitKind? kind = null;
                foreach (UnitKind k in Setup.Kinds) if (k.Name == w.Unit.Unit) kind = k;
                if (kind is null) continue; // (its design is gone from the workshop: it stays where it is)
                var crew = new Crew(kind, w.Unit.Pack ?? Pack.Empty) { Tune = w.Unit.Tune ?? Tune.None };
                var u = new TeamUnit { Kind = kind, Outfit = Setup.OutfitOf(crew), Hopper = Setup.HopperOf(crew), Radio = Setup.RadioOf(crew), Index = -1 - _wrecks.Count, Site = site, Was = w, Name = w.Unit.Name };
                _wrecks.Add(u);
                Lay(u, site, new Vec2(w.X, w.Y), w.Yaw);
            }
        if (site.Mission is { Kind: JobKind.Recover, Goal: { } spot } m)
        {
            var rng = new Rng(unchecked(site.Level.Seed * 61 + Setup.Job));
            UnitKind[] kinds = { UnitKind.Quadruped, UnitKind.Rover, UnitKind.Hexapod, UnitKind.Biped };
            UnitKind kind = kinds[(int)(rng.NextDouble() * kinds.Length)];
            double yaw = rng.NextDouble() * Math.Tau;
            var owned = new Owned(kind.Name, 0.1) { Name = $"unit {(char)('A' + (int)(rng.NextDouble() * 26))}{100 + (int)(rng.NextDouble() * 900)}" };
            var u = new TeamUnit { Kind = kind, Outfit = kind.Design, Radio = Setup.RadioOf(kind), Index = -1 - _wrecks.Count, Site = site, Name = owned.Name, Was = new Wreck(owned, floor, spot.X, spot.Y, yaw, Foreign: true) };
            _wrecks.Add(u);
            Lay(u, site, new Vec2(spot.X, spot.Y), yaw);
        }
        return site;
    }

    /// <summary>A switch the unit stands at that is still open.</summary>
    public Mission.Switch? SwitchBy(TeamUnit u)
    {
        if (u.Lost || u.Robot.Fallen) return null;
        foreach (Mission.Switch s in u.Site.Mission.Switches)
            if (!s.On && MathUtil.Hypot(u.Robot.Position.X - s.At.X, u.Robot.Position.Y - s.At.Y) < Mission.SwitchReach) return s;
        return null;
    }

    /// <summary>The unit stands at the transmitter the job is about.</summary>
    public bool AtSource(TeamUnit u) => u.Site.Mission is { Kind: JobKind.Signal, Final: true, Traced: false, Goal: { } g } && !u.Lost && !u.Robot.Fallen && MathUtil.Hypot(u.Robot.Position.X - g.X, u.Robot.Position.Y - g.Y) < Mission.SourceReach;

    /// <summary>It has a look at what sends.</summary>
    public string Trace(TeamUnit u)
    {
        if (!AtSource(u)) return "No signal source in reach";
        Site site = u.Site;
        site.Mission.Traced = true;
        site.World.Report(new WorldEvent(site.World.Time, "papers", site.Mission.Goal!.Value));
        return $"Source identified. {site.Mission.Source}";
    }

    /// <summary>The box of the tech tree whose drawings were found in this run (null: none).</summary>
    public string? Archived => _sites[Setup.TargetFloor] is { Mission.ArchiveRead: true } ? Setup.Archive : null;

    /// <summary>The unit sets about the lever with its arm; without one it cannot. With the last one the current is on
    /// and nothing sleeps any more.</summary>
    public string Throw(TeamUnit u)
    {
        if (SwitchBy(u) is not { } s) return "No breaker in reach";
        if (u.Robot is not WalkerRobot { Params.Loadout.Arm: { } arm } w) return "ARM not fitted";
        if (!arm.Has(Work.HandTool.Gripper)) return "ARM: no gripper on this one";
        if (w.Towing is not null) return "ARM holds the tow. Release it first";
        // (by itself it feels its way: whoever leads it is quicker, and can be quieter)
        return u.Site.World.Operate(w, "breaker", "closing breaker", s.Grip, 2 * arm.Turn, () =>
        {
            if (s.On) return "Breaker already closed";
            s.On = true;
            u.Site.World.Noise(s.At, 14);
            return Closed(u.Site, s);
        });
    }

    /// <summary>The operator takes the arm themselves: from where the unit stands, with its breaker or whatever is before it.</summary>
    public string Lead(TeamUnit u)
    {
        if (u.Robot is not WalkerRobot { Params.Loadout.Arm: not null } w) return "ARM not fitted";
        Vec3? to = null;
        double near = 0.9;
        foreach (Mission.Switch s in u.Site.Mission.Switches)
            if ((s.On && s.Lever.Params.Latches, MathUtil.Hypot(w.Position.X - s.At.X, w.Position.Y - s.At.Y)) is (false, var d) && d < near) (near, to) = (d, s.Lever.Pin);
        World world = u.Site.World;
        Work.WorkPiece? piece = world.WorkBefore(w, near + 0.35);
        // (a saw works on the wall it stands before, not on something further along it)
        if (w.Hand is null && world.WallBefore(w) is { } wall && (piece is null || MathUtil.Hypot(piece.At.X - w.Position.X, piece.At.Y - w.Position.Y) > (wall.At with { Z = w.Position.Z } - w.Position).Length + 0.35)) piece = world.StartOn(w);
        if (w.Hand is null && PropFirst(world, w, piece?.Nearest(w.Position)) is { } prop) to = prop.Face;
        else if (piece is not null) to = piece.Nearest(w.Position);
        return world.Lead(w, to);
    }

    /// <summary>What can be cut up before a unit, unless something else to work on is as near.</summary>
    private static PropSpot? PropFirst(World world, WalkerRobot w, Vec3? other)
    {
        if (world.PropBefore(w) is not { } f) return null;
        double Far(Vec3 p) => MathUtil.Hypot(p.X - w.Position.X, p.Y - w.Position.Y);
        return other is { } o && Far(o) < Far(f.Face) + 0.10 ? null : f;
    }

    /// <summary>What there is before a unit for its arm to work on (null: nothing), and how far its operator has practised it.</summary>
    public string? WorkBy(TeamUnit u)
    {
        if (u.Robot is not WalkerRobot w) return null;
        string name, kind;
        Work.WorkPiece? p = u.Site.World.WorkBefore(w, 1.25);
        WallSpot? wall = p is null ? u.Site.World.WallBefore(w) : null;
        if (PropFirst(u.Site.World, w, p?.Nearest(w.Position) ?? wall?.Face) is { } f)
        {
            if (f.TooClose) return $"{f.Name}: too close for the saw, back off";
            if (u.Site.World.DangerBefore(w)) return $"{f.Name}: will explode if cut";
            (name, kind) = (f.Name, "furniture");
        }
        else if (p is not null) (name, kind) = (p.Name, p.Kind);
        else if (wall is not null)
        {
            // (what is behind it only its scanner knows)
            bool scans = w.Params.Loadout.Has(Robots.Payloads.InstrumentKind.WallRadar);
            if (scans && wall.Blind) return "concrete wall, solid rock behind";
            (name, kind) = (scans ? $"concrete wall, {wall.Thick * 100:F0} cm" : "concrete wall", "wall");
        }
        else return u.Site.World.AtWall(w) ? "wall: 1 m of it must be clear" : null;
        return Untaught(kind) is { } still ? $"{name}, practice {Math.Min(still.Done, still.Of)}/{still.Of}" : name;
    }

    // ---------------------------------------------------------------- what arms do by themselves

    /// <summary>What was done by hand on this run, by its kind.</summary>
    public SortedDictionary<string, int> Practised { get; } = new(StringComparer.Ordinal);

    /// <summary>The arms cannot do this by themselves yet (null: they can): how often it was done by hand, of how many times.</summary>
    public (int Done, int Of)? Untaught(string kind)
    {
        if (Setup.Practice is not { } before || Firmware.Find(kind) is not { } f) return null;
        foreach (string k in Setup.Taught) if (k == kind) return null;
        return ((before.TryGetValue(kind, out int was) ? was : 0) + (Practised.TryGetValue(kind, out int now) ? now : 0), f.Times);
    }

    /// <summary>Somebody has done it by hand from beginning to end.</summary>
    /// <returns>What there is to say about it.</returns>
    private string? ByHand(string kind)
    {
        if (Setup.Practice is null || Firmware.Find(kind) is not { } f) return null;
        Practised[kind] = (Practised.TryGetValue(kind, out int n) ? n : 0) + 1;
        if (Untaught(kind) is not { } still) return null;
        return still.Done >= still.Of ? $"Firmware on offer in the depot: {f.Name}" : $"Done by hand {still.Done}/{still.Of}: {f.Name}";
    }

    /// <summary>A hand has brought a lever to one of its ends.</summary>
    internal static void Thrown(Site site, Mission.Switch s, bool on, double loud)
    {
        string said = on ? Closed(site, s) : "Breaker open";
        if (!on) site.World.Report(new WorldEvent(site.World.Time, "switch", s.At));
        foreach (IRobot r in site.World.Units)
        {
            if (r is not WalkerRobot { Hand: { } h } w || (h.Tip - s.Lever.Pin).Length > 0.6) continue;
            w.ArmReport = said + (loud < 0.15 ? ". Quiet" : "");
            if (site.Mission.Thrown(s, on, loud, site.World.Time, h.Started + h.Params.Unfold)) w.ArmReport += ". Best time";
        }
    }

    private static string Closed(Site site, Mission.Switch s)
    {
        World w = site.World;
        w.Report(new WorldEvent(w.Time, "switch", s.At));
        if (site.Mission.Kind == JobKind.Lab) return "Breaker closed";
        if (!site.Mission.Switches.TrueForAll(o => o.On)) return "Breaker closed. 1 remaining";
        site.Mains = true;
        w.Report(new WorldEvent(w.Time, "power", s.At));
        w.Unrest?.Wake(80);
        bool wet = false;
        foreach (Hazard h in site.Level.Hazards) wet |= h.Kind == HazardKind.LiveWater;
        return "Mains restored. Everything on this level heard it" + (wet ? ". Standing water is live" : "");
    }

    /// <summary>What stands to be done on a floor, with a box round each: the job's things, a unit to be fetched, and the way there
    /// or back.</summary>
    public List<ObjectiveMark> Marks(Site site)
    {
        var l = new List<ObjectiveMark>(site.Marks());
        Mission m = site.Mission;
        BunkerLevel level = site.Level;
        ObjectiveMark Stand(string name, Vec2 at) => new(name, new Vec3(at.X, at.Y, level.Terrain.Height(at.X, at.Y) + 0.4), new Vec3(0.7, 0.7, 0.4));
        if (m is { Final: true, GoalMet: false })
        {
            if (m.Kind == JobKind.BlackBox)
                for (int i = 0; i < site.World.Salvage.Count; i++)
                    if (site.World.Salvage[i].Kind == Site.Recorder && !site.World.Taken(i)) l.Add(new ObjectiveMark("RECORDER", site.World.Salvage[i].At, Site.Recorder.Size * 0.5 + new Vec3(0.05, 0.05, 0.05)));
            if (m.Kind == JobKind.Recover && _wrecks.Find(u => u.Was is { Foreign: true } && !u.Out && ReferenceEquals(u.Site, site)) is { } lost && !_team.Exists(u => !u.Out && ReferenceEquals(Towed(u), lost)))
                l.Add(new ObjectiveMark("UNIT", lost.Robot.Position, new Vec3(0.3, 0.3, 0.2)));
        }
        if (!GoalMet && site.Floor < Setup.TargetFloor && level.Lift is { } down) l.Add(Stand("LIFT DOWN", down));
        if (GoalMet && Setup.Return) l.Add(Stand(site.Floor > 0 ? "LIFT UP" : "ENTRY", level.Base));
        return l;
    }

    /// <summary>How far off a thing may be from where the client says it is [m].</summary>
    public const double Presumed = 4.5;
    /// <summary>From how far a unit knows a thing of the job for what it is [m]: by its dToF or lidar, and by its camera.</summary>
    public const double KnowsAt = 2.5, SeesAt = 6;

    /// <summary>What the operator is told of the <see cref="Marks"/>: what no unit has seen yet is somewhere in a circle, and not in the
    /// middle of it. The way in, the lifts and a transmitter that was tracked down are where they are.</summary>
    public List<ObjectiveMark> Told(Site site)
    {
        List<ObjectiveMark> l = Marks(site);
        for (int i = 0; i < l.Count; i++)
        {
            ObjectiveMark m = l[i];
            if (m.Rough || Certain(m) || site.Spotted.Contains(m.Name)) continue;
            int seed = unchecked(Setup.Seed * 92821 + Setup.Job * 131 + site.Floor * 17);
            foreach (char c in m.Name) seed = unchecked(seed * 31 + c);
            var rng = new Rng(seed);
            double a = rng.NextDouble() * Math.Tau, r = (0.35 + 0.5 * rng.NextDouble()) * Presumed;
            l[i] = m with { Center = m.Center + new Vec3(r * Math.Cos(a), r * Math.Sin(a), 0), Yaw = 0, Area = Presumed };
        }
        return l;
    }

    private static bool Certain(ObjectiveMark m) => m.Name is "LIFT DOWN" or "LIFT UP" or "ENTRY" or "SOURCE";

    /// <summary>What of the job stands in plain sight of a unit that can say so.</summary>
    private void Spot(Site site)
    {
        foreach (ObjectiveMark m in Marks(site))
        {
            if (m.Rough || Certain(m) || site.Spotted.Contains(m.Name)) continue;
            foreach (TeamUnit u in _team)
                if (!u.Out && !u.Lost && u.Carrier is null && ReferenceEquals(u.Site, site) && Sees(u, m)) { site.Spotted.Add(m.Name); break; }
        }
    }

    private static bool Sees(TeamUnit u, ObjectiveMark m)
    {
        IRobot r = u.Robot;
        World w = u.Site.World;
        if (!r.Armed || r.Limp is { Asleep: true } || w.Time - u.Link.LastAckTime > 0.5) return false;
        Vec3 eye = r.Position + new Vec3(0, 0, 0.08), to = m.Center - eye;
        double far = to.Length, off = Math.Abs(Math.IEEERemainder(Math.Atan2(to.Y, to.X) - r.Attitude.Yaw, Math.Tau));
        bool ahead = off < 0.5 || far < 0.6;
        if (far > SeesAt || !(ahead && (far < KnowsAt || r.Camera is not null) || far < KnowsAt && r is WalkerRobot { Lidar: not null } && r.Limp is null)) return false;
        if (w.Hazards is { } air && air.Smoke(eye, m.Center) > 1.5) return false;
        // furniture may hide a part of it: two of seven points on it are enough
        Mat3 turn = Mat3.FromYawPitchRoll(m.Yaw, 0, 0);
        Vec3 h = m.Half * 0.8;
        int clear = 0;
        foreach (Vec3 p in new[] { default, new Vec3(0, 0, h.Z), new(0, 0, -h.Z), new(h.X, 0, 0), new(-h.X, 0, 0), new(0, h.Y, 0), new(0, -h.Y, 0) })
        {
            Vec3 way = m.Center + turn * p - eye;
            double d = way.Length;
            // (what the ray ends on has to be the thing itself: its own box starts at most this far before the point)
            if (d < 0.3 || w.Terrain.RayAll(eye, way * (1 / d), d, null) is not { } hit || Inside(eye + way * (hit.T / d))) clear++;
        }
        return clear >= 2;

        bool Inside(Vec3 p)
        {
            Vec3 o = turn.TransposeMultiply(p - m.Center);
            return Math.Abs(o.X) < m.Half.X + 0.06 && Math.Abs(o.Y) < m.Half.Y + 0.06 && Math.Abs(o.Z) < m.Half.Z + 0.06;
        }
    }

    /// <summary>A wreck's body on a floor.</summary>
    private static void Lay(TeamUnit u, Site site, Vec2 at, double yaw)
    {
        u.Site = site;
        if (u.Bodies.TryGetValue(site.Floor, out IRobot? body)) site.World.Return(body);
        else u.Bodies[site.Floor] = site.World.LayDown(u.Outfit, u.Hopper, new Rng(RngSeed - 31 * u.Index + 101 * site.Floor), at, yaw);
    }

    /// <summary>What lies about from earlier runs on the floors seen so far.</summary>
    public IReadOnlyList<TeamUnit> Wrecks => _wrecks;

    /// <summary>Puts the unit on a floor: where it stood when it left it, or at the way in.</summary>
    private void Enter(TeamUnit u, Site site)
    {
        BunkerLevel level = site.Level;
        IRobot? before = u.Bodies.Count > 0 ? u.Robot : null;
        Site from = u.Site;
        u.Site = site;
        Deepest = Math.Max(Deepest, site.Floor);
        if (u.Bodies.TryGetValue(site.Floor, out IRobot? body)) site.World.Return(body);
        else
        {
            body = Make(u, site, u.Index == 0 ? level.Spawn : Beside(site));
            if (before is null)
            {
                double whole = u.Condition;
                if (whole < 1) body.Hurt((1 - whole) * (body is WalkerRobot b ? b.Params.Toughness : u.Hopper?.Toughness ?? 1));
            }
            body.Configure(Setup.Thrifty(body.Modules));
            if (before is null && body is WalkerRobot fresh) Spools(fresh, site);
        }
        if (before is not null && !ReferenceEquals(before, body)) Carry(before, body);
        if (before is WalkerRobot old && body is WalkerRobot now && !ReferenceEquals(old, now)) site.World.BringLines(from.World, old, now, site.Floor > from.Floor, new Vec3(level.Base.X, level.Base.Y, 0));
    }

    /// <summary>The spools a unit comes with. They begin at the entry; with a reconnector only when none of the kind lies there yet: then
    /// it is the operator's to say what this one is for.</summary>
    private static void Spools(WalkerRobot w, Site site)
    {
        Robots.Payloads.Loadout l = w.Params.Loadout;
        void Fit(Robots.Payloads.LineKind k, double? length)
        {
            if (length is not { } m) return;
            World.FitLine(w, k, m);
            if (site.World.LineSource is { } entry && !(l.Reconnector && site.World.AnyLine(k))) site.World.TieLine(w, k, entry);
        }
        Fit(Robots.Payloads.LineKind.Fibre, l.Fibre?.Length);
        Fit(Robots.Payloads.LineKind.Power, l.Cable?.Length);
    }

    private Robots.Payloads.Line? LineOf(int id)
    {
        foreach (Site? s in _sites) if (s is not null) foreach (Robots.Payloads.Line l in s.World.Lines) if (l.Id == id) return l;
        return null;
    }

    /// <summary>The unit's body on a floor it has not been on, with a radio of that floor.</summary>
    private IRobot Make(TeamUnit u, Site site, Vec2 at)
    {
        // several units and floors: streams of their own
        int k = 1009 * u.Index + 101 * site.Floor;
        BunkerLevel level = site.Level;
        IRobot body;
        if (u.Outfit is { } design)
        {
            WalkerRobot w = site.World.AddWalker(design with { RetraceOnLinkLoss = true }, new Rng(RngSeed + k), at, tofRng: new Rng(TofRngSeed + k), cameraRng: design.HasCamera ? new Rng(CameraRngSeed + k) : null,
                lidarRng: design.HasLidar ? new Rng(LidarRngSeed + k) : null, instrumentRng: new Rng(InstrumentRngSeed + k), laserRng: design.HasLaser ? new Rng(LaserRngSeed + k) : null);
            site.World.FitRadio(w, u.Radio, new Rng(LinkRngSeed + k), level.Base, PlaySetup.ShaftLoss(site.Floor));
            body = w;
        }
        else
        {
            HopperParams p = u.Hopper! with { AssistFacesTarget = true, RetraceOnLinkLoss = true };
            Hopper h = site.World.AddHopper(p, new Rng(RngSeed + k), at, tofRng: new Rng(TofRngSeed + k),
                cameraRng: p.HasCamera ? new Rng(CameraRngSeed + k) : null, laserRng: p.HasLaser ? new Rng(LaserRngSeed + k) : null, instrumentRng: new Rng(InstrumentRngSeed + k));
            site.World.FitRadio(h, u.Radio, new Rng(LinkRngSeed + k), level.Base, PlaySetup.ShaftLoss(site.Floor));
            body = h;
        }
        return u.Bodies[site.Floor] = body;
    }

    /// <summary>A free spot next to the way in for the units after the first.</summary>
    private static Vec2 Beside(Site site)
    {
        Vec2 c = site.Level.Spawn;
        Terrain t = site.Level.Terrain;
        for (double r = 0.65; r < 2.8; r += 0.12)
            for (int k = 0; k < 16; k++)
            {
                double a = k * Math.Tau / 16;
                var p = new Vec2(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a));
                bool free = true;
                foreach (IRobot o in site.World.Units) free &= MathUtil.Hypot(o.Position.X - p.X, o.Position.Y - p.Y) > 0.62;
                for (double x = -0.27; x < 0.28 && free; x += 0.09)
                    for (double y = -0.27; y < 0.28 && free; y += 0.09)
                        free = Math.Abs(t.Height(p.X + x, p.Y + y)) < 0.04 && !t.SolidAt(new Vec3(p.X + x, p.Y + y, 0.07)) && !t.SolidAt(new Vec3(p.X + x, p.Y + y, 0.25));
                if (free) return p;
            }
        return c + new Vec2(0.6, 0);
    }

    /// <summary>What a unit has on it goes with it to another floor.</summary>
    private static void Carry(IRobot from, IRobot to)
    {
        to.Battery.Set(from.Battery.Soc);
        if (from.Radio is { } a && to.Radio is { } b) b.Stock(a.RelaysLeft);
        to.Configure(from.Modules);
        if (from is WalkerRobot f && to is WalkerRobot t) t.TakeOver(f);
        else if (to is Hopper h)
        {
            if (h.Integrity > from.Integrity) h.Hurt(h.Integrity - from.Integrity); else h.Mend(from.Integrity - h.Integrity);
            if (from is Hopper { Broken: true }) h.Break();
        }
        // it left as a wreck and was repaired meanwhile
        if (to.Limp is not null && World.CanRun(from))
            to.PutDown(new Vec2(to.Position.X, to.Position.Y), to.Attitude.Yaw, to is WalkerRobot b2 ? b2.Estimator.Position : to.Position, to is WalkerRobot b3 ? b3.Estimator.Attitude.Yaw : to.Attitude.Yaw);
    }

    /// <summary>What the place a unit stands on offers.</summary>
    public LiftUse Offers(TeamUnit u)
    {
        BunkerLevel l = u.Site.Level;
        Vec3 p = u.Robot.Position;
        double To(Vec2 c) => MathUtil.Hypot(p.X - c.X, p.Y - c.Y);
        if (l.Lift is { } lift && To(lift) < LiftPlanner.Reach && GoesBelow(u.Site.Floor)) return LiftUse.Down;
        if (Math.Min(To(l.Spawn), To(l.Base)) < 0.9) return u.Site.Floor > 0 ? LiftUse.Up : LiftUse.Out;
        return LiftUse.None;
    }

    /// <summary>Whether a unit stands with its nose to the grate behind the outer gate.</summary>
    public static bool AtGrate(TeamUnit u)
    {
        if (u.Site.Level.Gate is not { } g) return false;
        Vec3 p = u.Robot.Position;
        var d = new Vec2(p.X - g.At.X, p.Y - g.At.Y);
        return Math.Abs(d.X * g.Right.X + d.Y * g.Right.Y) < Looks.Entrance.HoleHalf && d.X * g.In.X + d.Y * g.In.Y is > -0.6 and < 0.12;
    }

    /// <summary>Whether the lift goes on down from this floor: to the target it does, further only once that is done, or where
    /// somebody has been before.</summary>
    public bool GoesBelow(int floor) => floor < Setup.TargetFloor || GoalMet || floor + 1 < (Setup.Before?.Reached ?? 0);

    /// <summary>The unit <paramref name="u"/> has on its strap: one of the team or a wreck.</summary>
    public TeamUnit? Towed(TeamUnit u)
    {
        if (u.Robot is not WalkerRobot { Towing: { } o }) return null;
        bool It(TeamUnit t) => !t.Out && ReferenceEquals(t.Site, u.Site) && ReferenceEquals(t.Robot, o);
        return _team.Find(It) ?? _wrecks.Find(It);
    }

    /// <summary>A unit this near can go through the papers [m].</summary>
    public const double PapersReach = 0.9;
    private readonly List<int> _read = new();
    /// <summary>Floors whose papers were read in this run.</summary>
    public IReadOnlyList<int> Read => _read;

    public bool CanRead(TeamUnit u) => u.Site.Papers is { } p && !u.Site.PapersRead && !u.Lost && !u.Robot.Fallen && MathUtil.Hypot(u.Robot.Position.X - p.X, u.Robot.Position.Y - p.Y) < PapersReach;

    /// <summary>The unit's camera and dToF go through the papers it stands at.</summary>
    public string ReadPapers(TeamUnit u)
    {
        if (!CanRead(u)) return "No documents in reach";
        Site site = u.Site;
        if (u.Robot is WalkerRobot { Params.Loadout.Arm: { } arm, Towing: null } w)
            return site.World.Operate(w, "documents", "leafing through documents", site.Drawer, arm.Turn, () => site.PapersRead ? "Documents already scanned" : Scan(site));
        return Scan(site);
    }

    private string Scan(Site site)
    {
        site.PapersRead = true;
        site.World.Leaf(site.Cabinet!);
        _read.Add(site.Floor);
        site.World.Report(new WorldEvent(site.World.Time, "papers", site.Papers!.Value));
        return "Documents scanned. New site located";
    }

    /// <summary>The place as this run leaves it. <paramref name="owned"/>: what the depot knows of each of the team.</summary>
    public PlaceState Keep(PlaceState was, Func<TeamUnit, Owned> owned, Func<Site, double>? mapped = null)
    {
        var floors = new List<FloorState>();
        for (int i = 0; i < _sites.Length; i++)
        {
            FloorState? before = was.On(i);
            if (_sites[i] is { } s) floors.Add(s.World.Keep(i) with { Read = s.PapersRead, Mapped = Math.Round(Math.Max(before?.Mapped ?? 0, mapped?.Invoke(s) ?? 0), 1) });
            else if (before is not null) floors.Add(before);
        }
        var wrecks = new List<Wreck>();
        var met = new List<TeamUnit>();
        void Leave(TeamUnit u, Owned o, bool foreign)
        {
            Vec3 p = (u.Carrier ?? u).Robot.Position;
            wrecks.Add(new Wreck(o, u.Site.Floor, Math.Round(p.X, 2), Math.Round(p.Y, 2), Math.Round(u.Robot.Attitude.Yaw, 2), foreign));
        }
        foreach (Wreck w in was.Wrecks)
        {
            // (not by reference: after a save was loaded the run and the career each have their own copy)
            TeamUnit? body = _wrecks.Find(u => u.Was!.Is(w) && !met.Contains(u));
            if (body is not null) met.Add(body);
            if (body is null) wrecks.Add(w);
            else if (!body.Out) Leave(body, w.Unit, false);
        }
        foreach (TeamUnit u in _team) if (!u.Out) Leave(u, owned(u), false);
        return was with { Fate = was.Runs > 0 ? was.Fate : Setup.Fate, Runs = was.Runs + 1, Reached = Math.Max(was.Reached, Deepest + 1), Done = was.Done + (GoalMet ? 1 : 0), Floors = floors, Wrecks = wrecks,
            Letters = Plot.After(was, Setup.Notes, _noted, Setup.TargetFloor) };
    }

    private double _outAsked = -99;

    /// <summary>The operator uses the lift, or the way in: there finds are handed over and the pack is changed; again
    /// within 5 s pulls the unit out.</summary>
    public string Use(TeamUnit u)
    {
        if (u.Carrier is not null) return "Docked. Carrier in control";
        if (u.Ride is not null) return "Lift in motion";
        double now = u.Site.World.Time;
        if (u.Lost || u.Robot.Fallen) return "Unit unable";
        switch (Offers(u))
        {
            case LiftUse.None when u.Site.Level.Lift is { } l && !GoesBelow(u.Site.Floor) && MathUtil.Hypot(u.Robot.Position.X - l.X, u.Robot.Position.Y - l.Y) < LiftPlanner.Reach:
                return "Lift locked below this level. Objective first";
            case LiftUse.None: return u.Site.Level.Lift is null ? "Not at entry" : "Not on lift, not at entry";
            case LiftUse.Out:
                if (now - _outAsked < 5)
                {
                    TeamUnit? towed = Towed(u);
                    List<TeamUnit> with = AtEntry(u, leaving: true);
                    if (towed is not null) with.Remove(towed);
                    u.Out = true;
                    u.Site.World.LayLines(u.Robot);
                    u.Site.World.Leave(u.Robot);
                    foreach (TeamUnit s in Aboard(u)) (s.Out, s.Carrier) = (true, null);
                    if (towed is not null)
                    {
                        HandOver(towed);
                    }
                    string also = "";
                    foreach (TeamUnit w in with)
                    {
                        HandOver(w);
                        also += $"{w.Name ?? w.Kind.Name} handed over at entry. ";
                    }
                    bool more = _team.Exists(o => !o.Out && !o.Lost);
                    if (!more) End();
                    return also + (towed is not null ? $"{u.Kind.Code} extracted, {(towed.Was is { } wreck ? wreck.Unit.Name ?? "wreck" : towed.Kind.Name.ToLowerInvariant())} in tow" : $"{u.Kind.Code} extracted");
                }
                _outAsked = now;
                int n = Unload(u);
                u.Robot.Battery.Set(1);
                int relays = u.Link.Restock();
                bool armed = u.Robot is WalkerRobot gun && (Stock is null || u.Kind.AsBuilt ? gun.Rearm() : gun.Rearm(Take));
                string got = "";
                foreach (TeamUnit w in AtEntry(u))
                {
                    // somebody takes it off the strap there, or picks it up
                    HandOver(w);
                    got += $"{w.Name ?? w.Kind.Name} handed over at entry. ";
                }
                return got + (n > 0 ? $"{n} item{(n == 1 ? "" : "s")} delivered, total {HauledValue:F0}. " : "") + (relays > 0 ? $"{relays} relay{(relays == 1 ? "" : "s")} restocked. " : "") + (armed ? "Battery swapped, ammunition restocked. " : "Battery swapped. ") + (Stock is not null && u.Robot is WalkerRobot { Lacks: true } ? "Stores have no more ammunition. " : "") + "U again to extract";
            default:
                int to = u.Site.Floor + (Offers(u) == LiftUse.Down ? 1 : -1);
                u.Ride = (to, now + RideTime, u.Robot.Position);
                Clank(u.Site.World, u.Robot.Position);
                return $"Lift to level {to + 1}. Hold position";
        }
    }

    /// <summary>From the way in somebody fetches what lies this near to it [m].</summary>
    private const double FetchReach = 2;

    /// <summary>What <paramref name="u"/> hands over at the way in: the wreck on its strap, and whatever lies there and does not
    /// get up again, a wreck or one of the team. When it is <paramref name="leaving"/> those that lie there folded go too; who stands
    /// there on its feet stays in the operator's hands.</summary>
    private List<TeamUnit> AtEntry(TeamUnit u, bool leaving = false)
    {
        var l = new List<TeamUnit>();
        TeamUnit? towed = Towed(u);
        BunkerLevel level = u.Site.Level;
        void Look(TeamUnit o)
        {
            if (o.Out || ReferenceEquals(o, u) || o.Carrier is not null || !ReferenceEquals(o.Site, u.Site)) return;
            if (ReferenceEquals(o, towed)) { if (o.Was is not null) l.Add(o); return; } // (one of the team goes out with it)
            if (!(o.Lost || leaving && o.Robot.Limp is { Folds: true }) || o.Robot.Trapped || o.Robot.Limp?.By is not null || o.Ride is not null) return;
            Vec3 p = o.Robot.Position;
            if (Math.Min(MathUtil.Hypot(p.X - level.Spawn.X, p.Y - level.Spawn.Y), MathUtil.Hypot(p.X - level.Base.X, p.Y - level.Base.Y)) < FetchReach) l.Add(o);
        }
        foreach (TeamUnit o in _wrecks) Look(o);
        foreach (TeamUnit o in _team) Look(o);
        return l;
    }

    private void HandOver(TeamUnit u)
    {
        Unload(u);
        u.Site.World.LayLines(u.Robot);
        u.Site.World.Leave(u.Robot);
        u.Out = true;
        foreach (TeamUnit s in Aboard(u)) (s.Out, s.Carrier) = (true, null);
        if (u.Was is { Foreign: true }) Deliver(JobKind.Recover);
    }

    private void Deliver(JobKind what)
    {
        if (_sites[Setup.TargetFloor] is { } s && s.Mission.Kind == what) s.Mission.Handed = true;
    }

    private int Unload(TeamUnit u)
    {
        if (u.Robot is not WalkerRobot w) return 0;
        int n = w.Basket.Count;
        _hauled.AddRange(w.Basket);
        if (w.Basket.Contains(Site.Recorder)) Deliver(JobKind.BlackBox);
        w.Basket.Clear();
        return n;
    }

    /// <summary>A freight lift is not quiet.</summary>
    private static void Clank(World w, Vec3 at)
    {
        w.Report(new WorldEvent(w.Time, "lift", at));
        w.Noise(at, 9);
    }

    /// <summary>Moves the lifts (call often).</summary>
    /// <returns>The unit that has just come to another floor, if any.</returns>
    public TeamUnit? Step()
    {
        foreach (TeamUnit u in _team)
        {
            if (u.Lost && Aboard(u).Count > 0) { u.Ride = null; SetDown(u); }
            else Ride(u);
        }
        foreach (TeamUnit u in _team)
        {
            if (u.Ride is not var (to, done, from) || u.Out) continue;
            if ((u.Robot.Position - from).Length > 0.45) { u.Ride = null; continue; }
            if (u.Site.World.Time < done) continue;
            u.Ride = null;
            TeamUnit? towed = Towed(u);
            World from0 = u.Site.World;
            from0.Leave(u.Robot);
            if (towed is not null) from0.Leave(towed.Robot);
            Enter(u, At(to));
            BringAlong(u);
            if (towed is not null)
            {
                if (towed.Was is null) Enter(towed, u.Site);
                else Lay(towed, u.Site, new Vec2(u.Robot.Position.X, u.Robot.Position.Y), u.Robot.Attitude.Yaw);
                u.Site.World.Hitch((WalkerRobot)u.Robot, towed.Robot, behind: true);
            }
            Clank(u.Site.World, u.Robot.Position);
            return u;
        }
        return null;
    }

    private string? _news;
    /// <summary>Something that went well, once: for the log.</summary>
    public string? TakeNews()
    {
        string? n = _news;
        _news = null;
        return n;
    }

    /// <summary>Checks how the run stands (a few times a second); <paramref name="seen"/>: what the base station has of
    /// a floor.</summary>
    public void Check(Func<Site, MissionEvidence> seen)
    {
        if (Result != MissionResult.Running) return;
        foreach (Site? s in _sites)
        {
            if (s is null) continue;
            var here = new List<IRobot>();
            foreach (TeamUnit u in _team) if (!u.Out && u.Carrier is null && ReferenceEquals(u.Site, s)) here.Add(u.Robot);
            if (here.Count == 0 && !s.Mission.Handed) continue;
            if (here.Count == 0) { GoalMet = true; continue; }
            Spot(s);
            SpotNotes(s);
            s.Mission.Mind(s.World);
            if (s.Papers is not null)
                s.Mission.Side = new Objective($"Scan filing cabinet (R). {char.ToUpperInvariant(s.PapersIn[0])}{s.PapersIn[1..]}, {s.Mission.Way(s.Papers.Value)}", s.PapersRead, s.PapersRead ? 1 : 0, s.PapersRead ? "done" : "optional");
            bool before = GoalMet;
            MissionEvidence have = seen(s);
            s.Mission.Update(s.World.Time, here, s.World.Things, have, Deepest > s.Floor);
            if (s.Mission.Kind is not (JobKind.Training or JobKind.Lab) && (s.Charting ??= new Charting(s.Level)).Look(have) is { } room)
                _news = $"Room mapped, {room:F0} m². {s.Charting.Rooms} on this level";
            GoalMet |= s.Mission.GoalMet;
            if (GoalMet && !before) foreach (Site? o in _sites) o?.World.Unrest?.Wake(Creatures.Unrest.AfterGoal);
        }
        Site last = _team[0].Site;
        bool any = false;
        foreach (TeamUnit u in _team)
        {
            if (u.Out) { any = true; continue; }
            if (!u.Lost && u.Site.Mission.Result != MissionResult.Failed) any = true;
            else last = u.Site;
        }
        if (!any) (Result, FailReason) = (MissionResult.Failed, last.Mission.FailReason ?? "Unit lost");
        else if (_team.TrueForAll(u => u.Out || u.Lost) && _team.Exists(u => u.Out)) End();
        else if (!Setup.Return && GoalMet) Result = MissionResult.Complete;
    }

    private void End()
    {
        bool well = GoalMet || Setup.Kind == JobKind.Own;
        Result = well ? MissionResult.Complete : MissionResult.Failed;
        FailReason = well ? null : "Extracted before objective was met";
    }
}
