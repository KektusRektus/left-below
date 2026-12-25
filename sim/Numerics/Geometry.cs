using System;

namespace LeftBelow.Sim.Numerics;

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

    /// <summary>A ray (unit direction) into an axis-aligned box from outside, before <paramref name="tMax"/>.</summary>
    public static bool RayBox(Vec3 o, Vec3 d, Vec3 centre, Vec3 half, double tMax, out double t, out Vec3 normal)
    {
        t = 0;
        normal = default;
        double t1 = tMax;
        bool hit = false;
        for (int i = 0; i < 3; i++)
        {
            (double p, double v, double h, Vec3 axis) = i switch
            {
                0 => (o.X - centre.X, d.X, half.X, Vec3.UnitX), 1 => (o.Y - centre.Y, d.Y, half.Y, Vec3.UnitY), _ => (o.Z - centre.Z, d.Z, half.Z, Vec3.UnitZ),
            };
            if (Math.Abs(v) < 1e-12)
            {
                if (Math.Abs(p) > h) return false;
                continue;
            }
            double a = (-Math.Sign(v) * h - p) / v, b = (Math.Sign(v) * h - p) / v;
            if (a > t) (t, normal, hit) = (a, axis * -Math.Sign(v), true);
            t1 = Math.Min(t1, b);
            if (t > t1) return false;
        }
        return hit;
    }

    /// <summary>A ray (unit direction) into a round rod with flat ends from outside, before <paramref name="tMax"/>.</summary>
    public static bool RayRod(Vec3 o, Vec3 d, Vec3 a, Vec3 b, double radius, double tMax, out double t, out Vec3 normal)
    {
        t = 0;
        normal = default;
        Vec3 u = b - a;
        double l = u.Length;
        if (l < 1e-9) return false;
        u *= 1 / l;
        Vec3 m = o - a;
        double md = Vec3.Dot(m, u), dd = Vec3.Dot(d, u);
        Vec3 mp = m - u * md, dp = d - u * dd;
        double qa = Vec3.Dot(dp, dp), qb = Vec3.Dot(mp, dp), qc = Vec3.Dot(mp, mp) - radius * radius;
        // the side
        if (qa > 1e-12 && qb * qb - qa * qc is >= 0 and var disc)
        {
            double s = (-qb - Math.Sqrt(disc)) / qa, h = md + dd * s;
            if (s > 0 && s < tMax && h >= 0 && h <= l)
            {
                t = s;
                normal = (mp + dp * s) * (1 / radius);
                return true;
            }
        }
        // the end it comes from
        if (Math.Abs(dd) < 1e-12) return false;
        double e = ((dd > 0 ? 0 : l) - md) / dd;
        if (e <= 0 || e >= tMax || (mp + dp * e).Length > radius) return false;
        t = e;
        normal = u * -Math.Sign(dd);
        return true;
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
