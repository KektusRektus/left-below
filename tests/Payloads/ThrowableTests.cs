using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Radio;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Payloads;

/// <summary>Flashbangs, grenades, the sounder, the utility pack.</summary>
public class ThrowableTests
{
    private readonly ITestOutputHelper _out;
    public ThrowableTests(ITestOutputHelper output) => _out = output;

    /// <summary>A hall 12 m across; with <paramref name="wall"/>, a wall across x = that.</summary>
    private static (World W, WalkerRobot U, BaseStation B, BunkerLevel L) Go(Loadout l, double? wall = null)
    {
        var t = new Terrain(12, 0.05);
        t.BuildGrid();
        if (wall is double x) t.AddBox(new Vec3(x, 0, 1), new Vec3(0.2, 8, 2), Materials.Concrete, "wall");
        var open = new bool[48 * 48];
        Array.Fill(open, true);
        var level = new BunkerLevel
        {
            Seed = 1, Terrain = t, Open = open, OpenN = 48, OpenCell = 0.25, Rooms = new[] { new Room(0, 0, new Vec2(-3, -3), 4, 4, true), new Room(1, 0, new Vec2(3, -3), 4, 4, true) }, StartRoom = 0,
            Spawn = new Vec2(0, 0), Base = new Vec2(-4, 0), Puddles = Array.Empty<Puddle>(), Labels = Array.Empty<LevelLabel>(), Hazards = Array.Empty<Hazard>(),
        };
        var w = new World(t);
        WalkerRobot u = w.AddWalker(new WalkerParams { Loadout = l, Shotgun = null }, new Rng(3), level.Spawn, 0);
        var b = new BaseStation(new BaseStationParams(), new MapBounds(t.Origin, t.Size));
        w.FitRadio(u, new LinkParams(), new Rng(8), level.Base).Delivered = b.Receive;
        w.Run(0.5);
        return (w, u, b, level);
    }

    /// <summary>What the terminal draws over the picture is where the camera has it, however the camera is turned.</summary>
    [Fact]
    public void The_sights_are_where_the_camera_has_what_the_gun_hits()
    {
        var p = new WalkerParams { Loadout = new Loadout { Launcher = new LauncherParams(), Flamer = new FlamerParams() }, Shotgun = new ShotgunParams() };
        List<Aim> aims = Aim.Of(p);
        Assert.Equal(new[] { "GUN", "GRENADE", "FLAMER" }, aims.Select(a => a.Weapon));
        foreach (double down in new[] { 0.35, 0, -0.4 })
        {
            CameraPacket c = Still(p.Tof.Position, down);
            foreach (Aim a in aims)
            {
                Vec2 at = c.Place(a.At)!.Value;
                // the ray of that pixel, as CameraSensor casts it
                double th = Math.Tan(c.HorizontalFov / 2), tv = th * c.ThumbHeight / c.ThumbWidth, cd = Math.Cos(down), sd = Math.Sin(down);
                Vec3 dc = new Vec3(1, -(at.X * 2 - 1) * th, -(at.Y * 2 - 1) * tv).Normalized();
                Vec3 ray = new(dc.X * cd + dc.Z * sd, dc.Y, -dc.X * sd + dc.Z * cd), to = (a.At - p.Tof.Position).Normalized();
                Assert.InRange(Vec3.Dot(ray, to), 1 - 1e-9, 1 + 1e-9);
            }
        }
        Assert.Null(Still(p.Tof.Position, 0).Place(new Vec3(-1, 0, 0)));
        // a gun without anything on the hull has none
        Assert.Empty(Aim.Of(new WalkerParams { Shotgun = null }));
    }

    private static CameraPacket Still(Vec3 mount, double down) => new()
    {
        Time = 0, Sequence = 1, ThumbWidth = 80, ThumbHeight = 60, Thumb = Array.Empty<byte>(), TilesX = 0, TilesY = 0, Labels = Array.Empty<sbyte>(), Confidence = Array.Empty<float>(),
        Gain = 1, Led = false, BlurPx = 0, HorizontalFov = 62 * MathUtil.Deg, Readout = 0, AtApex = false, MountPosition = mount, Depression = down,
        EstimatedPosition = Vec3.Zero, EstimatedAttitude = Quat.Identity, Gyro = Vec3.Zero, ResetCount = 0, AppliedCorrection = null,
    };

    [Fact]
    public void A_flashbang_blinds_what_sees_it()
    {
        var (w, u, _, level) = Go(new Loadout { Flashbangs = 1 });
        Thing th = w.AddThing(level, new Rng(5), new Vec2(4.5, 0.5))!;
        Assert.True(w.ThrowFlashbang(u));
        Assert.False(w.ThrowFlashbang(u));
        w.Run(1.0);
        Thrown t = Assert.Single(w.Thrown);
        _out.WriteLine($"> after 1 s at {t.At.X:F2} m, height {t.At.Z:F2}");
        Assert.InRange(t.At.X, 1.5, 5);
        Assert.NotEqual(ThingState.Stunned, th.State);
        w.Run(0.8);
        Assert.Empty(w.Thrown);
        Assert.Equal(ThingState.Stunned, th.State);
        Assert.Equal(1, u.Integrity);
    }

    [Fact]
    public void A_grenade_goes_off_at_the_wall_but_not_too_close()
    {
        var (w, u, _, level) = Go(new Loadout { Launcher = new() }, 5);
        Thing th = w.AddThing(level, new Rng(5), new Vec2(4.6, 0.6))!;
        Assert.True(w.FireLauncher(u));
        Assert.False(w.FireLauncher(u)); // reloading
        w.Run(1);
        Assert.Contains(w.Events, e => e.Kind == "blast" && e.At.X > 3.5);
        Assert.True(th.Dead);
        Assert.True(u.Integrity > 0.9);

        var (w2, u2, _, _) = Go(new Loadout { Launcher = new() }, 1.2);
        Assert.True(w2.FireLauncher(u2));
        w2.Run(7);
        Assert.DoesNotContain(w2.Events, e => e.Kind == "blast");
        Assert.Empty(w2.Thrown);
        Assert.Equal(1, u2.Integrity);
    }

    /// <summary>What splinters do at each distance, and that they ask nobody whose side it is on.</summary>
    [Fact]
    public void Splinters_wound_by_distance_and_spare_nobody()
    {
        var hurt = new List<double>();
        foreach (double away in new[] { 0.8, 1.6, 3.0 })
        {
            double creature = 0, unit = 0;
            int down = 0;
            const int N = 12;
            for (int seed = 0; seed < N; seed++)
            {
                // the grenade hits the wall at 4.5 m; to the side of that a stalker, on the other another unit
                var (w, u, _, level) = Go(new Loadout { Launcher = new() }, 4.5);
                Thing th = w.AddThing(level, new Rng(seed), new Vec2(4.2 - 0.3, away))!;
                WalkerRobot mate = w.AddWalker(new WalkerParams(), new Rng(50 + seed), new Vec2(3.9, -away), 0);
                w.Run(0.05 * seed);
                w.FireLauncher(u);
                w.Run(0.8);
                creature += (Breed.Stalker.Health - Math.Max(0, th.Health)) / N;
                unit += (1 - mate.Integrity) / N;
                if (th.Dead) down++;
            }
            _out.WriteLine($"> {away} m: stalker loses {creature:F0} of {Breed.Stalker.Health}, dead {down}/{N}; own unit {100 * unit:F0} %");
            hurt.Add(creature);
            if (away < 2) Assert.True(unit > 0.05, "friendly fire");
        }
        Assert.True(hurt[0] > hurt[1] && hurt[1] > hurt[2]);
        Assert.True(hurt[0] > 120);
        Assert.InRange(hurt[2], 5, 100);
    }

    [Fact]
    public void One_chirp_maps_the_wall_and_wakes_the_house()
    {
        var (w, u, b, level) = Go(new Loadout { Sounder = new() }, 3);
        Thing th = w.AddThing(level, new Rng(5), new Vec2(-5, -4))!;
        int n = w.Chirp(u)!.Value;
        Assert.Null(w.Chirp(u));
        w.Run(0.5);
        int atWall = b.Laser.CountIn(new Vec3(2.6, -4, 0), new Vec3(3.2, 4, 2));
        _out.WriteLine($"> {n} echoes, {atWall} on the wall, thing {th.State}");
        Assert.True(n > 40);
        Assert.True(atWall >= 5);
        Assert.NotEqual(ThingState.Roam, th.State); // it comes to look
        w.Run(4);
        Assert.NotNull(w.Chirp(u));
    }

    [Fact]
    public void The_utility_pack_mends_once_and_only_while_standing()
    {
        var (w, u, _, _) = Go(new Loadout { Utility = new() });
        u.Hurt(0.6);
        while (u.Battery.Soc > 0.3) u.Battery.Draw(50, 4, 1);
        Assert.True(w.StartPatch(u));
        w.Run(3);
        u.Input.Velocity = new Vec2(0.2, 0);
        w.Run(3);
        Assert.Null(u.PatchDone);
        Assert.False(u.UtilitySpent);
        u.Input.Velocity = new Vec2(0, 0);
        w.Run(1);
        Assert.True(w.StartPatch(u));
        w.Run(12.5);
        Assert.Equal(0.85, u.Integrity, 6);
        Assert.InRange(u.Battery.Soc, 0.55, 0.66);
        Assert.False(w.StartPatch(u));
    }

    [Fact]
    public void The_heavy_one_moves_like_the_small_one_at_its_size()
    {
        double Go(LeftBelow.Sim.Robots.Locomotion.ChassisParams c, out double height, out int falls)
        {
            var t = new Terrain(20, 0.05);
            t.BuildGrid();
            var d = c.Create(t, new Vec2(-5, 0), 0);
            for (int i = 0; i < 1000; i++) d.Step();
            height = d.Position.Z;
            d.Input.Velocity = new Vec2(c.TopSpeed, 0);
            for (int i = 0; i < 6000; i++) d.Step();
            d.Shove(new Vec3(0, 0.3 * Math.Sqrt(c.RideHeight / 0.21), 0), Vec3.Zero);
            for (int i = 0; i < 2000; i++) d.Step();
            falls = d.Recoveries + (d.Fallen ? 1 : 0);
            return d.Position.X + 5;
        }
        double small = Go(new QuadrupedParams(), out double h1, out _), big = Go(HeavyParams.Standard, out double h2, out int falls);
        _out.WriteLine($"> small {small:F2} m in 8 s at {h1:F3} m, heavy {big:F2} m at {h2:F3} m, {HeavyParams.Standard.BodyMass:F1} kg, falls {falls}");
        Assert.Equal(0, falls);
        Assert.InRange(h2 / h1, 1.55, 1.65);
        Assert.InRange(big / small, 1.15, 1.4); // the square root of 1.6 is 1.26
    }
}
