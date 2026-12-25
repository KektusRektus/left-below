using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Base;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Protocol;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Localization;

/// <summary>Relays that know their place are fixed points for the map.</summary>
public class MarkTests
{
    private readonly ITestOutputHelper _out;
    public MarkTests(ITestOutputHelper o) => _out = o;

    /// <summary>A knock turns the drone's odometry by 40 degrees and shifts it: with relays about it finds back.</summary>
    [Fact]
    public void Relays_put_a_unit_that_lost_its_place_back()
    {
        // (bunkers in which it has a relay in sight after the knock)
        int[] seeds = { 1, 2, 4, 6, 7, 8 };
        var off = new double[12];
        System.Threading.Tasks.Parallel.For(0, 12, i =>
        {
            TeamMapResult r = TeamMapScenario.Run(seeds[i / 2], 2, 60, (m, st) => { foreach (var b in st) m.Join(b); },
                kinds: new[] { UnitKind.Rover, UnitKind.Scout }, jolt: 0.7, relays: 10, marks: i % 2 == 1);
            off[i] = r.Units[1];
        });
        int lost = 0;
        for (int i = 0; i < 12; i += 2)
        {
            _out.WriteLine($"> seed {seeds[i / 2]}: {off[i] * 100:F0} cm off without, {off[i + 1] * 100:F0} cm with relays");
            Assert.True(off[i + 1] < 0.25);
            if (off[i] > 1) lost++;
        }
        Assert.True(lost >= 4, "without relays it finds back too: the test shows nothing");
    }

    /// <summary>What goes over the radio is a measurement from the unit, right within its stated error, and only of relays that
    /// had time to find their place and are in plain sight.</summary>
    [Fact]
    public void A_unit_measures_the_relays_it_sees()
    {
        var x = new Expedition(PlaySetup.Default(3) with { Hazards = HazardLevel.None, Pits = PitLevel.None, Unit = UnitKind.Rover });
        TeamUnit u = x.Team[0];
        var got = new List<MarkPacket>();
        u.Link.Delivered = (p, _) => { if (p is MarkPacket m) got.Add(m); };
        World(u).Run(1);
        Vec3 there = u.Robot.Position;
        Assert.True(u.Link.DropRelay(there));
        World(u).Run(LeftBelow.Sim.World.MarkSettle - 0.5);
        Assert.Empty(got);
        World(u).Run(5);
        Assert.InRange(got.Count, 6, 12);
        foreach (MarkSight s in got.SelectMany(m => m.Sights))
        {
            Assert.True((s.At - u.Link.Relays[0]).Length < 0.06);
            Vec3 at = u.Robot.Position + Mat3.FromQuat(u.Robot.Attitude) * s.Seen;
            Assert.True((at - u.Link.Relays[0]).Length < 5 * s.Sigma + 0.02);
        }
        static LeftBelow.Sim.World World(TeamUnit u) => u.Site.World;
    }
}
