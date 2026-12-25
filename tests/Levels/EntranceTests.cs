using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Levels;

/// <summary>What a bunker looks like from outside.</summary>
public class EntranceTests
{
    private readonly ITestOutputHelper _out;
    public EntranceTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void The_same_bunker_looks_the_same_and_another_one_does_not()
    {
        foreach (int seed in new[] { 0, 1, 7, -5, 123456789, int.MinValue, int.MaxValue })
        {
            Assert.Equal(Entrance.Of(seed), Entrance.Of(seed));
            Assert.Equal(Entrance.Of(seed).Outside(out Vec3 a).All, Entrance.Of(seed).Outside(out Vec3 b).All);
            Assert.Equal(a, b);
            Assert.NotEqual(Entrance.Of(seed).Outside(out _).All, Entrance.Of(unchecked(seed + 1)).Outside(out _).All);
        }
    }

    [Fact]
    public void It_does_not_matter_what_the_job_is_and_the_gate_is_the_one_inside()
    {
        var c = new Career { Seed = 5 };
        foreach (Place p in Region.Of(c.Seed).Take(4))
        {
            BunkerLevel l = BunkerGenerator.Generate(p.Where.SeedOf(0), p.Where.BunkerAt(0));
            Assert.Equal(Entrance.Of(p.Where.Seed), l.Gate!.Look);
        }
        foreach (Contract k in c.Offers()) Assert.Equal(k.Place.Where.Seed, k.Where.Seed);
    }

    [Fact]
    public void The_bunkers_of_a_career_differ()
    {
        for (int seed = 1; seed <= 5; seed++)
        {
            List<Entrance> all = Region.Of(seed).Select(p => Entrance.Of(p.Where.Seed)).ToList();
            int kinds = all.Select(e => (e.Gate, e.Front)).Distinct().Count();
            _out.WriteLine($"> {seed}: {kinds} kinds of gate and building in {all.Count} bunkers");
            Assert.True(kinds >= 6);
        }
    }

    [Fact]
    public void Nothing_stands_in_the_way_of_the_units()
    {
        var bad = new List<string>();
        Parallel.For(0, 60, seed =>
        {
            // (ruts, the slab and puddles are flat)
            List<Piece> near = Entrance.Of(seed).Outside(out _).All.Where(p => Math.Abs(p.At.X) - p.Size.Length / 2 < Entrance.HoleHalf).ToList();
            for (double y = Entrance.Field; y < Entrance.Dark - 0.05; y += 0.04)
                for (double x = -0.78; x < 0.79; x += 0.12)
                    for (double z = 0.03; z < Entrance.HoleHeight; z += 0.1)
                        foreach (Piece p in near)
                            if (p.Holds(new Vec3(x, y, z)))
                            {
                                lock (bad) bad.Add($"{seed}: {p.Of} {p.Shape} at {x:F2} {y:F2} {z:F2}");
                                return;
                            }
        });
        foreach (string b in bad) _out.WriteLine("> " + b);
        Assert.Empty(bad);
    }
}
