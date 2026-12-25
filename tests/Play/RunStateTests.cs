using LeftBelow.Sim;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;

namespace LeftBelow.Tests.Play;

public class RunStateTests
{
    [Fact]
    public void A_setup_comes_back_by_the_names_of_what_was_chosen()
    {
        PlaySetup s = PlaySetup.Default(7) with { Unit = UnitKind.Rover, Pack = Pack.Of("arm", "charge:3"), Hazards = HazardLevel.Many, Floors = 3, Return = true };
        var run = new RunState { Setup = SetupState.Of(s), Floors = new[] { new SiteState(new World(new LeftBelow.Sim.Levels.Terrain(14, 0.05)).Keep(0)) }, Team = new[] { new UnitState(0) } };
        RunState? back = RunState.Parse(run.Write());
        Assert.NotNull(back);
        PlaySetup? again = back!.Setup.Build(UnitKind.All, out string? missing);
        Assert.Null(missing);
        Assert.Equal((s.Seed, s.Unit.Name, s.Hazards, s.Floors, s.Return), (again!.Seed, again.Unit.Name, again.Hazards, again.Floors, again.Return));
        Assert.Equal(s.Pack.Items, again.Pack.Items);
        Assert.Null((back.Setup with { Team = new[] { new CrewState("Gone", null, 1, null) } }).Build(UnitKind.All, out missing));
        Assert.Equal("Gone", missing);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("{\"version\":99}")]
    public void What_is_no_run_is_not_read(string text) => Assert.Null(RunState.Parse(text));
}
