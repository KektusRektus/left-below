using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Missions;

/// <summary>Something down there sends: it is found by how strong it is, and what is bad on the way is measured.</summary>
public class SignalJobTests(ITestOutputHelper o)
{
    private static PlaySetup Job(int place, int seed = 9, params HazardKind[] wanted) => Region.Of(seed)[place].Where with { Kind = JobKind.Signal, Wanted = wanted, Unit = UnitKind.Rover, Bare = true, Job = 1, Unrest = false, Haunted = false };

    [Fact]
    public void It_is_heard_over_much_of_the_level_and_stronger_the_nearer_one_is()
    {
        var said = new string[6];
        var got = new (double Share, double Near, double Mid, int Locked)[6];
        Parallel.For(0, 6, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            var x = new Expedition(Job(i));
            Site s = x.At(x.Setup.TargetFloor);
            Vec3 at = s.Mission.Goal!.Value;
            var link = new LeftBelow.Sim.Radio.RadioLink(x.Setup.RadioOf(UnitKind.Rover), s.Level.Terrain, new Rng(1), s.Level.Base);
            bool[] walk = s.Level.Walk();
            var heard = new List<(double D, double Dbm)>();
            int all = 0, locked = 0;
            for (int k = 0; k < walk.Length; k += 3)
            {
                if (!walk[k]) continue;
                var p = new Vec3(s.Level.Terrain.Origin + (k % s.Level.OpenN + 0.5) * s.Level.OpenCell, s.Level.Terrain.Origin + (k / s.Level.OpenN + 0.5) * s.Level.OpenCell, 0.16);
                all++;
                double level = s.World.BeaconAt(link, p);
                double d = MathUtil.Hypot(p.X - at.X, p.Y - at.Y);
                if (level > World.BeaconFloor) heard.Add((d, level));
                if (level > Mission.LockLevel) { locked++; Assert.True(d < 7, $"locked {d:F1} m away"); }
            }
            double share = heard.Count / (double)all;
            double near = heard.Where(h => h.D < 4).Average(h => h.Dbm), mid = heard.Where(h => h.D is > 6 and < 12).Select(h => h.Dbm).DefaultIfEmpty(-110).Average();
            said[i] = $"> place {i}: heard on {100 * share:F0} % of the level, within 4 m {near:F0} dBm, 6 to 12 m {mid:F0} dBm, locks on {100.0 * locked / all:F1} %";
            got[i] = (share, near, mid, locked);
        });
        foreach (string s in said) o.WriteLine(s);
        // from the door of a large level it may be silent: then one goes in and listens
        Assert.All(got, g => { Assert.InRange(g.Share, 0.4, 1); Assert.True(g.Near > g.Mid + 12); Assert.True(g.Locked > 0); });
        Assert.True(got.Average(g => g.Share) > 0.55);
    }

    [Fact]
    public void The_base_station_hears_how_strong_it_is_and_the_source_is_identified_from_close_by()
    {
        var x = new Expedition(Job(0));
        TeamUnit u = x.Team[0];
        Site s = u.Site;
        var station = new BaseStation(new BaseStationParams(), new MapBounds(s.Level.Terrain.Origin, s.Level.Terrain.Size));
        u.Link.Delivered = station.Receive;
        u.Link.Ideal = true; // (its own way home is not what this is about)
        MissionEvidence Seen(Site _) => new(70, (_, _) => 0) { Signal = station.Instruments.Strongest };
        s.World.Run(2);
        double? far = station.Instruments.Beacon;
        x.Check(Seen);
        Assert.False(x.GoalMet);
        Assert.Contains("No signal", x.Trace(u));
        Vec2 at = s.Level.NearestWalked(new Vec2(s.Mission.Goal!.Value.X + 0.6, s.Mission.Goal!.Value.Y));
        ((WalkerRobot)u.Robot).Drive.Reset(at, 0);
        s.World.Run(4);
        x.Check(Seen);
        o.WriteLine($"> at the entry {far?.ToString("F0") ?? "nothing"}, beside it {station.Instruments.Beacon:F0} dBm, {station.Instruments.Marks.Count(m => m.Kind == MarkKind.Beacon)} marks; {s.Mission.Source}");
        Assert.True(station.Instruments.Beacon > (far ?? -110) + 15);
        Assert.Contains(x.Marks(s), m => m.Name == "SOURCE");
        Assert.True(x.AtSource(u));
        Assert.StartsWith("Source identified", x.Trace(u));
        Assert.False(x.AtSource(u));
        x.Check(Seen);
        Assert.True(x.GoalMet);
        Assert.DoesNotContain(x.Marks(s), m => m.Name == "SOURCE");
        // and it is still known after a save
        Expedition y = Expedition.Resume(RunState.Parse(x.Save().Write())!, UnitKind.All, out _)!;
        Assert.True(y.At(0).Mission.Traced);
        Assert.Equal(s.Mission.Source, y.At(0).Mission.Source);
        Assert.Equal(s.Mission.Goal, y.At(0).Mission.Goal);
    }

    [Fact]
    public void What_the_client_wants_measured_is_there_and_can_be_measured()
    {
        foreach (int place in new[] { 0, 1, 4 })
            foreach (HazardKind kind in new[] { HazardKind.Radiation, HazardKind.Gas, HazardKind.Magnetic })
            {
                var x = new Expedition(Job(place, 9, kind) with { Pack = Pack.Of("geiger", "environment", "magnetometer") });
                TeamUnit u = x.Team[0];
                Site s = x.At(x.Setup.TargetFloor);
                Hazard h = s.World.Hazards!.Hazards.First(q => q.Kind == kind);
                Vec2 near = s.Level.NearestWalked(new Vec2(h.At.X, h.At.Y));
                Assert.True(MathUtil.Hypot(near.X - h.At.X, near.Y - h.At.Y) < h.Radius, $"{place} {kind}");
                if (s.Floor != 0) continue; // (one drive about is enough)
                var station = new BaseStation(new BaseStationParams(), new MapBounds(s.Level.Terrain.Origin, s.Level.Terrain.Size));
                u.Link.Delivered = station.Receive;
                u.Link.Ideal = true;
                int Places(HazardKind q) => station.Instruments.CountOf(q switch { HazardKind.Radiation => MarkKind.Dose, HazardKind.Gas => MarkKind.Gas, _ => MarkKind.Magnetic });
                bool Done()
                {
                    s.Mission.Update(s.World.Time, u.Robot, s.World.Things, new MissionEvidence(0, (_, _) => 0) { Readings = Places });
                    return s.Mission.Objectives.First(q => q.Text.StartsWith("Log")).Done;
                }
                s.World.Run(3);
                Assert.False(Done());
                for (int k = 0; k < 8 && !Done(); k++)
                {
                    Vec2 p = s.Level.NearestWalked(new Vec2(h.At.X + 0.65 * Math.Cos(k * 0.8), h.At.Y + 0.65 * Math.Sin(k * 0.8)));
                    ((WalkerRobot)u.Robot).Drive.Reset(p, 0);
                    ((WalkerRobot)u.Robot).Estimator.Reset(u.Robot.Position, u.Robot.Attitude, Vec3.Zero);
                    s.World.Run(4);
                }
                Assert.True(Done(), $"place {place} {kind}: {Places(kind)} readings");
            }
    }

    /// <summary>The drawings somewhere on the way have to be reachable, whatever the job is.</summary>
    [Fact]
    public void An_archive_can_be_walked_up_to()
    {
        var shut = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.ForEach(new[] { 1, 9, 77 }.SelectMany(seed => Enumerable.Range(Career.FirstPlaces, TechTree.Hidden.Count).Select(place => (seed, place))), new ParallelOptions { MaxDegreeOfParallelism = 4 }, q =>
        {
            JobKind kind = new[] { JobKind.Signal, JobKind.Power, JobKind.Survey }[q.place % 3];
            var x = new Expedition(Job(q.place, q.seed) with { Kind = kind, Archive = TechTree.ArchiveAt(q.seed, q.place)!.Id });
            Site s = x.At(x.Setup.TargetFloor);
            Aabb b = s.Mission.Archive!.Value;
            double best = 99, mx = (b.X0 + b.X1) / 2, my = (b.Y0 + b.Y1) / 2;
            bool[] walk = s.Level.Walk();
            for (int k = 0; k < walk.Length; k++)
                if (walk[k]) best = Math.Min(best, MathUtil.Hypot(s.Level.Terrain.Origin + (k % s.Level.OpenN + 0.5) * s.Level.OpenCell - mx, s.Level.Terrain.Origin + (k / s.Level.OpenN + 0.5) * s.Level.OpenCell - my));
            if (best > 0.9) shut.Add($"seed {q.seed} place {q.place} {kind}: {best:F1} m");
            Assert.Contains(x.Marks(s), m => m.Name == "ARCHIVE");
        });
        foreach (string l in shut) o.WriteLine("> " + l);
        Assert.Empty(shut);
    }

    [Fact]
    public void A_job_asks_only_for_what_the_depot_can_measure()
    {
        var bare = new Career { Seed = 9 };
        var probes = bare with { Techs = new[] { "hopper", "rover", "geiger", "environment" }, Units = new[] { new Owned("Rover") } };
        IEnumerable<Contract> Signals(Career c) => Enumerable.Range(0, 60).SelectMany(r => (c with { Runs = r }).Offers()).Where(q => q.Kind == JobKind.Signal);
        Assert.NotEmpty(Signals(bare));
        Assert.All(Signals(bare), q => { Assert.Empty(q.Where.Wanted); Assert.Null(q.Needs); Assert.True(q.Equipped(new[] { new Crew(UnitKind.Hopper, Pack.Empty) })); });
        Assert.All(Signals(probes), q => Assert.Equal(new[] { HazardKind.Gas, HazardKind.Radiation }, q.Where.Wanted));
        Contract one = Signals(probes).First();
        Assert.Equal("ENVIRONMENT and GEIGER COUNTER", one.Needs);
        Assert.False(one.Equipped(new[] { new Crew(UnitKind.Rover, Pack.Of("geiger")) }));
        Assert.True(one.Equipped(new[] { new Crew(UnitKind.Rover, Pack.Of("geiger")), new Crew(UnitKind.Hopper, Pack.Of("environment")) }));
        // a hopper could not carry both a Geiger counter and anything else, but one it could
        Assert.All(Signals(bare with { Techs = new[] { "hopper", "magnetometer" } }), q => Assert.Equal(new[] { HazardKind.Magnetic }, q.Where.Wanted));
    }
}
