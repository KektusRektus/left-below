using System;
using System.Linq;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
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

/// <summary>Everything at once: two units in the worst bunker, with every key pressed at random, down the lift and back.
/// Nothing may break, nothing may leave the level, and the same seed gives the same run.</summary>
public class SoakTests
{
    private readonly ITestOutputHelper _out;
    public SoakTests(ITestOutputHelper output) => _out = output;

    /// <summary>All of it at once, whatever it weighs.</summary>
    private static readonly Loadout Everything = new()
    {
        Instruments = InstrumentParams.All.Select(i => i.Kind).ToArray(), Arm = new(), Charges = 2, Fibre = new(), Flashbangs = 2, Launcher = new(), Sounder = new(), Utility = new(),
        Decoys = 2, Mines = 1, Siren = new(), Flamer = new(), Turret = new(),
    };

    [Theory]
    [InlineData(11, "Heavy", "Hopper")]
    [InlineData(12, "Tracks", "Scout")]
    [InlineData(13, "Walker", "Biped")]
    public void Every_key_at_random(int seed, string first, string second)
    {
        string a = Run(seed, first, second, 14, true);
        _out.WriteLine("> " + a);
        Assert.Equal(Run(seed, first, second, 3, false), Run(seed, first, second, 3, false));
    }

    private static Vec2 OpenNear(BunkerLevel l, Rng rng)
    {
        for (int k = 0; k < 1000; k++)
        {
            double a = Math.Tau * rng.NextDouble(), d = 1.5 + 2 * rng.NextDouble(), o = l.Terrain.Origin;
            var p = new Vec2(l.Spawn.X + d * Math.Cos(a), l.Spawn.Y + d * Math.Sin(a));
            int i = (int)Math.Floor((p.X - o) / l.OpenCell), j = (int)Math.Floor((p.Y - o) / l.OpenCell);
            if (i >= 0 && j >= 0 && i < l.OpenN && j < l.OpenN && l.Open[j * l.OpenN + i]) return p;
        }
        return l.Spawn;
    }

    private static string Run(int seed, string first, string second, double seconds, bool ride)
    {
        UnitKind Kind(string n) => UnitKind.All.First(u => u.Name == n);
        var x = new Expedition(PlaySetup.Default(seed) with
        {
            Difficulty = Difficulty.Dread, Hazards = HazardLevel.Cursed, Debris = DebrisLevel.Heavy, Pits = PitLevel.Many, Floors = 2, Return = true,
            Unit = Kind(first), Pack = Pack.Empty, Improve = p => p with { Loadout = Everything, Shotgun = ShotgunParams.Autoloader }, Mates = new[] { new Crew(Kind(second), Pack.Of("microphone", "sonar", "environment", "magnetometer", "geiger", "rangefinder", "decoy")) },
        });
        var rng = new Rng(seed * 17 + 1);
        BaseStation Listen(TeamUnit u)
        {
            Terrain t = u.Site.Level.Terrain;
            var b = new BaseStation(new BaseStationParams { StanceFloor = true, SpinScan = true, PoseGraph = true }, new MapBounds(t.Origin, t.Size));
            u.Link.Delivered = b.Receive;
            u.Link.CorrectionSource = () => b.Correction;
            return b;
        }
        foreach (TeamUnit u in x.Team) Listen(u);
        // company from the start
        Site top = x.At(0);
        foreach (LeftBelow.Sim.Creatures.Breed b in LeftBelow.Sim.Creatures.Breed.All)
            top.World.AddPack(top.Level, new Rng(seed + (int)b.Mind), new LeftBelow.Sim.Creatures.ThingParams { Breed = b }, OpenNear(top.Level, rng));
        int used = 0, rides = 0;
        for (double t = 0; t < seconds; t += 0.1)
        {
            foreach (TeamUnit u in x.Team)
            {
                if (u.Out || u.Ride is not null || u.Robot is not WalkerRobot w) continue;
                if (rng.NextDouble() < 0.15)
                {
                    w.Input.Velocity = new Vec2((1.6 * rng.NextDouble() - 0.5) * w.Params.Chassis.TopSpeed, 0);
                    w.Input.TurnRate = (rng.NextDouble() - 0.5) * 2 * w.Params.Chassis.TopTurn;
                }
                World d = u.Site.World;
                if (rng.NextDouble() > 0.7) continue;
                used++;
                switch ((int)(rng.NextDouble() * 15))
                {
                    case 0: d.DropDecoy(w); break;
                    case 1: d.SetClaymore(w); break;
                    case 2: d.LightFlamer(w); break;
                    case 3: d.SwitchSiren(w); break;
                    case 4: d.SwitchTurret(w); break;
                    case 5: d.DropCharge(w); break;
                    case 6: d.ThrowFlashbang(w); break;
                    case 7: d.FireLauncher(w); break;
                    case 8: d.Chirp(w); break;
                    case 9: d.StartPatch(w); break;
                    case 10: d.UseArm(w); break;
                    case 11: d.FireStrobe(w); break;
                    case 12: d.FireShotgun(w); break;
                    case 13: if (u.Link.RelaysLeft > 0) u.Link.DropRelay(w.Position); break;
                    default: if (t > 11) x.Use(u); break; // at the way in twice: out
                }
            }
            if (ride && Math.Abs(t - 8) < 0.05 && x.Team[0].Robot is WalkerRobot r && r.Armed && !r.Fallen && x.Team[0].Site.Level.Lift is Vec2 pad)
            {
                r.Drive.Reset(pad, 0);
                r.Input.Velocity = new Vec2(0, 0);
                r.Input.TurnRate = 0;
                x.Team[0].Site.World.Run(0.2);
                x.Use(x.Team[0]);
            }
            foreach (Site? s in x.Sites) if (s is not null && s.World.Units.Count > 0) s.World.Run(0.1);
            if (x.Step() is { } moved) { Listen(moved); rides++; }
            x.Check(_ => new MissionEvidence(0, (_, _) => 0));
            foreach (TeamUnit u in x.Team)
            {
                Vec3 p = u.Robot.Position;
                double half = u.Site.Level.Terrain.Size / 2;
                Assert.True(double.IsFinite(p.Length) && Math.Abs(p.X) < half + 1 && Math.Abs(p.Y) < half + 1 && p.Z is > -3 and < 5, $"{u.Kind.Name} at {p} after {t:F1} s");
            }
        }
        return FormattableString.Invariant($"{first}+{second}: {used} commands, {rides} rides, kinds {x.Sites.Where(s => s is not null).SelectMany(s => s!.World.Events).Select(e => e.Kind).Distinct().Count()}, events {x.Sites.Where(s => s is not null).Sum(s => s!.World.Events.Count)}, dead things {x.Sites.Where(s => s is not null).Sum(s => s!.World.Things.Count(h => h.Dead))}, ")
             + string.Join("; ", x.Team.Select(u => FormattableString.Invariant($"{u.Kind.Name} floor {u.Site.Floor} integrity {u.Robot.Integrity:F2} at {u.Robot.Position.X:F4} {u.Robot.Position.Y:F4}")));
    }
}
