using System;

namespace Saltopto.Sim.Numerics;

/// <summary>Distances between simple shapes.</summary>
public static class Geometry
{
    /// <summary>Smallest distance between segments <paramref name="p1"/>–<paramref name="q1"/> and
    /// <paramref name="p2"/>–<paramref name="q2"/> [m].</summary>
    public static double Distance(Vec3 p1, Vec3 q1, Vec3 p2, Vec3 q2)
    {
        Vec3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
        double a = Vec3.Dot(d1, d1), e = Vec3.Dot(d2, d2), f = Vec3.Dot(d2, r), s, t;
        if (a < 1e-12 && e < 1e-12) return r.Length;
        if (a < 1e-12) { s = 0; t = MathUtil.Clamp(f / e, 0, 1); }
        else
        {
            double c = Vec3.Dot(d1, r);
            if (e < 1e-12) { t = 0; s = MathUtil.Clamp(-c / a, 0, 1); }
            else
            {
                double b = Vec3.Dot(d1, d2), den = a * e - b * b;
                s = den > 1e-12 ? MathUtil.Clamp((b * f - c * e) / den, 0, 1) : 0;
                t = (b * s + f) / e;
                if (t < 0) { t = 0; s = MathUtil.Clamp(-c / a, 0, 1); }
                else if (t > 1) { t = 1; s = MathUtil.Clamp((b - c) / a, 0, 1); }
            }
        }
        return (p1 + d1 * s - p2 - d2 * t).Length;
    }

    /// <summary>The segment passes through an axis-aligned box.</summary>
    public static bool CrossesBox(Vec3 a, Vec3 b, Vec3 centre, Vec3 half)
    {
        double t0 = 0, t1 = 1;
        return Slab(a.X - centre.X, b.X - a.X, half.X, ref t0, ref t1) && Slab(a.Y - centre.Y, b.Y - a.Y, half.Y, ref t0, ref t1)
            && Slab(a.Z - centre.Z, b.Z - a.Z, half.Z, ref t0, ref t1);
    }

    private static bool Slab(double o, double d, double h, ref double t0, ref double t1)
    {
        if (Math.Abs(d) < 1e-12) return Math.Abs(o) <= h;
        double a = (-h - o) / d, b = (h - o) / d;
        if (a > b) (a, b) = (b, a);
        t0 = Math.Max(t0, a);
        t1 = Math.Min(t1, b);
        return t0 <= t1;
    }
}
