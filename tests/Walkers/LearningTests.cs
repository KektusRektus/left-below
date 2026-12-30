using System;
using System.Linq;
using LeftBelow.Sim.Learning;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;

namespace LeftBelow.Tests.Walkers;

/// <summary>What the gaits were learned with: the same seed learns the same, on however many threads, and it does get better.</summary>
public class LearningTests
{
    private static readonly double[] Goal = { 0.2, 0.7, 0.45, 0.9 };

    private static double Off(double[] x) => x.Zip(Goal, (a, b) => (a - b) * (a - b)).Sum();

    private static Evolution Learned(int seed, int threads, int classes)
    {
        var e = new Evolution(new[] { 0.5, 0.5, 0.5, 0.5 }, seed, 16, 0.15);
        for (int i = 0; i < classes; i++) e.Next(x => -Off(x), s => s, threads);
        return e;
    }

    [Fact]
    public void It_finds_what_scores_best()
    {
        Evolution e = Learned(3, 1, 60);
        Assert.Equal(60, e.Generation);
        Assert.InRange(Off(e.Best), 0, 0.002);
    }

    [Fact]
    public void The_same_seed_learns_the_same_on_any_number_of_threads()
    {
        Assert.Equal(Learned(5, 1, 12).Middle, Learned(5, 4, 12).Middle);
        Assert.NotEqual(Learned(5, 1, 12).Middle, Learned(6, 1, 12).Middle);
    }

    [Fact]
    public void A_pupil_of_the_gallop_is_marked_the_same_every_time_and_the_learned_one_runs()
    {
        var a = new GaitSchool(false, new QuadrupedParams().GallopSpeed);
        double[] now = GaitSchool.Of(a.First);
        Marks m = a.Mark(now), again = new GaitSchool(false, new QuadrupedParams().GallopSpeed).Mark(now);
        Assert.Equal(m, again);
        // (the mean of a go that also turns and brakes)
        Assert.True(m.Fast > 1.5 && m.Falls <= 1, m.ToString());
    }

    [Fact]
    public void A_class_can_be_written_down_and_read()
    {
        var c = new SchoolClass(4, 0.05, new[] { (new[] { 0.1, 0.25 }, new Marks(1.5, 3.2, 0.7, 0.1, 2)) });
        SchoolClass r = SchoolClass.Read(c.Line());
        Assert.Equal((c.Number, c.Spread), (r.Number, r.Spread));
        Assert.Equal(c.Pupils[0].Pupil, r.Pupils[0].Pupil);
        Assert.Equal(c.Pupils[0].Marks, r.Pupils[0].Marks);
    }

    [Theory]
    [InlineData(0.2)]
    [InlineData(0.34)]
    public void The_learned_climbing_gets_up_and_stays_up(double high)
    {
        var p = new QuadrupedParams();
        ClimbMarks m = new ClimbSchool(p, high, ClimbMoves.For(p.Climbs, high)).Mark(ClimbMoves.For(p.Climbs, high));
        Assert.True(m.Up > 0.99 && m.Falls == 0, m.ToString());
    }
}
