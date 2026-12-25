using System;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Tools;

/// <summary>The arm drags other units: out of pits, out of furniture, out of the bunker.</summary>
public class TowTests
{
    private readonly ITestOutputHelper _out;
    public TowTests(ITestOutputHelper output) => _out = output;

    private static readonly Loadout Arm = new() { Arm = new() };
    private static UnitKind Named(string n) => UnitKind.All.First(k => k.Name == n);

    private static IRobot Add(World w, string kind, Vec2 at, double yaw = 0) => Named(kind).Design is { } d
        ? w.AddWalker(d, new Rng(4), at, yaw) : w.AddHopper(new HopperParams(), new Rng(4), at);

    private static WalkerRobot Tower(World w, Vec2 at, double yaw, string kind = "Tracks") => w.AddWalker(Named(kind).Design!.Carrying(Arm, null), new Rng(3), at, yaw);

    private static double Flat(Vec3 a, Vec3 b) => MathUtil.Hypot(a.X - b.X, a.Y - b.Y);

    private static void Hook(World w, WalkerRobot u, IRobot o)
    {
        w.UseArm(u, w.ArmOptions(u).First(a => a.Task == ArmTask.Tow && a.Unit == o));
        w.Run(2 * new ArmParams().Hook + 0.2);
        Assert.Same(o, u.Towing);
    }

    /// <summary>Whether it keeps to the floor and its feet to its legs.</summary>
    private static void Sound(IRobot o, double floor = 0)
    {
        Assert.InRange(o.Position.Z, floor, floor + 0.6);
        Assert.InRange(o.Velocity.Length, 0, 1.4);
        if (o is WalkerRobot w)
            for (int i = 0; i < w.Drive.Feet.Count; i++) Assert.InRange((w.Drive.Feet[i].World - o.Position).Length, 0, 0.75);
    }

    [Theory]
    [InlineData("Walker")]
    [InlineData("Rover")]
    [InlineData("Hexapod")]
    [InlineData("Biped")]
    [InlineData("Heavy")]
    [InlineData("Hopper")]
    public void It_pulls_a_unit_out_of_a_rebar_pit(string name)
    {
        var t = new Terrain(20, 0.05);
        // a hole of a metre and a bit, with bars in it
        for (int i = 0; i < 3; i++) t.AddCylinder(new Vec3(-0.3 + 0.3 * i, 0.1, -0.3), Vec3.UnitZ, 0.006, 0.6, Materials.RustySteel, "rebar");
        for (int iy = 0; iy < t.N; iy++)
            for (int ix = 0; ix < t.N; ix++)
                if (Math.Abs(ix * 0.05 - 10) < 0.6 && Math.Abs(iy * 0.05 - 10) < 0.6) t.Heights[t.Index(ix, iy)] = -0.6f;
        t.BuildGrid();
        var w = new World(t);
        IRobot o = Add(w, name, new Vec2(0, 0));
        WalkerRobot u = Tower(w, new Vec2(-1.0, 0), 0);
        w.Run(2);
        Assert.True(o.Trapped);
        Hook(w, u, o);
        u.Input.Velocity = new Vec2(-0.25, 0);
        for (int i = 0; i < 60; i++) { w.Run(0.1); Assert.InRange(o.Velocity.Length, 0, 1.4); }
        Sound(o);
        Assert.False(o.Trapped);
        u.Input.Velocity = new Vec2(0, 0);
        w.Run(0.3);
        string said = w.UseArm(u);
        w.Run(1);
        _out.WriteLine($"> {name}: {said}, at {o.Position.X:F2} {o.Position.Z:F2}, the other at {u.Position.X:F2}");
        Assert.Null(u.Towing);
        Assert.True(o.Armed && !o.Fallen && !o.Trapped);
        Assert.Equal(1, o.Integrity);
        if (o is not WalkerRobot r) return;
        Assert.True((r.Estimator.Position - r.Position).Length < 0.35, $"it does not know where it stands: {(r.Estimator.Position - r.Position).Length:F2}");
        Vec3 from = r.Position;
        r.Input.Velocity = new Vec2(0, 0);
        r.Input.TurnRate = 0.4;
        w.Run(2);
        Assert.False(r.Fallen);
    }

    [Theory]
    [InlineData("Walker")]
    [InlineData("Hexapod")]
    [InlineData("Rover")]
    public void A_wreck_wound_up_in_furniture_comes_out_and_stays_limp(string name)
    {
        var t = new Terrain(20, 0.05);
        t.BuildGrid();
        var w = new World(t);
        IRobot o = Add(w, name, new Vec2(0, 0), 0.7);
        WalkerRobot u = Tower(w, new Vec2(-0.85, 0), 0, "Rover");
        w.Run(1);
        // a shelf all round it and right through it
        foreach (double x in new[] { -0.2, 0.0, 0.2 }) t.AddBox(new Vec3(x, 0, 0.3), new Vec3(0.03, 1, 0.6), Materials.PaintedSteel, "shelf");
        t.AddBox(new Vec3(0, 0, 0.12), new Vec3(0.6, 1, 0.02), Materials.PaintedSteel, "shelf");
        t.BuildGrid();
        o.Hurt(5);
        Hook(w, u, o);
        double top = u.Params.Chassis.TopSpeed;
        u.Input.Velocity = new Vec2(-top, 0);
        w.Run(4);
        Sound(o);
        Assert.InRange(u.Velocity.Length, 0.2 * top, 0.97 * top); // it is a load
        Assert.True(o.Position.X < -0.8);
        // it trails, on a bend too
        u.Input.Velocity = new Vec2(0.3, 0);
        u.Input.TurnRate = 0.5;
        for (int i = 0; i < 80; i++) { w.Run(0.1); Assert.InRange(Flat(o.Position, u.Position), 0.1, 1.0); Sound(o); }
        u.Input.Velocity = new Vec2(0, 0);
        u.Input.TurnRate = 0;
        w.Run(0.5);
        string said = w.UseArm(u);
        w.Run(2);
        Vec3 rest = o.Position;
        w.Run(3);
        _out.WriteLine($"> {name}: {said}, lies at {o.Position.X:F2} {o.Position.Y:F2} {o.Position.Z:F2}, tilt {(Mat3.FromQuat(o.Attitude) * Vec3.UnitZ).Z:F2}");
        Assert.True((o.Position - rest).Length < 0.01);
        Assert.True(o.Fallen && !o.Armed);
        // and it can still be mended
        w.AddWalker(Named("Rover").Design!.Carrying(new Loadout { Utility = new() }, null), new Rng(8), new Vec2(u.Position.X, u.Position.Y + 0.8));
        u.Reset(new Vec2(o.Position.X - 0.6, o.Position.Y), 0);
        w.Run(0.2);
        w.UseArm(u, w.ArmOptions(u).First(a => a.Task == ArmTask.Repair));
        w.Run(new UtilityParams().Time + 1);
        Assert.True(o.Armed && !o.Fallen);
        Assert.Null(o.Limp);
    }

    [Fact]
    public void A_wreck_goes_up_the_lift_and_out_of_the_bunker()
    {
        PlaySetup s = PlaySetup.Default(7) with
        {
            Floors = 2, Return = true, Hazards = HazardLevel.None, Pits = PitLevel.None, Difficulty = new Difficulty("Empty", 0, new LeftBelow.Sim.Creatures.ThingParams()),
            Unit = UnitKind.Tracks, Pack = Pack.Of("arm"), Mates = new[] { new Crew(UnitKind.Hopper, Pack.Empty), new Crew(UnitKind.Quadruped, Pack.Empty) },
        };
        var x = new Expedition(s);
        TeamUnit u = x.Team[0], o = x.Team[2];
        void Ride()
        {
            x.Use(u);
            u.Site.World.Run(Expedition.RideTime + 0.1);
            Assert.Same(u, x.Step());
        }
        void Beside(Vec2 at) { ((WalkerRobot)u.Robot).Reset(at, 0); ((WalkerRobot)o.Robot).Reset(new Vec2(at.X + 0.55, at.Y), 0); u.Site.World.Run(0.3); }
        Beside(u.Site.Level.Lift!.Value);
        Hook(u.Site.World, (WalkerRobot)u.Robot, o.Robot);
        Assert.Same(o, x.Towed(u));
        Ride();
        // both are below, still on the strap; there it breaks
        Assert.Equal(1, o.Site.Floor);
        Assert.Same(o, x.Towed(u));
        Assert.True(Flat(o.Robot.Position, u.Robot.Position) < 1);
        o.Robot.Hurt(5);
        u.Site.World.Run(1);
        Sound(o.Robot);
        Ride();
        Assert.Equal(0, o.Site.Floor);
        Assert.True(o.Lost);
        Assert.Same(o, x.Towed(u));
        u.Site.World.Run(1);
        ((WalkerRobot)u.Robot).Drive.Reset(u.Site.Level.Spawn, 0);
        u.Site.World.Run(40);
        Assert.Same(o, x.Towed(u));
        Assert.True(Flat(o.Robot.Position, u.Robot.Position) < 1, "it did not come along");
        x.Use(u);
        string said = x.Use(u);
        _out.WriteLine("> " + said);
        Assert.True(u.Out && o.Out);
        Assert.False(x.Team[1].Out);
        Assert.Equal(0, o.Robot.Integrity);
        // the depot has it back, in need of a repair
        var c = new Career { Units = new[] { new Owned("Tracks"), new Owned("Hopper"), new Owned("Walker") } };
        var (next, _) = c.Settle(c.Offers()[0], x, new[] { 0, 1, 2 }, _ => 0);
        Assert.Equal(new[] { ("Tracks", 1.0), ("Walker", 0.05) }, next.Units.Select(o => (o.Unit, o.Condition)));
    }

    [Fact]
    public void Towing_ends_when_the_one_that_tows_falls_out()
    {
        var t = new Terrain(20, 0.05);
        t.BuildGrid();
        var w = new World(t);
        WalkerRobot u = Tower(w, new Vec2(0, 0), 0);
        IRobot o = Add(w, "Rover", new Vec2(0.6, 0));
        w.Run(0.5);
        Hook(w, u, o);
        Assert.Empty(w.ArmOptions(u)); // its hand is full
        u.Hurt(9);
        w.Run(0.5);
        Assert.Null(u.Towing);
        Assert.True(o.Armed && !o.Fallen);
    }
}
