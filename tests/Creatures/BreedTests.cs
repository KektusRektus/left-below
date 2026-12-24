using System;
using System.Collections.Generic;
using System.Linq;
using Saltopto.Sim;
using Saltopto.Sim.Creatures;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Play;
using Saltopto.Sim.Robots.Payloads;
using Saltopto.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace Saltopto.Tests.Creatures;

/// <summary>The husk, the swarm and the spider.</summary>
public class BreedTests
{
    private readonly ITestOutputHelper _out;
    public BreedTests(ITestOutputHelper output) => _out = output;

    private static BunkerLevel Hall()
    {
        var t = new Terrain(14, 0.05);
        t.BuildGrid();
        var open = new bool[56 * 56];
        Array.Fill(open, true);
        return new BunkerLevel
        {
            Seed = 1, Terrain = t, Open = open, OpenN = 56, OpenCell = 0.25, Rooms = new[] { new Room(0, 0, new Vec2(-4, -4), 4, 4, true), new Room(1, 0, new Vec2(4, -4), 4, 4, true) }, StartRoom = 0,
            Spawn = new Vec2(0, 0), Base = new Vec2(-4, 0), Puddles = Array.Empty<Puddle>(), Labels = Array.Empty<LevelLabel>(), Hazards = Array.Empty<Hazard>(),
        };
    }

    private static (World W, WalkerRobot U, List<Thing> T) Go(Breed b, Vec2 at, WalkerParams? p = null)
    {
        BunkerLevel level = Hall();
        var w = new World(level.Terrain);
        WalkerRobot u = w.AddWalker(p ?? UnitKind.Rover.Design!, new Rng(3), level.Spawn, 0);
        w.AddPack(level, new Rng(5), new ThingParams { Breed = b }, at);
        return (w, u, w.Things.ToList());
    }

    [Fact]
    public void A_husk_keeps_coming_and_takes_three_shots()
    {
        var (w, u, t) = Go(Breed.Husk, new Vec2(3, 0));
        Thing h = Assert.Single(t);
        w.Run(4);
        Assert.Equal(ThingState.Attack, h.State);
        w.FireStrobe(u);
        w.Run(1);
        Assert.Equal(ThingState.Stunned, h.State);
        double at = h.Position.X;
        w.Run(3);
        Assert.True(h.Position.X < at, "the strobe drove it off");
        for (int i = 0; i < 60 && h.Attacks == 0; i++) w.Run(0.25);
        _out.WriteLine($"> hit after {w.Time:F1} s, integrity {u.Integrity:F2}");
        Assert.Equal(1, h.Attacks);
        Assert.InRange(u.Integrity, 0.6, 0.7);
        for (int shot = 0; shot < 3; shot++)
        {
            Assert.False(h.Dead);
            for (int pellet = 0; pellet < 5; pellet++) h.Hurt(37, w.Time); // a shell from 3 m
            w.Run(0.5);
        }
        Assert.True(h.Dead);
    }

    [Fact]
    public void A_swarm_gnaws_and_a_flash_scatters_it()
    {
        var (w, u, t) = Go(Breed.Swarm, new Vec2(2.5, 0));
        Assert.Equal(9, t.Count);
        w.Run(16);
        int bites = t.Sum(x => x.Attacks);
        double near = t.Average(x => (x.Position - u.Position).Length);
        _out.WriteLine($"> {bites} bites in 16 s, integrity {u.Integrity:F2}, mean distance {near:F2} m");
        Assert.True(bites > 15);
        Assert.InRange(u.Integrity, 0.3, 0.95);
        Assert.False(u.Fallen);
        Assert.True(w.FireStrobe(u));
        w.Run(5);
        double after = t.Average(x => (x.Position - u.Position).Length);
        _out.WriteLine($"> {after:F2} m after the flash");
        Assert.True(after > near + 1);
        w.Blast(t[0].Position, 1);
        Assert.True(t[0].Dead);
    }

    [Fact]
    public void A_spider_waits_over_the_way_and_drops()
    {
        var (w, u, t) = Go(Breed.Spider, new Vec2(1.6, 0));
        Thing s = Assert.Single(t);
        w.Run(5);
        Assert.Equal(ThingState.Lurk, s.State);
        Assert.True(s.Position.Z > 2.1);
        Assert.Equal(1.6, s.Position.X, 6);
        u.Input.Velocity = new Vec2(0.4, 0);
        for (int i = 0; i < 40 && s.Attacks == 0; i++) w.Run(0.25);
        _out.WriteLine($"> dropped at {w.Time:F1} s, unit at {u.Position.X:F2}, integrity {u.Integrity:F2}");
        Assert.Equal(1, s.Attacks);
        Assert.InRange(u.Integrity, 0.85, 0.9);
        u.Input.Velocity = new Vec2(0, 0);
        w.Run(15);
        _out.WriteLine($"> then {s.State} at {s.Position.X:F1} {s.Position.Y:F1} {s.Position.Z:F1}");
        Assert.True(s.Position.Z > 2.1, "did not climb back");
        Assert.Equal(1, s.Attacks);
    }

    [Fact]
    public void They_live_in_the_bunker_the_deeper_the_more()
    {
        Assert.Empty((PlaySetup.Default() with { Difficulty = Difficulty.Calm }).Others(0));
        Assert.Empty((PlaySetup.Default() with { Fauna = Fauna.Stalkers }).Others(3));
        Assert.Equal(new[] { Breed.Spider }, PlaySetup.Default().Others(0));
        PlaySetup dread = PlaySetup.Default(7) with { Difficulty = Difficulty.Dread, Unit = UnitKind.Rover };
        string Run()
        {
            var x = new Expedition(dread);
            World w = x.At(0).World;
            foreach (Breed b in new[] { Breed.Spider, Breed.Swarm, Breed.Husk }) Assert.Contains(w.Things, t => t.Breed == b);
            Assert.All(w.Things, t => Assert.True(MathUtil.Hypot(t.Position.X - x.At(0).Level.Spawn.X, t.Position.Y - x.At(0).Level.Spawn.Y) > 5));
            var from = w.Things.Select(t => t.Position).ToList();
            w.Run(20);
            foreach (Thing t in w.Things) Assert.True(double.IsFinite(t.Position.Length));
            Assert.True(w.Things.Where(t => t.Breed == Breed.Swarm).Select(t => (t.Position - from[w.Things.ToList().IndexOf(t)]).Length).Average() > 1);
            return string.Join(" ", w.Things.Select(t => FormattableString.Invariant($"{t.Position.X:R} {t.Position.Y:R}")));
        }
        Assert.Equal(Run(), Run());
    }

    /// <summary>In real bunkers with furniture, doors and barricades, hunting a unit that keeps turning up elsewhere: none
    /// of them is ever inside a wall or a shut door.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(21)]
    public void Nothing_walks_through_walls(int seed)
    {
        var x = new Expedition(PlaySetup.Default(seed) with { Difficulty = Difficulty.Dread, Hazards = HazardLevel.Few, Unit = UnitKind.Rover, Fauna = Fauna.Mix });
        World w = x.At(0).World;
        BunkerLevel l = x.At(0).Level;
        var rng = new Rng(seed);
        foreach (Breed b in Breed.All) w.AddPack(l, new Rng(seed + 1), new ThingParams { Breed = b });
        double o = l.Terrain.Origin, g = l.OpenCell, deepest = 0, walked = 0;
        var last = w.Things.Select(t => t.Position).ToList();
        for (int s = 0; s < 160; s++)
        {
            if (s % 24 == 0)
            {
                Room rm = l.Rooms[(int)(rng.NextDouble() * l.Rooms.Count)];
                foreach (Thing t in w.Things) t.Hear(new Vec3(rm.Center.X, rm.Center.Y, 0.1), w.Time, 99);
            }
            w.Run(0.25);
            for (int i = 0; i < w.Things.Count; i++)
            {
                Thing t = w.Things[i];
                Vec3 p = t.Position;
                int c = (int)((p.Y - o) / g) * l.OpenN + (int)((p.X - o) / g);
                Assert.True(l.Open[c], $"{t.Breed.Name} in a wall at {p} after {w.Time:F1} s, {t.State}");
                foreach (double z in new[] { 0.5, 1.0 })
                    if (t.Breed.Mind is Mind.Stalk or Mind.Press)
                        Assert.False(l.Terrain.Inside(new Vec3(p.X, p.Y, z), q => q.Kind is "wall" or "door" or "barricade"), $"{t.Breed.Name} inside at {p}");
                for (int k = 0; k < 16; k++)
                {
                    // how far its side goes into a wall
                    double a = k * Math.Tau / 16;
                    for (double r = t.Girth; r > 0; r -= 0.01)
                        if (!l.Terrain.Inside(new Vec3(p.X + r * Math.Cos(a), p.Y + r * Math.Sin(a), 0.3), q => q.Kind == "wall")) { deepest = Math.Max(deepest, t.Girth - r); break; }
                }
                walked += MathUtil.Hypot(p.X - last[i].X, p.Y - last[i].Y);
                last[i] = p;
            }
        }
        _out.WriteLine($"> {w.Things.Count} creatures walked {walked:F0} m, deepest into a wall {deepest * 100:F0} cm");
        Assert.True(walked > 60);
        Assert.True(deepest < 0.15); // a shoulder, squeezing between a wall and furniture
    }
}
