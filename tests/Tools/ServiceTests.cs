using System;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Work;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Tools;

/// <summary>Batteries, loads and repairs by hand, on the tray a unit holds out.</summary>
public class ServiceTests(ITestOutputHelper o)
{
    private static World Hall()
    {
        var t = new Terrain(8, 0.1);
        t.BuildGrid();
        return new World(t);
    }

    private static WalkerRobot Unit(World w, string kind, Vec2 at, double yaw, params string[] pack)
    {
        WalkerRobot r = w.AddWalker(Pack.Of(pack).On(UnitKind.All.First(k => k.Name == kind).Design!), new Rng(1), at, yaw, new Rng(2), new Rng(3), new Rng(4));
        r.Reset(at, yaw);
        return r;
    }

    private static void Drain(WalkerRobot u, double to) => u.Battery.Draw(3.7, 3.7, (u.Battery.Soc - to) * u.Params.CapacityAh * 3600);

    private double Work(World world, WalkerRobot w)
    {
        WorkPiece piece = Assert.Single(world.Works, p => p.Service);
        Assert.NotNull(w.Hand);
        world.Run(1.8);
        var hand = new PractisedHand(w, piece);
        double from = world.Time;
        string doing = "";
        for (double end = from + 60; world.Time < end && !piece.Finished; world.Run(0.02))
        {
            hand.Step(world.Time);
            if (hand.Doing != doing) o.WriteLine($"{world.Time - from:F1} {doing = hand.Doing} {piece.Count}");
        }
        Assert.True(piece.Finished, $"{hand.Doing}, tip {piece.Local(w.Hand!.Tip)}, next {piece.Next()?.What} {(piece.Next() is { } n ? piece.Local(n.At) : default)}, aim {piece.Local(w.Position + Mat3.FromQuat(w.Attitude) * (LeftBelow.Sim.Looks.ArmModel.Mount(w.Params) + w.Hand!.Wanted))}");
        o.WriteLine($"{piece.Name}: {world.Time - from:F1} s, {w.ArmReport}");
        return world.Time - from;
    }

    [Theory]
    [InlineData("Walker", "arm")]
    [InlineData("Rover", "arm")]
    [InlineData("Biped", "arm")]
    [InlineData("Tracks", "arm")]
    [InlineData("Tracks", "rig")]
    [InlineData("Heavy", "rig")]
    public void A_battery_is_changed_by_hand(string kind, string arm)
    {
        World world = Hall();
        WalkerRobot w = Unit(world, kind, new Vec2(0, 0), 0.3, arm);
        Drain(w, 0.2);
        w.Spares.Add(Spare.New(SpareKind.Of(w)));
        world.Run(1.5);
        string said = world.Serve(w, Assert.Single(world.UsesOf(w, 0)));
        Assert.StartsWith("ARM: battery change", said);
        Assert.InRange(Work(world, w), 4, 25);
        Assert.InRange(w.Battery.Soc, 0.97, 1);
        Assert.InRange(w.Spares[0].Left, 0.15, 0.2);
        // the tray goes away and the arm is folded
        world.Run(3);
        Assert.Empty(world.Works);
        Assert.Null(w.Hand);
    }

    [Theory]
    [InlineData("spare_shells", 5)]
    [InlineData("spare_shells", 2)]
    [InlineData("spare_belt", 24)]
    [InlineData("spare_grenades", 3)]
    [InlineData("spare_fuel", 1)]
    [InlineData("spare_mine", 1)]
    [InlineData("spare_charge", 1)]
    [InlineData("spare_decoy", 1)]
    [InlineData("spare_flashbang", 1)]
    [InlineData("repair", 1)]
    public void Everything_on_a_tray_can_be_done_with_either_arm(string what, int pieces)
    {
        foreach (string arm in new[] { "arm", "rig" })
        {
            WorkPiece piece = what == "repair" ? ServiceKinds.ForRepair() : ServiceKinds.ForLoading(SpareKind.Find(what)!, pieces);
            var (w, u, p) = WorkTests.Before((at, yaw) => ServiceKinds.Stand(piece, at + new Vec3(0, 0, 0.08), yaw), UnitKind.Tracks, arm, 0.05);
            double t = WorkTests.Do(w, u, p, 60);
            o.WriteLine($"{p.Name} with {arm}: {t:F1} s for {p.Count.Of} steps");
            Assert.InRange(t / p.Count.Of, 0.8, 5);
        }
    }

    [Fact]
    public void A_gun_is_loaded_shell_by_shell()
    {
        World world = Hall();
        WalkerRobot w = world.AddWalker(new WalkerParams { Drive = RoverParams.Wheeled, Loadout = new Loadout { Arm = new(), Spares = new[] { "spare_shells" } }, Shotgun = ShotgunParams.Autoloader }, new Rng(3), new Vec2(0, 0), 0);
        world.Run(0.5);
        for (int i = 0; i < 3; i++) { Assert.NotNull(world.FireShotgun(w)); world.Run(2); }
        int had = w.Gun!.Shells;
        Assert.StartsWith("ARM: shotgun loading", world.Serve(w, Assert.Single(world.UsesOf(w, 0))));
        Assert.Equal(3, world.Works[0].Parts.Count(p => p.Name == "shell"));
        Work(world, w);
        Assert.Equal(had + 3, w.Gun.Shells);
        Assert.Equal(2, w.Spares[0].Left);
    }

    [Theory]
    [InlineData("arm")]
    [InlineData("rig")]
    public void A_unit_beside_it_is_repaired_by_hand(string arm)
    {
        World world = Hall();
        WalkerRobot w = Unit(world, "Tracks", new Vec2(0, 0), 0, arm, "utility"), hurt = Unit(world, "Walker", new Vec2(0.62, 0.12), 1.2);
        world.Run(1.5);
        hurt.Hurt(0.5);
        double was = hurt.Integrity;
        ArmOption a = world.ArmOptions(w).First(x => x.Task == ArmTask.Repair && x.Unit == hurt);
        Assert.StartsWith("ARM: hull repair", world.Serve(w, a));
        Assert.False(w.UtilitySpent);
        Work(world, w);
        Assert.True(w.UtilitySpent);
        Assert.True(hurt.Integrity > was + 0.2);
    }

    [Fact]
    public void A_job_that_is_given_up_changes_nothing()
    {
        World world = Hall();
        WalkerRobot w = Unit(world, "Tracks", new Vec2(0, 0), 0, "arm");
        Drain(w, 0.2);
        w.Spares.Add(Spare.New(SpareKind.Of(w)));
        world.Run(1);
        world.Serve(w, world.UsesOf(w, 0)[0]);
        WorkPiece piece = world.Works[0];
        world.Run(1.8);
        var hand = new PractisedHand(w, piece);
        for (int i = 0; i < 500 && piece.Count.Done < 1; i++) { hand.Step(world.Time); world.Run(0.02); }
        Assert.False(piece.Finished);
        world.Lead(w);
        world.Run(2);
        Assert.Empty(world.Works);
        Assert.Contains("aborted", w.ArmReport);
        Assert.InRange(w.Battery.Soc, 0.15, 0.2);
        Assert.Equal(1, w.Spares[0].Left);
    }

    [Fact]
    public void An_arm_that_has_not_learnt_it_hands_the_job_to_the_operator()
    {
        PlaySetup calm = PlaySetup.Default(4) with { Hazards = HazardLevel.None, Difficulty = Difficulty.Empty, Unrest = false, Haunted = false, Falls = false, Practice = new(StringComparer.Ordinal) { ["battery"] = 2 } };
        foreach (bool taught in new[] { false, true })
        {
            var run = new Expedition(calm.With(new[] { new Crew(UnitKind.Tracks, Pack.Of("arm", "pack_l")) }) with { Taught = taught ? new[] { "battery" } : Array.Empty<string>() });
            var w = (WalkerRobot)run.Team[0].Robot;
            World world = run.Team[0].Site.World;
            world.FitRadio(w, new LeftBelow.Sim.Radio.LinkParams { WallLossPerMetre = 0 }, new Rng(8), run.Team[0].Site.Level.Base);
            world.Run(0.5);
            Drain(w, 0.2);
            Assert.Equal(taught ? null : (2, 3), world.Unlearnt(ArmTask.Swap));
            string said = world.Use(w, world.UsesOf(w, 0)[0]);
            if (taught) { Assert.Contains("changing battery", said); world.Run(8); Assert.Empty(run.Practised); }
            else
            {
                Assert.Contains("Manual control", said);
                Work(world, w);
                Assert.Equal(1, run.Practised["battery"]);
                Assert.Contains("Firmware on offer", w.ArmReport);
            }
            Assert.InRange(w.Battery.Soc, 0.95, 1);
        }
    }
}
