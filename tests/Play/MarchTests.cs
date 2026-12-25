using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Payloads;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Play;

/// <summary>The intro's team gets into the bunker by itself, on time and on its feet.</summary>
public class MarchTests
{
    private readonly ITestOutputHelper _out;
    public MarchTests(ITestOutputHelper output) => _out = output;

    private const double Door = 26, Last = 13;

    public static IEnumerable<object[]> Units() => UnitKind.All.Select(u => new object[] { u.Name });

    [Theory]
    [MemberData(nameof(Units))]
    public void Every_unit_walks_into_the_door_on_time(string name)
    {
        UnitKind unit = UnitKind.All.First(u => u.Name == name);
        Enters(PlaySetup.Default() with { Unit = unit, Pack = Pack.Of("radar", "thermal", "autoloader", "flamer", "turret") });
    }

    [Fact]
    public void A_whole_team_goes_in_one_after_another()
        => Enters(PlaySetup.Default().With(new[] { new Crew(UnitKind.Heavy, Pack.Of("radar", "thermal", "autoloader", "flamer", "turret")), new Crew(UnitKind.Tracks, Pack.Of("microphone", "arm", "charge:3")), new Crew(UnitKind.Hopper, Pack.Empty), new Crew(UnitKind.Scout, Pack.Empty) }));

    private void Enters(PlaySetup setup)
    {
        var march = new March(setup, Door, Last);
        var inAt = new double[march.Team.Count];
        double[] from = march.Team.Select(m => m.Robot.Position.Y).ToArray();
        bool fell = false;
        while (march.World.Time < Last + 2)
        {
            march.Run(1 / 60.0);
            for (int i = 0; i < inAt.Length; i++)
            {
                if (march.Team[i].Inside && inAt[i] == 0) inAt[i] = march.World.Time;
                fell |= march.Team[i].Robot.Fallen;
            }
        }
        for (int i = 0; i < inAt.Length; i++)
            _out.WriteLine($"{march.Team[i].Crew.Unit.Name}: from {from[i]:F1} m, due {march.Team[i].Due:F1} s, in at {inAt[i]:F1} s, now at {march.Team[i].Robot.Position.X:F2} {march.Team[i].Robot.Position.Y:F2}");
        for (int i = 0; i < inAt.Length; i++) Assert.InRange(inAt[i], march.Team[i].Due - 1.5, march.Team[i].Due + 1);
        Assert.False(fell, "somebody fell");
        Assert.All(march.Team, m => Assert.InRange(m.Robot.Position.X, -0.8, 0.8));
    }
}
