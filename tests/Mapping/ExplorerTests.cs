using System;
using LeftBelow.Base;
using LeftBelow.Base.Exploration;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim;
using LeftBelow.Sim.Firmware;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Radio;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Mapping;

/// <summary>The base sends the scout over the edges of the map by itself.</summary>
public class ExplorerTests
{
    private readonly ITestOutputHelper _out;
    public ExplorerTests(ITestOutputHelper output) => _out = output;

    [Theory]
    [InlineData(7)]
    [InlineData(12)]
    [InlineData(31)]
    public void The_scout_looks_through_the_bunker_and_comes_back(int seed)
    {
        BunkerLevel level = BunkerGenerator.Generate(seed, PlaySetup.Default(seed).Bunker);
        var world = new World(level.Terrain);
        WalkerRobot u = world.AddWalker(UnitKind.Scout.Design! with { RetraceOnLinkLoss = true }, new Rng(1), level.Spawn, tofRng: new Rng(2));
        RadioLink link = world.FitRadio(u, new LinkParams { MaxRelays = 1 }, new Rng(4), level.Base);
        var station = new BaseStation(new BaseStationParams { StanceFloor = true, SpinScan = true, PoseGraph = true }, new MapBounds(level.Terrain.Origin, level.Terrain.Size));
        link.Delivered = station.Receive;
        link.CorrectionSource = () => station.Correction;
        var site = new SiteMap();
        site.Join(station);
        TrailPilot pilot = u.Pilot!;
        u.Input.SitUp = false;
        world.Run(1.5);
        double first = site.Plan!.OpenArea;
        var explorer = new Explorer(site);
        int given = 0, returns = 0, crashes = 0;
        bool fell = false, home = false;
        while (world.Time < 240)
        {
            world.Run(0.1);
            if (u.Fallen && !fell) crashes++;
            fell = u.Fallen;
            if (pilot.Steering || fell || world.Time - link.LastAckTime > 0.5) continue;
            if (home) break;
            LegOutcome last = pilot.Returns > returns ? LegOutcome.LostSignal : pilot.GivenUp > given ? LegOutcome.Blocked : LegOutcome.Done;
            (returns, given) = (pilot.Returns, pilot.GivenUp);
            Vec3 at = station.LastFrame!.Value.Position;
            switch (explorer.Next(new Vec2(at.X, at.Y), last, link.Rssi, link.RelaysLeft, u.Battery.Soc))
            {
                case ExplorerStep.Fly: pilot.Take(explorer.Order!); break;
                case ExplorerStep.DropRelay: link.DropRelay(u.Position); break;
                default: home = pilot.GoHome(); if (!home) goto done; break;
            }
        }
    done:
        double off = MathUtil.Hypot(u.Position.X - level.Spawn.X, u.Position.Y - level.Spawn.Y);
        _out.WriteLine($"> seed {seed}: {first:F0} -> {site.Plan.OpenArea:F0} m² open in {world.Time:F0} s, {explorer.Looked} edges looked over, {explorer.Edges} left, {explorer.Why}, lost radio {pilot.Returns}x, blocked {pilot.GivenUp}x, bumps {crashes}, relays left {link.RelaysLeft}, home off {off:F1} m, battery {u.Battery.Soc * 100:F0} %");
        Assert.True(explorer.Looked >= 5);
        Assert.True(site.Plan.OpenArea > 4 * first);
        Assert.True(crashes <= 2);
    }

    [Fact]
    public void A_closed_known_room_has_nothing_to_look_at()
    {
        var plan = new FloorPlan(new MapBounds(-3, 6));
        // seen from the middle: walls 1 m around, floor inside
        var ends = new System.Collections.Generic.List<Vec3>();
        for (int k = 0; k < 720; k++)
        {
            double a = k * Math.PI / 360, c = Math.Cos(a), s = Math.Sin(a), r = 1 / Math.Max(Math.Abs(c), Math.Abs(s));
            ends.Add(new Vec3(r * c, r * s, 0.6));
        }
        for (int i = 0; i < 3; i++) plan.See(new Vec3(0, 0, 0.6), ends, 0);
        Assert.True(plan.Open(plan.Index(new Vec2(0.5, 0.5))));
        Assert.True(plan.Blocked(plan.Index(new Vec2(1.02, 0.3))));
        Assert.True(plan.Unknown(plan.Index(new Vec2(2, 0))));
        Assert.InRange(plan.OpenArea, 3.0, 4.4);
    }
}
