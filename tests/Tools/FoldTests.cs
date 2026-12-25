using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Tools;

/// <summary>A unit folds itself up to be towed, and stands up again.</summary>
public class FoldTests
{
    private readonly ITestOutputHelper _out;
    public FoldTests(ITestOutputHelper output) => _out = output;

    public static IEnumerable<object[]> Units => UnitKind.All.Select(u => new object[] { u.Name });

    private static (World, IRobot) Go(string name)
    {
        var t = new Terrain(20, 0.05);
        t.BuildGrid();
        var w = new World(t);
        IRobot o = UnitKind.All.First(k => k.Name == name).Design is { } d ? w.AddWalker(d, new Rng(4), new Vec2(0, 0), 0.4) : w.AddHopper(new HopperParams(), new Rng(4), new Vec2(0, 0));
        if (o is WalkerRobot { Drive: Scout } s) s.Input.SitUp = true; // on the floor
        w.Run(o is WalkerRobot { Drive: Scout } ? 4 : 1);
        return (w, o);
    }

    private static double Spread(WalkerRobot w) => w.Drive.Feet.Count == 0 ? 0 : w.Drive.Feet.Average(f => (f.World - w.Position).Length);

    [Theory]
    [MemberData(nameof(Units))]
    public void It_drops_draws_its_legs_in_and_stands_up_again(string name)
    {
        var (w, o) = Go(name);
        double tall = o.Position.Z;
        double open = o is WalkerRobot a ? Spread(a) : 0;
        _out.WriteLine("> " + w.Fold(o));
        Assert.True(o.Limp is { Folds: true, Folded: false });
        w.Run(1.8);
        Assert.False(o.Limp!.Folded);
        w.Run(1.2);
        Assert.True(o.Limp.Folded);
        double folded = o is WalkerRobot b ? Spread(b) : 0;
        _out.WriteLine($"> {name}: height {tall:F2} -> {o.Position.Z:F2}, feet {open:F2} -> {folded:F2} m from the middle");
        if (open > 0) Assert.True(folded < 0.8 * open);
        Assert.True(o.Position.Z <= tall + 0.01);
        Vec3 lies = o.Position;
        w.Run(3);
        Assert.True((o.Position - lies).Length < 0.02, "it lies still");
        w.Unfold(o);
        w.Run(2);
        Assert.Null(o.Limp);
        Assert.True(o.Armed && !o.Fallen);
        if (o is not WalkerRobot r) return;
        double lost = (r.Estimator.Position - r.Position).Length;
        Assert.True(lost < 0.12, $"it lost its place by {lost:F2} m");
        if (r.Drive is Scout) return;
        Vec3 from = r.Position;
        r.Input.Velocity = new Vec2(0.5 * r.Params.Chassis.TopSpeed, 0);
        w.Run(3);
        Assert.True((r.Position - from).Length > 0.25, "it does not go");
        Assert.False(r.Fallen);
    }

    [Fact]
    public void Folded_it_is_towed_and_stays_folded_until_told_otherwise()
    {
        var (w, o) = Go("Walker");
        w.Fold(o);
        w.Run(3);
        WalkerRobot u = w.AddWalker(UnitKind.Tracks.Design!.Carrying(new Loadout { Arm = new() }, null), new Rng(3), new Vec2(0.75, 0), Math.PI);
        w.Run(0.5);
        w.UseArm(u, w.ArmOptions(u).First(a => a.Task == ArmTask.Tow));
        w.Run(new ArmParams().Hook + 0.2);
        Assert.Same(o, u.Towing);
        u.Input.Velocity = new Vec2(-0.3, 0);
        Vec3 from = o.Position;
        w.Run(4);
        Assert.True((o.Position - from).Length > 0.5);
        Assert.True(o.Limp!.Folded);
        foreach (var f in ((WalkerRobot)o).Drive.Feet) Assert.True((f.World - o.Position).Length < 0.3);
        u.Input.Velocity = default;
        _out.WriteLine("> " + w.UseArm(u));
        w.Run(0.5);
        Assert.Null(u.Towing);
        Assert.True(o.Limp is { Folded: true, By: null });
        // and once more, but it stands up while on the strap
        w.UseArm(u, w.ArmOptions(u).First(a => a.Task == ArmTask.Tow));
        w.Run(new ArmParams().Hook + 0.2);
        Assert.Same(o, u.Towing);
        w.Unfold(o);
        w.Run(1.5);
        Assert.Null(u.Towing);
        Assert.True(o.Armed && !o.Fallen);
    }
}
