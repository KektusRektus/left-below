using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Play;

/// <summary>The depot: money, offers, what a run changes.</summary>
public class CareerTests
{
    private readonly ITestOutputHelper _out;
    public CareerTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void Offers_stay_the_same_until_a_run_and_pay_more_for_more()
    {
        var c = new Career { Seed = 9 };
        Assert.Equal(c.Offers().Select(o => (o.Site, o.Pay, o.Where.Seed)), c.Offers().Select(o => (o.Site, o.Pay, o.Where.Seed)));
        // the bunker stays, the job in it is another one
        Assert.Equal(c.Offers()[0].Where.Seed, (c with { Runs = 1 }).Offers()[0].Where.Seed);
        Assert.NotEqual(c.Offers()[0].Where.Job, (c with { Runs = 1 }).Offers()[0].Where.Job);
        Assert.Equal(3 + Region.PostsAhead, c.Offers().Count);
        Assert.Equal(4, c.Offers().Count(o => o.Pay > 0)); // (of the two posts one)
        // with more of them known some have no client
        Career all = c with { Known = Enumerable.Range(0, Region.Count).ToArray() };
        IReadOnlyList<Contract> many = all.Offers();
        Assert.Equal(Region.Count + Region.PostsAhead, many.Count);
        Assert.Equal(Career.Clientele + 1, many.Count(o => o.Kind != JobKind.Own));
        double[] sum = new double[3];
        int[] n = new int[3];
        for (int r = 0; r < 40; r++)
            foreach (Contract o in (all with { Runs = r }).Offers())
                if (o.Kind != JobKind.Own && o.Place.Id < Region.Count) { int k = o.Place.Id < 2 ? 0 : o.Place.Id < 8 ? 1 : 2; sum[k] += o.Pay; n[k]++; }
        for (int k = 0; k < 3; k++) sum[k] /= n[k];
        _out.WriteLine($"> pay near by {sum[0]:F0}, further {sum[1]:F0}, far off {sum[2]:F0}");
        Assert.True(sum[0] < sum[1] && sum[1] < sum[2]);
    }

    [Fact]
    public void The_shop_takes_what_things_cost_and_no_more_than_there_is()
    {
        var c = new Career { Scrap = 200, Techs = new[] { "hopper", "rover", "tracks", "cells-1" } };
        Assert.Null(c.Buy(UnitKind.Tracks)); // too dear
        Assert.Null(c.Buy(UnitKind.Biped)); // not unlocked
        Career after = c.Buy(UnitKind.Rover)!;
        Assert.Equal(200 - UnitKind.Rover.Price, after.Scrap);
        Assert.Equal(2, after.Units.Count);
        // the workshop builds nothing out of parts the depot does not have
        UnitKind own = UnitKind.Rover with { Name = "Mine", AsBuilt = true, Design = Pack.Of("arm").On(UnitKind.Rover.Design!) };
        Assert.Contains(TechTree.Lacks(own, c.Has), t => t.Id == "arm");
        Assert.Null((c with { Scrap = 9999 }).Buy(own));
        Assert.All(UnitKind.All, u => Assert.True(Career.PriceOf(u) > 0));
    }

    [Fact]
    public void It_survives_the_file()
    {
        Career c = new Career { Scrap = 999, Plans = new[] { "turret" }, Trained = true }.Unlock(TechTree.Find("camera")!)!.Unlock(TechTree.Find("rover")!)!;
        Career back = Career.Read(c.Write())!;
        Assert.Equal(c.Write(), back.Write());
        Assert.Equal(c.Units, back.Units);
        Assert.Equal(c.Techs, back.Techs);
        Assert.Equal(c.Plans, back.Plans);
        // a unit of an old file gets a name
        Assert.All(Career.Read("""{"scrap": 1, "units": [{"unit": "Rover"}, {"unit": "Hopper"}], "upgrades": {}}""")!.Units, u => Assert.NotNull(u.Name));
        // what a unit took along is remembered with it, and what was done to it
        Career packed = c with { Units = new[] { new Owned("Rover", 0.5) { Name = "Tin", Scars = new[] { "a dent" }, Pack = Pack.Of("arm", "charge:2"), Tune = Tune.None.With(Tuning.Drive, 2) } } };
        Assert.Equal(packed.Units, Career.Read(packed.Write())!.Units);
        Assert.Equal(2, Career.Read(packed.Write())!.Units[0].Tune!.StepOf(Tuning.Drive));
        Assert.Null(Career.Read("{ nonsense"));
    }

    [Fact]
    public void A_career_from_before_the_tree_keeps_all_it_had()
    {
        Career c = Career.Read("""{"scrap": 70, "runs": 5, "units": [{"unit": "Rover", "condition": 0.6}, {"unit": "Walker"}, {"unit": "Hopper"}], "kits": ["Bare", "Recon", "Salvager", "Tether"], "items": ["siren"], "upgrades": {"plating": 2, "hands": 1}}""")!;
        Assert.Equal(70, c.Scrap);
        foreach (string id in new[] { "arm", "charge", "thermal", "fibre", "siren", "sonar", "camera", "relay", "shotgun", "rover", "walker", "hopper", "plating-2", "hands-1" }) Assert.True(c.Has(id), id);
        Assert.False(c.Has("turret"));
        Assert.False(c.Has("plating-3"));
        Assert.Equal(PlaySetup.MaxTeam, c.Slots);
        Assert.Equal(1, c.StepOf(Upgrade.Hands));
        // better plating was on every unit: each of them keeps it, and the gun and the strobe it had
        Assert.All(c.Units, u => Assert.Equal(2, u.Tune!.StepOf(Tuning.Plating)));
        Assert.Equal((1, 1), (c.Units[0].Pack!.Count("shotgun"), c.Units[0].Pack!.Count("strobe")));
        Assert.Equal((1, 1, 1), (c.Units[2].Pack!.Count("camera"), c.Units[2].Pack!.Count("laser"), c.Units[2].Pack!.Count("strobe")));
        Career again = Career.Read(c.Write())!;
        Assert.Equal(c.Techs, again.Techs);
        Assert.Equal(c.Units, again.Units);
    }

    private static MissionEvidence Everything(Site s) => new(50, (_, _) => 9999, (_, _) => 9999);

    [Fact]
    public void A_good_run_pays_and_a_lost_unit_is_gone()
    {
        var c = new Career { Scrap = 0, Units = new[] { new Owned("Hopper"), new Owned("Rover", 0.8) } };
        Contract job = c.Offers()[0];
        PlaySetup go = c.Go(job, new Crew(UnitKind.Rover, Pack.Empty) { Condition = 0.8, Tune = Tune.None.With(Tuning.Plating, 1) }, new Crew(UnitKind.Hopper, Pack.Empty));
        var x = new Expedition(go);
        Assert.Equal(0.8, x.Team[0].Robot.Integrity, 6);
        Assert.Equal(1.25, ((WalkerRobot)x.Team[0].Robot).Params.Toughness);
        x.Check(Everything);
        Assert.True(x.GoalMet);
        x.Team[0].Site.World.Run(0.2);
        x.Use(x.Team[0]);
        Assert.Contains("extracted", x.Use(x.Team[0]));
        Assert.Equal(MissionResult.Running, x.Result);
        // the hopper stays below
        var (next, bill) = c.Settle(job, x, new[] { 1, 0 }, _ => 50);
        _out.WriteLine("> " + string.Join(", ", bill.Lines.Select(l => $"{l.What} {l.Scrap:F0}")));
        Assert.Equal(MissionResult.Complete, bill.Result);
        Assert.Equal(job.Pay + 25, next.Scrap);
        Owned left = Assert.Single(next.Units);
        Assert.Equal(("Rover", 0.8, 1), (left.Unit, left.Condition, left.Runs));
        Assert.True(Career.RepairOf(left, UnitKind.Rover) > 0);
        Assert.Equal(1, next.Lost);

        // everything lost: there is still something to go on with
        var y = new Expedition(next.Go(next.Offers()[0], new Crew(UnitKind.Rover, Pack.Empty) { Condition = 0.8 }));
        y.Team[0].Robot.Hurt(5);
        y.Check(_ => new MissionEvidence(0, (_, _) => 0));
        var (poor, _) = next.Settle(next.Offers()[0], y, new[] { 0 }, _ => 0);
        Assert.Single(poor.Units);
        Assert.Equal(next.Scrap, poor.Scrap);
    }
}
