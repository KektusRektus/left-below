using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Radio;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Sensors;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Robots;

/// <summary>PgUp / PgDn: the camera, the sensors that look ahead and the weapons on the hull go up and down together.</summary>
public class TiltTests
{
    private const double Deg = MathUtil.Deg;
    private readonly ITestOutputHelper _out;
    public TiltTests(ITestOutputHelper output) => _out = output;

    /// <summary>A tracked unit on an open floor with a ceiling at 2.4 m.</summary>
    private static (World W, WalkerRobot U, List<object> Got, BunkerLevel L) Go(Loadout l, bool gun = true, bool camera = true)
    {
        var t = new Terrain(12, 0.05);
        t.BuildGrid();
        t.AddBox(new Vec3(5, 0, 1.2), new Vec3(0.2, 12, 2.4), Materials.Concrete, "wall");
        var open = new bool[48 * 48];
        Array.Fill(open, true);
        var level = new BunkerLevel
        {
            Seed = 1, Terrain = t, Open = open, OpenN = 48, OpenCell = 0.25, Rooms = new[] { new Room(0, 0, new Vec2(-3, -3), 4, 4, true), new Room(1, 0, new Vec2(3, -3), 4, 4, true) }, StartRoom = 0,
            Spawn = new Vec2(0, 0), Base = new Vec2(-4, 0), Puddles = Array.Empty<Puddle>(), Labels = Array.Empty<LevelLabel>(), Hazards = Array.Empty<Hazard>(),
        };
        var w = new World(t);
        WalkerParams p = UnitKind.All.First(k => k.Name.Contains("Track", StringComparison.OrdinalIgnoreCase)).Design! with { Loadout = l, Shotgun = gun ? ShotgunParams.Autoloader : null };
        WalkerRobot u = w.AddWalker(p, new Rng(3), level.Spawn, 0, tofRng: new Rng(4), cameraRng: camera ? new Rng(5) : null, instrumentRng: new Rng(6));
        var got = new List<object>();
        w.FitRadio(u, new LinkParams(), new Rng(8), level.Base).Delivered = (k, _) => got.Add(k);
        // (once it stands on the floor, or it would stand on this)
        t.AddBox(new Vec3(0, 0, 2.5), new Vec3(12, 12, 0.2), Materials.Concrete, "ceiling");
        w.Run(0.6);
        return (w, u, got, level);
    }

    private static void Tilt(IRobot u, double deg) =>
        u.Configure(u.Modules is { Camera: { } c } m ? m with { Camera = c with { Tilt = deg * Deg } } : new ModuleSettings { Tilt = deg * Deg });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_sensors_go_up_and_down_with_the_camera_and_without_one(bool camera)
    {
        var (w, u, _, _) = Go(new Loadout { Instruments = new[] { InstrumentKind.Rangefinder, InstrumentKind.Sonar, InstrumentKind.Thermal } }, camera: camera);
        double floor = u.Position.Z + u.Params.Tof.Position.Z;
        double Range(double deg)
        {
            Tilt(u, deg);
            Assert.Equal(deg * Deg, u.Tilt, 9);
            Assert.Equal(camera, u.Modules.Tilt is null);
            w.Run(0.5);
            Assert.Equal(u.Params.Tof.Depression - deg * Deg, u.Tof!.Last!.Depression, 9);
            var packets = new List<InstrumentPacket>();
            u.Radio!.Delivered = (k, _) => { if (k is InstrumentPacket i) packets.Add(i); };
            w.Run(0.6);
            Assert.All(packets, i => Assert.Equal(deg * Deg, i.Tilt, 9));
            return packets.Last(i => i.Rangefinder is not null).Rangefinder!.Value;
        }
        // the wall ahead, the ceiling, the floor
        Assert.InRange(Range(0), 4.5, 5.0);
        Assert.InRange(Range(60), (2.4 - floor) / Math.Sin(60 * Deg) - 0.12, (2.4 - floor) / Math.Sin(60 * Deg) + 0.12);
        Assert.InRange(Range(-45), 0.5 * floor, 2.2 * floor);
        // a setting of the head comes back from a save
        Tilt(u, 30);
        var (_, again, _, _) = Go(new Loadout(), camera: camera);
        again.Configure(u.Modules);
        Assert.Equal(30 * Deg, again.Tilt, 9);
    }

    /// <summary>What hangs under the ceiling: too high for a gun that looks straight ahead, and dead once the unit aims at it.</summary>
    [Theory]
    [InlineData("gun")]
    [InlineData("flamer")]
    public void A_tracked_unit_gets_the_rigger_off_the_ceiling(string with)
    {
        foreach (bool up in new[] { false, true })
        {
            var (w, u, _, level) = Go(new Loadout { Flamer = with == "flamer" ? new FlamerParams { Range = 2.6 } : null }, gun: with == "gun");
            double far = with == "gun" ? 2.3 : 1.35;
            Thing t = w.AddThing(level, new Rng(5), new Vec2(far, 0), new ThingParams { Breed = Breed.Rigger })!;
            w.Run(0.3);
            Assert.True(t.Position.Z > 2, $"it hangs at {t.Position.Z:F2} m");
            Vec3 d = t.Position - (u.Position + u.Params.Tof.Position);
            double need = Math.Atan2(d.Z, MathUtil.Hypot(d.X, d.Y)) / Deg;
            // the nearest the keys can bring it to
            if (up) Tilt(u, Math.Clamp(5 * Math.Round(need / 5), -60, 60));
            w.Run(0.1);
            if (with == "gun") w.FireShotgun(u);
            else { Assert.True(w.LightFlamer(u)); w.Run(2); }
            _out.WriteLine($"> {with}: {need:F0}° up to it, tilted {u.Tilt / Deg:F0}°, health {t.Health:F0}");
            Assert.Equal(up, t.Dead || t.Health < 70);
            // (it runs from the fire, more dead than alive)
            if (up) Assert.True(t.Health < 20);
        }
    }

    /// <summary>A map made with the head up is still where it belongs.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(60)]
    public void The_base_puts_what_a_tilted_sensor_saw_where_it_is(double deg)
    {
        var (w, u, _, _) = Go(new Loadout());
        Tilt(u, deg);
        w.Run(0.3);
        TofFrame f = u.Tof!.Last!;
        TofPacket p = f.ToPacket(0, null, null);
        int seen = 0;
        for (int i = 0; i < f.Zones * f.Zones; i++)
        {
            if (f.Valid[i] == 0) continue;
            Vec3 truth = new(f.TrueHits[3 * i], f.TrueHits[3 * i + 1], f.TrueHits[3 * i + 2]);
            Vec3 there = f.TrueOrigin + Mat3.FromQuat(f.TrueAttitude) * TofGeometry.ZoneDirection(f.Zones, f.FieldOfView, p.Depression, i / f.Zones, i % f.Zones) * f.Ranges[i];
            Assert.InRange((there - truth).Length, 0, 0.35);
            seen++;
        }
        Assert.True(seen > 3, $"{seen} zones");
    }

    [Fact]
    public void The_sights_follow_the_tilt()
    {
        WalkerParams p = new() { Loadout = new Loadout { Launcher = new LauncherParams(), Flamer = new FlamerParams() }, Shotgun = new ShotgunParams() };
        List<Aim> level = Aim.Of(p), up = Aim.Of(p, 30 * Deg);
        for (int i = 0; i < level.Count; i++)
        {
            Vec3 a = level[i].At - p.Tof.Position, b = up[i].At - p.Tof.Position;
            Assert.InRange(Math.Atan2(b.Z, b.X) - Math.Atan2(a.Z, a.X), 27 * Deg, 33 * Deg);
        }
    }
}
