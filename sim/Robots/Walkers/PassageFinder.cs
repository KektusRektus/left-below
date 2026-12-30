using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Robots.Walkers;

/// <summary>A gap in what is ahead: the middle of its mouth on the ground, the way through (unit, horizontal), its
/// clear width [m] and the tallest of the asked body heights that goes through it (NaN: none does).</summary>
public readonly record struct Passage(Vec2 Mouth, Vec2 Axis, double Width, double Height, bool Fits);

/// <summary>
/// The passage check of every legged unit: is the way ahead clear for a body this wide and tall, and if not, is there
/// a gap it fits through when it draws its feet in and crouches? Casts parallel rays along the way it is going, over
/// the body's width and beyond, at a few heights; the edges of a gap are then found to under a millimetre.
/// </summary>
public sealed class PassageFinder
{
    private readonly ITerrain _terrain;
    /// <summary>A face that looks up as much as this is ground (39 degrees).</summary>
    private const double Walkable = 0.777;
    private readonly double _over;
    /// <param name="over">What is lower than this is stepped over, not squeezed past [m].</param>
    public PassageFinder(ITerrain terrain, double over = 0.06) => (_terrain, _over) = (terrain, over);

    /// <summary>How far to the side a gap may be [m], and the spacing of the rays.</summary>
    public const double Side = 0.46, Pitch = 0.02;
    /// <summary>Something this much behind the front of an obstacle counts as open [m].</summary>
    private const double Behind = 0.12;

    /// <summary>First thing hit going <paramref name="dir"/> by a box of half width <paramref name="half"/> reaching
    /// from what it steps over to <paramref name="top"/> over the ground: distance from <paramref name="at"/>, or
    /// null when clear up to <paramref name="look"/>.</summary>
    public double? Blocked(Vec2 at, double ground, Vec2 dir, double half, double top, double look)
    {
        double best = double.MaxValue;
        int n = Math.Max(2, (int)Math.Ceiling(2 * half / 0.03));
        for (int k = 0; k <= n; k++)
        {
            double y = -half + 2 * half * k / n;
            foreach (double z in Rows(top))
                if (Hit(at, ground, dir, y, z, look) is double d && d < best) best = d;
        }
        return best < double.MaxValue ? best : null;
    }

    /// <summary>Looks for a gap ahead of <paramref name="at"/>. <paramref name="heights"/>: the body's heights over the
    /// ground from standing down to crouched. Null when nothing is in the way or there is no gap at all.</summary>
    public Passage? Find(Vec2 at, double ground, Vec2 dir, double bodyWidth, double margin, double normalWidth, IReadOnlyList<double> heights, double look)
    {
        if (Blocked(at, ground, dir, normalWidth / 2, heights[0], look) is null) return null;
        Passage? tight = null;
        foreach (double top in heights)
        {
            if (Square(at, ground, dir, bodyWidth, margin, top, look) is not { } p) continue;
            if (p.Fits) return p;
            if (tight is null || p.Width > tight.Value.Width) tight = p;
        }
        // too low even crouched: still a hole, worth telling the operator about
        return tight ?? (Square(at, ground, dir, bodyWidth, margin, heights[^1] - 0.07, look) is { } low
            ? low with { Fits = false, Height = double.NaN } : null);
    }

    /// <summary>A gap seen at an angle looks narrower than it is (one side of a thick wall hides part of it): looks at
    /// it again from straight in front.</summary>
    private Passage? Square(Vec2 at, double ground, Vec2 dir, double bodyWidth, double margin, double top, double look)
    {
        if (Gap(at, ground, dir, bodyWidth, margin, top, look, out Vec2 front) is not { } p) return null;
        for (int i = 0; i < 2 && !p.Fits; i++)
        {
            Vec2 from = p.Mouth - front * 0.2;
            if (_terrain.SolidAt(new Vec3(from.X, from.Y, ground + 0.1))) return p;
            if (Gap(from, ground, front, bodyWidth, margin, top, look, out Vec2 f2) is not { } q) return p;
            p = q;
            front = f2;
        }
        return p;
    }

    private Passage? Gap(Vec2 at, double ground, Vec2 dir, double bodyWidth, double margin, double top, double look, out Vec2 front)
    {
        front = dir;
        int n = (int)Math.Round(2 * Side / Pitch);
        var d = new double[n + 1];
        int near = -1;
        for (int k = 0; k <= n; k++)
        {
            double y = -Side + k * Pitch;
            d[k] = First(at, ground, dir, y, top, look);
            if (Math.Abs(y) <= bodyWidth / 2 + 0.1 && d[k] < look && (near < 0 || d[k] < d[near])) near = k;
        }
        if (near < 0)
        {
            // clear at this height (what blocked the standing body is above it): straight on
            return new Passage(at + dir * Math.Min(look, 0.3), dir, 2 * Side, top, true);
        }
        double Y(int k) => -Side + k * Pitch;
        // the front of the obstacle: a line through its nearest points on each side (an obstacle met at an angle)
        double slope = Slope(d, near, look);
        front = (dir + new Vec2(dir.Y, -dir.X) * slope) * (1 / Math.Sqrt(1 + slope * slope));
        bool Open(double y, double dist) => dist > d[near] + slope * (y - Y(near)) + Behind;
        Passage? best = null;
        double bestScore = double.MaxValue;
        for (int k = 1; k <= n; k++)
        {
            if (!(Open(Y(k), d[k]) && !Open(Y(k - 1), d[k - 1]))) continue;
            int e = k;
            while (e <= n && Open(Y(e), d[e])) e++;
            if (e > n) break; // open to the side: nothing to squeeze through, the operator steers round it
            // refine both edges
            double r0 = Y(k - 1), r1 = Y(k), l0 = Y(e - 1), l1 = Y(e), dr = d[k - 1], dl = d[e];
            for (int i = 0; i < 7; i++)
            {
                double m = (r0 + r1) / 2, dm = First(at, ground, dir, m, top, look);
                if (Open(m, dm)) r1 = m; else { r0 = m; dr = dm; }
                m = (l0 + l1) / 2;
                dm = First(at, ground, dir, m, top, look);
                if (Open(m, dm)) l0 = m; else { l1 = m; dl = dm; }
            }
            var side = new Vec2(-dir.Y, dir.X);
            Vec2 right = at + side * r0 + dir * dr, left = at + side * l1 + dir * dl;
            Vec2 across = left - right;
            double width = across.Length;
            if (width < 0.03) continue;
            var axis = new Vec2(across.Y / width, -across.X / width);
            Vec2 mid = (left + right) * 0.5;
            // seen at an angle, a thick wall hides part of the mouth: the far side of the gap decides how wide it is
            bool fits = width >= bodyWidth + margin && Blocked(mid - axis * 0.05, ground, axis, bodyWidth / 2 + margin * 0.25, top, 0.4) is null;
            double score = Math.Abs((r0 + l1) / 2) + (fits ? 0 : 1);
            if (score < bestScore) { bestScore = score; best = new Passage(mid, axis, width, fits ? top : double.NaN, fits); }
            k = e;
        }
        return best;
    }

    /// <summary>How the obstacle's front runs across the way (distance per metre to the left), from the rays next to
    /// the nearest one; a steep or broken front counts as square to the way.</summary>
    private static double Slope(double[] d, int near, double look)
    {
        double sum = 0;
        int n = 0;
        for (int k = Math.Max(1, near - 6); k <= Math.Min(d.Length - 1, near + 6); k++)
        {
            if (d[k] >= look || d[k - 1] >= look) continue;
            double s = (d[k] - d[k - 1]) / Pitch;
            if (Math.Abs(s) > 1) continue;
            sum += s;
            n++;
        }
        return n >= 2 ? sum / n : 0;
    }

    private double First(Vec2 at, double ground, Vec2 dir, double y, double top, double look)
    {
        double best = look;
        foreach (double z in Rows(top)) if (Hit(at, ground, dir, y, z, look) is double d && d < best) best = d;
        return best;
    }

    private IEnumerable<double> Rows(double top)
    {
        for (double z = _over; z < top - 0.02; z += 0.045) yield return z;
        yield return top;
    }

    private double? Hit(Vec2 at, double ground, Vec2 dir, double y, double z, double look)
    {
        var o = new Vec3(at.X - dir.Y * y, at.Y + dir.X * y, ground + z);
        if (_terrain.SolidAt(o)) return 0;
        // (a face one can walk up is no obstacle: that is for the feet to decide)
        return _terrain.RayFirm(o, new Vec3(dir.X, dir.Y, 0), look) is { Leaf: false } h && h.Normal.Z < Walkable ? h.T : null;
    }
}
