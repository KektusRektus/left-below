using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Creatures;

/// <summary>The loader, the ticks, the rigger and the sentry.</summary>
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
    public void A_loader_keeps_coming_and_takes_three_shots()
    {
        var (w, u, t) = Go(Breed.Loader, new Vec2(3, 0));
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
    public void Ticks_gnaw_and_a_flash_scatters_them()
    {
        var (w, u, t) = Go(Breed.Tick, new Vec2(2.5, 0));
        Assert.InRange(t.Count, Breed.Tick.Fewest, Breed.Tick.Pack);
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
    public void A_rigger_waits_over_the_way_and_drops()
    {
        var (w, u, t) = Go(Breed.Rigger, new Vec2(1.6, 0));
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

    /// <summary>A long room with a wall in the middle of it and a grille at each end.</summary>
    private static BunkerLevel Divided(bool vents, bool gap)
    {
        var t = new Terrain(14, 0.05);
        t.AddBox(new Vec3(0, gap ? -1 : 0, 1.2), new Vec3(0.5, gap ? 12 : 14, 2.4), Materials.Concrete, "wall");
        t.AddBox(new Vec3(0, 6.9, 1.2), new Vec3(14, 0.3, 2.4), Materials.Concrete, "wall");
        t.BuildGrid();
        var open = new bool[56 * 56];
        for (int j = 0; j < 56; j++)
            for (int i = 0; i < 56; i++) open[j * 56 + i] = j < 55 && !(Math.Abs(-7 + (i + 0.5) * 0.25) < 0.25 && !(gap && -7 + (j + 0.5) * 0.25 > 5));
        return new BunkerLevel
        {
            Seed = 1, Terrain = t, Open = open, OpenN = 56, OpenCell = 0.25, Rooms = new[] { new Room(0, 0, new Vec2(-4, -4), 4, 4, true), new Room(1, 0, new Vec2(4, -4), 4, 4, true) }, StartRoom = 0,
            Spawn = new Vec2(0, 0), Base = new Vec2(-4, 0), Puddles = Array.Empty<Puddle>(), Labels = Array.Empty<LevelLabel>(),
            Vents = vents ? new[] { new Vent(1, new Vec2(-0.4, -4), new Vec2(-1, 0), new Vec3(-0.26, -4, 0.26)), new Vent(2, new Vec2(0.4, -4), new Vec2(1, 0), new Vec3(0.26, -4, 0.26)) } : Array.Empty<Vent>(),
        };
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void Ticks_go_through_the_ventilation_as_one(bool vents, bool shut)
    {
        BunkerLevel l = Divided(vents, gap: false);
        if (shut) l.Vents[1].Sealed = true;
        var w = new World(l.Terrain);
        w.AddWalker(UnitKind.Rover.Design!, new Rng(3), new Vec2(5, 5), 0);
        w.AddPack(l, new Rng(5), new ThingParams { Breed = Breed.Tick }, new Vec2(-3, -4));
        bool inside = false;
        for (int i = 0; i < 60; i++)
        {
            foreach (Thing t in w.Things) t.Hear(new Vec3(4, -4, 0), w.Time, 99);
            w.Run(0.5);
            inside |= w.Things.Any(t => t.State == ThingState.Duct && t.DuctAt is not null && t.Position.Z < -1);
        }
        int over = w.Things.Count(t => t.Position.X > 0.3);
        _out.WriteLine($"> {over} of {w.Things.Count} on the other side");
        Assert.Equal(vents && !shut, inside);
        Assert.Equal(vents && !shut ? w.Things.Count : 0, over);
        if (vents && !shut) Assert.True(w.Things.Max(t => (t.Position - w.Things[0].Position).Length) < 3.5, "they came apart");
    }

    [Fact]
    public void Ticks_keep_to_the_walls_and_climb_them()
    {
        BunkerLevel l = Divided(vents: false, gap: true);
        var w = new World(l.Terrain);
        w.AddWalker(UnitKind.Rover.Design!, new Rng(3), new Vec2(6, -6), 0);
        w.AddPack(l, new Rng(5), new ThingParams { Breed = Breed.Tick }, new Vec2(-4, -2));
        int near = 0, high = 0, all = 0;
        for (int i = 0; i < 100; i++)
        {
            foreach (Thing t in w.Things) t.Hear(new Vec3(0.5, -4, 0), w.Time, 99);
            w.Run(0.3);
            foreach (Thing t in w.Things)
            {
                Vec3 p = t.Position;
                Assert.False(l.Terrain.Inside(p, q => q.Kind == "wall"), $"a tick in a wall at {p}");
                if (i < 15 || (p.X > 0 && p.Y < -2)) continue; // on their way to it, or there
                all++;
                if (Math.Abs(p.X) < 0.75 || p.Y > 6.2 || p.X < -6.5) near++;
                if (p.Z > 0.2) high++;
            }
        }
        _out.WriteLine($"> {100.0 * near / all:F0} % of the time by a wall, {100.0 * high / all:F0} % up on one");
        Assert.True(near > 0.6 * all);
        Assert.True(high > 0.4 * all);
        Assert.True(w.Things.Count(t => t.Position.X > 0.25) > w.Things.Count / 2, "not round the wall: " + string.Join(" ", w.Things.Select(t => FormattableString.Invariant($"{t.Position.X:F1},{t.Position.Y:F1},{t.State}"))));
    }

    private static (World W, WalkerRobot U, Thing S) Before(double away, bool smoke = false)
    {
        BunkerLevel level = Hall();
        var w = new World(level.Terrain);
        if (smoke)
        {
            var hz = new[] { new Hazard(HazardKind.Smoke, new Vec3(away / 2, 0, 0.1), new Vec3(away / 2, 0, 0), 1.5, 5, Array.Empty<(Vec3, Vec3)>()) };
            w.AddHazards(new BunkerLevel
            {
                Seed = 1, Terrain = level.Terrain, Open = level.Open, OpenN = 56, OpenCell = 0.25, Rooms = level.Rooms, StartRoom = 0, Spawn = level.Spawn, Base = level.Base,
                Puddles = Array.Empty<Puddle>(), Labels = Array.Empty<LevelLabel>(), Hazards = hz,
            }, new Rng(4));
        }
        WalkerRobot u = w.AddWalker(UnitKind.Rover.Design!, new Rng(3), new Vec2(away, 0), 0);
        w.FitRadio(u, new LeftBelow.Sim.Radio.LinkParams(), new Rng(8), level.Base);
        w.AddPack(level, new Rng(5), new ThingParams { Breed = Breed.Sentry }, new Vec2(0, 0));
        return (w, u, w.Things[0]);
    }

    [Fact]
    public void A_sentry_asks_and_waits_five_seconds_before_it_shoots()
    {
        var (w, u, s) = Before(4);
        double? asked = null, shot = null;
        for (int i = 0; i < 400 && shot is null; i++)
        {
            w.Run(0.1);
            if (asked is null && s.State == ThingState.Challenge) { asked = w.Time; Assert.NotNull(u.Radio!.Challenge); }
            if (s.Shots > 0) shot = w.Time;
            if (shot is null) Assert.Equal(1, u.Integrity);
        }
        _out.WriteLine($"> asked after {asked:F1} s, first shot {shot - asked:F1} s later");
        Assert.NotNull(shot);
        Assert.InRange(shot!.Value - asked!.Value, Thing.GraceTime - 0.2, Thing.GraceTime + 0.6);
        Assert.Contains(w.Events, e => e.Kind == "sentry_challenge");
        w.Run(8);
        _out.WriteLine($"> after 8 s under fire: {s.Shots} shots, hull {u.Integrity:F2}");
        Assert.InRange(u.Integrity, 0.2, 0.85);
        Assert.Equal(new Vec2(0, 0), new Vec2(s.Position.X, s.Position.Y)); // it is bolted down
        // the strobe blinds it: it has to ask again
        w.FireStrobe(u);
        w.Run(0.3);
        Assert.Equal(ThingState.Stunned, s.State);
        double hull = u.Integrity;
        w.Run(6);
        Assert.Equal(hull, u.Integrity);
        for (int i = 0; i < 4; i++) s.Hurt(40, w.Time);
        Assert.True(s.Dead);
        w.Run(10);
        Assert.Equal(hull, u.Integrity, 1);
    }

    [Fact]
    public void A_sentry_forgets_what_gets_away_and_sees_nothing_through_smoke()
    {
        var (w, u, s) = Before(4);
        for (int i = 0; i < 300 && s.State != ThingState.Challenge; i++) w.Run(0.1);
        Assert.Equal(ThingState.Challenge, s.State);
        // out of its range inside the five seconds
        u.Drive.Reset(new Vec2(-6.4, -6.4), 0);
        w.Run(4);
        Assert.Equal(ThingState.Lurk, s.State);
        Assert.Equal(0, s.Shots);
        var (w2, _, s2) = Before(4, smoke: true);
        for (int i = 0; i < 60; i++) { w2.Run(0.5); Assert.Equal(ThingState.Lurk, s2.State); }
    }

    [Fact]
    public void They_live_in_the_bunker_the_deeper_the_more()
    {
        Assert.Empty((PlaySetup.Default() with { Difficulty = Difficulty.Calm }).Others(0));
        Assert.Empty((PlaySetup.Default() with { Fauna = Fauna.Stalkers }).Others(3));
        Assert.Equal(new[] { Breed.Rigger }, PlaySetup.Default().Others(0));
        PlaySetup dread = PlaySetup.Default(7) with { Difficulty = Difficulty.Dread, Unit = UnitKind.Rover };
        string Run()
        {
            var x = new Expedition(dread);
            World w = x.At(0).World;
            foreach (Breed b in new[] { Breed.Rigger, Breed.Tick, Breed.Sentry }) Assert.Contains(w.Things, t => t.Breed == b);
            Assert.All(w.Things, t => Assert.True(MathUtil.Hypot(t.Position.X - x.At(0).Level.Spawn.X, t.Position.Y - x.At(0).Level.Spawn.Y) > 5));
            var from = w.Things.Select(t => t.Position).ToList();
            w.Run(20);
            foreach (Thing t in w.Things) Assert.True(double.IsFinite(t.Position.Length));
            Assert.True(w.Things.Where(t => t.Breed == Breed.Tick).Select(t => (t.Position - from[w.Things.ToList().IndexOf(t)]).Length).Average() > 1);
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
                if (t.State == ThingState.Duct) { last[i] = p; continue; }
                int c = (int)((p.Y - o) / g) * l.OpenN + (int)((p.X - o) / g);
                if (t.Breed.Mind == Mind.Swarm) // (hangs on the wall itself)
                    Assert.False(l.Terrain.Inside(p, q => q.Kind is "wall" or "door" or "barricade"), $"{t.Breed.Name} in a wall at {p} after {w.Time:F1} s, {t.State}");
                else Assert.True(l.Open[c], $"{t.Breed.Name} in a wall at {p} after {w.Time:F1} s, {t.State}");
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
