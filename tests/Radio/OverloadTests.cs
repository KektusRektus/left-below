using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Radio;

/// <summary>Data is dear: too much of it brings a unit's network down for a while.</summary>
public class OverloadTests
{
    private readonly ITestOutputHelper _out;
    public OverloadTests(ITestOutputHelper output) => _out = output;

    public static IEnumerable<object[]> Units => UnitKind.All.Select(u => new object[] { u.Name });
    private static Expedition Run(UnitKind u, Pack? pack = null) => new(PlaySetup.Default(7) with { Unit = u, Pack = pack ?? Pack.Empty, Hazards = HazardLevel.None });

    private static ModuleSettings Greedy(ModuleSettings m) => m with
    {
        Lidar = m.Lidar is { } l ? l with { SendRate = 2000 } : null, Tof = m.Tof! with { Rate = 0 }, Camera = m.Camera! with { Period = 0.5 },
    };

    [Theory]
    [MemberData(nameof(Units))]
    public void What_a_unit_goes_in_with_fits(string name)
    {
        Expedition x = Run(UnitKind.All.First(u => u.Name == name));
        TeamUnit u = x.Team[0];
        World w = u.Site.World;
        if (u.Robot is Hopper h) { w.Run(2); Assert.NotNull(w.StartLaser(h)); }
        double most = 0;
        for (int i = 0; i < 40; i++) { w.Run(0.5); most = Math.Max(most, u.Link.Load); }
        _out.WriteLine($"> {name}: at most {most * 100:F0} % of the channel, now {u.Link.Load * 100:F0} %, queue {u.Link.Queued}, falls {u.Link.Falls}");
        Assert.Equal(0, u.Link.Falls);
        if (u.Robot is WalkerRobot) Assert.InRange(most, 0.2, 0.85);
    }

    [Fact]
    public void Too_much_brings_the_network_down_and_it_comes_back()
    {
        Expedition x = Run(UnitKind.Tracks, Pack.Of("camera"));
        TeamUnit u = x.Team[0];
        World w = u.Site.World;
        w.Run(2);
        u.Robot.Configure(Greedy(u.Robot.Modules));
        double t0 = w.Time;
        while (!u.Link.Down && w.Time < t0 + 30) w.Run(0.1);
        _out.WriteLine($"> fell after {w.Time - t0:F1} s");
        Assert.True(u.Link.Down);
        Assert.InRange(w.Time - t0, 5, 12);
        double down = w.Time;
        long got = u.Link.BytesReceived;
        ((WalkerRobot)u.Robot).Input.Velocity = new Vec2(0.4, 0);
        w.Run(5);
        Assert.False(u.Link.SendCommand());
        Assert.Equal(got, u.Link.BytesReceived);
        Assert.True(((WalkerRobot)u.Robot).Velocity.Length < 0.05, "it goes on without its operator");
        while (u.Link.Down) w.Run(0.1);
        Assert.InRange(w.Time - down, 14.5, 15.5);
        u.Robot.Configure(x.Setup.Thrifty(u.Robot.Modules)); // sent less in time: it holds
        w.Run(20);
        Assert.Equal(1, u.Link.Falls);
        Assert.True(u.Link.BytesReceived > got);
    }

    [Fact]
    public void A_fibre_carries_everything()
    {
        Expedition x = Run(UnitKind.Tracks, Pack.Of("camera", "fibre"));
        TeamUnit u = x.Team[0];
        u.Site.World.Run(1);
        u.Robot.Configure(Greedy(u.Robot.Modules));
        u.Site.World.Run(15);
        Assert.Equal(0, u.Link.Falls);
        Assert.InRange(u.Link.Load, 0.1, 0.5);
    }
}
