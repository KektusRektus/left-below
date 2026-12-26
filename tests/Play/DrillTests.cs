using System.Collections.Generic;
using System.Linq;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Play;

/// <summary>The training ground with the tracked unit it lends, and the first jobs with what everybody starts with: a bare hopper.</summary>
public class DrillTests(ITestOutputHelper o)
{
    private static readonly Crew Bare = new(UnitKind.Hopper, Pack.Empty);

    [Fact]
    public void Nothing_lives_there_and_its_targets_are_near()
    {
        var c = new Career();
        Contract job = c.Course();
        Assert.Equal(Drill.Pay, job.Pay);
        Assert.NotEmpty(Briefing.Task(job));
        var x = new Expedition(c.Go(job, Bare));
        Site s = x.At(0);
        Assert.Empty(s.World.Things);
        Assert.Empty(s.Level.Hazards);
        Assert.Empty(s.Level.Pits);
        double To(Vec3 p) => MathUtil.Hypot(p.X - s.Level.Spawn.X, p.Y - s.Level.Spawn.Y);
        Aabb b = s.Mission.Cabinet;
        double cabinet = To(new Vec3((b.X0 + b.X1) / 2, (b.Y0 + b.Y1) / 2, 0));
        o.WriteLine($"> cabinet {cabinet:F1} m from the entry, level {s.Level.Terrain.Size:F0} m");
        Assert.InRange(cabinet, 3, 14);
        Assert.Empty(s.Mission.Switches);
        // somebody keeps the place tidy
        Assert.Empty(s.Level.Remains);
        Assert.Empty(s.World.Remains);
    }

    [Fact]
    public void The_course_goes_one_step_at_a_time_and_pays_once()
    {
        var c = new Career().Christened();
        Contract job = c.Course();
        var x = new Expedition(c.Go(job, Bare));
        TeamUnit u = x.Team[0];
        Site s = u.Site;
        var h = (LeftBelow.Sim.Robots.Walkers.WalkerRobot)u.Robot;
        Assert.Same(UnitKind.Tracks, u.Kind);
        Assert.True(h.Params.HasCamera && h.Params.Shotgun is null); // (whatever was asked to go)
        int cells = 0, erased = 0, sent = 0;
        bool looked = false;
        Mission m = s.Mission;
        MissionEvidence Seen(Site _) => new(0, (_, _) => 20 * cells, (_, _) => cells) { Erased = erased, Looked = looked, Sent = sent };
        string Step() { x.Check(Seen); return m.Now?.Id ?? "done"; }
        // the talk before anything runs
        Assert.Equal("hello", m.Now!.Id);
        Assert.True(m.Held && m.Waits && m.Next());
        Assert.Equal("view", m.Now.Id);
        Assert.True(m.Held && m.Next());
        Assert.Equal("model", Step());
        Assert.False(m.Held);
        Assert.True(m.Escorted);
        Assert.True(m.Next());
        Assert.Equal("mouse", Step());
        Assert.Equal("mouse", Step());
        looked = true;
        h.Reset(s.Level.Spawn, 0);
        Assert.Equal("spin", Step());
        Assert.False(m.Waits);
        Assert.False(m.Next()); // it has to be done, not read
        for (int i = 1; i < 11; i++) { h.Reset(s.Level.Spawn, i * 0.5); Assert.Equal("spin", Step()); }
        h.Reset(s.Level.Spawn, 6.2);
        Assert.Equal("drive", Step());
        Vec2 way = s.Level.NearestWalked(new Vec2((m.Cabinet.X0 + m.Cabinet.X1) / 2, (m.Cabinet.Y0 + m.Cabinet.Y1) / 2));
        Assert.Equal("drive", Step());
        h.Reset(way, 0);
        Assert.Equal("camera", Step());
        Assert.True(m.Next());
        Assert.Equal("send", Step());
        Assert.Equal("send", Step()); // it is there, but not by itself
        sent = 1;
        Assert.Equal("relay", Step());
        Assert.Equal("relay", Step());
        Assert.True(h.Radio!.RelaysLeft >= 2);
        h.Radio.DropRelay(h.Position);
        Assert.Equal("anchor", Step());
        Assert.True(m.Next());
        Assert.Equal("help", Step());
        // what was done before it was asked for is read all the same
        erased = 1;
        Assert.True(m.Next());
        Assert.Equal("rollback", Step());
        Assert.Equal("rollback", Step());
        Assert.True(m.Waits && m.Next());
        Assert.Equal("cabinet", Step());
        Assert.Contains(x.Marks(s), k => k.Name == "CABINET");
        Assert.Equal(7, m.Objectives.Count);
        cells = 50;
        Assert.Equal("home", Step());
        Assert.False(m.Waits);
        Assert.True(x.GoalMet);
        // in the middle of a save as well
        Expedition again = Expedition.Resume(RunState.Parse(x.Save().Write())!, UnitKind.All, out _)!;
        again.Check(_ => new MissionEvidence(0, (_, _) => 20 * cells, (_, _) => cells));
        Assert.Equal("home", again.At(0).Mission.Now!.Id);
        h.Reset(s.Level.Spawn, 0);
        s.World.Run(1.5);
        x.Use(u);
        Assert.Contains("extracted", x.Use(u));
        Assert.Equal(MissionResult.Complete, x.Result);
        var (next, bill) = c.Settle(job, x, new[] { 0 }, _ => 40);
        Assert.Equal(c.Scrap + Drill.Pay, next.Scrap);
        Assert.True(next.Trained);
        Assert.Equal(c.Units, next.Units);
        Assert.Equal(c.Offers().Select(q => q.Pay), next.Offers().Select(q => q.Pay)); // it counts as no run
        Assert.Equal(0, next.Course().Pay);
        // given up half way: nothing is paid and nothing is lost
        var y = new Expedition(c.Go(job));
        var (same, _) = c.Settle(job, y, new[] { 0 }, _ => 0);
        Assert.Equal(c.Write(), same.Write());
    }

    /// <summary>The first relay is dropped where the lesson about it comes, a few metres in. One more brings the signal to the
    /// cabinet, so nobody gets stuck in the course.</summary>
    [Fact]
    public void Its_relays_reach_the_cabinet()
    {
        var c = new Career();
        var x = new Expedition(c.Go(c.Course(), Bare));
        BunkerLevel l = x.At(0).Level;
        Aabb b = x.At(0).Mission.Cabinet;
        Vec2 t = l.NearestWalked(new Vec2((b.X0 + b.X1) / 2, (b.Y0 + b.Y1) / 2));
        var at = new Vec3(t.X, t.Y, 0.1);
        var link = new LeftBelow.Sim.Radio.RadioLink(x.Setup.RadioOf(Drill.Loan), l.Terrain, new Rng(1), l.Base);
        Assert.True(link.Params.MaxRelays >= 2);
        bool[] walk = l.Walk();
        var cells = Enumerable.Range(0, walk.Length).Where(k => walk[k]).Where((_, i) => i % 23 == 0)
            .Select(k => new Vec3(l.Terrain.Origin + (k % l.OpenN + 0.5) * l.OpenCell, l.Terrain.Origin + (k / l.OpenN + 0.5) * l.OpenCell, 0.1)).ToList();
        double Off(Vec3 p) => MathUtil.Hypot(p.X - l.Spawn.X, p.Y - l.Spawn.Y);
        double Level(params Vec3[] relays)
        {
            link.Relays.Clear();
            link.Relays.AddRange(relays);
            link.RelayVersion++;
            link.UpdateChannel(0, at);
            return link.Rssi - link.Fade;
        }
        // (places in the room the unit starts in)
        var first = cells.Where(p => Off(p) is > 3 and < 3.6 && p.Y < l.Spawn.Y + 3).Take(6).ToList();
        Assert.NotEmpty(first);
        foreach (Vec3 one in first)
        {
            var best = cells.Where(p => Off(p) < 12).Select(p => (At: p, Rssi: Level(one, p))).MaxBy(p => p.Rssi);
            o.WriteLine($"> first at {one.X:F1} {one.Y:F1}: alone {Level(one):F0} dBm, with one at {best.At.X:F1} {best.At.Y:F1} {best.Rssi:F0} dBm");
            Assert.True(best.Rssi > -84);
        }
    }

    /// <summary>The first bunkers have to be possible with what everybody starts with. Without relays there is no signal at any
    /// target; two, as many as a hopper lifts, are
    /// enough in the small ones when they stand well; in a bigger one it goes back to the way in for more once.</summary>
    [Fact]
    public void Relays_reach_every_target_of_the_first_bunkers()
    {
        var lines = new System.Collections.Concurrent.ConcurrentBag<string>();
        var work = new List<(int, Contract, JobKind)>();
        foreach (int seed in new[] { 1, 9, 77, 2026 })
        {
            var c = new Career { Seed = seed };
            foreach (Contract job in c.Offers()) foreach (JobKind kind in new[] { JobKind.Cabinet, JobKind.Signal }) work.Add((seed, job, kind));
        }
        System.Threading.Tasks.Parallel.ForEach(work, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 6 }, w =>
        {
            var (seed, job, kind) = w;
            var x = new Expedition(new Career { Seed = seed }.Go(job with { Where = job.Where with { Kind = kind } }, new Crew(UnitKind.Hopper, Pack.Of("relay"))));
            Site s = x.At(x.Setup.TargetFloor);
            var goals = new List<Vec3>();
            if (kind is JobKind.Cabinet) goals.Add(new Vec3((s.Mission.Cabinet.X0 + s.Mission.Cabinet.X1) / 2, (s.Mission.Cabinet.Y0 + s.Mission.Cabinet.Y1) / 2, 0));
            if (s.Mission.Goal is { } g) goals.Add(g);
            var link = new LeftBelow.Sim.Radio.RadioLink(x.Setup.RadioOf(UnitKind.Hopper), s.Level.Terrain, new Rng(1), s.Level.Base) { BaseLoss = PlaySetup.ShaftLoss(s.Floor) };
            bool[] walk = s.Level.Walk();
            var cells = Enumerable.Range(0, walk.Length).Where(k => walk[k]).Where((_, i) => i % 9 == 0).Select(k => new Vec3(s.Level.Terrain.Origin + (k % s.Level.OpenN + 0.5) * s.Level.OpenCell, s.Level.Terrain.Origin + (k / s.Level.OpenN + 0.5) * s.Level.OpenCell, 0.06)).ToList();
            foreach (Vec3 goal in goals)
            {
                Vec2 p = s.Level.NearestWalked(new Vec2(goal.X, goal.Y));
                var at = new Vec3(p.X, p.Y, 0.1);
                double Level(params Vec3[] relays)
                {
                    link.Relays.Clear();
                    link.Relays.AddRange(relays);
                    link.RelayVersion++;
                    link.UpdateChannel(0, at);
                    return link.Rssi - link.Fade;
                }
                double none = Level();
                // every cell's own way home, and its way to the target
                var home = cells.Select(q => { link.Relays.Clear(); link.RelayVersion++; link.UpdateChannel(0, q); return link.Rssi - link.Fade; }).ToList();
                var there = cells.Select(q => link.Hop(at, q, true).Rssi).ToList();
                double one = System.Math.Max(none, Enumerable.Range(0, cells.Count).Max(k => System.Math.Min(home[k], there[k])));
                // two: as many as it lifts at once; three: it went back to the way in for more
                double[] by = home.ToArray();
                double With(double[] way) => System.Math.Max(none, Enumerable.Range(0, cells.Count).Max(k => System.Math.Min(way[k], there[k])));
                double[] Next(double[] way)
                {
                    var better = (double[])way.Clone();
                    for (int k = 0; k < cells.Count; k++)
                        for (int j = 0; j < cells.Count; j++)
                            if (way[j] > System.Math.Max(-88, better[k]) && (cells[j] - cells[k]).Length < 14) better[k] = System.Math.Max(better[k], System.Math.Min(way[j], link.Hop(cells[k], cells[j], true).Rssi));
                    return better;
                }
                by = Next(by);
                double two = With(by), three = two > -84 ? two : With(Next(by));
                Assert.True((job.Where.Size == BunkerSize.Small ? two : three) > -84, $"{seed} {job.Site} {kind}: {two:F0}, {three:F0} dBm");
                lines.Add($"> {seed} {job.Site} {job.Where.Size.Name} level {s.Floor + 1} {kind}: none {none:F0}, one {one:F0}, two {two:F0}, three {three:F0} dBm; {MathUtil.Hypot(at.X - s.Level.Base.X, at.Y - s.Level.Base.Y):F0} m");
            }
        });
        foreach (string l in lines.OrderBy(l => l)) o.WriteLine(l);
    }
}
