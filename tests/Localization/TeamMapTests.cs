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

/// <summary>The master map: other units' maps are fitted to it, however far off they are.</summary>
public class TeamMapTests
{
    private readonly ITestOutputHelper _out;
    public TeamMapTests(ITestOutputHelper output) => _out = output;

    private static void Join(SiteMap m, IReadOnlyList<BaseStation> all) { foreach (BaseStation b in all) m.Join(b); }

    /// <summary>Points on the walls of a box, open at the ends it is told to leave out.</summary>
    private static List<Vec3> Walls(double x, double y, bool ends)
    {
        var l = new List<Vec3>();
        for (double z = 0.25; z < 1.6; z += 0.1)
        {
            for (double a = -x; a <= x; a += 0.07) { l.Add(new Vec3(a, -y, z)); l.Add(new Vec3(a, y, z)); }
            if (ends) for (double a = -y; a <= y; a += 0.07) { l.Add(new Vec3(-x, a, z)); if (a < 0.2) l.Add(new Vec3(x, a, z)); }
        }
        return l;
    }

    private static FitResult Fit(List<Vec3> map, List<Vec3> piece, double reach, double turn)
    {
        var fit = new MapFit(new MapBounds(-8, 16));
        foreach (Vec3 p in map) { fit.SeeFree(new() { (new Vec3(0, 0, 0.3), p) }); fit.AddEnd(p); }
        return fit.Find(piece, reach, turn);
    }

    [Theory]
    [InlineData(45, 0.7, -0.6)]
    [InlineData(-30, -0.9, 0.4)]
    public void A_piece_far_off_is_found(double degrees, double dx, double dy)
    {
        List<Vec3> room = Walls(2.25, 1.35, true);
        // the room from the right half only, by a unit that is wrong about where it is
        var wrong = new MapMove(new Vec3(dx, dy, 0), degrees * MathUtil.Deg);
        List<Vec3> piece = room.Where((p, i) => p.X > -0.5 && i % 3 == 0).ToList();
        FitResult r = Fit(room, piece.ConvertAll(wrong.Apply), 1.2, 60 * MathUtil.Deg);
        double off = piece.Max(p => (r.Move.Apply(wrong.Apply(p)) - p).Length);
        _out.WriteLine($"> {r}, off by {off * 100:F1} cm");
        Assert.True(off < 0.08);
        Assert.True(r.After > r.Before + 0.3 && r.Near > 0.95);
        Assert.True(r.Rival < 0.85 * r.After);
    }

    [Fact]
    public void In_a_plain_corridor_no_place_is_the_right_one()
    {
        List<Vec3> hall = Walls(5, 0.85, false);
        FitResult r = Fit(hall, hall.Where((p, i) => Math.Abs(p.X) < 1 && i % 2 == 0).ToList().ConvertAll(new MapMove(new Vec3(0.3, 0.3, 0), 0.3).Apply), 1.2, 60 * MathUtil.Deg);
        _out.WriteLine($"> {r}");
        Assert.True(r.Rival > 0.85 * r.After);
    }

    /// <summary>Patrik's case: one unit ahead, a second one after it whose heading went wrong by 45 degrees. It used to draw a
    /// second copy of the bunker (up to 4 m off); now it finds its place on the first one's map.</summary>
    [Theory]
    [InlineData(11, "Heavy", "Rover")]
    [InlineData(23, "Tracks", "Hexapod")]
    public void A_unit_that_lost_its_heading_is_put_back_on_the_master_map(int seed, string first, string second)
    {
        UnitKind Kind(string n) => UnitKind.All.First(k => k.Name == n);
        TeamMapResult r = TeamMapScenario.Run(seed, 2, 60, Join, kinds: new[] { Kind(first), Kind(second) }, follow: true, jolt: 45 * MathUtil.Deg);
        _out.WriteLine($"> {r}");
        Assert.True(r.Units[1] < 0.20);
        Assert.True(r.P90 < 0.12);
        Assert.True(r.Far < 0.10);
    }

    [Fact]
    public void Nobody_moves_the_master_and_another_unit_can_become_it()
    {
        var bounds = new MapBounds(-8, 16);
        BaseStation a = new(new BaseStationParams(), bounds), b = new(new BaseStationParams(), bounds), c = new(new BaseStationParams(), bounds);
        var map = new SiteMap();
        Join(map, new[] { a, b, c });
        int[] Bound() => new[] { a, b, c }.Select(s => s.Matcher.Mates.Count).ToArray();
        Assert.Same(a, map.Master);
        Assert.Equal(new[] { 0, 1, 2 }, Bound());
        map.Lead(c);
        Assert.Same(c, map.Master);
        Assert.Equal(new[] { 1, 2, 0 }, Bound());
    }

    [Fact]
    public void A_great_jump_does_not_go_into_the_gyro_bias()
    {
        var r = new LeftBelow.Sim.World(new LeftBelow.Sim.Levels.Terrain(8, 0.05)).AddWalker(UnitKind.Rover.Design!, new Rng(1), new Vec2(0, 0), 0);
        WalkerEstimator e = r.Estimator;
        for (int i = 0; i < 2000; i++) r.Step(i * 1e-3);
        Vec3 bias = e.GyroBias;
        double yaw = e.Attitude.Yaw;
        var m = new MapCorrection(new Vec3(0.5, -0.2, 0), 45 * MathUtil.Deg);
        MapCorrection held = e.FuseCorrection(MapCorrection.Zero, m, 0.03, 0.02);
        Assert.Equal(m, held);
        Assert.InRange(Pose4.Wrap(e.Attitude.Yaw - yaw), 44.9 * MathUtil.Deg, 45.1 * MathUtil.Deg);
        Assert.True((e.GyroBias - bias).Length < 1e-12);
    }
}
