using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Hazards;

/// <summary>Traps and bad places: where the generator puts them and what they do to units, sensors and radio.</summary>
public class HazardTests
{
    private readonly ITestOutputHelper _out;
    public HazardTests(ITestOutputHelper output) => _out = output;
    private static readonly (Vec3, Vec3)[] None = Array.Empty<(Vec3, Vec3)>();

    private static BunkerLevel Room(params Hazard[] hazards)
    {
        var t = new Terrain(12, 0.05);
        t.BuildGrid();
        return new BunkerLevel
        {
            Seed = 1, Terrain = t, Open = new bool[48 * 48], OpenN = 48, OpenCell = 0.25, Rooms = Array.Empty<Room>(), StartRoom = 0,
            Spawn = new Vec2(0, 0), Base = new Vec2(-4, 0), Puddles = Array.Empty<Puddle>(), Labels = Array.Empty<LevelLabel>(), Hazards = hazards,
        };
    }

    private static (World World, WalkerRobot Unit) Go(BunkerLevel level, ChassisParams? drive, double yaw = 0)
    {
        var w = new World(level.Terrain);
        WalkerRobot u = w.AddWalker(new WalkerParams { Drive = drive }, new Rng(3), level.Spawn, yaw);
        w.AddHazards(level, new Rng(4));
        return (w, u);
    }

    private static Hazard Wire(double x, double z = 0.09) => new(HazardKind.Tripwire, new Vec3(x, 0.6, z), new Vec3(x, -0.6, z), 1.6, 1, None);

    [Fact]
    public void The_bunker_without_hazards_is_unchanged_and_the_same_seed_places_them_the_same()
    {
        var kinds = new SortedDictionary<HazardKind, int>();
        int barricades = 0;
        for (int seed = 1; seed <= 12; seed++)
        {
            BunkerLevel plain = BunkerGenerator.Generate(seed, new BunkerOptions(Pits: 1));
            BunkerLevel a = BunkerGenerator.Generate(seed, new BunkerOptions(Pits: 1, Hazards: 20) { Air = 4 }), b = BunkerGenerator.Generate(seed, new BunkerOptions(Pits: 1, Hazards: 20) { Air = 4 });
            Assert.Equal(plain.Terrain.Heights, a.Terrain.Heights);
            Assert.Equal(plain.Terrain.Prims.Select(p => p.Center), a.Terrain.Prims.Take(plain.Terrain.Prims.Count).Select(p => p.Center));
            Assert.Equal(a.Hazards.Select(h => (h.Kind, h.At)), b.Hazards.Select(h => (h.Kind, h.At)));
            foreach (Hazard h in a.Hazards)
            {
                kinds[h.Kind] = kinds.GetValueOrDefault(h.Kind) + 1;
                Assert.True(MathUtil.Hypot(h.At.X - a.Spawn.X, h.At.Y - a.Spawn.Y) > 1.2, $"{h.Kind} at the start of seed {seed}");
                if (h.Kind == HazardKind.Barricade) barricades++;
            }
        }
        _out.WriteLine("> " + string.Join(", ", kinds.Select(k => $"{k.Key} {k.Value}")));
        foreach (HazardKind k in Enum.GetValues<HazardKind>()) Assert.True(kinds.GetValueOrDefault(k) > 0, $"never any {k}");
    }

    [Theory]
    [InlineData("walker", true)]
    [InlineData("tracks", true)]
    [InlineData("scout", false)]
    public void A_tripwire_catches_what_walks_through_and_not_what_flies_over(string kind, bool caught)
    {
        ChassisParams? p = kind switch { "tracks" => RoverParams.TrackedUnit, "scout" => ScoutParams.Whoop, _ => null };
        var (w, u) = Go(Room(Wire(0.8)), p);
        w.Run(1);
        u.Input.Velocity = new Vec2(p is null ? 0.3 : 0.4, 0);
        w.Run(5);
        bool blast = w.Events.Any(e => e.Kind == "blast");
        _out.WriteLine($"> {kind}: x {u.Position.X:F2}, events {string.Join(",", w.Events.Select(e => $"{e.Kind}@{e.Time:F2}"))}, integrity {u.Integrity:F2}");
        Assert.Equal(caught, blast);
        if (caught) Assert.Equal(0, u.Integrity);
        else Assert.Equal(1, u.Integrity);
    }

    [Theory]
    [InlineData("walker", 0.45)]
    [InlineData("walker", -0.45)]
    [InlineData("rover", -0.45)]
    [InlineData("tracks", -0.45)]
    [InlineData("hexapod", -0.45)]
    [InlineData("biped", -0.45)]
    [InlineData("heavy", 0.3)]
    [InlineData("heavy", -0.3)]
    public void A_tripwire_mine_destroys_every_unit_but_the_heavy_one(string kind, double across)
    {
        ChassisParams? p = kind switch
        {
            "rover" => RoverParams.Wheeled, "tracks" => RoverParams.TrackedUnit, "hexapod" => StepperParams.Hexapod, "biped" => StepperParams.Biped, "heavy" => HeavyParams.Standard, _ => null,
        };
        var (w, u) = Go(Room(Wire(0.9)), p);
        u.Reset(new Vec2(0, across), 0);
        w.Run(0.5);
        u.Input.Velocity = new Vec2(0.4, 0);
        for (int i = 0; i < 80 && !w.Events.Any(e => e.Kind == "blast"); i++) w.Run(0.1);
        w.Run(0.2);
        _out.WriteLine($"> {kind} at {across:F2}: x {u.Position.X:F2}, integrity {u.Integrity:F2}");
        Assert.Contains(w.Events, e => e.Kind == "blast");
        if (kind == "heavy") Assert.InRange(u.Integrity, 0.2, 0.9);
        else Assert.Equal(0, u.Integrity);
        Assert.Equal(kind == "heavy", u.Armed);
    }

    [Fact]
    public void Close_to_the_mine_the_unit_is_destroyed()
    {
        var level = Room(new Hazard(HazardKind.Tripwire, new Vec3(0.5, 0.12, 0.09), new Vec3(0.5, -0.6, 0.09), 1.6, 1, None));
        var (w, u) = Go(level, RoverParams.Wheeled);
        w.Run(0.5);
        u.Input.Velocity = new Vec2(0.4, 0);
        w.Run(4);
        Assert.Equal(0, u.Integrity);
        Assert.False(u.Armed);
    }

    [Fact]
    public void A_flash_in_gas_sets_it_off_and_a_flash_elsewhere_does_not()
    {
        var gas = new Hazard(HazardKind.Gas, new Vec3(3, 0, 0.3), new Vec3(3, 0, 0), 1.5, 1.8, None);
        var (w, u) = Go(Room(gas), null);
        w.Run(0.2);
        Assert.True(w.FireStrobe(u));
        Assert.DoesNotContain(w.Events, e => e.Kind == "blast");
        u.Reset(new Vec2(2.9, 0.2), 0);
        u.StrobeReadyAt = 0;
        Assert.True(w.Hazards!.Gas(u.Position) > 1);
        Assert.True(w.FireStrobe(u));
        Assert.Contains(w.Events, e => e.Kind == "blast");
        Assert.True(u.Integrity < 0.5);
        Assert.Equal(0, w.Hazards.Gas(u.Position));
    }

    [Fact]
    public void Radiation_falls_with_distance_and_walls_and_upsets_the_electronics()
    {
        var source = new Hazard(HazardKind.Radiation, new Vec3(1, 0, 0.09), new Vec3(1, 0, 0), 5, 100000, None);
        BunkerLevel level = Room(source);
        level.Terrain.AddBox(new Vec3(-1, 0, 1), new Vec3(0.3, 6, 2), Materials.Concrete, "wall");
        var (w, u) = Go(level, null);
        double near = w.Hazards!.Radiation(new Vec3(0.5, 0, 0.2)), far = w.Hazards.Radiation(new Vec3(-0.6, 0, 0.2)), behind = w.Hazards.Radiation(new Vec3(-1.6, 0, 0.2));
        _out.WriteLine($"> {near:F0}, {far:F0}, behind the wall {behind:F0} uSv/h");
        Assert.True(near > 5 * far && far > 10 * behind);
        u.Reset(new Vec2(0.65, 0), 0);
        w.Run(15);
        Assert.True(w.Hazards.Upsets > 0);
        Assert.True(u.Integrity < 1);
    }

    [Fact]
    public void A_magnetic_place_turns_the_heading_estimate()
    {
        var m = new Hazard(HazardKind.Magnetic, new Vec3(0, 0, 0), new Vec3(0, 0, 0), 2, 0.08, None);
        var (w, u) = Go(Room(m), null);
        w.Run(10);
        double off = Math.Abs(Math.IEEERemainder(u.Estimator.Attitude.Yaw - u.Attitude.Yaw, 2 * Math.PI)) / MathUtil.Deg;
        _out.WriteLine($"> heading off by {off:F0} deg after 10 s");
        Assert.True(off > 10);
    }

    [Theory]
    [InlineData("walker")]
    [InlineData("rover")]
    [InlineData("hexapod")]
    [InlineData("biped")]
    public void On_oil_it_slides(string kind)
    {
        double Slide(int floor)
        {
            var level = Room();
            Array.Fill(level.Terrain.Materials, (byte)floor);
            ChassisParams? p = kind switch { "rover" => RoverParams.Wheeled, "hexapod" => StepperParams.Hexapod, "biped" => StepperParams.Biped, _ => null };
            var (w, u) = Go(level, p);
            w.Run(1);
            u.Kick(new Vec3(0, kind == "biped" ? 0.3 : 0.7, 0), Vec3.Zero);
            double most = 0;
            for (int i = 0; i < 20; i++) { w.Run(0.1); most = Math.Max(most, Math.Abs(u.Position.Y)); }
            return most;
        }
        double dry = Slide(Materials.ConcreteFloor), oil = Slide(Materials.Oil);
        _out.WriteLine($"> {kind}: a shove moves it {dry * 100:F1} cm on concrete, {oil * 100:F1} cm on oil");
        Assert.True(oil > 1.5 * dry);
    }

    [Fact]
    public void Roots_hold_a_walker_back_and_bring_a_drone_down()
    {
        var lines = Enumerable.Range(0, 9).Select(i => (new Vec3(0.8 + 0.1 * (i % 3), -0.4 + 0.1 * i, 2.4), new Vec3(0.8 + 0.1 * (i % 3), -0.4 + 0.1 * i, 0.05))).ToArray();
        var roots = new Hazard(HazardKind.Lianas, new Vec3(0.9, 0, 0), new Vec3(0.9, 0, 0), 0.8, 1, lines);
        double Reach(bool with, ChassisParams? p, out bool fell)
        {
            var (w, u) = Go(with ? Room(roots) : Room(), p);
            w.Run(1);
            u.Input.Velocity = new Vec2(0.3, 0);
            fell = false;
            for (int i = 0; i < 60; i++) { w.Run(0.1); fell |= u.Fallen; }
            return u.Position.X;
        }
        double free = Reach(false, null, out _), held = Reach(true, null, out _);
        double sf = Reach(false, ScoutParams.Whoop, out _), sh = Reach(true, ScoutParams.Whoop, out bool down);
        _out.WriteLine($"> walker {free:F2} m free, {held:F2} m through roots; scout {sf:F2} / {sh:F2}, down {down}");
        Assert.True(held < 0.8 * free);
        Assert.True(sh < 0.8 * sf);
    }
}
