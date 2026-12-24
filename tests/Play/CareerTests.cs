using System.Collections.Generic;
using System.Linq;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Missions;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Play;
using Saltopto.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace Saltopto.Tests.Play;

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
        Assert.Equal(3, c.Offers().Count);
        Assert.All(c.Offers(), o => Assert.True(o.Pay > 0));
        // with more of them known some have no client
        Career all = c with { Known = Enumerable.Range(0, Region.Count).ToArray() };
        IReadOnlyList<Contract> many = all.Offers();
        Assert.Equal(Region.Count, many.Count);
        Assert.Equal(Career.Clientele, many.Count(o => o.Kind != JobKind.Own));
        double[] sum = new double[3];
        int[] n = new int[3];
        for (int r = 0; r < 40; r++)
            foreach (Contract o in (all with { Runs = r }).Offers())
                if (o.Kind != JobKind.Own) { int k = o.Place.Id < 2 ? 0 : o.Place.Id < 8 ? 1 : 2; sum[k] += o.Pay; n[k]++; }
        for (int k = 0; k < 3; k++) sum[k] /= n[k];
        _out.WriteLine($"> pay near by {sum[0]:F0}, further {sum[1]:F0}, far off {sum[2]:F0}");
        Assert.True(sum[0] < sum[1] && sum[1] < sum[2]);
    }

    [Fact]
    public void The_shop_takes_what_things_cost_and_no_more_than_there_is()
    {
        var c = new Career { Scrap = 200 };
        Assert.Null(c.Buy(UnitKind.Tracks));
        Career after = c.Buy(UnitKind.Rover)!;
        Assert.Equal(200 - UnitKind.Rover.Price, after.Scrap);
        Assert.Equal(3, after.Units.Count);
        Assert.Null(c.Buy(PackItem.Find("microphone")!)); // everybody has it
        PackItem arm = PackItem.Find("arm")!;
        Assert.False(c.Has(arm));
        Assert.True(c.Buy(arm)!.Has(arm));
        Assert.Null(c.Buy(arm)!.Buy(arm));
        Career up = c.Buy(Upgrade.Cells)!;
        Assert.Equal(1, up.StepOf(Upgrade.Cells));
        Assert.Equal(0, c.StepOf(Upgrade.Cells));
        Assert.Equal(1.2 * UnitKind.Rover.Design!.CapacityAh, up.Improve(UnitKind.Rover.Design!).CapacityAh, 9);
        Assert.All(UnitKind.All, u => Assert.True(Career.PriceOf(u) > 0));
    }

    [Fact]
    public void It_survives_the_file()
    {
        Career c = new Career { Scrap = 999 }.Buy(Upgrade.Hands)!.Buy(PackItem.Find("fibre")!)!.Buy(UnitKind.Biped)!;
        Career back = Career.Read(c.Write())!;
        Assert.Equal(c.Write(), back.Write());
        Assert.Equal(c.Units, back.Units);
        Assert.Equal(1, back.StepOf(Upgrade.Hands));
        // a unit of an old file gets a name
        Assert.All(Career.Read("""{"scrap": 1, "units": [{"unit": "Rover"}, {"unit": "Hopper"}], "upgrades": {}}""")!.Units, u => Assert.NotNull(u.Name));
        // what a unit took along is remembered with it
        Career packed = c with { Units = new[] { new Owned("Rover", 0.5) { Name = "Tin", Scars = new[] { "a dent" }, Pack = Pack.Of("arm", "charge:2") } } };
        Assert.Equal(packed.Units, Career.Read(packed.Write())!.Units);
        Assert.Null(Career.Read("{ nonsense"));
        Assert.Null(Career.Read("{}") is { Units.Count: 0 } x ? x : null);
    }

    [Fact]
    public void Kits_bought_before_stay_as_their_items()
    {
        Career c = Career.Read("""{"scrap": 70, "units": [{"unit": "Rover", "condition": 0.6}], "kits": ["Bare", "Recon", "Salvager", "Tether"], "upgrades": {}}""")!;
        Assert.Equal(70, c.Scrap);
        Assert.Equal(new[] { "arm", "charge", "thermal", "fibre" }, c.Items);
        Assert.Equal(c.Items, Career.Read(c.Write())!.Items);
        Assert.True(c.Has(PackItem.Find("sonar")!));
        Assert.False(c.Has(PackItem.Find("turret")!));
    }

    private static MissionEvidence Everything(Site s) => new(50, (_, _) => 9999, (_, _) => 9999);

    [Fact]
    public void A_good_run_pays_and_a_lost_unit_is_gone()
    {
        var c = new Career { Scrap = 0, Upgrades = new() { ["plating"] = 1 } };
        Contract job = c.Offers()[0];
        PlaySetup go = c.Go(job, new Crew(UnitKind.Rover, Pack.Empty) { Condition = 0.8 }, new Crew(UnitKind.Hopper, Pack.Empty));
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
