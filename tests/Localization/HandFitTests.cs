using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Localization;

/// <summary>Two lines of the operator put a piece of map right that lies askew (Patrik's case: a drone that a stalker has hit).</summary>
public class HandFitTests
{
    private readonly ITestOutputHelper _out;
    public HandFitTests(ITestOutputHelper o) => _out = o;

    private sealed record Broken(SiteMap Map, BaseStation Station, WalkerRobot Robot, Vec2 A0, Vec2 A1, Vec2 B0, Vec2 B1, double Was, Func<double> Far, Func<(double Off, double Turn)> Error, Action<double> Wait, Func<double> Drawn);

    /// <summary>The last unit's idea of where it is jumps by a turn and a shift at <paramref name="hit"/> (and back at
    /// <paramref name="mended"/>). The lines are along a wall it saw meanwhile: where its map has it, and where it is in truth, both a
    /// bit off, as drawn by hand.</summary>
    private static Broken Break(int seed, UnitKind[] kinds, double hit, double seconds, double turn, double? mended = null, Pack? pack = null)
    {
        Expedition? x = null;
        IReadOnlyList<BaseStation> stations = Array.Empty<BaseStation>();
        SiteMap? map = null;
        (Vec2, Vec2, Vec2, Vec2)? lines = null;
        double widest = 0.3;
        double was = 0;
        var track = new List<(double T, Vec3 P, double Yaw)>();
        int i = kinds.Length - 1;
        (double Off, double Turn) Error()
        {
            // (where it was when the frame was made: the drone does not hold still)
            PlacedFrame f = stations[i].LastFrame!.Value;
            int k = track.FindIndex(q => q.T >= f.Packet.Time);
            var (_, p, yaw) = track.Count > 0 ? track[k < 0 ? track.Count - 1 : k] : (0, x!.Team[i].Robot.Position, x.Team[i].Robot.Attitude.Yaw);
            return (MathUtil.Hypot(f.Position.X - p.X, f.Position.Y - p.Y), Pose4.Wrap(f.Attitude.Yaw - yaw) / MathUtil.Deg);
        }
        void Each(double t, Expedition e)
        {
            x = e;
            var r = (WalkerRobot)e.Team[i].Robot;
            if (Math.Abs(t - hit) < 0.1) was = Far();
            if (Math.Abs(t - hit) < 0.1) r.Estimator.Reset(r.Position + new Vec3(0.5, -0.4, 0), Quat.FromAxisAngle(Vec3.UnitZ, turn) * r.Attitude, r.Estimator.GyroBias);
            if (pack is not null && t > hit + 0.5 && t < hit + 1) e.Team[i].Site.World.StartLaser(r);
            if (mended is double m && Math.Abs(t - m) < 0.1) r.Estimator.Reset(r.Position, r.Attitude, r.Estimator.GyroBias);
            if (t < hit + 1 || t > (mended ?? seconds) - 0.8 || stations[i].LastFrame is not { } f || Math.Abs(Pose4.Wrap(f.Attitude.Yaw - r.Attitude.Yaw)) < 0.5 * Math.Abs(turn)) return;
            Vec2? Wall(double side)
            {
                double a = r.Attitude.Yaw + side;
                Vec3 o = r.Position + new Vec3(0, 0, 0.1), d = new(Math.Cos(a), Math.Sin(a), 0);
                return e.Team[i].Site.Level.Terrain.RayAll(o, d, 2.3, null) is { } h ? new Vec2(o.X + h.T * d.X, o.Y + h.T * d.Y) : null;
            }
            if (Wall(-0.3) is not { } p || Wall(0.3) is not { } q || (p - q).Length is var l && (l < widest || l > 1.8)) return;
            widest = (p - q).Length;
            var wrong = new MapMove(Vec3.Zero, Pose4.Wrap(f.Attitude.Yaw - r.Attitude.Yaw));
            Vec2 As(Vec2 v)
            {
                Vec3 w = wrong.Apply(new Vec3(v.X - r.Position.X, v.Y - r.Position.Y, 0)) + f.Position;
                return new Vec2(w.X, w.Y);
            }
            lines = (As(p), As(q), new Vec2(p.X + 0.08, p.Y - 0.06), new Vec2(q.X - 0.05, q.Y + 0.09));
        }
        TeamMapScenario.Run(seed, kinds.Length, seconds, (m, s) => { (map, stations) = (m, s); foreach (BaseStation b in s) m.Join(b); }, kinds: kinds, each: Each, pack: pack);
        var (a0, a1, b0, b1) = lines ?? throw new InvalidOperationException("no wall seen meanwhile");
        double Far()
        {
            map!.Refresh();
            int far = 0;
            for (int k = 0; k < map.Count; k++) if (TeamMapScenario.ToSurface(x!.Team[0].Site.Level.Terrain, new Vec3(map.Points[k * 3], map.Points[k * 3 + 1], map.Points[k * 3 + 2])) > 0.10) far++;
            return far / (double)map.Count;
        }
        return new Broken(map!, stations[i], (WalkerRobot)x!.Team[i].Robot, a0, a1, b0, b1, was, Far, Error, s =>
        {
            foreach (TeamUnit u in x.Team) (((WalkerRobot)u.Robot).Input.Velocity, ((WalkerRobot)u.Robot).Input.TurnRate) = (default, 0);
            World w = x.Team[0].Site.World;
            for (double t = 0; t < s; t += 0.02)
            {
                w.Run(0.02);
                track.Add((w.Time, x.Team[i].Robot.Position, x.Team[i].Robot.Attitude.Yaw));
            }
        }, () =>
        {
            // nine of ten of the laser's points
            var t = x!.Team[0].Site.Level.Terrain;
            double[] e = Enumerable.Range(0, stations[i].Laser.Count).Select(k => TeamMapScenario.ToSurface(t, stations[i].Laser[k])).OrderBy(v => v).ToArray();
            return e.Length == 0 ? 0 : e[(int)(0.9 * e.Length)];
        });
    }

    private static UnitKind Kind(string n) => UnitKind.All.First(k => k.Name == n);

    [Theory]
    [InlineData(11, "Scout", 60)]
    [InlineData(23, "Scout", -60)]
    [InlineData(5, "Rover", 100)]
    [InlineData(17, "Rover+Scout", 60)]
    public void Two_lines_put_the_map_of_a_unit_right_that_was_hit(int seed, string kinds, double turn)
    {
        Broken b = Break(seed, kinds.Split('+').Select(Kind).ToArray(), 24, 30, turn * MathUtil.Deg);
        var (off, askew) = b.Error();
        double far = b.Far();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        HandMove? done = b.Map.Align(b.Station, b.A0, b.A1, b.B0, b.B1);
        double took = clock.Elapsed.TotalMilliseconds;
        b.Wait(8); // (a long piece is on the map some seconds later)
        var (off2, askew2) = b.Error();
        double far2 = b.Far();
        _out.WriteLine(FormattableString.Invariant($"> before the hit {b.Was * 100:F0} % off; {off:F2} m {askew:F0} deg, {far * 100:F0} % off -> {off2:F2} m {askew2:F1} deg, {far2 * 100:F0} % off; nodes {done?.From} to {done?.To}, fitted {done?.Fitted}, {took:F0} ms"));
        Assert.True(Math.Abs(askew) > 30, "it was right already");
        Assert.True(done is { Fitted: true });
        Assert.True(off2 < 0.25);
        Assert.True(Math.Abs(askew2) < 5);
        Assert.True(far2 < Math.Max(0.7 * far, b.Was + 0.06));
        // and back
        Assert.True(b.Map.TakeBack());
        Assert.InRange(Math.Abs(b.Error().Turn), Math.Abs(askew) - 6, Math.Abs(askew) + 6);
        Assert.False(b.Map.TakeBack());
    }

    /// <summary>Patrik's case: the unit was hit, stands and sweeps the wall. The laser's line on the map is the clearest thing to draw
    /// along; it belongs to what is moved, and lies on the wall afterwards.</summary>
    [Theory]
    [InlineData(3, 23, -50)]
    [InlineData(2, 17, 50)]
    [InlineData(23, 17, -50)]
    public void A_line_along_what_the_laser_drew_moves_the_sweep_with_its_piece(int seed, double hit, double turn)
    {
        Broken b = Break(seed, new[] { Kind("Rover") }, hit, hit + 14, turn * MathUtil.Deg, pack: Pack.Of("camera", "laser", "-lidar"));
        b.Wait(12);
        Assert.True(b.Station.Laser.Count > 200, $"{seed} {hit}: {b.Station.Laser.Count} laser points");
        var mark = b.Map.Under(b.A0, b.A1, null);
        Assert.Same(b.Station, mark?.Station);
        HashSet<Vec3> laser = Enumerable.Range(0, b.Station.Laser.Count).Select(k => b.Station.Laser[k]).ToHashSet();
        Assert.Contains(mark!.Value.Points, laser.Contains);
        double was = b.Error().Turn, drawn = b.Drawn();
        HandMove? done = b.Map.Align(b.Station, b.A0, b.A1, b.B0, b.B1);
        b.Wait(8);
        _out.WriteLine(FormattableString.Invariant($"> {seed} {hit}: {was:F0} deg, laser {drawn * 100:F0} cm off -> {b.Error().Off:F2} m {b.Error().Turn:F1} deg, laser {b.Drawn() * 100:F0} cm off; fitted {done?.Fitted}"));
        Assert.True(Math.Abs(was) > 25 && done is { Fitted: true });
        Assert.True(Math.Abs(b.Error().Turn) < 7 && b.Error().Off < 0.1);
        Assert.True(b.Drawn() < 0.08 && b.Drawn() < drawn);
    }

    /// <summary>A drone that sees a plain wall and little else (its few zones do not tell where along it): the piece is back on the
    /// map, as good as the map was, but not to the centimetre. The second case hangs on a map that was 10 % off before.</summary>
    [Theory]
    [InlineData(7, "Rover+Scout", 60)]
    [InlineData(29, "Tracks+Scout", -75)]
    public void With_little_to_see_the_piece_is_at_least_back_on_the_map(int seed, string kinds, double turn)
    {
        Broken b = Break(seed, kinds.Split('+').Select(Kind).ToArray(), 24, 30, turn * MathUtil.Deg);
        double far = b.Far(), askew = b.Error().Turn;
        HandMove? done = b.Map.Align(b.Station, b.A0, b.A1, b.B0, b.B1);
        b.Wait(8);
        double far2 = b.Far();
        _out.WriteLine(FormattableString.Invariant($"> before the hit {b.Was * 100:F0} % off; {askew:F0} deg, {far * 100:F0} % off -> {b.Error().Off:F2} m {b.Error().Turn:F1} deg, {far2 * 100:F0} % off"));
        Assert.True(Math.Abs(askew) > 45 && done is { Fitted: true });
        Assert.InRange(Math.Abs(b.Error().Turn), 0, 13);
        Assert.InRange(b.Error().Off, 0, 0.3); // (it slid 78 cm along the wall once, with a map as good)
        Assert.InRange(far2, 0, b.Was + 0.04);
    }

    [Fact]
    public void A_piece_in_the_middle_is_moved_alone()
    {
        Broken b = Break(11, new[] { Kind("Scout") }, 14, 30, 60 * MathUtil.Deg, mended: 20);
        double far = b.Far(), off = b.Error().Off;
        HandMove? done = b.Map.Align(b.Station, b.A0, b.A1, b.B0, b.B1);
        b.Wait(4);
        double far2 = b.Far();
        _out.WriteLine(FormattableString.Invariant($"> {far * 100:F0} % off, unit {off:F2} m -> {far2 * 100:F0} % off, unit {b.Error().Off:F2} m, {b.Error().Turn:F0} deg; nodes {done?.From} to {done?.To}, fitted {done?.Fitted}"));
        Assert.True(done is { ToEnd: false });
        Assert.True(far2 < 0.6 * far);
        Assert.InRange(b.Error().Off, 0, off + 0.1);
    }

    [Fact]
    public void Where_nothing_is_mapped_there_is_nothing_to_move()
    {
        Broken b = Break(11, new[] { Kind("Scout") }, 8, 12, 60 * MathUtil.Deg);
        Assert.Null(b.Map.Under(new Vec2(500, 500), new Vec2(502, 500), b.Station));
        Assert.Null(b.Map.Align(b.Station, new Vec2(500, 500), new Vec2(502, 500), b.B0, b.B1));
        Assert.False(b.Map.TakeBack());
        Assert.Same(b.Station, b.Map.Under(b.A0, b.A1, null)?.Station);
        Assert.NotEmpty(b.Map.Under(b.A0, b.A1, null)!.Value.Points);
        // where nobody has been there is nothing to fit to: as it was drawn
        HandMove? done = b.Map.Align(b.Station, b.A0, b.A1, b.B0 + new Vec2(40, 0), b.B1 + new Vec2(40, 0));
        Assert.True(done is { Fitted: false });
        Vec3 mid = done!.Move.Apply(new Vec3((b.A0.X + b.A1.X) / 2, (b.A0.Y + b.A1.Y) / 2, 0));
        Assert.InRange(mid.X, (b.B0.X + b.B1.X) / 2 + 39.99, (b.B0.X + b.B1.X) / 2 + 40.01);
    }

    [Fact]
    public void A_move_can_be_chained_and_undone()
    {
        MapMove a = new(new Vec3(1, 2, 0.1), 0.7), b = new(new Vec3(-3, 0.5, 0), -1.9);
        var p = new Vec3(0.4, -1.3, 0.2);
        Assert.True((a.Then(b).Apply(p) - b.Apply(a.Apply(p))).Length < 1e-12);
        Assert.True((a.Back().Apply(a.Apply(p)) - p).Length < 1e-12);
        MapMove d = SiteMap.Drawn(new Vec2(0, 0), new Vec2(2, 0), new Vec2(5, 1), new Vec2(5, 3));
        Assert.True((d.Apply(new Vec3(0, 0, 0)) - new Vec3(5, 1, 0)).Length < 1e-12);
    }
}
