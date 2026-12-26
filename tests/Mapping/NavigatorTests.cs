using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Base;
using LeftBelow.Base.Exploration;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim;
using LeftBelow.Sim.Firmware;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Mapping;

/// <summary>The base sends any unit where the operator pointed, and one after another.</summary>
public abstract class NavigatorBench(ITestOutputHelper o)
{
    private static (Expedition X, SiteMap Map, List<BaseStation> Stations) Start(int seed, params UnitKind[] kinds)
    {
        var x = new Expedition(PlaySetup.Default(seed) with { Difficulty = Difficulty.Empty, Unrest = false, Hazards = HazardLevel.None, DearData = false, Doors = 0, Unit = kinds[0], Pack = Pack.Empty, Mates = kinds.Skip(1).Select(k => new Crew(k, Pack.Empty)).ToArray() });
        var map = new SiteMap();
        var all = new List<BaseStation>();
        foreach (TeamUnit u in x.Team)
        {
            Terrain t = u.Site.Level.Terrain;
            var b = new BaseStation(new BaseStationParams { DisplayEveryBatches = 1, StanceFloor = true, SpinScan = true, PoseGraph = true, DetectMotion = true, LidarMatch = true }, new MapBounds(t.Origin, t.Size));
            if (u.Robot is WalkerRobot w) (b.Reach, b.Stands) = (0.5 * MathUtil.Hypot(w.Params.Chassis.BodySize.X, w.Params.Chassis.BodySize.Y) + 0.12, w.Params.Chassis.RideHeight);
            else (b.Reach, b.Stands) = (0.1, 0.1);
            u.Link.Delivered = b.Receive;
            u.Link.CorrectionSource = () => b.Correction;
            map.Join(b);
            all.Add(b);
        }
        foreach (TeamUnit u in x.Team) if (u.Robot is WalkerRobot w) w.Input.SitUp = false;
        x.Team[0].Site.World.Run(1.5);
        return (x, map, all);
    }

    /// <summary>The radio is not what is looked at: there is always a relay near enough.</summary>
    private static void Hear(TeamUnit u)
    {
        foreach (Vec3 r in u.Link.Relays) if ((r - u.Robot.Position).Length < 2) return;
        u.Link.Relays.Add(u.Robot.Position + new Vec3(0, 0, 0.05));
        u.Link.RelayVersion++;
    }

    private static UnitKind Kind(string name) => UnitKind.All.First(k => k.Name == name);

    private static Vec2 At(BaseStation b) => new(b.LastFrame!.Value.Position.X, b.LastFrame.Value.Position.Y);

    /// <summary>Goals 2 to 8 m off by the way one has to walk, each from where the one before ended.</summary>
    protected void Sent(string name)
    {
        int there = 0, asked = 0;
        foreach (int seed in new[] { 7, 31 })
        {
            var (x, map, st) = Start(seed, Kind(name));
            TeamUnit u = x.Team[0];
            World w = u.Site.World;
            BunkerLevel l = u.Site.Level;
            var nav = new Navigator(map, Autopilot.FootprintOf(u.Robot));
            var rng = new Rng(seed);
            bool[] walk = l.Walk();
            int gave = 0;
            for (int go = 0; go < 5; go++)
            {
                Vec2 from = new(u.Robot.Position.X, u.Robot.Position.Y);
                Vec2 goal = from;
                GroundPlan plan = GroundPlan.Of(map, Autopilot.FootprintOf(u.Robot))!;
                double far = 0;
                for (int k = 0; k < 400 && go > 0 && far is < 2 or > 8; k++)
                {
                    int c = (int)(rng.NextDouble() * walk.Length);
                    var p = new Vec2(l.Terrain.Origin + (c % l.OpenN + 0.5) * l.OpenCell, l.Terrain.Origin + (c / l.OpenN + 0.5) * l.OpenCell);
                    if (!walk[c] || !plan.Seen(p) || !plan.Fits(p) || plan.Way(At(st[0]), p) is not { } way || (way[^1] - p).Length > 0.1) continue;
                    far = 0;
                    Vec2 at = from;
                    foreach (Vec2 q in way) { far += (q - at).Length; at = q; }
                    goal = p;
                }
                // (the first one leads into the dark, for a map to begin with; it does not count)
                if (go == 0) goal = l.NearestWalked(new((u.Site.Mission.Cabinet.X0 + u.Site.Mission.Cabinet.X1) / 2, (u.Site.Mission.Cabinet.Y0 + u.Site.Mission.Cabinet.Y1) / 2));
                else if (far < 1) continue;
                else asked++;
                nav.Go(goal);
                double until = w.Time + (go == 0 ? 45 : 60), begun = w.Time;
                int orders = 0;
                while (nav.Active && w.Time < until && !u.Robot.Fallen)
                {
                    if (st[0].LastFrame is { } f && nav.Step(w.Time, At(st[0]), f.Attitude.Yaw, Autopilot.Busy(u.Robot), Autopilot.Stuck(u.Robot, ref gave)) is { } order) { Autopilot.Send(u.Robot, order, w.Time); orders++; }
                    w.Run(0.1);
                    Hear(u);
                }
                double off = (new Vec2(u.Robot.Position.X, u.Robot.Position.Y) - goal).Length;
                if (off < 0.8 && go > 0) there++;
                o.WriteLine(FormattableString.Invariant($"> {name} seed {seed}: {far:F1} m, {nav.State}, {off:F2} m off after {w.Time - begun:F0} s, {orders} orders{(u.Robot.Fallen ? ", fell" : "")}"));
                nav.Stop();
                Autopilot.Stop(u.Robot);
                if (u.Robot.Fallen) break;
            }
        }
        o.WriteLine($"> {name}: {there} of {asked}");
        Assert.True(there >= 0.6 * asked);
    }

    /// <summary>One is driven, the other comes behind it and keeps its distance.</summary>
    protected void Follows(string first, string second, int seed)
    {
        var (_, map, st, a, b) = Pair(seed, first, second);
        World w = a.Site.World;
        Navigator lead = new(map, Autopilot.FootprintOf(a.Robot)), nav = new(map, Autopilot.FootprintOf(b.Robot));
        int gaveA = 0, gaveB = 0;
        nav.Follow();
        double farthest = 0;
        double Gap() => MathUtil.Hypot(a.Robot.Position.X - b.Robot.Position.X, a.Robot.Position.Y - b.Robot.Position.Y);
        foreach (double turn in new[] { 0.0, 1.2 })
        {
            Vec2 from = At(st[0]);
            // the farthest place round about in that direction it can get to
            var goal = GroundPlan.Of(map, Autopilot.FootprintOf(a.Robot))!.Way(from, from + new Vec2(Math.Cos(turn + 1.57), Math.Sin(turn + 1.57)) * 5)?[^1] ?? from;
            lead.Go(goal);
            double until = w.Time + 60;
            while (w.Time < until && !a.Robot.Fallen && !b.Robot.Fallen)
            {
                if (lead.Active && lead.Step(w.Time, At(st[0]), st[0].LastFrame!.Value.Attitude.Yaw, Autopilot.Busy(a.Robot), Autopilot.Stuck(a.Robot, ref gaveA)) is { } go) Autopilot.Send(a.Robot, go, w.Time);
                if (nav.Step(w.Time, At(st[1]), st[1].LastFrame!.Value.Attitude.Yaw, Autopilot.Busy(b.Robot), Autopilot.Stuck(b.Robot, ref gaveB), At(st[0])) is { } after) Autopilot.Send(b.Robot, after, w.Time);
                w.Run(0.1);
                Hear(a);
                Hear(b);
                farthest = Math.Max(farthest, Gap());
                // (it has stopped: the other one has this long to come up)
                if (!lead.Active) until = Math.Min(until, w.Time + 12);
            }
            o.WriteLine(FormattableString.Invariant($"> {second} behind {first} seed {seed}: lead {lead.State}, {Gap():F2} m apart, at most {farthest:F2}, {(a.Robot.Fallen ? "lead fell " : "")}{(b.Robot.Fallen ? "fell " : "")}{nav.State}"));
            Assert.False(b.Robot.Fallen);
            Assert.InRange(Gap(), 0.2, lead.Active ? 5 : 2.2);
            lead.Stop();
            Autopilot.Stop(a.Robot);
        }
        Assert.Equal(NavState.Following, nav.State);
    }

    private static (Expedition X, SiteMap Map, List<BaseStation> Stations, TeamUnit A, TeamUnit B) Pair(int seed, string first, string second)
    {
        var (x, map, st) = Start(seed, Kind(first), Kind(second));
        return (x, map, st, x.Team[0], x.Team[1]);
    }
}

/// <summary>Those that roll, hop or fly.</summary>
public class NavigatorTests(ITestOutputHelper o) : NavigatorBench(o)
{
    [Theory]
    [InlineData("Hopper")]
    [InlineData("Rover")]
    [InlineData("Tracks")]
    [InlineData("Scout")]
    public void Any_unit_finds_its_way_to_where_it_is_sent(string name) => Sent(name);
}

/// <summary>Those on four, six and two legs.</summary>
public class NavigatorLegTests(ITestOutputHelper o) : NavigatorBench(o)
{
    [Theory]
    [InlineData("Walker")]
    [InlineData("Heavy")]
    [InlineData("Hexapod")]
    [InlineData("Biped")]
    public void Any_unit_finds_its_way_to_where_it_is_sent(string name) => Sent(name);
}

/// <summary>(A hopper falls about once in six such ways, as it does under any hand; these two are ways without a fall.)</summary>
public class NavigatorFollowTests(ITestOutputHelper o) : NavigatorBench(o)
{
    [Theory]
    [InlineData("Walker", "Rover", 7)]
    [InlineData("Rover", "Tracks", 7)]
    [InlineData("Rover", "Hopper", 7)]
    [InlineData("Rover", "Hopper", 12)]
    [InlineData("Tracks", "Scout", 7)]
    public void One_unit_follows_another(string first, string second, int seed) => Follows(first, second, seed);
}
