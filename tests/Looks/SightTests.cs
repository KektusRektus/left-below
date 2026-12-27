using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Looks;

public class SightTests(ITestOutputHelper o)
{
    /// <summary>What the game draws of a piece of work is where the cameras of the units see it.</summary>
    [Fact]
    public void The_triangles_of_a_sight_are_where_its_rays_hit()
    {
        var run = new Expedition(Lab.Ground);
        IReadOnlyList<Sight> sights = run.At(0).World.Sights();
        Assert.True(sights.Count > 10);
        int tried = 0, hit = 0;
        foreach (Sight s in sights)
        {
            var all = s.All().ToList();
            Assert.All(all, t => Assert.InRange(t.Normal.Length, 0.99, 1.01));
            for (int i = 0; i < all.Count; i += 1 + all.Count / 60)
            {
                var (a, b, c, n, _) = all[i];
                if (Vec3.Cross(b - a, c - a).Length < 1e-7) continue;
                Vec3 mid = (a + b + c) * (1 / 3.0);
                tried++;
                // (from close before it: something else may stand nearer, but nothing lets the ray through)
                if (s.Hit(mid + n * 0.004, n * -1, 0.02) is { T: < 0.0062 }) hit++;
            }
        }
        o.WriteLine($"> {hit} of {tried}");
        Assert.True(tried > 300);
        Assert.True(hit > 0.97 * tried, $"{hit} of {tried}");
    }
}
