using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;

namespace LeftBelow.Sim.Looks;

/// <summary>One simple shape of a machine on joints.</summary>
/// <param name="Joint">What it is fixed to; 0 is the body.</param>
public readonly record struct ModelPart(int Joint, BodyPart Shape, int Paint)
{
    /// <summary>It glows while the machine says so.</summary>
    public bool Lamp { get; init; }
    /// <summary>The leg (or rotor) it belongs to, counted from 1, where the game colours it by what that one is doing.</summary>
    public int Of { get; init; }
}

/// <summary>Rays against shapes on joints. A joint whose shapes the ray cannot reach costs one test.</summary>
public sealed class JointedShapes
{
    private readonly IReadOnlyList<ModelPart> _parts;
    private readonly List<(int Joint, int From, int To, Vec3 Middle, double Radius)> _groups = new();

    /// <param name="parts">Those of one joint are best kept together.</param>
    public JointedShapes(IReadOnlyList<ModelPart> parts)
    {
        _parts = parts;
        for (int i = 0; i < parts.Count;)
        {
            int j = i;
            var low = new Vec3(1e9, 1e9, 1e9);
            Vec3 high = low * -1;
            for (; j < parts.Count && parts[j].Joint == parts[i].Joint; j++)
            {
                BodyPart s = parts[j].Shape;
                Vec3 h = s.Shape == PartShape.Box ? s.Size * 0.5 : new Vec3(s.Radius, s.Radius, s.Radius);
                foreach (Vec3 p in new[] { s.A, s.B })
                {
                    low = new Vec3(Math.Min(low.X, p.X - h.X), Math.Min(low.Y, p.Y - h.Y), Math.Min(low.Z, p.Z - h.Z));
                    high = new Vec3(Math.Max(high.X, p.X + h.X), Math.Max(high.Y, p.Y + h.Y), Math.Max(high.Z, p.Z + h.Z));
                }
            }
            _groups.Add((parts[i].Joint, i, j, (low + high) * 0.5, 0.5 * (high - low).Length + 1e-6));
            i = j;
        }
    }

    /// <summary>The first shape a ray meets before <paramref name="best"/>, with the joints at <paramref name="at"/> and
    /// turned by <paramref name="turn"/>; 0: none.</summary>
    /// <returns>Its paint.</returns>
    public int Hit(Vec3[] at, Mat3[] turn, Vec3 origin, Vec3 dir, ref double best, out Vec3 normal)
    {
        int paint = 0;
        normal = default;
        foreach (var (joint, from, to, middle, radius) in _groups)
        {
            Mat3 r = turn[joint];
            Vec3 c = at[joint] + r * middle - origin;
            double along = Vec3.Dot(c, dir);
            if (along < -radius || along > best + radius || Vec3.Dot(c, c) - along * along > radius * radius) continue;
            Vec3 o = r.TransposeMultiply(origin - at[joint]), d = r.TransposeMultiply(dir);
            for (int i = from; i < to; i++)
            {
                BodyPart s = _parts[i].Shape;
                if (s.Shape == PartShape.Box ? !Geometry.RayBox(o, d, s.A, s.Size * 0.5, best, out double t, out Vec3 n) : !Geometry.RayRod(o, d, s.A, s.B, s.Radius, best, out t, out n)) continue;
                (best, normal, paint) = (t, r * n, _parts[i].Paint);
            }
        }
        return paint;
    }
}
