using System;
using LeftBelow.Sim;
using LeftBelow.Sim.Firmware;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Walkers;

/// <summary>What the legs do about a surprise by themselves, and what a unit learns about the ground by touch.</summary>
public class ReflexTests
{
    private readonly ITestOutputHelper _out;
    public ReflexTests(ITestOutputHelper output) => _out = output;

    /// <summary>Walks straight on for so long, without a depth sensor (or with one).</summary>
    private static (Quadruped Body, WalkerRobot Unit, int Falls) Walk(Terrain t, double seconds, bool sees = false)
    {
        t.BuildGrid();
        var p = new WalkerParams { CapacityAh = 50 };
        var w = new World(t);
        WalkerRobot u = w.AddWalker(p, new Rng(4), new Vec2(-3, 0), 0, tofRng: sees ? new Rng(5) : null);
        u.Input.Gait = WalkerGait.Auto;
        int falls = 0;
        bool was = false;
        for (int k = 0; k < seconds * 20; k++)
        {
            double off = MathUtil.Clamp(-0.8 * u.Position.Y, -0.5, 0.5) - u.Drive.Attitude.Yaw;
            (u.Input.Velocity, u.Input.TurnRate) = (new Vec2(p.Chassis.TopSpeed, 0), MathUtil.Clamp(2.5 * off, -0.6, 0.6));
            w.Run(0.05);
            if (u.Fallen && !was) falls++;
            was = u.Fallen;
        }
        return ((Quadruped)u.Drive, u, falls);
    }

    [Fact]
    public void Blind_it_pulls_its_feet_up_over_steps_it_runs_into()
    {
        var t = new Terrain(20, 0.05);
        for (int k = 0; k < 4; k++) t.AddAabb(-2 + k, -2, 0, -1.7 + k, 2, 0.06 + 0.007 * k, Materials.Concrete, "step");
        var (q, u, falls) = Walk(t, 20);
        _out.WriteLine($"> ran into {q.Stumbles}, at {u.Position.X:F1} m, {falls} falls");
        Assert.True(q.Stumbles > 3);
        Assert.Equal(0, falls);
        Assert.True(u.Position.X > 2);
    }

    [Fact]
    public void Blind_it_reaches_down_into_holes()
    {
        var t = new Terrain(20, 0.05);
        double from = -8;
        foreach (double gap in new[] { -2.0, -1.1, -0.2, 0.7 })
        {
            t.AddAabb(from, -2, 0, gap, 2, 0.07, Materials.Concrete, "plate");
            from = gap + 0.22;
        }
        t.AddAabb(from, -2, 0, 8, 2, 0.07, Materials.Concrete, "plate");
        var (q, u, falls) = Walk(t, 20);
        _out.WriteLine($"> at {u.Position.X:F1} m, {falls} falls, found nothing {q.Missteps} times");
        Assert.Equal(0, falls);
        Assert.True(u.Position.X > 2);
    }

    /// <summary>Nothing it carries sees that oil is slippery. A foot that slides tells how little it holds.</summary>
    [Fact]
    public void It_feels_a_slippery_floor_and_goes_easy_on_it()
    {
        Terrain Floor(bool oil)
        {
            var t = new Terrain(20, 0.05);
            if (oil)
                for (double x = -2; x < 6; x += t.Resolution)
                    for (double y = -2; y < 2; y += t.Resolution)
                        t.Materials[t.Index((int)Math.Round((x - t.Origin) / t.Resolution), (int)Math.Round((y - t.Origin) / t.Resolution))] = Materials.Oil;
            return t;
        }
        var dry = Walk(Floor(false), 14, true);
        var wet = Walk(Floor(true), 14, true);
        double usual = dry.Body.Params.Friction, truly = usual * Materials.Grip(Materials.Oil);
        _out.WriteLine($"> grip felt {dry.Body.Grip:F2} dry, {wet.Body.Grip:F2} on oil (truly {truly:F2}); {wet.Unit.Position.X + 3:F1} m, {wet.Falls} falls");
        Assert.InRange(dry.Body.Grip, 0.99 * usual, usual);
        Assert.InRange(wet.Body.Grip, 0.5 * truly, 2.5 * truly);
        Assert.True(wet.Falls <= 1 && wet.Unit.Position.X > 0);
    }

    [Fact]
    public void A_foot_knows_better_than_a_sensor()
    {
        double now = 1;
        var seen = new GroundMemory();
        // the sensor thinks the floor is 3 cm higher than it is
        for (double x = -1; x < 1; x += 0.03) for (double y = -1; y < 1; y += 0.03) seen.Add(new Vec3(x, y, 0.03), 1);
        var f = new FeltFootholds(seen, () => (Vec3.Zero, 0), () => (Vec3.Zero, 0), () => now);
        Assert.InRange(f.Known(0.5, 0)!.Value, 0.025, 0.035);
        for (int k = 0; k < 40; k++, now += 0.1) f.Touched(k % 4, new Vec3(-0.6 + 0.02 * k, k % 2 == 0 ? 0.1 : -0.1, 0));
        _out.WriteLine($"> sight is off by {f.Off * 100:F1} cm, ahead the floor is at {f.Known(0.5, 0) * 100:F1} cm");
        Assert.InRange(f.Known(-0.6, 0.1)!.Value, -0.002, 0.002); // where it stood
        Assert.InRange(f.Known(0.5, 0)!.Value, -0.01, 0.01); // and where it has not been yet
        Assert.True(f.Doubt < FeltFootholds.Lost);
    }

    [Fact]
    public void Sight_that_keeps_changing_is_not_believed()
    {
        double now = 1;
        var seen = new GroundMemory();
        for (double x = -1; x < 1; x += 0.03) for (double y = -1; y < 1; y += 0.03) seen.Add(new Vec3(x, y, y > 0 ? 0.12 : -0.12), 1);
        var f = new FeltFootholds(seen, () => (Vec3.Zero, 0), () => (Vec3.Zero, 0), () => now);
        for (int k = 0; k < 40; k++, now += 0.1) f.Touched(k % 4, new Vec3(-0.6 + 0.02 * k, k % 2 == 0 ? 0.1 : -0.1, 0));
        Assert.True(f.Doubt > FeltFootholds.Lost);
        Assert.Null(f.Known(0.7, 0.4));
        Assert.InRange(f.Choose(new Vec2(0.7, 0.4), Vec3.Zero)!.Value.Z, -0.01, 0.01); // it goes on level with its feet
    }

    /// <summary>A correction of the map moves what the feet know along with the unit.</summary>
    [Fact]
    public void What_was_felt_moves_with_a_correction()
    {
        var m = new GroundMemory();
        m.Felt(new Vec3(1, 0, 0.05), 1);
        m.Moved(Vec3.Zero, 0, new Vec3(2, 3, 0.1), Math.PI / 2);
        Assert.InRange(m.Touch(2, 4, 1)!.Value, 0.149, 0.151);
        Assert.Null(m.Touch(1, 0, 1));
    }

    /// <summary>Walking it does not go over an edge, however deep it is there and however long the key is held.</summary>
    [Theory]
    [InlineData(0.12, 0.4)]
    [InlineData(0.4, 0.4)]
    [InlineData(0.4, 0.25)]
    [InlineData(0.4, 2.5)]
    public void It_stands_still_at_an_edge(double speed, double deep)
    {
        var said = new string[4];
        System.Threading.Tasks.Parallel.For(0, 4, i =>
        {
            var t = new Terrain(40, 0.05);
            t.AddAabb(-20, -3, 0, 6, 3, deep, Materials.Concrete, "deck");
            t.BuildGrid();
            var w = new World(t);
            WalkerRobot u = w.AddWalker(new WalkerParams(), new Rng(4 + i), new Vec2(4.5 + 0.1 * i, 0), 0, tofRng: new Rng(9 + i));
            (u.Input.Gait, u.Input.Velocity) = (WalkerGait.Auto, new Vec2(speed, 0));
            for (int k = 0; k < 6000 && !u.Fallen; k++)
            {
                u.Input.TurnRate = MathUtil.Clamp(-1.5 * u.Drive.Attitude.Yaw - 0.8 * u.Position.Y, -0.5, 0.5);
                w.Run(0.01);
            }
            said[i] = $"{u.Position.X:F2}{(u.Fallen || u.Position.X > 6 || u.Position.X < 5.6 ? " BAD" : "")}";
        });
        _out.WriteLine($"> {speed} m/s, {deep} m deep: stands at {string.Join(", ", said)}");
        Assert.DoesNotContain(said, x => x.Contains("BAD"));
    }

    /// <summary>It slows down for a wall and for a hole it knows of, and for nothing else.</summary>
    [Theory]
    [InlineData("wall", 4.5)]
    [InlineData("hole", 4.5)]
    [InlineData("lumps", 4.5)]
    public void It_brakes_only_for_a_wall_or_a_hole_it_has_seen(string what, double speed)
    {
        var t = new Terrain(40, 0.05);
        double deck = what == "hole" ? 0.4 : 0;
        if (what == "hole") t.AddAabb(-20, -3, 0, 6, 3, deck, Materials.Concrete, "deck");
        if (what == "wall") t.AddAabb(6, -3, 0, 6.3, 3, 1.5, Materials.Concrete, "wall");
        var r = new Rng(3);
        if (what == "lumps")
            for (int k = 0; k < 60; k++) t.AddBox(new Vec3(-4 + 12 * r.NextDouble(), -0.5 + r.NextDouble(), 0.01), new Vec3(0.07, 0.07, 0.02), Materials.Concrete, "lump", 3 * r.NextDouble());
        t.BuildGrid();
        var p = new WalkerParams();
        var w = new World(t);
        WalkerRobot u = w.AddWalker(p, new Rng(4), new Vec2(-9, 0), 0, tofRng: new Rng(5));
        u.Input.Gait = WalkerGait.Auto;
        void Go(double at, double seconds)
        {
            (u.Input.Velocity, u.Input.Bold) = (new Vec2(at, 0), at > 1);
            for (int k = 0; k < 100 * seconds; k++)
            {
                u.Input.TurnRate = MathUtil.Clamp(-1.5 * u.Drive.Attitude.Yaw - 0.8 * Math.Sign(at) * u.Position.Y, -0.5, 0.5);
                w.Run(0.01);
            }
        }
        if (what == "hole")
        {
            // (behind a brink there is a shadow, at a run it is seen too late: this one it has been to)
            Go(0.4, 45);
            _out.WriteLine($"> walks up to it and stands at {u.Position.X:F2}");
            Assert.False(u.Fallen);
            Assert.InRange(u.Position.X, 5.6, 5.95);
            Go(-0.4, 9);
            Go(0, 1);
            Assert.InRange(u.Position.X, 1.5, 3.5);
        }
        (u.Input.Velocity, u.Input.Bold) = (new Vec2(speed, 0), true);
        double top = 0, slowest = 99, last = 0;
        bool fell = false;
        for (int k = 0; k < 2500 && u.Position.X < 7; k++)
        {
            u.Input.TurnRate = MathUtil.Clamp(-1.5 * u.Drive.Attitude.Yaw - 0.8 * u.Position.Y, -0.5, 0.5);
            w.Run(0.01);
            double v = u.Drive.Velocity.X;
            top = Math.Max(top, v);
            if (u.Position.X is > -3 and < 3) slowest = Math.Min(slowest, v);
            last = v;
            fell |= u.Fallen;
        }
        _out.WriteLine($"> {what}: top {top:F1} m/s, slowest on the way {slowest:F1}, at the end {last:F1} m/s at {u.Position.X:F1} m{(fell ? ", fell" : "")}");
        if (what == "hole") Assert.True(top > 2);
        else Assert.True(slowest > 0.75 * speed);
        if (what == "lumps") return; // (falling over them would be the operator's risk; it does not stop)
        Assert.False(fell);
        Assert.True(u.Position.X < 6 && Math.Abs(last) < 0.5);
    }
}
