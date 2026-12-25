using System;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Tools;

/// <summary>What the arm does to other units, and the choice between several things in reach.</summary>
public class ArmTests
{
    private readonly ITestOutputHelper _out;
    public ArmTests(ITestOutputHelper output) => _out = output;

    private static readonly Loadout Arm = new() { Arm = new() }, Kit = new() { Utility = new() };

    private static World Flat()
    {
        var t = new Terrain(20, 0.05);
        t.BuildGrid();
        return new World(t);
    }

    private static WalkerRobot Add(World w, UnitKind kind, Loadout load, double x, double y = 0, int seed = 3)
        => w.AddWalker(kind.Design!.Carrying(load, null), new Rng(seed), new Vec2(x, y), 0);

    private static UnitKind Named(string n) => UnitKind.All.First(k => k.Name == n);

    /// <summary>Knocked about until it is down.</summary>
    private static void Tip(World w, IRobot r)
    {
        for (int i = 0; i < 40 && !r.Fallen; i++)
        {
            r.Kick(new Vec3(0, 0, 1.8), new Vec3(6 + i, 0, 0)); // thrown up, turning over
            for (int k = 0; k < 14 && !r.Fallen; k++) w.Run(0.1);
            if (r.Fallen) w.Run(0.1); // (some are up again at once)
        }
        Assert.True(r.Fallen, "it would not fall");
    }

    [Theory]
    [InlineData("Rover")]
    [InlineData("Walker")]
    [InlineData("Biped")]
    public void The_arm_puts_a_fallen_unit_on_its_feet(string name)
    {
        World w = Flat();
        WalkerRobot u = Add(w, UnitKind.Tracks, new() { Arm = new() { Lift = 0.3 } }, 0), o = Add(w, Named(name), new Loadout(), 3, seed: 4);
        w.Run(1);
        o.Hurt(0.2);
        double whole = o.Integrity;
        Tip(w, o);
        // the one with the arm comes to it
        u.Reset(new Vec2(o.Position.X - 0.55, o.Position.Y), 0);
        w.Run(0.02);
        ArmOption up = Assert.Single(w.ArmOptions(u), a => a.Task == ArmTask.Upright);
        Assert.DoesNotContain(w.ArmOptions(u), a => a.Task == ArmTask.Repair); // no utility pack about
        int byItself = o.Drive.Recoveries;
        string said = w.UseArm(u, up); // (quicker than it gets up by itself)
        w.Run(0.35);
        _out.WriteLine($"> {name}: {said} | {u.ArmReport} tilt {(Mat3.FromQuat(o.Attitude) * Vec3.UnitZ).Z:F2}");
        Assert.False(o.Fallen);
        Assert.Equal(byItself, o.Drive.Recoveries);
        Assert.True((Mat3.FromQuat(o.Attitude) * Vec3.UnitZ).Z > 0.95);
        Assert.InRange(o.Integrity, 0.01, whole + 1e-9); // upright is not repaired
        Assert.True((o.Estimator.Position - o.Position).Length < 0.3, "it does not know where it stands");
        w.Run(1);
        double x = o.Position.X;
        o.Input.Velocity = new Vec2(0.1, 0);
        w.Run(4);
        Assert.True(o.Position.X > x + 0.1, "it does not go on");
    }

    [Fact]
    public void A_tipped_hopper_needs_no_utility_pack()
    {
        World w = Flat();
        WalkerRobot u = Add(w, UnitKind.Tracks, new() { Arm = new() }, 0);
        Hopper h = w.AddHopper(new HopperParams(), new Rng(7), new Vec2(0.55, 0));
        w.Run(0.5);
        // a hand presses it over and holds it there: its propellers would right it
        for (int i = 0; i < 400 && !h.Fallen; i++)
        {
            double tilt = Math.Acos((Mat3.FromQuat(h.Attitude) * Vec3.UnitZ).Z);
            h.Kick(Vec3.Zero, new Vec3(8 * (1.6 - tilt), 0, 0) - h.AngularVelocity);
            w.Run(0.005);
        }
        Assert.True(h.Fallen, "it would not fall");
        Assert.True(!h.Armed && !h.Broken);
        u.Reset(new Vec2(h.Position.X - 0.5, h.Position.Y), 0);
        w.Run(0.1);
        w.UseArm(u, w.ArmOptions(u).First(a => a.Task == ArmTask.Upright));
        w.Run(new ArmParams().Lift + 0.2);
        Assert.True(h.Armed && !h.Fallen);
    }

    [Theory]
    [InlineData("arm")]
    [InlineData("patient")]
    [InlineData("third")]
    public void It_repairs_a_dead_unit_with_a_utility_pack_that_anybody_near_has(string who)
    {
        World w = Flat();
        WalkerRobot u = Add(w, UnitKind.Tracks, who == "arm" ? Arm with { Utility = new() } : Arm, 0),
            o = Add(w, UnitKind.Rover, who == "patient" ? Kit : new Loadout(), 0.6, seed: 4), third = Add(w, UnitKind.Rover, who == "third" ? Kit : new Loadout(), 0, 1.2, 5);
        w.Run(1);
        Assert.DoesNotContain(w.ArmOptions(u), a => a.Task == ArmTask.Repair); // nothing is broken
        o.Hurt(5);
        Assert.False(o.Armed);
        ArmOption fix = Assert.Single(w.ArmOptions(u), a => a.Task == ArmTask.Repair);
        string said = w.UseArm(u, fix);
        w.Run(new UtilityParams().Time + 0.3);
        _out.WriteLine($"> {who}: {said} | {u.ArmReport}");
        Assert.True(o.Armed);
        Assert.Equal(new UtilityParams().Repair, o.Integrity, 6);
        Assert.Equal(new[] { who == "arm", who == "patient", who == "third" }, new[] { u, o, third }.Select(r => r.UtilitySpent));
        Assert.DoesNotContain(w.ArmOptions(u), a => a.Task == ArmTask.Repair); // the pack is used up
        double x = o.Position.X;
        o.Input.Velocity = new Vec2(0.3, 0);
        w.Run(2);
        Assert.True(o.Position.X > x + 0.3);
    }

    [Fact]
    public void A_pack_too_far_away_does_not_count()
    {
        World w = Flat();
        WalkerRobot u = Add(w, UnitKind.Tracks, Arm, 0), o = Add(w, UnitKind.Rover, new Loadout(), 0.6, seed: 4);
        Add(w, UnitKind.Rover, Kit, -4, 0, 5);
        w.Run(1);
        o.Hurt(5);
        Assert.Equal(ArmTask.Tow, Assert.Single(w.ArmOptions(u)).Task); // all it can do is drag it away
        o.Reset(new Vec2(3, 3), 0);
        Assert.Contains("nothing in reach", w.UseArm(u));
    }

    [Fact]
    public void It_repairs_a_broken_hopper()
    {
        World w = Flat();
        WalkerRobot u = Add(w, UnitKind.Tracks, Arm with { Utility = new() }, 0);
        Hopper h = w.AddHopper(new HopperParams(), new Rng(7), new Vec2(0.55, 0));
        w.Run(0.5);
        h.Hurt(5);
        w.Run(1);
        w.UseArm(u, w.ArmOptions(u).First(a => a.Unit == h));
        w.Run(new UtilityParams().Time + 0.3);
        Assert.True(h.Armed);
        Assert.False(h.Broken);
        Assert.Equal(new UtilityParams().Repair, h.Integrity, 6);
    }

    [Fact]
    public void With_several_things_in_reach_it_does_the_chosen_one()
    {
        World w = Flat();
        WalkerRobot u = Add(w, UnitKind.Tracks, Arm with { Utility = new() }, 0), a = Add(w, UnitKind.Rover, new Loadout(), 0.6, -0.17, 4), b = Add(w, UnitKind.Rover, new Loadout(), 0.68, 0.2, 5);
        w.Run(1);
        foreach (WalkerRobot r in new[] { u, a, b }) r.Hurt(0.3);
        Assert.Equal(new[] { ArmTask.Repair, ArmTask.Repair, ArmTask.Tow, ArmTask.Tow, ArmTask.Repair }, w.ArmOptions(u).Select(x => x.Task)); // itself last
        var all = w.ArmOptions(u).Where(x => x.Task == ArmTask.Repair).ToList();
        _out.WriteLine("> " + string.Join(" | ", all.Select(x => $"{x.Task} {x.What} {x.Away:F2} m {x.Bearing:F2}")));
        Assert.Equal(new IRobot[] { a, b, u }, all.Select(x => x.Unit)); // nearest first, itself last
        Assert.True(all[0].Bearing < 0 && all[1].Bearing > 0); // left is positive
        w.UseArm(u, all[1]);
        Assert.Same(b, u.ArmJob!.Unit);
        Assert.Contains("aborted", w.UseArm(u, all[0])); // busy: it lets go first
        w.UseArm(u, all[2]);
        w.Run(13);
        Assert.Equal(1, u.Integrity, 6);
        Assert.True(a.Integrity < 1 && b.Integrity < 1);
        // chosen, but gone by now
        a.Drive.Reset(new Vec2(4, 0), 0);
        Assert.Contains("out of reach", w.UseArm(u, all[0]));
    }
}
