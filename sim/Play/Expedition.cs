using System;
using System.Collections.Generic;
using Saltopto.Sim.Hazards;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Missions;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Radio;
using Saltopto.Sim.Robots;
using Saltopto.Sim.Robots.Walkers;

namespace Saltopto.Sim.Play;

/// <summary>One floor of a bunker: its level, what lives in it, and its own clock. It stands still while no unit is on
/// it, and is as it was left when one comes back.</summary>
public sealed class Site
{
    private const int ThingRngSeed = 1313;

    public Site(PlaySetup setup, int floor, bool laser, string scanner)
    {
        Setup = setup;
        Floor = floor;
        Level = BunkerGenerator.Generate(setup.SeedOf(floor), setup.BunkerAt(floor));
        World = new World(Level.Terrain);
        World.AddFixtures(Level);
        World.AddHazards(Level, new Rng(Level.Seed * 37 + 11));
        var rng = new Rng(ThingRngSeed + 17 * floor);
        for (int i = 0; i < setup.ThingsAt(floor); i++) World.AddThing(Level, rng, p: setup.Difficulty.Thing);
        var otherRng = new Rng(unchecked(Level.Seed * 41 + 19));
        foreach (Creatures.Breed b in setup.Others(floor)) World.AddPack(Level, otherRng, setup.Difficulty.Thing with { Breed = b });
        Mission = new Mission(Level, new Rng(Level.Seed * 31 + 5), laser, scanner, final: floor == setup.Floors - 1, back: setup.Return);
        World.Marked = Mission.Cabinet;
    }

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
    public required int Index { get; init; }
    /// <summary>How whole it went in.</summary>
    public double Condition { get; init; } = 1;
    public required Site Site { get; set; }
    public IRobot Robot => Bodies[Site.Floor];
    public RadioLink Link => Robot.Radio!;
    /// <summary>The lift under it moves: to which floor, and when it is there (its floor's clock).</summary>
    public (int To, double Done, Vec3 From)? Ride { get; internal set; }
    /// <summary>The unit it rides on (null: it goes by itself).</summary>
    public TeamUnit? Carrier { get; internal set; }
    internal double ChargedAt { get; set; }
    /// <summary>Out of the bunker.</summary>
    public bool Out { get; internal set; }
    public bool Lost => !Out && ((!Robot.Armed && Robot.Limp is not { Folds: true }) || Robot.Integrity <= 0 || Robot.Trapped);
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
    private readonly List<SalvageKind> _hauled = new();

    public Expedition(PlaySetup setup)
    {
        Setup = setup;
        _sites = new Site?[Math.Max(1, setup.Floors)];
        foreach (Crew c in setup.Team) _team.Add(new TeamUnit { Kind = c.Unit, Outfit = setup.OutfitOf(c), Condition = c.Condition, Index = _team.Count, Site = At(0) });
        foreach (TeamUnit u in _team) Enter(u, At(0));
    }

    public PlaySetup Setup { get; }
    public int Floors => _sites.Length;
    public IReadOnlyList<Site?> Sites => _sites;
    public IReadOnlyList<TeamUnit> Team => _team;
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
    private bool Laser { get { foreach (Crew c in Setup.Team) if (c.Unit.Design is null || c.Unit.Lidar) return true; return false; } }

    public Site At(int floor) => _sites[floor] ??= new Site(Setup, floor, Laser, Setup.Unit.Walker ? "lidar" : "laser");

    /// <summary>Puts the unit on a floor: where it stood when it left it, or at the way in.</summary>
    private void Enter(TeamUnit u, Site site)
    {
        BunkerLevel level = site.Level;
        IRobot? before = u.Bodies.Count > 0 ? u.Robot : null;
        u.Site = site;
        Deepest = Math.Max(Deepest, site.Floor);
        if (u.Bodies.TryGetValue(site.Floor, out IRobot? body)) site.World.Return(body);
        else
        {
            // several units and floors: streams of their own
            int k = 1009 * u.Index + 101 * site.Floor;
            Vec2 at = u.Index == 0 ? level.Spawn : Beside(site);
            if (u.Outfit is { } design)
            {
                WalkerRobot w = site.World.AddWalker(design with { RetraceOnLinkLoss = true }, new Rng(RngSeed + k), at, tofRng: new Rng(TofRngSeed + k), cameraRng: design.HasCamera ? new Rng(CameraRngSeed + k) : null,
                    lidarRng: u.Kind.Lidar ? new Rng(LidarRngSeed + k) : null, instrumentRng: new Rng(InstrumentRngSeed + k));
                site.World.FitRadio(w, Setup.RadioOf(u.Kind), new Rng(LinkRngSeed + k), level.Base, level.Antenna);
                if (design.Loadout.Fibre is not null) site.World.TieFibre(w, new Vec3(level.Base.X, level.Base.Y, 0));
                body = w;
            }
            else
            {
                Hopper h = site.World.AddHopper(new HopperParams { AssistFacesTarget = true, RetraceOnLinkLoss = true }, new Rng(RngSeed + k), at, tofRng: new Rng(TofRngSeed + k),
                    cameraRng: new Rng(CameraRngSeed + k), laserRng: new Rng(LaserRngSeed + k));
                site.World.FitRadio(h, Setup.RadioOf(u.Kind), new Rng(LinkRngSeed + k), level.Base, level.Antenna);
                body = h;
            }
            if (before is null)
            {
                double whole = u.Condition;
                if (whole < 1) body.Hurt((1 - whole) * (body is WalkerRobot b ? b.Params.Toughness : 1));
            }
            body.Configure(Setup.Thrifty(body.Modules));
            u.Bodies[site.Floor] = body;
        }
        if (before is not null && !ReferenceEquals(before, body)) Carry(before, body);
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
        if (l.Lift is { } lift && To(lift) < LiftPlanner.Reach) return LiftUse.Down;
        if (Math.Min(To(l.Spawn), To(l.Base)) < 0.9) return u.Site.Floor > 0 ? LiftUse.Up : LiftUse.Out;
        return LiftUse.None;
    }

    /// <summary>The unit <paramref name="u"/> has on its strap.</summary>
    public TeamUnit? Towed(TeamUnit u) => u.Robot is WalkerRobot { Towing: { } o } ? _team.Find(t => !t.Out && ReferenceEquals(t.Site, u.Site) && ReferenceEquals(t.Robot, o)) : null;

    private double _outAsked = -99;

    /// <summary>The operator uses the lift, or the way in: there finds are handed over and the pack is changed; again
    /// within 5 s pulls the unit out.</summary>
    public string Use(TeamUnit u)
    {
        if (u.Carrier is not null) return "It is aboard: the carrier takes it along";
        if (u.Ride is not null) return "The lift is moving";
        double now = u.Site.World.Time;
        if (u.Lost || u.Robot.Fallen) return "The unit cannot do that";
        switch (Offers(u))
        {
            case LiftUse.None: return u.Site.Level.Lift is null ? "Not at the way in" : "Not on the lift, not at the way in";
            case LiftUse.Out:
                if (now - _outAsked < 5)
                {
                    TeamUnit? towed = Towed(u);
                    u.Out = true;
                    u.Site.World.Leave(u.Robot);
                    foreach (TeamUnit s in Aboard(u)) (s.Out, s.Carrier) = (true, null);
                    if (towed is not null)
                    {
                        Unload(towed);
                        towed.Site.World.Leave(towed.Robot);
                        towed.Out = true;
                    }
                    bool more = _team.Exists(o => !o.Out && !o.Lost);
                    if (!more) End();
                    return towed is not null ? $"{u.Kind.Code} is out and has the {towed.Kind.Name.ToLowerInvariant()} with it" : more ? $"{u.Kind.Code} is out" : "The unit is out";
                }
                _outAsked = now;
                int n = Unload(u);
                u.Robot.Battery.Set(1);
                return (n > 0 ? $"{n} find{(n == 1 ? "" : "s")} handed over, {HauledValue:F0} in all. " : "") + "Fresh pack. U again pulls the unit out";
            default:
                int to = u.Site.Floor + (Offers(u) == LiftUse.Down ? 1 : -1);
                u.Ride = (to, now + RideTime, u.Robot.Position);
                Clank(u.Site.World, u.Robot.Position);
                return $"The lift goes to level {to + 1}. Hold still";
        }
    }

    private int Unload(TeamUnit u)
    {
        if (u.Robot is not WalkerRobot w) return 0;
        int n = w.Basket.Count;
        _hauled.AddRange(w.Basket);
        w.Basket.Clear();
        return n;
    }

    /// <summary>A freight lift is not quiet.</summary>
    private static void Clank(World w, Vec3 at)
    {
        w.Report(new WorldEvent(w.Time, "lift", at));
        foreach (Creatures.Thing th in w.Things) th.Hear(at, w.Time, 9);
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
                Enter(towed, u.Site);
                u.Site.World.Hitch((WalkerRobot)u.Robot, towed.Robot, behind: true);
            }
            Clank(u.Site.World, u.Robot.Position);
            return u;
        }
        return null;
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
            if (here.Count == 0) continue;
            s.Mission.Update(s.World.Time, here, s.World.Things, seen(s), Deepest > s.Floor);
            GoalMet |= s.Mission.GoalMet;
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
        Result = GoalMet ? MissionResult.Complete : MissionResult.Failed;
        FailReason = GoalMet ? null : "Pulled out before the work was done";
    }
}
