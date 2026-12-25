using System;
using System.Collections.Generic;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim;
using LeftBelow.Sim.Numerics;
using Xunit;

namespace LeftBelow.Tests.Mapping;

public class CloudRasterTests
{
    /// <summary>A floor at 0.03 m and a wall at x = 2, a little rough.</summary>
    private static float[] Room(int seed)
    {
        var rng = new Rng(seed);
        var p = new List<float>();
        for (double a = 0.01; a < 2; a += 0.02)
            for (double b = 0.01; b < 2; b += 0.02)
            {
                p.AddRange(new[] { (float)a, (float)b, (float)(0.03 + 0.008 * rng.NextGaussian()) });
                p.AddRange(new[] { (float)(2.02 + 0.008 * rng.NextGaussian()), (float)b, (float)(0.03 + a) });
            }
        return p.ToArray();
    }

    [Theory]
    [InlineData(0.05)]
    [InlineData(0.1)]
    [InlineData(0.2)]
    [InlineData(0.4)]
    public void Every_dot_lies_on_the_raster_and_there_is_one_in_a_cell(double cell)
    {
        float[] dots = CloudRaster.Snap(Room(1), cell, 0.03);
        var seen = new HashSet<(long, long, long)>();
        for (int i = 0; i < dots.Length; i += 3)
        {
            double x = dots[i] / cell - 0.5, y = dots[i + 1] / cell - 0.5, z = (dots[i + 2] - 0.03) / cell;
            foreach (double v in new[] { x, y, z }) Assert.InRange(Math.Abs(v - Math.Round(v)), 0, 1e-3);
            Assert.True(seen.Add(((long)Math.Round(x), (long)Math.Round(y), (long)Math.Round(z))));
        }
        // the floor is one layer: 2 m by 2 m
        int floor = 0;
        for (int i = 0; i < dots.Length; i += 3) if (Math.Abs(dots[i + 2] - 0.03) < 0.01 && dots[i] < 2) floor++;
        Assert.Equal((int)Math.Round(2 / cell) * (int)Math.Round(2 / cell), floor);
    }

    [Fact]
    public void The_dots_stay_where_they_are_when_the_points_come_anew()
    {
        var a = Cells(CloudRaster.Snap(Room(1), 0.1, 0.03));
        var b = Cells(CloudRaster.Snap(Room(2), 0.1, 0.03));
        int same = 0;
        foreach (var c in a) if (b.Contains(c)) same++;
        Assert.True(same > 0.97 * Math.Max(a.Count, b.Count), $"{same} of {a.Count} / {b.Count}");
    }

    [Fact]
    public void What_spills_over_the_border_does_not_make_a_second_wall()
    {
        var p = new List<float>();
        for (int i = 0; i < 400; i++) p.AddRange(new[] { i % 10 == 0 ? 1.001f : 0.99f, 0.005f + 0.01f * (i % 100), 0.5f });
        float[] dots = CloudRaster.Snap(p.ToArray(), 0.1, 0);
        Assert.Equal(10, dots.Length / 3);
        for (int i = 0; i < dots.Length; i += 3) Assert.Equal(0.95f, dots[i], 3);
    }

    private static HashSet<(int, int, int)> Cells(float[] d)
    {
        var s = new HashSet<(int, int, int)>();
        for (int i = 0; i < d.Length; i += 3) s.Add(((int)Math.Round(d[i] * 100), (int)Math.Round(d[i + 1] * 100), (int)Math.Round(d[i + 2] * 100)));
        return s;
    }
}
