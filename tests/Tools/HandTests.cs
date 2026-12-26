using System;
using System.Collections.Generic;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Tools;

/// <summary>The arm led by the operator, and the lever it works on.</summary>
public class HandTests(ITestOutputHelper o)
{
    private static readonly Loadout Arm = new() { Arm = new() };

    /// <summary>A breaker with its front to the south at the origin, and a unit before it.</summary>
    private static (World W, WalkerRobot U, SwitchLever L) Before(UnitKind kind, double gap = 0.10, double x = 0, double turned = 0, LeverParams? p = null)
    {
        var t = new Terrain(20, 0.05);
        t.BuildGrid();
        var w = new World(t);
        SwitchLever l = MissionProps.Breaker(t, new Vec3(0, 0, 0), Math.PI, p ?? new(), turned: true);
        w.AddLever(l);
        WalkerRobot u = w.AddWalker(kind.Design!.Carrying(Arm, null), new Rng(3), new Vec2(0, -3), Math.PI / 2);
        double nose = u.Params.Chassis.BodySize.X / 2;
        double yaw = Math.PI / 2 + turned;
        // its nose stands this far from the grip
        Vec2 at = new(l.Grip.X + x - Math.Cos(yaw) * (nose + gap), l.Grip.Y - Math.Sin(yaw) * (nose + gap));
        u.Reset(at, yaw);
        w.Run(0.4);
        return (w, u, l);
    }

    /// <summary>As an operator would do it: the tip to a point of the world, again and again while the unit rocks.</summary>
    private static void Go(World w, WalkerRobot u, Func<Vec3> to, bool grip, double seconds, Func<bool>? until = null)
    {
        for (double end = w.Time + seconds; w.Time < end && until?.Invoke() != true;)
        {
            Mat3 r = Mat3.FromQuat(u.Attitude);
            u.Hand!.Order(r.TransposeMultiply(to() - u.Position) - LeftBelow.Sim.Looks.ArmModel.Mount(u.Params.Chassis), grip);
            w.Run(0.02);
        }
    }

    public static IEnumerable<object[]> Units()
    {
        foreach (UnitKind k in UnitKind.All) if (k.Design is { } d && Pack.Of("arm").On(d).Loadout.Arm is not null) yield return new object[] { k.Name };
    }
    private static UnitKind Named(string n) => Array.Find(UnitKind.All, k => k.Name == n)!;

    [Theory]
    [MemberData(nameof(Units))]
    public void A_grip_led_up_closes_the_breaker(string name)
    {
        var (w, u, l) = Before(Named(name));
        Assert.Equal("ARM: manual control", w.Lead(u, l.Pin));
        w.Run(1);
        Go(w, u, () => l.Grip, false, 3, () => (u.Hand!.Tip - l.Grip).Length < 0.035);
        Go(w, u, () => l.Grip, true, 1, () => u.Hand!.Holding == l);
        Assert.Same(l, u.Hand!.Holding);
        double began = w.Time;
        Go(w, u, () => l.Grip + l.Way * 0.06, true, 6, () => l.On);
        o.WriteLine($"> {name}: closed {l.On} after {w.Time - began:F1} s, load {u.Hand!.Load:F2}, stretch {u.Hand.Stretch:F2}, travel {l.Travel:F2}, loudest {u.Hand.Loudest:F2}");
        Assert.True(l.On);
        // closed is closed
        Go(w, u, () => l.Grip + l.Way * -0.06, true, 1.5);
        Assert.True(l.On && l.Travel > 0.9);
    }

    /// <summary>Patrik: a closed breaker was thrown open again by accident all the time.</summary>
    [Theory]
    [InlineData("Tracks")]
    [InlineData("Walker")]
    public void A_closed_breaker_is_not_opened_by_accident_but_by_a_new_grip_and_a_pull(string name)
    {
        foreach (Mission.Station s in Mission.Stations)
        {
            var (w, u, l) = Before(Named(name), p: s.Lever);
            w.Lead(u, l.Pin);
            w.Run(1);
            Go(w, u, () => l.Grip, false, 3, () => (u.Hand!.Tip - l.Grip).Length < 0.035);
            Go(w, u, () => l.Grip, true, 1, () => u.Hand!.Holding == l);
            Go(w, u, () => l.Grip + l.Way * 0.06, true, 7, () => l.On);
            Assert.True(l.On, s.Name);
            // the hand that closed it goes down again before it lets go
            Go(w, u, () => l.Grip + l.Way * -0.08, true, 1.5);
            Assert.True(l.On && l.Travel > 0.9, $"{s.Name}: dragged down, {l.Travel:F2}");
            // it lets go and falls on it with all it has, from above and from the side
            Go(w, u, () => l.Grip, false, 0.5);
            Go(w, u, () => l.Grip + new Vec3(0, 0, 0.06), false, 1);
            Go(w, u, () => l.Grip + new Vec3(0, 0, -0.10), false, 1.5);
            Go(w, u, () => l.Grip + new Vec3(0.08, 0, 0.01), false, 1);
            Go(w, u, () => l.Grip + new Vec3(-0.08, 0, -0.05), false, 1);
            Assert.True(l.On && l.Travel > 0.9, $"{s.Name}: brushed against, {l.Travel:F2}");
            // on purpose
            Go(w, u, () => u.Hand!.Tip + new Vec3(0, -0.05, 0.03), false, 1);
            Go(w, u, () => l.Grip + new Vec3(0, -0.03, 0.03), false, 1.5);
            Go(w, u, () => l.Grip, false, 2, () => (u.Hand!.Tip - l.Grip).Length < 0.035);
            Go(w, u, () => l.Grip, true, 1, () => u.Hand!.Holding == l);
            Assert.Same(l, u.Hand!.Holding);
            w.Run(0.3);
            Assert.True(l.On, $"{s.Name}: gripped only");
            Go(w, u, () => l.Grip + l.Way * -0.06, true, 7, () => !l.On);
            Assert.False(l.On, $"{s.Name}: pulled, {l.Travel:F2}");
        }
    }

    [Fact]
    public void Let_go_too_early_it_falls_back()
    {
        var (w, u, l) = Before(UnitKind.Tracks);
        w.Lead(u, l.Pin);
        w.Run(1);
        Go(w, u, () => l.Grip, false, 3, () => (u.Hand!.Tip - l.Grip).Length < 0.03);
        Go(w, u, () => l.Grip, true, 1, () => u.Hand!.Holding == l);
        Go(w, u, () => l.Grip + l.Way * 0.05, true, 4, () => l.Travel > 0.25);
        Assert.InRange(l.Travel, 0.24, 0.4);
        Go(w, u, () => l.Grip, false, 0.8);
        Assert.False(l.On);
        Assert.Equal(0, l.Travel, 3);
        Assert.True(u.Hand!.Loudest > 0.2, "it strikes its end");
    }

    [Fact]
    public void Pushed_from_below_with_an_open_hand_it_turns_too()
    {
        var (w, u, l) = Before(UnitKind.Tracks);
        w.Lead(u, l.Pin);
        w.Run(1);
        Go(w, u, () => l.Grip - new Vec3(0, 0, 0.05), false, 2);
        Assert.Equal(0, l.Travel, 2);
        Go(w, u, () => u.Hand!.Tip with { X = 0, Y = l.Grip.Y } + new Vec3(0, 0, 0.05), false, 3, () => l.On);
        Assert.True(l.On, $"{l.Travel:F2}");
        Assert.Null(u.Hand!.Holding);
    }

    [Fact]
    public void Led_with_care_it_is_quieter()
    {
        double Noise(double lead)
        {
            var (w, u, l) = Before(UnitKind.Tracks);
            w.Lead(u, l.Pin);
            w.Run(1);
            Go(w, u, () => l.Grip, false, 3, () => (u.Hand!.Tip - l.Grip).Length < 0.03);
            Go(w, u, () => l.Grip, true, 1, () => u.Hand!.Holding == l);
            // over the middle, then either let go or hold on and let it down
            Go(w, u, () => l.Grip + l.Way * 0.05, true, 5, () => l.Travel > 0.53);
            Go(w, u, () => l.Grip + l.Way * lead, lead < 0.05, 5, () => l.On);
            Assert.True(l.On);
            w.Run(0.1);
            return u.Hand!.Loudest;
        }
        double wild = Noise(0.06), careful = Noise(0.002);
        o.WriteLine($"> let go {wild:F2}, held back {careful:F2}");
        Assert.True(careful < 0.6 * wild);
    }

    [Theory]
    [InlineData(0.6)]
    [InlineData(-0.6)]
    [InlineData(1.3)]
    public void The_unit_need_not_stand_straight_before_it(double turned)
    {
        var (w, u, l) = Before(UnitKind.Tracks, gap: 0.08, turned: turned);
        Vec3 stood = u.Position;
        w.Lead(u, l.Pin);
        w.Run(1);
        Go(w, u, () => l.Grip, false, 3, () => (u.Hand!.Tip - l.Grip).Length < 0.03);
        Go(w, u, () => l.Grip, true, 1, () => u.Hand!.Holding == l);
        Go(w, u, () => l.Grip + l.Way * 0.06, true, 6, () => l.On);
        Assert.True(l.On, $"> travel {l.Travel:F2} stretch {u.Hand!.Stretch:F2} holds {u.Hand.Holding is not null} local {u.Hand.Local} at {u.Position} grip {l.Grip}");
        Assert.True((u.Position - stood).Length < 0.03, "it stands where it was parked");
    }

    [Fact]
    public void It_stops_at_what_is_in_the_way_and_at_the_end_of_its_reach()
    {
        var (w, u, l) = Before(UnitKind.Tracks);
        w.Lead(u, l.Pin);
        w.Run(1);
        // into the panel beside the lever
        Go(w, u, () => new Vec3(0.15, 0, 0.25), false, 3);
        Vec3 tip = u.Hand!.Tip;
        o.WriteLine($"> tip {tip}, load {u.Hand.Load:F2}");
        Assert.True(tip.Y < -MissionProps.BreakerSize.Y / 2, "it is outside of the panel");
        Assert.True(u.Hand.Touching && u.Hand.Load > 0.3);
        // the floor holds it as well
        Go(w, u, () => new Vec3(0.12, l.Grip.Y - 0.05, -0.2), false, 2);
        Assert.True(u.Hand.Tip.Z > 0, $"{u.Hand.Tip}");
        // and no further than the arm is long
        Go(w, u, () => u.Position + new Vec3(-2, -0.5, 0.1), false, 3);
        Assert.InRange((u.Hand.Local).Length, 0.1, u.Hand.Params.Wrist + u.Hand.Params.Fingers + 0.01);
    }

    [Fact]
    public void With_the_hand_out_the_unit_creeps_and_what_it_held_slips()
    {
        var (w, u, l) = Before(UnitKind.Tracks);
        w.Lead(u, l.Pin);
        w.Run(1);
        Go(w, u, () => l.Grip, false, 3, () => (u.Hand!.Tip - l.Grip).Length < 0.03);
        Go(w, u, () => l.Grip, true, 1, () => u.Hand!.Holding == l);
        Vec3 from = u.Position;
        for (int i = 0; i < 200; i++) { u.Input.Velocity = new Vec2(-0.6, 0); w.Run(0.01); }
        double went = (u.Position - from).Length;
        Assert.InRange(went, 0.08, 0.24);
        Assert.False(l.On);
        for (int i = 0; i < 200; i++) { u.Input.Velocity = new Vec2(-0.6, 0); w.Run(0.01); }
        Assert.Null(u.Hand!.Holding);
        // put away it drives as ever
        w.Lead(u);
        w.Run(1.5);
        Assert.Null(u.Hand);
    }

    [Fact]
    public void Its_pictures_come_over_the_radio_as_fast_as_the_link_carries_them()
    {
        int Pictures(double loss, out HandPacket? last)
        {
            var (w, u, l) = Before(UnitKind.Tracks);
            var got = new List<HandPacket>();
            var link = w.FitRadio(u, PlaySetup.Default().RadioOf(UnitKind.Tracks), new Rng(9), new Vec2(0, -4));
            link.ExtraLoss = loss;
            link.Delivered = (p, _) => { if (p is HandPacket h) got.Add(h); };
            w.Run(0.3);
            w.Lead(u, l.Pin);
            w.Run(1);
            got.Clear();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            w.Run(2);
            o.WriteLine($"> two seconds took {clock.ElapsedMilliseconds} ms");
            last = got.Count > 0 ? got[^1] : null;
            Assert.Equal(0, link.Falls);
            return got.Count;
        }
        int near = Pictures(0, out HandPacket? seen), weak = Pictures(60, out _), none = Pictures(80, out _);
        o.WriteLine($"> {near} good, {weak} weak, {none} without a link");
        Assert.InRange(near, 20, 30);
        Assert.True(weak < 0.8 * near && none == 0);
        // there is something to be seen on them, and the lever is yellow
        Assert.Equal(seen!.Width * seen.Height * 3, seen.Rgb.Length);
        int yellow = 0;
        for (int i = 0; i < seen.Rgb.Length; i += 3) if (seen.Rgb[i] > 90 && seen.Rgb[i] > 1.5 * seen.Rgb[i + 2]) yellow++;
        o.WriteLine($"> {yellow} yellow pixels");
        Assert.True(yellow > 40);
    }

    [Fact]
    public void Without_a_link_no_order_comes_through()
    {
        var (w, u, l) = Before(UnitKind.Tracks);
        var link = w.FitRadio(u, PlaySetup.Default().RadioOf(UnitKind.Tracks), new Rng(9), new Vec2(0, -4));
        w.Run(0.3);
        w.Lead(u, l.Pin);
        w.Run(1);
        Go(w, u, () => l.Grip, false, 1);
        Vec3 was = u.Hand!.Wanted;
        link.ExtraLoss = 90;
        w.Run(0.1);
        Go(w, u, () => u.Position + new Vec3(0, 0, 0.4), false, 0.6);
        Assert.Equal(was, u.Hand!.Wanted);
    }

    [Fact]
    public void In_the_lab_every_breaker_is_near_and_can_be_thrown_again_and_again()
    {
        var run = new Expedition(Lab.Ground);
        Site site = run.At(0);
        Mission m = site.Mission;
        Assert.Equal(Mission.Stations.Count, m.Switches.Count);
        TeamUnit u = run.Team[0];
        var w = (WalkerRobot)u.Robot;
        World world = site.World;
        world.Run(0.5);
        for (int i = 0; i < m.Switches.Count; i++)
        {
            SwitchLever l = m.Switches[i].Lever;
            Assert.True(MathUtil.Hypot(m.Switches[i].At.X - site.Level.Spawn.X, m.Switches[i].At.Y - site.Level.Spawn.Y) < 4.5);
            Vec3 front = Vec3.Cross(Vec3.UnitZ, l.Across) * 1;
            Vec2 at = new(l.Grip.X + front.X * 0.24, l.Grip.Y + front.Y * 0.24);
            w.Reset(at, Math.Atan2(-front.Y, -front.X));
            world.Run(0.4);
            Assert.Same(m.Switches[i], run.SwitchBy(u));
            Assert.Equal("ARM: manual control", run.Lead(u));
            world.Run(1);
            foreach (bool on in new[] { true, false, true })
            {
                Go(world, w, () => l.Grip, false, 3, () => (w.Hand!.Tip - l.Grip).Length < 0.035);
                Go(world, w, () => l.Grip, true, 1, () => w.Hand!.Holding == l);
                Go(world, w, () => l.Grip + l.Way * (on ? 0.06 : -0.06), true, 7, () => l.On == on || (on ? l.Travel > 0.6 : l.Travel < 0.4));
                Go(world, w, () => l.Grip, false, 0.6); // over the middle the spring does the rest
                Assert.True(l.On == on, $"> {i} {on}: travel {l.Travel:F2} stretch {w.Hand!.Stretch:F2} holds {w.Hand.Holding is not null}");
                Go(world, w, () => l.Grip, false, 0.5);
            }
            run.Check(_ => new MissionEvidence(0, (_, _) => 0));
            o.WriteLine($"> {m.Objectives[i].Text}: {m.Objectives[i].Note}");
            Assert.Equal(2, m.RecordOf(i)!.Times);
            Assert.True(m.Objectives[i].Done);
        }
        Assert.False(run.GoalMet);
    }

    [Fact]
    public void On_a_job_the_last_lever_brings_the_current_back()
    {
        var run = new Expedition(PlaySetup.Default(4) with { Unit = UnitKind.Tracks, Pack = Pack.Of("arm"), Kind = JobKind.Power, Fauna = Fauna.Stalkers, Difficulty = Difficulty.Empty, Dressing = 0 });
        Site site = run.At(0);
        foreach (Mission.Switch s in site.Mission.Switches)
        {
            Assert.False(site.Mains);
            for (int i = 0; i < 8000 && !s.On; i++) { s.Lever.Step(2, 1e-3); }
            Assert.True(s.On);
        }
        Assert.True(site.Mains);
    }
}
