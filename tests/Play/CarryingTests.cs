using System;
using System.Collections.Generic;
using System.Linq;
using Saltopto.Base;
using Saltopto.Base.Mapping;
using Saltopto.Sim;
using Saltopto.Sim.Missions;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Play;
using Saltopto.Sim.Robots;
using Saltopto.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace Saltopto.Tests.Play;

/// <summary>Big units carry small ones.</summary>
public class CarryingTests
{
    private readonly ITestOutputHelper _out;
    public CarryingTests(ITestOutputHelper output) => _out = output;

    private static Expedition Go(UnitKind big, params UnitKind[] small)
    {
        var team = new List<Crew> { new(big, Pack.Empty) };
        foreach (UnitKind k in small) team.Add(new Crew(k, Pack.Empty));
        return new Expedition((PlaySetup.Default(7) with { Floors = 2, Return = true, Difficulty = new Difficulty("Empty", 0, new Saltopto.Sim.Creatures.ThingParams()) }).With(team));
    }

    private static double Gap(TeamUnit a, TeamUnit b) => MathUtil.Hypot(a.Robot.Position.X - b.Robot.Position.X, a.Robot.Position.Y - b.Robot.Position.Y);

    private static void Run(Expedition x, double seconds)
    {
        for (int i = 0; i < seconds * 20; i++) { foreach (Site? s in x.Sites) if (s is { World.Units.Count: > 0 }) s.World.Run(0.05); x.Step(); }
    }

    [Theory]
    [InlineData("Hexapod", "Scout")]
    [InlineData("Heavy", "Hopper")]
    [InlineData("Tracks", "Scout")]
    [InlineData("Tracks", "Hopper")]
    public void A_big_unit_takes_a_small_one_along_and_sets_it_down(string bigName, string smallName)
    {
        UnitKind Kind(string n) => Array.Find(UnitKind.All, k => k.Name == n)!;
        Expedition x = Go(Kind(bigName), Kind(smallName));
        TeamUnit big = x.Team[0], small = x.Team[1];
        Run(x, 1);
        var b = (WalkerRobot)big.Robot;
        // the small one starts within reach, or the big one is put next to it
        if (Gap(big, small) > 1.1) b.Drive.Reset(new Vec2(small.Robot.Position.X - 0.7, small.Robot.Position.Y), 0);
        small.Robot.Hurt(0.2);
        double whole = small.Robot.Integrity;
        string said = x.Dock(big);
        Assert.True(ReferenceEquals(small.Carrier, big), said);
        Assert.Single(big.Site.World.Units);
        Assert.StartsWith("It is aboard", x.Use(small));
        Vec3 from = b.Position;
        b.Input.Velocity = new Vec2(0.5 * b.Params.Chassis.TopSpeed, 0);
        Run(x, 4);
        b.Input.Velocity = new Vec2(0, 0);
        Run(x, 1);
        Assert.True((small.Robot.Position - b.Position).Length < 0.5);
        said = x.Dock(big);
        Assert.True(small.Carrier is null, said);
        Assert.Equal(2, big.Site.World.Units.Count);
        Assert.InRange(Gap(big, small), 0.25, 1.1);
        Run(x, 2);
        _out.WriteLine($"> {bigName} carried {smallName} {(b.Position - from).Length:F1} m, set down {Gap(big, small):F2} m away: {said}");
        Assert.False(small.Robot.Fallen);
        Assert.False(b.Fallen);
        Assert.Equal(whole, small.Robot.Integrity, 6);
        Assert.True(small.Site.World.Time - small.Link.LastAckTime < 0.5);
        if (small.Robot is WalkerRobot { Pilot: { } p }) Assert.Equal(0, p.Returns);
        if (small.Robot is Hopper h) Assert.Equal(0, h.Recovery!.Retraces);
        Assert.Equal(new[] { "dock", "undock" }, big.Site.World.Events.Where(e => e.Kind is "dock" or "undock").Select(e => e.Kind));
    }

    [Fact]
    public void It_starts_from_where_the_carrier_believes_it_is_and_its_map_fits()
    {
        Expedition x = Go(UnitKind.Hexapod, UnitKind.Scout);
        TeamUnit big = x.Team[0], small = x.Team[1];
        var b = (WalkerRobot)big.Robot;
        var level = big.Site.Level;
        BaseStation Station(TeamUnit u)
        {
            var s = new BaseStation(new BaseStationParams { StanceFloor = true, SpinScan = true, PoseGraph = true }, new MapBounds(level.Terrain.Origin, level.Terrain.Size));
            u.Link.Delivered = s.Receive;
            u.Link.CorrectionSource = () => s.Correction;
            return s;
        }
        BaseStation sb = Station(big), ss = Station(small);
        var site = new SiteMap();
        site.Join(sb);
        site.Join(ss);
        Run(x, 1);
        if (Gap(big, small) > 1.1) b.Drive.Reset(new Vec2(small.Robot.Position.X - 0.7, small.Robot.Position.Y), 0);
        x.Dock(small);
        Assert.NotNull(small.Carrier);
        b.Input.TurnRate = 0.4;
        Run(x, 6);
        b.Input.TurnRate = 0;
        Run(x, 0.5);
        x.Dock(big);
        Assert.Null(small.Carrier);
        Run(x, 2);
        Vec3 at = ss.LastFrame!.Value.Position, p = small.Robot.Position;
        double off = MathUtil.Hypot(at.X - p.X, at.Y - p.Y);
        _out.WriteLine($"> scout believed {off * 100:F0} cm off after the ride, height {(at.Z - p.Z) * 100:F0} cm");
        Assert.True(off < 0.12);
        Assert.True(Math.Abs(at.Z - p.Z) < 0.08);
    }

    [Fact]
    public void Down_the_lift_together_and_charged_on_the_way()
    {
        Expedition x = Go(UnitKind.Heavy, UnitKind.Scout, UnitKind.Hopper);
        TeamUnit big = x.Team[0];
        var b = (WalkerRobot)big.Robot;
        Run(x, 0.5);
        foreach (TeamUnit s in new[] { x.Team[1], x.Team[2] })
        {
            b.Drive.Reset(new Vec2(s.Robot.Position.X - 0.8, s.Robot.Position.Y), 0);
            Assert.Contains("aboard", x.Dock(s));
        }
        Assert.Equal(2, x.Aboard(big).Count);
        x.Team[1].Robot.Battery.Draw(400, 4, 5);
        double soc = x.Team[1].Robot.Battery.Soc;
        Assert.True(soc < 0.9);
        b.Drive.Reset(big.Site.Level.Lift!.Value, 0);
        Run(x, 0.3);
        Assert.StartsWith("The lift goes", x.Use(big));
        Run(x, Expedition.RideTime + 1);
        _out.WriteLine($"> at {b.Position}, lift {x.Sites[0]!.Level.Lift}, {b.Drive.Status}, ride {big.Ride}");
        Assert.Equal(1, big.Site.Floor);
        Assert.All(x.Aboard(big), s => Assert.Equal(1, s.Site.Floor));
        Assert.Equal(2, x.Aboard(big).Count);
        Assert.True(x.Team[1].Robot.Battery.Soc > soc);
        string said = x.Dock(big);
        _out.WriteLine($"> {said}; scout {soc:F2} -> {x.Team[1].Robot.Battery.Soc:F2}");
        Assert.Empty(x.Aboard(big));
        Assert.Equal(3, big.Site.World.Units.Count);
        Run(x, 1);
        x.Check(_ => new MissionEvidence(0, (_, _) => 0));
        Assert.Equal(MissionResult.Running, x.Result);
    }

    [Fact]
    public void A_wreck_lets_go_of_what_it_carried()
    {
        Expedition x = Go(UnitKind.Tracks, UnitKind.Scout);
        TeamUnit big = x.Team[0], small = x.Team[1];
        Run(x, 0.5);
        ((WalkerRobot)big.Robot).Drive.Reset(new Vec2(small.Robot.Position.X - 0.7, small.Robot.Position.Y), 0);
        x.Dock(big);
        Assert.NotNull(small.Carrier);
        big.Robot.Hurt(99);
        Run(x, 0.2);
        Assert.True(big.Lost);
        Assert.Null(small.Carrier);
        Assert.False(small.Lost);
        Assert.Contains(small.Robot, big.Site.World.Units);
    }
}
