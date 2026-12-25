using System;
using System.Linq;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Walkers;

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

    /// <summary>Found in play: it met the gap in the middle of a trotting step and stood there with two feet in the
    /// air for good.</summary>
    [Fact]
    public void It_ducks_under_a_low_beam_out_of_a_trot()
    {
        int trotted = 0;
        for (int k = 0; k < 8; k++)
        {
            Terrain t = Wall(3, 0.245, 0.1);
            var q = new Quadruped(new QuadrupedParams(), t, new TerrainFootholds(t), new Vec2(-1.1 - 0.02 * k, 0));
            q.Input.Gait = WalkerGait.Auto;
            q.Run(0.5);
            q.Input.Velocity = new Vec2(0.4, 0);
            bool trot = false;
            while (q.Time < 60 && q.Position.X < 0.6 && !q.Fallen)
            {
                PassageState before = q.Passing;
                WalkerGait gait = q.Gait;
                q.Run(0.02);
                trot |= before == PassageState.Clear && q.Passing == PassageState.Aligning && gait == WalkerGait.Trot;
            }
            if (trot) trotted++;
            Assert.True(q.Position.X >= 0.6, $"start {k}: x {q.Position.X:F2} after {q.Time:F0} s, {q.Passing}, fallen {q.Fallen}");
        }
        Assert.True(trotted > 0, "never met it trotting");
    }

    private static Terrain Posts(params (double X, double Y)[] at)
    {
        var t = new Terrain(10, 0.05);
        foreach (var (x, y) in at) t.AddAabb(x - 0.025, y - 0.025, 0, x + 0.025, y + 0.025, 0.7, Materials.Wood, "table");
        t.BuildGrid();
        return t;
    }

    /// <summary>Two table legs close together beside the way: the gap between them is no reason to stop.</summary>
    [Fact]
    public void Table_legs_beside_the_way_do_not_stop_it()
    {
        foreach (double y in new[] { 0.118, 0.09, -0.12 })
        {
            Quadruped q = Walk(Posts((0, y), (0, y + Math.Sign(y) * 0.12)), 0, 0, 40, out _, out _);
            Assert.False(q.Fallen, $"fell with a leg at {y}");
            Assert.True(q.Position.X > 0.6, $"leg at {y}: stopped at x = {q.Position.X:F2}");
        }
    }

    [Fact]
    public void Told_to_crawl_or_forced_it_stops_trotting()
    {
        foreach (bool force in new[] { false, true })
        {
            var t = new Terrain(10, 0.05);
            t.BuildGrid();
            var q = new Quadruped(new QuadrupedParams(), t, new TerrainFootholds(t), new Vec2(-2, 0));
            q.Input.Gait = WalkerGait.Auto;
            q.Input.Velocity = new Vec2(0.4, 0);
            q.Run(3);
            Assert.Equal(WalkerGait.Trot, q.Gait);
            if (force) q.Input.Force = true; else q.Input.Gait = WalkerGait.Crawl;
            q.Run(1);
            Assert.Equal(WalkerGait.Crawl, q.Gait);
        }
    }

    /// <summary>Forced, it does not hold back in front of a gap it takes for too tight.</summary>
    [Fact]
    public void Forced_it_pushes_on_where_it_would_stop()
    {
        double Reach(bool force)
        {
            Terrain t = Wall(0.155, 1.5);
            var q = new Quadruped(new QuadrupedParams(), t, new TerrainFootholds(t), new Vec2(-0.7, 0));
            q.Input.Force = force;
            q.Run(0.5);
            q.Input.Velocity = new Vec2(0.2, 0);
            q.Run(20);
            Assert.False(q.Fallen);
            return q.Position.X;
        }
        double held = Reach(false), forced = Reach(true);
        _out.WriteLine($"> held {held:F3}, forced {forced:F3}");
        Assert.True(forced > held + 0.03);
    }

    /// <summary>The six-legged unit stops before a drop it cannot climb down; forced, it goes over.</summary>
    [Fact]
    public void Forced_a_stepping_unit_goes_over_a_drop()
    {
        double Reach(bool force)
        {
            var t = new Terrain(10, 0.05);
            t.AddAabb(-3, -2, 0, 0, 2, 0.25, Materials.Concrete, "ledge");
            t.BuildGrid();
            var s = new LeftBelow.Sim.Robots.Locomotion.Stepper(LeftBelow.Sim.Robots.Locomotion.StepperParams.Hexapod, t, new Vec2(-0.8, 0), 0);
            s.Input.Force = force;
            s.Input.Velocity = new Vec2(0.2, 0);
            for (int i = 0; i < 12000; i++) s.Step();
            return s.Position.X;
        }
        double held = Reach(false), forced = Reach(true);
        _out.WriteLine($"> held {held:F2}, forced {forced:F2}");
        Assert.True(held < 0);
        Assert.True(forced > held + 0.1);
    }
}
