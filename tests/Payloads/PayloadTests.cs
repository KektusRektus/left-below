using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Radio;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Robots.Locomotion;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Payloads;

/// <summary>Small instruments and what a unit drops, throws and fires.</summary>
public class PayloadTests
{
    private readonly ITestOutputHelper _out;
    public PayloadTests(ITestOutputHelper output) => _out = output;
    private static readonly (Vec3, Vec3)[] NoLines = Array.Empty<(Vec3, Vec3)>();
    private static readonly Loadout All = new() { Instruments = InstrumentParams.All.Select(i => i.Kind).ToArray() };

    internal static BunkerLevel Room(params Hazard[] hazards)
    {
        var t = new Terrain(12, 0.05);
        t.BuildGrid();
        var open = new bool[48 * 48];
        Array.Fill(open, true);
        return new BunkerLevel
        {
            Seed = 1, Terrain = t, Open = open, OpenN = 48, OpenCell = 0.25, Rooms = new[] { new Room(0, 0, new Vec2(-3, -3), 4, 4, true), new Room(1, 0, new Vec2(3, -3), 4, 4, true), new Room(0, 1, new Vec2(-3, 3), 4, 4, true), new Room(1, 1, new Vec2(3, 3), 4, 4, true) }, StartRoom = 0,
            Spawn = new Vec2(0, 0), Base = new Vec2(-4, 0), Puddles = Array.Empty<Puddle>(), Labels = Array.Empty<LevelLabel>(), Hazards = hazards,
        };
    }

    /// <summary>A unit looking along +x with a base station that hears it.</summary>
    private static (World W, WalkerRobot U, BaseStation B) Go(BunkerLevel level, Loadout l, ShotgunParams? gun = null, ChassisParams? drive = null)
    {
        var w = new World(level.Terrain);
        WalkerRobot u = w.AddWalker((drive is null ? new WalkerParams() : LeftBelow.Sim.Play.UnitKind.Mounted(drive, 2, 0.07)) with { Loadout = l, Shotgun = gun }, new Rng(3), level.Spawn, 0, instrumentRng: new Rng(12));
        w.AddHazards(level, new Rng(4));
        var b = new BaseStation(new BaseStationParams(), new MapBounds(level.Terrain.Origin, level.Terrain.Size));
        RadioLink radio = w.FitRadio(u, new LinkParams(), new Rng(8), level.Base);
        radio.Delivered = b.Receive;
        return (w, u, b);
    }

    private static Hazard At(HazardKind k, double x, double y, double radius, double strength) =>
        new(k, new Vec3(x, y, 0.1), new Vec3(x, y, 0), radius, strength, NoLines);

    [Fact]
    public void Every_reading_reaches_the_base_and_costs_little_airtime()
    {
        var (w, u, b) = Go(Room(), All);
        w.Run(4);
        InstrumentLog i = b.Instruments;
        _out.WriteLine($"> {i.Received} packets, {i.Counts} cps, {i.Temperature:F1} C, {i.Humidity:F0} %, {i.Pressure:F0} hPa, gas {i.Gas:F1}, {i.Magnetic:F0} uT, {i.SoundLevel:F0} dB, {u.Instruments!.Power:F2} W");
        Assert.True(i.Received > 30);
        Assert.True(double.IsPositiveInfinity(i.Sonar!.Value) && double.IsPositiveInfinity(i.Rangefinder!.Value)); // an empty hall
        Assert.InRange(i.Temperature!.Value, 8, 10);
        Assert.InRange(i.Magnetic!.Value, 44, 52);
        Assert.InRange(i.Gas!.Value, 0, 5);
        Assert.Equal(Instruments.ThermalWidth * Instruments.ThermalHeight, i.Thermal!.Length);
        Assert.Empty(i.Warnings());
        Assert.NotNull(i.Dose);
    }

    [Fact]
    public void The_same_seed_gives_the_same_readings()
    {
        string Run()
        {
            var (w, _, b) = Go(Room(), All);
            w.AddThing(Room(), new Rng(5), new Vec2(3, 1));
            w.Run(2);
            InstrumentLog i = b.Instruments;
            return FormattableString.Invariant($"{i.Counts:R} {i.Temperature:R} {i.Magnetic:R} {i.SoundLevel:R} {i.Thermal!.Sum():R} {i.Marks.Count}");
        }
        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void Range_sensors_measure_a_wall_and_only_the_sonar_finds_a_wire()
    {
        BunkerLevel level = Room(new Hazard(HazardKind.Tripwire, new Vec3(0.8, 0.6, 0.12), new Vec3(0.8, -0.6, 0.12), 1.6, 1, NoLines));
        level.Terrain.AddBox(new Vec3(3, 0, 1), new Vec3(0.2, 6, 2), Materials.Concrete, "wall");
        var (w, u, b) = Go(level, All);
        w.Run(1.5);
        double sonar = b.Instruments.Sonar!.Value, finder = b.Instruments.Rangefinder!.Value, nose = u.Position.X + 0.15;
        _out.WriteLine($"> sonar {sonar:F2}, rangefinder {finder:F2}, nose at {nose:F2}");
        Assert.InRange(finder, 2.9 - nose - 0.12, 2.9 - nose + 0.12);
        Assert.InRange(sonar, 0.8 - nose - 0.1, 0.8 - nose + 0.15);
    }

    [Theory]
    [InlineData("Rover")]
    [InlineData("Tracks")]
    [InlineData("Hexapod")]
    [InlineData("Biped")]
    public void The_sonar_does_not_take_the_floor_for_something_ahead(string unit)
    {
        var d = Array.Find(LeftBelow.Sim.Play.UnitKind.All, u => u.Name == unit)!.Design!;
        var (w, _, b) = Go(Room(), All, null, d.Chassis);
        w.Run(1);
        Assert.True(b.Instruments.Sonar > 1.5, $"{unit}: {b.Instruments.Sonar}");
    }

    [Fact]
    public void Bad_places_show_on_the_instruments_and_stay_on_the_map()
    {
        var (w, _, b) = Go(Room(At(HazardKind.Gas, 0.3, 0, 1.5, 1.2), At(HazardKind.Radiation, 0.8, 0, 5, 20000), At(HazardKind.Magnetic, 0, 0, 2, 0.08)), All);
        w.Run(12);
        InstrumentLog i = b.Instruments;
        _out.WriteLine($"> gas {i.Gas:F0} %, dose {i.Dose:F0}, field {i.Magnetic:F0}; {string.Join(" | ", i.Warnings())}");
        Assert.True(i.Gas > 50 && i.Dose > 500 && i.Magnetic > 75);
        foreach (MarkKind k in new[] { MarkKind.Gas, MarkKind.Dose, MarkKind.Magnetic }) Assert.Contains(i.Marks, m => m.Kind == k);
        Assert.NotEmpty(i.Warnings());
    }

    [Fact]
    public void Radar_and_microphones_point_at_a_moving_creature_behind_a_thin_wall()
    {
        BunkerLevel level = Room();
        level.Terrain.AddBox(new Vec3(1.5, 0, 1), new Vec3(0.08, 6, 2), Materials.Concrete, "wall");
        var (w, _, b) = Go(level, All);
        Thing th = w.AddThing(level, new Rng(5), new Vec2(3, 1))!;
        int radar = 0, sound = 0, good = 0;
        for (int i = 0; i < 80; i++)
        {
            w.Run(0.1);
            foreach (Mark m in b.Instruments.Marks)
            {
                if (m.Time < w.Time - 0.12) continue;
                if (m.Kind == MarkKind.Sound) sound++;
                if (m.Kind != MarkKind.Radar) continue;
                radar++;
                if (MathUtil.Hypot(m.Point.X - th.Position.X, m.Point.Y - th.Position.Y) < 0.8) good++;
            }
        }
        _out.WriteLine($"> radar {radar} ({good} on it), sounds {sound}, thing at {th.Position.X:F1} {th.Position.Y:F1} {th.State}");
        Assert.True(radar > 5 && good > 0.8 * radar);
        Assert.True(sound > 3);
    }

    [Fact]
    public void The_thermal_camera_shows_a_creature_colder_than_the_room()
    {
        BunkerLevel level = Room();
        var (w, _, b) = Go(level, All);
        w.AddThing(level, new Rng(5), new Vec2(1.8, 0));
        w.Run(0.6);
        Assert.True(b.Instruments.Thermal!.Min() < Instruments.Ambient - 2.5);
    }

    [Fact]
    public void A_decoy_draws_a_creature_and_runs_out()
    {
        BunkerLevel level = Room();
        double Near(bool drop)
        {
            var (w, u, _) = Go(level, new Loadout { Decoys = 1 });
            u.Reset(new Vec2(-1, 0), 0);
            if (drop) { Assert.True(w.DropDecoy(u)); Assert.False(w.DropDecoy(u)); }
            u.Reset(new Vec2(-5, -5), 0);
            Thing th = w.AddThing(level, new Rng(5), new Vec2(3, 1))!;
            double best = 99;
            for (int i = 0; i < 40; i++) { w.Run(0.5); best = Math.Min(best, MathUtil.Hypot(th.Position.X + 1, th.Position.Y)); }
            return best;
        }
        double with = Near(true);
        _out.WriteLine($"> nearest to the decoy {with:F2} m, without one {Near(false):F2} m");
        Assert.True(with < 1.2);
    }

    [Fact]
    public void A_directional_mine_kills_what_comes_before_it_and_not_behind()
    {
        foreach (bool front in new[] { true, false })
        {
            BunkerLevel level = Room();
            var (w, u, _) = Go(level, new Loadout { Mines = 1 });
            w.Run(0.3);
            Assert.True(w.SetClaymore(u));
            u.Reset(new Vec2(-5, -5), 0);
            if (front)
            {
                // before it is live nothing happens, whatever stands there
                var (early, eu, _) = Go(level, new Loadout { Mines = 1 });
                early.Run(0.3);
                early.SetClaymore(eu);
                early.AddThing(level, new Rng(5), new Vec2(1.0, 0));
                early.Run(World.ClaymoreDelay - 1);
                Assert.False(early.Claymores[0].Spent);
            }
            w.Run(World.ClaymoreDelay + 0.1);
            Thing th = w.AddThing(level, new Rng(5), new Vec2(front ? 1.6 : -1.6, 0))!;
            for (int i = 0; i < 20 && !w.Claymores[0].Spent; i++)
            {
                w.Run(0.1);
                if (!front && th.Position.X > -0.3) break; // it wandered to the front side
            }
            if (front) Assert.True(th.Dead);
            else Assert.False(w.Claymores[0].Spent);
        }
    }

    [Fact]
    public void The_flamethrower_burns_once_and_sets_gas_off()
    {
        BunkerLevel level = Room();
        var (w, u, _) = Go(level, new Loadout { Flamer = new FlamerParams() });
        Thing th = w.AddThing(level, new Rng(5), new Vec2(1.7, 0))!;
        w.Run(0.1);
        Assert.True(w.LightFlamer(u));
        w.Run(0.5);
        Assert.True(th.Dead);
        w.Run(3);
        Assert.False(w.LightFlamer(u));

        var (w2, u2, _) = Go(Room(At(HazardKind.Gas, 0.6, 0, 1.2, 1.8)), new Loadout { Flamer = new FlamerParams() });
        w2.Run(0.2);
        w2.LightFlamer(u2);
        w2.Run(0.3);
        Assert.Contains(w2.Events, e => e.Kind == "blast");
        Assert.True(u2.Integrity < 1);
    }

    [Fact]
    public void The_turret_watches_only_when_on_and_puts_a_creature_down()
    {
        BunkerLevel level = Room();
        foreach (bool on in new[] { true, false })
        {
            var (w, u, _) = Go(level, new Loadout { Turret = new TurretParams() });
            Thing th = w.AddThing(level, new Rng(5), new Vec2(0, 2.5))!;
            if (on) w.SwitchTurret(u);
            w.Run(6);
            _out.WriteLine($"> on {on}: rounds {u.Turret!.Rounds}, dead {th.Dead}, fallen {u.Fallen}");
            Assert.Equal(on, u.Turret.Rounds < 24);
            Assert.False(u.Fallen);
            if (on) Assert.True(th.Dead || MathUtil.Hypot(th.Position.X, th.Position.Y) > 3);
        }
    }

    /// <summary>Patrik: about one magazine for two stalkers.</summary>
    [Fact]
    public void A_magazine_is_good_for_about_two_stalkers()
    {
        int rounds = 0, killed = 0;
        for (int seed = 1; seed <= 12; seed++)
        {
            BunkerLevel level = Room();
            var (w, u, _) = Go(level, new Loadout { Turret = new TurretParams { Rounds = 500 } });
            w.SwitchTurret(u);
            for (int k = 0; k < 2; k++)
            {
                Thing th = w.AddThing(level, new Rng(100 * seed + k), new Vec2(k == 0 ? 3.0 : -2.5, 0.8))!;
                for (int i = 0; i < 200 && !th.Dead; i++) w.Run(0.1);
                if (th.Dead) killed++;
            }
            rounds += 500 - u.Turret!.Rounds;
        }
        double each = rounds / (double)killed;
        _out.WriteLine($"> {killed} stalkers with {rounds} rounds: {each:F1} each");
        Assert.InRange(each, 10, 14.5);
    }

    [Fact]
    public void The_siren_keeps_creatures_away_and_drains_the_battery()
    {
        BunkerLevel level = Room();
        double Nearest(bool on, out double wh)
        {
            var (w, u, _) = Go(level, new Loadout { Siren = new SirenParams() });
            Thing th = w.AddThing(level, new Rng(5), new Vec2(2.5, 0.5))!;
            w.Run(0.5);
            if (on) w.SwitchSiren(u);
            double soc = u.Battery.Soc;
            w.Run(15);
            wh = soc - u.Battery.Soc;
            return MathUtil.Hypot(th.Position.X, th.Position.Y);
        }
        double with = Nearest(true, out double a), without = Nearest(false, out double c);
        _out.WriteLine($"> {with:F1} m away with it, {without:F1} m without; battery {a * 100:F2} / {c * 100:F2} %");
        Assert.True(with > without + 1);
        Assert.True(a > 1.5 * c);
    }

    [Fact]
    public void The_autoloader_fires_again_after_it_has_loaded()
    {
        var (w, u, _) = Go(Room(), new Loadout(), ShotgunParams.Autoloader);
        w.Run(0.2);
        Assert.NotNull(w.FireShotgun(u));
        w.Run(0.5);
        Assert.Null(w.FireShotgun(u)); // still loading
        w.Run(1.3);
        Assert.NotNull(w.FireShotgun(u));
        Assert.Equal(3, u.Gun!.Shells);
    }

    [Fact]
    public void A_unit_without_payloads_can_do_none_of_it()
    {
        var (w, u, b) = Go(Room(), new Loadout());
        w.Run(0.5);
        Assert.False(w.DropDecoy(u) || w.SetClaymore(u) || w.LightFlamer(u) || w.SwitchSiren(u) || w.SwitchTurret(u));
        Assert.Null(u.Instruments);
        Assert.Equal(0, b.Instruments.Received);
        Assert.Equal(0, new Loadout().Mass);
    }
}
