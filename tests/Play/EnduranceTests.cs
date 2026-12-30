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
    private static (double Moving, double Standing, double Metres) Of(UnitKind k, Pack? pack = null)
    {
        double way = 0;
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
                for (int k = 0; k < 10; k++) { Vec3 at = r.Position; w.Run(0.1); if (moves) way += MathUtil.Hypot(r.Position.X - at.X, r.Position.Y - at.Y); }
            }
            return 10 / 60.0 / (soc - r.Battery.Soc);
        }
        double moving = Minutes(true);
        return (moving, Minutes(false), way / 10 * 60 * moving);
    }

    [Fact]
    public void Every_unit_has_to_watch_its_battery()
    {
        var got = new (double Moving, double Standing, double Metres)[UnitKind.All.Length];
        Parallel.For(0, got.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i => got[i] = Of(UnitKind.All[i]));
        for (int i = 0; i < got.Length; i++) _out.WriteLine($"> {UnitKind.All[i].Name}: {got[i].Moving:F0} min on the move ({got[i].Metres:F0} m), {got[i].Standing:F0} standing");
        // (the big one carries the work of a whole run: a battery that lasts it out. It no longer slows down by itself, so it takes
        // fewer minutes for more metres: 480 m was what it did in 38 min)
        for (int i = 0; i < got.Length; i++) { Assert.InRange(got[i].Moving, UnitKind.All[i] == UnitKind.Heavy ? 34 : 8, UnitKind.All[i] == UnitKind.Heavy ? 50 : 30); Assert.True(got[i].Standing > got[i].Moving); if (UnitKind.All[i] == UnitKind.Heavy) Assert.True(got[i].Metres > 480); }
    }
}
