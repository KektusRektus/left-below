using System;
using System.Linq;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace Saltopto.Tests.Walkers;

/// <summary>The passage check: a walker squeezes through a hole hardly bigger than its body and stops at one that is
/// smaller.</summary>
public class PassageTests
{
    private readonly ITestOutputHelper _out;
    public PassageTests(ITestOutputHelper o) => _out = o;

    /// <summary>A wall across the way at x = 0 with a hole <paramref name="width"/> × <paramref name="height"/>.</summary>
    private static Terrain Wall(double width, double height, double thick = 0.25, double holeY = 0)
    {
        var t = new Terrain(10, 0.05);
        t.AddAabb(0, -3, 0, thick, holeY - width / 2, 1.5, Materials.Concrete, "wall");
        t.AddAabb(0, holeY + width / 2, 0, thick, 3, 1.5, Materials.Concrete, "wall");
        if (height < 1.5) t.AddAabb(0, holeY - width / 2, height, thick, holeY + width / 2, 1.5, Materials.Concrete, "wall");
        t.BuildGrid();
        return t;
    }

    private Quadruped Walk(Terrain t, double y, double yaw, double seconds, out PassageState last, out bool seen)
    {
        var q = new Quadruped(new QuadrupedParams(), t, new TerrainFootholds(t), new Vec2(-0.7, y), yaw);
        q.Input.Gait = WalkerGait.Auto;
        q.Run(0.5);
        q.Input.Velocity = new Vec2(0.2, 0);
        seen = false;
        PassageState s = q.Passing;
        for (double x = 0; x < seconds && q.Position.X < 0.75 && !q.Fallen; x += 0.02)
        {
            q.Run(0.02);
            if (q.Passing != s) { s = q.Passing; _out.WriteLine($"{q.Time:F1} s: {s} at {q.Position.X:F2} {q.Position.Y:F3} {q.Position.Z:F2} yaw {q.Attitude.Yaw / MathUtil.Deg:F1}"); }
            seen |= s == PassageState.Through;
        }
        last = q.Passing;
        _out.WriteLine($"{q.Time:F1} s: end at {q.Position.X:F2} {q.Position.Y:F3} {q.Position.Z:F2}, slips {q.FootSlips}, fallen {q.Fallen}, stalled {q.Stalled}");
        return q;
    }

    /// <summary>Not a lucky start: every mix of weight, hole, offset, angle and distance to the wall has to get through
    /// (the gait phase it arrives in differs each time).</summary>
    [Fact]
    public void It_gets_through_from_any_start()
    {
        var runs = (from mass in new[] { 1.17, 1.4, 1.6 }
            from hole in new[] { (W: 0.18, H: 1.5, L: 0.2), (W: 0.21, H: 1.5, L: 0.2), (W: 0.19, H: 0.22, L: 0.2), (W: 0.19, H: 0.24, L: 0.8) }
            from start in new[] { (X: -0.7, Y: 0.02, Yaw: 0.0), (X: -0.83, Y: -0.03, Yaw: 5.0), (X: -0.76, Y: 0.05, Yaw: -6.0), (X: -0.9, Y: 0.0, Yaw: 0.0) }
            select (mass, hole, start)).ToArray();
        var bad = new string?[runs.Length];
        System.Threading.Tasks.Parallel.For(0, runs.Length, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 6 }, k =>
        {
            var (mass, hole, start) = runs[k];
            Terrain t = Wall(hole.W, hole.H, hole.L);
            var q = new Quadruped(new QuadrupedParams { BodyMass = mass }, t, new TerrainFootholds(t), new Vec2(start.X, start.Y), start.Yaw * MathUtil.Deg);
            q.Input.Gait = WalkerGait.Auto;
            q.Run(0.5);
            q.Input.Velocity = new Vec2(0.2, 0);
            double goal = hole.L + 0.5;
            while (q.Time < 90 && q.Position.X < goal && !q.Fallen) q.Run(0.02);
            if (q.Position.X < goal) bad[k] = $"{mass} kg, hole {hole}, start {start}: x {q.Position.X:F2} after {q.Time:F0} s, fallen {q.Fallen}, {q.Passing}";
        });
        Assert.True(bad.All(b => b is null), string.Join("\n", bad.Where(b => b is not null)));
    }

    [Theory]
    [InlineData(0.18, 1.5, 0.0, 0.0)]   // 2 cm wider than the body
    [InlineData(0.175, 1.5, 0.04, 6)]   // off the middle and turned a little
    [InlineData(0.20, 0.215, 0.0, 0.0)] // low: it has to crouch too
    [InlineData(0.18, 0.25, -0.05, -5)]
    public void It_squeezes_through_a_hole_hardly_bigger_than_its_body(double width, double height, double y, double yawDeg)
    {
        Quadruped q = Walk(Wall(width, height), y, yawDeg * MathUtil.Deg, 60, out PassageState last, out bool through);
        Assert.False(q.Fallen);
        Assert.True(through, "never squeezed");
        Assert.True(q.Position.X > 0.6, $"stopped at x = {q.Position.X:F2}");
        Assert.Equal(PassageState.Clear, last);
        q.Input.Velocity = new Vec2(0, 0);
        q.Run(3);
        Assert.InRange(q.Position.Z + q.Params.Hip.Z, q.Params.StandHeight - 0.03, q.Params.StandHeight + 0.03); // stands up again
    }

    [Theory]
    [InlineData(0.155, 1.5)] // narrower than the body
    [InlineData(0.25, 0.17)] // lower than it can crouch
    public void It_stops_in_front_of_a_hole_smaller_than_its_body(double width, double height)
    {
        Quadruped q = Walk(Wall(width, height), 0, 0, 15, out PassageState last, out bool through);
        Assert.False(q.Fallen);
        Assert.False(through);
        Assert.Equal(PassageState.TooTight, last);
        Assert.True(q.Position.X < -0.1);
    }

    [Fact]
    public void A_long_low_duct_and_backing_out_of_it()
    {
        Terrain t = Wall(0.19, 0.22, 0.9);
        Quadruped q = Walk(t, 0, 0, 14, out _, out bool through);
        Assert.True(through);
        double inX = q.Position.X;
        q.Input.Velocity = new Vec2(-0.2, 0);
        q.Run(14);
        _out.WriteLine($"in to {inX:F2}, backed out to {q.Position.X:F2}, {q.Passing}");
        Assert.False(q.Fallen);
        Assert.True(q.Position.X < inX - 0.15);
    }

    [Fact]
    public void An_open_floor_never_triggers_it()
    {
        var t = new Terrain(10, 0.05);
        t.BuildGrid();
        var q = new Quadruped(new QuadrupedParams(), t, new TerrainFootholds(t), new Vec2(-1, 0));
        q.Input.Velocity = new Vec2(0.1, 0);
        for (int i = 0; i < 50; i++) { q.Run(0.1); Assert.Equal(PassageState.Clear, q.Passing); }
    }
}
