using System;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Payloads;

/// <summary>The spinning lidar is a part to take along, and an arm stands in its way.</summary>
public class LidarModuleTests
{
    private readonly ITestOutputHelper _out;
    public LidarModuleTests(ITestOutputHelper output) => _out = output;
    private static readonly PackItem Lidar = PackItem.Find(PartCatalogue.Lidar)!;

    [Fact]
    public void A_unit_of_the_depot_has_a_lidar_when_it_was_packed()
    {
        foreach (UnitKind u in UnitKind.All)
        {
            Rack r = u.RackOf(true);
            Assert.Equal(u.Lidar, Pack.Empty.CanAdd(r, Lidar));
            if (u.Design is null) continue;
            WalkerParams with = Pack.Of("lidar").On(u.BareDesign!), without = Pack.Empty.On(u.BareDesign!);
            Assert.False(without.HasLidar);
            Assert.Equal(u.Lidar, with.HasLidar);
            if (u.Lidar) Assert.Equal(Lidar.Part.Mass, with.Chassis.BodyMass - without.Chassis.BodyMass, 6);
            // a quick run has it on, unless it is left at home
            Assert.Equal(u.Lidar, Pack.Empty.On(u.Design).HasLidar);
            Assert.False(Pack.Of("-lidar").On(u.Design).HasLidar);
        }
        PlaySetup s = PlaySetup.Default(3) with { Unit = UnitKind.Rover, Bare = true };
        Assert.Null(((WalkerRobot)new Expedition(s).Team[0].Robot).Lidar);
        Assert.NotNull(((WalkerRobot)new Expedition(s with { Pack = Pack.Of("lidar") }).Team[0].Robot).Lidar);
    }

    [Fact]
    public void Whoever_had_one_built_in_keeps_it()
    {
        var c = new Career
        {
            Seed = 9, Techs = new[] { "hopper", "relay", "rover", "tracks", "camera" },
            Units = new[] { new Owned("Rover") { Pack = Pack.Of("camera") }, new Owned("Hopper"), new Owned("Tracks") },
            Places = new[] { new PlaceState(0) { Wrecks = new[] { new Wreck(new Owned("Rover") { Name = "Tin" }, 0, 1, 1, 0) } } },
        };
        // written by this version it stays as it is
        Career now = Career.Read(c.Write())!;
        Assert.False(now.Has("lidar"));
        Assert.Equal(0, now.Units[0].Pack!.Count("lidar"));
        // one from before has it on everything that had one
        string old = System.Text.RegularExpressions.Regex.Replace(c.Write(), "\"practice\":\\s*\\{[^}]*\\},?", "");
        Assert.DoesNotContain("practice", old);
        Career kept = Career.Read(old)!;
        Assert.True(kept.Has("lidar"));
        Assert.Equal(new[] { 1, 0, 1 }, kept.Units.Select(u => u.Pack?.Count("lidar") ?? 0));
        Assert.Equal(1, kept.Units[0].Pack!.Count("camera"));
        Assert.Equal(1, kept.Places[0].Wrecks[0].Unit.Pack!.Count("lidar"));
        Assert.False(Career.Read(System.Text.RegularExpressions.Regex.Replace(new Career().Write(), "\"practice\":\\s*\\{[^}]*\\},?", ""))!.Has("lidar")); // (who had only a hopper has nothing to keep)

        // and so has a run that was under way
        var run = new Expedition(PlaySetup.Default(3) with { Unit = UnitKind.Rover, Bare = true });
        string text = run.Save().Write();
        Assert.Equal(0, RunState.Parse(text)!.Setup.Team[0].Pack!.Count("lidar"));
        string before = System.Text.RegularExpressions.Regex.Replace(text, "\"practised\":\\s*\\{[^}]*\\},?", "");
        Assert.Equal(1, RunState.Parse(before)!.Setup.Team[0].Pack!.Count("lidar"));
    }

    /// <summary>How many points come back from each sixth of the way round, the first one straight ahead, in a round hall.</summary>
    private static int[] Round(string pack, UnitKind kind, bool led)
    {
        var t = new Terrain(8, 0.05);
        for (int i = 0; i < 48; i++) { double a = i * Math.Tau / 48; t.AddBox(new Vec3(2.5 * Math.Cos(a), 2.5 * Math.Sin(a), 1), new Vec3(0.1, 0.4, 2), Materials.Concrete, "wall", a); }
        t.BuildGrid();
        var w = new World(t);
        WalkerRobot u = w.AddWalker(Pack.Of(pack).On(kind.Design!), new Rng(1), default, 0, lidarRng: new Rng(4));
        w.Run(0.4);
        if (led) { w.Lead(u); u.Hand!.Order(new Vec3(0.3, 0, 0.1), false); w.Run(2); }
        var n = new int[6];
        var link = w.FitRadio(u, new LeftBelow.Sim.Radio.LinkParams { WallLossPerMetre = 0 }, new Rng(5), new Vec2(-1, 0));
        link.Delivered = (p, _) =>
        {
            if (p is not LidarPacket l) return;
            for (int i = 0; i < l.Range.Length; i++)
            {
                Vec3 d = LidarGeometry.Direction(l.Head[i], l.Fast[i], l.Tilt);
                n[(int)Math.Floor((Math.Atan2(d.Y, d.X) + Math.Tau + Math.PI / 6) / (Math.PI / 3)) % 6]++;
            }
        };
        w.Run(2);
        return n;
    }

    [Theory]
    [InlineData("Tracks", "arm")]
    [InlineData("Tracks", "rig")]
    [InlineData("Heavy", "saw")]
    [InlineData("Biped", "arm")]
    public void An_arm_stands_in_the_way_of_the_lidar_behind_it(string unit, string arm)
    {
        UnitKind k = UnitKind.All.First(u => u.Name == unit);
        WalkerParams p = Pack.Of(arm).On(k.Design!);
        Assert.True(p.Lidar.Position.X < 0 && k.Design!.Lidar.Position.X > 0, "it moved to the back");
        int[] free = Round("camera", k, false), folded = Round(arm, k, false), led = Round(arm, k, true);
        _out.WriteLine($"> {unit}: free {string.Join(" ", free)}; {arm} folded {string.Join(" ", folded)}; led {string.Join(" ", led)}");
        Assert.True(folded[0] < 0.9 * free[0], "nothing in the way ahead");
        Assert.True(folded[0] > 0.1 * free[0], "blind ahead");
        Assert.NotEqual(folded[0], led[0]); // (it is where the arm is, not a hole in the picture)
        Assert.True(folded[3] > free[3], "it sees no better to the back");
    }
}
