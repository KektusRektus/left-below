using System;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Play;

/// <summary>Floors, the freight lift, a second unit and its fibre.</summary>
public class ExpeditionTests
{
    private readonly ITestOutputHelper _out;
    public ExpeditionTests(ITestOutputHelper output) => _out = output;

    private static PlaySetup Setup(int seed, int floors = 3) => PlaySetup.Default(seed) with { Floors = floors, Return = true, Unit = UnitKind.Rover, Pack = Pack.Of("microphone", "environment", "arm", "charge") };
    private static MissionEvidence Nothing(Site s) => new(0, (_, _) => 0);
    private static MissionEvidence Everything(Site s) => new(99, (_, _) => 9999, (_, _) => 9999);

    /// <summary>Sets the unit down somewhere else on its floor.</summary>
    private static void Put(TeamUnit u, Vec2 at) => ((WalkerRobot)u.Robot).Drive.Reset(at, 0);

    [Fact]
    public void Every_floor_but_the_last_has_a_lift_a_unit_can_reach()
    {
        int without = 0;
        for (int seed = 1; seed <= 12; seed++)
        {
            PlaySetup s = Setup(seed);
            for (int f = 0; f < 3; f++)
            {
                BunkerLevel l = BunkerGenerator.Generate(s.SeedOf(f), s.BunkerAt(f));
                if (f == 2) { Assert.Null(l.Lift); continue; }
                if (l.Lift is not { } lift) { without++; continue; }
                double away = MathUtil.Hypot(lift.X - l.Spawn.X, lift.Y - l.Spawn.Y);
                Assert.True(away > 3, $"seed {seed} floor {f}: {away:F1} m");
                Assert.False(l.Terrain.SolidAt(new Vec3(lift.X, lift.Y, 0.3)));
                Assert.All(l.Salvage, i => Assert.False(MathUtil.Hypot(i.At.X - lift.X, i.At.Y - lift.Y) < 0.05));
            }
        }
        Assert.Equal(0, without);
    }

    [Fact]
    public void The_lift_takes_the_unit_down_with_what_it_carries_and_back_to_where_it_was()
    {
        var x = new Expedition(Setup(7));
        TeamUnit u = x.Team[0];
        var w = (WalkerRobot)u.Robot;
        World top = u.Site.World;
        top.Run(0.5);
        Assert.Equal("Not on lift, not at entry", MoveAnd(u, new Vec2(u.Site.Level.Lift!.Value.X + 0.9, u.Site.Level.Lift.Value.Y), x));
        Put(u, u.Site.Level.Lift.Value);
        top.Run(0.2);
        w.Basket.Add(SalvageKind.All[1]);
        w.Hurt(0.3);
        u.Link.DropRelay(w.Position);
        int relays = u.Link.RelaysLeft;
        double soc = w.Battery.Soc;
        Assert.Contains("level 2", x.Use(u));
        Assert.Null(x.Step());
        top.Run(Expedition.RideTime + 0.1);
        Assert.Same(u, x.Step());
        var below = (WalkerRobot)u.Robot;
        Assert.NotSame(w, below);
        Assert.Equal(1, u.Site.Floor);
        Assert.Empty(top.Units);
        Assert.Single(below.Basket);
        Assert.Equal(0.7, below.Integrity, 6);
        Assert.Equal(relays, u.Link.RelaysLeft);
        Assert.InRange(below.Battery.Soc, soc - 0.01, soc);
        double stopped = top.Time;
        u.Site.World.Run(1);
        Assert.Equal(LiftUse.Up, x.Offers(u));
        x.Use(u);
        u.Site.World.Run(Expedition.RideTime + 0.1);
        x.Step();
        Assert.Same(w, u.Robot);
        Assert.Equal(stopped, top.Time);
        Assert.Single(w.Basket);
        Assert.Empty(below.Basket);
        // out: hand over, then pull out before the work is done
        Put(u, u.Site.Level.Spawn);
        Assert.Contains("delivered", x.Use(u));
        Assert.Equal(1, w.Battery.Soc);
        Assert.Equal(SalvageKind.All[1].Value, x.HauledValue);
        x.Use(u);
        Assert.Equal(MissionResult.Failed, x.Result);
        Assert.Contains("before", x.FailReason);
    }

    private static string MoveAnd(TeamUnit u, Vec2 at, Expedition x) { Put(u, at); return x.Use(u); }

    [Fact]
    public void The_target_below_and_the_way_back_make_a_success()
    {
        var x = new Expedition(Setup(3, 2));
        TeamUnit u = x.Team[0];
        x.Check(Everything);
        Assert.False(x.GoalMet);
        Put(u, u.Site.Level.Lift!.Value);
        x.Use(u);
        u.Site.World.Run(Expedition.RideTime + 0.1);
        x.Step();
        x.Check(Nothing);
        Assert.False(x.GoalMet);
        Assert.Equal(3, u.Site.Mission.Objectives.Count);
        x.Check(Everything);
        Assert.True(x.GoalMet);
        Assert.Equal(MissionResult.Running, x.Result);
        x.Use(u);
        u.Site.World.Run(Expedition.RideTime + 0.1);
        x.Step();
        Put(u, u.Site.Level.Spawn);
        x.Use(u);
        x.Use(u);
        x.Check(Nothing);
        Assert.Equal(MissionResult.Complete, x.Result);
    }

    [Fact]
    public void A_unit_on_a_fibre_is_a_base_station_for_the_other()
    {
        PlaySetup s = Setup(7, 1) with { Difficulty = Difficulty.Calm, Mates = new[] { new Crew(UnitKind.Quadruped, Pack.Of("microphone", "thermal", "fibre", "decoy")) } };
        var x = new Expedition(s);
        Assert.Equal(2, x.Team.Count);
        TeamUnit a = x.Team[0], b = x.Team[1];
        World w = a.Site.World;
        Assert.Same(w, b.Site.World);
        Assert.True((a.Robot.Position - b.Robot.Position).Length > 0.5);
        var tied = (WalkerRobot)b.Robot;
        w.Run(0.5);
        Assert.True(b.Link.Wired);
        // both far away: without the fibre there is no link
        Room far = a.Site.Level.Rooms.OrderByDescending(r => MathUtil.Hypot(r.Center.X - a.Site.Level.Base.X, r.Center.Y - a.Site.Level.Base.Y)).First(r => r.Big);
        Put(a, far.Center);
        w.Run(0.3);
        double alone = a.Link.Rssi;
        // (beside it on the floor, not up on a wardrobe: there the two links are about as good and it takes either)
        Put(b, Enumerable.Range(0, 24).Select(k => far.Center + new Vec2(Math.Cos(k * Math.PI / 12), Math.Sin(k * Math.PI / 12)) * 0.6)
            .First(p => a.Site.Level.IsOpen(p.X, p.Y) && Enumerable.Range(0, 9).All(k => w.Terrain.TopAt(p.X + 0.15 * (k % 3 - 1), p.Y + 0.15 * (k / 3 - 1)) < 0.05)));
        w.Run(0.3);
        double with = a.Link.Rssi;
        _out.WriteLine($"> alone {alone:F0} dBm, next to the tied unit {with:F0} dBm via {a.Link.Via}, fibre left {tied.Fibre!.Left:F1} m of {tied.Params.Loadout.Fibre!.Length}, tied link {b.Link.Rssi:F0} dBm");
        Assert.True(alone < -92);
        Assert.True(with > -85, "no usable link (packets get lost from about -88 dBm)");
        Assert.True(a.Link.ViaWired);
        Assert.Equal(-40, b.Link.Rssi);
        // put down: its end is a base station for both, and next to it nobody needs a relay
        Assert.Contains("end on the floor", w.UseLine(tied, w.LineOptions(tied).Single()));
        w.Run(0.3);
        Assert.False(b.Link.Wired);
        _out.WriteLine($"> at the end on the floor {a.Link.Rssi:F0} dBm via {a.Link.Via}, {b.Link.Rssi:F0} dBm via {b.Link.Via}");
        Assert.True(a.Link.ViaWired);
        Assert.True(b.Link.ViaWired);
        Assert.True(a.Link.Rssi > -85);
        // cut: both are on their own
        w.Blast(w.Lines[0].Path[0] + new Vec3(0, 0.1, 0.05), 0.6);
        w.Run(0.3);
        Assert.False(a.Link.ViaWired);
        Assert.True(a.Link.Rssi < -80);
    }

    [Fact]
    public void A_blast_breaks_a_fibre_and_so_does_its_length()
    {
        var t = new Terrain(12, 0.05);
        t.BuildGrid();
        var w = new World(t);
        WalkerRobot Tied(double y, double length)
        {
            WalkerRobot u = w.AddWalker(UnitKind.Rover.Design! with { Loadout = new Loadout { Fibre = new FibreParams { Length = length } } }, new Rng(3), new Vec2(-4, y), 0);
            w.FitRadio(u, new(), new Rng(4), new Vec2(-4.5, y));
            World.FitLine(u, LineKind.Fibre, length);
            w.TieLine(u, LineKind.Fibre, new Vec3(-4.5, y, 0));
            u.Input.Velocity = new Vec2(0.4, 0);
            return u;
        }
        WalkerRobot a = Tied(-3, 60), b = Tied(3, 2);
        w.Run(8);
        Assert.True(a.Fibre!.Whole);
        Assert.InRange(a.Fibre.Left, 56, 58);
        // the spool ran out: the unit goes on without it, and the end stays there and works
        Assert.Null(b.Fibre);
        Assert.False(b.Radio!.Wired);
        Assert.True(w.Lines[1].Serves);
        Assert.InRange(w.Lines[1].End.X, -2.9, -2.2);
        Line cut = a.Fibre;
        w.Blast(cut.Path[4] + new Vec3(0, 0.1, 0.05), 0.6);
        Assert.Null(a.Fibre);
        Assert.False(cut.Whole);
        Assert.InRange(cut.Path.Count, 2, 5);
        w.Run(0.1);
        Assert.False(a.Radio!.Wired);
    }

    [Fact]
    public void One_unit_lost_does_not_end_the_run_and_both_do()
    {
        var x = new Expedition(Setup(5, 1) with { Mates = new[] { new Crew(UnitKind.Tracks, Pack.Empty) } });
        x.Team[0].Robot.Hurt(2);
        x.Check(Nothing);
        Assert.Equal(MissionResult.Running, x.Result);
        x.Team[1].Robot.Hurt(2);
        x.Check(Nothing);
        Assert.Equal(MissionResult.Failed, x.Result);
    }
}
