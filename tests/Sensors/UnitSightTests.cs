using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Sensors;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Sensors;

/// <summary>Units see each other, whichever sensor looks; and what they see of each other does not become a wall.</summary>
public class UnitSightTests
{
    private readonly ITestOutputHelper _out;
    public UnitSightTests(ITestOutputHelper output) => _out = output;

    private static readonly Loadout Eyes = new()
    {
        Instruments = new[] { InstrumentKind.Sonar, InstrumentKind.Rangefinder, InstrumentKind.Radar, InstrumentKind.Microphone, InstrumentKind.Thermal }, Sounder = new SounderParams(),
    };

    /// <summary>A rover at the middle of an empty hall looking along x, and maybe a hexapod 1 m in front of it.</summary>
    private static (World World, WalkerRobot Rover, List<Packet> Sent) Hall(bool other, bool moving = false, bool heavy = false)
    {
        var t = new Terrain(24, 0.05);
        t.BuildGrid();
        var w = new World(t);
        WalkerRobot r = w.AddWalker(UnitKind.Rover.Design! with { Loadout = Eyes }, new Rng(1), new Vec2(0, 0), 0, new Rng(2), new Rng(3), new Rng(4), new Rng(5));
        var sent = new List<Packet>();
        w.FitRadio(r, new(), new Rng(6), new Vec2(-1, 0)).Ideal = true;
        r.Radio!.Delivered = (p, _) => sent.Add(p);
        if (other)
        {
            WalkerRobot o = w.AddWalker(UnitKind.Hexapod.Design!, new Rng(7), new Vec2(1.1, 0), Math.PI / 2, new Rng(8));
            // (tall enough for the sounder's rings)
            if (heavy) w.AddWalker(UnitKind.Heavy.Design!, new Rng(7), new Vec2(-1.2, 0), Math.PI / 2);
            if (moving) o.Input.Velocity = new Vec2(0.25, 0);
        }
        return (w, r, sent);
    }

    [Fact]
    public void Every_sensor_sees_the_other_unit()
    {
        var (w, r, sent) = Hall(true, heavy: true);
        w.Run(1.5);
        Assert.NotNull(w.Chirp(r));
        w.Run(0.5);
        var (w0, r0, none) = Hall(false);
        w0.Run(1.5);
        w0.Chirp(r0);
        w0.Run(0.5);
        static bool There(Vec3 p) => (p.X is > 0.7 and < 1.5 or > -1.6 and < -0.9) && Math.Abs(p.Y) < 0.35 && p.Z is > 0.05 and < 0.45;
        int Tof(List<Packet> l) => l.OfType<TofPacket>().Sum(f => Mapper.FramePoints(f, f.EstimatedPosition, f.EstimatedAttitude).Count(p => There(p.Point)));
        int Beam(List<Packet> l, bool echo) => l.OfType<LidarPacket>().Where(d => d.Echo == echo).Sum(d => d.Place(d.EstimatedPosition, d.EstimatedAttitude).Count(There));
        var read = sent.OfType<InstrumentPacket>().ToList();
        double finder = read.Last(p => p.Rangefinder is not null).Rangefinder!.Value, sonar = read.Last(p => p.Sonar is not null).Sonar!.Value;
        float warm = read.Last(p => p.Thermal is not null).Thermal!.Max(), cold = none.OfType<InstrumentPacket>().Last(p => p.Thermal is not null).Thermal!.Max();
        CameraStill with = r.Camera!.Last!, without = r0.Camera!.Last!;
        double lit = with.Thumb.Average(b => (double)b), dark = without.Thumb.Average(b => (double)b);
        _out.WriteLine($"> dToF {Tof(sent)} / {Tof(none)}, lidar {Beam(sent, false)} / {Beam(none, false)}, sounder {Beam(sent, true)} / {Beam(none, true)}, rangefinder {finder:F2} m, ultrasonic {sonar:F2} m, thermal {warm:F1} / {cold:F1} °C, picture {lit:F0} / {dark:F0}");
        Assert.Equal(0, Tof(none) + Beam(none, false) + Beam(none, true));
        Assert.True(Tof(sent) > 50);
        Assert.True(Beam(sent, false) > 2);
        Assert.True(Beam(sent, true) > 0);
        Assert.InRange(finder, 0.6, 1.1);
        Assert.InRange(sonar, 0.6, 1.1);
        Assert.True(warm > cold + 5);
        Assert.False(with.Thumb.SequenceEqual(without.Thumb));
        Assert.True(Math.Abs(lit - dark) > 1);
    }

    [Fact]
    public void Radar_and_microphones_notice_a_unit_that_moves()
    {
        int Seen(bool moving)
        {
            var (w, _, sent) = Hall(true, moving);
            w.Run(3);
            return sent.OfType<InstrumentPacket>().Count(p => p.Radar is { Length: > 0 } t && t.Any(x => x.Closing > 0.05 && x.Range < 1.8));
        }
        int still = Seen(false), moves = Seen(true);
        _out.WriteLine($"> radar: {moves} looks at one that walks, {still} at one that stands");
        Assert.True(moves > 8);
        Assert.True(moves > 3 * still);
    }

    /// <summary>The hopper too, from all sides, and nobody sees itself.</summary>
    [Fact]
    public void Rays_end_on_the_body_and_never_on_the_unit_itself()
    {
        var t = new Terrain(24, 0.05);
        t.BuildGrid();
        var w = new World(t);
        Hopper h = w.AddHopper(new HopperParams(), new Rng(1), new Vec2(2, 0));
        WalkerRobot r = w.AddWalker(UnitKind.Rover.Design!, new Rng(1), new Vec2(0, 0), 0);
        w.Run(0.3);
        var mine = new UnitSight(w) { Owner = r };
        for (int k = 0; k < 24; k++)
        {
            Vec3 d = new(Math.Cos(k * Math.Tau / 24), Math.Sin(k * Math.Tau / 24), 0);
            RayHit? hit = mine.RayAll(h.Position - d * 1, d, 3, null);
            Assert.Equal(Materials.Machine, hit!.Value.Material);
            Assert.InRange(hit.Value.T, 0.9, 1.0);
            Assert.True(Vec3.Dot(hit.Value.Normal, d) <= 1e-9);
            if (k != 0) Assert.Null(mine.RayAll(r.Position, d, 3, null)); // (k = 0: the hopper stands there)
        }
        // the picture's quicker rays say the same
        IRayBatch batch = mine.Batch()!;
        var notes = new RayNotes();
        var rng = new Rng(9);
        for (int i = 0; i < 2000; i++)
        {
            Vec3 o = new(2 * rng.NextDouble(), rng.NextDouble() - 0.5, 0.05 + 0.4 * rng.NextDouble());
            Vec3 d = (new Vec3(2, 0, 0.1) + new Vec3(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5) * 0.4 - o).Normalized();
            Assert.Equal(mine.RayAll(o, d, 5, null), batch.Cast(o, d, 5, notes));
        }
    }

    [Fact]
    public void A_unit_seen_by_another_stays_out_of_the_map()
    {
        (int InMap, int Seen) Go(bool joined)
        {
            var (w, r, _) = Hall(true);
            var o = w.Walkers[1];
            var bounds = new MapBounds(-12, 24);
            var p = new BaseStationParams { DisplayEveryBatches = 1, StanceFloor = true, SpinScan = true, PoseGraph = true, DetectMotion = true };
            BaseStation a = new(p, bounds), b = new(p, bounds) { Reach = 0.28, Stands = 0.13 };
            if (joined) { var map = new SiteMap(); map.Join(a); map.Join(b); }
            w.FitRadio(o, new(), new Rng(9), new Vec2(-1, 0)).Ideal = true;
            o.Radio!.Delivered = b.Receive;
            r.Radio!.Delivered = (x, t) => { if (t > 0.3) a.Receive(x, t); }; // (the other one has reported where it is)
            w.Run(3);
            var lo = new Vec3(0.7, -0.35, 0.06);
            var hi = new Vec3(1.5, 0.35, 0.4);
            return (a.Map.CountIn(lo, hi) + a.Sweeps.CountIn(lo, hi), a.UnitReturns);
        }
        var (alone, _) = Go(false);
        var (joined, seen) = Go(true);
        _out.WriteLine($"> cells where the other unit stands: {alone} not knowing of it, {joined} knowing; {seen} returns from it");
        Assert.True(alone > 20);
        Assert.True(joined < 0.1 * alone);
        Assert.True(seen > 100);
    }

    [Fact]
    public void The_camera_tilts_and_the_base_knows()
    {
        (CameraPacket Packet, double Up) Look(double tilt)
        {
            var t = new Terrain(24, 0.05);
            t.AddBox(new Vec3(2, 0, 1.5), new Vec3(0.2, 6, 1.0), Materials.Concrete, "box"); // hangs from 1 m up
            t.BuildGrid();
            var w = new World(t);
            WalkerRobot r = w.AddWalker(UnitKind.Rover.Design!, new Rng(1), new Vec2(0, 0), 0, new Rng(2), new Rng(3));
            CameraPacket? got = null;
            w.FitRadio(r, new(), new Rng(6), new Vec2(-1, 0)).Ideal = true;
            r.Radio!.Delivered = (p, _) => got = p as CameraPacket ?? got;
            r.Configure(r.Modules with { Camera = r.Modules.Camera! with { Tilt = tilt } });
            w.Run(3);
            byte[] th = got!.Thumb;
            return (got, th.Take(th.Length / 2).Average(b => (double)b));
        }
        var (level, below) = Look(0);
        var (up, above) = Look(45 * MathUtil.Deg);
        _out.WriteLine($"> top half of the picture: {below:F0} level, {above:F0} tilted up; the packet says {level.Depression / MathUtil.Deg:F0}° and {up.Depression / MathUtil.Deg:F0}° down");
        Assert.Equal(level.Depression - 45 * MathUtil.Deg, up.Depression, 9);
        Assert.NotEqual(level.Thumb, up.Thumb);
        Assert.True(above > below + 5);
    }
}
