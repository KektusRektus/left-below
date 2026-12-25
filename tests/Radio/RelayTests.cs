using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Radio;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;

namespace LeftBelow.Tests.Radio;

/// <summary>Relays the robot drops behind itself carry the signal round corners.</summary>
public class RelayTests
{
    [Fact]
    public void A_relay_carries_the_signal_where_the_base_cannot_reach()
    {
        BunkerLevel level = BunkerGenerator.Generate(7);
        var link = new RadioLink(new LinkParams { FadingSigma = 0 }, level.Terrain, new Rng(1), level.Base);
        Vec3 At(Room r) => new(r.Center.X, r.Center.Y, level.Terrain.Height(r.Center.X, r.Center.Y) + 0.1);
        double Rssi(Vec3 p) { link.UpdateChannel(0, p); return link.Rssi; }
        // a room the base reaches, and a dead room that room can see
        var pair = (from a in level.Rooms from b in level.Rooms
                    where Rssi(At(a)) > -80 && Rssi(At(b)) < -95 && link.Hop(At(b) + new Vec3(0, 0, 0.08), At(a) with { Z = At(a).Z - 0.04 }, true).Rssi > -75
                    select (a, b)).FirstOrDefault();
        Assert.NotNull(pair.a);
        Assert.True(link.DropRelay(At(pair.a)));
        Assert.True(Rssi(At(pair.b)) > -92, $"rssi {link.Rssi} behind the relay");
        Assert.NotEqual(0, link.Via);
    }

    /// <summary>What the map draws: hop by hop from the unit to the base, and the weakest hop is the link's own signal.</summary>
    [Fact]
    public void The_route_leads_over_the_relays_to_the_base_and_its_weakest_hop_is_the_signal()
    {
        int relayed = 0, longest = 0;
        for (int seed = 1; seed <= 6; seed++)
        {
            BunkerLevel level = BunkerGenerator.Generate(seed);
            var link = new RadioLink(new LinkParams { FadingSigma = 0, MaxRelays = 8 }, level.Terrain, new Rng(1), level.Base);
            var rng = new Rng(seed);
            Vec3 At(Room r) => new(r.Center.X, r.Center.Y, level.Terrain.Height(r.Center.X, r.Center.Y) + 0.1);
            for (int i = 0; i < 6; i++) link.DropRelay(At(level.Rooms[(int)(rng.NextDouble() * level.Rooms.Count)]));
            foreach (Room room in level.Rooms)
            {
                link.UpdateChannel(0, At(room));
                var way = link.Route();
                Assert.Equal(link.Via, way[0].Node);
                Assert.Equal(0, way[^1].Node);
                Assert.Equal(way.Count, way.Select(h => h.Node).Distinct().Count());
                Assert.Equal(link.Rssi, way.Min(h => h.Rssi), 9);
                if (way.Count > 1) relayed++;
                longest = System.Math.Max(longest, way.Count);
            }
        }
        Assert.True(relayed > 10, $"{relayed} rooms over a relay");
        Assert.True(longest > 2, $"longest way {longest} hops");
    }

    /// <summary>The mesh: a unit in between carries one that is out of reach, without a single relay, and it need not be the
    /// next one to the base.</summary>
    [Fact]
    public void Units_carry_each_other()
    {
        var t = new Terrain(60, 0.1);
        t.BuildGrid();
        var w = new World(t);
        var team = new List<WalkerRobot>();
        foreach (double x in new[] { 26.0, 10.0, -6.0 })
        {
            WalkerRobot u = w.AddWalker(UnitKind.Rover.Design!, new Rng(3), new Vec2(x, 0), 0);
            w.FitRadio(u, new LinkParams { FadingSigma = 0, PathLossExponent = 4.2 }, new Rng(4), new Vec2(-22, 0));
            team.Add(u);
        }
        w.Run(0.2);
        RadioLink far = team[0].Radio!;
        double with = far.Rssi;
        Assert.Same(team[1].Radio, far.ViaMate!.Value.Link);
        var way = far.Route();
        Assert.Equal(3, way.Count); // unit, unit, base
        Assert.Equal(0, way[^1].Node);
        Assert.Equal(with, way.Min(h => h.Rssi), 9);
        // jammed, the one in the middle carries nobody
        team[1].Radio!.JamUntil = w.Time + 5;
        w.Run(0.2);
        Assert.NotSame(team[1].Radio, far.ViaMate?.Link);
        // and with both wrecked it is on its own
        team[1].Hurt(1);
        team[2].Hurt(1);
        w.Run(0.2);
        Assert.Null(far.ViaMate);
        Assert.True(with > far.Rssi + 5, $"{far.Rssi:F0} dBm alone, {with:F0} dBm with the others");
    }

    [Fact]
    public void Only_the_relays_carried_can_be_dropped()
    {
        BunkerLevel level = BunkerGenerator.Generate(7);
        var link = new RadioLink(new LinkParams { MaxRelays = 2 }, level.Terrain, new Rng(1), level.Base);
        var p = new Vec3(level.Spawn.X, level.Spawn.Y, 0.1);
        Assert.True(link.DropRelay(p));
        Assert.True(link.DropRelay(p));
        Assert.False(link.DropRelay(p));
        Assert.Equal(0, link.RelaysLeft);
        Assert.Equal(2, link.RelayVersion);
    }
}
