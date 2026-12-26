using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;

using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Hazards;

/// <summary>Pieces of the ceiling and lengths of duct that come down (<see cref="World.AddFalls"/>).</summary>
public class FallTests
{
    private readonly ITestOutputHelper _out;
    public FallTests(ITestOutputHelper o) => _out = o;

    private static (World World, BunkerLevel Level, WalkerRobot Unit) Bunker(int seed, int rng = 5)
    {
        BunkerLevel level = BunkerGenerator.Generate(seed, new BunkerOptions { Dressing = 1 }).Keep();
        var w = new World(level.Terrain);
        w.AddFixtures(level);
        w.AddFalls(new Rng(rng), new[] { new Vec3(level.Spawn.X, level.Spawn.Y, 0) });
        Room far = level.Rooms.OrderByDescending(r => (r.Center - level.Spawn).Length).First();
        WalkerRobot u = w.AddWalker(UnitKind.Rover.Design!, new Rng(3), level.NearestOpen(far.Center), 0);
        return (w, level, u);
    }

    private static void Run(World w, double seconds) { for (double end = w.Time + seconds; w.Time < end;) w.Step(); }

    [Theory]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(21)]
    public void What_comes_down_lies_there_and_never_shuts_a_way(int seed)
    {
        var (w, level, u) = Bunker(seed);
        int prims = level.Terrain.Prims.Count, events = 0;
        var could = level.Rooms.Where(level.CanWalkIn).ToHashSet();
        var rng = new Rng(77);
        int asked = 0;
        for (int i = 0; i < 14; i++) if (w.Loosen(rng)) asked++;
        Run(w, 2.6);
        events = w.Events.Count(e => e.Kind is "ceiling_fall" or "duct_fall");
        _out.WriteLine($"> seed {seed}: {asked} loosened, {w.Falls.Count} came down, {w.Falls.Count(f => f.Duct >= 0)} ducts, {level.Terrain.Prims.Count - prims} new solids");
        Assert.InRange(w.Falls.Count, 3, 14);
        Assert.Equal(w.Falls.Count, events);
        Assert.Equal(asked, w.Events.Count(e => e.Kind == "crack"));
        // every room can still be driven to, by something 0.5 m wide
        foreach (Room r in level.Rooms) Assert.True(!could.Contains(r) || level.CanWalkIn(r), $"room at {r.Center} is shut off");

        // the next run finds it as it was left
        FloorState kept = w.Keep(0);
        var solids = level.Terrain.Prims.Where(p => p.Center.Z > -5).Select(p => (p.Kind, Math.Round(p.Center.X, 6), Math.Round(p.Center.Y, 6), Math.Round(p.Center.Z, 6))).ToList();
        BunkerLevel again = BunkerGenerator.Generate(seed, new BunkerOptions { Dressing = 1 }).Keep();
        var next = new World(again.Terrain);
        next.AddFixtures(again);
        next.Recall(kept, new LeftBelow.Sim.Radio.LinkParams(), new Rng(1), again);
        Assert.Equal(w.Falls.Count, next.Falls.Count);
        Assert.Equal(solids.OrderBy(s => s), again.Terrain.Prims.Where(p => p.Center.Z > -5).Select(p => (p.Kind, Math.Round(p.Center.X, 6), Math.Round(p.Center.Y, 6), Math.Round(p.Center.Z, 6))).OrderBy(s => s));
    }

    [Fact]
    public void Who_is_right_under_it_is_hurt_and_can_still_drive_away()
    {
        int hit = 0, near = 0;
        foreach (int seed in new[] { 3, 8, 21, 30 })
            for (int k = 0; k < 6; k++)
            {
                var (w, _, u) = Bunker(seed, 40 + k);
                Run(w, 0.5);
                double was = u.Integrity;
                if (!w.Loosen(new Rng(900 + k))) continue;
                Run(w, 2.6);
                Fall f = Assert.Single(w.Falls);
                double away = MathUtil.Hypot(f.X - u.Position.X, f.Y - u.Position.Y);
                if (u.Integrity < was) hit++; else near++;
                if (f.Duct < 0 && away < 0.3) Assert.True(u.Integrity < was - 0.1, $"seed {seed}: right under it ({away:F2} m) and not a scratch");
                if (away > 1.6) Assert.Equal(was, u.Integrity, 6);
                Assert.True(u.Integrity > 0, "one piece of concrete is not the end of a rover");
                Vec3 from = u.Position;
                double best = 0;
                foreach (double drive in new[] { 1.0, -1.0 })
                {
                    u.Input.Velocity = new Vec2(0.4 * drive, 0);
                    Run(w, 2);
                    best = Math.Max(best, (u.Position - from).Length);
                }
                if (u.Integrity < was) Assert.True(best > 0.1, $"seed {seed}/{k}: stuck under it");
            }
        _out.WriteLine($"> {hit} were hit, {near} were not");
        Assert.True(hit >= 2 && near >= 8, $"{hit} hit, {near} not");
    }

    [Fact]
    public void An_explosion_or_long_shooting_brings_down_far_more_than_time_does()
    {
        // (what is asked is how likely it is, so it is counted over many bunkers' worth of dice)
        double PerMinute(double shake) => 60 * (1 / World.FallEvery + World.FallPerShake * shake);
        double quiet = PerMinute(0), blast = PerMinute(World.ShakeOfBlast);
        double shots = 0;
        for (int i = 0; i < 40; i++) shots = shots * Math.Exp(-0.5 / World.ShakeFades) + World.ShakeOfShot; // twenty seconds of it
        _out.WriteLine($"> per minute: quiet {quiet:F3}, after a blast {blast:F2}, after 20 s of shooting {PerMinute(shots):F2}");
        Assert.True(blast > 15 * quiet && PerMinute(shots) > 10 * quiet);

        int Fell(bool shaken)
        {
            int n = 0;
            for (int k = 0; k < 6; k++)
            {
                var (w, level, u) = Bunker(8, 200 + k);
                if (shaken) w.Blast(u.Position + new Vec3(0, 0, 1) + new Vec3(4, 0, 0), 1, 0);
                Assert.Equal(shaken, w.Shaken > 1);
                Run(w, 25);
                n += w.Falls.Count;
            }
            return n;
        }
        int still = Fell(false), after = Fell(true);
        _out.WriteLine($"> in 25 s: {still} by themselves, {after} after an explosion (6 bunkers)");
        Assert.True(after >= 2 && after > still);
    }
}
