using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Sensors;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Levels;

/// <summary>What a bunker tells of how its garrison ended: colours, what is written on the walls, who lies where and in what.</summary>
public class FateTests
{
    private readonly ITestOutputHelper _out;
    public FateTests(ITestOutputHelper o) => _out = o;

    private static BunkerLevel Build(int seed, Fate fate, bool paint = true) =>
        BunkerGenerator.Generate(seed, (PlaySetup.Default(seed) with { Fort = true, Fate = fate }).BunkerAt(0) with { Paint = paint });

    [Fact]
    public void Each_fate_has_its_own_dead_and_leaves_the_ways_open()
    {
        var all = new List<(Fate Fate, BunkerLevel Level)>();
        Parallel.ForEach(from f in Enum.GetValues<Fate>() where f != Fate.None from s in new[] { 3, 8, 21, 40 } select (f, s), x => { BunkerLevel l = Build(x.s, x.f); lock (all) all.Add((x.f, l)); });
        foreach (var g in all.GroupBy(a => a.Fate).OrderBy(g => g.Key))
        {
            List<(Remains R, BunkerLevel L)> dead = g.SelectMany(a => a.Level.Remains.Select(r => (r, a.Level))).ToList();
            double Share(Func<Remains, BunkerLevel, bool> of) => dead.Count(d => of(d.R, d.L)) / (double)dead.Count;
            double masks = Share((r, _) => r.Look.Mask), bands = Share((r, _) => r.Look.Bandaged), gate = Share((r, l) => l.Gate is { } e && (e.From(0, 0) - new Vec2(r.Middle.X, r.Middle.Y)).Length < 2.2);
            double wall = Share((r, l) => NearWall(l, r.Middle)), floor = Share((r, _) => r.Points[Remains.Head].Z < 0.4);
            _out.WriteLine($"> {g.Key}: {dead.Count / 4.0:F0} dead, masks {masks:P0}, bandaged {bands:P0}, at the gate {gate:P0}, by a wall {wall:P0}, on the floor {floor:P0}");
            Assert.InRange(dead.Count / 4.0, 12, RemainsPlanner.Most);
            Assert.All(g, a => Assert.InRange(a.Level.Remains.Count, 6, RemainsPlanner.Most));
            switch (g.Key)
            {
                case Fate.Gas: Assert.True(masks > 0.85 && gate > 0.08); break;
                case Fate.Fever: Assert.True(masks == 0 && bands > 0.5 && gate == 0 && wall > 0.6); break;
                case Fate.Machines: Assert.True(masks == 0 && gate == 0 && floor < 0.1); break;
                case Fate.Count: Assert.True(masks == 0 && gate == 0 && floor < 0.15); break;
                case Fate.Fire: Assert.Equal(0, masks); break;
            }
            foreach (var (_, l) in g) Assert.True(Reached(l) > 0.97, $"{g.Key} {l.Seed}: ways are shut");
        }
    }

    private static bool NearWall(BunkerLevel l, Vec3 p)
    {
        for (int i = 0; i < 16; i++)
            for (double r = 0.1; r <= 0.75; r += 0.1)
            {
                int x = (int)Math.Floor((p.X + r * Math.Cos(i * Math.PI / 8) - l.Terrain.Origin) / l.OpenCell), y = (int)Math.Floor((p.Y + r * Math.Sin(i * Math.PI / 8) - l.Terrain.Origin) / l.OpenCell);
                if (x < 0 || y < 0 || x >= l.OpenN || y >= l.OpenN || !l.Terrain.Prims.Any(q => q.Kind == "wall" && q.Bounds.Z1 > 1 && p.X + r * Math.Cos(i * Math.PI / 8) is var a && p.Y + r * Math.Sin(i * Math.PI / 8) is var b && a > q.Bounds.X0 && a < q.Bounds.X1 && b > q.Bounds.Y0 && b < q.Bounds.Y1)) continue;
                return true;
            }
        return false;
    }

    /// <summary>How much of what can be walked is reached from the spawn.</summary>
    private static double Reached(BunkerLevel l)
    {
        bool[] walk = l.Walk();
        int n = l.OpenN, all = walk.Count(w => w), got = 0;
        var seen = new bool[walk.Length];
        var next = new Queue<int>();
        for (int k = 0; k < walk.Length; k++)
            if (walk[k] && (new Vec2(l.Terrain.Origin + (k % n + 0.5) * l.OpenCell, l.Terrain.Origin + (k / n + 0.5) * l.OpenCell) - l.Spawn).Length < 0.6) { seen[k] = true; next.Enqueue(k); }
        while (next.Count > 0)
        {
            int k = next.Dequeue();
            got++;
            foreach (int by in new[] { 1, -1, n, -n }) if (k + by >= 0 && k + by < walk.Length && walk[k + by] && !seen[k + by]) { seen[k + by] = true; next.Enqueue(k + by); }
        }
        return got / (double)all;
    }

    [Fact]
    public void Paint_changes_nothing_that_can_be_touched()
    {
        BunkerLevel with = Build(8, Fate.None), without = Build(8, Fate.None, paint: false);
        Assert.NotNull(with.Terrain.Decor);
        Assert.Null(without.Terrain.Decor);
        Assert.Equal(without.Terrain.Prims.Select(p => (p.Kind, p.Center, p.Material)), with.Terrain.Prims.Select(p => (p.Kind, p.Center, p.Material)));
        Assert.Equal(without.Remains.SelectMany(r => r.Points), with.Remains.SelectMany(r => r.Points));
        // and it is the same every time
        Assert.Equal(with.Terrain.Decor!.Decals.Select(d => (d.Says, d.At)), Build(8, Fate.None).Terrain.Decor!.Decals.Select(d => (d.Says, d.At)));
    }

    [Fact]
    public void A_camera_sees_dark_green_below_the_eyes_and_something_lighter_above()
    {
        BunkerLevel l = Build(3, Fate.Gas);
        Decor paint = l.Terrain.Decor!;
        Finish hall = paint.Finishes[0];
        Assert.InRange(hall.High, 1.3, 1.6);
        Assert.True(hall.Dado.Y > 1.3 * hall.Dado.X && hall.Dado.Y > 1.3 * hall.Dado.Z && hall.Upper.Y > 3 * hall.Dado.Y);
        // before a wall of a passage, at two heights
        bool[] walk = l.Walk();
        int seen = 0;
        for (int k = 0; k < walk.Length && seen < 6; k += 37)
        {
            var p = new Vec2(l.Terrain.Origin + (k % l.OpenN + 0.5) * l.OpenCell, l.Terrain.Origin + (k / l.OpenN + 0.5) * l.OpenCell);
            if (!walk[k] || paint.FinishOf(k) != 0) continue;
            foreach (double yaw in new[] { 0, Math.PI / 2, Math.PI, -Math.PI / 2 })
            {
                (double Mean, double Green) Look(double z)
                {
                    var from = new Vec3(p.X, p.Y, z);
                    if (l.Terrain.RayAll(from, new Vec3(Math.Cos(yaw), Math.Sin(yaw), 0), 1.2, null) is not { Material: Materials.Concrete, T: > 0.6 }) return default;
                    var cam = new CameraSensor(new CameraParams { Ambient = 1, Led = CameraLed.Off, HorizontalFov = 0.3 }, new TofParams { Position = Vec3.Zero, Depression = 0 }, l.Terrain, new Rng(4)) { Decor = paint };
                    CameraStill s = cam.Capture(0, new TofPose(from, Quat.FromAxisAngle(Vec3.UnitZ, yaw), Vec3.Zero, Vec3.Zero), false, 0);
                    double r = 0, g = 0, b = 0;
                    for (int i = 0; i < s.Image.Length; i += 3) { r += s.Image[i]; g += s.Image[i + 1]; b += s.Image[i + 2]; }
                    return ((r + g + b) / s.Image.Length, g / (r + b) * 2);
                }
                var (low, high) = (Look(0.9), Look(1.95));
                if (low.Mean == 0 || high.Mean == 0) continue;
                seen++;
                Assert.True(low.Green > 1.12 && low.Green > high.Green + 0.03, $"{p}: {low.Green:F2} below, {high.Green:F2} above");
            }
        }
        Assert.True(seen >= 3, $"only {seen} walls seen");
    }

    [Fact]
    public void Everything_written_is_on_a_wall_and_can_be_read()
    {
        Assert.All(DecorPlanner.Texts(), t => Assert.True(Prints.Writes(t), t));
        foreach (Fate f in Enum.GetValues<Fate>())
        {
            BunkerLevel l = Build(21, f);
            Decor paint = l.Terrain.Decor!;
            Assert.Contains(paint.Decals, d => d.Says.Contains("WAY OUT"));
            Assert.InRange(paint.Decals.Count(d => d.Normal.Z < 0.5), 15, 160);
            foreach (Decal d in paint.Decals.Where(d => d.Normal.Z < 0.5))
            {
                Assert.InRange(d.At.Z + d.Height / 2, 0.5, 2.3);
                for (int i = -4; i <= 4; i++)
                {
                    Vec3 p = d.At + d.Right * (i / 8.5 * d.Width);
                    Assert.True(l.Terrain.SolidAt(p - d.Normal * 0.03) && !l.Terrain.SolidAt(p + d.Normal * 0.05), $"{f}: {d.Says} hangs in the air");
                }
                // (read from the left to the right by whoever stands before it)
                Assert.True((Vec3.Cross(d.Normal, d.Right) - Vec3.UnitZ).Length < 1e-9);
            }
        }
    }

    [Fact]
    public void The_arrows_lead_out_except_where_nobody_could_count()
    {
        (int Right, int Wrong) Arrows(Fate f)
        {
            int right = 0, wrong = 0;
            foreach (int seed in new[] { 3, 8, 21 })
            {
                BunkerLevel l = Build(seed, f);
                var steps = Steps(l);
                foreach (Decal d in l.Terrain.Decor!.Decals.Where(d => d.Says.Contains("WAY OUT")))
                {
                    int At(double along) { Vec3 p = d.At + d.Normal * 0.2 + d.Right * along; return steps[(int)((p.Y - l.Terrain.Origin) / l.OpenCell) * l.OpenN + (int)((p.X - l.Terrain.Origin) / l.OpenCell)]; }
                    if (At(0.75) < At(-0.75) == d.Says.EndsWith('>')) right++; else wrong++;
                }
            }
            return (right, wrong);
        }
        var (r, w) = Arrows(Fate.Gas);
        var (cr, cw) = Arrows(Fate.Count);
        _out.WriteLine($"> gas {r} right {w} wrong, count {cr} right {cw} wrong");
        Assert.True(r > 15 && w <= r / 10);
        Assert.True(cw > cr / 4);
    }

    private static int[] Steps(BunkerLevel l)
    {
        var s = new int[l.Open.Length];
        Array.Fill(s, 99999);
        var q = new Queue<int>();
        Vec2 way = l.Gate?.From(0, 0.3) ?? l.Spawn;
        for (int k = 0; k < s.Length; k++) if (l.Open[k] && (new Vec2(l.Terrain.Origin + (k % l.OpenN + 0.5) * l.OpenCell, l.Terrain.Origin + (k / l.OpenN + 0.5) * l.OpenCell) - way).Length < 0.5) { s[k] = 0; q.Enqueue(k); }
        while (q.Count > 0) { int k = q.Dequeue(); foreach (int by in new[] { 1, -1, l.OpenN, -l.OpenN }) if (k + by >= 0 && k + by < s.Length && l.Open[k + by] && s[k + by] == 99999) { s[k + by] = s[k] + 1; q.Enqueue(k + by); } }
        return s;
    }

    [Fact]
    public void A_country_tells_several_stories_and_the_true_one_most_often()
    {
        int own = 0, all = 0;
        for (int seed = 1; seed <= 60; seed++)
        {
            Fate truth = Plot.FateOf(Plot.CauseOf(seed));
            Fate[] f = Region.Of(seed).Select(p => p.Where.Fate).ToArray();
            Assert.DoesNotContain(Fate.None, f);
            Assert.Equal(3, f.Take(3).Distinct().Count());
            Assert.Contains(truth, f.Take(3));
            Assert.InRange(f.Distinct().Count(), 3, 5);
            if (truth != Fate.Count) Assert.DoesNotContain(Fate.Count, f);
            own += f.Count(x => x == truth);
            all += f.Length;
        }
        Assert.InRange((double)own / all, 0.4, 0.65);
    }

    [Fact]
    public void A_bunker_stays_as_it_was_first_seen()
    {
        var c = new Career { Seed = 5 };
        Fate Of(Career k, int place) => k.Offers().First(o => o.Place.Id == place).Where.Fate;
        int id = c.Offers()[0].Place.Id;
        Assert.Equal(Region.Of(5)[id].Where.Fate, Of(c, id));
        // somebody was there before rooms told anything
        Assert.Equal(Fate.None, Of(c with { Places = new[] { new PlaceState(id) { Runs = 2, Reached = 1 } } }, id));
        Assert.Equal(Fate.Fever, Of(c with { Places = new[] { new PlaceState(id) { Runs = 2, Reached = 1, Fate = Fate.Fever } } }, id));
        // it goes through a save
        PlaySetup s = PlaySetup.Default(5) with { Fate = Fate.Machines };
        Assert.Equal(Fate.Machines, SetupState.Of(s).Build(UnitKind.All, out _)!.Fate);
    }

    [Fact]
    public void Notes_speak_of_what_the_rooms_show()
    {
        int same = 0, all = 0;
        for (int seed = 1; seed <= 40; seed++)
            foreach (Place p in Region.Of(seed).Take(3))
            {
                Note first = NoteBook.Find(Plot.Next(seed, 0, p.Id, Array.Empty<string>(), false, p.Where.Fate)[0])!;
                all++;
                if (Plot.FateOf(first.Cause) == p.Where.Fate) same++;
            }
        Assert.True(same > 0.9 * all, $"{same} of {all}");
    }
}
