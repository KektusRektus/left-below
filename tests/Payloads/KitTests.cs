using System;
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

/// <summary>Every unit with every kit: within what it carries, and it still walks with it.</summary>
public class KitTests
{
    private readonly ITestOutputHelper _out;
    public KitTests(ITestOutputHelper output) => _out = output;

    public static IEnumerable<object[]> Units => UnitKind.All.Where(u => u.Walker).Select(u => new object[] { u.Name });

    [Theory]
    [MemberData(nameof(Units))]
    public void A_unit_takes_what_it_can_and_still_moves(string name)
    {
        UnitKind unit = UnitKind.All.First(u => u.Name == name);
        double bare = 0;
        foreach (Kit kit in Kit.All)
        {
            WalkerParams p = kit.Fit(unit.Design!);
            double extra = p.Chassis.BodyMass - unit.Design!.Chassis.BodyMass;
            Assert.InRange(extra, 0, unit.Design.Chassis.Payload + 1e-6);
            var t = new Terrain(20, 0.05);
            t.BuildGrid();
            var w = new World(t);
            WalkerRobot u = w.AddWalker(p, new Rng(3), new Vec2(0, 0), 0);
            w.Run(1);
            u.Input.Velocity = new Vec2(p.Chassis.TopSpeed, 0);
            bool fell = false;
            for (int i = 0; i < 40; i++) { w.Run(0.1); fell |= u.Fallen; }
            if (kit == Kit.Bare) bare = u.Position.X;
            _out.WriteLine($"> {name} {kit.Name}: +{extra * 1000:F0} g, {string.Join(" ", p.Loadout.Instruments)} d{p.Loadout.Decoys} m{p.Loadout.Mines}{(p.Loadout.Flamer is null ? "" : " flamer")}{(p.Loadout.Turret is null ? "" : " turret")}{(p.Loadout.Siren is null ? "" : " siren")} shells {p.Shotgun?.Shells ?? 0}: {u.Position.X:F2} m, fell {fell}");
            Assert.False(fell);
            Assert.True(u.Position.X > 0.75 * bare, "the load stops it");
        }
    }

    [Fact]
    public void The_hopper_has_no_kit_and_the_scout_takes_ears_only()
    {
        Assert.Null(PlaySetup.Default().Outfit);
        Loadout l = Kit.Recon.Fit(UnitKind.Scout.Design!).Loadout;
        Assert.True(l.Has(InstrumentKind.Microphone));
        Assert.Equal(0, l.Decoys);
        Assert.True(l.Mass <= 0.02 + 1e-9);
    }
}
