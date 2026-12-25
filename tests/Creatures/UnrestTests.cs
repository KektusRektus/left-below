using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Creatures;
using Pack = LeftBelow.Sim.Play.Pack;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Creatures;

/// <summary>The hidden unrest of a floor: what raises it, what it does, how it passes.</summary>
public class UnrestTests
{
    private readonly ITestOutputHelper _out;
    public UnrestTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void Noise_raises_it_quiet_lowers_it_and_a_hunt_ends()
    {
        var u = new Unrest(20);
        double t = 0;
        bool Run(double s) { bool over = false; for (int i = 0; i < s * 4; i++) over |= u.Step(0.25, t += 0.25); return over; }
        Run(120);
        Assert.InRange(u.Level, 14, 18); // two minutes of nothing
        Assert.Equal(Mood.Asleep, u.Mood);
        double was = u.Level;
        u.Noise(Vec3.Zero, 25, t);
        Assert.Equal(8, u.Level - was, 1);
        was = u.Level;
        u.Noise(Vec3.Zero, 40, t);
        Assert.InRange(u.Level - was, 19, 20);
        Run(1);
        Assert.Equal(Mood.Restless, u.Mood);
        for (int i = 0; i < 3; i++) u.Noise(Vec3.Zero, 25, t);
        Run(1);
        Assert.Equal(Mood.Searching, u.Mood);
        u.Noise(Vec3.Zero, 40, t);
        Assert.False(Run(1));
        Assert.Equal(Mood.Hunting, u.Mood);
        Assert.True(Run(Unrest.HuntTime + 1));
        Assert.Equal(Mood.Restless, u.Mood);
        Assert.InRange(u.Level, 38, 41);
        Assert.Equal(1, u.Hunts);
    }

    private static (Expedition X, World W, WalkerRobot R) In(int seed, Difficulty d)
    {
        var x = new Expedition(PlaySetup.Default(seed) with { Unit = UnitKind.Rover, Hazards = HazardLevel.None, Pits = PitLevel.None, Difficulty = d });
        return (x, x.Team[0].Site.World, (WalkerRobot)x.Team[0].Robot);
    }

    [Fact]
    public void They_sleep_until_there_is_noise_and_then_come()
    {
        int came = 0, runs = 0;
        foreach (int seed in new[] { 3, 5, 7, 11 })
        {
            var (_, w, r) = In(seed, Difficulty.Calm);
            Vec3 bed = w.Things[0].Position;
            w.Run(40);
            Assert.Equal(Mood.Asleep, w.Unrest!.Mood);
            Assert.True((w.Things[0].Position - bed).Length < 0.01, "it walks in its sleep");
            double before = (w.Things[0].Position - r.Position).Length;
            w.Unrest.Wake(90);
            w.Run(85);
            double after = w.Things.Min(t => (t.Position - r.Position).Length);
            runs++;
            if (after < 6 || (w.Things[0].Position - bed).Length > 8 || w.Things.Any(t => t.State is ThingState.Stalk or ThingState.Attack || t.Attacks > 0)) came++;
            _out.WriteLine($"> seed {seed}: {before:F1} m away, after a hunt {after:F1} m, {(w.Things[0].Position - bed).Length:F1} m from its bed, {w.Things[0].State}, attacks {w.Things[0].Attacks}");
        }
        Assert.True(came >= runs - 1);
    }

    [Fact]
    public void Doors_open_that_nobody_touched_and_never_in_sight()
    {
        int opened = 0;
        foreach (int seed in new[] { 3, 5, 7 })
        {
            var (_, w, r) = In(seed, Difficulty.Normal);
            w.Unrest!.Wake(45);
            var shut = w.Doors.Select(d => d.State).ToArray();
            for (int i = 0; i < 40; i++)
            {
                w.Unrest.Wake(45);
                w.Run(4);
                for (int k = 0; k < shut.Length; k++)
                {
                    if (w.Doors[k].State == shut[k]) continue;
                    if (shut[k] == Door.Shut)
                    {
                        opened++;
                        Assert.True((w.Doors[k].Door.At - r.Position).Length > 4.5);
                        Assert.NotEqual(DoorLock.Welded, w.Doors[k].Door.Lock);
                    }
                    shut[k] = w.Doors[k].State;
                }
            }
            _out.WriteLine($"> seed {seed}: {w.Doors.Count} doors, open now {w.Doors.Count(d => d.State == Door.Open)}, knocks {w.Events.Count(e => e.Kind is "knock" or "groan" or "thud")}");
        }
        Assert.True(opened >= 3);
    }

    /// <summary>What a careful unit and a reckless one make of the same floor in six minutes.</summary>
    [Fact]
    public void How_one_goes_about_it_decides()
    {
        double Drive(UnitKind k, bool reckless)
        {
            var x = new Expedition(PlaySetup.Default(7) with { Unit = k, Pack = Pack.Of("autoloader"), Hazards = HazardLevel.None, Pits = PitLevel.None, Difficulty = Difficulty.Calm });
            World w = x.Team[0].Site.World;
            var r = (WalkerRobot)x.Team[0].Robot;
            for (int i = 0; i < 180; i++)
            {
                r.Input.TurnRate = i % 8 < 4 ? 0.3 : -0.3;
                r.Input.Velocity = new Vec2(i % 16 < 8 ? 0.2 : -0.2, 0);
                w.Run(1);
                if (reckless && i % 25 == 5) w.FireShotgun(r);
            }
            return w.Unrest!.Level;
        }
        double quiet = Drive(UnitKind.Rover, false), walker = Drive(UnitKind.Quadruped, false), loud = Drive(UnitKind.Rover, true);
        _out.WriteLine($"> after three minutes: rover {quiet:F0}, walker {walker:F0}, rover that shoots {loud:F0}");
        Assert.InRange(quiet, 0, 12);
        Assert.InRange(walker, 0, 25);
        Assert.True(loud > quiet + 25);
    }
}
