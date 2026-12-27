using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;

namespace LeftBelow.Tests.Play;

/// <summary>The depot's shelves: everything a unit takes along is bought by the piece, and what comes back with it can be used again.</summary>
public class StockTests
{
    private static Career With(double scrap, string items, params string[] techs)
    {
        Stock s = Stock.Empty;
        foreach (string i in items.Split(' ', System.StringSplitOptions.RemoveEmptyEntries)) s = s.With(i.Split(':')[0], int.Parse(i.Split(':')[1]));
        return new Career { Seed = 7, Scrap = scrap, Techs = TechTree.Start.Concat(techs).ToList(), Stock = s };
    }

    [Fact]
    public void Everything_a_unit_can_take_has_a_price_except_a_relay()
    {
        foreach (PackItem i in PackItem.All)
        {
            var of = Supply.Of(i);
            Assert.True(i.Id == PartCatalogue.Relay ? of is null : of is { What.Price: > 0, Count: > 0 }, i.Id);
        }
        foreach (Supply s in Supply.All)
        {
            Assert.NotEmpty(s.Name);
            // unlocking something and selling it is no business
            if (TechTree.Find(s.Id) is { } t && t.Price > 0) Assert.True(Career.ComesWith(t).Sum(x => x.Value * Supply.Find(x.Key)!.Back) < t.Price, s.Id);
        }
    }

    [Fact]
    public void An_item_is_unlocked_once_and_paid_for_by_the_piece()
    {
        Career c = With(1000, "", "rover");
        Tech camera = TechTree.Find("camera")!;
        Assert.Null(c.Buy(Supply.Find("camera")!, 1)); // (nobody sells it yet)
        c = c.Unlock(camera)!;
        Assert.Equal(1, c.Stock.Count("camera"));
        double had = c.Scrap;
        Career two = c.Buy(Supply.Find("camera")!, 1)!;
        Assert.Equal((2, had - Supply.Find("camera")!.Price), (two.Stock.Count("camera"), two.Scrap));
        Assert.Equal(1, c.Stock.Count("camera"));
        Assert.Null((c with { Scrap = 3 }).Buy(Supply.Find("camera")!, 1));
        Career sold = two.Sell(Supply.Find("camera")!, 2)!;
        Assert.Equal(0, sold.Stock.Count("camera"));
        Assert.Equal(two.Scrap + Supply.Find("camera")!.Price, sold.Scrap);
        Assert.Null(sold.Sell(Supply.Find("camera")!, 1));
        // a weapon comes with something to fire
        Career armed = (c with { Scrap = 5000, Techs = TechTree.All.Select(t => t.Id).Where(i => i != "shotgun").ToList(), Plans = TechTree.All.Select(t => t.Id).ToList() }).Unlock(TechTree.Find("shotgun")!)!;
        Assert.True(armed.Stock.Count("spare_shells") >= 5 && armed.Stock.Count("shotgun") == 1);
        Assert.Equal(two.Stock, Career.Read(two.Write())!.Stock);
    }

    [Fact]
    public void Two_units_need_two_of_it()
    {
        Career c = With(100, "camera:1 shotgun:1 spare_shells:0", "rover", "camera", "shotgun");
        var one = (UnitKind.Rover, Pack.Of("camera", "relay"));
        Assert.Empty(c.Short(new[] { one }, out _));
        SortedDictionary<string, int> lacks = c.Short(new[] { one, one }, out _);
        Assert.Equal(new[] { new KeyValuePair<string, int>("camera", 1) }, lacks);
        Assert.Empty(c.Buy(lacks)!.Short(new[] { one, one }, out _));
        // a gun may go in with what there is
        Assert.Empty(c.Short(new[] { (UnitKind.Quadruped, Pack.Of("shotgun")) }, out var rounds));
        Assert.Equal(Supply.FiredBy("shotgun")!.Value.Rounds, rounds["spare_shells"]);
        // and nobody goes in with what is not there
        PlaySetup s = c.Go(c.Offers()[0], new Crew(one.Item1, one.Item2), new Crew(one.Item1, one.Item2));
        Assert.Equal((1, 0), (s.Team[0].Pack.Count("camera"), s.Team[1].Pack.Count("camera")));
        Assert.Equal(1, s.Team[1].Pack.Count("relay"));
    }

    private static Expedition Run(Career c, Contract job, params Crew[] crew) => new(c.Go(job, crew));

    /// <summary>Out by the way in: a first time to be served, a second time for good.</summary>
    private static void Leave(Expedition x, TeamUnit u)
    {
        u.Site.World.Run(0.2);
        for (int i = 0; i < 2 && !u.Out; i++) x.Use(u);
        Assert.True(u.Out);
    }

    [Fact]
    public void What_was_fired_is_gone_and_the_rest_is_back_on_the_shelf()
    {
        Career c = With(100, "microphone:2 shotgun:1 spare_shells:9", "rover", "microphone", "shotgun");
        Contract job = c.Offers()[0];
        Expedition x = Run(c, job, new Crew(UnitKind.Quadruped, Pack.Of("shotgun", "microphone")));
        var w = (WalkerRobot)x.Team[0].Robot;
        int load = w.Gun!.Shells;
        Assert.Equal(Supply.FiredBy("shotgun")!.Value.Rounds, load);
        Assert.Equal((9 - load, 1, 0), (x.Stock!.Count("spare_shells"), x.Stock.Count("microphone"), x.Stock.Count("shotgun")));
        Assert.Equal(c.Stock, With(0, "microphone:2 shotgun:1 spare_shells:9").Stock);
        x.Team[0].Site.World.Run(0.2);
        Assert.NotNull(x.Team[0].Site.World.FireShotgun(w));
        x.Use(x.Team[0]); // (served from the shelves)
        Assert.Equal(load, w.Gun.Shells);
        Assert.Equal(8 - load, x.Stock.Count("spare_shells"));
        // the same from a save
        var again = Expedition.Resume(RunState.Parse(x.Save().Write())!, UnitKind.All, out _);
        Assert.Equal(x.Stock, again!.Stock);
        Leave(x, x.Team[0]);
        Career after = c.Settle(job, x, new[] { 0 }, _ => 0).Item1;
        Assert.Equal(With(0, "microphone:2 shotgun:1 spare_shells:8").Stock, after.Stock);
    }

    [Fact]
    public void Empty_shelves_leave_a_gun_empty_and_a_lost_unit_takes_its_things_with_it()
    {
        Career c = With(100, "microphone:2 shotgun:1", "rover", "microphone", "shotgun");
        Contract job = c.Offers()[0];
        Expedition x = Run(c, job, new Crew(UnitKind.Quadruped, Pack.Of("shotgun", "microphone")));
        Assert.Equal(0, ((WalkerRobot)x.Team[0].Robot).Gun!.Shells);
        x.Team[0].Site.World.Run(0.2);
        Assert.Contains("no more ammunition", x.Use(x.Team[0]));
        x.Team[0].Robot.Hurt(9);
        x.Check(_ => new LeftBelow.Sim.Missions.MissionEvidence(0, (_, _) => 0));
        Career after = c.Settle(job, x, new[] { 0 }, _ => 0).Item1;
        Assert.Equal(With(0, "microphone:1").Stock, after.Stock);
    }

    [Fact]
    public void An_older_career_finds_its_shelves_filled()
    {
        Career c = With(100, "", "rover", "microphone", "shotgun") with { Units = new[] { new Owned("Walker") { Pack = Pack.Of("shotgun", "microphone") }, new Owned("Rover") { Pack = Pack.Of("microphone") } } };
        string old = System.Text.RegularExpressions.Regex.Replace(c.Write(), "\"stock\":\\s*\\{(?:[^{}]|\\{[^{}]*\\})*\\},?", "");
        Assert.DoesNotContain("\"stock\"", old);
        Stock s = Career.Read(old)!.Stock;
        Assert.Equal((2, 1), (s.Count("microphone"), s.Count("shotgun")));
        Assert.True(s.Count("spare_shells") >= 5);
    }
}
