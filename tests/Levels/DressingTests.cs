using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Levels;

/// <summary>Furniture, rubble, pipework and litter: always the same for a seed, never the same twice, and never in the way.</summary>
public class DressingTests
{
    private readonly ITestOutputHelper _out;
    public DressingTests(ITestOutputHelper output) => _out = output;
    private static readonly BunkerOptions Full = new(Pits: 1, Hazards: 11) { Dressing = 1 };

    [Fact]
    public void A_lump_is_one_closed_solid_and_rays_and_points_agree_about_it()
    {
        var rng = new Rng(5);
        for (int k = 0; k < 60; k++)
        {
            var t = new Terrain(4, 0.05);
            var size = new Vec3(0.2 + 0.5 * rng.NextDouble(), 0.2, 0.15);
            var c = new Vec3(0, 0, 1);
            int id = t.AddChunk(c, Rubble.Lump(rng, size, Mat3.FromYawPitchRoll(6 * rng.NextDouble(), rng.NextDouble(), 0)), Materials.Concrete, "rubble");
            t.BuildGrid();
            Prim p = t.Prims[id];
            Assert.True(p.Corners.Length >= 6, $"{p.Corners.Length} corners");
            Assert.True(t.SolidAt(c));
            Assert.All(p.Corners, v => Assert.True(v.Length < size.Length, $"corner {v}"));
            for (int i = 0; i < 40; i++)
            {
                Vec3 d = new Vec3(rng.NextGaussian(), rng.NextGaussian(), rng.NextGaussian()).Normalized();
                RayHit? hit = t.RayAll(c - d * 0.95, d, 2, null);
                Assert.NotNull(hit);
                Vec3 at = c - d * 0.95 + d * hit.Value.T;
                Assert.False(t.SolidAt(at - d * 1e-3));
                Assert.True(t.SolidAt(at + d * 1e-3));
                Assert.True(Vec3.Dot(hit.Value.Normal, d) < 0);
            }
        }
    }

    [Fact]
    public void The_layout_stays_and_every_room_can_still_be_reached_by_a_unit()
    {
        double slowest = 0;
        for (int seed = 1; seed <= 24; seed++)
        {
            BunkerLevel plain = BunkerGenerator.Generate(seed, new BunkerOptions(Pits: 1, Debris: seed % 3 == 0 ? 2.2 : 1));
            var sw = Stopwatch.StartNew();
            BunkerLevel a = BunkerGenerator.Generate(seed, Full with { Debris = seed % 3 == 0 ? 2.2 : 1 });
            slowest = Math.Max(slowest, sw.Elapsed.TotalMilliseconds);
            Assert.Equal(plain.Rooms, a.Rooms);
            Assert.Equal(plain.Spawn, a.Spawn);
            Assert.Equal(a.Rooms.Count, a.Uses.Count);
            bool[] before = Reached(plain), after = Reached(a);
            for (int i = 0; i < before.Length; i++) Assert.True(!before[i] || after[i], $"seed {seed}: room {i} was cut off");
            Assert.False(a.Terrain.SolidAt(new Vec3(a.Spawn.X, a.Spawn.Y, 0.15)));
            // the creatures' floor plan still holds together
            Assert.True(Creature(a), $"seed {seed}: the creatures' way is cut");
        }
        BunkerLevel one = BunkerGenerator.Generate(3, Full);
        _out.WriteLine($"> {one.Terrain.Prims.Count} solids, slowest {slowest:F0} ms; " + string.Join(", ", one.Terrain.Prims.GroupBy(p => p.Kind).Select(g => $"{g.Key} {g.Count()}")));
        Assert.InRange(one.Terrain.Prims.Count, 400, 6000);
    }

    [Fact]
    public void The_same_seed_gives_the_same_wreck_and_traps_do_not_look_alike()
    {
        BunkerLevel a = BunkerGenerator.Generate(9, Full), b = BunkerGenerator.Generate(9, Full);
        Assert.Equal(a.Terrain.Prims.Select(p => (p.Kind, p.Center)), b.Terrain.Prims.Select(p => (p.Kind, p.Center)));
        Assert.Equal(a.Terrain.Heights, b.Terrain.Heights);
        // mines from many seeds: how many different builds
        var builds = new HashSet<string>();
        for (int seed = 1; seed <= 20; seed++)
        {
            BunkerLevel l = BunkerGenerator.Generate(seed, new BunkerOptions(Hazards: 20));
            builds.Add(string.Join("", l.Terrain.Prims.Where(p => p.Kind == "mine").Select(p => p.Type.ToString()[0])));
        }
        _out.WriteLine("> mines: " + string.Join(" ", builds));
        Assert.True(builds.Count >= 5);
    }

    /// <summary>Which rooms a round unit 0.38 m wide and 0.4 m tall can drive to from the start.</summary>
    internal static bool[] Reached(BunkerLevel l)
    {
        const double q = 0.125;
        int m = (int)(l.Terrain.Size / q);
        var solid = new bool[m * m];
        for (int j = 0; j < m; j++)
            for (int i = 0; i < m; i++)
            {
                double x = l.Terrain.Origin + (i + 0.5) * q, y = l.Terrain.Origin + (j + 0.5) * q;
                solid[j * m + i] = l.Terrain.Height(x, y) < -0.1;
                for (double z = 0.10; z < 0.41 && !solid[j * m + i]; z += 0.05) solid[j * m + i] = l.Terrain.SolidAt(new Vec3(x, y, z));
            }
        int Cell(Vec2 p) => (int)((p.Y - l.Terrain.Origin) / q) * m + (int)((p.X - l.Terrain.Origin) / q);
        bool Fits(int c)
        {
            int i = c % m, j = c / m;
            for (int b = -1; b <= 1; b++) for (int a = -1; a <= 1; a++) if (i + a < 0 || j + b < 0 || i + a >= m || j + b >= m || solid[(j + b) * m + i + a]) return false;
            return true;
        }
        var seen = new bool[m * m];
        var queue = new Queue<int>();
        int s = Cell(l.Spawn);
        seen[s] = true;
        queue.Enqueue(s);
        while (queue.Count > 0)
        {
            int c = queue.Dequeue();
            foreach (int k in new[] { c + 1, c - 1, c + m, c - m })
                if (k >= 0 && k < seen.Length && !seen[k] && Fits(k)) { seen[k] = true; queue.Enqueue(k); }
        }
        // any place well inside the room
        return l.Rooms.Select(r =>
        {
            for (double x = -0.35; x <= 0.36; x += 0.05) for (double y = -0.35; y <= 0.36; y += 0.05) if (seen[Cell(new Vec2(r.Center.X + x * r.Width, r.Center.Y + y * r.Depth))]) return true;
            return false;
        }).ToArray();
    }

    private static bool Creature(BunkerLevel l)
    {
        int n = l.OpenN;
        int Cell(Vec2 p) => (int)((p.Y - l.Terrain.Origin) / l.OpenCell) * n + (int)((p.X - l.Terrain.Origin) / l.OpenCell);
        var seen = new bool[n * n];
        var queue = new Queue<int>();
        seen[Cell(l.Spawn)] = true;
        queue.Enqueue(Cell(l.Spawn));
        while (queue.Count > 0)
        {
            int c = queue.Dequeue();
            foreach (int k in new[] { c + 1, c - 1, c + n, c - n })
                if (k >= 0 && k < seen.Length && !seen[k] && l.Open[k]) { seen[k] = true; queue.Enqueue(k); }
        }
        return l.Rooms.All(r => seen[Cell(r.Center)] || !l.Open[Cell(r.Center)]);
    }
}
