using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;

namespace LeftBelow.Sim.Sensors;

/// <summary>Something the camera's recogniser may find: a box in the world, or everything painted or of a creature's stuff
/// within reach of a point.</summary>
public readonly record struct Target(Sighting What, Vec3 Centre, Vec3 Half, Mat3 Axes, double Reach)
{
    /// <summary>Which sort of thing for an arm it is.</summary>
    public byte Of { get; init; }
    public static Target Box(Sighting what, Vec3 centre, Vec3 half, Mat3 axes) => new(what, centre, half, axes, half.Length + 0.02);
    public static Target Round(Sighting what, Vec3 centre, double reach) => new(what, centre, Vec3.Zero, Mat3.Identity, reach);

    internal bool Has(Vec3 p, RayHit hit)
    {
        Vec3 d = p - Centre;
        if (d.Length > Reach) return false;
        if (What == Sighting.Unit) return hit.Paint > 0 && hit.Material is not (Materials.Unknown or Materials.Part);
        if (What == Sighting.Hostile) return hit.Material == Materials.Unknown;
        if (hit.Paint > 0 && hit.Material != Materials.Part) return false;
        Vec3 q = Axes.TransposeMultiply(d);
        const double skin = 0.004;
        return Math.Abs(q.X) < Half.X + skin && Math.Abs(q.Y) < Half.Y + skin && Math.Abs(q.Z) < Half.Z + skin;
    }
}

/// <summary>The pixels of one row that show a target.</summary>
internal struct Recognised
{
    public int Count, First, Last;
    public void Add(int x)
    {
        if (Count++ == 0) First = x;
        Last = x;
    }
}

/// <summary>Everything that burns or smokes at one moment, as soft balls the camera looks through, and the light it throws
/// on what is around.</summary>
public sealed class Fire
{
    /// <param name="Glow">Its own light (scene units, 1 = daylight).</param>
    /// <param name="Smoke">How much it hides, 0..1.</param>
    public readonly record struct Puff(Vec3 At, double Radius, Vec3 Glow, double Smoke);
    /// <param name="Power">Irradiance one metre away.</param>
    public readonly record struct Lamp(Vec3 At, Vec3 Power);

    /// <summary>Smoke that fills a place from the floor to the ceiling, thinner towards its edge.</summary>
    /// <param name="Thick">Optical depth of a metre in the middle.</param>
    public readonly record struct Cloud(Vec3 At, double Radius, double Thick);

    public List<Cloud> Clouds { get; } = new();
    public List<Puff> Puffs { get; } = new();

    /// <summary>What the clouds let through between two points, 1 = all.</summary>
    internal double Clear(Vec3 from, Vec3 to)
    {
        double depth = 0;
        foreach (Cloud c in Clouds) depth += Hazards.HazardField.Through(from, to, c.At, c.Radius, c.Thick);
        return depth < 1e-3 ? 1 : Math.Exp(-depth * (0.7 + 0.6 * Noise((from + to) * 1.7)));
    }
    public List<Lamp> Lamps { get; } = new();

    /// <summary>What is seen along a ray that ends after <paramref name="far"/> on something that looks like <paramref name="behind"/>.</summary>
    internal (double, double, double) Through(Vec3 o, Vec3 d, double far, Vec3 behind, double led)
    {
        Vec3 glow = Vec3.Zero;
        double clear = 1, haze = 0;
        if (Clouds.Count > 0)
        {
            // the camera's own light comes back from the smoke in front of it, and from the near side more
            const int steps = 6;
            double cast = Math.Min(far, 4);
            Vec3 at = o;
            for (int i = 1; i <= steps; i++)
            {
                double t = cast * i / steps;
                Vec3 next = o + d * t;
                double through = Clear(at, next), mid = t - cast / steps / 2;
                haze += clear * (1 - through) * led / (mid * mid + 0.25);
                clear *= through;
                at = next;
            }
            if (far > cast) clear *= Clear(at, o + d * far);
        }
        foreach (Puff p in Puffs)
        {
            Vec3 c = p.At - o;
            double t = Math.Max(0, Vec3.Dot(c, d));
            Vec3 near = o + d * t;
            double k = (near - p.At).Length / p.Radius;
            if (k > 1.6) continue;
            double seen = MathUtil.Clamp((far - t) / p.Radius + 0.6, 0, 1); // half behind a wall: half of it shows
            if (seen <= 0) continue;
            double f = Math.Exp(-2.2 * k * k) * seen * (0.45 + 1.1 * Noise(near * (3.5 / p.Radius)));
            glow += p.Glow * f;
            double hides = Math.Min(0.97, 1.5 * p.Smoke * f);
            haze += clear * hides * led / (t * t + 0.05);
            clear *= 1 - hides;
        }
        Vec3 s = behind * clear + glow + new Vec3(0.07, 0.068, 0.065) * haze;
        return (s.X, s.Y, s.Z);
    }

    /// <summary>Light from the fires on a surface; what stands between throws a shadow.</summary>
    internal Vec3 On(Vec3 p, Vec3 normal, Func<Vec3, Vec3, double, RayHit?> cast)
    {
        Vec3 sum = Vec3.Zero;
        foreach (Lamp l in Lamps)
        {
            Vec3 d = l.At - p;
            double far = d.Length;
            if (far < 1e-3) continue;
            Vec3 way = d * (1 / far);
            double cos = Vec3.Dot(normal, way);
            if (cos <= 0 || far > 12) continue;
            if (far > 0.1 && cast(p + normal * 0.004, way, far - 0.06) is not null) continue;
            sum += l.Power * (cos / (far * far + 0.05));
        }
        return sum;
    }

    /// <summary>Smooth noise 0..1 with one bump a unit.</summary>
    private static double Noise(Vec3 p)
    {
        double x = Math.Floor(p.X), y = Math.Floor(p.Y), z = Math.Floor(p.Z), u = p.X - x, v = p.Y - y, w = p.Z - z;
        u = u * u * (3 - 2 * u); v = v * v * (3 - 2 * v); w = w * w * (3 - 2 * w);
        double At(double i, double j, double k)
        {
            double h = Math.Sin((x + i) * 12.9898 + (y + j) * 78.233 + (z + k) * 37.719) * 43758.5453;
            return h - Math.Floor(h);
        }
        double Line(double j, double k) => At(0, j, k) * (1 - u) + At(1, j, k) * u;
        return (Line(0, 0) * (1 - v) + Line(1, 0) * v) * (1 - w) + (Line(0, 1) * (1 - v) + Line(1, 1) * v) * w;
    }
}
