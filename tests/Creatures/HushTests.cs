using System;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Creatures;

/// <summary>After a letter was read the units are left alone for a while (<see cref="World.Hush"/>).</summary>
public class HushTests
{
    private readonly ITestOutputHelper _out;
    public HushTests(ITestOutputHelper output) => _out = output;

    private static (World W, WalkerRobot U) Go(Breed b, Vec2 at)
    {
        var t = new Terrain(14, 0.05);
        t.BuildGrid();
        var open = new bool[56 * 56];
        Array.Fill(open, true);
        var level = new BunkerLevel
        {
            Seed = 1, Terrain = t, Open = open, OpenN = 56, OpenCell = 0.25, Rooms = new[] { new Room(0, 0, new Vec2(-4, -4), 4, 4, true), new Room(1, 0, new Vec2(4, -4), 4, 4, true) }, StartRoom = 0,
            Spawn = new Vec2(0, 0), Base = new Vec2(-4, 0), Puddles = Array.Empty<Puddle>(), Labels = Array.Empty<LevelLabel>(), Hazards = Array.Empty<Hazard>(),
        };
        var w = new World(t);
        WalkerRobot u = w.AddWalker(UnitKind.Rover.Design!, new Rng(3), level.Spawn, 0);
        w.FitRadio(u, new LeftBelow.Sim.Radio.LinkParams(), new Rng(8), level.Base);
        w.AddPack(level, new Rng(5), new ThingParams { Breed = b }, at);
        return (w, u);
    }

    private static int Attacks(World w) => w.Things.Sum(t => t.Attacks);

    [Theory]
    [InlineData("loader")]
    [InlineData("ticks")]
    [InlineData("stalker")]
    [InlineData("sentry")]
    public void Whatever_is_after_a_unit_lets_go_and_comes_back_when_it_is_over(string kind)
    {
        Breed b = kind switch { "loader" => Breed.Loader, "ticks" => Breed.Tick, "sentry" => Breed.Sentry, _ => Breed.Stalker };
        var (w, u) = Go(b, new Vec2(2.6, 0));
        if (kind == "sentry")
        {
            // where it looks
            Thing g = w.Things[0];
            w.Place(u, new Vec2(g.Position.X + 2.6 * Math.Cos(g.Aim), g.Position.Y + 2.6 * Math.Sin(g.Aim)), 0);
        }
        // it is about to strike
        for (int i = 0; i < 1200 && !w.Things.Any(t => t.State is ThingState.Attack or ThingState.Challenge); i++) w.Run(0.1);
        Assert.Contains(w.Things, t => t.State is ThingState.Attack or ThingState.Challenge);
        w.Hush();
        double end = w.HushUntil, hull = u.Integrity;
        int before = Attacks(w);
        Assert.Equal(World.HushTime, end - w.Time, 6);
        while (w.Time < end - 0.05)
        {
            w.Run(0.1);
            Assert.DoesNotContain(w.Things, t => t.State is ThingState.Attack or ThingState.Challenge or ThingState.Stalk or ThingState.Hunt || t.StrikeAt is not null || t.FireAt is not null);
        }
        Assert.Equal(before, Attacks(w));
        Assert.Equal(hull, u.Integrity);
        double near = w.Things.Min(t => (t.Position - u.Position).Length);
        // it went away on its own legs, as far as the hall allows; what is bolted down stays
        if (kind != "sentry") Assert.True(near > 5, $"{near:F1} m away");
        w.Run(0.2);
        if (kind == "ticks") foreach (Thing t in w.Things) t.Hear(u.Position, w.Time, 99); // (they roam where they cannot see it: it makes a noise)
        for (int i = 0; i < 2400 && Attacks(w) == before; i++) w.Run(0.1);
        _out.WriteLine($"> {kind}: {near:F1} m away at the end, strikes again {w.Time - end:F0} s after it");
        Assert.True(Attacks(w) > before);
        Assert.True(w.Time - end > 4, "no strike the moment it is over");
    }

    [Fact]
    public void A_rigger_above_a_unit_does_not_drop()
    {
        var (w, u) = Go(Breed.Rigger, new Vec2(0.3, 0));
        w.Hush();
        w.Run(World.HushTime - 0.1);
        Assert.Equal(0, Attacks(w));
        Assert.Equal(1, u.Integrity);
        // caught in the middle of its drop it goes back up
        (w, u) = Go(Breed.Rigger, new Vec2(0.3, 0));
        double roof = w.Things[0].Position.Z;
        for (int i = 0; i < 100 && w.Things[0].State != ThingState.Attack; i++) w.Run(0.05);
        Assert.Equal(ThingState.Attack, w.Things[0].State);
        w.Hush();
        w.Run(5);
        Assert.Equal(0, Attacks(w));
        Assert.Equal(roof, w.Things[0].Position.Z, 1);
    }

    [Fact]
    public void One_that_is_hurt_fights_back()
    {
        var (w, _) = Go(Breed.Loader, new Vec2(2.6, 0));
        w.Hush();
        w.Run(5);
        Assert.Equal(ThingState.Roam, w.Things[0].State);
        w.Things[0].Hurt(20, w.Time);
        w.Run(2);
        Assert.Equal(ThingState.Attack, w.Things[0].State);
        Assert.True(w.Hushed);
    }

    [Fact]
    public void Nothing_knocks_or_opens_even_in_the_middle_of_a_hunt()
    {
        var x = new Expedition(PlaySetup.Default(7) with { Unit = UnitKind.Rover, Hazards = HazardLevel.None, Pits = PitLevel.None, Difficulty = Difficulty.Calm });
        World w = x.Team[0].Site.World;
        w.Unrest!.Wake(100);
        w.Run(20);
        Assert.Equal(Mood.Hunting, w.Unrest.Mood);
        w.Hush();
        int hits = Attacks(w);
        double began = w.Time;
        w.Run(World.HushTime - 0.1);
        Assert.DoesNotContain(w.Events.Where(e => e.Time > began), e => e.Kind is "knock" or "groan" or "thud" or "door" or "creak" or "collapse");
        Assert.Equal(hits, Attacks(w));
    }

    [Fact]
    public void A_letter_begins_it_on_every_floor_and_a_save_keeps_it()
    {
        var x = new Expedition(PlaySetup.Default(8) with { Unit = UnitKind.Rover, Hazards = HazardLevel.None, Floors = 3, Target = 0, Notes = new[] { "war-1-1" } });
        Site s = x.At(0), below = x.At(1);
        TeamUnit u = x.Team[0];
        s.World.Run(3);
        Assert.False(s.World.Hushed);
        LaidNote n = s.Notes[0];
        s.World.Place(u.Robot, s.Level.NearestWalked(new Vec2(n.At.X, n.At.Y)), 0);
        Assert.Equal("Note scanned", x.ScanNote(u));
        Assert.Equal(s.World.Time + World.HushTime, s.World.HushUntil, 6);
        Assert.True(below.World.Hushed);
        Assert.True(x.At(2).World.Hushed); // one nobody has been to yet
        s.World.Run(10);
        Expedition again = Expedition.Resume(RunState.Parse(x.Save().Write())!, UnitKind.All, out string? why)!;
        Assert.Null(why);
        World w = again.At(0).World;
        Assert.Equal(s.World.HushUntil, w.HushUntil, 6);
        Assert.All(w.Things, t => Assert.Equal(w.HushUntil, t.QuietUntil));
        Assert.Equal(World.HushTime - 10, w.HushUntil - w.Time, 1);
    }
}
