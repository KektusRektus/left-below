using System;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Play;

/// <summary>How bad the music takes it to be (<see cref="Danger"/>).</summary>
public class DangerTests
{
    private readonly ITestOutputHelper _out;
    public DangerTests(ITestOutputHelper output) => _out = output;

    private const double Dt = 0.1;

    private static (World W, BunkerLevel L) Hall()
    {
        var t = new Terrain(14, 0.05);
        t.BuildGrid();
        var open = new bool[56 * 56];
        Array.Fill(open, true);
        return (new World(t), new BunkerLevel
        {
            Seed = 1, Terrain = t, Open = open, OpenN = 56, OpenCell = 0.25, Rooms = new[] { new Room(0, 0, new Vec2(-4, -4), 4, 4, true), new Room(1, 0, new Vec2(4, -4), 4, 4, true) }, StartRoom = 0,
            Spawn = new Vec2(0, 0), Base = new Vec2(-4, 0), Puddles = Array.Empty<Puddle>(), Labels = Array.Empty<LevelLabel>(), Hazards = Array.Empty<Hazard>(),
        });
    }

    private static WalkerRobot Rover(World w, double x, double y, double fibre = 0)
    {
        WalkerRobot u = w.AddWalker(UnitKind.Rover.Design! with { Loadout = new Loadout { Fibre = fibre > 0 ? new FibreParams { Length = fibre } : null } }, new Rng(3 + w.Units.Count), new Vec2(x, y), 0);
        w.FitRadio(u, new(), new Rng(8 + w.Units.Count), new Vec2(-6.5, y));
        return u;
    }

    /// <summary>Runs the place for so long and gives the worst there was.</summary>
    private Threat Worst(World w, Danger d, double seconds)
    {
        Threat worst = Threat.None, was = d.Now;
        for (double t = 0; t < seconds; t += Dt)
        {
            w.Run(Dt);
            Threat now = d.Step(Dt, new[] { w });
            if (now != was) _out.WriteLine($"> {w.Time:F1} s: {now}");
            was = now;
            if (now > worst) worst = now;
        }
        return worst;
    }

    [Fact]
    public void Nothing_there_is_nothing_to_fear()
    {
        var (w, _) = Hall();
        Rover(w, 0, 0);
        Assert.Equal(Threat.None, Worst(w, new Danger(), 5));
    }

    [Theory]
    [InlineData(null, Threat.Attacked)]
    [InlineData(2.0, Threat.Closing)]
    [InlineData(14.0, Threat.Attacked)]
    public void An_attack_is_worse_with_another_unit_near(double? away, Threat want)
    {
        var (w, l) = Hall();
        Rover(w, 5, 5);
        if (away is double a) Rover(w, 5 - a / Math.Sqrt(2), 5 - a / Math.Sqrt(2));
        w.AddPack(l, new Rng(5), new ThingParams { Breed = Breed.Loader }, new Vec2(5, 2.4));
        Assert.Equal(want, Worst(w, new Danger(), 6));
    }

    [Fact]
    public void A_stalker_is_heard_from_the_start_and_its_attack_before_it_lands()
    {
        var (w, l) = Hall();
        Rover(w, 0, 0);
        w.AddPack(l, new Rng(5), new ThingParams { Breed = Breed.Stalker }, new Vec2(3, 0));
        var d = new Danger();
        double followed = -1, struck = -1;
        for (int i = 0; i < 1500 && w.Things[0].Attacks == 0; i++)
        {
            w.Run(Dt);
            Threat t = d.Step(Dt, new[] { w });
            if (t == Threat.Stalked && followed < 0) followed = w.Time;
            if (t == Threat.Attacked && struck < 0) struck = w.Time;
        }
        _out.WriteLine($"> followed {followed:F1} s, struck {struck:F1} s, hit {w.Time:F1} s");
        Assert.True(w.Things[0].Attacks > 0);
        Assert.InRange(followed, 0, struck - 5);
        Assert.True(w.Time - struck > 5, $"{w.Time - struck:F1} s before the hit");
    }

    [Fact]
    public void Ticks_are_a_storm()
    {
        var (w, l) = Hall();
        Rover(w, 0, 0);
        w.AddPack(l, new Rng(5), new ThingParams { Breed = Breed.Tick }, new Vec2(2.6, 0));
        Assert.Equal(Threat.Storm, Worst(w, new Danger(), 40));
    }

    [Fact]
    public void Two_units_attacked_shortly_after_each_other_are_a_storm_even_far_apart()
    {
        var (w, l) = Hall();
        Rover(w, 5.5, 5.5);
        Rover(w, -5.5, -5.5);
        w.AddPack(l, new Rng(5), new ThingParams { Breed = Breed.Loader }, new Vec2(5.5, 3));
        var d = new Danger();
        Assert.Equal(Threat.Attacked, Worst(w, d, 3));
        w.AddPack(l, new Rng(6), new ThingParams { Breed = Breed.Loader }, new Vec2(-5.5, -3));
        Assert.Equal(Threat.Storm, Worst(w, d, 6));
    }

    [Fact]
    public void A_cut_fibre_is_a_danger_for_a_while_and_a_whole_one_is_none()
    {
        var (w, _) = Hall();
        WalkerRobot u = Rover(w, -5, 0, fibre: 40);
        World.FitLine(u, LineKind.Fibre, 40);
        w.TieLine(u, LineKind.Fibre, new Vec3(-6.5, 0, 0));
        u.Input.Velocity = new Vec2(0.4, 0);
        var d = new Danger();
        Assert.Equal(Threat.None, Worst(w, d, 10));
        u.Input.Velocity = default;
        w.Blast(w.Lines[0].Path[3], 0.4);
        Assert.False(w.Lines[0].Whole);
        Assert.Equal(Threat.Closing, d.Step(Dt, new[] { w }));
        Worst(w, d, Danger.HoldBig - 1);
        Assert.Equal(Threat.Closing, d.Now);
        Worst(w, d, 2);
        Assert.Equal(Threat.None, d.Now);
    }

    [Fact]
    public void Whatever_walks_along_the_fibre_is_a_danger_to_it_but_not_over_and_over()
    {
        var (w, l) = Hall();
        WalkerRobot u = Rover(w, -5, 0, fibre: 40);
        World.FitLine(u, LineKind.Fibre, 40);
        w.TieLine(u, LineKind.Fibre, new Vec3(-6.5, 0, 0));
        u.Input.Velocity = new Vec2(0.4, 0);
        w.Run(20);
        u.Input.Velocity = default;
        w.Run(1);
        // (loaders of the sort that is deaf and blind would be best; one that roams will do: it is watched only till it goes for the unit)
        w.AddPack(l, new Rng(5), new ThingParams { Breed = Breed.Loader }, new Vec2(-3.5, 0.9));
        Thing th = w.Things[0];
        var d = new Danger();
        Threat first = Threat.None;
        for (int i = 0; i < 300 && first == Threat.None; i++) { w.Run(Dt); first = d.Step(Dt, new[] { w }); if (th.State == ThingState.Attack) break; }
        _out.WriteLine($"> {first}, it does {th.State}, {w.Lines[0].Near(th.Position with { Z = 0 }, Danger.LineReach)}");
        Assert.Equal(Threat.Closing, first);
    }

    [Fact]
    public void After_a_letter_all_fear_is_gone_at_once()
    {
        var (w, l) = Hall();
        Rover(w, 0, 0);
        w.AddPack(l, new Rng(5), new ThingParams { Breed = Breed.Tick }, new Vec2(2.6, 0));
        var d = new Danger();
        for (int i = 0; i < 400 && d.Now != Threat.Storm; i++) Worst(w, d, Dt);
        Assert.Equal(Threat.Storm, d.Now);
        w.Hush();
        Assert.Equal(Threat.None, Worst(w, d, 20));
    }

    /// <summary>Two units about a real bunker, each a while in every room: the calm pieces need most of the time.</summary>
    [Fact]
    public void A_run_is_calm_most_of_the_time()
    {
        var share = new double[6][];
        var starts = new int[6][];
        System.Threading.Tasks.Parallel.For(0, 6, n =>
        {
            var x = new Expedition(PlaySetup.Default(21 + n) with { Unit = UnitKind.Tracks, Pack = LeftBelow.Sim.Play.Pack.Of("fibre"), Mates = new[] { new Crew(UnitKind.Rover, LeftBelow.Sim.Play.Pack.Empty) }, Difficulty = n % 2 == 0 ? Difficulty.Normal : Difficulty.Hard, Fauna = Fauna.Mix });
            var d = new Danger();
            var rng = new Rng(n);
            var worlds = new[] { x.Team[0].Site.World };
            BunkerLevel l = x.Team[0].Site.Level;
            (share[n], starts[n]) = (new double[5], new int[5]);
            for (int i = 0; i < 3600; i++)
            {
                if (i % 450 == 449) foreach (TeamUnit u in x.Team) if (rng.NextDouble() < 0.7 && !u.Lost) ((WalkerRobot)u.Robot).Drive.Reset(l.Rooms[(int)(rng.NextDouble() * l.Rooms.Count)].Center, 0);
                if (i % 40 == 0) foreach (TeamUnit u in x.Team) ((WalkerRobot)u.Robot).Input.Velocity = new Vec2(rng.NextDouble() < 0.6 ? 0.25 : 0, 0);
                worlds[0].Run(Dt);
                Threat was = d.Now, now = d.Step(Dt, worlds);
                share[n][(int)now] += 1 / 36.0;
                if (now > was) starts[n][(int)now]++;
            }
        });
        for (int n = 0; n < 6; n++) _out.WriteLine($"> {n}: calm {share[n][0]:F0} %, stalked {share[n][1]:F0} % ({starts[n][1]}x), attacked {share[n][2]:F0} % ({starts[n][2]}x), closing {share[n][3]:F0} % ({starts[n][3]}x), storm {share[n][4]:F0} % ({starts[n][4]}x)");
        Assert.True(share.Average(s => s[0]) > 60, $"{share.Average(s => s[0]):F0} %");
        Assert.True(share.Average(s => s[3] + s[4]) < 20, $"{share.Average(s => s[3] + s[4]):F0} %");
    }
}
