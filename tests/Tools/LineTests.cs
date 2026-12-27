using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Tools;

/// <summary>Spools of fibre and of power cable: laid, put down, taken again, broken, connected to one another, down the lift, and
/// there again in the next run.</summary>
public class LineTests
{
    private readonly ITestOutputHelper _out;
    public LineTests(ITestOutputHelper output) => _out = output;

    private static readonly Vec3 Entry = new(-4.5, 0, 0);

    private static World Hall()
    {
        var t = new Terrain(12, 0.05);
        t.BuildGrid();
        return new World(t);
    }

    private static WalkerRobot Tracks(World w, double x, double y, double cable, bool joins = false, bool tied = true, int seed = 3)
    {
        WalkerRobot u = w.AddWalker(UnitKind.Tracks.Design! with { Loadout = new Loadout { Cable = new CableParams { Length = cable }, Reconnector = joins, Arm = new(), Spares = new[] { "pack_s" } } }, new Rng(seed), new Vec2(x, y), 0);
        World.FitLine(u, LineKind.Power, cable);
        if (tied) w.TieLine(u, LineKind.Power, Entry);
        return u;
    }

    private static string Do(World w, WalkerRobot u, LineTask t) => w.UseLine(u, w.LineOptions(u).Single(o => o.Task == t));

    private static void Drain(IRobot r, double to)
    {
        double ah = r is WalkerRobot u ? u.Params.CapacityAh : ((Hopper)r).Params.CapacityAh;
        r.Battery.Draw(3.7, 3.7, (r.Battery.Soc - to) * ah * 3600);
    }

    [Fact]
    public void Who_pulls_the_cable_uses_no_battery_and_who_folds_beside_it_charges()
    {
        World w = Hall();
        WalkerRobot u = Tracks(w, -4, 0, 60);
        WalkerRobot near = w.AddWalker(UnitKind.Rover.Design!, new Rng(4), new Vec2(-1.6, 1.0), 0), up = w.AddWalker(UnitKind.Rover.Design!, new Rng(5), new Vec2(-1.6, -1.0), 0), far = w.AddWalker(UnitKind.Rover.Design!, new Rng(6), new Vec2(3.5, 0), 0);
        foreach (WalkerRobot r in new[] { u, near, up, far }) Drain(r, 0.5);
        u.Spares[0].Left = 0.2;
        u.Input.Velocity = new Vec2(0.4, 0);
        w.Run(6);
        u.Input.Velocity = default;
        w.Run(1);
        double had = u.Battery.Soc;
        _out.WriteLine($"> {u.Cable!.Left:F1} m left, {u.Position.X:F2}, {had:F4}");
        Assert.InRange(u.Cable.Left, 56, 58);
        Assert.True(u.Power.Total > 0.3, $"{u.Power.Total:F2} W");
        Assert.InRange(had, 0.4995, 0.5);
        w.Fold(near);
        w.Fold(far);
        double a = near.Battery.Soc, b = up.Battery.Soc, c = far.Battery.Soc;
        w.Run(10);
        Assert.InRange(near.Battery.Soc - a, 0.077, 0.081);
        Assert.True(near.Battery.Charging);
        Assert.False(up.Battery.Charging);
        Assert.True(up.Battery.Soc < b);
        Assert.True(far.Battery.Soc < c);
        // the unit itself only when it folds, and what is in its basket with it
        Assert.Equal((had, 0.2), (u.Battery.Soc, u.Spares[0].Left));
        w.Fold(u);
        w.Run(10);
        Assert.InRange(u.Battery.Soc - had, 0.077, 0.081);
        Assert.InRange(u.Spares[0].Left, 0.277, 0.281);
    }

    [Fact]
    public void The_field_stays_where_the_cable_ends_and_wakes_what_went_flat()
    {
        World w = Hall();
        WalkerRobot u = Tracks(w, -4, 0, 2.5);
        u.Input.Velocity = new Vec2(0.4, 0);
        w.Run(12);
        Assert.Contains("spool empty", u.ArmReport);
        Assert.Null(u.Cable);
        Line l = Assert.Single(w.Lines);
        Assert.True(l.Serves);
        Assert.InRange(l.End.X, -2.6, -1.8);
        double soc = u.Battery.Soc;
        w.Run(2);
        Assert.True(u.Battery.Soc < soc); // on its own again
        WalkerRobot o = w.AddWalker(UnitKind.Rover.Design!, new Rng(4), new Vec2(l.End.X, 0.8), 0);
        w.Run(0.2);
        Drain(o, 0);
        w.Run(1);
        Assert.False(World.CanRun(o));
        w.Run(20);
        Assert.True(World.CanRun(o) && o.Limp is { Folds: true });
        Assert.True(o.Battery.Soc > 0.1);
        Assert.Equal("Unit upright", w.Unfold(o));
        Assert.Empty(w.LineOptions(u)); // nothing left on that spool, and it is out of reach
    }

    [Fact]
    public void An_end_is_put_down_and_taken_by_any_heavy_unit()
    {
        World w = Hall();
        WalkerRobot u = Tracks(w, -4, 0, 20);
        u.Input.Velocity = new Vec2(0.4, 0);
        w.Run(5);
        u.Input.Velocity = default;
        w.Run(0.5);
        double pace = u.Pace, left = u.Cable!.Left;
        _out.WriteLine("> " + Do(w, u, LineTask.Put));
        Assert.True(u.Pace > pace); // (the spool is off it)
        Line l = w.Lines[0];
        Assert.True(l.Serves);
        Assert.Equal(left, l.Left);
        WalkerRobot rover = w.AddWalker(UnitKind.Rover.Design!, new Rng(4), new Vec2(l.End.X, 0.4), 0), heavy = w.AddWalker(UnitKind.Heavy.Design!, new Rng(5), new Vec2(l.End.X, -0.6), 0);
        w.Run(0.5);
        Assert.Empty(w.LineOptions(rover));
        double light = heavy.Pace;
        _out.WriteLine("> " + Do(w, heavy, LineTask.Take));
        Assert.Same(l, heavy.Cable);
        Assert.True(heavy.Pace < light);
        Assert.Empty(w.LineOptions(u)); // somebody has it
        heavy.Input.Velocity = new Vec2(0.4, 0);
        w.Run(4);
        Assert.True(l.Left < left - 0.4);
        Assert.True(heavy.Battery.Fed);
        // it is broken near its beginning: dead from there on
        w.Blast(l.Path[5] + new Vec3(0, 0.1, 0.05), 0.5);
        Assert.Contains("POWER CABLE cut, blast. On battery", heavy.ArmReport);
        w.Run(0.1);
        Assert.False(heavy.Battery.Fed);
        Assert.False(l.Serves);
    }

    [Fact]
    public void With_a_reconnector_one_spool_goes_on_from_another()
    {
        World w = Hall();
        WalkerRobot a = Tracks(w, -4, 0, 2.5), plain = Tracks(w, -2.2, 0.8, 10, tied: false, seed: 4), b = Tracks(w, -2.2, -0.8, 10, joins: true, tied: false, seed: 5);
        a.Input.Velocity = new Vec2(0.4, 0);
        w.Run(7);
        Line first = w.Lines[0];
        Assert.True(first.Serves);
        Assert.Empty(w.LineOptions(plain));
        Assert.False(b.Battery.Fed);
        _out.WriteLine("> " + Do(w, b, LineTask.Join));
        w.Run(0.1);
        Assert.True(b.Battery.Fed);
        Assert.False(first.Serves); // the field is at the new end
        b.Input.Velocity = new Vec2(0.4, 0);
        w.Run(4);
        double left = b.Cable!.Left;
        // broken before the joint: the rest on the spool is good for another try, at the place of the cut
        w.Blast(first.Path[8] + new Vec3(0, 0.1, 0.05), 0.4);
        w.Run(0.1);
        Assert.Contains("cut, further up", b.ArmReport);
        Assert.False(b.Battery.Fed);
        Assert.Equal(left, b.Cable.Left, 1);
        Assert.False(b.Cable.Tied);
        b.Reset(new Vec2(first.End.X, first.End.Y - 0.4), 0);
        w.Run(0.3);
        Do(w, b, LineTask.Join);
        w.Run(0.1);
        Assert.True(b.Battery.Fed);
    }

    private static void Put(TeamUnit u, Vec2 at)
    {
        ((WalkerRobot)u.Robot).Reset(at, 0);
        u.Site.World.Run(0.3);
    }

    private static void Ride(Expedition x, TeamUnit u, Vec2 from)
    {
        Put(u, from);
        Assert.Contains("Lift to", x.Use(u));
        u.Site.World.Run(Expedition.RideTime + 0.2);
        Assert.Same(u, x.Step());
        u.Site.World.Run(0.3);
    }

    [Fact]
    public void Lines_go_down_the_lift_and_are_there_in_the_next_run()
    {
        var setup = PlaySetup.Default(7) with { Floors = 2, Return = true, Unit = UnitKind.Tracks, Pack = Pack.Of("fibre", "cable"), Hazards = HazardLevel.None, Fauna = Fauna.Stalkers, Difficulty = Difficulty.Empty };
        var x = new Expedition(setup);
        TeamUnit u = x.Team[0];
        var top = (WalkerRobot)u.Robot;
        World above = u.Site.World;
        above.Run(0.3);
        Assert.True(top.Battery.Fed && u.Link.Wired);
        Vec2 lift = u.Site.Level.Lift!.Value;
        Put(u, lift);
        double had = top.Cable!.Left;
        Ride(x, u, lift);
        World below = u.Site.World;
        var r = (WalkerRobot)u.Robot;
        _out.WriteLine($"> {had:F1} m above, {r.Cable!.Left:F1} m below");
        Assert.InRange(had - r.Cable.Left, World.ShaftLength - 0.01, World.ShaftLength + 0.5);
        Assert.True(r.Battery.Fed && u.Link.Wired);
        Assert.DoesNotContain(above.Lines, l => l.Serves);
        Room room = x.At(1).Level.Rooms.Where(q => q.Big).OrderBy(q => MathUtil.Hypot(q.Center.X - r.Position.X, q.Center.Y - r.Position.Y)).First();
        Put(u, room.Center);

        // a save in between
        Expedition y = Expedition.Resume(RunState.Parse(x.Save().Write())!, UnitKind.All, out string? why)!;
        Assert.Null(why);
        var r2 = (WalkerRobot)y.Team[0].Robot;
        y.Team[0].Site.World.Run(0.3);
        Assert.Equal(r.Cable.Left, r2.Cable!.Left, 1);
        Assert.True(r2.Battery.Fed && y.Team[0].Link.Wired);
        // above it is cut there: dead down here
        y.At(0).World.Blast(y.At(0).World.Lines.Single(l => l.Kind == LineKind.Power).Path[0] + new Vec3(0, 0, 0.05), 0.5);
        y.Team[0].Site.World.Run(0.3);
        Assert.False(r2.Battery.Fed);

        // up again: the ends stay below, where the unit left them
        Ride(x, u, x.At(1).Level.Spawn);
        r = (WalkerRobot)u.Robot;
        Assert.Null(r.Cable);
        Assert.False(r.Battery.Fed);
        Assert.Equal(2, below.Lines.Count(l => l.Serves));

        // the next run: nothing on the spools, but both ends still work
        PlaceState place = x.Keep(new PlaceState(0), _ => new Owned("Tracks"));
        var z = new Expedition(setup with { Pack = Pack.Of("cable"), Before = place });
        TeamUnit v = z.Team[0];
        var t = (WalkerRobot)v.Robot;
        Assert.False(t.Cable!.Tied); // one lies there already: this one is for its end
        Assert.Contains(z.At(0).World.LineOptions(t), o => o.Task == LineTask.Tie);
        Ride(z, v, lift);
        World again = v.Site.World;
        Line end = again.Lines.Single(l => l.Kind == LineKind.Power);
        Assert.True(end.Serves);
        Assert.Equal(0, end.Left);
        Assert.Equal(below.Lines.Single(l => l.Kind == LineKind.Power).End, end.End);
        Put(v, new Vec2(end.End.X + 0.4, end.End.Y));
        Assert.Contains("connected", Do(again, (WalkerRobot)v.Robot, LineTask.Join));
        again.Run(0.3);
        Assert.True(v.Robot.Battery.Fed);
    }

    [Fact]
    public void Without_a_reconnector_an_old_line_only_serves()
    {
        var setup = PlaySetup.Default(7) with { Return = true, Bare = true, Unit = UnitKind.Tracks, Pack = Pack.Of("cable"), Hazards = HazardLevel.None, Difficulty = Difficulty.Empty };
        var x = new Expedition(setup);
        x.Team[0].Site.World.Run(0.3);
        Put(x.Team[0], x.At(0).Level.Rooms.First(r => r.Big).Center);
        PlaceState place = x.Keep(new PlaceState(0), _ => new Owned("Tracks"));
        var y = new Expedition(setup with { Before = place });
        World w = y.At(0).World;
        var t = (WalkerRobot)y.Team[0].Robot;
        Assert.True(t.Cable!.Tied); // starts at the entry all the same
        Assert.Equal(2, w.Lines.Count);
        w.Run(0.3);
        Assert.True(w.Lines[0].Serves);
        // once more: the save has both
        Assert.Equal(2, Expedition.Resume(RunState.Parse(y.Save().Write())!, UnitKind.All, out _)!.At(0).World.Lines.Count);
    }

    /// <summary>Until v0.8.0 a save had the fibre with the unit.</summary>
    [Fact]
    public void A_fibre_out_of_an_older_save_goes_on()
    {
        var x = new Expedition(PlaySetup.Default(7) with { Unit = UnitKind.Rover, Pack = Pack.Of("fibre"), Difficulty = Difficulty.Empty });
        x.Team[0].Site.World.Run(0.3);
        RunState now = x.Save();
        Line l = ((WalkerRobot)x.Team[0].Robot).Fibre!;
        RunState old = now with
        {
            Floors = now.Floors.Select(f => f with { Floor = f.Floor with { Lines = Array.Empty<LineState>() } }).ToArray(),
            Team = now.Team.Select(u => u with { Bodies = u.Bodies.Select(b => b with { Spools = Array.Empty<SpoolState>(), Fibre = new FibreState(l.Path, 41, true, null) }).ToArray() }).ToArray(),
        };
        Expedition y = Expedition.Resume(RunState.Parse(old.Write())!, UnitKind.All, out string? why)!;
        Assert.Null(why);
        y.Team[0].Site.World.Run(0.3);
        Assert.Equal(41, ((WalkerRobot)y.Team[0].Robot).Fibre!.Left, 0);
        Assert.True(y.Team[0].Link.Wired);
    }

    [Fact]
    public void Spools_are_paid_for_every_time()
    {
        var c = new Career { Scrap = 100, Techs = TechTree.Start.Concat(new[] { "rover", "tracks", "fibre", "cable" }).ToList() };
        Contract job = c.Offers()[0];
        var both = new Crew(UnitKind.Tracks, Pack.Of("fibre", "cable"));
        SortedDictionary<string, int> none = c.Short(new[] { (both.Unit, both.Pack) }, out _);
        Assert.Equal(65, Career.CostOf(none));
        Career has = c.Buy(none)!;
        Assert.Equal(35, has.Scrap);
        Assert.Null(has.Buy(has.Short(new[] { (both.Unit, both.Pack), (both.Unit, both.Pack) }, out _)));
        // connected at the way in, they stay below
        var x = new Expedition(has.Go(job, both));
        TeamUnit u = x.Team[0];
        Assert.Equal((0, 0), (x.Stock!.Count("fibre"), x.Stock.Count("cable")));
        u.Site.World.Run(0.2);
        x.Use(u);
        x.Use(u);
        Assert.True(u.Out);
        Assert.Equal((0, 0), (x.Returned()!.Count("fibre"), x.Returned()!.Count("cable")));
        // only the heaviest pull a cable
        PackItem cable = PackItem.Find("cable")!;
        Assert.Equal(new[] { "Tracks", "Hexapod", "Heavy" }, UnitKind.All.Where(u => cable.Fits(u.RackOf(true)) && cable.MassOn(u.RackOf(true)) <= u.RackOf(true).Payload).Select(u => u.Name));
        // nothing in the tree costs more than the reconnector
        Assert.Equal("reconnector-1", TechTree.All.OrderByDescending(t => t.Price).First().Id);
    }
}
