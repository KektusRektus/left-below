using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Robots.Locomotion;

/// <summary>
/// A rigid body with six degrees of freedom, a shell that bumps into things, and getting back up after a fall; the
/// kinds of undercarriage add their forces to it. Semi-implicit Euler at 1 kHz.
/// </summary>
public abstract class ChassisBody : ILocomotion
{
    public const double Dt = 1e-3;
    protected const double G = 9.81;

    protected readonly ITerrain Terrain;
    private readonly Vec3 _inertia;
    private readonly Vec3[] _shell;
    private Vec3 _force, _torque;
    private double _fallT, _downT;

    protected ChassisBody(ChassisParams p, ITerrain terrain)
    {
        Chassis = p;
        Terrain = terrain;
        _inertia = p.Inertia;
        var pts = new List<Vec3>();
        Vec3 h = p.BodySize * 0.5;
        for (int x = -1; x <= 1; x++)
            for (int y = -1; y <= 1; y++)
                for (int z = -1; z <= 1; z++)
                    if (x != 0 || y != 0 || z != 0) pts.Add(new Vec3(x * h.X, y * h.Y, z * h.Z) - p.CentreOfMass);
        pts.AddRange(p.FittingPoints());
        _shell = pts.ToArray();
    }

    public ChassisParams Chassis { get; }
    public WalkerInput Input { get; } = new();
    /// <summary>Centre of mass.</summary>
    public Vec3 Position { get; protected set; }
    public Vec3 Velocity { get; protected set; }
    public Quat Attitude { get; protected set; } = Quat.Identity;
    public Vec3 AngularVelocity { get; protected set; }
    public bool Fallen { get; protected set; }
    public bool Trapped { get; private set; }
    public bool Stalled { get; protected set; }
    public int Recoveries { get; private set; }
    public int Steps { get; protected set; }
    public double Time { get; private set; }
    /// <summary>The shell touches something.</summary>
    protected bool ShellContact { get; private set; }
    /// <summary>Most torque it can right itself with [N·m].</summary>
    protected abstract double RightingTorque { get; }

    public virtual IReadOnlyList<FootState> Feet => Array.Empty<FootState>();
    public virtual (Vec3 Velocity, double Sigma)? MeasureVelocity(Rng rng) => null;
    public virtual bool HeldBack => false;
    public virtual double StepLoudness => 1;
    public virtual bool Resting => false;
    public virtual double Strain => 1;
    public abstract string Status { get; }

    /// <summary>Carried: it is where the carrier has it.</summary>
    internal void Place(Vec3 position, Quat attitude)
    {
        (Position, Attitude) = (position, attitude);
        Velocity = AngularVelocity = Vec3.Zero;
    }

    public virtual IReadOnlyList<(Vec3 At, double Length)> Hips => Array.Empty<(Vec3, double)>();

    public virtual void Trail(LimpBody l)
    {
        (Position, Attitude, Velocity, AngularVelocity) = (l.Position, l.Attitude, l.Velocity, l.AngularVelocity);
        (Fallen, Trapped, Stalled) = (true, false, false);
    }

    public void Reset(Vec2 spawn, double yaw, double? below = null)
    {
        double z0 = Terrain.TopAt(spawn.X, spawn.Y, below);
        Attitude = Quat.FromAxisAngle(Vec3.UnitZ, yaw);
        Position = new Vec3(spawn.X, spawn.Y, z0 + Chassis.RideHeight) + Mat3.FromQuat(Attitude) * Chassis.CentreOfMass;
        Velocity = AngularVelocity = Vec3.Zero;
        Fallen = Trapped = Stalled = false;
        _fallT = _downT = 0;
        OnReset();
    }

    public void Shove(Vec3 dv, Vec3 dw)
    {
        Velocity += dv;
        AngularVelocity += Mat3.FromQuat(Attitude).TransposeMultiply(dw);
    }

    protected abstract void OnReset();
    /// <summary>The undercarriage's forces (<see cref="Push"/>, <see cref="Twist"/>) for this step.</summary>
    protected abstract void Drive(Mat3 r, Vec3 wWorld);
    /// <summary>Upright, but its legs no longer hold it up.</summary>
    protected virtual bool Collapsed => false;
    /// <summary>It has just rolled back upright.</summary>
    protected virtual void OnUpright() { }

    protected void Push(Vec3 at, Vec3 f)
    {
        _force += f;
        _torque += Vec3.Cross(at - Position, f);
    }

    protected void Lift(Vec3 f) => _force += f;
    protected void Twist(Vec3 tWorld) => _torque += tWorld;
    protected Vec3 PointVelocity(Vec3 at, Vec3 wWorld) => Velocity + Vec3.Cross(wWorld, at - Position);

    /// <summary>It moves its body itself this step (it holds on to something), and no force counts.</summary>
    protected virtual bool Moves() => false;

    public void Step()
    {
        if (Moves()) { Time += Dt; return; }
        Mat3 r = Mat3.FromQuat(Attitude);
        Vec3 wW = r * AngularVelocity;
        _force = new Vec3(0, 0, -G * Chassis.BodyMass);
        _torque = Vec3.Zero;
        Shell(r, wW);
        if (!Trapped)
        {
            if (Fallen) GetUp(r, wW);
            Drive(r, wW);
        }
        Velocity += _force * (Dt / Chassis.BodyMass);
        Position += Velocity * Dt;
        Vec3 tb = r.TransposeMultiply(_torque), w = AngularVelocity, i = _inertia;
        Vec3 gy = Vec3.Cross(w, new Vec3(i.X * w.X, i.Y * w.Y, i.Z * w.Z));
        AngularVelocity = new Vec3(w.X + (tb.X - gy.X) / i.X * Dt, w.Y + (tb.Y - gy.Y) / i.Y * Dt, w.Z + (tb.Z - gy.Z) / i.Z * Dt) * (1 - 0.3 * Dt);
        Attitude = Attitude.Integrate(AngularVelocity, Dt);
        Time += Dt;

        double up = r.M22;
        _fallT = (up < 0.55 || Collapsed) && ShellContact ? _fallT + Dt : 0;
        if (!Fallen && _fallT > 0.3) { Fallen = true; _downT = 0; }
        if (!Trapped && Position.Z < 0 && Terrain.Height(Position.X, Position.Y) < -Hopper.TrapDepth) Trapped = true;
    }

    /// <summary>Lies a moment, then levers itself upright against the ground with a limited torque.</summary>
    private void GetUp(Mat3 r, Vec3 wW)
    {
        _downT += Dt;
        Vec3 up = new(r.M02, r.M12, r.M22);
        if (up.Z > 0.93 && AngularVelocity.Length < 0.8)
        {
            Fallen = false;
            _fallT = 0;
            Recoveries++;
            OnUpright();
            return;
        }
        if (_downT < 1.0 || !ShellContact) return;
        Vec3 axis = Vec3.Cross(up, Vec3.UnitZ);
        // flat on its back there is no shortest way: over the long side
        if (axis.Length < 0.05) axis = up.Z < 0 ? new Vec3(r.M00, r.M10, r.M20) : Vec3.Zero;
        double angle = Math.Acos(MathUtil.Clamp(up.Z, -1, 1));
        if (axis.Length > 1e-6) axis = axis.Normalized();
        // stronger the longer it tries (it hangs on something)
        double max = RightingTorque * Math.Min(3, 1 + 0.4 * (_downT - 1));
        Vec3 t = axis * (max * Math.Min(1, angle * 2)) - wW * (0.12 * max);
        if (t.Length > max) t *= max / t.Length;
        _torque += t;
    }

    private void Shell(Mat3 r, Vec3 wW)
    {
        ShellContact = false;
        double k = 1500 * Chassis.BodyMass, c = 14 * Chassis.BodyMass;
        foreach (Vec3 b in _shell)
        {
            Vec3 p = Position + r * b;
            if (Terrain.Contact(p) is not { } hit) continue;
            ShellContact = true;
            Vec3 v = PointVelocity(p, wW), n = hit.Normal;
            double vn = Vec3.Dot(v, n), fn = Math.Max(0, k * Math.Min(hit.Depth, 0.02) - c * vn);
            Vec3 vt = v - n * vn;
            double vl = vt.Length;
            Vec3 f = n * fn;
            if (vl > 1e-9) f += vt * (-Math.Min(0.4 * fn, c * vl) / vl);
            Push(p, f);
        }
    }

    /// <summary>Floor under (<paramref name="x"/>, <paramref name="y"/>) as seen from height <paramref name="z"/> (so a
    /// table's top does not count while the body is lower than it); null: something solid is there at that height.</summary>
    protected double? GroundBelow(double x, double y, double z)
    {
        var p = new Vec3(x, y, z);
        if (Terrain.SolidAt(p)) return null;
        return Terrain.RayFirm(p, -Vec3.UnitZ, 6) is { } hit ? z - hit.T : Terrain.Height(x, y);
    }

    /// <summary>Turns <paramref name="v"/> toward <paramref name="want"/> by at most <paramref name="step"/>.</summary>
    protected static Vec2 Slew(Vec2 v, Vec2 want, double step)
    {
        Vec2 d = want - v;
        double l = d.Length;
        return l <= step ? want : v + d * (step / l);
    }

    protected static double WrapAngle(double a) => Math.IEEERemainder(a, 2 * Math.PI);
}
