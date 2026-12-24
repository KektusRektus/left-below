using System;
using Saltopto.Base;
using Saltopto.Base.Mapping;
using Saltopto.Sim;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Play;
using Saltopto.Sim.Radio;
using Saltopto.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace Saltopto.Tests.Locomotion;

/// <summary>Every unit of the menu in a real bunker with its sensors, radio and base station: it gets about, stays in one
/// piece, and the base knows where it is.</summary>
public class UnitInBunkerTests
{
    private readonly ITestOutputHelper _out;
    public UnitInBunkerTests(ITestOutputHelper output) => _out = output;

    [Theory]
    [InlineData("Walker")]
    [InlineData("Rover")]
    [InlineData("Tracks")]
    [InlineData("Hexapod")]
    [InlineData("Biped")]
    [InlineData("Scout")]
    [InlineData("Heavy")]
    public void Drives_about_and_the_base_keeps_track(string name)
    {
        UnitKind kind = Array.Find(UnitKind.All, u => u.Name == name)!;
        BunkerLevel level = BunkerGenerator.Generate(7, PlaySetup.Default(7).Bunker);
        var world = new World(level.Terrain);
        WalkerRobot w = world.AddWalker(kind.Design!, new Rng(1), level.Spawn, tofRng: new Rng(2), lidarRng: kind.Lidar ? new Rng(3) : null);
        RadioLink link = world.FitRadio(w, PlaySetup.Default(7).RadioOf(kind) with { Marks = false }, new Rng(4), level.Base, level.Antenna);
        var station = new BaseStation(new BaseStationParams { StanceFloor = true, SpinScan = true, PoseGraph = true }, new MapBounds(level.Terrain.Origin, level.Terrain.Size));
        link.Delivered = station.Receive;
        link.CorrectionSource = () => station.Correction;
        w.Configure(PlaySetup.Default(7).Thrifty(w.Modules));
        double way = 0, worst = 0;
        Vec3 prev = w.Position;
        double turn = 0;
        for (int i = 0; i < 20 * 20000; i++)
        {
            if (i % 200 == 0)
            {
                // drives forward; turns away when it does not get on
                bool stuck = w.Drive.Stalled;
                if (stuck) turn = world.Time + 1.5;
                bool turning = world.Time < turn;
                w.Input.Velocity = world.Time < 1 ? new Vec2(0, 0) : new Vec2(turning ? -0.2 * kind.Design!.Chassis.TopSpeed : 0.6 * kind.Design!.Chassis.TopSpeed, 0);
                w.Input.TurnRate = turning ? kind.Design!.Chassis.CarefulTurn : 0;
                way += (w.Position - prev).Length;
                prev = w.Position;
                if (station.LastFrame is PlacedFrame f && world.Time > 2) worst = Math.Max(worst, MathUtil.Hypot(f.Position.X - w.Position.X, f.Position.Y - w.Position.Y));
            }
            world.Step();
        }
        double e = station.LastFrame is PlacedFrame g ? MathUtil.Hypot(g.Position.X - w.Position.X, g.Position.Y - w.Position.Y) : 99;
        double raw = MathUtil.Hypot(w.Estimator.Position.X - w.Position.X, w.Estimator.Position.Y - w.Position.Y);
        _out.WriteLine($"> {name}: {way:F1} m, base off by {e * 100:F0} cm (worst {worst * 100:F0}), on board {raw * 100:F0} cm, map {station.Map.Count} cells, matched {station.Matcher.Accepted}/{station.Matcher.Runs}, falls {w.Drive.Recoveries}, {w.Drive.Status}, battery {w.Battery.Soc * 100:F1} %");
        Assert.True(way > 1.0);
        Assert.True(double.IsFinite(w.Position.Length));
        Assert.True(station.Map.Count > 200);
        Assert.True(e < 0.35, $"base off by {e:F2} m");
    }
}
