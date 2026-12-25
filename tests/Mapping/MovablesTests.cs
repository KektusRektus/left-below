using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Mapping;

/// <summary>The dead are on the picture and nowhere else: the map is what it would be without them.</summary>
public class MovablesTests
{
    private readonly ITestOutputHelper _out;
    public MovablesTests(ITestOutputHelper output) => _out = output;

    private static (World World, WalkerRobot Unit, BaseStation Station, SiteMap Map, List<TofPacket> Frames) Look(int seed, double dead, double seconds)
    {
        PlaySetup set = PlaySetup.Default(seed);
        BunkerLevel level = BunkerGenerator.Generate(set.SeedOf(0), set.BunkerAt(0) with { Dead = dead });
        var w = new World(level.Terrain);
        w.AddFixtures(level);
        WalkerRobot u = w.AddWalker(UnitKind.Rover.Design!, new Rng(3), level.Spawn, tofRng: new Rng(4), lidarRng: new Rng(5));
        var link = w.FitRadio(u, new LeftBelow.Sim.Radio.LinkParams(), new Rng(6), level.Base);
        link.Ideal = true;
        var station = new BaseStation(new BaseStationParams { DisplayEveryBatches = 1, StanceFloor = true, SpinScan = true, PoseGraph = true, DetectMotion = true, LidarMatch = true }, new MapBounds(level.Terrain.Origin, level.Terrain.Size));
        var map = new SiteMap();
        map.Join(station);
        var frames = new List<TofPacket>();
        link.Delivered = (p, t) => { if (p is TofPacket f) frames.Add(f); station.Receive(p, t); };
        u.Input.TurnRate = 0.6;
        w.Run(seconds);
        return (w, u, station, map, frames);
    }

    [Fact]
    public void The_map_is_what_it_would_be_without_them()
    {
        var with = Look(7, 1, 8);
        var without = Look(7, 0, 8);
        Assert.True(with.World.Remains.Count > 5);
        Assert.Empty(without.World.Remains);
        Assert.Equal(without.Frames.Count, with.Frames.Count);
        for (int i = 0; i < with.Frames.Count; i++)
        {
            Assert.Equal(without.Frames[i].Ranges, with.Frames[i].Ranges);
            Assert.Equal(without.Frames[i].Valid, with.Frames[i].Valid);
            Assert.Equal(without.Frames[i].Bytes, with.Frames[i].Bytes);
        }
        Assert.Equal(without.Station.Map.Count, with.Station.Map.Count);
        Assert.Equal(without.Station.LastFrame!.Value.Position, with.Station.LastFrame!.Value.Position);
        without.Map.Refresh(); with.Map.Refresh();
        Assert.Equal(without.Map.Points, with.Map.Points);
        Assert.Empty(without.Map.Movables());
        Assert.True(with.Map.Movables().Count > 300);
    }

    [Fact]
    public void On_the_picture_they_are_where_they_lie_and_leave_nothing_behind_when_they_are_moved()
    {
        var (w, u, _, map, _) = Look(7, 1, 8);
        double Off(Vec3 p)
        {
            // (from all round: along the axes alone a thin arm beside the point is missed)
            double best = 0.3;
            for (int i = 0; i < 27; i++)
            {
                if (i == 13) continue;
                Vec3 d = new Vec3(i % 3 - 1, i / 3 % 3 - 1, i / 9 - 1).Normalized();
                if (w.HitRemains(p - d * 0.3, d, 0.6) is { } hit) best = Math.Min(best, Math.Abs(hit.T - 0.3));
            }
            return best;
        }
        List<double> all = map.Movables().ConvertAll(Off);
        all.Sort();
        _out.WriteLine($"> {all.Count} points of the dead, median {all[all.Count / 2] * 100:F1} cm, 90 % within {all[all.Count * 9 / 10] * 100:F1} cm of them");
        Assert.True(all[all.Count / 2] < 0.03);
        Assert.True(all[all.Count * 9 / 10] < 0.10);

        // one of them is blown aside while the unit goes on looking
        int near = Enumerable.Range(0, w.Remains.Count).OrderBy(i => (w.Remains[i].Middle - u.Position).Length).First();
        Vec3 lay = w.Remains[near].Middle;
        for (int i = 0; i < 4; i++)
        {
            Vec3 at = w.Remains[near].Middle;
            w.Blast(new Vec3(at.X, at.Y, 0.1) + (at - u.Position) * (0.3 / (at - u.Position).Length), 2, harm: 0);
            w.Run(1);
        }
        w.Run(12);
        _out.WriteLine($"> it lay {(lay - u.Position).Length:F2} m away and was thrown {(w.Remains[near].Middle - lay).Length:F2} m");
        Assert.True((w.Remains[near].Middle - lay).Length > 0.1);
        all = map.Movables().ConvertAll(Off);
        all.Sort();
        _out.WriteLine($"> one thrown {(w.Remains[near].Middle - lay).Length:F2} m: {all.Count} points, 90 % within {all[all.Count * 9 / 10] * 100:F1} cm");
        Assert.True(all[all.Count * 9 / 10] < 0.10);
    }

    [Fact]
    public void A_thing_that_lies_elsewhere_loses_its_old_points()
    {
        var m = new Movables();
        Movables.Look start = new(1, Vec3.Zero, Quat.Identity, null);
        Movables.Look later = start with { Time = 2 };
        for (int i = 0; i < 20; i++) m.Add(Movable.Tag(4, 7), start, new Vec3(1, 0.1 * i, 0), new Vec3(1, 0.1 * i, 0));
        int before = m.Version;
        m.Add(Movable.Tag(5, 1), start, new Vec3(2, 0, 0), new Vec3(2, 0, 0));
        m.Add(Movable.Tag(4, 8), later, new Vec3(3, 0, 0), new Vec3(3, 0, 0));
        // (a late word of where it lay before)
        m.Add(Movable.Tag(4, 7), start, new Vec3(1, 5, 0), new Vec3(1, 5, 0));
        Assert.Equal(before + 2, m.Version);
        Assert.Equal(2, m.Count);
        m.Forget(1.5);
        Assert.Equal(1, m.Count);
        for (int i = 0; i < 31; i++) Assert.Equal(i, Movable.IndexOf(Movable.Tag(i, 5000)));
    }
}
