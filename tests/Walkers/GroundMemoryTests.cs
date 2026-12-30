using System;
using LeftBelow.Sim;
using LeftBelow.Sim.Firmware;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Sensors;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Walkers;

/// <summary>What a unit knows of the ground ahead from its own points, and what it does about it.</summary>
public class GroundMemoryTests
{
    private readonly ITestOutputHelper _out;
    public GroundMemoryTests(ITestOutputHelper output) => _out = output;

    private static GroundMemory Strip(double to, Func<double, double> height)
    {
        var g = new GroundMemory();
        for (double x = 0.2; x < to; x += 0.03) for (double y = -0.3; y <= 0.3; y += 0.03) g.Add(new Vec3(x, y, height(x)), 1);
        return g;
    }

    private static GroundAhead Look(GroundMemory g, double time = 1) => g.Look(new Vec2(0, 0), 0, 0, 0.12, 0.3, time);

    [Fact]
    public void It_knows_how_far_it_has_seen_and_what_lies_there()
    {
        Assert.InRange(Look(Strip(2, _ => 0)).Seen, 1.85, 2.05);
        Assert.InRange(Look(Strip(2, _ => 0)).Lump, 0, 0.005);
        Assert.InRange(Look(Strip(3, x => x is > 0.5 and < 0.65 ? 0.05 : 0)).Lump, 0.03, 0.055);
        Assert.InRange(Look(Strip(3, x => x > 1.2 ? 0.6 : 0)).Seen, 1.0, 1.25); // a wall
        Assert.True(Look(Strip(3, x => 0.2 * x)).Seen > 2.8 && Look(Strip(3, x => 0.2 * x)).Lump < 0.045); // a ramp is no lump
        Assert.Equal(0.3, Look(new GroundMemory()).Seen);
        Assert.Equal(0.3, Look(Strip(2, _ => 0), 1 + 2 * GroundMemory.Keeps).Seen); // long ago
    }

    /// <summary>In the world, with its own sensors: it sees the floor, runs over it, and lifts its feet before a kerb.</summary>
    [Fact]
    public void It_runs_only_as_far_as_it_has_seen()
    {
        var t = new Terrain(40, 0.05);
        t.AddAabb(4, -3, 0, 4.12, 3, 0.05, Materials.Concrete, "kerb");
        t.AddAabb(9, -3, 0, 9.3, 3, 1.5, Materials.Concrete, "wall");
        t.BuildGrid();
        var p = new WalkerParams();
        var w = new World(t);
        WalkerRobot u = w.AddWalker(p, new Rng(4), new Vec2(-8, 0), 0, tofRng: new Rng(5));
        u.Input.Gait = WalkerGait.Auto;
        double top = 0, lump = 0, seen = 0, close = 0;
        for (int k = 0; k < 1400; k++)
        {
            u.Input.Velocity = new Vec2(p.Chassis.RunSpeed, 0);
            w.Run(0.01);
            top = Math.Max(top, u.Drive.Velocity.X);
            if (u.Input.Ahead is { } a)
            {
                seen = Math.Max(seen, a.Seen);
                if (u.Position.X is > 3.2 and < 3.7) lump = Math.Max(lump, a.Lump);
            }
            if (u.Position.X > 8.3) close = Math.Max(close, u.Drive.Velocity.X);
        }
        _out.WriteLine($"> saw {seen:F1} m ahead, ran {top:F2} m/s, a kerb of {lump * 100:F0} cm, {close:F2} m/s before the wall, at {u.Position.X:F1}");
        Assert.False(u.Fallen);
        Assert.True(seen > 1.5 && top > 3 * p.Chassis.TopSpeed);
        Assert.InRange(lump, 0.02, 0.07);
        Assert.True(close < 1.5 && u.Position.X < 8.9);
    }

    /// <summary>What was cut away or pushed aside it forgets as soon as its rays go through there; a wall it still sees it keeps.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void It_forgets_what_rays_go_through(bool taken)
    {
        var t = new Terrain(20, 0.05);
        if (!taken) t.AddAabb(1.0, -0.6, 0, 1.3, 0.6, 0.25, Materials.Concrete, "block");
        t.BuildGrid();
        var w = new World(t);
        WalkerRobot u = w.AddWalker(new WalkerParams(), new Rng(4), new Vec2(0, 0), 0, tofRng: new Rng(5));
        w.Run(1);
        double level = u.Estimator!.Position.Z - u.Position.Z;
        for (int k = -8; k <= 8; k++) u.Ground.Add(new Vec3(1.03, 0.06 * k, level + 0.2), w.Time);
        Assert.InRange(u.Ground.Height(1.03, 0, w.Time)!.Value - level, 0.1, 0.25);
        w.Run(2);
        double? now = u.Ground.Height(1.03, 0, w.Time) - level;
        _out.WriteLine($"> {(taken ? "taken away" : "still there")}: remembers {now * 100:F0} cm there");
        if (taken) Assert.True(now is null or < 0.05); else Assert.True(now > 0.06);
    }
}
