using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Design;

/// <summary>An extrusion with its numbers worked out [m]: a profile on a plane between two depths along the normal.</summary>
public sealed record Solid
{
    /// <summary>The step that made it (a mirrored or patterned copy: the mirror or pattern).</summary>
    public int Feature { get; init; }
    public SketchPlane Plane { get; init; }
    public ProfileKind Profile { get; init; }
    public Vec2 Centre { get; init; }
    /// <summary>Half sides of a rectangle; a circle's radius in X.</summary>
    public Vec2 Half { get; init; }
    public double Corner { get; init; }
    public IReadOnlyList<Vec2> Points { get; init; } = Array.Empty<Vec2>();
    public double From { get; init; }
    public double To { get; init; }
    public double Wall { get; init; }
    public BodyOperation Operation { get; init; }
    public StructureMaterial Material { get; init; }

    /// <summary>Which body axis (0 x, 1 y, 2 z) the plane's u, v and normal are.</summary>
    public static (int U, int V, int N) Axes(SketchPlane p) => p switch { SketchPlane.Top => (0, 1, 2), SketchPlane.Front => (1, 2, 0), _ => (0, 2, 1) };

    /// <summary>A point given on the plane, in the body frame.</summary>
    public static Vec3 Place(SketchPlane p, double u, double v, double n) => p switch
    {
        SketchPlane.Top => new Vec3(u, v, n), SketchPlane.Front => new Vec3(n, u, v), _ => new Vec3(u, n, v),
    };

    public static (double U, double V, double N) Local(SketchPlane p, Vec3 x) => p switch
    {
        SketchPlane.Top => (x.X, x.Y, x.Z), SketchPlane.Front => (x.Y, x.Z, x.X), _ => (x.X, x.Z, x.Y),
    };

    /// <summary>Distance to the profile's outline, negative inside [m].</summary>
    public double Outline(double u, double v)
    {
        u -= Centre.X;
        v -= Centre.Y;
        switch (Profile)
        {
            case ProfileKind.Circle: return MathUtil.Hypot(u, v) - Half.X;
            case ProfileKind.Rectangle:
            {
                double c = Math.Min(Corner, Math.Min(Half.X, Half.Y)), a = Math.Abs(u) - Half.X + c, b = Math.Abs(v) - Half.Y + c;
                return MathUtil.Hypot(Math.Max(a, 0), Math.Max(b, 0)) + Math.Min(Math.Max(a, b), 0) - c;
            }
            default:
            {
                double best = double.PositiveInfinity;
                bool inside = false;
                for (int i = 0, j = Points.Count - 1; i < Points.Count; j = i++)
                {
                    Vec2 p = Points[i], q = Points[j];
                    double ex = q.X - p.X, ey = q.Y - p.Y, wx = u - p.X, wy = v - p.Y;
                    double t = MathUtil.Clamp((wx * ex + wy * ey) / Math.Max(1e-18, ex * ex + ey * ey), 0, 1);
                    best = Math.Min(best, MathUtil.Hypot(wx - ex * t, wy - ey * t));
                    if (p.Y > v != q.Y > v && u < ex * (v - p.Y) / (q.Y - p.Y) + p.X) inside = !inside;
                }
                return inside ? -best : best;
            }
        }
    }

    /// <summary>Whether the point is in its material (the hollow of a shell is not).</summary>
    public bool Contains(Vec3 x)
    {
        var (u, v, n) = Local(Plane, x);
        if (n < From || n > To) return false;
        double d = Outline(u, v);
        if (d > 0) return false;
        return Wall <= 0 || d > -Wall || n < From + Wall || n > To - Wall;
    }

    /// <summary>Corners of its box in the body frame.</summary>
    public (Vec3 Low, Vec3 High) Bounds()
    {
        double u0 = -Half.X, u1 = Half.X, v0 = -Half.Y, v1 = Half.Y;
        if (Profile == ProfileKind.Circle) (v0, v1) = (u0, u1);
        else if (Profile == ProfileKind.Polygon)
        {
            u0 = v0 = double.PositiveInfinity;
            u1 = v1 = double.NegativeInfinity;
            foreach (Vec2 p in Points)
            {
                (u0, u1) = (Math.Min(u0, p.X), Math.Max(u1, p.X));
                (v0, v1) = (Math.Min(v0, p.Y), Math.Max(v1, p.Y));
            }
        }
        return (Place(Plane, Centre.X + u0, Centre.Y + v0, From), Place(Plane, Centre.X + u1, Centre.Y + v1, To));
    }

    public Solid Moved(Vec3 d)
    {
        var (u, v, n) = Local(Plane, d);
        return this with { Centre = new Vec2(Centre.X + u, Centre.Y + v), From = From + n, To = To + n };
    }

    public Solid Mirrored(MirrorAxis axis)
    {
        int a = axis == MirrorAxis.LeftRight ? 1 : 0;
        var (au, av, _) = Axes(Plane);
        double fu = a == au ? -1 : 1, fv = a == av ? -1 : 1;
        if (fu > 0 && fv > 0) return this with { From = -To, To = -From };
        var pts = new Vec2[Points.Count];
        for (int i = 0; i < pts.Length; i++) pts[i] = new Vec2(fu * Points[i].X, fv * Points[i].Y);
        return this with { Centre = new Vec2(fu * Centre.X, fv * Centre.Y), Points = pts };
    }
}

/// <summary>Mass and middle of a stack of joins and cuts, measured by sampling (overlaps count once, a cut takes out
/// only what was there before it).</summary>
public static class SolidMass
{
    public const int Samples = 60_000;

    public static (double Mass, Vec3 Middle) Measure(IReadOnlyList<Solid> solids)
    {
        Vec3 lo = default, hi = default;
        bool any = false;
        foreach (Solid s in solids)
        {
            if (s.Operation != BodyOperation.Join) continue;
            var (a, b) = s.Bounds();
            lo = any ? new Vec3(Math.Min(lo.X, a.X), Math.Min(lo.Y, a.Y), Math.Min(lo.Z, a.Z)) : a;
            hi = any ? new Vec3(Math.Max(hi.X, b.X), Math.Max(hi.Y, b.Y), Math.Max(hi.Z, b.Z)) : b;
            any = true;
        }
        if (!any) return (0, Vec3.Zero);
        // every body gets its own grid, so a thin plate next to a big box is still measured well; a sample counts for
        // the last body that holds it
        double mass = 0;
        Vec3 moment = Vec3.Zero;
        for (int k = 0; k < solids.Count; k++)
        {
            Solid s = solids[k];
            if (s.Operation != BodyOperation.Join) continue;
            var (a, b) = s.Bounds();
            Vec3 d = b - a;
            double cell = Math.Cbrt(Math.Max(1e-18, d.X * d.Y * d.Z) / Samples);
            int nx = Count(d.X, cell), ny = Count(d.Y, cell), nz = Count(d.Z, cell);
            double dm = d.X * d.Y * d.Z / ((double)nx * ny * nz) * PartCatalogue.Density(s.Material);
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                    for (int l = 0; l < nz; l++)
                    {
                        var p = new Vec3(a.X + (i + 0.5) * d.X / nx, a.Y + (j + 0.5) * d.Y / ny, a.Z + (l + 0.5) * d.Z / nz);
                        if (!s.Contains(p)) continue;
                        bool mine = true;
                        for (int q = k + 1; q < solids.Count && mine; q++) if (solids[q].Contains(p)) mine = false;
                        if (!mine) continue;
                        mass += dm;
                        moment += p * dm;
                    }
        }
        return mass > 0 ? (mass, moment * (1 / mass)) : (0, Vec3.Zero);
    }

    private static int Count(double length, double cell) => Math.Clamp((int)Math.Round(length / cell), 12, 160);
}
