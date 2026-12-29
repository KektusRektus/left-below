using System;
using System.Collections.Generic;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots;

namespace LeftBelow.Sim.Missions;

/// <summary>What a client wants.</summary>
public enum JobKind
{
    /// <summary>Nobody asked for anything: the operator goes on their own account.</summary>
    Own,
    /// <summary>Find the cabinet and sweep it.</summary>
    Cabinet,
    /// <summary>Put most of a floor on the plan.</summary>
    Survey,
    /// <summary>Somebody else's unit lies there: tow it out.</summary>
    Recover,
    /// <summary>Carry a heavy recorder out.</summary>
    BlackBox,
    /// <summary>Close two switches in two rooms. Then the current is on, and everything knows.</summary>
    Power,
    /// <summary>A still of one of the machines.</summary>
    Evidence,
    /// <summary>Nothing on the floor is to move any more.</summary>
    Clear,
    /// <summary>Something down there sends: find it, map the way and measure what is bad on it.</summary>
    Signal,
    /// <summary>The depot's own training ground: nothing lives there.</summary>
    Training,
    /// <summary>The depot's test lab: things to work on with the arm, all in one room.</summary>
    Lab,
}

public enum MissionResult { Running, Complete, Failed }

/// <summary>One objective: text, done, progress 0..1 and a short progress note.</summary>
public sealed record Objective(string Text, bool Done, double Progress, string Note);

/// <summary>What the base station has (the mission never reads it directly: the game passes it in, so the rules stay
/// in the simulation and the base station never sees the truth).</summary>
/// <param name="MappedFloorArea">Floor area the base station's map covers [m²].</param>
/// <param name="LaserPointsIn">Laser cells inside a box (min, max corners) of the base station's map.</param>
/// <param name="MapCellsIn">dToF map cells inside a box (a walker has no laser: it maps the cabinet with its dToF).</param>
public sealed record MissionEvidence(double MappedFloorArea, Func<Vec3, Vec3, int> LaserPointsIn, Func<Vec3, Vec3, int>? MapCellsIn = null)
{
    /// <summary>Floor on the map between two corners [m²].</summary>
    public Func<Vec2, Vec2, double>? FloorIn { get; init; }
    /// <summary>Stills on which the recogniser sees something hostile, and is sure enough.</summary>
    public int Creatures { get; init; }
    /// <summary>The strongest the transmitter was ever heard [dBm] (null: not at all).</summary>
    public double? Signal { get; init; }
    /// <summary>Places on the map where an instrument measured a hazard of this kind.</summary>
    public Func<HazardKind, int>? Readings { get; init; }
    /// <summary>How often the operator took scans back.</summary>
    public int Erased { get; init; }
    /// <summary>The operator has turned the view and zoomed.</summary>
    public bool Looked { get; init; }
    /// <summary>Places units found their way to by themselves.</summary>
    public int Sent { get; init; }
}

/// <summary>
/// The VS1 mission: find the cabinet somewhere deep in the bunker and sweep it with the laser (a unit without a laser:
/// map it with the dToF), and map enough floor.
/// Fails when the battery is flat or the Thing has hit the unit <see cref="MaxContacts"/> times. Not in the reference.
/// </summary>
public sealed partial class Mission
{
    public const double AreaGoal = 40;
    public const int LaserGoal = 600;
    /// <summary>dToF map cells (5 cm) on the cabinet a unit without a laser must bring back.</summary>
    public const int MapCellGoal = 40;
    public const int MaxContacts = 3;
    /// <summary>How far laser points may sit outside the cabinet and still count [m] (the map drifts a little).</summary>
    public const double LaserMargin = 0.12;
    public static readonly Vec3 CabinetSize = new(0.5, 0.35, 0.7);

    private readonly int _prim;
    private readonly string _scanner;
    private readonly Terrain _terrain;

    /// <param name="final">The target is on this floor (false: the objective is the lift down).</param>
    /// <param name="back">The unit has to come back out: the target alone does not end it.</param>
    /// <param name="rng">Placement only (a robot reset keeps the same cabinet: reuses its prim).</param>
    /// <param name="laser">The unit carries a laser or a lidar (false: the cabinet is mapped with the dToF instead).</param>
    /// <param name="scanner">What the briefing calls it ("laser", "lidar").</param>
    public Mission(BunkerLevel level, Rng rng, bool laser = true, string scanner = "laser", bool final = true, bool back = false, bool beyond = false, JobKind kind = JobKind.Cabinet, IReadOnlyList<HazardKind>? wanted = null)
    {
        Final = final;
        Beyond = beyond;
        Kind = kind;
        _back = back;
        Laser = laser;
        _scanner = scanner;
        _terrain = level.Terrain;
        _entry = level.Base;
        _spawn = level.Spawn;
        if (wanted is not null) Wanted = wanted;
        if (beyond || kind == JobKind.Own) { Hint = ""; return; }
        if (kind == JobKind.Lab) { Hint = ""; SetUpLab(level); return; }
        List<Room> far = kind == JobKind.Training ? Near(level) : Far(level);
        if (!final && level.Lift is { } lift)
        {
            Vec2 to = new(lift.X - level.Base.X, lift.Y - level.Base.Y);
            Hint = $"{MathUtil.JsRound(to.Length / 2) * 2:F0} m {Compass(Math.Atan2(to.Y, to.X))} of entry";
            return;
        }
        Room room = far[(int)Math.Floor(rng.NextDouble() * far.Count)];
        if (kind is not (JobKind.Cabinet or JobKind.Training))
        {
            Hint = Place(level, rng, room, far);
            return;
        }
        Vec2 at = SpotIn(level, ref room, far);
        double yaw = rng.NextDouble() * Math.PI;
        var c = new Vec3(at.X, at.Y, _terrain.Height(at.X, at.Y) + CabinetSize.Z / 2);
        _prim = -1;
        for (int i = 0; i < _terrain.Prims.Count; i++)
            if (_terrain.Prims[i].Kind == "cabinet") { _prim = i; break; }
        if (_prim < 0) _prim = _terrain.AddBox(c, CabinetSize, Materials.PaintedSteel, "cabinet", yaw);
        Cabinet = _terrain.Prims[_prim].Bounds;
        _cabinetYaw = yaw;
        Hint = Way(c);
    }

    /// <summary>Rooms a good way from the entry one can walk to.</summary>
    private static List<Room> Far(BunkerLevel level)
    {
        var far = new List<Room>();
        foreach (Room rm in level.Rooms)
            if (rm.Big && !level.IsSealed(rm) && MathUtil.Hypot(rm.Center.X - level.Spawn.X, rm.Center.Y - level.Spawn.Y) > 10) far.Add(rm);
        if (far.Count == 0)
            foreach (Room rm in level.Rooms)
                if (!level.IsSealed(rm) && (rm.I != level.Rooms[level.StartRoom].I || rm.J != level.Rooms[level.StartRoom].J)) far.Add(rm);
        return far;
    }

    /// <summary>The two nearest rooms after the first one that there is space in.</summary>
    private static List<Room> Near(BunkerLevel level)
    {
        double Off(Room r) => MathUtil.Hypot(r.Center.X - level.Spawn.X, r.Center.Y - level.Spawn.Y);
        var l = new List<Room>();
        for (int i = 0; i < level.Rooms.Count; i++)
            if (i != level.StartRoom && level.Rooms[i].Big && !level.IsSealed(level.Rooms[i]) && Off(level.Rooms[i]) > 3.5 && level.CanWalkIn(level.Rooms[i])) l.Add(level.Rooms[i]);
        if (l.Count == 0) return Far(level);
        l.Sort((a, b) => Off(a).CompareTo(Off(b)));
        return l.GetRange(0, Math.Min(2, l.Count));
    }

    private readonly Vec2 _spawn;
    private readonly double _cabinetYaw;
    private readonly bool _back;
    /// <summary>The target is on this floor (false: this floor only leads further down).</summary>
    public bool Final { get; }
    public JobKind Kind { get; }
    /// <summary>Under the target: on no plan, and nobody asked for anything here.</summary>
    public bool Beyond { get; }
    /// <summary>The target is done.</summary>
    public bool GoalMet { get; private set; }

    /// <summary>The cabinet is swept with the laser (false: mapped with the dToF).</summary>
    public bool Laser { get; }
    /// <summary>The cabinet's box (truth).</summary>
    public Aabb Cabinet { get; }
    /// <summary>What the briefing says: rough distance and direction from the entry.</summary>
    public string Hint { get; }
    public MissionResult Result { get; private set; }
    public string? FailReason { get; private set; }
    public double? EndTime { get; private set; }
    public IReadOnlyList<Objective> Objectives
    {
        get
        {
            if (Side is null && _drawings is null) return _objectives;
            var l = new List<Objective>(_objectives);
            if (_drawings is not null) l.Add(_drawings);
            if (Side is not null) l.Add(Side);
            return l;
        }
        private set => _objectives = value;
    }
    private Objective? _drawings;
    private IReadOnlyList<Objective> _objectives = Array.Empty<Objective>();
    /// <summary>Something nobody asked for, listed last (null: nothing).</summary>
    public Objective? Side { get; set; }

    /// <summary>What the other jobs need on the target's floor.</summary>
    /// <returns>Where to look, for the briefing.</returns>
    private string Place(BunkerLevel level, Rng rng, Room room, List<Room> far)
    {
        switch (Kind)
        {
            case JobKind.Survey:
                Floor = Reachable(level);
                return "";
            case JobKind.Recover or JobKind.BlackBox:
                Vec2 at = SpotIn(level, ref room, far);
                Goal = new Vec3(at.X, at.Y, _terrain.Height(at.X, at.Y));
                return Way(Goal.Value);
            case JobKind.Power:
                Vec2 first = SpotIn(level, ref room, far);
                // the second as far from the first as there is
                Room other = room;
                double Off(Room r) => (r.Center - room.Center).Length;
                foreach (Room r in far) if (Off(r) > Off(other) && level.CanWalkIn(r)) other = r;
                if (ReferenceEquals(other, room))
                    foreach (Room r in level.Rooms) if (!level.IsSealed(r) && Off(r) > Off(other) && level.CanWalkIn(r)) other = r;
                foreach (Vec2 p in new[] { first, FreeSpot(level, other.Center) }) AddSwitch(p, rng);
                return Switches[0].Way;
            case JobKind.Signal:
                Vec2 s = SpotIn(level, ref room, far);
                Goal = MissionProps.Transmitter(_terrain, new Vec3(s.X, s.Y, _terrain.Height(s.X, s.Y)), rng.NextDouble() * Math.PI);
                Source = Sources[(int)(rng.NextDouble() * Sources.Length)];
                return "";
            default: return "";
        }
    }

    private void AddSwitch(Vec2 p, Rng rng)
    {
        var foot = new Vec3(p.X, p.Y, _terrain.Height(p.X, p.Y));
        Switches.Add(new Switch(foot, Way(new Vec3(p.X, p.Y, 0)), MissionProps.Breaker(_terrain, foot, rng.NextDouble() * Math.PI)));
    }

    /// <summary>Floor one can stand on without opening anything [m²].</summary>
    private static double Reachable(BunkerLevel level)
    {
        int count = 0;
        foreach (bool b in level.Walk()) if (b) count++;
        return count * level.OpenCell * level.OpenCell;
    }

    /// <summary>A place in <paramref name="room"/> to put something, or in the next of <paramref name="rooms"/> that can be
    /// walked to: nothing the job is about stands behind a barricade or walled in by furniture.</summary>
    private static Vec2 SpotIn(BunkerLevel level, ref Room room, IReadOnlyList<Room> rooms)
    {
        int from = 0;
        for (int i = 0; i < rooms.Count; i++) if (ReferenceEquals(rooms[i], room)) from = i;
        for (int i = 0; i < rooms.Count; i++)
        {
            Room r = rooms[(from + i) % rooms.Count];
            if (!level.CanWalkIn(r)) continue;
            room = r;
            break;
        }
        return FreeSpot(level, room.Center);
    }

    /// <summary>A unit this near throws it [m].</summary>
    public const double SwitchReach = 0.85;
    public sealed class Switch
    {
        internal Switch(Vec3 at, string way, SwitchLever lever) => (At, Way, Lever) = (at, way, lever);
        /// <summary>What a hand throws it with.</summary>
        public SwitchLever Lever { get; }
        public Vec3 At { get; }
        /// <summary>The grip of its lever while it is open.</summary>
        public Vec3 Grip => Lever.OpenGrip;
        public string Way { get; }
        public bool On { get => Lever.On; internal set { if (value != Lever.On) Lever.Set(value, atOnce: false); } }
    }
    public List<Switch> Switches { get; } = new();
    /// <summary>Where the recorder or the foreign unit is (truth).</summary>
    public Vec3? Goal { get; private set; }
    /// <summary>A survey's whole floor [m²], and how much of it is asked for.</summary>
    public double Floor { get; private set; }
    /// <summary>A still counts as proof when the recogniser is this sure.</summary>
    public const double Certain = 0.65;
    public const double SurveyShare = 0.8;
    /// <summary>What was to be brought out has been handed over at the way in.</summary>
    public bool Handed { get; internal set; }

    internal Play.MissionState Save()
    {
        var on = new List<bool>();
        foreach (Switch s in Switches) on.Add(s.On);
        return new Play.MissionState { GoalMet = GoalMet, Handed = Handed, Result = Result, FailReason = FailReason, EndTime = EndTime, Switches = on, ArchiveRead = ArchiveRead, Traced = Traced, Step = _step, Swept = _swept, SweptArchive = _sweptArchive, Mapped = _mapped };
    }

    internal void Load(Play.MissionState s)
    {
        (GoalMet, Handed, Result, FailReason, EndTime) = (s.GoalMet, s.Handed, s.Result, s.FailReason, s.EndTime);
        for (int i = 0; i < Switches.Count && i < s.Switches.Count; i++) Switches[i].Lever.Set(s.Switches[i], atOnce: true);
        (ArchiveRead, Traced, _step) = (s.ArchiveRead, s.Traced, s.Step);
        (_swept, _sweptArchive, _mapped) = (s.Swept, s.SweptArchive, s.Mapped);
    }

    /// <summary>The objectives of the jobs that are not a cabinet, and whether they are done.</summary>
    private (List<Objective> List, bool Met) Judge(MissionEvidence seen, IReadOnlyList<IRobot> units, IReadOnlyList<Thing> things, double time)
    {
        if (Kind == JobKind.Signal) return JudgeSignal(seen);
        if (Kind == JobKind.Training) return JudgeCourse(seen, units);
        if (Kind == JobKind.Lab) return (JudgeLab(), false);
        var l = new List<Objective>();
        bool met;
        switch (Kind)
        {
            case JobKind.Survey:
                double asked = Math.Max(1, SurveyShare * Floor);
                met = Mapped(seen, asked);
                double share = Shown(seen, asked) / asked;
                l.Add(new Objective($"Map {SurveyShare * 100:F0} % of this level", met, Math.Min(1, share), $"{100 * SurveyShare * share:F0} % of {Floor:F0} m²"));
                break;
            case JobKind.Recover:
                met = Handed;
                l.Add(new Objective($"Tow foreign unit to entry. Last known: {Hint}", met, met ? 1 : 0, met ? "delivered" : "requires arm"));
                break;
            case JobKind.BlackBox:
                met = Handed;
                l.Add(new Objective($"Bring flight recorder to entry. Last known: {Hint}", met, met ? 1 : 0, met ? "delivered" : "requires arm, 2 kg"));
                break;
            case JobKind.Power:
                met = true;
                foreach (Switch s in Switches)
                {
                    met &= s.On;
                    l.Add(new Objective($"Close breaker (R), {s.Way}", s.On, s.On ? 1 : 0, s.On ? "closed" : "open"));
                }
                break;
            case JobKind.Clear:
                var (down, all) = Contacts(things);
                met = down == all;
                l.Add(new Objective("Disable all hostiles on this level", met, all == 0 ? 1 : (double)down / all, $"{down} of {all} contacts"));
                // the last one can hide for ever: the client's geophones help out, coarsely and now and then
                if (!met && all - down == 1)
                {
                    if (time >= _heardAt)
                    {
                        (_heard, _heardAt) = (Last(things), time + HeardEvery);
                        foreach (Thing t in things) if (!t.Dead) _heardAtAll = new Vec3(2 * Math.Round(t.Position.X / 2), 2 * Math.Round(t.Position.Y / 2), 0);
                    }
                    l.Add(new Objective($"Last contact, seismic fix: {_heard}", false, 0, $"{HeardEvery:F0} s interval"));
                }
                break;
            default:
                met = seen.Creatures > 0;
                l.Add(new Objective($"Photograph a hostile. Classifier confidence {Certain * 100:F0} % or better", met, met ? 1 : 0, met ? "logged" : "requires camera"));
                break;
        }
        return (l, met);
    }

    private const double HeardEvery = 20;
    private double _heardAt = double.NegativeInfinity;
    private string _heard = "";

    /// <summary>Hostiles out of action, and all there are. A swarm is one until its last member is down.</summary>
    public static (int Down, int All) Contacts(IReadOnlyList<Thing> things)
    {
        int down = 0, all = 0;
        for (int i = 0; i < things.Count; i++)
        {
            if (things[i].With is not { } s) { all++; if (things[i].Dead) down++; continue; }
            bool first = true, dead = true;
            for (int k = 0; k < things.Count; k++)
            {
                if (!ReferenceEquals(things[k].With, s)) continue;
                first &= k >= i;
                dead &= things[k].Dead;
            }
            if (!first) continue;
            all++;
            if (dead) down++;
        }
        return (down, all);
    }

    private string Last(IReadOnlyList<Thing> things)
    {
        foreach (Thing t in things) if (!t.Dead) return Way(t.Position);
        return "";
    }

    /// <summary>Roughly how far and which way from the entry, as a briefing puts it.</summary>
    internal string Way(Vec3 to)
    {
        Vec2 d = new(to.X - _entry.X, to.Y - _entry.Y);
        return $"about {Math.Max(1, MathUtil.JsRound(d.Length / 5)) * 5:F0} m {Compass(Math.Atan2(d.Y, d.X))} of entry";
    }
    private readonly Vec2 _entry;

    private static string Compass(double a)
    {
        string[] n = { "east", "north-east", "north", "north-west", "west", "south-west", "south", "south-east" };
        int k = (int)Math.Floor((a / (Math.PI / 4)) + 0.5);
        return n[((k % 8) + 8) % 8];
    }

    /// <summary>An open spot near <paramref name="c"/> where the cabinet stands clear of walls and furniture; in a crowded
    /// room one that is just big enough for a unit.</summary>
    internal static Vec2 FreeSpot(BunkerLevel level, Vec2 c)
    {
        bool[] walk = level.Walk();
        return Spot(level, c, 0.45, 2.5, walk) ?? Spot(level, c, 0.30, 4, walk) ?? level.NearestWalked(c);
    }

    /// <param name="half">Half of what has to be free each way [m].</param>
    /// <param name="walk">Where one can get to.</param>
    private static Vec2? Spot(BunkerLevel level, Vec2 c, double half, double far, bool[] walk)
    {
        Terrain t = level.Terrain;
        for (double r = 0; r < far; r += 0.25)
            for (int k = 0; k < Math.Max(1, (int)(r * 12)); k++)
            {
                double a = k * Math.Tau / Math.Max(1, (int)(r * 12));
                var p = new Vec2(c.X + Math.Cos(a) * r, c.Y + Math.Sin(a) * r);
                int cell = (int)((p.Y - t.Origin) / level.OpenCell) * level.OpenN + (int)((p.X - t.Origin) / level.OpenCell);
                // (past the edge of the level the count of cells would go on in the next row)
                bool clear = p.X > t.Origin && p.Y > t.Origin && p.X < t.Origin + t.Size && p.Y < t.Origin + t.Size && cell < level.Open.Length && walk[cell];
                foreach (Remains d in level.Remains) foreach (Vec3 q in d.Points) clear &= MathUtil.Hypot(q.X - p.X, q.Y - p.Y) > half + 0.08;
                foreach (Work.WorkSpec s in level.Works) clear &= MathUtil.Hypot(s.At.X - p.X, s.At.Y - p.Y) > half + 0.4;
                foreach (SalvageItem s in level.Salvage) clear &= MathUtil.Hypot(s.At.X - p.X, s.At.Y - p.Y) > half + 0.05;
                for (double dx = -half; dx <= half + 1e-9 && clear; dx += 0.15)
                    for (double dy = -half; dy <= half + 1e-9 && clear; dy += 0.15)
                    {
                        double z = t.Height(p.X + dx, p.Y + dy);
                        clear = Math.Abs(z) < 0.05; // not on a heap, not over a pit
                        // nor under a table: what is put there would end up on top of it
                        for (double up = 0.3; up < 1.2 && clear; up += 0.05) clear = !t.SolidAt(new Vec3(p.X + dx, p.Y + dy, z + up));
                    }
                if (clear) return p;
            }
        return null;
    }

    /// <summary>What of the job still stands to be done here, with a box round it.</summary>
    public IEnumerable<ObjectiveMark> Marks()
    {
        if (Final && !ArchiveRead && Kind != JobKind.Cabinet && Archive is { } a)
            yield return new ObjectiveMark("ARCHIVE", new Vec3((a.X0 + a.X1) / 2, (a.Y0 + a.Y1) / 2, (a.Z0 + a.Z1) / 2), CabinetSize * 0.5, _archiveYaw);
        if (!Final || Beyond || GoalMet) yield break;
        if (Kind == JobKind.Cabinet || Kind == JobKind.Training && Now is { Id: "cabinet" })
        {
            Aabb b = Cabinet;
            yield return new ObjectiveMark("CABINET", new Vec3((b.X0 + b.X1) / 2, (b.Y0 + b.Y1) / 2, (b.Z0 + b.Z1) / 2), CabinetSize * 0.5, _cabinetYaw);
        }
        for (int i = 0; i < Switches.Count; i++)
            if (!Switches[i].On) yield return new ObjectiveMark($"BREAKER {i + 1}", Switches[i].At + new Vec3(0, 0, MissionProps.BreakerSize.Z / 2), new Vec3(0.27, 0.27, MissionProps.BreakerSize.Z / 2));
        if (Kind == JobKind.Signal && _locked && !Traced && Goal is { } sends) yield return new ObjectiveMark("SOURCE", sends, MissionProps.TransmitterSize * 0.5 + new Vec3(0.05, 0.05, 0.05));
        // (what the geophones heard, to two metres)
        if (_heardAtAll is { } last) yield return new ObjectiveMark("LAST CONTACT", last + new Vec3(0, 0, 0.5), new Vec3(1, 1, 0.5), Area: 2.5);
    }

    private Vec3? _heardAtAll;

    private static readonly Objective Home = new("Return to entry and extract (U)", false, 0, "salvage counts on delivery");

    /// <summary>Checks the objectives and the failure states (call a few times a second).</summary>
    public void Update(double time, IRobot unit, IReadOnlyList<Thing> things, MissionEvidence seen) => Update(time, new[] { unit }, things, seen);

    /// <param name="units">Every unit on this floor.</param>
    /// <param name="deeper">The floor below has been reached.</param>
    public void Update(double time, IReadOnlyList<IRobot> units, IReadOnlyList<Thing> things, MissionEvidence seen, bool deeper = false)
    {
        if (Result != MissionResult.Running) return;
        _drawings = LookAtArchive(seen, units);
        if (Beyond)
        {
            Objectives = new[] { new Objective("Uncharted level. Mapping and salvage at premium rate. No return, no pay", false, 0, $"{seen.MappedFloorArea:F0} m² mapped") };
            Judge(time, units, things);
            return;
        }
        if (Kind == JobKind.Own)
        {
            Objectives = new[] { new Objective("No contract. Salvage at own risk, extract at entry (U)", false, 0, $"{seen.MappedFloorArea:F0} m² mapped") };
            Judge(time, units, things);
            return;
        }
        if (!Final)
        {
            Objectives = new[] { new Objective($"Take freight lift down (U), {Hint}", deeper, deeper ? 1 : 0, deeper ? "done" : "") };
            Judge(time, units, things);
            return;
        }
        if (Kind != JobKind.Cabinet)
        {
            var (list, met) = Judge(seen, units, things, time);
            GoalMet |= met;
            if (_back && Kind is not (JobKind.Training or JobKind.Lab)) list.Add(Home);
            Objectives = list;
            if (GoalMet && !_back) End(MissionResult.Complete, null, time);
            else Judge(time, units, things);
            return;
        }
        (int pts, int goal) = Swept(seen, Cabinet, units, ref _swept);
        bool scanned = pts >= goal, mapped = Mapped(seen, AreaGoal);
        Objectives = new[]
        {
            Laser
                ? new Objective($"Scan cabinet with {_scanner}, {Hint}", scanned, Math.Min(1, (double)pts / goal), $"{pts}/{goal} pts")
                : new Objective($"Scan cabinet with dToF, {Hint}", scanned, Math.Min(1, (double)pts / goal), $"{pts}/{goal} cells"),
            new Objective($"Map {AreaGoal:F0} m² around it", mapped, mapped ? 1 : seen.MappedFloorArea / AreaGoal, $"{Shown(seen, AreaGoal):F0}/{AreaGoal:F0} m²"),
        };
        GoalMet |= scanned && mapped;
        if (_back) Objectives = new[] { Objectives[0], Objectives[1], Home };
        if (GoalMet && !_back) End(MissionResult.Complete, null, time);
        else Judge(time, units, things);
    }

    /// <summary>Lost when no unit on this floor can go on.</summary>
    private void Judge(double time, IReadOnlyList<IRobot> units, IReadOnlyList<Thing> things)
    {
        int contacts = 0;
        foreach (Thing th in things) if (th.Breed.Contact) contacts += th.Attacks;
        IRobot unit = units[0];
        foreach (IRobot r in units) if (r.Armed && r.Integrity > 0 && !r.Trapped) unit = r;
        if (!unit.Armed && unit.Battery.Soc <= 0.001) End(MissionResult.Failed, "Battery depleted. Signal lost", time);
        else if (contacts >= MaxContacts * units.Count) End(MissionResult.Failed, "Unit lost. Hostile contact", time);
        else if (unit.Integrity <= 0) End(MissionResult.Failed, "Unit destroyed", time);
        else if (unit.Trapped) End(MissionResult.Failed, "Unit lost. Rebar pit", time);
    }

    private void End(MissionResult r, string? why, double time)
    {
        Result = r;
        FailReason = why;
        EndTime = time;
    }
}
