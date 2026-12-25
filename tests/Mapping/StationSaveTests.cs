using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Protocol;
using LeftBelow.Tests.Localization;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Mapping;

/// <summary>A base station's record in a save: the map is there again, and the unit goes on where it was.</summary>
public class StationSaveTests
{
    private readonly ITestOutputHelper _out;
    public StationSaveTests(ITestOutputHelper output) => _out = output;

    private const double Seconds = 50;

    /// <summary>What two units sent, and the stations it went to.</summary>
    private sealed record Tape(List<(int Unit, Packet Packet, double Time)> Heard, BaseStation[] Stations);
    private static readonly Lazy<Tape> Run = new(() =>
    {
        var heard = new List<(int, Packet, double)>();
        BaseStation[] stations = Array.Empty<BaseStation>();
        TeamMapScenario.Run(3, 2, Seconds, (m, all) => { stations = all.ToArray(); foreach (BaseStation b in all) m.Join(b); }, relays: 12,
            kinds: new[] { UnitKind.Rover, UnitKind.Quadruped }, heard: (i, p, t) => heard.Add((i, p, t)));
        return new Tape(heard, stations);
    });

    private static BaseStation Like(BaseStation b) => new(b.Params, b.Bounds) { Reach = b.Reach, Stands = b.Stands, Rolls = b.Rolls };

    private static (SiteMap Map, BaseStation[] Stations) Pair()
    {
        BaseStation[] two = Run.Value.Stations.Select(Like).ToArray();
        var map = new SiteMap();
        foreach (BaseStation b in two) map.Join(b);
        return (map, two);
    }

    private static void Hear(BaseStation[] to, double from, double until)
    {
        foreach (var (i, p, t) in Run.Value.Heard) if (t >= from && t < until) to[i].Receive(p, t);
    }

    private static (SiteMap Map, BaseStation[] Stations) Again(BaseStation[] was)
    {
        var (map, two) = Pair();
        for (int i = 0; i < two.Length; i++) Assert.True(two[i].Load(was[i].Save()));
        map.Resume();
        return (map, two);
    }

    [Fact]
    public void The_record_comes_back_as_it_was()
    {
        var (map, was) = Pair();
        Hear(was, 0, Seconds);
        var (mapNow, now) = Again(was);
        for (int i = 0; i < was.Length; i++)
        {
            byte[] first = was[i].Save();
            _out.WriteLine($"unit {i}: {first.Length / 1024} kB, {was[i].Matcher.Log.Count} frames, {was[i].LidarPacketsReceived} lidar packets, {was[i].Map.Count} cells, now {now[i].Map.Count}");
            Assert.Equal(first, now[i].Save());
            Assert.Equal(was[i].Matcher.Log.Count, now[i].Matcher.Log.Count);
            Assert.Equal(was[i].Correction, now[i].Correction);
            Assert.Equal(was[i].Marks, now[i].Marks);
            Assert.InRange(now[i].Map.Count, 0.97 * was[i].Map.Count, 1.03 * was[i].Map.Count);
        }
        Assert.True(was[0].LidarPacketsReceived > 0 && was.Any(b => b.Marks.Count > 0), "the run has no lidar or no relays");
        Assert.True(Both(map, mapNow) > 0.97, $"only {Both(map, mapNow):P0} of the points");
        Assert.True(Both(mapNow, map) > 0.97, $"only {Both(mapNow, map):P0} of the points, the other way");
        Assert.InRange(mapNow.FloorArea(), 0.97 * map.FloorArea(), 1.03 * map.FloorArea());
        Assert.NotNull(mapNow.Plan);
    }

    /// <summary>The part of one cloud that lies on the other.</summary>
    private static double Both(SiteMap a, SiteMap b)
    {
        a.Refresh(); b.Refresh();
        var there = new HashSet<(int, int, int)>();
        (int X, int Y, int Z) Cell(SiteMap m, int i) => ((int)Math.Floor(m.Points[3 * i] / 0.1), (int)Math.Floor(m.Points[3 * i + 1] / 0.1), (int)Math.Floor(m.Points[3 * i + 2] / 0.1));
        for (int i = 0; i < b.Count; i++)
        {
            var c = Cell(b, i);
            for (int k = 0; k < 27; k++) there.Add((c.X + k % 3 - 1, c.Y + k / 3 % 3 - 1, c.Z + k / 9 - 1));
        }
        int on = 0;
        for (int i = 0; i < a.Count; i++) if (there.Contains(Cell(a, i))) on++;
        return on / (double)Math.Max(1, a.Count);
    }

    [Fact]
    public void A_unit_goes_on_with_the_map_it_had()
    {
        var (_, was) = Pair();
        Hear(was, 0, Seconds / 2);
        var (_, now) = Again(was);
        int[] had = now.Select(b => b.Matcher.Log.Count).ToArray();
        Hear(was, Seconds / 2, Seconds);
        Hear(now, Seconds / 2, Seconds);
        for (int i = 0; i < was.Length; i++)
        {
            PlacedFrame a = was[i].LastFrame!.Value, b = now[i].LastFrame!.Value;
            double off = (a.Position - b.Position).Length, turned = Math.Abs(Pose4.Wrap(a.Attitude.Yaw - b.Attitude.Yaw)) / MathUtil.Deg;
            _out.WriteLine($"unit {i}: {off * 100:F1} cm and {turned:F2} deg apart, {had[i]} frames, then {now[i].Matcher.Log.Count} (without a save {was[i].Matcher.Log.Count})");
            Assert.True(now[i].Matcher.Log.Count > had[i] + 50, "nothing was added");
            Assert.InRange(off, 0, 0.08);
            Assert.InRange(turned, 0, 1.5);
        }
    }

    [Fact]
    public void A_broken_record_is_turned_down()
    {
        var (_, was) = Pair();
        Hear(was, 0, 10);
        byte[] whole = was[0].Save();
        BaseStation b = Like(was[0]);
        Assert.False(b.Load(whole[..(whole.Length / 2)]));
        Assert.Equal(0, b.Map.Count);
        Assert.False(b.Load(new byte[] { 1, 2, 3 }));
        Assert.False(b.Load(Array.Empty<byte>()));
        var rng = new Rng(5);
        for (int k = 0; k < 40; k++)
        {
            byte[] broken = (byte[])whole.Clone();
            broken[20 + (int)(rng.NextDouble() * (whole.Length - 20))] ^= 0x55;
            b.Load(broken); // (it may be read all the same, but it never throws)
        }
        Assert.True(b.Load(whole));
        Assert.Equal(was[0].Matcher.Log.Count, b.Matcher.Log.Count);
    }

    [Fact]
    public void An_empty_station_can_be_saved()
    {
        BaseStation b = Like(Run.Value.Stations[0]);
        Assert.True(b.Load(Like(b).Save()));
        Assert.Null(b.LastFrame);
        Assert.Equal(0, b.Map.Count);
    }
}
