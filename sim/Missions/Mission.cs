using System;
using System.Collections.Generic;
using Saltopto.Sim.Creatures;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Robots;

namespace Saltopto.Sim.Missions;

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
    /// <summary>Stills on which the recogniser sees something hostile, and is sure enough.</summary>
    public int Creatures { get; init; }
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
    public Mission(BunkerLevel level, Rng rng, bool laser = true, string scanner = "laser", bool final = true, bool back = false, bool beyond = false, JobKind kind = JobKind.Cabinet)
    {
        Final = final;
        Beyond = beyond;
        Kind = kind;
        _back = back;
        Laser = laser;
        _scanner = scanner;
        _terrain = level.Terrain;
        _entry = level.Base;
        if (beyond || kind == JobKind.Own) { Hint = ""; return; }
        var far = new List<Room>();
        foreach (Room rm in level.Rooms)
            if (rm.Big && !level.IsSealed(rm) && MathUtil.Hypot(rm.Center.X - level.Spawn.X, rm.Center.Y - level.Spawn.Y) > 10) far.Add(rm);
        if (far.Count == 0)
            foreach (Room rm in level.Rooms)
                if (!level.IsSealed(rm) && (rm.I != level.Rooms[level.StartRoom].I || rm.J != level.Rooms[level.StartRoom].J)) far.Add(rm);
        if (!final && level.Lift is { } lift)
        {
            Vec2 to = new(lift.X - level.Base.X, lift.Y - level.Base.Y);
            Hint = $"{MathUtil.JsRound(to.Length / 2) * 2:F0} m {Compass(Math.Atan2(to.Y, to.X))} of entry";
            return;
        }
        Room room = far[(int)Math.Floor(rng.NextDouble() * far.Count)];
        if (kind != JobKind.Cabinet)
        {
            Hint = Place(level, rng, room, far);
            return;
        }
        Vec2 at = FreeSpot(level, room.Center);
        double yaw = rng.NextDouble() * Math.PI;
        var c = new Vec3(at.X, at.Y, _terrain.Height(at.X, at.Y) + CabinetSize.Z / 2);
        _prim = -1;
        for (int i = 0; i < _terrain.Prims.Count; i++)
            if (_terrain.Prims[i].Kind == "cabinet") { _prim = i; break; }
        if (_prim < 0) _prim = _terrain.AddBox(c, CabinetSize, Materials.PaintedSteel, "cabinet", yaw);
        Cabinet = _terrain.Prims[_prim].Bounds;
        Vec2 d = new(at.X - level.Base.X, at.Y - level.Base.Y);
        Hint = $"{MathUtil.JsRound(d.Length / 2) * 2:F0} m {Compass(Math.Atan2(d.Y, d.X))} of entry";
    }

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
    public IReadOnlyList<Objective> Objectives { get => Side is null ? _objectives : new List<Objective>(_objectives) { Side }; private set => _objectives = value; }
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
                Vec2 at = FreeSpot(level, room.Center);
                Goal = new Vec3(at.X, at.Y, _terrain.Height(at.X, at.Y));
                return Way(Goal.Value);
            case JobKind.Power:
                // the second as far from the first as there is
                Room other = room;
                foreach (Room r in far) if ((r.Center - room.Center).Length > (other.Center - room.Center).Length) other = r;
                if (ReferenceEquals(other, room))
                    foreach (Room r in level.Rooms) if (!level.IsSealed(r) && (r.Center - room.Center).Length > (other.Center - room.Center).Length) other = r;
                foreach (Room r in new[] { room, other })
                {
                    Vec2 p = level.NearestOpen(FreeSpot(level, r.Center));
                    double z = _terrain.Height(p.X, p.Y), yaw = rng.NextDouble() * Math.PI;
                    _terrain.AddBox(new Vec3(p.X, p.Y, z + SwitchSize.Z / 2), SwitchSize, Materials.PaintedSteel, "switchgear", yaw);
                    Switches.Add(new Switch(new Vec3(p.X, p.Y, z), Way(new Vec3(p.X, p.Y, 0))));
                }
                return Switches[0].Way;
            default: return "";
        }
    }

    /// <summary>Floor one can stand on without opening anything [m²].</summary>
    private static double Reachable(BunkerLevel level)
    {
        int n = level.OpenN, start = (int)((level.Spawn.Y - level.Terrain.Origin) / level.OpenCell) * n + (int)((level.Spawn.X - level.Terrain.Origin) / level.OpenCell);
        var seen = new bool[level.Open.Length];
        var next = new Queue<int>();
        next.Enqueue(start);
        seen[start] = true;
        int count = 0;
        while (next.Count > 0)
        {
            int k = next.Dequeue();
            count++;
            foreach (int m in new[] { k - 1, k + 1, k - n, k + n })
                if (m >= 0 && m < seen.Length && !seen[m] && level.Open[m] && !level.Furnished(m)) { seen[m] = true; next.Enqueue(m); }
        }
        return count * level.OpenCell * level.OpenCell;
    }

    /// <summary>A box with a big switch, as tall as a man's chest.</summary>
    public static readonly Vec3 SwitchSize = new(0.45, 0.28, 0.95);
    /// <summary>A unit this near throws it [m].</summary>
    public const double SwitchReach = 0.85;
    public sealed class Switch(Vec3 at, string way)
    {
        public Vec3 At { get; } = at;
        public string Way { get; } = way;
        public bool On { get; internal set; }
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

    /// <summary>The objectives of the jobs that are not a cabinet, and whether they are done.</summary>
    private (List<Objective> List, bool Met) Judge(MissionEvidence seen, IReadOnlyList<Thing> things, double time)
    {
        var l = new List<Objective>();
        bool met;
        switch (Kind)
        {
            case JobKind.Survey:
                double share = seen.MappedFloorArea / Math.Max(1, SurveyShare * Floor);
                met = share >= 1;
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
                    if (time >= _heardAt) (_heard, _heardAt) = (Last(things), time + HeardEvery);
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
        return $"{MathUtil.JsRound(d.Length / 2) * 2:F0} m {Compass(Math.Atan2(d.Y, d.X))} of entry";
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
    internal static Vec2 FreeSpot(BunkerLevel level, Vec2 c) => Spot(level, c, 0.45, 2.5) ?? Spot(level, c, 0.30, 4) ?? c;

    /// <param name="half">Half of what has to be free each way [m].</param>
    private static Vec2? Spot(BunkerLevel level, Vec2 c, double half, double far)
    {
        Terrain t = level.Terrain;
        for (double r = 0; r < far; r += 0.25)
            for (int k = 0; k < Math.Max(1, (int)(r * 12)); k++)
            {
                double a = k * Math.Tau / Math.Max(1, (int)(r * 12));
                var p = new Vec2(c.X + Math.Cos(a) * r, c.Y + Math.Sin(a) * r);
                int cell = (int)((p.Y - t.Origin) / level.OpenCell) * level.OpenN + (int)((p.X - t.Origin) / level.OpenCell);
                bool clear = cell >= 0 && cell < level.Open.Length && level.Open[cell];
                foreach (Remains d in level.Remains) foreach (Vec3 q in d.Points) clear &= MathUtil.Hypot(q.X - p.X, q.Y - p.Y) > half + 0.08;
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

    private static readonly Objective Home = new("Return to entry and extract (U)", false, 0, "salvage counts on delivery");

    /// <summary>Checks the objectives and the failure states (call a few times a second).</summary>
    public void Update(double time, IRobot unit, IReadOnlyList<Thing> things, MissionEvidence seen) => Update(time, new[] { unit }, things, seen);

    /// <param name="units">Every unit on this floor.</param>
    /// <param name="deeper">The floor below has been reached.</param>
    public void Update(double time, IReadOnlyList<IRobot> units, IReadOnlyList<Thing> things, MissionEvidence seen, bool deeper = false)
    {
        if (Result != MissionResult.Running) return;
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
            var (list, met) = Judge(seen, things, time);
            GoalMet |= met;
            if (_back) list.Add(Home);
            Objectives = list;
            if (GoalMet && !_back) End(MissionResult.Complete, null, time);
            else Judge(time, units, things);
            return;
        }
        Aabb b = Cabinet;
        var max = new Vec3(b.X1 + LaserMargin, b.Y1 + LaserMargin, b.Z1 + LaserMargin);
        // laser points may sit a little below the cabinet's foot; dToF cells there would be the floor
        int pts = Laser
            ? seen.LaserPointsIn(new Vec3(b.X0 - LaserMargin, b.Y0 - LaserMargin, b.Z0 - LaserMargin), max)
            : seen.MapCellsIn?.Invoke(new Vec3(b.X0 - LaserMargin, b.Y0 - LaserMargin, b.Z0 + 0.06), max) ?? 0;
        int goal = Laser ? LaserGoal : MapCellGoal;
        bool scanned = pts >= goal, mapped = seen.MappedFloorArea >= AreaGoal;
        Objectives = new[]
        {
            Laser
                ? new Objective($"Scan cabinet with {_scanner}, {Hint}", scanned, Math.Min(1, (double)pts / goal), $"{pts}/{goal} pts")
                : new Objective($"Scan cabinet with dToF, {Hint}", scanned, Math.Min(1, (double)pts / goal), $"{pts}/{goal} cells"),
            new Objective($"Map {AreaGoal:F0} m² around it", mapped, Math.Min(1, seen.MappedFloorArea / AreaGoal), $"{seen.MappedFloorArea:F0}/{AreaGoal:F0} m²"),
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
