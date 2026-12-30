using System;
using System.Linq;
using System.Threading.Tasks;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Walkers;

/// <summary>What the four-legged units do on broken ground: over what a ceiling leaves on the floor they go on, slower, and
/// do not trip over their own feet.</summary>
public class RoughGroundTests
{
    private readonly ITestOutputHelper _out;
    public RoughGroundTests(ITestOutputHelper output) => _out = output;

    private static ChassisParams Kind(string name) => name == "heavy" ? HeavyParams.Standard : new QuadrupedParams();

    /// <summary>Six metres with five heaps of a fallen ceiling across the way, and an operator who only holds forward and
    /// steers.</summary>
    private static (double Seconds, int Falls, bool There) Cross(string kind, int seed)
    {
        var t = new Terrain(12, 0.05);
        var r = new Rng(seed * 31 + 5);
        for (int k = 0; k < 5; k++)
            Rubble.Heap(t, new Rng((int)(r.NextDouble() * 1e6)), new Vec2(-2.6 + 1.3 * k, -0.35 + 0.7 * r.NextDouble()), 0.4, 0, 11, 0.36,
                Rubble.Stuff.Concrete, (x, y, _) => t.TopAt(x, y) < 0.15);
        t.BuildGrid();
        ILocomotion d = Kind(kind).Create(t, new Vec2(-4, 0), 0);
        double time = 0, side = 0, stuck = 0;
        int falls = 0;
        bool was = false;
        for (; time < 120 && d.Position.X < 3.4; time += 0.05)
        {
            double off = MathUtil.Clamp(-0.6 * (d.Position.Y - side), -0.5, 0.5) - d.Attitude.Yaw, x = d.Position.X;
            bool back = stuck > 3;
            d.Input.Velocity = new Vec2(back ? -0.2 : d.Chassis.TopSpeed, 0);
            d.Input.TurnRate = back ? 0 : MathUtil.Clamp(2.5 * off, -0.6, 0.6);
            for (int k = 0; k < 50; k++) d.Step();
            stuck = back || d.Position.X - x < 0.001 ? stuck + 0.05 : Math.Max(0, stuck - 0.1);
            if (stuck > 5) { stuck = 0; side = -0.8 + 1.6 * r.NextDouble(); }
            if (d.Fallen && !was) falls++;
            was = d.Fallen;
        }
        return (time, falls, d.Position.X >= 3.4);
    }

    [Theory]
    [InlineData("walker", 60)]
    [InlineData("heavy", 40)]
    public void It_crosses_what_is_left_of_a_ceiling(string kind, double seconds)
    {
        var runs = new (double Seconds, int Falls, bool There)[8];
        Parallel.For(0, runs.Length, k => runs[k] = Cross(kind, k + 1));
        double mean = runs.Average(x => x.Seconds);
        _out.WriteLine($"> {kind}: {mean:F0} s on average, {runs.Sum(x => x.Falls)} falls, {runs.Count(x => x.There)} of {runs.Length} got there");
        Assert.True(runs.Count(x => x.There) >= 7);
        Assert.True(runs.Sum(x => x.Falls) <= 2, "it falls");
        Assert.True(mean < seconds, $"{mean:F0} s for seven metres");
    }

    /// <summary>A lump of 5 cm on an even floor is no reason to stop trotting.</summary>
    [Theory]
    [InlineData("walker")]
    [InlineData("heavy")]
    public void A_small_lump_does_not_stop_it(string kind)
    {
        var t = new Terrain(10, 0.05);
        for (int k = 0; k < 6; k++) t.AddBox(new Vec3(-1.5 + 0.6 * k, k % 2 == 0 ? 0.12 : -0.1, 0.025), new Vec3(0.12, 0.12, 0.05), 0, "lump");
        t.BuildGrid();
        ILocomotion d = Kind(kind).Create(t, new Vec2(-3, 0), 0);
        d.Input.Velocity = new Vec2(d.Chassis.TopSpeed, 0);
        double s = 0, slow = 0;
        for (; s < 40 && d.Position.X < 2.2; s += 0.1)
        {
            double x = d.Position.X;
            for (int k = 0; k < 100; k++) d.Step();
            if (d.Position.X - x < 0.03 * d.Chassis.TopSpeed) slow += 0.1;
        }
        _out.WriteLine($"> {kind}: 5.2 m in {s:F1} s, {slow:F1} s of it slow");
        Assert.False(d.Fallen);
        Assert.Equal(0, d.Recoveries);
        Assert.True(5.2 / s > 0.55 * d.Chassis.TopSpeed, $"{5.2 / s:F2} m/s");
        Assert.True(slow < 3, $"slow for {slow:F1} s");
    }

    /// <summary>Whatever the operator does with the sticks on an even floor, it stays on its feet.</summary>
    [Fact]
    public void An_impatient_hand_does_not_throw_it_over()
    {
        var falls = new int[8];
        Parallel.For(0, falls.Length, k =>
        {
            var t = new Terrain(30, 0.05);
            t.BuildGrid();
            var q = new QuadrupedParams().Create(t, new Vec2(0, 0), 0);
            var r = new Rng(17 * k + 18);
            bool was = false;
            for (double s = 0; s < 40;)
            {
                double u = r.NextDouble(), hold = 0.15 + 1.5 * r.NextDouble();
                q.Input.Velocity = new Vec2(u < 0.45 ? 0.4 : u < 0.75 ? -0.4 : 0, r.NextDouble() < 0.3 ? r.NextDouble() < 0.5 ? -0.4 : 0.4 : 0);
                q.Input.TurnRate = r.NextDouble() < 0.4 ? r.NextDouble() < 0.5 ? -1.2 : 1.2 : 0;
                for (double h = 0; h < hold; h += 0.05, s += 0.05)
                {
                    for (int i = 0; i < 50; i++) q.Step();
                    if (q.Fallen && !was) falls[k]++;
                    was = q.Fallen;
                }
            }
        });
        _out.WriteLine($"> falls {string.Join(" ", falls)}");
        Assert.True(falls.Sum() <= 1);
    }

    /// <summary>Down on its belly with its legs folded under it, it stands up; it is not thrown in the air.</summary>
    [Fact]
    public void It_gets_up_from_its_belly_without_a_leap()
    {
        var t = new Terrain(10, 0.05);
        t.BuildGrid();
        for (int k = 0; k < 4; k++)
        {
            var q = new Quadruped(new QuadrupedParams(), t, new TerrainFootholds(t), new Vec2(0, 0)) { Input = { Gait = WalkerGait.Auto } };
            q.Run(1);
            q.Shove(new Vec3(0.2 * k - 0.3, 0, -2.5), Vec3.Zero);
            double top = 0, fastest = 0;
            for (int i = 0; i < 4000; i++)
            {
                q.Step();
                top = Math.Max(top, q.Position.Z);
                if (i > 200) fastest = Math.Max(fastest, q.Velocity.Z);
            }
            _out.WriteLine($"> up to {top:F2} m, {fastest:F2} m/s, fell {q.Recoveries}");
            Assert.False(q.Fallen);
            Assert.True(top < q.Params.StandHeight - q.Params.Hip.Z + 0.05, $"up to {top:F2} m");
            Assert.InRange(q.Position.Z, q.Params.StandHeight - q.Params.Hip.Z - 0.02, q.Params.StandHeight - q.Params.Hip.Z + 0.02);
        }
    }
}
