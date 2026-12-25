using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using LeftBelow.Base;
using LeftBelow.Sim;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Creatures;

/// <summary>Data that should not be there: rare, once each, and by its rules.</summary>
public class HauntTests
{
    private readonly ITestOutputHelper _out;
    public HauntTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void A_call_sign_that_is_not_ours()
    {
        int strays = 0;
        var said = new List<string>();
        Parallel.For(1, 9, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            var x = new Expedition(PlaySetup.Default(seed) with { Unit = UnitKind.Rover, Hazards = HazardLevel.None, Pits = PitLevel.None });
            World w = x.Team[0].Site.World;
            var r = (WalkerRobot)x.Team[0].Robot;
            var got = new List<Packet>();
            r.Radio!.Delivered = (p, _) => { if (p is StrayPacket or CameraPacket) got.Add(p); };
            w.Run(60);
            Assert.Empty(got); // it has no camera, and all is quiet
            double off = 0;
            for (int i = 0; i < 100; i++)
            {
                w.Unrest!.Wake(70);
                w.Run(4);
                if (got.LastOrDefault() is StrayPacket s && w.Time - s.Time < 0.5) off = Math.Max(off, w.Things.Min(t => MathUtil.Hypot(t.Position.X - s.At.X, t.Position.Y - s.At.Y)));
            }
            var calls = got.OfType<StrayPacket>().ToList();
            var pics = got.OfType<CameraPacket>().ToList();
            lock (said)
            {
                if (calls.Count > 0) strays++;
                said.Add($"> seed {seed}: {calls.Count} calls{(calls.Count > 0 ? $" of U{calls[0].Number} from {calls[0].Time:F0} s, at most {off:F1} m from a creature" : "")}; {pics.Count} stills{(pics.Count > 0 ? $" at {pics[0].Time:F0} s, on it: {string.Join(", ", pics[0].Detections.Select(d => $"{d.What} {d.Confidence:F2}"))}" : "")}");
                Assert.True(calls.Count == 0 || (calls.All(c => c.Number == 2) && calls[^1].Time - calls[0].Time < World.StrayTime + 1));
                Assert.InRange(pics.Count, 0, 1);
                Assert.True(off < 1.5);
            }
        });
        foreach (string s in said.Order()) _out.WriteLine(s);
        Assert.InRange(strays, 2, 7);
    }

    /// <summary>Whoever stands about in clear view of one of them gets a picture of itself, mostly, and once.</summary>
    [Fact]
    public void A_still_nobody_took()
    {
        var said = new string[8];
        var taken = new int[8];
        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            var x = new Expedition(PlaySetup.Default(i + 1) with { Unit = UnitKind.Rover, Hazards = HazardLevel.None, Pits = PitLevel.None });
            World w = x.Team[0].Site.World;
            BunkerLevel l = x.Team[0].Site.Level;
            Vec3 at = x.Team[0].Robot.Position;
            // there is always one under the ceiling two metres further in (they wander off when it is not quiet)
            Vec2 there = l.Gate!.From(0, 3.8);
            var got = new List<CameraPacket>();
            ((WalkerRobot)x.Team[0].Robot).Radio!.Delivered = (p, _) => { if (p is CameraPacket c) got.Add(c); };
            w.Run(115);
            int put = 0;
            for (int k = 0; k < 130; k++)
            {
                w.Unrest!.Wake(70);
                if (!w.Things.Any(t => !t.Dead && (t.Position - at).Length is > 1.2 and < 6 && t.Sees(at))) { w.AddThing(l, new Rng(5 + k), there, new ThingParams { Breed = Breed.Rigger }); put++; }
                w.Run(2);
            }
            taken[i] = got.Count;
            said[i] = $"> seed {i + 1}: {got.Count} stills{(got.Count > 0 ? $" at {got[0].Time:F0} s, on it: {string.Join(", ", got[0].Detections.Select(d => d.What))}" : "")}; {put} put there";
        });
        foreach (string s in said) _out.WriteLine(s);
        Assert.All(taken, n => Assert.InRange(n, 0, 1));
        Assert.InRange(taken.Sum(), 4, 8);
    }

    [Fact]
    public void A_new_wall_shuts_nobody_in_or_out()
    {
        int built = 0, floors = 0;
        var bad = new List<string>();
        Parallel.ForEach(Region.Of(4).Take(9), new ParallelOptions { MaxDegreeOfParallelism = 4 }, p =>
        {
            for (int f = 0; f <= p.Where.TargetFloor; f++)
            {
                BunkerLevel l = BunkerGenerator.Generate(p.Where.SeedOf(f), p.Where.BunkerAt(f));
                var w = new World(l.Terrain);
                bool[] was = (bool[])l.Open.Clone();
                int before = Reached(l).Count(b => b);
                Vec3? at = w.WallUp(l, new Rng(p.Id * 10 + f), new[] { new Vec3(l.Spawn.X, l.Spawn.Y, 0) });
                int shut = Enumerable.Range(0, was.Length).Count(k => was[k] && !l.Open[k]);
                bool ok = at is null ? shut == 0 : shut is >= 3 and <= 8 && Reached(l).Count(b => b) == before - shut && l.Terrain.SolidAt(at.Value);
                lock (bad)
                {
                    floors++;
                    if (at is not null) built++;
                    if (!ok) bad.Add($"{p.Name} {f}");
                }
            }
        });
        _out.WriteLine($"> {built} walls on {floors} floors");
        Assert.Empty(bad);
        Assert.True(built > floors / 3);
    }

    private static bool[] Reached(BunkerLevel l)
    {
        int n = l.OpenN, s = (int)((l.Spawn.Y - l.Terrain.Origin) / l.OpenCell) * n + (int)((l.Spawn.X - l.Terrain.Origin) / l.OpenCell);
        var seen = new bool[n * n];
        var q = new Queue<int>(new[] { s });
        seen[s] = true;
        while (q.Count > 0) { int k = q.Dequeue(); foreach (int m in new[] { k - 1, k + 1, k - n, k + n }) if (m >= 0 && m < seen.Length && !seen[m] && l.Open[m]) { seen[m] = true; q.Enqueue(m); } }
        return seen;
    }
}
