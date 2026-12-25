using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Sensors;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Hazards;

/// <summary>Smoke, steam and live water, and what gets through them.</summary>
public class AirTests
{
    private readonly ITestOutputHelper _out;
    public AirTests(ITestOutputHelper output) => _out = output;
    private static readonly (Vec3, Vec3)[] None = Array.Empty<(Vec3, Vec3)>();

    private static BunkerLevel Room(params Hazard[] hazards)
    {
        var t = new Terrain(12, 0.05);
        t.AddBox(new Vec3(3, 0, 1.2), new Vec3(0.2, 8, 2.4), Materials.Concrete, "wall");
        foreach (Hazard h in hazards)
            if (h.Kind == HazardKind.LiveWater)
                for (int j = 0; j < t.N; j++)
                    for (int i = 0; i < t.N; i++)
                        if (MathUtil.Hypot(t.Origin + i * t.Resolution - h.At.X, t.Origin + j * t.Resolution - h.At.Y) < h.Radius) t.Materials[t.Index(i, j)] = Materials.Water;
        t.BuildGrid();
        var open = new bool[48 * 48];
        Array.Fill(open, true);
        return new BunkerLevel
        {
            Seed = 1, Terrain = t, Open = open, OpenN = 48, OpenCell = 0.25, Rooms = new[] { new Room(0, 0, new Vec2(0, 0), 6, 6, true) }, StartRoom = 0,
            Spawn = new Vec2(0, 0), Base = new Vec2(-4, 0), Puddles = Array.Empty<Puddle>(), Labels = Array.Empty<LevelLabel>(), Hazards = hazards,
        };
    }

    private static Hazard Smoke(double x, double radius = 1.0) => new(HazardKind.Smoke, new Vec3(x, 0, 0.1), new Vec3(x, 0, 0), radius, 5, None);

    [Fact]
    public void The_depth_of_a_cloud_is_the_integral_along_the_line()
    {
        var rng = new Rng(5);
        for (int k = 0; k < 50; k++)
        {
            Vec3 P() => new(4 * rng.NextDouble() - 2, 4 * rng.NextDouble() - 2, 2 * rng.NextDouble());
            Vec3 a = P(), b = P(), at = P();
            double r = 0.5 + rng.NextDouble(), sum = 0;
            const int n = 4000;
            for (int i = 0; i < n; i++)
            {
                Vec3 p = a + (b - a) * ((i + 0.5) / n);
                sum += 5 * Math.Max(0, 1 - ((p.X - at.X) * (p.X - at.X) + (p.Y - at.Y) * (p.Y - at.Y)) / (r * r)) * (b - a).Length / n;
            }
            Assert.Equal(sum, HazardField.Through(a, b, at, r, 5), 0.01 * (1 + sum));
        }
    }

    /// <summary>A still of a machine 1.8 m ahead with and without smoke in between.</summary>
    [Fact]
    public void No_camera_sees_through_smoke()
    {
        (double Best, double Spread) Look(bool smoke)
        {
            BunkerLevel level = smoke ? Room(Smoke(1.1, 0.9)) : Room();
            var w = new World(level.Terrain);
            WalkerRobot u = w.AddWalker(new WalkerParams(), new Rng(3), new Vec2(0, 0), 0, cameraRng: new Rng(6));
            if (smoke) w.AddHazards(level, new Rng(4));
            w.AddPack(level, new Rng(5), new ThingParams { Breed = Breed.Loader }, new Vec2(1.8, 0));
            var from = new TofPose { Position = u.Position, Attitude = u.Attitude };
            double best = 0, spread = 0;
            for (int i = 0; i < 4; i++) // (the exposure settles)
            {
                CameraStill still = u.Camera!.Capture(w.Time, from, false, 0.2);
                best = still.Detections.Where(d => d.What == Sighting.Hostile).Select(d => (double)d.Confidence).DefaultIfEmpty(0).Max();
                // how much there is to see: neighbouring columns against each other
                double diff = 0;
                for (int y = 10; y < still.Height - 10; y += 4)
                    for (int x = 10; x < still.Width - 10; x += 4) diff += Math.Abs(still.Image[(y * still.Width + x) * 3] - still.Image[(y * still.Width + x + 4) * 3]);
                spread = diff;
            }
            return (best, spread);
        }
        var (clear, _) = Look(false);
        var (veiled, _) = Look(true);
        _out.WriteLine($"> a machine recognised with {clear:F2} in clear air, {veiled:F2} through smoke");
        Assert.True(clear > 0.4);
        Assert.Equal(0, veiled);
    }

    [Fact]
    public void Ranging_gets_through_smoke_with_holes_and_ghosts()
    {
        var hz = new HazardField(new[] { Smoke(1.5, 1.2) }, Room().Terrain, new Rng(3));
        int lost = 0, ghosts = 0, right = 0;
        for (int i = 0; i < 4000; i++)
        {
            double t = hz.Scatter(new Vec3(0, 0, 0.3), Vec3.UnitX, 2.9);
            if (double.IsNaN(t)) lost++;
            else if (t < 2.9) ghosts++;
            else right++;
        }
        _out.WriteLine($"> of 4000 pulses {right} right, {lost} lost, {ghosts} back from the smoke");
        Assert.InRange(right, 600, 2800);
        Assert.InRange(ghosts, 40, 600);
        Assert.Equal(2.9, hz.Scatter(new Vec3(0, 3, 0.3), Vec3.UnitX, 2.9)); // past it
    }

    [Fact]
    public void Steam_comes_and_goes_and_scalds_what_stands_in_it()
    {
        var h = new Hazard(HazardKind.Steam, new Vec3(-0.6, 0, 0.2), new Vec3(0.8, 0, 0.2), 0.75, 7, None);
        BunkerLevel level = Room(h);
        var w = new World(level.Terrain);
        WalkerRobot u = w.AddWalker(UnitKind.Rover.Design!, new Rng(3), new Vec2(0, 0), 0), aside = w.AddWalker(UnitKind.Rover.Design!, new Rng(4), new Vec2(0, 2), 0);
        w.AddHazards(level, new Rng(4));
        int bursts = 0;
        double on = 0;
        for (int i = 0; i < 270; i++)
        {
            w.Run(0.1);
            bursts += w.Events.Count(e => e.Kind == "steam" && e.Time > w.Time - 0.1);
            if (w.Hazards!.Blows(h, w.Time)) on += 0.1;
        }
        _out.WriteLine($"> {bursts} bursts in 27 s, {on:F1} s of steam; hull {u.Integrity:F2} in it, {aside.Integrity:F2} beside it");
        Assert.InRange(bursts, 3, 4);
        Assert.InRange(on, 6.5, 8);
        Assert.InRange(u.Integrity, 0.6, 0.97);
        Assert.Equal(1, aside.Integrity);
    }

    [Fact]
    public void Live_water_shocks_what_stands_in_it()
    {
        var h = new Hazard(HazardKind.LiveWater, Vec3.Zero, Vec3.Zero, 0.5, 1, None);
        BunkerLevel level = Room(h);
        var w = new World(level.Terrain);
        WalkerRobot u = w.AddWalker(UnitKind.Rover.Design!, new Rng(3), new Vec2(0, 0), 0);
        w.AddHazards(level, new Rng(4));
        w.Run(5);
        _out.WriteLine($"> hull {u.Integrity:F2} after 5 s in live water");
        Assert.InRange(u.Integrity, 0.7, 0.95);
        double hull = u.Integrity;
        u.Drive.Reset(new Vec2(0, 1.5), 0);
        w.Run(3);
        Assert.Equal(hull, u.Integrity);
    }

    /// <summary>Whole bunkers: the new hazards leave everything that was there before where it was.</summary>
    [Fact]
    public void Vents_bad_air_and_more_furniture_change_nothing_else()
    {
        int vents = 0, pieces = 0;
        for (int seed = 1; seed <= 6; seed++)
        {
            var o = new BunkerOptions(Pits: 1, Hazards: 8) { Doors = 2, Salvage = 6, Dressing = 1, Fort = true };
            BunkerLevel a = BunkerGenerator.Generate(seed, o), b = BunkerGenerator.Generate(seed, o with { Vents = 10, Air = 5, Extra = 1 });
            Assert.Equal(a.Terrain.Prims.Select(p => p.Center), b.Terrain.Prims.Take(a.Terrain.Prims.Count).Select(p => p.Center));
            Assert.Equal(a.Hazards.Select(h => h.At), b.Hazards.Take(a.Hazards.Count).Select(h => h.At));
            Assert.Equal(a.Spawn, b.Spawn);
            Assert.Equal(a.Salvage.Select(s => s.At), b.Salvage.Select(s => s.At));
            // every room that could be reached still can
            bool[] Reached(BunkerLevel l) => HazardPlanner.Rooms(l.Open, l.OpenN, l.OpenCell, l.Terrain.Origin, l.Rooms, l.Rooms[l.StartRoom]);
            Assert.Equal(Reached(a), Reached(b));
            pieces += b.Terrain.Prims.Skip(a.Terrain.Prims.Count).Count(p => p.Kind is "table" or "mattress" or "bookcase" or "crate" or "barrel" or "notice board" or "coat hooks" or "trolley");
            foreach (Door d in b.Doors)
                foreach (Prim p in b.Terrain.Prims.Skip(a.Terrain.Prims.Count))
                    Assert.False(p.Kind == "chair" && MathUtil.Hypot(p.Center.X - d.At.X, p.Center.Y - d.At.Y) < 0.6, "a chair in a doorway");
            vents += b.Vents.Count;
            foreach (Vent v in b.Vents)
            {
                Assert.True(b.Terrain.Inside(v.Middle - new Vec3(v.Into.X, v.Into.Y, 0) * 0.03, p => p.Kind == "wall"), "a grille that hangs in the air");
                Assert.False(b.Terrain.Inside(new Vec3(v.At.X, v.At.Y, 0.1), _ => true), "a grille behind something");
            }
        }
        _out.WriteLine($"> {vents} grilles in 6 bunkers, {pieces} shapes of new furniture");
        Assert.True(vents > 24);
        Assert.True(pieces > 200);
    }
}
