using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Robots.Locomotion;

/// <summary>
/// A unit without a will of its own: hooked on a strap by another one's arm, or a wreck left lying. A box that slides,
/// tumbles and trails its legs. It cheats on purpose: only the floor holds it. Furniture, bars and other units let it
/// through and holes in the floor count as covered, so whatever it is stuck in, it comes out.
/// </summary>
public sealed class LimpBody
{
    private const double Dt = 1e-3, G = 9.81;
    /// <summary>It never goes faster than this [m/s] (pulled out of a tight spot it would shoot out).</summary>
    private const double TopSpeed = 1.3;
    private const double Stiff = 800, Damp = 30, Friction = 0.35;

    private struct Foot { public Vec3 At, Velocity, Hip; public double Length; }

    private readonly Vec3 _half, _inertia;
    private readonly Foot[] _feet;
    private readonly Vec3[] _feetNow;
    private readonly Func<double, double, double> _floor;
    private double _still;

    /// <param name="size">Its body [m].</param>
    /// <param name="floor">Height of the floor at a place [m].</param>
    /// <param name="hips">Where its legs begin in its own frame, how long they are, and where the feet are now.</param>
    public LimpBody(Vec3 size, Vec3 position, Quat attitude, Func<double, double, double> floor, IReadOnlyList<(Vec3 Hip, double Length, Vec3 Foot)> hips)
    {
        _half = size * 0.5;
        (Position, Attitude, _floor) = (position, attitude, floor);
        _inertia = new Vec3(size.Y * size.Y + size.Z * size.Z, size.X * size.X + size.Z * size.Z, size.X * size.X + size.Y * size.Y) * (1.0 / 12);
        _feet = new Foot[hips.Count];
        _feetNow = new Vec3[hips.Count];
        for (int i = 0; i < _feet.Length; i++) _feet[i] = new Foot { Hip = hips[i].Hip, Length = hips[i].Length, At = hips[i].Foot };
    }

    public Vec3 Position { get; private set; }
    public Vec3 Velocity { get; private set; }
    public Quat Attitude { get; private set; }
    /// <summary>Body frame [rad/s].</summary>
    public Vec3 AngularVelocity { get; private set; }
    /// <summary>In the world [m].</summary>
    public IReadOnlyList<Vec3> Feet => _feetNow;
    /// <summary>The unit that has it on its strap (null: it just lies there).</summary>
    public Walkers.WalkerRobot? By { get; internal set; }
    /// <summary>Where the strap is hooked on it, in its own frame.</summary>
    public Vec3 Hook { get; private set; }
    public Vec3 HookAt => Position + Mat3.FromQuat(Attitude) * Hook;
    /// <summary>Half of its length [m].</summary>
    public double Half => _half.X;
    /// <summary>How far it was dragged [m].</summary>
    public double Dragged { get; internal set; }

    /// <summary>It went limp of its own accord, to be towed: after <see cref="FoldAfter"/> its legs are drawn in.</summary>
    public bool Folds { get; private set; }
    /// <summary>The legs are in.</summary>
    public bool Folded => Folds && _folding >= FoldAfter + FoldTime;
    public const double FoldAfter = 2, FoldTime = 0.5;
    private double _folding;

    internal void Fold() => (Folds, _folding) = (true, 0);

    /// <summary>Deep sleep: of a folded unit only the network is on. It passes the others' data on and can be woken, but sees nothing.</summary>
    public bool Asleep { get; internal set; }
    /// <summary>On standby: folded by itself, its drive off, and its small sensors still at work.</summary>
    public bool Watches => Folds && !Asleep && By is null;

    /// <summary>Where a drawn-in foot is, in the body frame: close to its hip, a little out and in towards the middle.</summary>
    private static Vec3 Drawn(in Foot f) => f.Hip + new Vec3(-0.2 * Math.Sign(f.Hip.X), 0.2 * Math.Sign(f.Hip.Y), -0.12) * f.Length;

    /// <summary>The strap goes on the end of it that is nearer.</summary>
    internal void HookFrom(Vec3 from)
    {
        double ahead = Mat3.FromQuat(Attitude).TransposeMultiply(from - Position).X;
        Hook = new Vec3(ahead < 0 ? -_half.X : _half.X, 0, 0);
        _still = 0;
    }

    internal void Place(Vec3 position, Quat attitude)
    {
        for (int i = 0; i < _feet.Length; i++) _feet[i].At += position - Position;
        (Position, Attitude, Velocity, AngularVelocity, _still) = (position, attitude, Vec3.Zero, Vec3.Zero, 0);
    }

    internal void Shove(Vec3 dv, Vec3 dw)
    {
        Velocity += dv;
        AngularVelocity += Mat3.FromQuat(Attitude).TransposeMultiply(dw);
        _still = 0;
    }

    /// <summary>One millisecond.</summary>
    /// <param name="pull">What draws on the hook, per kilogram [m/s²].</param>
    /// <param name="push">What draws on its middle.</param>
    internal void Step(Vec3 pull, Vec3 push)
    {
        if (Folds) _folding += Dt;
        if (_still > 1 && By is null && (!Folds || Folded)) return; // it lies
        Mat3 r = Mat3.FromQuat(Attitude);
        Vec3 w = r * AngularVelocity, force = new Vec3(0, 0, -G) + pull + push, torque = Vec3.Cross(r * Hook, pull);
        for (int x = -1; x <= 1; x += 2)
            for (int y = -1; y <= 1; y += 2)
                for (int z = -1; z <= 1; z += 2)
                {
                    Vec3 arm = r * new Vec3(x * _half.X, y * _half.Y, z * _half.Z), p = Position + arm;
                    double depth = _floor(p.X, p.Y) - p.Z;
                    if (depth <= 0) continue;
                    Vec3 v = Velocity + Vec3.Cross(w, arm);
                    double up = Math.Max(0, Stiff * Math.Min(depth, 0.02) - Damp * v.Z), slide = MathUtil.Hypot(v.X, v.Y);
                    double hold = slide > 1e-9 ? Math.Min(Friction * up, Damp * slide) / slide : 0;
                    var f = new Vec3(-v.X * hold, -v.Y * hold, up);
                    force += f;
                    torque += Vec3.Cross(arm, f);
                }
        Velocity += force * Dt;
        if (Velocity.Length > TopSpeed) Velocity *= TopSpeed / Velocity.Length;
        Position += Velocity * Dt;
        Vec3 t = r.TransposeMultiply(torque);
        Vec3 spin = (AngularVelocity + new Vec3(t.X / _inertia.X, t.Y / _inertia.Y, t.Z / _inertia.Z) * Dt) * (1 - 3 * Dt);
        AngularVelocity = spin.Length > 12 ? spin * (12 / spin.Length) : spin;
        Attitude = Attitude.Integrate(AngularVelocity, Dt);
        _still = Velocity.Length < 0.02 && AngularVelocity.Length < 0.1 ? _still + Dt : 0;

        r = Mat3.FromQuat(Attitude);
        for (int i = 0; i < _feet.Length; i++)
        {
            ref Foot foot = ref _feet[i];
            Vec3 was = foot.At, v = (foot.Velocity + new Vec3(0, 0, -G * Dt)) * (1 - 2 * Dt), at = was + v * Dt;
            double floor = _floor(at.X, at.Y);
            if (at.Z < floor) at = new Vec3(at.X - 0.02 * v.X * Dt, at.Y - 0.02 * v.Y * Dt, floor);
            Vec3 hip = Position + r * foot.Hip, d = at - hip;
            if (d.Length > foot.Length) at = hip + d * (foot.Length / d.Length);
            if (Folds && _folding > FoldAfter)
            {
                Vec3 to = Position + r * Drawn(foot);
                at = was + (to - was) * Math.Min(1, Dt / Math.Max(Dt, FoldAfter + FoldTime - _folding));
            }
            foot.At = _feetNow[i] = at;
            foot.Velocity = (at - was) * (1 / Dt);
            if (foot.Velocity.Length > 3) foot.Velocity *= 3 / foot.Velocity.Length;
        }
    }
}
