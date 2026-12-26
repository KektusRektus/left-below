using System;
using System.Linq;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Radio;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Sensors;
using Xunit;

namespace LeftBelow.Tests.Sensors;

/// <summary>Patrik: every machine with a camera may take the line laser along, it is a good little tool.</summary>
public class LaserOnAnyUnitTests
{
    public static TheoryData<string> Units()
    {
        var d = new TheoryData<string>();
        foreach (UnitKind u in UnitKind.All) if (u.Design is not null) d.Add(u.Name);
        return d;
    }

    private static WalkerParams Outfit(string unit)
    {
        UnitKind u = UnitKind.All.Single(k => k.Name == unit);
        return Pack.Of("camera", "laser").On(u.BareDesign!);
    }

    [Theory, MemberData(nameof(Units))]
    public void It_sweeps_what_stands_ahead_and_looks_back_where_it_did(string unit)
    {
        WalkerParams p = Outfit(unit);
        Assert.True(p.HasCamera && p.HasLaser);
        BunkerLevel level = BunkerGenerator.Generate(7);
        var world = new World(level.Terrain);
        WalkerRobot w = world.AddWalker(p with { Laser = new LaserParams { Mode = LaserMode.Cif, Sector = 40 * MathUtil.Deg } }, new Rng(4242), level.Spawn,
            tofRng: new Rng(5150), cameraRng: new Rng(6060), laserRng: new Rng(3030));
        var link = world.FitRadio(w, new LinkParams(), new Rng(777), level.Base);
        var station = new BaseStation(new BaseStationParams(), MapBounds.Bunker);
        link.Delivered = station.Receive;
        world.Run(3);
        double yaw0 = w.Attitude.Yaw;
        Vec3 at = w.Position;
        int stills = w.Camera!.Captures;
        Assert.InRange(world.StartLaser(w)!.Value, 6.6, 6.7); // 80 frames at 12 fps
        Assert.Null(world.StartLaser(w));
        for (int i = 0; i < 400 && w.Laser!.Busy; i++) world.Run(0.1);
        double took = world.Time - 3;
        Assert.False(w.Laser!.Busy);
        Assert.False(w.Fallen);
        double off = Math.Abs(Math.IEEERemainder(w.Attitude.Yaw - yaw0, Math.Tau));
        world.Run(0.5);
        string said = $"{unit}: {took:F1} s, frames {w.Laser.Frames}, received {station.LaserFramesReceived}, cells {station.Laser.Count}, back {off / MathUtil.Deg:F1}°, moved {(w.Position - at).Length * 100:F0} cm, stills {w.Camera.Captures - stills}";
        Assert.True(off < 6 * MathUtil.Deg, said);
        Assert.True(w.Laser.Frames is > 60 and < 110 && station.LaserFramesReceived > 0.85 * w.Laser.Frames, said);
        Assert.True(station.Laser.Count > 1000, said);
        Assert.InRange(w.Camera.Captures - stills, 0, 2);
        // a frame lies on what it lit
        double median = Median(w, world);
        Assert.True(median < 0.02, $"{said}, median {median * 1000:F1} mm");
        // the sticks have it again
        w.Input.Velocity = new Vec2(0.1, 0);
        world.Run(0.2);
        Assert.Equal(0.1, w.Input.Velocity.X, 6);
    }

    /// <summary>The finer the picture, the slower it has to turn: legs and tracks have to manage that as well.</summary>
    [Theory, MemberData(nameof(Units))]
    public void The_slow_sweeps_get_round_in_time(string unit)
    {
        foreach (LaserMode mode in new[] { LaserMode.Svga, LaserMode.Uxga })
        {
            var world = new World(BunkerGenerator.Generate(7).Terrain);
            WalkerRobot w = world.AddWalker(Outfit(unit) with { Laser = new LaserParams { Mode = mode, Sector = 12 * MathUtil.Deg } }, new Rng(4242), BunkerGenerator.Generate(7).Spawn,
                tofRng: new Rng(5150), cameraRng: new Rng(6060), laserRng: new Rng(3030));
            world.Run(2);
            double planned = world.StartLaser(w)!.Value, from = world.Time, swept = 0;
            while (w.Laser!.Busy && world.Time - from < 90)
            {
                world.Run(0.1);
                if (w.Laser.State == LaserState.Sweep) swept += 0.1;
            }
            Assert.True(!w.Laser.Busy && !w.Fallen && Math.Abs(swept - planned) < 0.25 * planned + 0.3, $"{unit} {mode}: planned {planned:F1} s, swept {swept:F1} s, all {world.Time - from:F1} s, frames {w.Laser.Frames}");
        }
    }

    private static double Median(WalkerRobot w, World world)
    {
        var pk = w.Laser!.Capture(world.Time, LaserCarrier.Of(w));
        var pts = LaserMap.Triangulate(pk, w.Position, w.Attitude);
        return pts.Count == 0 ? 0 : pts.Select(p => w.Laser.LastHits.Min(t => (t - p).Length)).OrderBy(e => e).ElementAt(pts.Count / 2);
    }

    [Fact]
    public void A_unit_without_a_camera_leaves_it_at_home()
    {
        foreach (UnitKind u in UnitKind.All)
        {
            Rack r = u.RackOf(true);
            PackItem laser = PackItem.Find("laser")!, camera = PackItem.Find("camera")!;
            Pack without = r.Camera ? Pack.Of("laser", "-camera") : Pack.Of("laser");
            Assert.False(without.Wears(r, laser), u.Name);
            Assert.True(Pack.Empty.Add(r, camera).Add(r, laser).Wears(r, laser), u.Name);
            if (u.Design is null) continue;
            Assert.False(without.On(u.BareDesign!).HasLaser, u.Name);
            Assert.True(Outfit(u.Name).HasLaser, u.Name);
            var crewed = PlaySetup.Default(7) with { Bare = true, Unit = u, Pack = Pack.Of("camera", "laser") };
            Assert.True(crewed.LaserOn(crewed.Team[0]) && crewed.Sweeps(crewed.Team[0]), u.Name);
        }
    }

    [Fact]
    public void A_drone_goes_in_with_it_and_its_settings_reach_it()
    {
        var x = new Expedition(PlaySetup.Default(7) with { Bare = true, Unit = UnitKind.Scout, Pack = Pack.Of("laser") });
        var w = (WalkerRobot)x.Team[0].Robot;
        Assert.NotNull(w.Laser);
        Assert.NotNull(w.Modules.Laser);
        w.Configure(w.Modules with { Laser = w.Modules.Laser! with { Mode = LaserMode.Uxga } });
        Assert.Equal(LaserMode.Uxga, w.Laser!.Params.Mode);
    }
}
