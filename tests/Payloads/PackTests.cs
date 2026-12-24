using System.Collections.Generic;
using System.Linq;
using Saltopto.Sim;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Play;
using Saltopto.Sim.Robots.Payloads;
using Saltopto.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace Saltopto.Tests.Payloads;

/// <summary>A unit takes along what it likes, up to what it carries, and still walks with it.</summary>
public class PackTests
{
    private readonly ITestOutputHelper _out;
    public PackTests(ITestOutputHelper output) => _out = output;

    public static IEnumerable<object[]> Units => UnitKind.All.Where(u => u.Walker).Select(u => new object[] { u.Name });

    private static Pack Everything => PackItem.All.Aggregate(Pack.Empty, (p, i) => p.With(i, i.Most));
    private static double Added(WalkerParams p, WalkerParams unit) => p.Chassis.BodyMass - unit.Chassis.BodyMass;

    [Theory]
    [MemberData(nameof(Units))]
    public void A_unit_takes_what_it_can_and_still_moves(string name)
    {
        WalkerParams unit = UnitKind.All.First(u => u.Name == name).Design!;
        double bare = 0;
        // nothing, then as much as it carries, taken from the light end of the list and from the heavy one
        Pack heavy = PackItem.All.Reverse().Aggregate(Pack.Empty, (p, i) => { while (p.CanAdd(unit, i)) p = p.With(i, p.Count(i) + 1); return p; });
        foreach (Pack pack in new[] { Pack.Empty, Everything.For(unit), heavy })
        {
            WalkerParams p = pack.On(unit);
            Assert.InRange(Added(p, unit), -1e-9, unit.Chassis.Payload + 1e-6);
            Assert.Equal(pack.MassOn(unit), Added(p, unit), 6);
            var t = new Terrain(20, 0.05);
            t.BuildGrid();
            var w = new World(t);
            WalkerRobot u = w.AddWalker(p, new Rng(3), new Vec2(0, 0), 0);
            w.Run(1);
            u.Input.Velocity = new Vec2(p.Chassis.TopSpeed, 0);
            bool fell = false;
            for (int i = 0; i < 40; i++) { w.Run(0.1); fell |= u.Fallen; }
            if (pack.IsEmpty) bare = u.Position.X;
            _out.WriteLine($"> {name} [{pack}]: +{Added(p, unit) * 1000:F0} of {unit.Chassis.Payload * 1000:F0} g: {u.Position.X:F2} m, fell {fell}");
            Assert.False(fell);
            Assert.True(u.Position.X > 0.75 * bare, "the load stops it");
        }
    }

    [Theory]
    [MemberData(nameof(Units))]
    public void Each_item_alone_gets_onto_the_unit_or_is_refused(string name)
    {
        WalkerParams unit = UnitKind.All.First(u => u.Name == name).Design!;
        foreach (PackItem i in PackItem.All)
        {
            Pack one = Pack.Empty.With(i, 1);
            WalkerParams p = one.On(unit);
            bool taken = Pack.Empty.CanAdd(unit, i);
            Assert.Equal(taken && i.MassOn(unit) > 0, Added(p, unit) > 1e-9);
            Assert.Equal(taken ? one : Pack.Empty, one.For(unit));
        }
    }

    [Fact]
    public void A_pack_keeps_to_its_limits_and_reads_what_it_writes()
    {
        Pack p = Pack.Of("arm", "charge:99", "nonsense", "decoy:2", "shotgun");
        Assert.Equal(PackItem.Find("charge")!.Most, p.Count("charge"));
        Assert.Equal(p, Pack.Of(p.ToString().Split(',')));
        Assert.Equal(0, p.With(PackItem.Find("autoloader")!, 1).Count("shotgun")); // one gun
        Assert.Equal(0, p.With(PackItem.Find("arm")!, 0).Count("arm"));
        Assert.Equal(1, p.Count("arm")); // the first one did not change
    }

    [Fact]
    public void The_hopper_has_no_mounts_and_the_scout_takes_ears_only()
    {
        Assert.Null(PlaySetup.Default().Outfit);
        WalkerParams scout = UnitKind.Scout.Design!;
        Loadout l = Pack.Of("microphone", "decoy", "arm", "turret").On(scout).Loadout;
        Assert.True(l.Has(InstrumentKind.Microphone));
        Assert.Equal(0, l.Decoys);
        Assert.Null(l.Arm);
        Assert.Null(l.Turret);
    }
}
