using System;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Robots.Locomotion;

/// <summary>
/// Splits a wanted force and torque on the body over its ground contacts, each of which can only push, within its
/// friction cone and strength: weighted least squares by projected gradient, warm-started from the last tick (the
/// contacts hardly change in a millisecond, so a few iterations per tick are enough).
/// </summary>
public sealed class ForceShare
{
    public readonly Vec3[] At, Normal, Force;
    public readonly double[] Max;
    private double _mu;
    public double Friction { get => _mu; set => _mu = value; }
    public int Count;

    public ForceShare(int capacity, double friction)
    {
        At = new Vec3[capacity];
        Normal = new Vec3[capacity];
        Force = new Vec3[capacity];
        Max = new double[capacity];
        _mu = friction;
    }

    /// <param name="com">Point the torque is about.</param>
    /// <param name="f">Wanted force [N]; <paramref name="t"/> wanted torque [N·m].</param>
    /// <param name="flat">Weight of the horizontal force against the vertical one (small: balance first).</param>
    /// <param name="arm">Length that makes torque comparable to force [m].</param>
    public void Solve(Vec3 com, Vec3 f, Vec3 t, double flat, double arm, int iterations = 40)
    {
        if (Count == 0) return;
        double wt = 1 / (arm * arm);
        // bound on the curvature: the trace of A Aᵀ, weighted
        double lip = 0;
        for (int i = 0; i < Count; i++)
        {
            Vec3 a = At[i] - com;
            lip += 1 + 2 * wt * Vec3.Dot(a, a);
        }
        double step = 1 / (0.6 * lip);
        const double eps = 1e-3;
        for (int it = 0; it < iterations; it++)
        {
            Vec3 ef = -f, et = -t;
            for (int i = 0; i < Count; i++)
            {
                ef += Force[i];
                et += Vec3.Cross(At[i] - com, Force[i]);
            }
            ef = new Vec3(ef.X * flat, ef.Y * flat, ef.Z);
            et *= wt;
            for (int i = 0; i < Count; i++)
            {
                // gradient: Aᵀ W (A f - w)
                Vec3 g = ef + Vec3.Cross(et, At[i] - com) + Force[i] * eps;
                Force[i] = Project(Force[i] - g * step, Normal[i], Max[i]);
            }
        }
    }

    private Vec3 Project(Vec3 f, Vec3 n, double max)
    {
        double fn = Vec3.Dot(f, n);
        Vec3 ft = f - n * fn;
        double l = ft.Length;
        if (l > _mu * fn)
        {
            if (fn <= -_mu * l) return Vec3.Zero;
            // onto the cone
            fn = (fn + _mu * l) / (1 + _mu * _mu);
            ft = l > 1e-12 ? ft * (_mu * fn / l) : Vec3.Zero;
        }
        if (fn > max) { ft *= max / fn; fn = max; }
        return n * fn + ft;
    }
}
