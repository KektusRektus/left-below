using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Sensors;
using Xunit;

namespace LeftBelow.Tests.Robots;

/// <summary>Settings belong to modules: each is changed on its own, and a module not fitted has none.</summary>
public class ModuleSettingsTests
{
    private static Terrain Flat()
    {
        var t = new Terrain(12, 0.05);
        t.BuildGrid();
        return t;
    }

    [Fact]
    public void The_hopper_lists_its_modules_and_the_led_is_set_apart_from_the_camera()
    {
        var world = new World(Flat());
        Hopper h = world.AddHopper(new HopperParams(), new Rng(1), new Vec2(0, 0), tofRng: new Rng(2), cameraRng: new Rng(3));
        ModuleSettings m = h.Modules;
        Assert.NotNull(m.Hop);
        Assert.NotNull(m.Led);
        Assert.Null(m.Laser);   // none fitted
        Assert.Null(m.Lidar);
        h.Configure(m);
        Assert.Equal(0, h.ConfigsApplied);

        h.Configure(m with { Led = m.Led! with { Brightness = 2.0, Mode = CameraLed.On } });
        Assert.Equal(2.0, h.Camera!.Params.LedK);
        Assert.Equal(CameraLed.On, h.Camera.Params.Led);
        // the camera's own settings do not carry the LED's back
        h.Configure(h.Modules with { Camera = m.Camera! with { Period = 2 } });
        Assert.Equal(2, h.Camera.Params.Period);
        Assert.Equal(2.0, h.Camera.Params.LedK);
        Assert.Equal(2, h.ConfigsApplied);
    }

    [Fact]
    public void The_walker_switches_its_lidar_off_and_saves_its_power()
    {
        var world = new World(Flat());
        WalkerRobot w = world.AddWalker(new WalkerParams(), new Rng(1), new Vec2(0, 0), 0, tofRng: new Rng(2), cameraRng: new Rng(3), lidarRng: new Rng(4));
        world.Run(1);
        ModuleSettings m = w.Modules;
        Assert.Null(m.Hop);
        Assert.NotNull(m.Lidar);
        double before = w.Power.Total;
        int packets = w.Lidar!.Packets;
        Assert.True(packets > 0);
        w.Configure(m with { Lidar = m.Lidar! with { On = false } });
        world.Run(1);
        Assert.Equal(packets, w.Lidar.Packets);
        Assert.True(w.Power.Total < before - 4);
        Assert.Equal(1, w.ConfigsApplied);
    }

    [Fact]
    public void A_brighter_led_costs_more_and_is_seen_from_further()
    {
        var dim = new LedParams { Brightness = 0.4 };
        var bright = new LedParams { Brightness = 2.0 };
        Assert.True(bright.Power(0.6) > new LedParams().Power(0.6));
        Assert.Equal(0.6, new LedParams().Power(0.6), 12); // the default is the hardware's figure
        Assert.Equal(10, new LedParams().SeenRange, 12);
        Assert.True(bright.SeenRange > 14 && dim.SeenRange < 7);
    }

    [Fact]
    public void The_walkers_camera_takes_stills_at_its_new_period()
    {
        var world = new World(Flat());
        WalkerRobot w = world.AddWalker(new WalkerParams(), new Rng(1), new Vec2(0, 0), 0, tofRng: new Rng(2), cameraRng: new Rng(3));
        world.Run(2);
        w.Configure(w.Modules with { Camera = w.Modules.Camera! with { Period = 0.5 } });
        int before = w.Camera!.Captures;
        world.Run(4);
        Assert.InRange(w.Camera.Captures - before, 7, 9);
    }

    private static WalkerRobot Equipped(World world, Loadout load) =>
        world.AddWalker(new WalkerParams { Loadout = load }, new Rng(1), new Vec2(0, 0), 0, tofRng: new Rng(2), instrumentRng: new Rng(4));

    [Fact]
    public void Every_instrument_is_set_on_its_own_and_costs_what_it_does()
    {
        var world = new World(Flat());
        WalkerRobot w = Equipped(world, new Loadout { Instruments = new[] { InstrumentKind.Radar, InstrumentKind.Geiger, InstrumentKind.Thermal } });
        var seen = new System.Collections.Generic.List<InstrumentPacket>();
        var link = world.FitRadio(w, new LeftBelow.Sim.Radio.LinkParams(), new Rng(5), new Vec2(1, 0));
        link.Delivered = (p, _) => { if (p is InstrumentPacket i) seen.Add(i); };
        ModuleSettings m = w.Modules;
        Assert.NotNull(m.Radar);
        Assert.Null(m.Sonar);
        w.Configure(m with { Radar = m.Radar! with { On = false }, Geiger = m.Geiger! with { Rate = 2 }, Thermal = m.Thermal! with { Alternative = true } });
        Assert.Equal(1, w.ConfigsApplied);
        Assert.Equal(1.1 * 0 + 0.05 * 1.6 + 0.15 * 1.2, w.Instruments!.Power, 6);
        world.Run(3);
        Assert.All(seen, p => Assert.Null(p.Radar));
        Assert.InRange(seen.FindAll(p => p.Counts is not null).Count, 1, 7);
        InstrumentPacket hot = seen.Find(p => p.Thermal is not null)!;
        Assert.Equal(32, hot.ThermalWidth);
        Assert.Equal(32 * 24, hot.Thermal!.Length);
        // what is not fitted stays not fitted
        w.Configure(w.Modules with { Sonar = new InstrumentSetting() });
        Assert.Null(w.Modules.Sonar);
    }

    [Fact]
    public void The_sounder_and_the_turret_take_their_settings()
    {
        var world = new World(Flat());
        WalkerRobot w = Equipped(world, new Loadout { Sounder = new SounderParams(), Turret = new TurretParams(), Siren = new SirenParams() });
        w.Configure(w.Modules with { Sounder = w.Sounder! with { Recharge = 7, Around = 288 }, Turret = w.Turret!.Params with { Range = 3 }, Siren = w.Siren! with { Range = 3, Power = 4 } });
        world.Run(0.1);
        Assert.NotNull(world.Chirp(w));
        world.Run(5);
        Assert.Null(world.Chirp(w)); // still charging
        Assert.Equal(3, w.Turret.Params.Range);
        double quiet = w.Power.Total;
        world.SwitchSiren(w);
        world.Run(0.1);
        Assert.InRange(w.Power.Total - quiet, 3, 5.5);
    }

    [Fact]
    public void A_narrow_lidar_window_keeps_the_points_and_packs_them_closer()
    {
        int Points(LidarParams p)
        {
            var t = new Terrain(12, 0.05);
            foreach (double s in new[] { -1.0, 1.0 })
            {
                t.AddBox(new Vec3(2.5 * s, 0, 1.5), new Vec3(0.2, 5.2, 3), Materials.Concrete, "wall");
                t.AddBox(new Vec3(0, 2.5 * s, 1.5), new Vec3(5.2, 0.2, 3), Materials.Concrete, "wall");
            }
            t.BuildGrid();
            var world = new World(t);
            WalkerRobot w = world.AddWalker(new WalkerParams { Lidar = p }, new Rng(1), new Vec2(0, 0), 0, tofRng: new Rng(2), lidarRng: new Rng(3));
            world.Run(2);
            return (int)w.Lidar!.Points;
        }
        int full = Points(new LidarParams()), flat = Points(new LidarParams { FovUp = 0.26, FovDown = -0.26 });
        Assert.True(flat > 0.6 * full, $"{flat} of {full}");
    }
}
