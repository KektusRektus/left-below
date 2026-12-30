using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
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

/// <summary>The bunkers on the map: always the same ones, and what is done in them stays done.</summary>
public class PlaceTests
{
    private readonly ITestOutputHelper _out;
    public PlaceTests(ITestOutputHelper output) => _out = output;

    private static MissionEvidence Seen(Site _) => new(50, (_, _) => 9999, (_, _) => 9999);
    private static void Put(TeamUnit u, Vec2 at) => ((WalkerRobot)u.Robot).Drive.Reset(at, 0);
    private static readonly Career Start = new Career { Seed = 9, Units = new[] { new Owned("Tracks"), new Owned("Rover") }, Techs = new[] { "hopper", "rover", "tracks", "arm" }, Stock = Stock.Empty.With("arm", 3) }.Christened();
    private static readonly Crew Tracks = new(UnitKind.Tracks, Pack.Of("arm")), Rover = new(UnitKind.Rover, Pack.Empty);

    /// <summary>Small ones near by, two of them new at any time, and somebody pays for the nearer.</summary>
    [Fact]
    public void There_is_always_a_small_post_near_by_where_nobody_has_been()
    {
        for (int seed = 0; seed < 40; seed++)
        {
            IReadOnlyList<Place> all = Region.All(seed);
            Assert.Equal(Region.Of(seed).Select(p => p.Name), all.Take(Region.Count).Select(p => p.Name));
            List<Place> posts = all.Skip(Region.Count).ToList();
            Assert.Equal(Region.Posts, posts.Select(p => p.Name).Distinct().Count());
            Assert.Equal(Region.Posts, posts.Select(p => p.Where.Seed).Distinct().Count());
            foreach (Place p in posts)
            {
                Assert.True(p.Id == all.ToList().IndexOf(p) && p.Planned == 1 && (p.At - Region.Depot).Length < 6 && p.At.X > 0.5 && p.At.Y > 0.5);
                Assert.True(all.Where(o => o.Id != p.Id).Min(o => (o.At - p.At).Length) > 0.45, $"{seed} {p.Name}");
            }
        }
        var c = new Career { Seed = 9 };
        for (int k = 0; k < Region.Posts; k++)
        {
            List<Contract> posts = c.Offers().Where(o => o.Place.Id >= Region.Count).ToList();
            Assert.Equal(Math.Min(Region.Posts, k + Region.PostsAhead), posts.Count);
            Contract job = posts.Single(o => o.Pay > 0);
            Assert.Equal(Region.Count + k, job.Place.Id);
            c = c with { Runs = c.Runs + 1, Places = new List<PlaceState>(c.Places) { new(job.Place.Id) { Runs = 1, Reached = 1 } } };
        }
        Assert.Single(c.Offers(), o => o.Place.Id >= Region.Count && o.Pay > 0);
    }

    [Fact]
    public void The_country_is_the_same_every_time_and_gets_worse_far_off()
    {
        foreach (int seed in new[] { 1, 9, 77 })
        {
            IReadOnlyList<Place> a = Region.Of(seed), b = Region.Of(seed);
            Assert.Equal(a.Select(p => (p.Name, p.At, p.Where.Seed)), b.Select(p => (p.Name, p.At, p.Where.Seed)));
            Assert.Equal(Region.Count, a.Select(p => p.Name).Distinct().Count());
            foreach (Place p in a) _out.WriteLine($"> {p.Id} {p.Name} ({p.At.X:F1}, {p.At.Y:F1}) {p.Planned}+1 {p.Where.Size.Name} {p.Where.Difficulty.Name} {p.Where.Hazards.Name}");
            Assert.True(a[^1].Planned > a[0].Planned);
            for (int i = 0; i < a.Count; i++) for (int k = 0; k < i; k++) Assert.True((a[i].At - a[k].At).Length > 1.2);
            // from paper to paper every one is found
            var known = new List<int> { 0, 1, 2 };
            while (Region.Next(a, a[known[^1]], known) is { } next) known.Add(next.Id);
            Assert.Equal(Region.Count, known.Count);
        }
    }

    [Fact]
    public void Every_bunker_has_papers_one_can_get_to()
    {
        IReadOnlyList<Place> all = Region.Of(9);
        var bad = new List<string>();
        Parallel.For(0, all.Count, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
        {
            PlaySetup s = all[i].Where with { Before = new PlaceState(i), Unit = UnitKind.Rover };
            foreach (int floor in new[] { s.TargetFloor, s.Floors - 1 })
            {
                var x = new Site(s, floor, true, "lidar");
                if (x.Papers is not { } p || !x.Level.Open[Cell(x.Level, p)]) lock (bad) bad.Add($"{all[i].Name} level {floor + 1}: {(x.Papers is null ? "none, uses " + string.Join(" ", x.Level.Uses.Select((u, k) => u + (x.Level.IsSealed(x.Level.Rooms[k]) ? "!" : ""))) : "not open")}");
                Assert.Equal(floor > s.TargetFloor, x.Mission.Beyond);
                Assert.Equal(floor < s.Floors - 1, x.Level.Lift is not null);
            }
        });
        foreach (string b in bad) _out.WriteLine("> " + b);
        Assert.Empty(bad);
        static int Cell(BunkerLevel l, Vec3 p) => (int)((p.Y - l.Terrain.Origin) / l.OpenCell) * l.OpenN + (int)((p.X - l.Terrain.Origin) / l.OpenCell);
    }

    [Fact]
    public void What_was_done_in_a_bunker_stays_done()
    {
        Contract job = Start.Offers()[0];
        var x = new Expedition(Start.Go(job, Tracks, Rover));
        TeamUnit u = x.Team[0], left = x.Team[1];
        World w = u.Site.World;
        w.Run(0.5);
        Vec3 papers = u.Site.Papers!.Value;
        // a relay, a door, a find, a wire; the rover stays there
        Assert.True(u.Link.DropRelay(u.Robot.Position));
        FloorState f = w.Keep(0);
        int doors = f.Doors.Count;
        Assert.All(f.Doors, d => Assert.Equal(Door.Shut, d));
        if (doors > 0) { DoorState d = w.Doors[0]; w.Blast(d.Door.At + new Vec3(0, 0, 0.1), World.ChargeSize, kind: "breach"); Assert.Equal(Door.Blown, d.State); }
        Assert.False(x.CanRead(u));
        // (somewhere before it with nothing under or over the unit)
        Vec2 by = Enumerable.Range(0, 24).Select(k => new Vec2(papers.X + 0.6 * Math.Cos(k * Math.Tau / 24), papers.Y + 0.6 * Math.Sin(k * Math.Tau / 24)))
            .First(q => new[] { -0.2, 0, 0.2 }.All(a => new[] { -0.2, 0, 0.2 }.All(b => u.Site.Level.Terrain.TopAt(q.X + a, q.Y + b) < 0.05)));
        Put(u, by);
        Assert.True(x.CanRead(u));
        x.ReadPapers(u); // (it has an arm: that takes it a moment)
        w.Run(8);
        Assert.True(u.Site.PapersRead, ((WalkerRobot)u.Robot).ArmReport);
        Assert.False(x.CanRead(u));
        Vec2 home = u.Site.Level.Spawn;
        Put(u, home);
        w.Run(0.3);
        x.Check(Seen);
        x.Use(u);
        x.Use(u);
        Assert.True(u.Out);
        var (next, bill) = Start.Settle(job, x, new[] { 0, 1 }, _ => 80);
        _out.WriteLine("> " + string.Join(" · ", bill.Lines.Select(l => $"{l.What} {l.Scrap:F0}")));
        Assert.Equal(4, next.Known.Count);
        Owned tracks = Assert.Single(next.Units);
        Assert.Equal(1, tracks.Runs);
        Wreck wreck = Assert.Single(next.StateOf(job.Place.Id).Wrecks);
        Assert.Equal(Start.Units[1].Name, wreck.Unit.Name);

        // through the file and back in
        next = Career.Read(next.Write())!;
        Contract again = next.Offers().First(o => o.Place.Id == job.Place.Id);
        Assert.Equal(job.Where.Seed, again.Where.Seed);
        var y = new Expedition(next.Go(again, Tracks));
        World v = y.Team[0].Site.World;
        if (doors > 0) Assert.Equal(Door.Blown, v.Doors[0].State);
        Assert.Single(v.OldNetwork!.Relays);
        Assert.True(y.Team[0].Site.PapersRead);
        TeamUnit lying = Assert.Single(y.Wrecks);
        Assert.True((lying.Robot.Position - left.Robot.Position).Length < 0.5);
        v.Run(1);
        Assert.Single(y.Team[0].Link.SharedRelays);
        Assert.True(lying.Robot.Fallen);

        // the wreck comes out on the strap
        var t = (WalkerRobot)y.Team[0].Robot;
        Put(y.Team[0], new Vec2(lying.Robot.Position.X - 0.45, lying.Robot.Position.Y));
        v.Run(0.5);
        ArmOption hook = v.ArmOptions(t).Find(o => o.Task == ArmTask.Tow)!;
        Assert.DoesNotContain(v.ArmOptions(t), o => o.Task is ArmTask.Repair or ArmTask.Upright); // nothing on board answers
        v.UseArm(t, hook);
        v.Run(8);
        Assert.Same(lying, y.Towed(y.Team[0]));
        Put(y.Team[0], home);
        v.Run(20);
        Assert.Same(lying, y.Towed(y.Team[0]));
        Assert.Contains(wreck.Unit.Name!, y.Use(y.Team[0])); // it is taken off the strap at the way in
        Assert.True(lying.Out);
        y.Use(y.Team[0]);
        var (last, bill2) = next.Settle(again, y, new[] { 0 }, _ => 80);
        _out.WriteLine("> " + string.Join(" · ", bill2.Lines.Select(l => $"{l.What} {l.Scrap:F0}")));
        Assert.DoesNotContain(bill2.Lines, l => l.What.Contains("mapped")); // paid for already
        Assert.Contains(last.Units, o => o.Name == wreck.Unit.Name && o.Scars.Count == 1);
        Assert.Empty(last.StateOf(job.Place.Id).Wrecks);
        Assert.Single(last.StateOf(job.Place.Id).Floors[0].Relays);
    }

    /// <summary>A run that finds an old hopper in the bunker, through a save or not, on the strap or let go at the way in.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void A_unit_that_was_brought_back_is_not_left_below(bool loaded, bool letGo)
    {
        Contract job = Start.Offers()[0];
        Vec2 home = new Expedition(Start.Go(job, Tracks)).Team[0].Site.Level.Spawn;
        var old = new Wreck(new Owned("Hopper") { Name = "Old one" }, 0, home.X + 0.5, home.Y, 0);
        var far = new Wreck(new Owned("Hopper") { Name = "Other" }, 0, home.X + 4, home.Y, 0);
        Career before = Start with { Places = new[] { new PlaceState(job.Place.Id) { Runs = 1, Reached = 1, Wrecks = new[] { old, far } } } };
        job = before.Offers().First(o => o.Place.Id == job.Place.Id);
        var x = new Expedition(before.Go(job, Tracks));
        TeamUnit u = x.Team[0];
        var t = (WalkerRobot)u.Robot;
        Put(u, home);
        u.Site.World.Run(0.5);
        ArmOption hook = u.Site.World.ArmOptions(t).Find(o => o.Task == ArmTask.Tow)!;
        u.Site.World.UseArm(t, hook);
        u.Site.World.Run(8);
        Assert.Equal("Old one", x.Towed(u)?.Name);
        if (loaded)
        {
            // both the run and the career come out of their files, as in a slot
            x = Expedition.Resume(RunState.Parse(x.Save().Write())!, UnitKind.All, out string? why)!;
            Assert.Null(why);
            before = Career.Read(before.Write())!;
            u = x.Team[0];
            t = (WalkerRobot)u.Robot;
            u.Site.World.Run(0.5);
        }
        if (letGo) { u.Site.World.UseArm(t); u.Site.World.Run(0.5); Assert.Null(x.Towed(u)); }
        Assert.Contains("Old one", x.Use(u));
        x.Use(u);
        var (next, _) = before.Settle(job, x, new[] { 0 }, _ => 0);
        Assert.Single(next.Units, o => o.Name == "Old one");
        Assert.Equal("Other", Assert.Single(next.StateOf(job.Place.Id).Wrecks).Unit.Name);

        // a career from before this was mended has it in both places
        Career twice = next with { Places = new[] { next.StateOf(job.Place.Id) with { Wrecks = new[] { old, far } } } };
        Assert.Equal("Other", Assert.Single(Career.Read(twice.Write())!.StateOf(job.Place.Id).Wrecks).Unit.Name);
    }

    /// <summary>Several units dragged to the way in one after the other and let go there all come home with the one that leaves.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Everything_let_go_at_the_way_in_comes_home(bool loaded)
    {
        Career all = Start with { Units = new[] { new Owned("Tracks") { Name = "T" }, new Owned("Rover") { Name = "Broken" }, new Owned("Hopper") { Name = "Folded" }, new Owned("Rover") { Name = "Fit" } }, Techs = Start.Techs.Append("team-3").Append("team-4").ToArray() };
        Contract job = all.Offers()[0];
        Vec2 home = new Expedition(all.Go(job, Tracks)).Team[0].Site.Level.Spawn;
        var old = new[] { new Wreck(new Owned("Hopper") { Name = "Old one" }, 0, home.X + 0.5, home.Y, 0), new Wreck(new Owned("Rover") { Name = "Older" }, 0, home.X + 0.5, home.Y + 0.6, 1) };
        all = all with { Places = new[] { new PlaceState(job.Place.Id) { Runs = 1, Reached = 1, Wrecks = old } } };
        job = all.Offers().First(o => o.Place.Id == job.Place.Id);
        var x = new Expedition(all.Go(job, Tracks, Rover with { Name = "Broken" }, new Crew(UnitKind.Hopper, Pack.Empty) { Name = "Folded" }, Rover with { Name = "Fit" }));
        World w = x.Team[0].Site.World;
        w.Run(0.5);
        x.Team[1].Robot.Hurt(99);
        w.Fold(x.Team[2].Robot);
        w.Run(3);
        // each of them on the strap to the way in, and off it
        int hooked = 0;
        foreach (TeamUnit o in x.Wrecks.Concat(new[] { x.Team[1], x.Team[2] }))
        {
            var t = (WalkerRobot)x.Team[0].Robot;
            foreach (double side in new[] { 0, 1.57, 3.14, 4.71 })
            {
                double a = side;
                t.Drive.Reset(new Vec2(o.Robot.Position.X - 0.42 * Math.Cos(a), o.Robot.Position.Y - 0.42 * Math.Sin(a)), a);
                w.Run(0.3);
                if (w.ArmOptions(t).Find(k => k.Task == ArmTask.Tow && ReferenceEquals(k.Unit, o.Robot)) is not { } hook) continue;
                w.UseArm(t, hook);
                w.Run(8);
                if (ReferenceEquals(o, x.Towed(x.Team[0]))) break;
            }
            if (ReferenceEquals(o, x.Towed(x.Team[0]))) hooked++;
            t.Drive.Reset(home, 0);
            w.Run(8);
            if (t.Towing is not null) w.UseArm(t);
            w.Run(0.5);
            Assert.Null(t.Towing);
        }
        Assert.Equal(4, hooked);
        if (loaded)
        {
            x = Expedition.Resume(RunState.Parse(x.Save().Write())!, UnitKind.All, out _)!;
            all = Career.Read(all.Write())!;
            x.Team[0].Site.World.Run(0.5);
        }
        string first = x.Use(x.Team[0]), second = x.Use(x.Team[0]);
        _out.WriteLine($"> {first} / {second}");
        Assert.True(x.Team[0].Out && x.Team[1].Out && x.Team[2].Out && x.Wrecks.All(o => o.Out));
        // the one that stands there on its wheels is still the operator's, and the run goes on until it is out too
        Assert.False(x.Team[3].Out);
        Assert.Equal(MissionResult.Running, x.Result);
        ((WalkerRobot)x.Team[3].Robot).Drive.Reset(home, 0);
        x.Team[3].Site.World.Run(6);
        x.Use(x.Team[3]);
        x.Use(x.Team[3]);
        Assert.NotEqual(MissionResult.Running, x.Result);
        var (next, _) = all.Settle(job, x, new[] { 0, 1, 2, 3 }, _ => 0);
        Assert.Equal(new[] { "Broken", "Fit", "Folded", "Old one", "Older", "T" }, next.Units.Select(o => o.Name).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Empty(next.StateOf(job.Place.Id).Wrecks);
    }

    [Fact]
    public void The_lift_goes_deeper_than_the_plan_only_after_the_job()
    {
        Contract job = Start.Offers()[0];
        var x = new Expedition(Start.Go(job, Rover));
        TeamUnit u = x.Team[0];
        Vec2 lift = u.Site.Level.Lift!.Value;
        Put(u, lift);
        u.Site.World.Run(0.2);
        Assert.Equal(LiftUse.None, x.Offers(u));
        Assert.Contains("Objective first", x.Use(u));
        x.Check(Seen);
        Assert.Equal(LiftUse.Down, x.Offers(u));
        x.Use(u);
        for (int i = 0; i < 80 && u.Site.Floor == 0; i++) { u.Site.World.Run(0.1); x.Step(); }
        Assert.Equal(1, u.Site.Floor);
        Assert.True(u.Site.Mission.Beyond);
        x.Check(Seen);
        Assert.Equal(MissionResult.Running, x.Result);
        // somebody has been there: from now on it goes there at once
        PlaceState s = x.Keep(new PlaceState(0), _ => new Owned("Rover"));
        Assert.Equal(2, s.Reached);
        Assert.True(new Expedition(job.Where with { Before = s, Unit = UnitKind.Rover }).GoesBelow(0));
    }
}
