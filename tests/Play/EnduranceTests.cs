using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Play;

/// <summary>How long units last in the game: long enough for a job, too short not to think about it.</summary>
public class EnduranceTests
{
    private readonly ITestOutputHelper _out;
    public EnduranceTests(ITestOutputHelper output) => _out = output;

    /// <summary>Minutes at a brisk pace with what it goes in with, and standing.</summary>
    private static (double Moving, double Standing) Of(UnitKind k, Pack? pack = null)
    {
        double Minutes(bool moves)
        {
            var x = new Expedition(PlaySetup.Default(7) with { Unit = k, Pack = pack ?? Pack.Empty, Hazards = HazardLevel.None, Fauna = Fauna.Stalkers });
            World w = x.Team[0].Site.World;
            IRobot r = x.Team[0].Robot;
            w.Run(2);
            double soc = r.Battery.Soc;
            for (int i = 0; i < 10; i++)
            {
                if (moves && r is WalkerRobot u) (u.Input.Velocity, u.Input.TurnRate) = (new Vec2(0.7 * u.Params.Chassis.TopSpeed, 0), 0.5 * u.Params.Chassis.TopTurn);
                if (moves && r is Hopper h) h.Input.Jump = true;
                w.Run(1);
            }
            return 10 / 60.0 / (soc - r.Battery.Soc);
        }
        return (Minutes(true), Minutes(false));
    }

    [Fact]
    public void Every_unit_has_to_watch_its_battery()
    {
        var got = new (double Moving, double Standing)[UnitKind.All.Length];
        Parallel.For(0, got.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i => got[i] = Of(UnitKind.All[i]));
        for (int i = 0; i < got.Length; i++) _out.WriteLine($"> {UnitKind.All[i].Name}: {got[i].Moving:F0} min on the move, {got[i].Standing:F0} standing");
        // (the big one carries the work of a whole run: a battery that lasts it out)
        for (int i = 0; i < got.Length; i++) { Assert.InRange(got[i].Moving, UnitKind.All[i] == UnitKind.Heavy ? 38 : 8, UnitKind.All[i] == UnitKind.Heavy ? 50 : 30); Assert.True(got[i].Standing > got[i].Moving); }
    }
}
