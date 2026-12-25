using System;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Firmware;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Radio;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Robots;

/// <summary>Every unit finds its way back into radio range along its own track, and home when asked.</summary>
public class TrailPilotTests
{
    private readonly ITestOutputHelper _out;
    public TrailPilotTests(ITestOutputHelper output) => _out = output;

    /// <summary>Flat ground with one long wall: straight back would run into it, the track goes round its end.</summary>
    private static (World, WalkerRobot, RadioLink) Go(string name, double power)
    {
        var t = new Terrain(20, 0.05);
        t.AddBox(new Vec3(0.2, 1.2, 0.5), new Vec3(3.4, 0.16, 1), Materials.Concrete, "wall");
        t.BuildGrid();
        var w = new World(t);
        UnitKind kind = UnitKind.All.First(u => u.Name == name);
        WalkerRobot u = w.AddWalker(kind.Design! with { RetraceOnLinkLoss = true }, new Rng(1), new Vec2(0, 0), 0, tofRng: new Rng(2));
        RadioLink l = w.FitRadio(u, new LinkParams { TxPower = power, FadingSigma = 1 }, new Rng(4), new Vec2(-1, 0));
        l.Delivered = (_, _) => { };
        return (w, u, l);
    }

    /// <summary>Drives to a point as an operator would.</summary>
    private static void DriveTo(World w, WalkerRobot u, Vec2 to)
    {
        double end = w.Time + 60;
        while (w.Time < end)
        {
            double dx = to.X - u.Position.X, dy = to.Y - u.Position.Y;
            if (MathUtil.Hypot(dx, dy) < 0.15) break;
            double off = Math.IEEERemainder(Math.Atan2(dy, dx) - u.Attitude.Yaw, 2 * Math.PI);
            u.Input.TurnRate = Math.Clamp(2 * off, -1, 1) * u.Params.Chassis.TopTurn * 0.7;
            u.Input.Velocity = new Vec2(Math.Abs(off) < 0.4 ? 0.7 * u.Params.Chassis.TopSpeed : 0, 0);
            w.Run(0.02);
        }
        u.Input.Velocity = new Vec2(0, 0);
        u.Input.TurnRate = 0;
        Assert.True(MathUtil.Hypot(to.X - u.Position.X, to.Y - u.Position.Y) < 0.3, $"never got to {to.X} {to.Y}: {u.Position.X:F2} {u.Position.Y:F2} {u.Drive.Status}");
    }

    [Theory]
    [InlineData("Rover")]
    [InlineData("Tracks")]
    [InlineData("Walker")]
    [InlineData("Hexapod")]
    [InlineData("Heavy")]
    [InlineData("Scout")]
    [InlineData("Biped")]
    public void Without_radio_it_goes_back_along_its_track_and_stops_in_range(string name)
    {
        var (w, u, l) = Go(name, 19.5);
        w.Run(0.5);
        foreach (Vec2 p in new[] { new Vec2(2.6, 0), new Vec2(2.6, 2.2), new Vec2(0, 2.2) }) DriveTo(w, u, p);
        TrailPilot pilot = u.Pilot!;
        Assert.Equal(PilotState.Idle, pilot.State);
        Assert.True(pilot.Track.Count > 12);
        // from here on the radio reaches the first leg, but nothing behind the wall
        l.ExtraLoss = 19.5 + 4 - (40 + 24 * Math.Log10(3.9)) + 82;
        w.Run(2);
        Assert.Equal(PilotState.Idle, pilot.State); // a short gap is no reason to run
        double t0 = w.Time, off = 0;
        w.Run(2.5);
        Assert.Equal(PilotState.ToSignal, pilot.State);
        while (pilot.Steering && w.Time < t0 + 90)
        {
            w.Run(0.1);
            // never far from the way it came: the three legs
            Vec3 q = u.Position;
            double a = q.X < 2.6 ? Math.Min(Math.Abs(q.Y), Math.Abs(q.Y - 2.2)) : 9, b = Math.Abs(q.X - 2.6);
            off = Math.Max(off, Math.Min(a, b));
        }
        _out.WriteLine($"> {name}: back in {w.Time - t0:F0} s at {u.Position.X:F2} {u.Position.Y:F2}, {l.Rssi:F0} dBm, at most {off * 100:F0} cm off the track, falls {u.Drive.Recoveries}");
        Assert.Equal(PilotState.Idle, pilot.State);
        Assert.Equal(1, pilot.Returns);
        Assert.True(w.Time - l.LastAckTime < 0.5);
        Assert.True(u.Position.Y < 1.2, "on the near side of the wall");
        Assert.True(off < 0.45);
        w.Run(5);
        Assert.Equal(1, pilot.Returns); // and stays there
    }

    [Fact]
    public void Home_is_where_it_started_and_loops_are_left_out()
    {
        var (w, u, _) = Go("Rover", 30);
        w.Run(0.3);
        foreach (Vec2 p in new[] { new Vec2(2, 0), new Vec2(2, -1.5), new Vec2(3.5, -1.5), new Vec2(3.5, 0), new Vec2(2, 0), new Vec2(2, -1.5) }) DriveTo(w, u, p);
        Assert.True(u.Pilot!.Track.Count < 16, $"{u.Pilot.Track.Count} crumbs");
        Assert.True(u.Pilot.GoHome());
        double t0 = w.Time;
        while (u.Pilot.Steering && w.Time < t0 + 60) w.Run(0.1);
        _out.WriteLine($"> home in {w.Time - t0:F0} s, {MathUtil.Hypot(u.Position.X, u.Position.Y) * 100:F0} cm off");
        Assert.True(MathUtil.Hypot(u.Position.X, u.Position.Y) < 0.5);
    }

    [Fact]
    public void An_order_is_flown_and_looked_around_at()
    {
        var (w, u, _) = Go("Scout", 30);
        w.Run(0.5);
        u.Pilot!.Take(new FlightOrder(new[] { new Vec2(1.5, 0), new Vec2(1.5, -1.5) }, Math.PI, 2));
        double t0 = w.Time, lo = 9, hi = -9;
        while (u.Pilot.Steering && w.Time < t0 + 30)
        {
            w.Run(0.05);
            if (MathUtil.Hypot(u.Position.X - 1.5, u.Position.Y + 1.5) > 0.25) continue;
            double a = Math.IEEERemainder(u.Attitude.Yaw - Math.PI, 2 * Math.PI);
            (lo, hi) = (Math.Min(lo, a), Math.Max(hi, a));
        }
        _out.WriteLine($"> done in {w.Time - t0:F1} s at {u.Position.X:F2} {u.Position.Y:F2}, looked from {lo:F1} to {hi:F1}");
        Assert.Equal(1, u.Pilot.Done);
        Assert.True(lo < -0.8 && hi > 0.8);
        Assert.True(MathUtil.Hypot(u.Position.X - 1.5, u.Position.Y + 1.5) < 0.35);
    }
}
