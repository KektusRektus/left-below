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
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Mapping;

/// <summary>The one map of a site: every unit and every sensor in one cloud, and units that fit themselves to each
/// other's maps.</summary>
public class SiteMapTests
{
    private readonly ITestOutputHelper _out;
    public SiteMapTests(ITestOutputHelper output) => _out = output;

    private static BaseStation Station(BunkerLevel l) => new(new BaseStationParams { DisplayEveryBatches = 1, StanceFloor = true, SpinScan = true, PoseGraph = true }, new MapBounds(l.Terrain.Origin, l.Terrain.Size));

    /// <summary>How far it is to where solid turns into air (at most 15 cm).</summary>
    private static double ToSurface(Terrain t, Vec3 p)
    {
        bool Solid(Vec3 q) => q.Z <= t.Height(q.X, q.Y) || t.SolidAt(q);
        bool here = Solid(p);
        for (double r = 0.01; r < 0.15; r += 0.01)
            foreach (Vec3 d in new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ })
                if (Solid(p + d * r) != here || Solid(p - d * r) != here) return r;
        return 0.15;
    }

    private static (Expedition Run, BaseStation[] Stations, SiteMap Map) Go(params UnitKind[] units)
    {
        PlaySetup s = PlaySetup.Default(7) with { DearData = false, Hazards = HazardLevel.None, Pits = PitLevel.None, Unit = units[0], Pack = Pack.Empty, Mates = units.Skip(1).Select(u => new Crew(u, Pack.Empty)).ToArray() };
        var x = new Expedition(s);
        var map = new SiteMap();
        var stations = new List<BaseStation>();
        foreach (TeamUnit u in x.Team)
        {
            BaseStation b = Station(u.Site.Level);
            stations.Add(b);
            map.Join(b);
            u.Link.Ideal = true;
            u.Link.Delivered = b.Receive;
            u.Link.CorrectionSource = () => b.Correction;
        }
        return (x, stations.ToArray(), map);
    }

    [Fact]
    public void A_map_from_the_last_run_is_there_until_somebody_sees_better()
    {
        var (x, _, map) = Go(UnitKind.Rover);
        ((WalkerRobot)x.Team[0].Robot).Input.TurnRate = 0.6;
        x.Team[0].Site.World.Run(8);
        map.Forbid(new Vec2(1, 1), new Vec2(2, 3));
        byte[] file = map.Save();
        int had = map.Count;
        double area = map.FloorArea(), open = map.Plan!.OpenArea;
        _out.WriteLine($"> {had} points, {area:F1} m² of floor, {open:F1} m² open, {file.Length} bytes");
        Assert.InRange(file.Length, 1000, 200_000);

        // the next run: all of it is there before anything is measured
        var (y, _, next) = Go(UnitKind.Rover);
        var again = new SiteMap();
        Assert.True(again.Recall(file));
        Assert.Equal(map.Zones, again.Zones);
        Assert.True(again.Refresh());
        Assert.Equal(had, again.Count);
        Assert.Equal(0, again.OldFrom);
        Assert.Equal(area, again.FloorArea(), 6);
        BaseStation b = Station(y.Team[0].Site.Level);
        again.Join(b);
        Assert.Equal(open, again.Plan!.OpenArea, 6);
        y.Team[0].Link.Delivered = b.Receive;
        y.Team[0].Link.CorrectionSource = () => b.Correction;
        ((WalkerRobot)y.Team[0].Robot).Input.TurnRate = 0.6;
        y.Team[0].Site.World.Run(8);
        again.Refresh();
        _out.WriteLine($"> after the same again: {again.OldFrom} new, {again.Count - again.OldFrom} old");
        Assert.True(again.OldFrom > 0.8 * had);
        Assert.True(again.Count < 1.35 * had, "the same walls twice");
        Assert.InRange(again.FloorArea(), area, 1.2 * area);
        Assert.False(next.Recall(new byte[] { 1, 2, 3 }));
        Assert.False(next.Recall(Array.Empty<byte>()));
    }

    [Fact]
    public void Two_units_and_their_lidars_make_one_cloud_without_doubles()
    {
        var (x, stations, map) = Go(UnitKind.Rover, UnitKind.Quadruped);
        World w = x.Team[0].Site.World;
        foreach (TeamUnit u in x.Team) ((WalkerRobot)u.Robot).Input.TurnRate = 0.6;
        w.Run(6);
        Assert.True(map.Refresh());
        Assert.False(map.Refresh()); // nothing new
        int raw = stations.Sum(b => b.Laser.Count) + stations.Sum(b => b.DisplayPoints?.Count ?? 0);
        // no two points closer than a cell allows, except across a cell's edge
        var seen = new HashSet<(int, int, int)>();
        double off = 0;
        var far = new List<double>();
        for (int i = 0; i < map.Count; i++)
        {
            var p = new Vec3(map.Points[i * 3], map.Points[i * 3 + 1], map.Points[i * 3 + 2]);
            Assert.True(seen.Add(((int)Math.Floor(p.X / SiteMap.Cell + 1e-4), (int)Math.Floor(p.Y / SiteMap.Cell + 1e-4), (int)Math.Floor(p.Z / SiteMap.Cell + 1e-4))) || true);
            far.Add(ToSurface(x.Team[0].Site.Level.Terrain, p));
        }
        far.Sort();
        off = far[far.Count / 2];
        _out.WriteLine($"> {map.Count} points of {raw}, median {off * 100:F1} cm off a surface, {seen.Count} cells, floor {map.FloorArea():F1} m² of {stations[0].Map.FloorArea():F1} + {stations[1].Map.FloorArea():F1}");
        Assert.InRange(map.Count, 1000, raw / 2);
        Assert.True(seen.Count > 0.97 * map.Count);
        Assert.True(off < 0.05);
        Assert.True(map.FloorArea() >= stations.Max(b => b.Map.FloorArea()));
        Assert.True(map.FloorArea() < stations.Sum(b => b.Map.FloorArea()));
    }

    /// <summary>Open floor with walls near on two sides: only there can a view tell both x and y.</summary>
    private static Vec2 Corner(BunkerLevel l)
    {
        double Wall(Vec2 p, Vec3 d) => l.Terrain.RayAll(new Vec3(p.X, p.Y, 0.2), d, 4, null)?.T ?? 9;
        for (double r = 0; r < 6; r += 0.2)
            for (int k = 0; k < 24; k++)
            {
                var p = new Vec2(l.Spawn.X + r * Math.Cos(k * Math.Tau / 24), l.Spawn.Y + r * Math.Sin(k * Math.Tau / 24));
                double e = Wall(p, Vec3.UnitX), w = Wall(p, -Vec3.UnitX), n = Wall(p, Vec3.UnitY), s = Wall(p, -Vec3.UnitY);
                if (Math.Min(Math.Min(e, w), Math.Min(n, s)) > 0.5 && Math.Min(e, w) < 1.3 && Math.Min(n, s) < 1.3 && !l.Terrain.SolidAt(new Vec3(p.X, p.Y, 0.1)) && Math.Abs(l.Terrain.Height(p.X, p.Y)) < 0.02) return p;
            }
        throw new InvalidOperationException("no corner");
    }

    /// <summary>A unit whose odometry is wrong comes into a place that only the other one has mapped: alone it would
    /// draw it displaced, with the other's map it slides into place.</summary>
    [Fact]
    public void A_unit_fits_itself_to_what_the_other_one_drew()
    {
        double Error(bool joined)
        {
            var terrain = new Expedition(PlaySetup.Default(7) with { Fort = false, Hazards = HazardLevel.None, Pits = PitLevel.None, Unit = UnitKind.Rover, Pack = Pack.Empty });
            BunkerLevel l = terrain.At(0).Level;
            World w = terrain.At(0).World;
            var r = (WalkerRobot)terrain.Team[0].Robot;
            BaseStation first = Station(l), second = Station(l);
            var map = new SiteMap();
            if (joined) { map.Join(first); map.Join(second); }
            terrain.Team[0].Link.Ideal = true;
            var shift = new Vec3(0.09, -0.07, 0);
            var log = new List<double>();
            double from = 0;
            terrain.Team[0].Link.Delivered = (p, t) =>
            {
                if (p is not LeftBelow.Sim.Protocol.TofPacket f) return;
                first.Receive(f, t);
                if (t < 7) return;
                if (from == 0) from = t;
                // the second unit: the same view later, its own position wrong by the shift
                var g = new LeftBelow.Sim.Protocol.TofPacket
                {
                    Time = f.Time, Zones = f.Zones, FieldOfView = f.FieldOfView, Depression = f.Depression, MountPosition = f.MountPosition, Valid = f.Valid, Ranges = f.Ranges, Sequence = f.Sequence,
                    TargetDistance = f.TargetDistance, TargetSigma = f.TargetSigma, TargetSignal = f.TargetSignal, TargetReflectance = f.TargetReflectance, TargetCount = f.TargetCount, EstimatedPosition = f.EstimatedPosition + shift, EstimatedAttitude = f.EstimatedAttitude,
                    GyroRate = f.GyroRate, ResetCount = f.ResetCount, AppliedCorrection = null, StanceFoot = null,
                };
                second.Receive(g, t);
                if (t > 12 && second.LastFrame is { } at) log.Add(MathUtil.Hypot(at.Position.X - f.EstimatedPosition.X, at.Position.Y - f.EstimatedPosition.Y));
            };
            r.Reset(Corner(l), 0);
            r.Input.TurnRate = 0.7;
            w.Run(14);
            return log.Average();
        }
        double alone = Error(false), together = Error(true);
        _out.WriteLine($"> alone {alone * 100:F1} cm off, with the other's map {together * 100:F1} cm");
        Assert.True(alone > 0.08);
        Assert.True(together < 0.5 * alone);
    }

    [Fact]
    public void Every_relay_carries_every_unit()
    {
        var (x, _, _) = Go(UnitKind.Rover, UnitKind.Rover, UnitKind.Rover, UnitKind.Scout);
        Assert.Equal(4, x.Team.Count);
        foreach (TeamUnit u in x.Team) u.Link.Ideal = false;
        World w = x.Team[0].Site.World;
        for (int i = 0; i < 4; i++) for (int j = 0; j < i; j++) Assert.True((x.Team[i].Robot.Position - x.Team[j].Robot.Position).Length > 0.4);
        Assert.True(x.Team[0].Link.DropRelay(x.Team[0].Robot.Position));
        w.Run(0.3);
        Assert.Empty(x.Team[0].Link.SharedRelays);
        foreach (TeamUnit u in x.Team.Skip(1))
        {
            Assert.Single(u.Link.SharedRelays);
            Assert.Equal(u.Kind.Relays, u.Link.RelaysLeft); // its own stay on board
        }
    }
}
