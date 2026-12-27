using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Play;

/// <summary>What can be unlocked, in what order, and what lies in the cabinets of the further bunkers.</summary>
public class TechTreeTests(ITestOutputHelper o)
{
    private static Tech T(string id) => TechTree.Find(id)!;

    [Fact]
    public void It_begins_with_a_bare_hopper_and_everything_else_can_be_reached()
    {
        var c = new Career { Scrap = 1e6 };
        foreach (Firmware f in Firmware.All) c.Practice[f.Kind] = f.Times; // (see FirmwareTests)
        Assert.Equal(new[] { UnitKind.Hopper.Name }, c.Units.Select(u => u.Unit));
        Assert.Equal(1, c.Slots);
        Assert.Equal(new[] { "relay" }, PackItem.All.Where(c.Has).Select(i => i.Id));
        Assert.Equal(Pack.Of("relay:2"), c.Units[0].Pack);
        Assert.Equal(TechTree.All.Count, TechTree.All.Select(t => t.Id).Distinct().Count());
        // every unit, item and upgrade is in it, on a place of its own
        Assert.Equal(UnitKind.All.Length, TechTree.All.Count(t => t.Kind == TechKind.Unit));
        Assert.All(PackItem.All, i => Assert.NotNull(TechTree.Of(i)));
        Assert.Equal(TechTree.All.Count, TechTree.All.Select(t => (t.Branch, t.Column, t.Row)).Distinct().Count());
        Assert.All(TechTree.All, t => Assert.All(t.Needs, n => Assert.NotNull(TechTree.Find(n))));
        // without the drawings all but those eight, and what is built for one of them; with them all
        for (int pass = 0; pass < 2; pass++)
        {
            for (bool more = true; more;)
            {
                more = false;
                foreach (Tech t in TechTree.All) if (c.Open(t)) { c = c.Unlock(t)!; more = true; }
            }
            o.WriteLine($"> {c.Techs.Count} of {TechTree.All.Count}, {1e6 - c.Scrap:F0} scrap");
            if (pass == 0) Assert.Equal(TechTree.Hidden.Append("saw").Append("fw-wall").Append("fw-bars").Append("fw-furniture").OrderBy(x => x), TechTree.All.Where(t => !c.Has(t.Id)).Select(t => t.Id).OrderBy(x => x));
            c = c with { Plans = TechTree.Hidden };
        }
        Assert.Equal(TechTree.All.Count, c.Techs.Count);
        Assert.Equal(PlaySetup.MaxTeam, c.Slots);
        Assert.Equal(3, c.StepOf(Tuning.Cells));
        Assert.Equal(UnitKind.All.Length, c.Units.Count); // the first of a kind comes with it
    }

    [Fact]
    public void Nothing_is_unlocked_out_of_turn_or_on_credit()
    {
        var c = new Career { Scrap = 100 };
        Assert.Null(c.Unlock(T("laser"))); // no camera
        Assert.Equal("camera", Assert.Single(c.Missing(T("laser"))).Id);
        Assert.Null(c.Unlock(T("rover"))); // too dear
        Career cam = c.Unlock(T("camera"))!;
        Assert.Equal(100 - T("camera").Price, cam.Scrap);
        Assert.Null(cam.Unlock(T("camera")));
        Assert.True(cam.Open(T("laser")));
        Career rich = new Career { Scrap = 9999, Techs = new[] { "hopper", "rover", "shotgun", "autoloader" } };
        Assert.False(rich.Found(T("turret")));
        Assert.Null(rich.Unlock(T("turret")));
        Assert.NotNull((rich with { Plans = new[] { "turret" } }).Unlock(T("turret")));
    }

    [Fact]
    public void Every_box_explains_itself()
    {
        foreach (Tech t in TechTree.All)
        {
            Guide g = Guide.Of(t);
            Assert.True(g.What.Length > 10 && g.How.Length > 10, t.Id);
            Assert.NotEmpty(t.Name);
            Assert.NotEmpty(t.Note);
        }
        Assert.All(Guide.All.Keys, k => Assert.Contains(TechTree.All, t => Guide.Key(t) == k));
    }

    [Fact]
    public void Drawings_lie_in_the_further_bunkers_only_and_all_of_them_somewhere()
    {
        foreach (int seed in new[] { 1, 9, 77 })
        {
            Assert.All(Enumerable.Range(0, Career.FirstPlaces), i => Assert.Null(TechTree.ArchiveAt(seed, i)));
            Assert.Equal(TechTree.Hidden.OrderBy(x => x), Enumerable.Range(0, Region.Count).Select(i => TechTree.ArchiveAt(seed, i)?.Id).OfType<string>().OrderBy(x => x));
            Career c = new Career { Seed = seed, Known = Enumerable.Range(0, Region.Count).ToArray() };
            Assert.All(c.Offers(), x => Assert.Equal(TechTree.ArchiveAt(seed, x.Place.Id)?.Id, x.Where.Archive));
        }
    }

    /// <summary>In whatever job: the cabinet with the drawings is there, can be walked up to, and once it is swept the drawings
    /// are the operator's, even if nobody comes back.</summary>
    [Theory]
    [InlineData(JobKind.Cabinet)]
    [InlineData(JobKind.Power)]
    [InlineData(JobKind.Signal)]
    [InlineData(JobKind.BlackBox)]
    [InlineData(JobKind.Recover)]
    [InlineData(JobKind.Own)]
    public void A_swept_archive_gives_its_drawings(JobKind kind)
    {
        foreach (int place in new[] { 3, 5, 9 })
        {
            var c = new Career { Seed = 9, Known = Enumerable.Range(0, Region.Count).ToArray(), Units = new[] { new Owned("Rover") } }.Christened();
            Contract job = c.Offers()[place];
            job = job with { Where = job.Where with { Kind = kind } };
            var x = new Expedition(c.Go(job, new Crew(UnitKind.Rover, Pack.Empty)));
            Site s = x.At(x.Setup.TargetFloor);
            Aabb a = s.Mission.Archive!.Value;
            Assert.Equal(kind == JobKind.Cabinet, s.Mission.Cabinet == a);
            var at = new Vec2((a.X0 + a.X1) / 2, (a.Y0 + a.Y1) / 2);
            Vec2 near = s.Level.NearestWalked(at);
            Assert.True((near - at).Length < 0.8, $"{job.Site} {kind}: {(near - at).Length:F1} m from where one gets");
            Assert.Contains(x.Marks(s), m => m.Name == (kind == JobKind.Cabinet ? "CABINET" : "ARCHIVE"));
            Assert.Null(x.Archived);
            // somebody down there sweeps it
            bool At(Vec3 lo, Vec3 hi) => at.X > lo.X && at.X < hi.X && at.Y > lo.Y && at.Y < hi.Y;
            s.Mission.Update(1, x.Team[0].Robot, s.World.Things, new MissionEvidence(0, (lo, hi) => At(lo, hi) ? 700 : 0, (lo, hi) => At(lo, hi) ? 90 : 0));
            Assert.Equal(TechTree.ArchiveAt(9, place)!.Id, x.Archived);
            Assert.DoesNotContain(x.Marks(s), m => m.Name == "ARCHIVE");
            var (next, bill) = c.Settle(job, x, new[] { 0 }, _ => 0);
            Assert.Contains(bill.Lines, l => l.What.StartsWith("Plans recovered"));
            Assert.Equal(x.Archived, Assert.Single(next.Plans));
            Assert.Null(next.Offers()[place].Where.Archive); // it is not there twice
        }
    }

    [Fact]
    public void A_machine_is_tuned_alone()
    {
        var c = new Career { Scrap = 1000, Techs = new[] { "hopper", "rover", "tracks", "drive-1", "drive-2", "cells-1" }, Units = new[] { new Owned("Tracks"), new Owned("Tracks") } }.Christened();
        int first = c.CostOf(0, UnitKind.Tracks, Tuning.Drive)!.Value;
        Career one = c.Fit(0, UnitKind.Tracks, Tuning.Drive)!;
        Assert.Equal(1000 - first, one.Scrap);
        Assert.Equal((1, 0), (one.Units[0].Tune!.StepOf(Tuning.Drive), (one.Units[1].Tune ?? Tune.None).StepOf(Tuning.Drive)));
        Assert.True(one.CostOf(0, UnitKind.Tracks, Tuning.Drive) > first);
        Career two = one.Fit(0, UnitKind.Tracks, Tuning.Drive)!;
        Assert.Null(two.CostOf(0, UnitKind.Tracks, Tuning.Drive)); // the third step is not researched
        Assert.Null(two.CostOf(0, UnitKind.Tracks, Tuning.Quiet));
        // in the run, too
        Crew Of(int i) => new(UnitKind.Tracks, Pack.Empty) { Tune = two.Units[i].Tune ?? Tune.None };
        var x = new Expedition(two.Go(two.Offers()[0], Of(0), Of(1)));
        double Top(int i) => ((WalkerRobot)x.Team[i].Robot).Params.Chassis.TopSpeed;
        Assert.Equal(1.2, Top(0) / Top(1), 6);
    }

    [Theory]
    [InlineData("Hopper")]
    [InlineData("Walker")]
    [InlineData("Rover")]
    [InlineData("Tracks")]
    [InlineData("Hexapod")]
    [InlineData("Biped")]
    [InlineData("Scout")]
    [InlineData("Heavy")]
    public void Every_tuning_does_what_it_says_on_every_undercarriage(string name)
    {
        UnitKind kind = UnitKind.All.First(k => k.Name == name);
        (double Way, double Watt, double Tough, double Charge, int Noise, bool Fell) Go(Tune tune)
        {
            var t = new Terrain(40, 0.05);
            t.BuildGrid();
            var w = new World(t);
            PlaySetup s = PlaySetup.Default() with { Bare = true };
            var crew = new Crew(kind, Pack.Empty) { Tune = tune };
            IRobot u;
            double used = 0;
            bool fell = false;
            double run = kind.Design is null ? 24 : 8; // (a hop more or less counts for more)
            if (kind.Design is null)
            {
                Hopper h = w.AddHopper(s.HopperOf(crew)!, new Rng(3), new Vec2(-8, 0));
                u = h;
                w.Run(1);
                h.Input.StickWorld = new Vec2(0.8, 0);
            }
            else
            {
                WalkerRobot b = w.AddWalker(s.OutfitOf(crew)!, new Rng(3), new Vec2(-8, 0), 0);
                u = b;
                w.Run(b.Params.Chassis is LeftBelow.Sim.Robots.Locomotion.ScoutParams ? 3 : 1);
                b.Input.Velocity = new Vec2(b.Params.Chassis.TopSpeed, 0);
            }
            double before = u.Battery.UsedMah;
            Vec3 from = u.Position;
            for (int i = 0; i < run * 10; i++) { w.Run(0.1); fell |= u.Fallen; }
            used = u.Battery.UsedMah - before;
            u.Hurt(0.5);
            return ((u.Position - from).Length, used, u.Integrity, (u as WalkerRobot)?.Params.CapacityAh ?? ((Hopper)u).Params.CapacityAh, u.Noises, fell);
        }
        var plain = Go(Tune.None);
        o.WriteLine($"> {name}: {plain.Way:F2} m, {plain.Watt:F2} mAh, {plain.Noise} noises");
        foreach (Tuning t in Tuning.All)
        {
            var done = Go(Tune.None.With(t, Tuning.Steps));
            o.WriteLine($">   {t.Name}: {done.Way:F2} m, {done.Watt:F2} mAh, {done.Noise} noises, left {done.Tough:F2}, {done.Charge:F2} Ah, fell {done.Fell}");
            Assert.False(done.Fell);
            if (t == Tuning.Cells) Assert.Equal(1.6, done.Charge / plain.Charge, 6);
            else if (t == Tuning.Plating) Assert.True(done.Tough > plain.Tough + 0.1);
            else if (t == Tuning.Drive) Assert.InRange(done.Way / plain.Way, 1.1, 1.6);
            else if (t == Tuning.Economy) Assert.InRange(done.Watt / plain.Watt, 0.3, 0.97);
            else if (plain.Noise > 5) Assert.True(done.Noise < 0.7 * plain.Noise);
        }
    }

    [Fact]
    public void A_save_keeps_what_the_depot_and_the_machine_have()
    {
        var c = new Career { Seed = 9, Known = Enumerable.Range(0, 6).ToArray(), Techs = new[] { "hopper", "rover", "arm", "basket-1", "basket-2", "relay", "relays-1" }, Stock = Stock.Empty.With("arm", 1) };
        Contract job = c.Offers()[4];
        job = job with { Where = job.Where with { Kind = JobKind.Signal, Wanted = new[] { HazardKind.Gas } } };
        var x = new Expedition(c.Go(job, new Crew(UnitKind.Rover, Pack.Of("arm")) { Tune = Tune.None.With(Tuning.Plating, 2) }, new Crew(UnitKind.Hopper, Pack.Of("relay"))));
        x.Team[0].Site.World.Run(0.5);
        Expedition y = Expedition.Resume(RunState.Parse(x.Save().Write())!, UnitKind.All, out string? why)!;
        Assert.Null(why);
        for (int i = 0; i < 2; i++) Assert.Equal(x.Team[i].Link.RelaysLeft, y.Team[i].Link.RelaysLeft);
        Assert.Equal(UnitKind.Rover.Relays + 2, y.Team[0].Link.RelaysLeft);
        Assert.Equal(1, y.Team[1].Link.RelaysLeft);
        WalkerParams a = ((WalkerRobot)x.Team[0].Robot).Params, b = ((WalkerRobot)y.Team[0].Robot).Params;
        Assert.Equal((a.Toughness, a.Loadout.Arm!.Basket, a.Shotgun is null), (b.Toughness, b.Loadout.Arm!.Basket, b.Shotgun is null));
        Assert.Equal(1.5, b.Toughness);
        Assert.Equal((x.Setup.Archive, x.Setup.Kind, true), (y.Setup.Archive, y.Setup.Kind, y.Setup.Bare));
        Assert.Equal(x.Setup.Wanted, y.Setup.Wanted);
    }

    /// <summary>Whoever has never heard of a thing rests the mouse on it: a few words for every one of them, and no more.</summary>
    [Fact]
    public void Everything_is_explained_in_plain_words_and_briefly()
    {
        foreach (Tech t in TechTree.All)
        {
            Primer p = Assert.IsType<Primer>(Primer.Of(t));
            Assert.False(string.IsNullOrWhiteSpace(p.Good) || string.IsNullOrWhiteSpace(p.Bad), t.Id);
        }
        foreach (string id in new[] { Primer.Tof, Primer.Lidar, Primer.Lamp, Primer.Leg }) Assert.NotNull(Primer.Find(id));
        foreach (var (id, p) in Primer.All)
        {
            Assert.True(p.What.Length <= 170, $"{id}: {p.What.Length}");
            Assert.True(p.Good.Length <= 60 && p.Bad.Length <= 60, $"{id}: {p.Good.Length}, {p.Bad.Length}");
        }
        // nothing in it that nothing asks for
        var keys = TechTree.All.Select(Guide.Key).Concat(new[] { Primer.Tof, Primer.Lidar, Primer.Lamp, Primer.Leg }).ToHashSet();
        Assert.All(Primer.All.Keys, k => Assert.Contains(k, keys));
    }
}
