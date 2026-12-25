using System;
using System.Collections.Generic;
using System.Diagnostics;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;
using LeftBelow.Tests.Localization;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Mapping;

/// <summary>What must not take longer and longer as a mission goes on.</summary>
public class LongRecordTests
{
    private readonly ITestOutputHelper _out;
    public LongRecordTests(ITestOutputHelper o) => _out = o;

    /// <summary>A quarter of an hour's record with a few loops: it took 7 s, and the game stood still meanwhile.</summary>
    [Fact]
    public void A_long_chain_with_loops_is_solved_at_once()
    {
        var rng = new Rng(3);
        var g = new PoseGraph();
        var p = new Pose4(Vec3.Zero, 0);
        const int n = 2400;
        g.AddNode(p);
        g.AddPrior(0, p, new PoseSigma(0.01, 0.01, 0.01));
        for (int i = 1; i < n; i++)
        {
            var d = new Pose4(new Vec3(0.1 + 0.01 * rng.NextGaussian(), 0.01 * rng.NextGaussian(), 0), 0.02 + 0.01 * rng.NextGaussian());
            p = Pose4.Compose(p, d);
            g.AddNode(p);
            g.AddRelative(i - 1, i, d, new PoseSigma(0.02, 0.01, 0.01));
        }
        for (int k = 1; k < 8; k++) g.AddRelative(k * 7, n - k * 11, new Pose4(new Vec3(0.1 * k, 0.2, 0), 0.1), new PoseSigma(0.02, 0.02, 0.01));
        var clock = Stopwatch.StartNew();
        g.Optimize();
        _out.WriteLine($"{clock.ElapsedMilliseconds} ms, cost {g.Cost():R}, end {g[n - 1].P.X:R}");
        // what the solver before this one found
        Assert.Equal(20315.39901005702, g.Cost(), 1e-4);
        Assert.Equal(1.7906472815467143, g[n - 1].P.X, 1e-7);
        Assert.True(clock.ElapsedMilliseconds < 2000);
    }

    /// <summary>A map gone back to and carried on is the map that was never left.</summary>
    [Fact]
    public void A_saved_map_goes_on_like_the_first()
    {
        var frames = new List<PlacedFrame>();
        TeamMapScenario.Run(3, 1, 12, (m, st) =>
        {
            foreach (var b in st) m.Join(b);
            m.Stations[0].Looked += (_, _) => { if (m.Stations[0].LastFrame is { } f) frames.Add(f); };
        });
        var bounds = new MapBounds(-15, 30);
        Mapper a = new(bounds, 0.05), whole = new(bounds, 0.05);
        int half = frames.Count / 2;
        for (int i = 0; i < half; i++) { a.Insert(frames[i].Packet, frames[i].Position, frames[i].Attitude); whole.Insert(frames[i].Packet, frames[i].Position, frames[i].Attitude); }
        Mapper save = a.Clone();
        int cells = save.Count;
        for (int i = half; i < frames.Count; i++) whole.Insert(frames[i].Packet, frames[i].Position, frames[i].Attitude);
        // the first goes somewhere else; the save knows nothing of it
        for (int i = half; i < frames.Count; i++) a.Insert(frames[i].Packet, frames[i].Position + new Vec3(0.4, 0, 0), frames[i].Attitude);
        Assert.Equal(cells, save.Count);
        Mapper b2 = save.Clone();
        for (int i = half; i < frames.Count; i++) b2.Insert(frames[i].Packet, frames[i].Position, frames[i].Attitude);
        Assert.True(whole.Count > cells && frames.Count > 50);
        Assert.Equal((whole.Count, whole.TriangleCount, whole.RawCount, whole.FloorZ), (b2.Count, b2.TriangleCount, b2.RawCount, b2.FloorZ));
        for (int s = 0; s < whole.Count; s++) Assert.Equal((whole.VoxelId(s), whole.LogOdds(s), whole.Position(s)), (b2.VoxelId(s), b2.LogOdds(s), b2.Position(s)));
    }

    /// <summary>A long map that moved is made anew on another thread and takes over some seconds later. The run must be the same
    /// every time all the same.</summary>
    [Fact]
    public void A_map_made_aside_gives_the_same_run_every_time()
    {
        (float[] Points, int Aside, int Plans, double Open, TeamMapResult Result) Go(int aside, int plan)
        {
            SiteMap map = null!;
            bool erased = false;
            TeamMapResult r = TeamMapScenario.Run(2, 2, 60, (m, st) => { map = m; (m.PlanAside, m.PlanRest) = (plan, double.PositiveInfinity); foreach (var b in st) m.Join(b); },
                kinds: new[] { LeftBelow.Sim.Play.UnitKind.Rover, LeftBelow.Sim.Play.UnitKind.Quadruped }, jolt: 0.7, aside: aside, relays: 12,
                during: (t, m) => { if (!erased && t > 40) { erased = true; m.Stations[0].Erase(1); } }); // (that makes the plan anew)
            int made = 0;
            foreach (BaseStation b in map.Stations) made += b.MadeAside;
            return (map.Points, made, map.PlansAside, map.Plan!.OpenArea, r);
        }
        var runs = new (float[] Points, int Aside, int Plans, double Open, TeamMapResult Result)[4];
        System.Threading.Tasks.Parallel.For(0, 4, i => runs[i] = Go(i < 3 ? 50 : int.MaxValue, i < 2 ? 50 : int.MaxValue));
        foreach (var (_, made, plans, open, r) in runs) _out.WriteLine($"> {made} times aside, the plan {plans} times ({open:F1} m² open): {r}");
        Assert.True(runs[0].Aside > 0, "none was made aside: nothing was tested");
        Assert.True(runs[0].Plans > 0, "no plan was made aside");
        Assert.Equal((0, 0), (runs[2].Plans, runs[3].Aside));
        Assert.Equal(runs[0].Points, runs[1].Points);
        Assert.Equal(runs[0].Open, runs[1].Open);
        Assert.Equal(runs[2].Open, runs[0].Open); // (and as if the plan were made at once)
        Assert.True(runs[0].Result.Far < runs[3].Result.Far + 0.05, "worse than made at once");
    }

    /// <summary>The cloud and the surfaces are made when somebody looks. Looking often or never, the map is the same.</summary>
    [Fact]
    public void Looking_at_the_map_changes_nothing()
    {
        (int Count, MapCorrection At, double Sum) Go(bool look)
        {
            BaseStation[] all = null!;
            TeamMapScenario.Run(3, 2, 20, (m, st) => { all = System.Linq.Enumerable.ToArray(st); foreach (var b in st) m.Join(b); },
                during: (_, _) => { if (look) foreach (BaseStation b in all) { _ = b.DisplayPoints; b.TakeChunkUpdates(out _, 5); } },
                kinds: new[] { LeftBelow.Sim.Play.UnitKind.Scout, LeftBelow.Sim.Play.UnitKind.Rover });
            Mapper map = all[1].Map;
            double sum = 0;
            for (int i = 0; i < map.Count; i++) sum += map.LogOdds(i) * map.Position(i).X;
            return (map.Count, all[1].Correction, sum);
        }
        var a = default((int, MapCorrection, double));
        var b = a;
        System.Threading.Tasks.Parallel.Invoke(() => a = Go(true), () => b = Go(false));
        Assert.Equal(a, b);
    }
}
