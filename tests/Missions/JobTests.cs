using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using LeftBelow.Sim;
using LeftBelow.Sim.Creatures;
using Pack = LeftBelow.Sim.Play.Pack;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Missions;

/// <summary>The jobs that are not a cabinet: each can be done, and is done only then.</summary>
public class JobTests
{
    private readonly ITestOutputHelper _out;
    public JobTests(ITestOutputHelper output) => _out = output;

    private static Expedition Go(JobKind kind, Pack? pack = null, int seed = 7) => new(PlaySetup.Default(seed) with
    {
        Floors = 2, Target = 0, Return = true, Kind = kind, Before = new PlaceState(0), Unit = UnitKind.Tracks, Pack = pack ?? Pack.Of("arm"), Hazards = HazardLevel.None, Pits = PitLevel.None,
    });
    private static void Put(TeamUnit u, Vec2 at) => ((WalkerRobot)u.Robot).Drive.Reset(at, 0);
    private static MissionEvidence Nothing(Site _) => new(0, (_, _) => 0, (_, _) => 0);

    /// <summary>Somewhere round it where the unit has room, facing it.</summary>
    private static void Beside(TeamUnit u, Vec3 it, double away)
    {
        Terrain t = u.Site.Level.Terrain;
        for (int k = 0; k < 24; k++)
        {
            double a = k * Math.Tau / 24;
            var p = new Vec2(it.X + away * Math.Cos(a), it.Y + away * Math.Sin(a));
            bool free = true;
            for (double x = -0.15; x < 0.16; x += 0.1) for (double y = -0.15; y < 0.16; y += 0.1) free &= !t.SolidAt(new Vec3(p.X + x, p.Y + y, 0.12)) && Math.Abs(t.Height(p.X + x, p.Y + y)) < 0.04;
            if (!free) continue;
            ((WalkerRobot)u.Robot).Drive.Reset(p, a + Math.PI);
            if (u.Robot.Position.Z > 0.6) continue; // (that would be on top of what hangs there)
            u.Site.World.Run(0.3);
            return;
        }
        Assert.Fail("no room beside it");
    }

    [Fact]
    public void The_current_comes_back_with_two_switches_and_wakes_everything()
    {
        // a lever takes an arm
        Expedition bare = Go(JobKind.Power, Pack.Empty);
        Beside(bare.Team[0], bare.Team[0].Site.Mission.Switches[0].At, 0.65);
        Assert.Contains("not fitted", bare.Throw(bare.Team[0]));
        Assert.False(bare.Team[0].Site.Mission.Switches[0].On);

        Expedition x = Go(JobKind.Power);
        TeamUnit u = x.Team[0];
        Mission m = u.Site.Mission;
        Assert.Equal(2, m.Switches.Count);
        Assert.True((m.Switches[0].At - m.Switches[1].At).Length > 5);
        Assert.Null(x.SwitchBy(u));
        for (int i = 0; i < 2; i++)
        {
            x.Check(Nothing);
            Assert.False(x.GoalMet);
            Beside(u, m.Switches[i].At, 0.65);
            Assert.Same(m.Switches[i], x.SwitchBy(u));
            _out.WriteLine("> " + x.Throw(u));
            var w = (WalkerRobot)u.Robot;
            for (double end = u.Site.World.Time + 12; u.Site.World.Time < end && w.ArmJob is not null;) u.Site.World.Step();
            Assert.True(m.Switches[i].On, w.ArmReport);
        }
        x.Check(Nothing);
        Assert.True(x.GoalMet);
        Assert.True(x.GoesBelow(0));
        u.Site.World.Run(1);
        Assert.True(u.Site.World.Unrest!.Mood >= Mood.Searching);
        Assert.Equal(MissionResult.Running, x.Result); // it still has to come out
    }

    [Fact]
    public void The_recorder_counts_once_it_is_at_the_way_in()
    {
        Expedition x = Go(JobKind.BlackBox);
        TeamUnit u = x.Team[0];
        World w = u.Site.World;
        var r = (WalkerRobot)u.Robot;
        int which = w.Salvage.Count - 1;
        Assert.Equal("recorder", w.Salvage[which].Kind.Name);
        double pace = r.Pace;
        Beside(u, w.Salvage[which].At, 0.42);
        ArmOption take = w.ArmOptions(r).Find(o => o.Task == ArmTask.PickUp && o.Index == which)!;
        _out.WriteLine("> " + w.UseArm(r, take));
        w.Run(10);
        Assert.True(w.Taken(which));
        _out.WriteLine($"> pace {pace:F2} without it, {r.Pace:F2} with it");
        Assert.True(r.Pace < 0.75 * pace);
        x.Check(Nothing);
        Assert.False(x.GoalMet);
        Assert.Empty(w.Keep(0).Taken); // it was not there to begin with
        Put(u, u.Site.Level.Spawn);
        w.Run(0.3);
        x.Use(u);
        x.Check(Nothing);
        Assert.True(x.GoalMet);
        Assert.False(u.Out); // and now deeper, or home
        Assert.True(x.GoesBelow(0));
        Assert.Equal(0, x.HauledValue);
    }

    [Fact]
    public void Somebody_elses_unit_is_towed_out()
    {
        for (int seed = 5; seed < 8; seed++)
        {
            Expedition x = Go(JobKind.Recover, seed: seed);
            TeamUnit u = x.Team[0], other = Assert.Single(x.Wrecks);
            World w = u.Site.World;
            var r = (WalkerRobot)u.Robot;
            Assert.True(other.Robot.Position.Z < 0.45, "it hangs in the air");
            w.Run(1);
            Beside(u, other.Robot.Position, 0.55);
            ArmOption hook = w.ArmOptions(r).Find(o => o.Task == ArmTask.Tow)!;
            w.UseArm(r, hook);
            w.Run(8);
            Assert.Same(other, x.Towed(u));
            x.Check(Nothing);
            Assert.False(x.GoalMet);
            Put(u, u.Site.Level.Spawn);
            w.Run(40);
            Assert.Same(other, x.Towed(u));
            string said = x.Use(u);
            _out.WriteLine($"> {other.Kind.Name}: {said}");
            x.Check(Nothing);
            Assert.True(x.GoalMet && other.Out && !u.Out);
            Assert.DoesNotContain(x.Keep(new PlaceState(0), _ => new Owned("Tracks")).Wrecks, k => k.Foreign);
        }
    }

    [Fact]
    public void A_plan_and_a_picture_are_judged_by_what_the_base_has()
    {
        Expedition x = Go(JobKind.Survey);
        double all = x.Team[0].Site.Mission.Floor;
        _out.WriteLine($"> a survey of {all:F0} m²");
        Assert.InRange(all, 60, 500);
        x.Check(_ => new MissionEvidence(0.75 * all, (_, _) => 0));
        Assert.False(x.GoalMet);
        x.Check(_ => new MissionEvidence(0.81 * all, (_, _) => 0));
        Assert.True(x.GoalMet);

        Expedition y = Go(JobKind.Evidence);
        y.Check(Nothing);
        Assert.False(y.GoalMet);
        y.Check(_ => new MissionEvidence(0, (_, _) => 0) { Creatures = 1 });
        Assert.True(y.GoalMet);
    }

    [Fact]
    public void A_floor_is_clear_when_the_last_machine_is_down_and_a_swarm_counts_as_one()
    {
        var x = new Expedition(PlaySetup.Default(7) with
        {
            Floors = 2, Target = 0, Return = true, Kind = JobKind.Clear, Before = new PlaceState(0), Unit = UnitKind.Tracks, Pack = Pack.Of("mine", "charge"), Difficulty = Difficulty.Hard, Hazards = HazardLevel.None, Pits = PitLevel.None,
        });
        TeamUnit u = x.Team[0];
        World w = u.Site.World;
        var r = (WalkerRobot)u.Robot;
        var (down, all) = Mission.Contacts(w.Things);
        Assert.Equal((0, x.Setup.ContactsAt(0)), (down, all));
        Assert.True(w.Things.Count > all + 4); // ticks
        List<Thing> ticks = w.Things.Where(t => t.With is not null).ToList();
        ticks[0].Hurt(1000, w.Time);
        Assert.Equal(0, Mission.Contacts(w.Things).Down);
        foreach (Thing t in ticks) t.Hurt(1000, w.Time);
        Assert.Equal(1, Mission.Contacts(w.Things).Down);
        x.Check(Nothing);
        Assert.False(x.GoalMet);
        List<Thing> rest = w.Things.Where(t => !t.Dead).ToList();
        foreach (Thing t in rest.SkipLast(1)) t.Hurt(5000, w.Time);
        w.Run(0.1);
        x.Check(Nothing);
        foreach (Objective o in u.Site.Mission.Objectives) _out.WriteLine($"> {o.Text} ({o.Note})");
        Assert.Contains(u.Site.Mission.Objectives, o => o.Text.StartsWith("Last contact") && o.Text.Contains("m "));
        rest[^1].Hurt(5000, w.Time);
        x.Check(Nothing);
        Assert.True(x.GoalMet);
        Assert.Equal(MissionResult.Running, x.Result); // it still has to come out

        // what was used up is there again at the entry
        w.Run(0.3);
        Assert.True(w.SetClaymore(r));
        int left = r.MinesLeft;
        Put(u, u.Site.Level.Spawn);
        w.Run(0.3);
        _out.WriteLine("> " + x.Use(u));
        Assert.Equal(left + 1, r.MinesLeft);
    }

    [Fact]
    public void Every_bunker_can_have_every_job()
    {
        var bad = new List<string>();
        IReadOnlyList<Place> all = Region.Of(4);
        Parallel.For(0, all.Count, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
        {
            foreach (JobKind k in Enum.GetValues<JobKind>())
            {
                if (i % 3 != (int)k % 3 && all[i].Planned > 2) continue; // (the big ones take a while)
                var s = new Site(all[i].Where with { Kind = k, Job = i, Before = new PlaceState(i), Unit = UnitKind.Rover }, all[i].Where.TargetFloor, true, "lidar");
                BunkerLevel l = s.Level;
                bool Open(Vec3 p) => l.Open[(int)((p.Y - l.Terrain.Origin) / l.OpenCell) * l.OpenN + (int)((p.X - l.Terrain.Origin) / l.OpenCell)];
                bool ok = k switch { JobKind.Power => s.Mission.Switches.Count == 2 && s.Mission.Switches.TrueForAll(w => Open(w.At)), JobKind.Recover or JobKind.BlackBox => s.Mission.Goal is { } g && Open(g), JobKind.Survey => s.Mission.Floor > 50, JobKind.Clear => Mission.Contacts(s.World.Things).All > 0, _ => true };
                // and what is to be brought out lies on the floor, not on a table
                if (k == JobKind.Recover && s.Mission.Goal is { } low) for (double up = 0.1; up < 1.15; up += 0.05) ok &= !l.Terrain.SolidAt(low + new Vec3(0, 0, up));
                if (!ok) lock (bad) bad.Add($"{all[i].Name} {k}");
            }
        });
        foreach (string b in bad) _out.WriteLine("> " + b);
        Assert.Empty(bad);
    }

    [Fact]
    public void What_is_offered_can_be_done_with_what_one_has()
    {
        var c = new Career { Seed = 9, Known = Enumerable.Range(0, Region.Count).ToArray() };
        var kinds = new SortedDictionary<JobKind, int>();
        for (int r = 0; r < 60; r++)
            foreach (Contract o in (c with { Runs = r }).Offers()) { kinds[o.Kind] = kinds.GetValueOrDefault(o.Kind) + 1; Assert.NotEmpty(Briefing.Task(o)); Assert.InRange(Briefing.Hearsay(o).Count, 1, 3); }
        Assert.False(kinds.ContainsKey(JobKind.Recover) || kinds.ContainsKey(JobKind.BlackBox));
        Assert.Equal(new[] { JobKind.Own, JobKind.Cabinet, JobKind.Signal }, kinds.Keys); // a bare hopper
        Career armed = c with { Units = new[] { new Owned("Rover") }, Techs = new[] { "hopper", "rover", "camera", "shotgun", "arm", "lidar" } };
        for (int r = 0; r < 60; r++) foreach (Contract o in (armed with { Runs = r }).Offers()) kinds[o.Kind] = kinds.GetValueOrDefault(o.Kind) + 1;
        _out.WriteLine("> " + string.Join(", ", kinds.Select(k => $"{k.Key} {k.Value}")));
        Assert.Equal(Enum.GetValues<JobKind>().Length - 2, kinds.Count); // (neither the training nor the lab is on offer among them)
        foreach (Contract o in armed.Offers().Take(4)) _out.WriteLine($"> {Briefing.Task(o)} They spoke of {string.Join(", ", Briefing.Hearsay(o))}.");
        Contract mains = Enumerable.Range(0, 60).SelectMany(r => (armed with { Runs = r }).Offers()).First(o => o.Kind == JobKind.Power);
        Assert.Equal("ARM", mains.Needs);
        Assert.False(mains.Equipped(new[] { new Crew(UnitKind.Rover, Pack.Empty) }));
        Contract tow = Enumerable.Range(0, 60).SelectMany(r => (armed with { Runs = r }).Offers()).First(o => o.Kind == JobKind.Recover);
        Assert.False(tow.Equipped(new[] { new Crew(UnitKind.Rover, Pack.Empty) }));
        Assert.True(tow.Equipped(new[] { new Crew(UnitKind.Hopper, Pack.Empty), new Crew(UnitKind.Rover, Pack.Of("arm")) }));
    }
}
