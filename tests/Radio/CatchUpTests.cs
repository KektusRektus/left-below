using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Radio;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Radio;

/// <summary>A unit that was out of signal: what it recorded meanwhile must not keep the operator looking at the past.</summary>
public class CatchUpTests
{
    private readonly ITestOutputHelper _out;
    public CatchUpTests(ITestOutputHelper output) => _out = output;

    [Theory]
    [InlineData("Rover", 60)]
    [InlineData("Walker", 60)]
    [InlineData("Hopper", 60)]
    [InlineData("Rover", 240)]
    public void Back_in_signal_the_map_shows_the_present_within_seconds(string name, double away)
    {
        var x = new Expedition(PlaySetup.Default(7) with { Unit = UnitKind.All.First(k => k.Name == name), Hazards = HazardLevel.None, Difficulty = Difficulty.Empty });
        TeamUnit u = x.Team[0];
        World w = u.Site.World;
        var level = u.Site.Level;
        var station = new BaseStation(new BaseStationParams { StanceFloor = true, SpinScan = true, PoseGraph = true, LidarMatch = u.Kind.Lidar }, new MapBounds(level.Terrain.Origin, level.Terrain.Size));
        double newest = 0;
        int late = 0;
        u.Link.Delivered = (p, t) =>
        {
            if (p.Time < newest - 1e-9 && p is not CameraPacket) late++; // (a picture always takes a moment to be ready)
            newest = Math.Max(newest, p.Time);
            station.Receive(p, t);
        };
        u.Link.CorrectionSource = () => station.Correction;
        void Drive(double turn) { if (u.Robot is WalkerRobot r) (r.Input.Velocity, r.Input.TurnRate) = (new Vec2(0.15, 0), turn); }
        Drive(0.3);
        w.Run(10);
        int cells = station.Map.Count;
        u.Link.JamUntil = w.Time + away;
        w.Run(away);
        Assert.Equal(cells, station.Map.Count); // nothing came
        int kept = u.Link.Queued;
        double back = w.Time, caught = double.NaN;
        while (w.Time < back + 60)
        {
            Drive(0.3);
            w.Run(0.25);
            if (w.Time - newest < 0.5) { caught = w.Time - back; break; }
        }
        w.Run(5);
        Vec3 at = station.LastFrame!.Value.Position, p = u.Robot.Position;
        double off = MathUtil.Hypot(at.X - p.X, at.Y - p.Y), age = w.Time - station.LastFrame!.Value.Packet.Time;
        _out.WriteLine($"> {name}: {away:F0} s away, {kept} packets kept, caught up {caught:F1} s after, then {age * 1000:F0} ms old and {off * 100:F0} cm off, falls {u.Link.Falls}, cells {cells} -> {station.Map.Count}");
        Assert.True(caught < 6, $"{caught:F1} s");
        Assert.Equal(0, late); // the base station gets everything in the order it was made
        Assert.Equal(0, u.Link.Falls);
        Assert.True(age < 0.7);
        Assert.True(off < 0.25, $"{off * 100:F0} cm");
        Assert.True(station.Map.Count > cells); // and what it saw on its own is on the map
    }
}
