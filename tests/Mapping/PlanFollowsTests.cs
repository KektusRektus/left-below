using System;
using System.Threading.Tasks;
using LeftBelow.Base;
using LeftBelow.Base.Exploration;
using LeftBelow.Sim.Play;
using LeftBelow.Tests.Localization;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Mapping;

public class PlanFollowsTests
{
    private readonly ITestOutputHelper _out;
    public PlanFollowsTests(ITestOutputHelper output) => _out = output;

    /// <summary>Relays and loops move the record; the floor plan has to lie where the record does.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(3)]
    public void The_plan_follows_when_relays_move_the_map(int seed)
    {
        // share of the plan's walls that are no walls on a plan made anew from the record at the end, and the plans made aside
        (double Off, int Aside, double Area) Go(double rest)
        {
            SiteMap map = null!;
            TeamMapScenario.Run(seed, 2, 60, (m, st) => { map = m; (m.PlanRest, m.PlanAside) = (rest, 300); foreach (var b in st) m.Join(b); },
                kinds: new[] { UnitKind.Rover, UnitKind.Quadruped }, jolt: 0.7, relays: 10, fort: false, dear: false);
            FloorPlan was = map.Plan!.Copy();
            int aside = map.PlansAside;
            map.PlanAside = int.MaxValue;
            map.Stations[0].Erase(0.05); // (makes the plan anew)
            int walls = 0, off = 0;
            for (int s = 0; s < was.Side * was.Side; s++)
            {
                if (!was.Blocked(s)) continue;
                walls++;
                if (!map.Plan.Blocked(s)) off++;
            }
            return (off / (double)walls, aside, map.Plan.OpenArea);
        }
        var r = new (double Off, int Aside, double Area)[2];
        Parallel.For(0, 2, i => r[i] = Go(i == 0 ? 10 : double.PositiveInfinity));
        _out.WriteLine($"> seed {seed}: {100 * r[0].Off:F1} % of the walls elsewhere ({r[0].Aside} plans aside), {100 * r[1].Off:F1} % when it does not follow; {r[0].Area:F1} / {r[1].Area:F1} m²");
        Assert.True(r[0].Aside > 0);
        Assert.True(r[0].Off < 0.5 * r[1].Off);
    }
}
