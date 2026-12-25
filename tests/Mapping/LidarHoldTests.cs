using System;
using System.Collections.Generic;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Tests.Localization;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Mapping;

/// <summary>A unit's lidar scans are laid on the surfaces it knows and hold it in place.</summary>
public class LidarHoldTests
{
    private readonly ITestOutputHelper _out;
    public LidarHoldTests(ITestOutputHelper output) => _out = output;

    /// <summary>Points on the walls and the floor of a room 6 x <paramref name="length"/> m, 2 cm noise; without its ends it is a corridor.</summary>
    private static List<Vec3> Room(Rng rng, int n, double length, bool ends)
    {
        var pts = new List<Vec3>();
        while (pts.Count < n)
        {
            double u = rng.NextDouble(), v = 2.4 * rng.NextDouble(), e = 0.02 * rng.NextGaussian();
            int side = (int)(rng.NextDouble() * (ends ? 5 : 3));
            pts.Add(side switch
            {
                0 => new Vec3(3 + e, (u - 0.5) * length, v),
                1 => new Vec3(-3 + e, (u - 0.5) * length, v),
                2 => new Vec3(6 * (rng.NextDouble() - 0.5), (u - 0.5) * length, e),
                3 => new Vec3(6 * (u - 0.5), length / 2 + e, v),
                _ => new Vec3(6 * (u - 0.5), -length / 2 + e, v),
            });
        }
        return pts;
    }

    [Theory]
    [InlineData(0.15, -0.1, 3)]
    [InlineData(-0.2, 0.2, -4)]
    public void A_scan_a_little_off_is_put_back(double dx, double dy, double degrees)
    {
        var rng = new Rng(3);
        var map = new PlaneMap();
        foreach (Vec3 p in Room(rng, 12000, 6, true)) map.Add(p);
        var off = new MapMove(new Vec3(dx, dy, 0.03), degrees * MathUtil.Deg);
        var scan = Room(rng, 250, 6, true).ConvertAll(p => new SweepPoint(off.Apply(p), p.Length));
        SweepFit f = PlaneMap.Fit(new[] { map }, 0, scan);
        var at = new Vec3(1, 2, 1);
        double left = (f.Move.Apply(off.Apply(at)) - at).Length;
        _out.WriteLine($"> left {left * 100:F1} cm, {f}");
        Assert.Equal(0, f.Free);
        Assert.True(f.On > 0.8);
        Assert.True(left < 0.02);
    }

    [Fact]
    public void Along_a_plain_corridor_the_scan_says_nothing()
    {
        var rng = new Rng(4);
        var map = new PlaneMap();
        foreach (Vec3 p in Room(rng, 20000, 14, false)) map.Add(p);
        var off = new Vec3(0.15, 0.3, 0);
        var scan = Room(rng, 250, 10, false).ConvertAll(p => new SweepPoint(p + off, p.Length));
        SweepFit f = PlaneMap.Fit(new[] { map }, 0, scan);
        Assert.Equal(1, f.Free);
        Assert.InRange(f.Move.Apply(Vec3.Zero).X, -0.18, -0.12);
        Assert.InRange(f.Move.Apply(Vec3.Zero).Y, -0.05, 0.05);
    }

    /// <summary>Before the lidar held them, half the points of a long drive lay more than 10 cm off.</summary>
    [Theory]
    [InlineData(7, "Walker")]
    [InlineData(23, "Rover")]
    public void A_unit_alone_keeps_its_place(int seed, string kind)
    {
        UnitKind unit = Array.Find(UnitKind.All, u => u.Name == kind)!;
        double worst = 0;
        IReadOnlyList<BaseStation> all = null!;
        TeamMapResult r = TeamMapScenario.Run(seed, 1, 45, (m, s) => { all = s; m.Join(s[0]); }, kinds: new[] { unit }, fast: true, during: (_, m) => worst = Math.Max(worst, all[0].SweepsLost));
        _out.WriteLine($"> {r}; scans held {all[0].SweepsHeld}, lost {all[0].SweepsLost}");
        // (a scan takes half a second)
        Assert.True(0.5 * all[0].SweepsHeld > 30);
        Assert.True(0.5 * all[0].SweepsLost < 3);
        Assert.True(r.Lost < 0.15);
    }

    [Fact]
    public void Points_that_hang_alone_go_and_walls_get_thinner()
    {
        var rng = new Rng(5);
        var pts = Room(rng, 20000, 6, true).FindAll(p => p.X > 2.8);
        int wall = pts.Count;
        for (int i = 0; i < 40; i++) pts.Add(new Vec3(-2 + 4 * rng.NextDouble(), -2 + 4 * rng.NextDouble(), 0.5 + 1.5 * rng.NextDouble()));
        var filter = new CloudFilter(pts);
        foreach (int _ in filter.Run(100)) { }
        List<Vec3> left = filter.Points.FindAll(p => p.X > 2.8 && p.Y > -2.7 && p.Y < 2.7 && p.Z > 0.3);
        double before = Spread(pts.FindAll(p => p.X > 2.8 && p.Y > -2.7 && p.Y < 2.7 && p.Z > 0.3)), after = Spread(left);
        _out.WriteLine($"> dropped {filter.Dropped} of {pts.Count} ({wall} on the wall), wall {before * 100:F1} -> {after * 100:F1} cm");
        Assert.True(filter.Points.FindAll(p => p.X < 2.3).Count <= 2);
        Assert.True(filter.Points.Count > 0.97 * wall);
        Assert.True(after < 0.7 * before);

        static double Spread(List<Vec3> l)
        {
            double s = 0;
            foreach (Vec3 p in l) s += (p.X - 3) * (p.X - 3);
            return Math.Sqrt(s / l.Count);
        }
    }
}
