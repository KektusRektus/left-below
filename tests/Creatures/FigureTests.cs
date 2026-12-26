using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Sensors;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Creatures;

/// <summary>The dead that are not there any more, and those that are seen and are not there (<see cref="World.AddFigures"/>).</summary>
public class FigureTests
{
    private readonly ITestOutputHelper _out;
    public FigureTests(ITestOutputHelper o) => _out = o;

    private static (World World, BunkerLevel Level, WalkerRobot Unit) Bunker(int seed)
    {
        BunkerLevel level = BunkerGenerator.Generate(seed, new BunkerOptions { Dressing = 1, Dead = 1 }).Keep();
        var w = new World(level.Terrain);
        w.AddFixtures(level);
        w.AddFigures(new Rng(seed));
        WalkerParams p = Pack.Of("camera").On(UnitKind.Tracks.Design!);
        WalkerRobot u = w.AddWalker(p, new Rng(3), level.Spawn, 0, new Rng(4), new Rng(5));
        return (w, level, u);
    }

    private static void Run(World w, double seconds) { for (double end = w.Time + seconds; w.Time < end;) w.Step(); }

    /// <summary>Goes by every one of them, then as far away from them as it gets.</summary>
    private static void GoRound(World w, BunkerLevel level, WalkerRobot u)
    {
        foreach (Remains b in w.Remains)
        {
            Vec2 by = level.NearestWalked(new Vec2(b.Middle.X, b.Middle.Y));
            w.Place(u, by, 0);
            Run(w, 0.6);
        }
    }

    [Fact]
    public void Those_it_went_by_are_gone_later_and_nobody_sees_them_go()
    {
        var (w, level, u) = Bunker(8);
        int all = w.Remains.Count;
        GoRound(w, level, u);
        w.Place(u, level.Spawn, 0);
        Run(w, 30);
        Assert.Equal(0, w.Gone); // (it takes a while)
        w.HurryFigures();
        double last = w.Time;
        int gone = 0;
        while (w.Time < last + 420 && w.Gone < 3)
        {
            Run(w, 1);
            if (w.Gone == gone) continue;
            gone = w.Gone;
            foreach (Remains b in w.Remains.Where(b => b.Gone)) Assert.True((b.Middle - u.Position).Length > 5.9);
        }
        _out.WriteLine($"> {gone} of {all} are gone after {w.Time - last:F0} s more");
        Assert.InRange(gone, 2, 6);
        // to every sensor there is nothing, and the next run finds it so
        Remains one = w.Remains.First(b => b.Gone);
        Vec3 d = one.Middle - (one.Middle + new Vec3(0, 0, 1.2));
        Assert.True(new UnitSight(w) { Detailed = true }.RayAll(one.Middle + new Vec3(0, 0, 1.2), d.Normalized(), 3, null) is not { Paint: not 0 });
        FloorState kept = w.Keep(0);
        BunkerLevel again = BunkerGenerator.Generate(8, new BunkerOptions { Dressing = 1, Dead = 1 }).Keep();
        var next = new World(again.Terrain);
        next.AddFixtures(again);
        next.Recall(kept, new LeftBelow.Sim.Radio.LinkParams(), new Rng(1), again);
        Assert.Equal(w.Remains.Select(b => b.Gone), next.Remains.Select(b => b.Gone));
    }

    [Theory]
    [InlineData(8)]
    [InlineData(21)]
    [InlineData(34)]
    public void Only_the_camera_has_it_and_whoever_goes_there_finds_nobody(int seed)
    {
        string? pictures = Environment.GetEnvironmentVariable("FIGURES");
        var (w, level, u) = Bunker(seed);
        GoRound(w, level, u);
        w.Place(u, level.Spawn, 0);
        Run(w, 46);
        for (int i = 0; i < 30 && w.Gone == 0; i++) { w.HurryFigures(); Run(w, 1); }
        Assert.True(w.Gone > 0, "none has left");
        var kinds = new Dictionary<FigureKind, int> { [FigureKind.Lean] = 0, [FigureKind.Cross] = 0 };
        int caught = 0, places = 0;
        var rng = new Rng(seed * 3 + 1);
        for (int tries = 0; tries < 90 && kinds.Values.Sum() < 5; tries++)
        {
            Room rm = level.Rooms[(int)(rng.NextDouble() * level.Rooms.Count)];
            w.Place(u, level.NearestWalked(rm.Center + new Vec2(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5) * 2), rng.NextDouble() * Math.Tau);
            places++;
            Run(w, 0.5);
            w.HurryFigures();
            Run(w, 1.2);
            if (w.FigureNow is not { } f) continue;
            kinds[f.Kind]++;
            double from = w.Time, least = (f.Head - u.Position).Length;
            Assert.True(least > World.ShyAt, $"{f.Kind} appears {least:F1} m away");
            int shot = 0;
            double last = u.Camera!.LastTime;
            while (w.FigureNow is { } now && w.Time < from + 20)
            {
                Run(w, 0.02);
                // no other ray ends on it
                Vec3 eye = u.Position + new Vec3(0, 0, 0.12), d = now.Head - eye;
                var bare = new UnitSight(w) { Owner = u }.RayAll(eye, d.Normalized(), 12, null);
                Assert.Equal(w.Terrain.RayAll(eye, d.Normalized(), 12, null)?.T, w.HitRemains(eye, d.Normalized(), 12) is null ? bare?.T : w.Terrain.RayAll(eye, d.Normalized(), 12, null)?.T);
                if (u.Camera.Last is not { } still || u.Camera.Shooting || still.Time <= last) continue;
                last = still.Time;
                Assert.InRange(Shine(still, Pixel(u, now.Head)), 0, 45); // (of 255: a shade in the dark, never a light)
                if (pictures is null) continue;
                Write(Path.Combine(pictures, $"{seed}_{places}_{f.Kind}_{shot++}_{Pixel(u, now.Head)}.ppm"), still);
            }
            Assert.Null(w.FigureNow);
            if (w.Events.Any(e => e.Kind == "figure" && e.Time > from - 1.3)) caught++;
        }
        _out.WriteLine($"> seed {seed}: {kinds[FigureKind.Lean]} round a corner, {kinds[FigureKind.Cross]} across, {caught} in a picture; {places} places tried");
        Assert.True(kinds.Values.Sum() >= 1 && (caught >= 1 || kinds.Values.Sum() < 2));
    }

    [Fact]
    public void It_is_gone_before_anybody_gets_near()
    {
        var (w, level, u) = Bunker(21);
        GoRound(w, level, u);
        w.Place(u, level.Spawn, 0);
        Run(w, 46);
        for (int i = 0; i < 30 && w.Gone == 0; i++) { w.HurryFigures(); Run(w, 1); }
        var rng = new Rng(5);
        int met = 0;
        for (int tries = 0; tries < 160 && met < 3; tries++)
        {
            Room rm = level.Rooms[(int)(rng.NextDouble() * level.Rooms.Count)];
            w.Place(u, level.NearestWalked(rm.Center), rng.NextDouble() * Math.Tau);
            Run(w, 0.5);
            w.HurryFigures();
            Run(w, 1.5);
            if (w.FigureNow is not { Kind: FigureKind.Lean } f) { while (w.FigureNow is not null) Run(w, 0.5); continue; }
            met++;
            Vec3 d = f.Head - u.Position;
            double flat = MathUtil.Hypot(d.X, d.Y);
            Vec2 close = new(f.Head.X - 1.5 * d.X / flat, f.Head.Y - 1.5 * d.Y / flat);
            w.Place(u, close, Math.Atan2(d.Y, d.X));
            Run(w, 0.4);
            Assert.Null(w.FigureNow);
        }
        Assert.True(met > 0);
    }

    /// <summary>How bright the head is, where it is before the dark (0: before something lit, or not in the picture).</summary>
    private static double Shine(CameraStill s, string pixel)
    {
        int[] p = Array.ConvertAll(pixel.Split('_'), int.Parse);
        double Mean(int r)
        {
            double sum = 0;
            int n = 0;
            for (int y = p[1] - r; y <= p[1] + r; y++)
                for (int x = p[0] - r; x <= p[0] + r; x++)
                    for (int c = 0; c < 3 && x >= 0 && y >= 0 && x < CameraStill.ThumbWidth && y < CameraStill.ThumbHeight; c++, n++) sum += s.Thumb[3 * (y * CameraStill.ThumbWidth + x) + c];
            return n > 0 ? sum / n : 0;
        }
        return Mean(5) > 30 ? 0 : Mean(1);
    }

    /// <summary>Where in the small picture a place is, and how far away.</summary>
    private static string Pixel(WalkerRobot u, Vec3 p)
    {
        Mat3 r = Mat3.FromQuat(u.Attitude);
        Vec3 d = r.TransposeMultiply(p - u.Position - r * u.Params.Tof.Position);
        double down = u.Params.Tof.Depression - u.Camera!.Params.Tilt, x = d.X * Math.Cos(down) - d.Z * Math.Sin(down), z = d.X * Math.Sin(down) + d.Z * Math.Cos(down), th = Math.Tan(u.Camera.Params.HorizontalFov / 2);
        return $"{(int)((1 - d.Y / x / th) * 40)}_{(int)((1 - z / x / th / 0.75) * 30)}_{(int)(d.Length * 10)}";
    }

    private static void Write(string file, CameraStill s)
    {
        using var f = File.Create(file);
        f.Write(System.Text.Encoding.ASCII.GetBytes($"P6 {CameraStill.ThumbWidth} {CameraStill.ThumbHeight} 255\n"));
        f.Write(s.Thumb);
    }
}
