using System;
using System.Linq;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Walkers;

/// <summary>Getting up on what is too high for a step: the four-legged ones climb and leap with the forces of their legs, the hexapod clambers (its
/// feet hold on), with feet for it up walls too.</summary>
public class ClamberTests
{
    private readonly ITestOutputHelper _out;
    public ClamberTests(ITestOutputHelper output) => _out = output;

    private static ChassisParams Kind(string name) => name switch
    {
        "heavy" => HeavyParams.Standard, "hexapod" => StepperParams.Hexapod, "wall" => StepperParams.Hexapod with { WallFeet = true }, _ => new QuadrupedParams(),
    };

    private static ILocomotion Before(string kind, double high, double deep, out Terrain t)
    {
        t = new Terrain(20, 0.05);
        t.AddAabb(0, -2, 0, deep, 2, high, Materials.Concrete, "block");
        t.BuildGrid();
        ChassisParams c = Kind(kind);
        return c.Create(t, new Vec2(-0.8, 0), 0);
    }

    private static double Run(ILocomotion d, double seconds, Func<bool>? until = null)
    {
        for (int k = 0; k < (int)(seconds * 1000); k++)
        {
            d.Step();
            if (until?.Invoke() == true) return k / 1000.0;
        }
        return seconds;
    }

    [Theory]
    [InlineData("hexapod", 0.20, 2.0)]
    [InlineData("hexapod", 0.30, 2.0)]
    [InlineData("hexapod", 0.25, 0.12)]
    public void The_hexapod_clambers_onto_and_over_a_high_block(string kind, double high, double deep)
    {
        ILocomotion d = Before(kind, high, deep, out _);
        double half = d.Chassis.BodySize.X / 2, tilt = 0, top = 0;
        (d.Input.Velocity, d.Input.RearUp) = (new Vec2(d.Chassis.TopSpeed, 0), true);
        double far = deep > 1 ? 1.0 : 0.9;
        double s = Run(d, 25, () =>
        {
            top = Math.Max(top, d.Position.Z);
            tilt = Math.Max(tilt, Math.Acos(Math.Clamp(Mat3.FromQuat(d.Attitude).M22, -1, 1)));
            return d.Position.X > far;
        });
        d.Input.Velocity = new Vec2(0, 0);
        d.Input.RearUp = false;
        Run(d, 2);
        _out.WriteLine($"> {kind} over {high * 100:F0} cm, {deep * 100:F0} deep: {s:F1} s, up to {top:F2} m, tilt {tilt / MathUtil.Deg:F0} deg, ends at {d.Position.X:F2} {d.Position.Z:F2} {d.Status}");
        Assert.False(d.Fallen);
        Assert.True(s < 25);
        double floor = deep > 1 ? high : 0;
        Assert.InRange(d.Position.Z - floor, 0.4 * d.Chassis.RideHeight, 1.4 * d.Chassis.RideHeight);
        Assert.True(Mat3.FromQuat(d.Attitude).M22 > 0.95);
    }

    [Theory]
    [InlineData("walker")]
    [InlineData("heavy")]
    [InlineData("hexapod")]
    public void It_does_not_try_what_is_too_high(string kind)
    {
        ILocomotion d = Before(kind, 1.2, 2, out _);
        (d.Input.Velocity, d.Input.RearUp) = (new Vec2(d.Chassis.TopSpeed, 0), true);
        Run(d, 6);
        Assert.False(d.Fallen);
        Assert.True(d.Position.Z < 0.5 && d.Position.X < 0);
    }

    /// <summary>Before a block, not quite straight, with a load or without one: up it goes, and all it had for it were its legs.</summary>
    [Theory]
    [InlineData("walker", 0.18, false, 1.0)]
    [InlineData("walker", 0.30, false, 1.0)]
    [InlineData("walker", 0.27, false, 1.3)]
    [InlineData("heavy", 0.35, false, 1.0)]
    [InlineData("heavy", 0.48, false, 1.0)]
    [InlineData("walker", 0.20, true, 1.0)]
    [InlineData("walker", 0.40, true, 1.0)]
    [InlineData("walker", 0.25, true, 1.3)]
    [InlineData("heavy", 0.40, true, 1.0)]
    [InlineData("heavy", 0.64, true, 1.0)]
    [InlineData("walker", -0.40, true, 1.0)]
    [InlineData("walker", -0.20, false, 1.0)]
    [InlineData("heavy", -0.60, true, 1.0)]
    public void A_walker_gets_up_and_down_by_the_strength_of_its_legs(string kind, double high, bool leap, double load)
    {
        int there = 0, falls = 0;
        double took = 0;
        for (int go = 0; go < 6; go++)
        {
            var r = new Rng(50 + go);
            var t = new Terrain(20, 0.05);
            if (high > 0) t.AddAabb(0, -3, 0, 5, 3, high, Materials.Concrete, "block");
            else t.AddAabb(-5, -3, 0, 0, 3, -high, Materials.Concrete, "block");
            t.BuildGrid();
            ChassisParams c = Kind(kind);
            c = c with { BodyMass = load * c.BodyMass };
            ILocomotion d = c.Create(t, new Vec2(-1.2 + 0.4 * r.NextDouble(), 0), 0.25 * (r.NextDouble() - 0.5));
            Quadruped q = d as Quadruped ?? ((HeavyWalker)d).Model;
            (d.Input.Velocity, d.Input.RearUp, d.Input.Bold) = (new Vec2(c.TopSpeed, 0), true, leap);
            double floor = Math.Max(high, 0), most = 0;
            bool down = false;
            took += Run(d, 14, () =>
            {
                down |= d.Fallen;
                double pull = 0;
                foreach (QuadrupedLeg l in q.Legs)
                {
                    pull = Math.Max(pull, l.Force.Length);
                    // (a foot only pushes: never down into what it stands on, never the body towards it)
                    if (l.Phase == LegPhase.Stance) Assert.True(l.Force.Z > -1e-6);
                }
                most = Math.Max(most, pull);
                return !d.Fallen && !q.Leaping && !q.Clambering && d.Position.X > 0.1 && Math.Abs(d.Position.Z - floor - c.RideHeight) < 0.35 * c.RideHeight;
            });
            Assert.InRange(most, 0, 1.7 * q.Params.Strength); // (the stop of a folded leg can push harder than its motors)
            if (d.Position.X > 0.1) there++;
            if (down) falls++;
        }
        _out.WriteLine($"> {kind} {(leap ? "leaps" : "climbs")} {high * 100:F0} cm, load x{load}: {there}/6 there, {took / 6:F1} s, {falls} fell on the way");
        Assert.True(there == 6 && falls <= 2);
    }

    /// <summary>The leap it plans is the one it makes, and one that its legs are too weak or the ceiling too low for it does not begin.</summary>
    [Fact]
    public void A_leap_is_planned_from_what_the_legs_can_do()
    {
        var p = new QuadrupedParams();
        LeapPlan? low = LeapPlan.For(p, 0.4, 0.2, 9), high = LeapPlan.For(p, 0.4, 0.4, 9);
        Assert.True(low is not null && high is not null && high.Value.Force > low.Value.Force && high.Value.Up > low.Value.Up);
        Assert.True(high.Value.Force < 4 * p.Strength);
        Assert.Null(LeapPlan.For(p with { BodyMass = 3 * p.BodyMass }, 0.4, 0.4, 9));
        Assert.Null(LeapPlan.For(p, 0.4, 0.4, 0.55));
        Assert.Null(LeapPlan.For(p, 0.4, 0.8, 9));
        // and it leaves the ground as fast as planned
        ILocomotion d = Before("walker", 0.35, 2, out _);
        var q = (Quadruped)d;
        (d.Input.Velocity, d.Input.RearUp, d.Input.Bold) = (new Vec2(d.Chassis.TopSpeed, 0), true, true);
        Run(d, 12, () => q.InFlight);
        _out.WriteLine($"> planned {q.Leap.Forward:F2} on, {q.Leap.Up:F2} up with {q.Leap.Force:F0} N; left at {d.Velocity.X:F2}, {d.Velocity.Z:F2}");
        Assert.InRange(d.Velocity.Z, 0.9 * q.Leap.Up, 1.1 * q.Leap.Up);
        Assert.InRange(d.Velocity.X, 0.85 * q.Leap.Forward, 1.15 * q.Leap.Forward);
    }

    /// <summary>Keys let go on the way up: it finishes, or comes back down, and stands or gets up.</summary>
    [Fact]
    public void Let_go_of_on_the_way_it_ends_on_its_feet()
    {
        foreach (double at in new[] { 0.24, 0.30, 0.36, 0.42 })
        {
            ILocomotion d = Before("walker", 0.30, 2, out _);
            (d.Input.Velocity, d.Input.RearUp) = (new Vec2(d.Chassis.TopSpeed, 0), true);
            Run(d, 20, () => d.Position.Z > at);
            (d.Input.Velocity, d.Input.RearUp) = (new Vec2(0, 0), false);
            Run(d, 10);
            _out.WriteLine($"> let go at {at:F2}: {d.Position.X:F2} {d.Position.Z:F2} {d.Status}");
            Assert.False(d.Fallen);
            Assert.True(Mat3.FromQuat(d.Attitude).M22 > 0.95);
        }
    }

    /// <summary>With feet for it the hexapod goes up a wall, stays there, goes along it, and comes down again.</summary>
    [Fact]
    public void The_hexapod_goes_up_a_wall_and_comes_down_again()
    {
        ILocomotion d = Before("wall", 3, 0.3, out _);
        (d.Input.Velocity, d.Input.RearUp) = (new Vec2(d.Chassis.TopSpeed, 0), true);
        double s = Run(d, 30, () => d.Position.Z > 1.5);
        Assert.True(s < 30);
        (d.Input.Velocity, d.Input.RearUp) = (new Vec2(0, 0), false);
        Run(d, 3);
        Assert.InRange(d.Position.Z, 1.45, 1.6); // it stays
        Assert.True(d.Strain > 2);
        d.Input.Velocity = new Vec2(0, 0.2);
        double y = d.Position.Y;
        Run(d, 3);
        Assert.True(d.Position.Y - y > 0.3 && d.Position.Z > 1.4);
        d.Input.TurnRate = 0.8;
        d.Input.Velocity = new Vec2(0, 0);
        Run(d, Math.PI / 0.8);
        d.Input.TurnRate = 0;
        Assert.True(Mat3.FromQuat(d.Attitude).M20 < -0.95); // head down
        d.Input.Velocity = new Vec2(d.Chassis.TopSpeed, 0);
        Run(d, 20, () => d.Position.X < -1);
        d.Input.Velocity = new Vec2(0, 0);
        Run(d, 1);
        _out.WriteLine($"> up in {s:F1} s, down again at {d.Position.X:F2} {d.Position.Y:F2} {d.Position.Z:F2} {d.Status}");
        Assert.False(d.Fallen);
        Assert.Equal(1, d.Strain);
        Assert.InRange(d.Position.Z, 0.05, 0.2);
    }

    /// <summary>A hard blow tears it off, and it falls.</summary>
    [Fact]
    public void A_blow_tears_it_off_the_wall()
    {
        ILocomotion d = Before("wall", 3, 0.3, out _);
        (d.Input.Velocity, d.Input.RearUp) = (new Vec2(d.Chassis.TopSpeed, 0), true);
        Run(d, 30, () => d.Position.Z > 1.2);
        d.Shove(new Vec3(-4, 0, 0), new Vec3(0, 3, 0));
        (d.Input.Velocity, d.Input.RearUp) = (new Vec2(0, 0), false);
        Run(d, 1.5);
        Assert.True(d.Position.Z < 0.4);
    }

    /// <summary>And down again on the far side of a block: an edge is no end of the way either.</summary>
    [Theory]
    [InlineData("walker", 0.30)]
    [InlineData("heavy", 0.45)]
    [InlineData("hexapod", 0.28)]
    public void It_goes_down_over_the_far_edge(string kind, double high)
    {
        ILocomotion d = Before(kind, high, 1.2, out _);
        (d.Input.Velocity, d.Input.RearUp) = (new Vec2(d.Chassis.TopSpeed, 0), true);
        double s = Run(d, 35, () => d.Position.X > 2);
        (d.Input.Velocity, d.Input.RearUp) = (new Vec2(0, 0), false);
        Run(d, 1.5);
        _out.WriteLine($"> {kind} over a block 1.2 m deep: {s:F1} s, ends at {d.Position.X:F2} {d.Position.Z:F2} {d.Status}");
        Assert.True(s < 35 && !d.Fallen);
        Assert.InRange(d.Position.Z, 0.4 * d.Chassis.RideHeight, 1.4 * d.Chassis.RideHeight);
    }
}
