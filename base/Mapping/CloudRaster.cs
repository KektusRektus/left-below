using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Base.Mapping;

/// <summary>
/// Puts a point cloud on a fixed raster for the eye (Patrik's idea): one point per cell of a lattice that stays where it is, so that
/// walls and floors become even rows of dots and nothing swims when the map is made anew. The floor lies on a layer of the
/// lattice. A wall that runs along the border between two cells would light up both: a cell with much less in it than the one next
/// to it, with nothing on its other side, is left out. The maps themselves keep what was measured.
/// </summary>
public static class CloudRaster
{
    /// <summary>With less than this share of its neighbour's points a cell is only what spilled over from it.</summary>
    private const double Spill = 0.25;

    /// <param name="points">x, y, z of every point.</param>
    /// <param name="cell">Raster [m].</param>
    /// <param name="floor">Height of the floor.</param>
    /// <returns>x, y, z of every dot, in the order in which the cells were first hit.</returns>
    public static float[] Snap(float[] points, double cell, double floor)
    {
        var count = new Dictionary<(int X, int Y, int Z), int>();
        var order = new List<(int X, int Y, int Z)>();
        for (int i = 0; i + 2 < points.Length; i += 3)
        {
            var key = ((int)Math.Floor(points[i] / cell), (int)Math.Floor(points[i + 1] / cell), (int)Math.Floor((points[i + 2] - floor) / cell + 0.5));
            if (count.TryGetValue(key, out int n)) count[key] = n + 1;
            else { count[key] = 1; order.Add(key); }
        }
        int At(int x, int y, int z) => count.GetValueOrDefault((x, y, z));
        bool Spilled(int n, int a, int b) => (b == 0 && n < Spill * a) || (a == 0 && n < Spill * b);
        var dots = new List<float>(order.Count * 3);
        foreach (var k in order)
        {
            int n = count[k];
            if (Spilled(n, At(k.X - 1, k.Y, k.Z), At(k.X + 1, k.Y, k.Z)) || Spilled(n, At(k.X, k.Y - 1, k.Z), At(k.X, k.Y + 1, k.Z))
                || Spilled(n, At(k.X, k.Y, k.Z - 1), At(k.X, k.Y, k.Z + 1))) continue;
            dots.Add((float)((k.X + 0.5) * cell));
            dots.Add((float)((k.Y + 0.5) * cell));
            dots.Add((float)(k.Z * cell + floor));
        }
        return dots.ToArray();
    }
}
