using System;
using System.Diagnostics;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Mapping;

/// <summary>The operator takes back the last seconds of the record, and the map is as if they had never come in.</summary>
public class EraseTests
{
    private readonly ITestOutputHelper _out;
    public EraseTests(ITestOutputHelper output) => _out = output;

    private sealed class Run
    {
        public readonly World World;
        public readonly WalkerRobot Unit;
        public readonly BaseStation Station;
        public readonly SiteMap Site = new();
        public readonly Terrain Terrain;
        /// <summary>What happens to a packet's pose on the way (the tumble).</summary>
        public Func<TofPacket, TofPacket>? Bend;

        public Run(int seed = 7)
        {
            var x = new Expedition(PlaySetup.Default(seed) with { Hazards = HazardLevel.None, Pits = PitLevel.None, Unit = UnitKind.Rover, Pack = Pack.Empty });
            BunkerLevel l = x.At(0).Level;
            Terrain = l.Terrain;
            World = x.At(0).World;
            Unit = (WalkerRobot)x.Team[0].Robot;
            Station = new BaseStation(new BaseStationParams { DisplayEveryBatches = 1, StanceFloor = true, SpinScan = true, PoseGraph = true, DetectMotion = true }, new MapBounds(l.Terrain.Origin, l.Terrain.Size));
            Site.Join(Station);
            x.Team[0].Link.Ideal = true;
            x.Team[0].Link.Delivered = (p, t) => Station.Receive(p is TofPacket f && Bend is not null ? Bend(f) : p, t);
            Unit.Input.TurnRate = 0.6;
        }

        public double Off() => BaseStationPropertyTests.TruthError(Station.Map, Terrain).P90;
    }

    private static TofPacket Moved(TofPacket f, Vec3 by, Quat turn) => new()
    {
        Time = f.Time, Zones = f.Zones, FieldOfView = f.FieldOfView, Depression = f.Depression, MountPosition = f.MountPosition, Valid = f.Valid, Ranges = f.Ranges, Sequence = f.Sequence,
        TargetDistance = f.TargetDistance, TargetSigma = f.TargetSigma, TargetSignal = f.TargetSignal, TargetReflectance = f.TargetReflectance, TargetCount = f.TargetCount,
        EstimatedPosition = f.EstimatedPosition + by, EstimatedAttitude = turn * f.EstimatedAttitude, GyroRate = f.GyroRate, ResetCount = f.ResetCount, AppliedCorrection = null, StanceFoot = null,
    };

    [Fact]
    public void The_map_goes_back_to_what_it_was()
    {
        var r = new Run();
        r.World.Run(6);
        int frames = r.Station.Matcher.Log.Count, cells = r.Station.Map.Count, far = r.Station.Sweeps.Count;
        double open = r.Site.Plan!.OpenArea;
        r.World.Run(5);
        Assert.True(r.Station.Map.Count > cells);
        var gone = r.Station.Erase(5);
        _out.WriteLine($"> {gone.Frames} frames and {gone.Points} points taken back; cells {cells} then, {r.Station.Map.Count} now; lidar {far} / {r.Station.Sweeps.Count}; open {open:F1} / {r.Site.Plan.OpenArea:F1} m²");
        Assert.InRange(r.Station.Matcher.Log.Count, frames - 6, frames + 6);
        Assert.InRange(r.Station.Map.Count, 0.95 * cells, 1.05 * cells);
        Assert.InRange(r.Station.Sweeps.Count, 0.95 * far, 1.05 * far);
        Assert.InRange(r.Site.Plan.OpenArea, 0.9 * open, 1.1 * open);
        // again, at once: the five seconds before those
        int kept = r.Station.Matcher.Log.Count;
        r.Station.Erase(3);
        double three = 3 / r.Unit.Tof!.Period; // frames in 3 s (they are worked off six at a time)
        Assert.InRange(kept - r.Station.Matcher.Log.Count, three - 6, three + 6);
        // everything, and more than there is
        r.Station.Erase(60);
        Assert.Equal(0, r.Station.Map.Count);
        r.World.Run(30 * r.Unit.Tof!.Period); // (30 frames)
        Assert.True(r.Station.Map.Count > 200);
    }

    /// <summary>A tumble: for four seconds the unit is wrong about where it is and how it lies, and its odometry stays off by
    /// 40 cm and 8 degrees. Erased, the map is clean, and the unit finds its place in it.</summary>
    [Fact]
    public void After_a_tumble_the_mess_goes_and_the_unit_finds_itself()
    {
        (double Off, double Lost) Go(bool erase)
        {
            var r = new Run();
            r.World.Run(12);
            double t0 = r.World.Time;
            var rng = new Rng(3);
            var by = new Vec3(0.3, -0.26, 0);
            Quat turn = Quat.FromAxisAngle(Vec3.UnitZ, 8 * MathUtil.Deg);
            r.Bend = f =>
            {
                double s = f.Time - t0;
                if (s >= 4) return Moved(f, by, turn);
                Quat q = Quat.FromAxisAngle(new Vec3(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, 0.2).Normalized(), 1.5 * s);
                return Moved(f, by * (s / 4), q);
            };
            r.World.Run(4.2);
            double mess = r.Off();
            if (erase) r.Station.Erase(5);
            r.World.Run(12);
            Vec3 at = r.Station.LastFrame!.Value.Position;
            double lost = MathUtil.Hypot(at.X - r.Unit.Position.X, at.Y - r.Unit.Position.Y);
            _out.WriteLine($"> erase {erase}: right after the tumble 90 % of the cells within {mess * 100:F0} cm of the truth, at the end within {r.Off() * 100:F0} cm; the unit is {lost * 100:F0} cm off");
            return (r.Off(), lost);
        }
        var left = Go(false);
        var erased = Go(true);
        Assert.True(erased.Off < 0.08);
        Assert.True(erased.Off < 0.7 * left.Off);
        Assert.True(erased.Lost < 0.10);
    }

    /// <summary>In whatever room: it does not settle for a place where half of what it sees lies on the map.</summary>
    [Fact]
    public void After_a_tumble_the_unit_finds_itself_in_many_bunkers()
    {
        var lines = new string[12];
        var lost = new double[12];
        System.Threading.Tasks.Parallel.For(0, 12, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            var r = new Run(i + 1);
            r.World.Run(12);
            double t0 = r.World.Time;
            var by = new Vec3(0.3, -0.26, 0);
            Quat turn = Quat.FromAxisAngle(Vec3.UnitZ, 8 * MathUtil.Deg);
            r.Bend = f => Moved(f, by * Math.Min(1, (f.Time - t0) / 4), turn);
            r.World.Run(4.2);
            r.Station.Erase(5);
            r.World.Run(12);
            Vec3 at = r.Station.LastFrame!.Value.Position;
            lost[i] = MathUtil.Hypot(at.X - r.Unit.Position.X, at.Y - r.Unit.Position.Y);
            lines[i] = $"> seed {i + 1}: {lost[i] * 100:F0} cm off";
        });
        foreach (string l in lines) _out.WriteLine(l);
        Assert.All(lost, l => Assert.InRange(l, 0, 0.10));
    }

    [Fact]
    public void It_is_quick_enough_after_a_long_run()
    {
        var r = new Run();
        r.World.Run(60);
        var w = Stopwatch.StartNew();
        r.Station.Erase(5);
        double ms = w.Elapsed.TotalMilliseconds;
        _out.WriteLine($"> after {r.Station.Matcher.Log.Count} frames: {ms:F0} ms");
        Assert.True(ms < 5000);
    }
}
