using System;
using System.Collections.Generic;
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
using Xunit.Abstractions;

namespace LeftBelow.Tests.Sensors;

/// <summary>A walker on the move sends a small moving picture, and the operator's picture of it does not jump from packet to packet.</summary>
public class LivePictureTests
{
    private readonly ITestOutputHelper _out;
    public LivePictureTests(ITestOutputHelper output) => _out = output;

    /// <summary>A long hall with a pillar every few metres, the walker at one end, on the slow radio of the game.</summary>
    private static (World World, WalkerRobot Walker, RadioLink Link, BaseStation Base) Hall(Func<CameraParams, CameraParams>? camera = null, double wall = 0)
    {
        var t = new Terrain(50, 0.05);
        t.AddAabb(-24, -2.2, 0, 24, -2, 2.5, Materials.Concrete, "wall");
        t.AddAabb(-24, 2, 0, 24, 2.2, 2.5, Materials.Concrete, "wall");
        t.AddAabb(-24.2, -2.2, 0, -24, 2.2, 2.5, Materials.Concrete, "wall");
        t.AddAabb(24, -2.2, 0, 24.2, 2.2, 2.5, Materials.Concrete, "wall");
        for (int i = 0; i < 11; i++) t.AddAabb(-20 + 4 * i, i % 2 == 0 ? 1.4 : -1.7, 0, -19.7 + 4 * i, i % 2 == 0 ? 1.7 : -1.4, 2.5, Materials.Concrete, "pillar");
        t.BuildGrid();
        var world = new World(t);
        WalkerRobot w = world.AddWalker(UnitKind.Quadruped.Design!, new Rng(1), new Vec2(-22, 0), 0, new Rng(2), new Rng(3), new Rng(4));
        var setup = PlaySetup.Default();
        var m = setup.Thrifty(w.Modules);
        w.Configure(m with { Camera = (camera ?? (c => c))(m.Camera!) });
        RadioLink link = world.FitRadio(w, setup.RadioOf(UnitKind.Quadruped) with { TxPower = 19.5 - wall }, new Rng(777), new Vec2(0, 0));
        var bs = new BaseStation(new BaseStationParams { StanceFloor = true, PoseGraph = true, LidarMatch = true }, new MapBounds(t.Origin, t.Size));
        link.Delivered = bs.Receive;
        link.CorrectionSource = () => bs.Correction;
        w.Input.Gait = WalkerGait.Auto;
        w.Watched = true;
        return (world, w, link, bs);
    }

    private static void Steer(WalkerRobot w, double speed)
    {
        w.Input.Velocity = new Vec2(speed, 0);
        w.Input.Bold = speed > 1;
        w.Input.TurnRate = speed == 0 ? 0 : Math.Clamp(-1.5 * w.Drive.Attitude.Yaw - 0.8 * w.Position.Y, -0.5, 0.5);
    }

    [Theory]
    [InlineData(0.4, 20)]
    [InlineData(4.5, 20)]
    [InlineData(4.5, 10)]
    public void On_the_move_it_sends_about_as_many_pictures_a_second_as_set(double speed, double fps)
    {
        var (world, w, link, bs) = Hall(c => c with { Live = fps });
        world.Run(3);
        int before = bs.LivePictures, stills = bs.Photos.Count;
        double most = 0, late = 0;
        int n = 0;
        const double takes = 6;
        for (int i = 0; i < takes * 100; i++)
        {
            Steer(w, speed);
            world.Run(0.01);
            most = Math.Max(most, link.Load);
            if (bs.Live is { } l && bs.LivePictures > before) { late += world.Time - l.Packet.Time; n++; }
        }
        double got = (bs.LivePictures - before) / takes;
        _out.WriteLine($"> {speed} m/s, set {fps}: {got:F1} pictures a second, {1000 * late / n:F0} ms old, channel at most {100 * most:F0} %, network fell {link.Falls} times, at {w.Position.X:F1} m");
        Assert.Equal(0, before);
        Assert.InRange(got, 0.8 * fps, fps + 0.5);
        Assert.True(late / n < 0.12);
        Assert.True(most < 1);
        Assert.Equal(0, link.Falls);
        Assert.Equal(60 * 80 * 3, bs.Live!.Packet.Thumb.Length);
        Assert.True(bs.Photos.Count <= stills + 1); // (one may still have been on its way)
        // it stops: a sharp still, at once
        double stood = world.Time;
        while (bs.Photos.LastOrDefault() is not { Packet: { Live: false, TilesX: > 0 } p } || p.Time < stood)
        {
            Steer(w, 0);
            world.Run(0.01);
            Assert.True(world.Time < stood + 3, "no still after it stopped");
        }
        _out.WriteLine($"> a still {world.Time - stood:F1} s after the key was let go");
        int after = bs.LivePictures;
        world.Run(2);
        Assert.Equal(after, bs.LivePictures);
    }

    [Fact]
    public void Nobody_looks_or_stills_only_and_there_is_none()
    {
        foreach (bool watched in new[] { false, true })
        {
            var (world, w, _, bs) = Hall(c => c with { Live = watched ? 0 : 20 });
            w.Watched = watched;
            for (int i = 0; i < 500; i++) { Steer(w, 0.4); world.Run(0.01); }
            Assert.Equal(0, bs.LivePictures);
            Assert.True(bs.Photos.Count > 0);
        }
    }

    [Fact]
    public void A_weak_link_shows_fewer_of_them_and_not_late_ones()
    {
        // (so weak that every packet has to be sent again and again)
        var (world, w, link, bs) = Hall(wall: 38);
        world.Run(2);
        double late = 0, bad = 0;
        int n = 0;
        for (int i = 0; i < 600; i++)
        {
            Steer(w, 0.4);
            world.Run(0.01);
            bad += link.PacketErrorRate / 600;
            if (bs.Live is { } l) { late = Math.Max(late, world.Time - l.Packet.Time); n++; }
        }
        _out.WriteLine($"> {100 * bad:F0} % lost: {bs.LivePictures / 6.0:F1} a second, at most {late:F2} s old, fell {link.Falls} times");
        Assert.InRange(bs.LivePictures / 6.0, 1, 17);
        Assert.Equal(0, link.Falls);
        Assert.True(late < 1);
    }

    [Theory]
    [InlineData(4.5)]
    [InlineData(0.4)]
    public void The_unit_on_the_map_is_where_it_is_now_and_moves_smoothly(double speed)
    {
        var (world, w, _, bs) = Hall();
        for (int i = 0; i < 150; i++) { Steer(w, speed); world.Run(0.01); }
        double last = 0, now = 0, jump = 0, leap = 0;
        int n = 0;
        Vec3? was = null, had = null;
        // as often as pictures are drawn
        for (int i = 0; i < 240; i++, n++)
        {
            Steer(w, speed);
            world.Run(1.0 / 60);
            Vec3 at = bs.WhereAt(world.Time)!.Value.Position, frame = bs.LastFrame!.Value.Position;
            // (along the way: how far the map itself is off is another matter)
            Vec3 off = bs.WhereAt(world.Time)!.Value.Position - w.Position;
            now += Math.Abs(off.X);
            last += Math.Abs(frame.X - w.Position.X);
            if (was is { } a) jump = Math.Max(jump, Math.Abs((at - a).X - w.Velocity.X / 60));
            if (had is { } b) leap = Math.Max(leap, Math.Abs((frame - b).X - w.Velocity.X / 60));
            (was, had) = (at, frame);
        }
        _out.WriteLine($"> {speed} m/s: {100 * now / n:F1} cm behind or ahead (by the last frame alone {100 * last / n:F1}), jumps {100 * jump:F1} cm (alone {100 * leap:F1})");
        Assert.True(now / n < 0.02 + 0.03 * speed);
        Assert.True(jump < 0.03 + 0.04 * speed);
    }

    [Fact]
    public void A_unit_that_falls_silent_is_not_carried_on()
    {
        var (world, w, _, bs) = Hall();
        for (int i = 0; i < 300; i++) { Steer(w, 4.5); world.Run(0.01); }
        double t = bs.Track.Time;
        Vec3 last = bs.WhereAt(t)!.Value.Position;
        Assert.InRange((bs.WhereAt(t + 0.2)!.Value.Position - last).Length, 0.7, 1.2);
        for (double ahead = 0; ahead < 5; ahead += 0.05) Assert.True((bs.WhereAt(t + ahead)!.Value.Position - last).Length < 2);
        Assert.Equal(0, (bs.WhereAt(t + 1)!.Value.Position - last).Length, 9);
    }
}
