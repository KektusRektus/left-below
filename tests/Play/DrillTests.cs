using System.Collections.Generic;
using System.Linq;
using Saltopto.Base;
using Saltopto.Base.Mapping;
using Saltopto.Sim;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Missions;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Play;
using Saltopto.Sim.Protocol;
using Saltopto.Sim.Robots;
using Xunit;
using Xunit.Abstractions;

namespace Saltopto.Tests.Play;

/// <summary>The training ground, and the first jobs, with what everybody starts with: a bare hopper.</summary>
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
        double cabinet = To(new Vec3((b.X0 + b.X1) / 2, (b.Y0 + b.Y1) / 2, 0)), breaker = To(Assert.Single(s.Mission.Switches).At);
        o.WriteLine($"> cabinet {cabinet:F1} m, breaker {breaker:F1} m from the entry, level {s.Level.Terrain.Size:F0} m");
        Assert.InRange(cabinet, 3, 14);
        Assert.InRange(breaker, 3, 14);
    }

    [Fact]
    public void The_course_goes_one_step_at_a_time_and_pays_once()
    {
        var c = new Career().Christened();
        Contract job = c.Course();
        var x = new Expedition(c.Go(job, Bare));
        TeamUnit u = x.Team[0];
        Site s = u.Site;
        var h = (Hopper)u.Robot;
        double area = 0;
        int cells = 0;
        var seen = new List<string>();
        string Step(int most = 1)
        {
            x.Check(_ => new MissionEvidence(area, (_, _) => 0, (_, _) => cells));
            string id = s.Mission.Now?.Id ?? "done";
            Assert.True(s.Mission.Objectives.Count == s.Mission.Step.At);
            seen.Add(id);
            return id;
        }
        Assert.Equal("move", Step());
        Vec2 way = s.Level.NearestWalked(new Vec2((s.Mission.Cabinet.X0 + s.Mission.Cabinet.X1) / 2, (s.Mission.Cabinet.Y0 + s.Mission.Cabinet.Y1) / 2));
        h.Reset(way, 0);
        Assert.Equal("map", Step());
        area = 13;
        Assert.Equal("relay", Step());
        Assert.Equal(1, h.Radio!.RelaysLeft); // one was issued
        h.Radio.DropRelay(h.Position);
        Assert.Equal("cabinet", Step()); // no strobe, no lesson about it
        Assert.Contains(x.Marks(s), m => m.Name == "CABINET");
        Assert.DoesNotContain(x.Marks(s), m => m.Name.StartsWith("BREAKER"));
        cells = 50;
        Assert.Equal("breaker", Step());
        Vec3 at = s.Mission.Switches[0].At;
        h.Reset(s.Level.NearestWalked(new Vec2(at.X, at.Y)), 0);
        s.World.Run(1.5);
        Assert.Contains("closed", x.Throw(u));
        Assert.Equal("home", Step());
        Assert.True(x.GoalMet);
        // in the middle of a save as well
        Expedition again = Expedition.Resume(RunState.Parse(x.Save().Write())!, UnitKind.All, out _)!;
        again.Check(_ => new MissionEvidence(area, (_, _) => 0, (_, _) => cells));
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
        var y = new Expedition(c.Go(job, Bare));
        var (same, _) = c.Settle(job, y, new[] { 0 }, _ => 0);
        Assert.Equal(c.Write(), same.Write());
    }

    /// <summary>The first bunkers have to be possible with what everybody starts with. Without relays there is no signal at any
    /// target; two, as many as a hopper lifts, are enough for each of them when they stand well.</summary>
    [Fact]
    public void Two_relays_reach_every_target_of_the_first_bunkers()
    {
        var lines = new System.Collections.Concurrent.ConcurrentBag<string>();
        var work = new List<(int, Contract, JobKind)>();
        foreach (int seed in new[] { 1, 9, 77, 2026 })
        {
            var c = new Career { Seed = seed };
            foreach (Contract job in c.Offers()) foreach (JobKind kind in new[] { JobKind.Cabinet, JobKind.Power, JobKind.Signal }) work.Add((seed, job, kind));
        }
        System.Threading.Tasks.Parallel.ForEach(work, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 6 }, w =>
        {
            var (seed, job, kind) = w;
            var x = new Expedition(new Career { Seed = seed }.Go(job with { Where = job.Where with { Kind = kind } }, new Crew(UnitKind.Hopper, Pack.Of("relay"))));
            Site s = x.At(x.Setup.TargetFloor);
            var goals = new List<Vec3>();
            if (kind is JobKind.Cabinet) goals.Add(new Vec3((s.Mission.Cabinet.X0 + s.Mission.Cabinet.X1) / 2, (s.Mission.Cabinet.Y0 + s.Mission.Cabinet.Y1) / 2, 0));
            foreach (Mission.Switch q in s.Mission.Switches) goals.Add(q.At);
            if (s.Mission.Goal is { } g) goals.Add(g);
            var link = new Saltopto.Sim.Radio.RadioLink(x.Setup.RadioOf(UnitKind.Hopper), s.Level.Terrain, new Rng(1), s.Level.Base) { SecondAntenna = s.Level.Antenna };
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
                double two = one;
                var good = Enumerable.Range(0, cells.Count).Where(k => home[k] > -88).ToList();
                foreach (int k in Enumerable.Range(0, cells.Count).Where(k => there[k] > -88))
                    foreach (int j in good) if ((cells[j] - cells[k]).Length < 14) { double v = System.Math.Min(System.Math.Min(there[k], home[j]), link.Hop(cells[k], cells[j], true).Rssi); if (v > two) two = v; }
                Assert.True(two > -84, $"{seed} {job.Site} {kind}: {two:F0} dBm");
                lines.Add($"> {seed} {job.Site} {job.Where.Size.Name} level {s.Floor + 1} {kind}: none {none:F0}, one {one:F0}, two {two:F0} dBm; {MathUtil.Hypot(at.X - s.Level.Base.X, at.Y - s.Level.Base.Y):F0} m");
            }
        });
        foreach (string l in lines.OrderBy(l => l)) o.WriteLine(l);
    }
}
