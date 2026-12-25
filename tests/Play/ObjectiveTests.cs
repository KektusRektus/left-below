using System;
using System.Collections.Generic;
using System.Linq;
using Saltopto.Sim;
using Saltopto.Sim.Hazards;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Missions;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Play;
using Saltopto.Sim.Robots.Walkers;
using Saltopto.Sim.Sensors;
using Xunit;
using Xunit.Abstractions;

namespace Saltopto.Tests.Play;

public class ObjectiveTests(ITestOutputHelper o)
{
    /// <summary>Whatever the job, the first time or the third: what it is about can be walked up to.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void What_the_job_is_about_can_be_walked_up_to(int seed)
    {
        var shut = new System.Collections.Concurrent.ConcurrentBag<string>();
        int seen = 0;
        // (every site is its own: a few at a time)
        var all = from p in Region.Of(seed).Take(5) from kind in new[] { JobKind.Power, JobKind.Cabinet, JobKind.BlackBox, JobKind.Recover, JobKind.Signal } from runs in new[] { 0, 2 } select (p, kind, runs);
        System.Threading.Tasks.Parallel.ForEach(all, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, q =>
                {
                    var (p, kind, runs) = q;
                    int target = p.Where.TargetFloor;
                    var was = new PlaceState(p.Id) { Runs = runs, Floors = runs == 0 ? Array.Empty<FloorState>() : new[] { new FloorState(target) } };
                    var site = new Site(p.Where with { Before = was, Job = 1 + runs, Kind = kind, Haunted = true }, target, true, "lidar");
                    var marks = site.Marks().Select(m => (m.Name, m.Center)).ToList();
                    if (kind == JobKind.Power) Assert.Equal(2, marks.Count(m => m.Name.StartsWith("BREAKER")));
                    if (kind == JobKind.Cabinet) Assert.Single(marks, m => m.Name == "CABINET");
                    if (site.Mission.Goal is { } goal) marks.Add((kind.ToString(), goal));
                    BunkerLevel l = site.Level;
                    bool[] walk = l.Walk();
                    foreach (var (name, at) in marks)
                    {
                        System.Threading.Interlocked.Increment(ref seen);
                        double best = 99;
                        for (int k = 0; k < walk.Length; k++)
                            if (walk[k]) best = Math.Min(best, MathUtil.Hypot(l.Terrain.Origin + (k % l.OpenN + 0.5) * l.OpenCell - at.X, l.Terrain.Origin + (k / l.OpenN + 0.5) * l.OpenCell - at.Y));
                        if (best > 0.6) shut.Add($"{p.Name} run {runs + 1} {kind}: {name} {best:F1} m from where one gets");
                    }
                });
        o.WriteLine($"{seen} things to get to");
        foreach (string s in shut) o.WriteLine(s);
        Assert.Empty(shut);
    }

    [Fact]
    public void A_breaker_has_a_box_round_it_until_it_is_closed()
    {
        var (run, u) = Go(JobKind.Power);
        Site site = run.At(0);
        Assert.Equal(new[] { "BREAKER 1", "BREAKER 2", "DOCUMENTS" }, run.Marks(site).Select(m => m.Name));
        Assert.False(site.Mains);
        foreach (int left in new[] { 1, 0 })
        {
            StandAt(site, u, site.Mission.Switches[1 - left].At);
            Assert.Contains("closing breaker", run.Throw(u)); // it has an arm
            Assert.False(site.Mission.Switches[1 - left].On);
            for (double end = site.World.Time + 12; site.World.Time < end && ((WalkerRobot)u.Robot).ArmJob is not null;) site.World.Step();
            Assert.True(site.Mission.Switches[1 - left].On, ((WalkerRobot)u.Robot).ArmReport);
            Assert.Equal(left, run.Marks(site).Count(m => m.Name.StartsWith("BREAKER")));
            Assert.Equal(left == 0, site.Mains);
        }
        StandAt(site, u, site.Papers!.Value);
        Assert.Contains("documents", run.ReadPapers(u));
        for (double end = site.World.Time + 12; site.World.Time < end && !site.PapersRead;) site.World.Step();
        Assert.True(site.PapersRead);
        Assert.DoesNotContain(run.Marks(site), m => m.Name == "DOCUMENTS");
    }

    [Fact]
    public void While_the_arm_works_its_own_camera_has_it_before_it()
    {
        var (run, u) = Go(JobKind.Power);
        Site site = run.At(0);
        var w = (WalkerRobot)u.Robot;
        // before a lever, a little way off, with nothing overhead it would be put on top of
        bool stands = false;
        foreach (Mission.Switch s in site.Mission.Switches)
            for (double off = 0.5; off < 0.75 && !stands; off += 0.05)
            {
                var front = new Vec2(s.Grip.X - s.At.X, s.Grip.Y - s.At.Y);
                front *= 1 / front.Length;
                w.Reset(new Vec2(s.At.X, s.At.Y) + front * off, Math.Atan2(-front.Y, -front.X));
                site.World.Run(0.5);
                stands = w.Position.Z < 0.2 && !w.Fallen && run.SwitchBy(u) == s;
            }
        Assert.True(stands);
        var eye = new UnitSight(site.World) { Owner = w, Detailed = true };
        int Arm()
        {
            // a coarse picture: how much of it is painted, as only units are
            Mat3 r = Mat3.FromQuat(w.Attitude);
            int n = 0;
            for (double a = -0.5; a <= 0.5; a += 0.02)
                for (double e = -0.4; e <= 0.4; e += 0.02)
                    if (eye.RayAll(w.Position + r * w.Params.Tof.Position, r * new Vec3(1, Math.Tan(a), Math.Tan(e)).Normalized(), 3, null) is { Paint: not 0 }) n++;
            return n;
        }
        Assert.Equal(0, Arm());
        run.Throw(u);
        site.World.Run(1.5);
        Assert.NotNull(w.ArmJob);
        int out_ = Arm();
        o.WriteLine($"arm on {out_} of {51 * 41} rays");
        Assert.InRange(out_, 20, 900);
        run.Throw(u); // (still at it)
        while (w.ArmJob is not null) site.World.Step();
        Assert.Equal(0, Arm());
    }

    [Fact]
    public void Water_with_a_cable_in_it_is_only_live_once_the_breakers_are_closed()
    {
        for (int seed = 1; seed < 60; seed++)
        {
            PlaySetup s = PlaySetup.Default(seed) with { Unit = UnitKind.Rover, Hazards = HazardLevel.Cursed, Kind = JobKind.Power, Fauna = Fauna.Stalkers, Difficulty = Difficulty.Calm, Return = true };
            var run = new Expedition(s);
            Site site = run.At(0);
            if (site.Level.Hazards.FirstOrDefault(h => h.Kind == HazardKind.LiveWater) is not { } wet) continue;
            StandAt(site, run.Team[0], wet.At, 0);
            double Lost()
            {
                double before = run.Team[0].Robot.Integrity;
                for (double end = site.World.Time + 2; site.World.Time < end;) site.World.Step();
                return before - run.Team[0].Robot.Integrity;
            }
            Assert.Equal(0, Lost());
            foreach (Mission.Switch w in site.Mission.Switches)
            {
                StandAt(site, run.Team[0], w.At);
                run.Throw(run.Team[0]);
            }
            Assert.True(site.Mains);
            StandAt(site, run.Team[0], wet.At, 0);
            Assert.True(Lost() > 0.02, $"bunker {seed}");
            Assert.True(site.World.Keep(0).Mains); // and it is the next time
            return;
        }
        Assert.Fail("no bunker with live water");
    }

    private static (Expedition Run, TeamUnit Unit) Go(JobKind kind)
    {
        PlaySetup s = PlaySetup.Default(4) with { Unit = UnitKind.Rover, Pack = Pack.Of("arm"), Kind = kind, Fauna = Fauna.Stalkers, Difficulty = Difficulty.Calm, Hazards = HazardLevel.None, Return = true, Before = new PlaceState(0) };
        var run = new Expedition(s);
        return (run, run.Team[0]);
    }

    /// <summary>Puts the unit down on the open side of something, with its nose to it.</summary>
    private static void StandAt(Site site, TeamUnit u, Vec3 at, double off = 0.45)
    {
        double best = double.MaxValue;
        Vec2 spot = default;
        double yaw = 0;
        bool[] walk = site.Level.Walk();
        for (int k = 0; k < 16; k++)
        {
            double a = k * Math.Tau / 16;
            var p = new Vec2(at.X + off * Math.Cos(a), at.Y + off * Math.Sin(a));
            double d = 0;
            for (double z = 0.05; z < 0.4; z += 0.1)
                for (double r = 0; r < 0.25; r += 0.08)
                    for (int q = 0; q < 8; q++) if (site.Level.Terrain.SolidAt(new Vec3(p.X + r * Math.Cos(q), p.Y + r * Math.Sin(q), z))) d++;
            for (double x = -0.15; x < 0.2; x += 0.15) for (double y = -0.15; y < 0.2; y += 0.15) if (site.Level.Terrain.TopAt(p.X + x, p.Y + y) > 0.06) d += 5; // (it would be put on top)
            if (d < best) (best, spot, yaw) = (d, p, a + Math.PI);
        }
        ((WalkerRobot)u.Robot).Reset(spot, yaw);
        for (double end = site.World.Time + 0.5; site.World.Time < end;) site.World.Step();
    }
}
