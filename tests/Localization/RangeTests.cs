using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Localization;

/// <summary>Distances to relays, measured by radio in a clear line: three of them are a place.</summary>
public class RangeTests(ITestOutputHelper o)
{
    private static double Flat(Vec3 a, Vec3 b) => MathUtil.Hypot(a.X - b.X, a.Y - b.Y);

    [Fact]
    public void Three_distances_put_a_pose_right_and_one_round_a_corner_does_not_spoil_it()
    {
        Vec3 there = new(2, 1, 0.1), antenna = new(0, 0, 0.08);
        var marks = new[] { new Vec3(10, 0, 0), new Vec3(-3, 9, 0), new Vec3(-4, -7, 0.4), new Vec3(3, 12, 0) };
        var g = new PoseGraph();
        g.AddNode(new Pose4(new Vec3(3.2, 0.1, 0.1), 0.2));
        g.AddPrior(0, g[0], new PoseSigma(3, 0.05, 0.2));
        for (int i = 0; i < 4; i++) g.AddRange(0, marks[i], antenna, (there + antenna - marks[i]).Length + (i == 3 ? 1.5 : 0), 0.05);
        g.Optimize(20);
        Assert.True(Flat(g[0].P, there) < 0.05, $"{Flat(g[0].P, there) * 100:F0} cm off");
    }

    /// <summary>Far relays are measured by distance only, right within the stated error, and not through walls.</summary>
    [Fact]
    public void A_unit_measures_the_distance_to_relays_far_away_in_a_clear_line()
    {
        int far = 0, tried = 0;
        double longest = 0;
        for (int seed = 1; seed <= 30 && tried < 2; seed++)
        {
            var x = new Expedition(PlaySetup.Default(seed) with { Hazards = HazardLevel.None, Pits = PitLevel.None, Unit = UnitKind.Rover });
            TeamUnit u = x.Team[0];
            var got = new List<MarkPacket>();
            u.Link.Delivered = (p, _) => { if (p is MarkPacket m) got.Add(m); };
            LeftBelow.Sim.World w = u.Site.World;
            w.Run(0.2);
            Vec3 eye = u.Robot.Position + new Vec3(0, 0, 0.08);
            // the farthest one can see from there, and what lies behind that wall
            var (d, way) = Enumerable.Range(0, 72).Select(k => new Vec3(Math.Cos(k * Math.PI / 36), Math.Sin(k * Math.PI / 36), 0))
                .Select(v => (T: w.Terrain.RayAll(eye, v, 25, null)?.T ?? 25, v)).MaxBy(r => r.T);
            longest = Math.Max(longest, d);
            if (d < 7) continue;
            tried++;
            Assert.True(u.Link.DropRelay(eye + way * (d - 0.3)));
            Assert.True(u.Link.DropRelay(eye + way * (d + 1.5)));
            w.Run(LeftBelow.Sim.World.MarkSettle + 5);
            int open = u.Link.MarkId(0), behind = u.Link.MarkId(1);
            Assert.DoesNotContain(got, m => m.Ranges.Any(r => r.Id == behind) || m.Sights.Any(s => s.Id == behind));
            foreach (MarkRange r in got.SelectMany(m => m.Ranges))
            {
                far++;
                Assert.Equal(open, r.Id);
                Assert.True(r.Distance > LeftBelow.Sim.World.MarkRange - 0.3);
                Assert.True(Math.Abs(r.Distance - (u.Robot.Position + new Vec3(0, 0, 0.08) - u.Link.Relays[0]).Length) < 5 * r.Sigma + 0.02);
            }
        }
        Assert.True(far > 8, $"nowhere was there far enough to see, at most {longest:F1} m");
    }

    /// <summary>The unit's own reckoning jumps by two metres: with three far relays it finds back, with two of them it does not know.</summary>
    [Theory]
    [InlineData(3, true)]
    [InlineData(2, false)]
    public void Three_far_relays_put_a_unit_that_lost_its_place_back(int relays, bool back)
    {
        var x = new Expedition(PlaySetup.Default(3) with { Difficulty = Difficulty.Empty, Unrest = false, Hazards = HazardLevel.None, Pits = PitLevel.None, Unit = UnitKind.Rover, Pack = Pack.Of("-lidar") });
        TeamUnit u = x.Team[0];
        var r = (WalkerRobot)u.Robot;
        BaseStation b = TeamMapScenario.Station(u, 1200);
        b.Tune(new MapTuning { Shift = false });
        LeftBelow.Sim.World w = u.Site.World;
        u.Link.Ideal = true;
        u.Link.Delivered = b.Receive;
        u.Link.CorrectionSource = () => b.Correction;
        Vec3 up = new(0, 0, 0.08);
        var at = new[] { new Vec3(9, 1, 0), new Vec3(-6, 8, 0), new Vec3(-3, -9, 0) }.Select(v => v + r.Position).Take(relays).ToArray();
        var rng = new Rng(5);
        double off = 0;
        for (int i = 0; i < 60; i++)
        {
            r.Input.TurnRate = 0.4;
            if (i == 20) r.Estimator.Reset(r.Position + new Vec3(1.6, -1.2, 0), r.Attitude, r.Estimator.GyroBias);
            w.Run(0.5);
            Vec3 antenna = r.Position + Mat3.FromQuat(r.Attitude) * up;
            b.Receive(new MarkPacket
            {
                Time = w.Time, EstimatedPosition = r.Estimator.Position, EstimatedAttitude = r.Estimator.Attitude, AppliedCorrection = r.AppliedCorrection, Sights = Array.Empty<MarkSight>(), Antenna = up,
                Ranges = at.Select((a, k) => new MarkRange(k, a, (antenna - a).Length + 0.04 * rng.NextGaussian(), 0.05)).ToArray(),
            }, w.Time);
            off = Flat(r.Estimator.Position, r.Position);
        }
        o.WriteLine($"> {relays} relays: {off * 100:F0} cm off, {b.Fixes} fixes from {b.RangesSeen} distances");
        Assert.Equal(back, off < 0.2);
        Assert.Equal(back, b.Fixes > 0);
    }
}
