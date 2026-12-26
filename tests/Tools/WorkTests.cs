using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Work;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Tools;

/// <summary>What arms take apart, cut open and put right.</summary>
public class WorkTests(ITestOutputHelper o)
{
    /// <summary>A piece at the origin with its front to the south, and a unit before it, this far from its front and turned a little.</summary>
    internal static (World W, WalkerRobot U, WorkPiece P) Before(Func<Vec3, double, WorkPiece> make, UnitKind kind, string pack, double gap, double x = 0, double turned = 0)
    {
        var t = new Terrain(20, 0.05);
        t.BuildGrid();
        var w = new World(t);
        WorkPiece p = w.AddWork(make(Vec3.Zero, Math.PI));
        WalkerRobot u = w.AddWalker(Pack.Of(pack).On(kind.Design!), new Rng(3), new Vec2(0, -3), Math.PI / 2);
        Assert.NotNull(u.Params.Loadout.Arm);
        double nose = u.Params.Chassis.BodySize.X / 2, yaw = Math.PI / 2 + turned, front = WorkKinds.Footprint(p.Kind).Front;
        if (p.Kind == "wall") front = WorkKinds.WallThick / 2;
        if (p.Kind == "circuit") front = 0.06;
        u.Reset(new Vec2(x - Math.Cos(yaw) * (nose + gap), -front - Math.Sin(yaw) * (nose + gap)), yaw);
        w.Run(0.4);
        return (w, u, p);
    }

    internal static double Do(World w, WalkerRobot u, WorkPiece p, double most, double lean = 0.017)
    {
        Assert.Equal("ARM: manual control", w.Lead(u, p.Middle));
        w.Run(1.8);
        var hand = new PractisedHand(u, p) { Lean = lean };
        double began = w.Time;
        while (!p.Finished && w.Time - began < most)
        {
            hand.Step(w.Time);
            w.Run(0.02);
            if (Environment.GetEnvironmentVariable("TRACE") is not null && w.Time - began < double.Parse(Environment.GetEnvironmentVariable("TILL") ?? "4")) System.IO.File.AppendAllText(Environment.GetEnvironmentVariable("TRACE")!, $"{w.Time - began:F2} {hand.Doing} tip {p.Local(u.Hand!.Tip)} v {u.Hand.Velocity.Length:F2} load {u.Hand.Load:F2} spin {u.Hand.Spin:F2} heat {u.Hand.Heat:F2} cut {u.Hand.Cutting:F2} stall {u.Hand.Stalled} z {u.Position.Z:F3}" + "\n");
        }
        if (!p.Finished) Assert.Fail($"{p.Kind}: not done after {most} s, {p.Count}, {hand.Doing}, next {p.Next()?.What}, tip {p.Local(u.Hand!.Tip)}, tool {u.Hand.Tool}, stretch {u.Hand.Stretch:F2}, touching {u.Hand.Touching}, at {u.Hand.At?.Kind}, next at {(p.Next() is { } n ? p.Local(n.At) : default)}");
        return w.Time - began;
    }

    public static IEnumerable<object[]> Machines() => from k in WorkKinds.Machines from u in new[] { "Tracks", "Hexapod", "Heavy" } select new object[] { k, u };
    private static UnitKind Named(string n) => Array.Find(UnitKind.All, k => k.Name.StartsWith(n))!;

    [Theory]
    [MemberData(nameof(Machines))]
    public void A_machine_is_taken_apart_for_what_is_in_it(string kind, string unit)
    {
        foreach (int seed in new[] { 1, 2 })
        {
            var (w, u, p) = Before((at, yaw) => WorkKinds.Machine(kind, at, yaw, seed, 2), Named(unit), "rig", 0.16, 0.03, 0.15);
            double took = Do(w, u, p, 45);
            w.Run(1);
            o.WriteLine($"> {unit} {kind} {seed}: {p.Joints.Count(j => j.Kind == JointKind.Weld)} welds, {took:F1} s by hand, {p.AutoTime:F0} s by itself, {u.ArmReport}, hull {u.Integrity:F2}");
            Assert.Single(u.Basket);
            Assert.Equal(1, u.Integrity, 3);
            Assert.True(took < p.AutoTime, "slower than by itself");
        }
    }

    [Theory]
    [InlineData(0, 0.0, 1)]
    [InlineData(1, 0.1, -1)]
    public void A_way_is_cut_through_a_bricked_up_doorway(int locker, double turned, int from)
    {
        // from either side: the drawn front is only one of two
        var (w, u, p) = Before((at, yaw) => WorkKinds.Wall(at, from > 0 ? yaw : yaw + Math.PI, from > 0 ? locker : 0), UnitKind.Heavy, "saw", 0.24, 0, turned);
        Assert.True(w.Terrain.SolidAt(new Vec3(0, 0, 0.3)));
        double took = Do(w, u, p, 100);
        w.Run(2.5);
        o.WriteLine($"> wall, locker {locker}: {took:F0} s by hand, {p.AutoTime:F0} s by itself, side {p.Side}");
        Assert.False(w.Terrain.SolidAt(new Vec3(0, 0, 0.3)));
        Assert.True(w.Terrain.SolidAt(new Vec3(0, 0, 1.2)) && w.Terrain.SolidAt(new Vec3(0.45, 0, 0.3)));
        Assert.Contains(w.Events, e => e.Kind == "wall_falls" && e.At.Y > 0); // away from the unit
        Assert.InRange(took, 0.4 * p.AutoTime, 0.95 * p.AutoTime);
        if (locker != 0 && from > 0) Assert.Contains(p.Parts, q => q.Role == PartRole.Bystander && q.State == PartState.Lying);
    }

    [Theory]
    [InlineData("arm", "Tracks")]
    [InlineData("arm", "Rover")]
    [InlineData("rig", "Heavy")]
    public void The_circuit_of_a_door_is_put_right(string arm, string unit)
    {
        var (w, u, p) = Before((at, yaw) => WorkKinds.Circuit(at + new Vec3(0, 0, 0.08), yaw, -1), Named(unit), arm, arm == "rig" ? 0.22 : 0.13, 0.02, -0.1);
        double took = Do(w, u, p, 60);
        o.WriteLine($"> circuit, {unit} with {arm}: {took:F1} s by hand, {p.AutoTime:F0} s by itself");
        Assert.True(took < p.AutoTime);
    }

    [Theory]
    [InlineData("arm", "Tracks")]
    [InlineData("arm", "Walker")]
    [InlineData("rig", "Hexapod")]
    public void A_drawer_comes_out_and_the_folder_out_of_it(string arm, string unit)
    {
        var (w, u, p) = Before((at, yaw) => WorkKinds.Cabinet(at, yaw), Named(unit), arm, arm == "rig" ? 0.40 : 0.30);
        double took = Do(w, u, p, 40);
        w.Run(1);
        o.WriteLine($"> cabinet, {unit} with {arm}: {took:F1} s, {u.ArmReport}");
        Assert.Equal(SalvageKind.Files, Assert.Single(u.Basket));
        Assert.True(took < 12, "a little job");
    }

    [Fact]
    public void A_letter_comes_out_of_a_pocket_and_goes_where_the_pocket_goes()
    {
        bool read = false;
        var (w, u, p) = Before((at, _) => WorkKinds.Letter(new Vec3(0, 0, 0.12), Mat3.FromYawPitchRoll(Math.PI, 0, 0.8)), UnitKind.Tracks, "arm", 0.13);
        p.OnOutOf(_ => read = true);
        double took = Do(w, u, p, 20);
        w.Run(1);
        o.WriteLine($"> letter: {took:F1} s, {u.ArmReport}");
        Assert.True(read && took < 6);
        Assert.Equal(SalvageKind.Letter, Assert.Single(u.Basket));
    }

    [Fact]
    public void A_live_cable_bites_and_a_dead_one_does_not()
    {
        var (w, u, p) = Before((at, yaw) => WorkKinds.Machine("rack", at, yaw, 1, 2), UnitKind.Tracks, "rig", 0.16);
        w.Lead(u, p.Middle);
        w.Run(1.8);
        var hand = new PractisedHand(u, p) { Careless = true };
        for (double end = w.Time + 60; w.Time < end && !p.Finished; w.Run(0.02)) hand.Step(w.Time);
        o.WriteLine($"> careless: hull {u.Integrity:F2}, {u.ArmReport}, {p.Count}, {hand.Doing}, {string.Join(' ', w.Events.Select(e => e.Kind).Distinct())}");
        Assert.True(u.Integrity < 0.99);
        Assert.Contains(w.Events, e => e.Kind == "shock");
    }

    [Fact]
    public void By_itself_an_arm_does_it_too_and_only_the_right_one()
    {
        var (w, u, p) = Before((at, yaw) => WorkKinds.Machine("pump", at, yaw, 2, 2), UnitKind.Tracks, "rig", 0.2);
        ArmOption job = Assert.Single(w.ArmOptions(u), a => a.Task == ArmTask.Dismantle);
        w.UseArm(u, job);
        w.Run(p.AutoTime + 2);
        Assert.True(p.Finished);
        Assert.Single(u.Basket);
        Assert.Contains(w.Events, e => e.Kind == "grind");
        var (w2, u2, _) = Before((at, yaw) => WorkKinds.Machine("pump", at, yaw, 2, 2), UnitKind.Tracks, "arm", 0.2);
        Assert.DoesNotContain(w2.ArmOptions(u2), a => a.Task == ArmTask.Dismantle);
        var (w3, u3, wall) = Before((at, yaw) => WorkKinds.Wall(at, yaw, 0), UnitKind.Heavy, "saw", 0.3);
        w3.UseArm(u3, Assert.Single(w3.ArmOptions(u3), a => a.Task == ArmTask.Demolish));
        w3.Run(wall.AutoTime + 3);
        Assert.False(w3.Terrain.SolidAt(new Vec3(0, 0, 0.3)));
    }

    [Fact]
    public void What_was_done_is_kept()
    {
        WorkPiece Make() => WorkKinds.Machine("loader", Vec3.Zero, 0, 3, 2);
        var (w, u, p) = Before((at, yaw) => WorkKinds.Machine("loader", at, yaw, 3, 2), UnitKind.Tracks, "rig", 0.16);
        w.Lead(u, p.Middle);
        w.Run(1.8);
        var hand = new PractisedHand(u, p);
        for (double end = w.Time + 60; w.Time < end && p.Count.Done < 3; w.Run(0.02)) hand.Step(w.Time);
        WorkPiece again = Make();
        again.Recall(p.Keep());
        Assert.Equal(p.Count, again.Count);
        Assert.Equal(p.Next()?.What, again.Next()?.What);
        Assert.False(again.Finished);
    }
}
