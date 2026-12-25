using System;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim;
using LeftBelow.Sim.Firmware;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Mapping;

/// <summary>The mapped area a job counts: floor that is on the map stays on it, whatever the unit does at the moment.</summary>
public class FloorAreaTests(ITestOutputHelper o)
{
    [Theory]
    [InlineData(7)]
    [InlineData(11)]
    [InlineData(21)]
    [InlineData(4)]
    [InlineData(33)]
    public void A_hop_or_a_fall_does_not_take_the_floor_off_the_map(int seed)
    {
        var x = new Expedition(PlaySetup.Default(seed) with { Hazards = HazardLevel.None, Pits = PitLevel.None, Difficulty = Difficulty.Empty, Unit = UnitKind.Hopper, Pack = Pack.Empty });
        Site site = x.At(0);
        BunkerLevel l = site.Level;
        var h = (Hopper)x.Team[0].Robot;
        var station = new BaseStation(new BaseStationParams { DisplayEveryBatches = 1, StanceFloor = true, SpinScan = true, PoseGraph = true, DetectMotion = true, LidarMatch = true }, new MapBounds(l.Terrain.Origin, l.Terrain.Size));
        var map = new SiteMap();
        map.Join(station);
        x.Team[0].Link.Ideal = true;
        x.Team[0].Link.Delivered = (p, t) => station.Receive(p, t);
        x.Team[0].Link.CorrectionSource = () => station.Correction;
        double most = 0, worst = 1, lowest = 0;
        void Look(double seconds)
        {
            for (double end = site.World.Time + seconds; site.World.Time < end;)
            {
                site.World.Run(0.25);
                double area = map.FloorArea();
                most = Math.Max(most, area);
                if (most > 5) worst = Math.Min(worst, area / most);
                lowest = Math.Min(lowest, station.Map.FloorZ ?? 0);
            }
        }
        h.Input.YawRate = 1.5;
        Look(5);
        h.Input.YawRate = 0;
        foreach (Vec2 t in new[] { l.Spawn + new Vec2(0, 1.5), l.Spawn + new Vec2(1.0, 1.5), l.Spawn })
        {
            h.Assist.GoTo(t, site.World.Time);
            for (int i = 0; i < 60 && h.Assist.State == GoToState.Going; i++) Look(0.25);
        }
        Look(2);
        o.WriteLine($"> {seed} most {most:F1} m², least after that {worst * 100:F0} %; the floor under the unit went down to {lowest * 100:F0} cm{(h.Fallen ? ", it fell" : "")}");
        Assert.True(most > 5);
        Assert.True(worst > 0.9, $"fell to {worst * 100:F0} %");
    }
}
