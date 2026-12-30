using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Tests.Localization;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Localization;

/// <summary>The operator's say in how the map is put together (<see cref="MapTuning"/>): taken over in the middle of a run without
/// harm, and what hangs on it (sweeps as the gauge, distances to relays) is there again after a save.</summary>
public class TuneTests(ITestOutputHelper o)
{
    private static readonly MapTuning[] Ways =
    {
        new(), new() { Piece = 3, Pull = 0.9 }, new() { Weigh = false }, new() { Piece = 12, Pull = 0.3, Laser = false, Ranging = false, Shift = false },
    };

    /// <summary>A rover with a laser drives about and changes the way every ten seconds; nothing is lost and the map stays true.</summary>
    [Fact]
    public void Another_way_in_the_middle_of_a_run_does_no_harm()
    {
        BaseStation? station = null;
        int least = int.MaxValue;
        TeamMapResult r = TeamMapScenario.Run(4, 1, 48, (m, all) => { station = all[0]; station.Tune(Ways[0]); m.Join(station); }, relays: 12,
            during: (t, _) =>
            {
                if ((int)((t + 0.2) / 12) is var k && k == (int)(t / 12)) return;
                int had = station!.Map.Count;
                station.Tune(Ways[k % Ways.Length]);
                least = Math.Min(least, (int)(100.0 * station.Map.Count / had));
            }, kinds: new[] { UnitKind.Rover }, pack: Pack.Of("camera", "laser", "-lidar"));
        o.WriteLine($"> least {least} % of the map right after a change, {station!.Matcher.Log.Count} frames; {r}");
        Assert.InRange(least, 80, 200);
        Assert.True(station.Matcher.Log.Count > 400);
        Assert.True(r.Far < 0.08, $"{r.Far:P0} of the points off");
    }

    [Fact]
    public void What_does_not_change_costs_nothing()
    {
        var b = new BaseStation(new MapTuning().On(new BaseStationParams { ScanMatch = true, PoseGraph = true }), new MapBounds(0, 10));
        int was = b.MapGeneration;
        b.Tune(new MapTuning());
        b.Tune(new MapTuning { Piece = 3, Pull = 0.9 });
        Assert.Equal(was, b.MapGeneration);
        Assert.Equal((3, 0.9), (b.Params.Batch, b.Params.Gain));
        b.Tune(new MapTuning { Weigh = false });
        Assert.NotEqual(was, b.MapGeneration);
    }

    /// <summary>Sweeps tie the record, distances hold it: both are in the save, bit for bit.</summary>
    [Fact]
    public void Ties_and_distances_come_back_from_a_save()
    {
        CabinetTripTests.Trip r = CabinetTripTests.Go("Walker", 7, with: p => new MapTuning().On(p)); // (a low unit may have seen nothing but floor there, and floor ties nothing)
        BaseStation b = r.Station;
        o.WriteLine($"> {b.Tied} ties, {b.Fixes} fixes");
        Assert.True(b.Tied > 0 && b.Fixes > 0, $"{b.Tied} ties, {b.Fixes} fixes");
        var now = new BaseStation(b.Params, b.Bounds) { Reach = b.Reach, Stands = b.Stands, Rolls = b.Rolls };
        byte[] first = b.Save();
        Assert.True(now.Load(first));
        Assert.Equal(first, now.Save());
        Assert.Equal(b.Matcher.Graph!.Edges, now.Matcher.Graph!.Edges);
        Assert.InRange(now.Matcher.Graph.Cost(), 0.999 * b.Matcher.Graph.Cost(), 1.001 * b.Matcher.Graph.Cost());
    }
}
