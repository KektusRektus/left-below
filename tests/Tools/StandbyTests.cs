using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Tools;

/// <summary>Folded, a unit is on standby: the drive is off. From there it can go into deep sleep, with only its network on.</summary>
public class StandbyTests
{
    private readonly ITestOutputHelper _out;
    public StandbyTests(ITestOutputHelper output) => _out = output;

    public static IEnumerable<object[]> Units => UnitKind.All.Select(u => new object[] { u.Name });

    private static UnitKind Kind(string n) => UnitKind.All.First(k => k.Name == n);
    private static Expedition Go(params (string Unit, Pack Pack)[] team) =>
        new((PlaySetup.Default(7) with { Difficulty = Difficulty.Empty, Hazards = HazardLevel.None }).With(team.Select(t => new Crew(Kind(t.Unit), t.Pack)).ToList()));

    /// <summary>What it takes on average [W].</summary>
    private static double Takes(World w, IRobot r, double seconds)
    {
        double sum = 0;
        int n = (int)(seconds * 100);
        for (int i = 0; i < n; i++) { w.Run(0.01); sum += r.Power.Total; }
        return sum / n;
    }

    private static void Land(World w, IRobot r)
    {
        if (r is WalkerRobot { Drive: Scout } s) s.Input.SitUp = true;
        w.Run(4);
    }

    [Theory]
    [MemberData(nameof(Units))]
    public void Standby_takes_less_and_deep_sleep_only_what_the_network_needs(string name)
    {
        Expedition x = Go((name, Pack.Empty));
        TeamUnit u = x.Team[0];
        World w = u.Site.World;
        IRobot r = u.Robot;
        w.Run(2);
        double up = Takes(w, r, 2);
        Land(w, r);
        Assert.StartsWith("Not", w.Sleep(r));
        Assert.StartsWith("Folding", w.Fold(r));
        w.Run(3);
        double soc = r.Battery.Soc, standby = Takes(w, r, 6);
        Assert.True(r.Battery.Soc < soc, "standby is not for nothing");
        Assert.True(w.Time - u.Link.LastAckTime < 0.5, "it is still on the network");
        Assert.Equal(0, r.Power.Legs + r.Power.Props + r.Power.Winch + r.Power.Lidar);

        Assert.StartsWith("Deep sleep", w.Sleep(r));
        w.Run(1);
        var came = new List<Packet>();
        var before = u.Link.Delivered;
        u.Link.Delivered = (p, t) => { came.Add(p); before?.Invoke(p, t); };
        soc = r.Battery.Soc;
        double asleep = Takes(w, r, 6);
        _out.WriteLine($"> {name}: {up:F2} W up, {standby:F2} W on standby, {asleep:F2} W asleep");
        Assert.True(standby < 0.7 * up);
        Assert.True(asleep < 0.4 * standby);
        Assert.True(asleep >= r.Power.Electronics && r.Power.Electronics > 0);
        Assert.True(r.Battery.Soc < soc);
        Assert.True(came.Count > 10);
        Assert.All(came, p => Assert.True(p is BeatPacket { Asleep: true }));
        Assert.True(w.Time - u.Link.LastAckTime < 0.5, "it can be called");
        Assert.False(u.Lost);

        Assert.StartsWith("Awake", w.Wake(r));
        Assert.True(r.Limp is { Folds: true, Asleep: false });
        w.Sleep(r);
        w.Unfold(r); // straight up from there
        w.Run(3);
        Assert.Null(r.Limp);
        Assert.False(r.Fallen);
        Assert.Contains(came.Skip(1), p => p is TofPacket);
    }

    [Fact]
    public void On_standby_it_goes_on_watching()
    {
        foreach (string name in new[] { "Walker", "Hopper" })
        {
            Expedition x = Go((name, Pack.Of("camera")));
            TeamUnit u = x.Team[0];
            World w = u.Site.World;
            w.Run(2);
            w.Fold(u.Robot);
            w.Run(4);
            var came = new List<Packet>();
            u.Link.Delivered = (p, _) => came.Add(p);
            w.Run(12);
            Assert.Contains(came, p => p is CameraPacket);
            Assert.DoesNotContain(came, p => p is LidarPacket);
        }
    }

    [Fact]
    public void Asleep_it_passes_on_what_the_others_send()
    {
        Expedition x = Go(("Rover", Pack.Empty), ("Rover", Pack.Empty));
        TeamUnit a = x.Team[0], b = x.Team[1];
        World w = a.Site.World;
        w.Run(1);
        w.Fold(a.Robot);
        w.Sleep(a.Robot);
        w.Run(1);
        Assert.Contains(b.Link.Mates, m => ReferenceEquals(m.Link, a.Link));
    }

    [Fact]
    public void Asleep_it_neither_makes_a_noise_nor_does_what_it_is_told()
    {
        Expedition x = Go(("Tracks", Pack.Of("siren", "decoy:1")));
        var r = (WalkerRobot)x.Team[0].Robot;
        World w = x.Team[0].Site.World;
        w.Run(1);
        Assert.True(w.SwitchSiren(r));
        w.Fold(r);
        w.Run(1);
        w.Sleep(r);
        Assert.False(r.SirenOn);
        Assert.False(w.DropDecoy(r));
        w.Wake(r);
        Assert.True(w.DropDecoy(r));
    }

    [Fact]
    public void An_empty_battery_ends_the_sleep_for_good()
    {
        Expedition x = Go(("Walker", Pack.Empty));
        TeamUnit u = x.Team[0];
        World w = u.Site.World;
        w.Run(1);
        w.Fold(u.Robot);
        w.Sleep(u.Robot);
        while (u.Robot.Battery.Soc > 0.0012) u.Robot.Battery.Draw(1, 4, 0.5);
        Assert.False(u.Lost);
        w.Run(60);
        Assert.True(u.Lost);
        Assert.StartsWith("No response", w.Wake(u.Robot));
    }
}
