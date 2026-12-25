using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Play;

/// <summary>A drone that was carried flies again.</summary>
public class DroneAfterRideTests
{
    private readonly ITestOutputHelper _out;
    public DroneAfterRideTests(ITestOutputHelper output) => _out = output;

    private static void Run(Expedition x, double seconds)
    {
        for (int i = 0; i < seconds * 20; i++) { foreach (Site? s in x.Sites) if (s is { World.Units.Count: > 0 }) s.World.Run(0.05); x.Step(); }
    }

    /// <summary>It is set down in front of its carrier, often facing a wall, and climbs along that wall.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(9)]
    [InlineData(11)]
    public void It_takes_off_towards_a_wall_without_falling(int seed)
    {
        var team = new List<Crew> { new(UnitKind.Heavy, Pack.Empty), new(UnitKind.Scout, Pack.Empty) { On = 0 } };
        var x = new Expedition(PlaySetup.Default(seed).With(team));
        var d = (WalkerRobot)x.Team[1].Robot;
        d.Input.SitUp = true;
        Run(x, 4);
        string said = x.Dock(x.Team[0]);
        Assert.Contains("takeoff", said);
        Run(x, 1);
        Vec3 from = d.Position;
        d.Input.SitUp = false;
        d.Input.Velocity = new Vec2(1, 0);
        Run(x, 6);
        _out.WriteLine($"> {seed}: {MathUtil.Hypot(d.Position.X - from.X, d.Position.Y - from.Y):F2} m on, {d.Drive.Status}, fell {d.Drive.Recoveries}x, held up {d.Drive.Stalled}");
        Assert.False(d.Fallen);
        Assert.Equal(0, d.Drive.Recoveries);
        Assert.True(d.Airborne);
        // and it comes away from the wall
        Vec3 wall = d.Position;
        d.Input.Velocity = new Vec2(-0.6, 0);
        Run(x, 1.5);
        Assert.True(MathUtil.Hypot(d.Position.X - wall.X, d.Position.Y - wall.Y) > 0.3);
    }

    [Theory]
    [InlineData(false, 7)]
    [InlineData(true, 7)]
    [InlineData(true, 3)]
    [InlineData(true, 11)]
    public void A_drone_flies_after_its_ride(bool fromTheStart, int seed)
    {
        var team = new List<Crew> { new(UnitKind.Heavy, Pack.Empty), new(UnitKind.Scout, Pack.Empty) { On = fromTheStart ? 0 : null } };
        var x = new Expedition((PlaySetup.Default(seed) with { Difficulty = Difficulty.Empty, Hazards = HazardLevel.None }).With(team));
        TeamUnit big = x.Team[0], small = x.Team[1];
        var b = (WalkerRobot)big.Robot;
        var d = (WalkerRobot)small.Robot;
        Run(x, 2);
        if (!fromTheStart)
        {
            b.Drive.Reset(new Vec2(d.Position.X - 0.7, d.Position.Y), 0);
            Assert.True(d.Airborne);
            x.Dock(big);
        }
        Assert.Same(big, small.Carrier);
        for (int round = 0; round < 3; round++)
        {
            b.Input.Velocity = new Vec2(0.2, 0);
            Run(x, 4);
            b.Input.Velocity = new Vec2(0, 0);
            Run(x, 1);
            string said = x.Dock(big);
            Assert.True(small.Carrier is null, said);
            d.Input.SitUp = true; // as the operator's side has it: on the floor until told to fly
            Run(x, 2);
            Vec3 floor = d.Position;
            string before = $"{d.Drive.Status}, fallen {d.Fallen}, armed {d.Armed}, trapped {d.Trapped}, limp {d.Limp is not null}, soc {d.Battery.Soc:F2}, pilot {d.Pilot?.State}";
            d.Input.SitUp = false;
            Run(x, 3);
            double up = d.Position.Z - floor.Z;
            Vec3 from = d.Position;
            d.Input.Velocity = new Vec2(0.4, 0);
            Run(x, 2);
            d.Input.Velocity = new Vec2(0, 0);
            _out.WriteLine($"> {round}: {said} | {before} | up {up * 100:F0} cm, then {MathUtil.Hypot(d.Position.X - from.X, d.Position.Y - from.Y) * 100:F0} cm on, {d.Drive.Status}, fallen {d.Fallen}, heard {small.Site.World.Time - small.Link.LastAckTime:F2} s ago");
            Assert.True(up > 0.3 && !d.Fallen);
            d.Drive.Reset(new Vec2(floor.X, floor.Y), 0); // (back to where it was set down)
            Run(x, 1);
            said = x.Dock(big);
            Assert.True(ReferenceEquals(small.Carrier, big), said);
        }
    }
}
