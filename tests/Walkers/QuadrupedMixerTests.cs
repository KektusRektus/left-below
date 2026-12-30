using System;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Walkers;

/// <summary>The gait mixer: it trots when asked to hurry on even ground, crawls when asked to go slowly, and slows
/// and changes to the crawl before broken ground; the mix moves smoothly.</summary>
public class QuadrupedMixerTests
{
    private readonly ITestOutputHelper _out;
    public QuadrupedMixerTests(ITestOutputHelper output) => _out = output;

    private static Terrain Flat(Action<Terrain>? build = null)
    {
        var t = new Terrain(10, 0.05);
        build?.Invoke(t);
        t.BuildGrid();
        return t;
    }

    private static Quadruped Auto(Terrain t, Vec2 at, double speed)
    {
        var q = new Quadruped(new QuadrupedParams(), t, new TerrainFootholds(t), at);
        q.Input.Gait = WalkerGait.Auto;
        q.Run(1);
        q.Input.Velocity = new Vec2(speed, 0);
        return q;
    }

    [Fact]
    public void Asked_to_hurry_on_even_ground_it_trots()
    {
        var q = Auto(Flat(), new Vec2(-2, 0), 0.4);
        double maxStep = 0, prev = q.GaitMix;
        for (int i = 0; i < 6000; i++)
        {
            q.Step();
            maxStep = Math.Max(maxStep, Math.Abs(q.GaitMix - prev));
            prev = q.GaitMix;
        }
        _out.WriteLine($"gait {q.Gait}, mix {q.GaitMix:F2} (demand {q.MixDemand:F2} ground {q.MixGround:F2} steady {q.MixSteady:F2}), " +
                       $"speed {q.Velocity.X:F2} m/s, biggest mix change in a tick {maxStep:F4}");
        Assert.Equal(WalkerGait.Trot, q.Gait);
        Assert.True(q.GaitMix > 0.8);
        Assert.True(q.Velocity.X > 0.25, $"only {q.Velocity.X:F2} m/s");
        Assert.True(maxStep < 0.01, "the mix jumps");
        Assert.False(q.Fallen);
    }

    [Fact]
    public void Asked_to_go_slowly_it_crawls()
    {
        var q = Auto(Flat(), new Vec2(-1, 0), 0.08);
        q.Run(6);
        _out.WriteLine($"gait {q.Gait}, mix {q.GaitMix:F2}");
        Assert.Equal(WalkerGait.Crawl, q.Gait);
        Assert.True(q.GaitMix < 0.05);
    }

    [Fact]
    public void Hurrying_toward_a_step_it_gets_onto_it_without_a_fall()
    {
        // a 10 cm step up across the way at x = 0.5 (more than a trot step)
        var t = Flat(t => t.AddBox(new Vec3(1.5, 0, 0.05), new Vec3(2, 3, 0.1), 0, "step"));
        var q = Auto(t, new Vec2(-2.5, 0), 0.4);
        bool trotted = false;
        double up = double.NaN;
        for (int i = 0; i < 30000 && double.IsNaN(up); i++)
        {
            q.Step();
            trotted |= q.Gait == WalkerGait.Trot;
            if (q.Position.X > 1.0) up = i * Quadruped.Dt;
        }
        _out.WriteLine($"> trotted {trotted}, on the step after {up:F1} s, at x {q.Position.X:F2} z {q.Position.Z:F2} gait {q.Gait}");
        // (it does not slow down before it, the operator wants it that way: what it cannot trot over it crawls over)
        Assert.True(trotted, "it never trotted");
        Assert.False(q.Fallen);
        Assert.True(up < 20, "it did not get onto the step");
    }

    [Fact]
    public void By_hand_the_gait_stays_as_chosen_and_the_mix_is_still_shown()
    {
        var t = Flat();
        var q = new Quadruped(new QuadrupedParams(), t, new TerrainFootholds(t), new Vec2(-2, 0));
        q.Input.Gait = WalkerGait.Crawl;
        q.Input.Velocity = new Vec2(0.4, 0);
        q.Run(5);
        _out.WriteLine($"gait {q.Gait}, mix {q.GaitMix:F2}");
        Assert.Equal(WalkerGait.Crawl, q.Gait);
        Assert.True(q.GaitMix > 0.8);
    }
}
