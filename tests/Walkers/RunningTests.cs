using System;
using System.Linq;
using System.Threading.Tasks;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Walkers;

/// <summary>Running, when the operator asks for it (<see cref="WalkerInput.Bold"/>): on a long even stretch the four-legged
/// units go over into a gallop, the two-legged one sprints, and out of it before anything that stands in the way.</summary>
public class RunningTests
{
    private readonly ITestOutputHelper _out;
    public RunningTests(ITestOutputHelper output) => _out = output;

    private static ChassisParams Kind(string name) => name switch { "heavy" => HeavyParams.Standard, "biped" => StepperParams.Biped, _ => new QuadrupedParams() };
    private static Quadruped Legs(ILocomotion d) => d as Quadruped ?? ((HeavyWalker)d).Model;

    private static Terrain Flat(double size = 40)
    {
        var t = new Terrain(size, 0.05);
        t.BuildGrid();
        return t;
    }

    private static void Run(ILocomotion d, double seconds, Action? each = null)
    {
        for (int k = 0; k < (int)(seconds / Quadruped.Dt); k++) { d.Step(); each?.Invoke(); }
    }

    [Theory]
    [InlineData("walker")]
    [InlineData("heavy")]
    public void On_an_even_stretch_it_gallops_several_times_faster_than_it_trots(string kind)
    {
        ILocomotion d = Kind(kind).Create(Flat(), new Vec2(-18, 0), 0);
        (d.Input.Velocity, d.Input.Bold) = (new Vec2(d.Chassis.RunSpeed, 0), true);
        Run(d, 4);
        Assert.True(Legs(d).Galloping);
        double x = d.Position.X, off = Math.Abs(d.Position.Y);
        Run(d, 5);
        double v = (d.Position.X - x) / 5;
        _out.WriteLine($"> {kind}: {v:F2} m/s, {v / d.Chassis.TopSpeed:F1} x the trot, {off * 100:F0} cm off the line");
        Assert.False(d.Fallen);
        Assert.True(v > 5 * d.Chassis.TopSpeed && v > 0.9 * d.Chassis.RunSpeed);
        Assert.True(Math.Abs(d.Position.Y) < 0.02 * (d.Position.X + 18));
    }

    [Theory]
    [InlineData("walker")]
    [InlineData("heavy")]
    public void It_slows_down_for_a_wall_and_does_not_run_into_it(string kind)
    {
        var t = new Terrain(40, 0.05);
        t.AddAabb(0, -3, 0, 0.3, 3, 1.5, Materials.Concrete, "wall");
        t.BuildGrid();
        ILocomotion d = Kind(kind).Create(t, new Vec2(-12, 0), 0);
        (d.Input.Velocity, d.Input.Bold) = (new Vec2(d.Chassis.RunSpeed, 0), true);
        double top = 0, close = 0;
        Run(d, 12, () =>
        {
            top = Math.Max(top, d.Velocity.X);
            if (d.Position.X > -0.5 - d.Chassis.BodySize.X / 2) close = Math.Max(close, d.Velocity.X);
        });
        _out.WriteLine($"> {kind}: ran {top:F2} m/s, {close:F2} m/s over the last half metre");
        Assert.True(top > 0.9 * d.Chassis.RunSpeed);
        Assert.True(close < 2 * d.Chassis.TopSpeed);
        Assert.False(d.Fallen);
    }

    /// <summary>The gallop is the fastest it goes; a little slower it runs in a trot, as animals do.</summary>
    [Fact]
    public void Slower_running_is_a_trot()
    {
        var q = (Quadruped)new QuadrupedParams { GallopSpeed = 1.1 }.Create(Flat(), new Vec2(-10, 0), 0);
        q.Input.Gait = WalkerGait.Auto;
        q.Input.Velocity = new Vec2(1.1, 0);
        double x = 0;
        Run(q, 3);
        x = q.Position.X;
        Run(q, 3);
        Assert.Equal(WalkerGait.Gallop, q.Gait);
        Assert.False(q.Galloping);
        Assert.InRange((q.Position.X - x) / 3, 0.9, 1.3);
    }

    /// <summary>Full speed, and then the stick hard over: it slows down as much as the bend needs and stays up.</summary>
    [Theory]
    [InlineData("walker")]
    [InlineData("heavy")]
    public void A_sudden_sharp_turn_does_not_throw_it_over(string kind)
    {
        var falls = new int[6];
        Parallel.For(0, falls.Length, k =>
        {
            ILocomotion d = Kind(kind).Create(Flat(), new Vec2(-14, 0), 0);
            (d.Input.Velocity, d.Input.Bold) = (new Vec2(d.Chassis.RunSpeed, 0), true);
            Run(d, 4 + 0.037 * k);
            double yaw = d.Attitude.Yaw;
            d.Input.TurnRate = (k % 2 == 0 ? 1 : -1) * d.Chassis.TopTurn;
            // (at 4.5 m/s it brakes before it turns in; from 3.6 it did both at once and needed 1.6 s)
            Run(d, 3, () => { if (d.Fallen) falls[k] = 1; });
            Assert.True(Math.Abs(Math.IEEERemainder(d.Attitude.Yaw - yaw, 2 * Math.PI)) > 0.8);
        });
        Assert.Equal(0, falls.Sum());
    }

    /// <summary>The lab's round course: a straight, corners, a fallen ceiling and slabs, somebody holding full speed.</summary>
    [Theory]
    [InlineData("walker", false)]
    [InlineData("walker", true)]
    [InlineData("heavy", false)]
    [InlineData("heavy", true)]
    [InlineData("biped", false)]
    [InlineData("biped", true)]
    public void It_gets_round_the_course(string kind, bool bold)
    {
        var laps = new (double Seconds, int Falls)[4];
        Parallel.For(0, laps.Length, k =>
        {
            ILocomotion d = Kind(kind).Create(RunCourse.Build(k + 1), RunCourse.Start, 0);
            var driver = new RunCourse.Driver(d, k + 1) { Bold = bold };
            double time = 0;
            int falls = 0;
            bool was = false;
            while (time < 200 && driver.Legs < 4)
            {
                driver.Steer(0.02);
                Run(d, 0.02);
                time += 0.02;
                if (d.Fallen && !was) falls++;
                was = d.Fallen;
            }
            laps[k] = (time, falls);
        });
        _out.WriteLine($"> {kind} {(bold ? "daring" : "careful")}: {string.Join(", ", laps.Select(l => $"{l.Seconds:F0} s {l.Falls} falls"))}");
        Assert.True(laps.Sum(l => l.Falls) <= 1);
        Assert.True(laps.All(l => l.Seconds < 180));
    }

    /// <summary>A metre costs far less at a run, and it still knows where it is.</summary>
    [Fact]
    public void Running_saves_the_battery_and_keeps_its_bearings()
    {
        (double PerMetre, double Off) Go(double share)
        {
            var u = new WalkerRobot(new WalkerParams(), Flat(60), new Rng(4), new Vec2(-12, 0), 0);
            u.Input.Velocity = new Vec2(u.Params.Chassis.RunSpeed * share, 0);
            double t = 0, joule = 0;
            while (u.Position.X < 10 && t < 80) { u.Step(t += 0.001); joule += u.Power.Total * 0.001; }
            Vec3 d = u.Estimator.Position - u.Position;
            return (joule / 22, MathUtil.Hypot(d.X, d.Y) / 22);
        }
        var (trot, run) = (Go(0.15), Go(1));
        _out.WriteLine($"> trot {trot.PerMetre:F1} J/m, off {trot.Off:P1}; run {run.PerMetre:F1} J/m, off {run.Off:P1}");
        Assert.True(run.PerMetre < 0.6 * trot.PerMetre);
        Assert.True(run.Off < 0.03);
    }

    /// <summary>What it is good for: nothing else on legs is as quick, and it stays on them stopping and turning.</summary>
    [Fact]
    public void The_biped_sprints_stops_and_turns_without_a_fall()
    {
        var d = (Stepper)StepperParams.Biped.Create(Flat(90), new Vec2(-40, 0), 0);
        (d.Input.Velocity, d.Input.Bold) = (new Vec2(d.Chassis.RunSpeed, 0), true);
        double top = 0;
        bool fell = false;
        void Watch() { top = Math.Max(top, d.Velocity.X); fell |= d.Fallen; }
        Run(d, 6, Watch);
        Assert.True(d.Running);
        d.Input.TurnRate = 0.6;
        Run(d, 2, Watch);
        d.Input.TurnRate = 0;
        d.Input.Velocity = new Vec2(0, 0);
        Run(d, 5, Watch);
        _out.WriteLine($"> biped: {top:F1} m/s");
        Assert.False(fell);
        Assert.True(top > 5.5 && top > 1.5 * HeavyParams.Standard.RunSpeed);
        Assert.False(d.Running);
        Assert.True(d.Velocity.Length < 0.2);
    }

    /// <summary>Lumps lower than a hand: careful, it slows down for them; daring, it runs on.</summary>
    [Fact]
    public void Daring_it_does_not_slow_down_for_low_things()
    {
        double Time(bool bold)
        {
            var t = new Terrain(40, 0.05);
            for (int k = 0; k < 5; k++) t.AddAabb(-4 + 1.6 * k, -2, 0, -3.9 + 1.6 * k, 2, 0.05, Materials.Concrete, "slab");
            t.BuildGrid();
            ILocomotion d = new QuadrupedParams().Create(t, new Vec2(-8, 0), 0);
            (d.Input.Gait, d.Input.Bold, d.Input.Velocity) = (WalkerGait.Auto, bold, new Vec2(d.Chassis.RunSpeed, 0));
            double s = 0;
            while (d.Position.X < 5 && s < 60) { Run(d, 0.05); s += 0.05; }
            return s;
        }
        var (careful, daring) = (Time(false), Time(true));
        _out.WriteLine($"> five slabs of 5 cm: careful {careful:F1} s, daring {daring:F1} s");
        Assert.True(daring < 0.75 * careful && daring < 15);
    }

    /// <summary>The small one's back bends about all three axes, as told while it stands, and the feet stay where they are.</summary>
    [Fact]
    public void The_back_bends_about_all_three_axes()
    {
        foreach (SpineBend want in new[] { new SpineBend(0.3, 0), new SpineBend(-0.3, 0), new SpineBend(0, 0.3), new SpineBend(0, 0, 0.25), new SpineBend(0.2, 0.2, -0.2) })
        {
            var q = (Quadruped)new QuadrupedParams().Create(Flat(), new Vec2(0, 0), 0);
            Run(q, 1);
            q.Input.Spine = want;
            Run(q, 2);
            Assert.InRange(q.Spine.Tuck, want.Tuck - 0.05, want.Tuck + 0.05);
            Assert.InRange(q.Spine.Turn, want.Turn - 0.05, want.Turn + 0.05);
            Assert.InRange(q.Spine.Twist, want.Twist - 0.05, want.Twist + 0.05);
            Assert.False(q.Fallen);
            Assert.All(q.Legs, l => Assert.True(Math.Abs(l.Foot.Z) < 0.01));
        }
    }
}
