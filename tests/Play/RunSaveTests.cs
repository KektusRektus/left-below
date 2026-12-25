using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Play;

/// <summary>A run put into a save at any moment and taken up again.</summary>
public class RunSaveTests(ITestOutputHelper o)
{
    /// <summary>Everything that differs between two saves, but for how exactly a unit stands.</summary>
    private static List<string> Differences(string a, string b, double near = 1e-9)
    {
        var l = new List<string>();
        void Compare(JsonElement x, JsonElement y, string at)
        {
            if (x.ValueKind != y.ValueKind) { l.Add($"{at}: {x} / {y}"); return; }
            switch (x.ValueKind)
            {
                case JsonValueKind.Object:
                    var there = y.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
                    foreach (JsonProperty p in x.EnumerateObject())
                        if (there.Remove(p.Name, out JsonElement q)) Compare(p.Value, q, $"{at}.{p.Name}"); else l.Add($"{at}.{p.Name} is gone");
                    foreach (string k in there.Keys) l.Add($"{at}.{k} is new");
                    break;
                case JsonValueKind.Array:
                    if (x.GetArrayLength() != y.GetArrayLength()) { l.Add($"{at}: {x.GetArrayLength()} / {y.GetArrayLength()}"); break; }
                    for (int i = 0; i < x.GetArrayLength(); i++) Compare(x[i], y[i], $"{at}[{i}]");
                    break;
                case JsonValueKind.Number:
                    double tolerance = at.StartsWith(".team") && at.Contains(".at.") ? 0.03 : at.Contains(".attitude.") ? 0.12 : near;
                    if (Math.Abs(x.GetDouble() - y.GetDouble()) > tolerance) l.Add($"{at}: {x} / {y}");
                    break;
                default:
                    if (x.ToString() != y.ToString()) l.Add($"{at}: {x} / {y}");
                    break;
            }
        }
        Compare(JsonDocument.Parse(a).RootElement, JsonDocument.Parse(b).RootElement, "");
        return l;
    }

    private Expedition Again(Expedition run, out string saved)
    {
        saved = run.Save().Write();
        RunState? state = RunState.Parse(saved);
        Assert.NotNull(state);
        Expedition? again = Expedition.Resume(state!, UnitKind.All, out string? why);
        Assert.Null(why);
        List<string> l = Differences(saved, again!.Save().Write());
        foreach (string s in l) o.WriteLine("> " + s);
        Assert.Empty(l);
        return again;
    }

    private static void Go(Expedition run, double seconds, params Site[] on)
    {
        for (double t = 0; t < seconds; t += 0.25)
        {
            foreach (Site s in on) s.World.Run(0.25);
            run.Step();
        }
    }

    private static PlaySetup Deep(int seed) => PlaySetup.Default(seed) with
    {
        Hazards = HazardLevel.Many, Fauna = Fauna.Mix, Floors = 2, Return = true, Unrest = true, Haunted = true, Before = new PlaceState(0), Kind = JobKind.Power, Target = 0,
    };

    private static Expedition Busy(int seed)
    {
        PlaySetup s = Deep(seed).With(new[] { new Crew(UnitKind.Tracks, Pack.Of("arm", "camera", "decoy:2", "mine:2")) { Name = "Osier" }, new Crew(UnitKind.Quadruped, Pack.Empty) { Condition = 0.8 } });
        var run = new Expedition(s);
        Site top = run.At(0);
        var a = (WalkerRobot)run.Team[0].Robot;
        Go(run, 2, top);
        a.Input.Velocity = new Vec2(0.25, 0);
        a.Radio!.DropRelay(a.Position);
        top.World.DropDecoy(a);
        Go(run, 3, top);
        top.World.SetClaymore(a);
        a.Input.Velocity = default;
        top.World.Blast(a.Position + new Vec3(3, 0, 0), 0.3);
        run.Team[1].Link.DropRelay(run.Team[1].Robot.Position);
        Go(run, 2, top);
        return run;
    }

    [Theory]
    [InlineData(3)]
    [InlineData(8)]
    public void A_run_taken_up_again_is_the_run_that_was_saved(int seed)
    {
        Expedition run = Busy(seed);
        Assert.NotEmpty(run.At(0).World.Claymores);
        Expedition again = Again(run, out _);
        Assert.Equal(run.At(0).World.Time, again.At(0).World.Time);
        Assert.Equal(run.At(0).World.Things.Select(t => t.Position), again.At(0).World.Things.Select(t => t.Position));
        Assert.Equal(run.Team.Select(u => u.Link.Relays.Count), again.Team.Select(u => u.Link.Relays.Count));
    }

    [Fact]
    public void It_goes_on_from_there_the_same_way_every_time()
    {
        Expedition run = Busy(5);
        RunState s = RunState.Parse(run.Save().Write())!;
        string After()
        {
            Expedition e = Expedition.Resume(s, UnitKind.All, out _)!;
            ((WalkerRobot)e.Team[0].Robot).Input.Velocity = new Vec2(0.2, 0);
            Go(e, 3, e.At(0));
            Assert.All(e.Team, u => Assert.False(u.Lost || u.Robot.Fallen));
            Assert.True(e.Team[0].Link.LastAckTime > s.Floors[0].Time + 2); // it is on the radio
            return e.Save().Write();
        }
        Assert.Equal(After(), After());
    }

    [Fact]
    public void Standby_and_deep_sleep_come_back_too()
    {
        var run = new Expedition((Deep(4) with { Hazards = HazardLevel.None, Unrest = false, Haunted = false, Difficulty = Difficulty.Empty })
            .With(new[] { new Crew(UnitKind.Rover, Pack.Empty), new Crew(UnitKind.Hopper, Pack.Empty), new Crew(UnitKind.Quadruped, Pack.Empty) }));
        World w = run.At(0).World;
        Go(run, 1, run.At(0));
        foreach (TeamUnit u in run.Team) w.Fold(u.Robot);
        w.Sleep(run.Team[1].Robot);
        w.Sleep(run.Team[2].Robot);
        Go(run, 4, run.At(0));
        Expedition again = Again(run, out _);
        Assert.Equal(new[] { false, true, true }, again.Team.Select(u => u.Robot.Limp!.Asleep));
        Assert.All(again.Team, u => Assert.True(u.Robot.Limp!.Folds));
        Go(again, 3, again.At(0));
        foreach (TeamUnit u in again.Team) again.At(0).World.Unfold(u.Robot);
        Go(again, 2, again.At(0));
        Assert.All(again.Team, u => Assert.False(u.Robot.Fallen || u.Lost));
    }

    [Fact]
    public void Floors_loads_and_wrecks_come_back_too()
    {
        PlaySetup s = (Deep(4) with { Target = 1, Kind = JobKind.Recover, Hazards = HazardLevel.None, Unrest = false, Haunted = false, Fauna = Fauna.Stalkers, Difficulty = Difficulty.Calm })
            .With(new[] { new Crew(UnitKind.Heavy, Pack.Empty), new Crew(UnitKind.Hopper, Pack.Empty), new Crew(UnitKind.Rover, Pack.Of("arm")), new Crew(UnitKind.Scout, Pack.Empty) });
        var run = new Expedition(s);
        Site top = run.At(0);
        TeamUnit big = run.Team[0], small = run.Team[1], rover = run.Team[2], drone = run.Team[3];
        Go(run, 1, top);
        if (big.Kind.Berths > 0 && small.Kind.Rides) { ((LeftBelow.Sim.Robots.Hopper)small.Robot).Reset(new Vec2(big.Robot.Position.X + 0.7, big.Robot.Position.Y), 0); o.WriteLine("> " + run.Dock(big)); }
        ((WalkerRobot)drone.Robot).Input.SitUp = false;
        Go(run, 1, top);
        // the rover goes down, and takes the unit that lies there on its strap
        var lift = top.Level.Lift!.Value;
        ((WalkerRobot)rover.Robot).Reset(new Vec2(lift.X, lift.Y), 0);
        rover.Link.Ideal = true; // (or it goes back for the radio)
        o.WriteLine("> " + run.Use(rover));
        Go(run, 2, top);
        Again(run, out _); // (on the way)
        Go(run, 6, top);
        Assert.Equal(1, rover.Site.Floor);
        Site below = run.At(1);
        rover.Link.Ideal = true;
        Assert.NotEmpty(run.Wrecks);
        Vec3 lies = run.Wrecks[0].Robot.Position;
        var w = (WalkerRobot)rover.Robot;
        for (int k = 0; k < 24 && w.Towing is null; k++)
        {
            w.Reset(new Vec2(lies.X + 0.5 * Math.Cos(k * Math.Tau / 24), lies.Y + 0.5 * Math.Sin(k * Math.Tau / 24)), k * Math.Tau / 24 + Math.PI);
            Go(run, 0.5, below);
            if (below.World.ArmOptions(w).FirstOrDefault(x => x.Task == ArmTask.Tow) is not { } tow) continue;
            o.WriteLine("> " + below.World.UseArm(w, tow));
            Go(run, 6, below);
        }
        Assert.NotNull(w.Towing);
        drone.Robot.Hurt(9);
        Go(run, 1, top, below);
        Expedition again = Again(run, out _);
        Assert.Equal(1, again.Team[2].Site.Floor);
        Assert.Same(again.Wrecks[0], again.Towed(again.Team[2]));
        Assert.Equal(run.Aboard(big).Count, again.Aboard(again.Team[0]).Count);
        Assert.True(again.Team[3].Lost);
        Go(again, 1, again.At(0), again.At(1));
    }

    [Fact]
    public void A_save_that_makes_no_sense_is_refused()
    {
        RunState s = Busy(3).Save();
        Assert.Null(Expedition.Resume(s with { Team = s.Team.Take(1).ToArray() }, UnitKind.All, out string? why));
        Assert.Equal("damaged file", why);
        Assert.Null(Expedition.Resume(s with { Floors = new[] { s.Floors[0] with { Floor = s.Floors[0].Floor with { Floor = 7 } } } }, UnitKind.All, out why));
        Assert.Null(Expedition.Resume(s with { Team = new[] { s.Team[0] with { Carrier = 9 }, s.Team[1] } }, UnitKind.All, out why));
        Assert.Null(Expedition.Resume(s, UnitKind.All.Where(k => k.Name != "Tracks").ToArray(), out why));
        Assert.Equal("design Tracks not found", why);
    }
}
