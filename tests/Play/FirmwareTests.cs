using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Radio;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Work;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Play;

/// <summary>An arm does by itself only what its operator has done by hand often enough and paid the update for.</summary>
public class FirmwareTests(ITestOutputHelper o)
{
    private static readonly string[] Everything = TechTree.All.Where(t => t.Kind != TechKind.Firmware).Select(t => t.Id).ToArray();

    [Fact]
    public void It_is_for_sale_only_after_practice()
    {
        var c = new Career { Scrap = 1000, Techs = Everything };
        foreach (Firmware f in Firmware.All)
        {
            Tech t = TechTree.Find(f.Id)!;
            Assert.Contains(WorkKinds.Sorts, s => s.Kind == f.Kind && (s.Name == f.Name || f.Kind is "wall" or "furniture"));
            Assert.Equal(f.Kind == "wall" ? 5 : 3, f.Times);
            Career almost = c with { Practice = new() { [f.Kind] = f.Times - 1 } }, enough = c with { Practice = new() { [f.Kind] = f.Times } };
            Assert.Null(almost.Unlock(t));
            Assert.Null((enough with { Techs = new[] { "hopper" } }).Unlock(t)); // no such arm
            Assert.Equal(1000 - f.Price, enough.Unlock(t)!.Scrap);
        }
        // everything there is to dismantle can be learnt
        Assert.All(WorkKinds.Machines, k => Assert.NotNull(Firmware.Find(k)));
    }

    private static (Expedition Run, WalkerRobot Unit, WorkPiece Pump) At(PlaySetup setup)
    {
        var run = new Expedition(setup.With(new[] { new Crew(UnitKind.Tracks, Pack.Of("rig")) }));
        Site site = run.Team[0].Site;
        var w = (WalkerRobot)run.Team[0].Robot;
        site.World.FitRadio(w, new LinkParams { WallLossPerMetre = 0 }, new Rng(8), site.Level.Base);
        double yaw = w.Attitude.Yaw;
        Vec3 ahead = new(System.Math.Cos(yaw), System.Math.Sin(yaw), 0);
        Vec3 at = w.Position + ahead * (w.Params.Chassis.BodySize.X / 2 + 0.36);
        WorkPiece pump = site.World.AddWork(WorkKinds.Machine("pump", at with { Z = site.Level.Terrain.Height(at.X, at.Y) }, yaw + System.Math.PI / 2, 5, 1));
        site.World.Run(0.4);
        return (run, w, pump);
    }

    private static PlaySetup Calm => PlaySetup.Default(4) with { Hazards = HazardLevel.None, Difficulty = Difficulty.Empty, Fauna = Fauna.Stalkers, Unrest = false, Haunted = false, Falls = false };

    [Fact]
    public void Practice_is_counted_and_the_update_brings_the_job_into_the_list()
    {
        var had = new SortedDictionary<string, int>(System.StringComparer.Ordinal) { ["pump"] = 2 };
        var (run, w, pump) = At(Calm with { Practice = had });
        World world = run.Team[0].Site.World;
        Assert.DoesNotContain(world.ArmOptions(w), a => a.Task == ArmTask.Dismantle);
        Assert.Equal("pump set, practice 2/3", run.WorkBy(run.Team[0]));
        Assert.Equal("ARM: manual control", run.Lead(run.Team[0]));
        world.Run(1.8);
        var hand = new PractisedHand(w, pump);
        for (double end = world.Time + 60; world.Time < end && !pump.Finished; world.Run(0.02)) hand.Step(world.Time);
        Assert.True(pump.Finished, hand.Doing);
        o.WriteLine($"> {w.ArmReport}");
        Assert.Equal(1, run.Practised["pump"]);
        Assert.Contains("Firmware on offer", w.ArmReport);
        // it goes through a save, and into the career
        RunState kept = RunState.Parse(run.Save().Write())!;
        Assert.Equal(1, kept.Practised["pump"]);
        Assert.Equal(2, kept.Setup.Practice!["pump"]);
        var c = new Career { Techs = Everything, Units = new[] { new Owned("Tracks") }, Practice = had }.Christened();
        var (next, bill) = c.Settle(c.Offers()[0], run, new[] { 0 }, _ => 0);
        Assert.Equal(3, next.Practised("pump"));
        Assert.Contains(bill.Lines, l => l.What == "Firmware on offer: pump set");
        Assert.Equal(3, Career.Read(next.Write())!.Practised("pump"));
    }

    [Fact]
    public void What_an_arm_has_learnt_it_does_by_itself_and_that_is_no_practice()
    {
        var (run, w, pump) = At(Calm with { Practice = new(), Taught = new[] { "pump" } });
        World world = run.Team[0].Site.World;
        ArmOption auto = world.ArmOptions(w).Single(a => a.Task == ArmTask.Dismantle);
        world.UseArm(w, auto);
        for (double end = world.Time + 60; world.Time < end && !pump.Finished;) world.Run(0.5);
        Assert.True(pump.Finished);
        Assert.Empty(run.Practised);
        // where nobody counts every arm does everything
        var (free, u, _) = At(Calm);
        Assert.Contains(free.Team[0].Site.World.ArmOptions(u), a => a.Task == ArmTask.Dismantle);
    }
}
