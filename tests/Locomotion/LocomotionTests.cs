using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Locomotion;

/// <summary>Wheels, tracks, six legs, two legs, rotors: each drives, turns, stops at what it cannot pass, gets back up
/// after a knock, and its odometry keeps the unit's estimate close.</summary>
public class LocomotionTests
{
    private readonly ITestOutputHelper _out;
    public LocomotionTests(ITestOutputHelper output) => _out = output;

    private static readonly Dictionary<string, ChassisParams> Kinds = new()
    {
        ["rover"] = RoverParams.Wheeled, ["tracks"] = RoverParams.TrackedUnit, ["hexapod"] = StepperParams.Hexapod,
        ["biped"] = StepperParams.Biped, ["scout"] = ScoutParams.Whoop,
    };

    private static Terrain Flat(Action<Terrain>? add = null)
    {
        var t = new Terrain(12, 0.05);
        add?.Invoke(t);
        t.BuildGrid();
        return t;
    }

    private static void Run(ILocomotion b, double seconds, Action? each = null)
    {
        for (int i = 0; i < (int)Math.Round(seconds / 1e-3); i++) { b.Step(); each?.Invoke(); }
    }

    private static double Tilt(ILocomotion b) => Math.Acos(Math.Clamp(Mat3.FromQuat(b.Attitude).M22, -1, 1)) / MathUtil.Deg;

    [Theory]
    [InlineData("rover")]
    [InlineData("tracks")]
    [InlineData("hexapod")]
    [InlineData("biped")]
    [InlineData("scout")]
    public void Stands_still(string kind)
    {
        ILocomotion b = Kinds[kind].Create(Flat(), new Vec2(0, 0), 0.4);
        double worst = 0;
        Run(b, 10, () => worst = Math.Max(worst, Tilt(b)));
        double off = MathUtil.Hypot(b.Position.X, b.Position.Y);
        _out.WriteLine($"{kind}: moved {off * 100:F1} cm, z {b.Position.Z:F3}, worst tilt {worst:F1} deg, steps {b.Steps}");
        Assert.False(b.Fallen);
        Assert.True(off < 0.05 && worst < 6);
    }

    [Theory]
    [InlineData("rover")]
    [InlineData("tracks")]
    [InlineData("hexapod")]
    [InlineData("biped")]
    [InlineData("scout")]
    public void Drives_straight_and_stops(string kind)
    {
        ChassisParams p = Kinds[kind];
        ILocomotion b = p.Create(Flat(), new Vec2(-4, 0), 0);
        Run(b, 1);
        double t = 5 / p.TopSpeed * 0.8, worst = 0;
        b.Input.Velocity = new Vec2(p.TopSpeed, 0);
        Run(b, t, () => worst = Math.Max(worst, Tilt(b)));
        double x = b.Position.X + 4, y = b.Position.Y;
        b.Input.Velocity = new Vec2(0, 0);
        Run(b, 3);
        double after = MathUtil.Hypot(b.Velocity.X, b.Velocity.Y);
        _out.WriteLine($"{kind}: {x:F2} m in {t:F1} s (asked {p.TopSpeed * t:F2}), aside {y * 100:F0} cm, worst tilt {worst:F1} deg, stops to {after * 100:F1} cm/s, fallen {b.Fallen} x{b.Recoveries}");
        Assert.False(b.Fallen);
        Assert.Equal(0, b.Recoveries);
        Assert.InRange(x, 0.75 * p.TopSpeed * t, 1.1 * p.TopSpeed * t);
        Assert.True(Math.Abs(y) < 0.3);
        Assert.True(after < 0.05);
    }

    [Theory]
    [InlineData("rover")]
    [InlineData("tracks")]
    [InlineData("hexapod")]
    [InlineData("biped")]
    [InlineData("scout")]
    public void Turns_on_the_spot(string kind)
    {
        ChassisParams p = Kinds[kind];
        ILocomotion b = p.Create(Flat(), new Vec2(0, 0), 0);
        Run(b, 1);
        b.Input.TurnRate = p.TopTurn;
        double turned = 0, prev = b.Attitude.Yaw;
        Run(b, 5, () => { double y = b.Attitude.Yaw; turned += Math.IEEERemainder(y - prev, 2 * Math.PI); prev = y; });
        double off = MathUtil.Hypot(b.Position.X, b.Position.Y);
        _out.WriteLine($"{kind}: turned {turned / MathUtil.Deg:F0} deg of {p.TopTurn * 5 / MathUtil.Deg:F0}, wandered {off * 100:F0} cm");
        Assert.False(b.Fallen);
        Assert.InRange(turned, 0.7 * p.TopTurn * 5, 1.15 * p.TopTurn * 5);
        Assert.True(off < 0.25);
    }

    [Theory]
    [InlineData("rover")]
    [InlineData("tracks")]
    [InlineData("hexapod")]
    [InlineData("biped")]
    [InlineData("scout")]
    public void A_wall_stops_it_without_going_through(string kind)
    {
        ChassisParams p = Kinds[kind];
        Terrain t = Flat(g => g.AddBox(new Vec3(1.1, 0, 1.0), new Vec3(0.2, 4, 2), Materials.Concrete, "wall"));
        ILocomotion b = p.Create(t, new Vec2(0, 0), 0);
        Run(b, 1);
        b.Input.Velocity = new Vec2(p.TopSpeed, 0);
        double max = 0;
        Run(b, 8, () => max = Math.Max(max, b.Position.X));
        _out.WriteLine($"{kind}: got to x = {max:F2} m (wall at 1.00), fallen {b.Fallen} x{b.Recoveries}, status {b.Status}");
        Assert.InRange(max, 0.4, 1.0);
        Assert.True(double.IsFinite(b.Position.Z) && b.Position.Z is > -0.05 and < 2);
    }

    [Theory]
    [InlineData("rover")]
    [InlineData("tracks")]
    [InlineData("hexapod")]
    [InlineData("biped")]
    [InlineData("scout")]
    public void Knocked_over_it_gets_back_up(string kind)
    {
        ChassisParams p = Kinds[kind];
        ILocomotion b = p.Create(Flat(), new Vec2(0, 0), 0);
        Run(b, 1);
        b.Shove(new Vec3(0, 1.5, 1.2), new Vec3(-16, 3, 0));
        double worst = 0;
        Run(b, 12, () => worst = Math.Max(worst, Tilt(b)));
        _out.WriteLine($"{kind}: tipped to {worst:F0} deg, recoveries {b.Recoveries}, tilt now {Tilt(b):F1}, z {b.Position.Z:F2}");
        Assert.False(b.Fallen);
        Assert.True(Tilt(b) < 8);
        Assert.True(b.Position.Z > 0.8 * p.RideHeight, "it lies on its belly");
    }

    [Fact]
    public void Tracks_climb_a_step_that_stops_the_wheels()
    {
        double Climb(ChassisParams p, double step)
        {
            Terrain t = Flat(g => g.AddBox(new Vec3(2.5, 0, step / 2), new Vec3(3, 4, step), Materials.Concrete, "step"));
            ILocomotion b = p.Create(t, new Vec2(0, 0), 0);
            Run(b, 0.5);
            b.Input.Velocity = new Vec2(p.CarefulSpeed, 0);
            Run(b, 2.2 / p.CarefulSpeed);
            return b.Fallen ? -1 : b.Position.X;
        }
        foreach (double h in new[] { 0.02, 0.04, 0.06, 0.08, 0.10 })
            _out.WriteLine($"step {h * 100:F0} cm: wheels {Climb(RoverParams.Wheeled, h):F2} m, tracks {Climb(RoverParams.TrackedUnit, h):F2} m, hexapod {Climb(StepperParams.Hexapod, h):F2} m, biped {Climb(StepperParams.Biped, h):F2} m");
        Assert.True(Climb(RoverParams.TrackedUnit, 0.06) > 1.5);
        Assert.True(Climb(StepperParams.Hexapod, 0.06) > 1.5);
        Assert.True(Climb(RoverParams.Wheeled, 0.10) < 1.1);
    }

    [Theory]
    [InlineData("rover")]
    [InlineData("tracks")]
    [InlineData("hexapod")]
    [InlineData("biped")]
    [InlineData("scout")]
    public void The_estimate_stays_close(string kind)
    {
        ChassisParams p = Kinds[kind];
        var w = new WalkerRobot(new WalkerParams { Drive = p }, Flat(), new Rng(21), new Vec2(-3, -3), 0);
        double t = 0, way = 0;
        Vec3 prev = w.Position;
        for (int i = 0; i < 20000; i++)
        {
            w.Input.Velocity = new Vec2(t is > 1 and < 18 ? 0.6 * p.TopSpeed : 0, 0);
            w.Input.TurnRate = t is > 1 and < 18 ? 0.2 : 0;
            w.Step(t);
            t += WalkerRobot.Dt;
            way += (w.Position - prev).Length;
            prev = w.Position;
        }
        double e = MathUtil.Hypot(w.Estimator.Position.X - w.Position.X, w.Estimator.Position.Y - w.Position.Y);
        double yaw = Math.Abs(Math.IEEERemainder(w.Estimator.Attitude.Yaw - w.Attitude.Yaw, 2 * Math.PI)) / MathUtil.Deg;
        _out.WriteLine($"{kind}: {way:F1} m, estimate off {e * 100:F0} cm, yaw {yaw:F1} deg, {w.Energy.Total / 3.6:F0} mWh, noises {w.Noises}");
        Assert.False(w.Fallen);
        Assert.True(way > 3);
        Assert.True(e < 0.08 * way + 0.05);
        Assert.True(yaw < 4);
    }

    [Theory]
    [InlineData("tracks")]
    [InlineData("biped")]
    [InlineData("scout")]
    public void Same_seed_same_run(string kind)
    {
        Vec3 Go()
        {
            var w = new WalkerRobot(new WalkerParams { Drive = Kinds[kind] }, Flat(), new Rng(5), new Vec2(0, 0));
            w.Input.Velocity = new Vec2(0.3, 0);
            for (int i = 0; i < 4000; i++) w.Step(i * WalkerRobot.Dt);
            return w.Estimator.Position;
        }
        Assert.Equal(Go(), Go());
    }

    /// <summary>It used to wait for its weight to shift sideways while it ran away forward, and fell over its own feet.</summary>
    [Theory]
    [InlineData(0.45, -1.2)]
    [InlineData(0.45, -0.7)]
    [InlineData(0.45, -0.3)]
    [InlineData(0.45, 0.7)]
    [InlineData(0.45, 1.2)]
    [InlineData(0.30, -1.2)]
    public void A_biped_walks_round_bends(double speed, double turn)
    {
        ILocomotion b = StepperParams.Biped.Create(Flat(), new Vec2(0, 0), 0);
        Run(b, 1);
        b.Input.Velocity = new Vec2(speed, 0);
        b.Input.TurnRate = turn;
        double worst = 0;
        Run(b, 15, () => worst = Math.Max(worst, Tilt(b)));
        _out.WriteLine($"{speed} m/s, {turn} rad/s: worst tilt {worst:F1} deg, falls {b.Recoveries}, steps {b.Steps}");
        Assert.False(b.Fallen);
        Assert.Equal(0, b.Recoveries);
        Assert.True(worst < 10);
    }

    /// <summary>Sitting on its belly with the feet astray it used to flail from side to side for ever. In a real bunker it stops
    /// here and there, and must then stand still.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(7)]
    public void A_biped_comes_to_rest_wherever_it_stops(int seed)
    {
        var x = new LeftBelow.Sim.Play.Expedition(LeftBelow.Sim.Play.PlaySetup.Default(seed) with { Hazards = LeftBelow.Sim.Play.HazardLevel.None, Pits = LeftBelow.Sim.Play.PitLevel.None, Unit = LeftBelow.Sim.Play.UnitKind.Biped });
        LeftBelow.Sim.World w = x.Team[0].Site.World;
        var r = (LeftBelow.Sim.Robots.Walkers.WalkerRobot)x.Team[0].Robot;
        var rng = new Rng(seed + 4);
        for (int k = 0; k < 12; k++)
        {
            double turn = (rng.NextDouble() - 0.5) * 2.4;
            r.Input.Velocity = new Vec2(rng.NextDouble() < 0.3 ? 0 : 0.45, 0);
            r.Input.TurnRate = rng.NextDouble() < 0.4 ? 0 : turn;
            w.Run(1 + 2 * rng.NextDouble());
            r.Input.Velocity = default;
            r.Input.TurnRate = 0;
            w.Run(3);
            int before = r.Drive.Steps;
            w.Run(3);
            Assert.True(r.Drive.Steps - before <= 1, $"stop {k}: {r.Drive.Steps - before} steps while standing, z {r.Position.Z:F2}");
        }
    }
}
