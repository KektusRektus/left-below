using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;

namespace LeftBelow.Sim.Robots.Walkers;

/// <summary>
/// A big four-legged walker. It is the small one made larger by <see cref="Scale"/> in the way that keeps the motion
/// similar: lengths grow with s, masses and forces with s³, times and speeds with √s; gravity stays. So all of the small
/// one's gait, balance and getting up works for it without being tuned again.
/// </summary>
public sealed record HeavyParams : ChassisParams
{
    public static readonly HeavyParams Standard = Of(1.6);

    public override string Name { get; init; } = "Heavy";
    /// <summary>The walker it is an enlargement of (its body mass and fittings are taken from this record instead).</summary>
    public QuadrupedParams Small { get; init; } = new();
    public double Scale { get; init; } = 1.6;

    public static HeavyParams Of(double s, QuadrupedParams? small = null)
    {
        // (a hauler: its body is one stiff piece, only the small one has a joint in its back)
        QuadrupedParams q = (small ?? new QuadrupedParams() with
        {
            // (it has learned to run by itself)
            GallopSpeed = 2.6, Stride = 0.14, StrideDuty = 0.511, GallopApart = 0.291, Rock = 0.157, RockAt = 0.918, Sway = 0.0765,
            GallopPlacement = 0.0925, GallopLevel = new(71.5, 26.5, 0.03), GallopHeight = 22.7, GallopHold = 3.52,
        }) with { SpineMost = 0 };
        double k = s * s * s;
        return new HeavyParams
        {
            Small = q, Scale = s, BodyMass = q.BodyMass * k, BodySize = q.BodySize * s, Payload = 1.5 * k / 4.096,
            BlastShare = 0.3, PowerHold = 7, PowerMove = 26, PowerRecover = 40,
        };
    }

    private double Quick => Math.Sqrt(Scale);
    public override double RideHeight => Small.RideHeight * Scale;
    public override double Kneel => Small.Kneel * Scale;
    public override double TopSpeed => Small.TopSpeed * Quick;
    public override double RunSpeed => Small.RunSpeed * Quick;
    public override double CarefulSpeed => Small.CarefulSpeed * Quick;
    public override double TopTurn => Small.TopTurn / Quick;
    public override double CarefulTurn => Small.CarefulTurn / Quick;

    /// <summary>The small walker that moves like this one, with this one's load.</summary>
    internal QuadrupedParams Model()
    {
        var fittings = new List<BodyPart>();
        foreach (BodyPart p in Fittings) fittings.Add(Sized(p, 1 / Scale));
        return Small with { BodyMass = BodyMass / (Scale * Scale * Scale), Fittings = fittings };
    }

    private static BodyPart Sized(BodyPart p, double s) => p with { A = p.A * s, B = p.B * s, Radius = p.Radius * s, Size = p.Size * s };

    public override ILocomotion Create(ITerrain terrain, Vec2 spawn, double yaw) => new HeavyWalker(this, terrain, spawn, yaw);

    protected override IEnumerable<BodyPart> OwnParts(IReadOnlyList<Vec3> feet, SpineBend spine)
    {
        var small = new List<Vec3>();
        foreach (Vec3 f in feet) small.Add(f * (1 / Scale));
        foreach (BodyPart p in (Small with { Fittings = Array.Empty<BodyPart>() }).Parts(small)) yield return Sized(p, Scale);
    }

    public override IReadOnlyList<LegLine> LegLines(IReadOnlyList<Vec3> feet, SpineBend spine = default)
    {
        var small = new List<Vec3>();
        foreach (Vec3 f in feet) small.Add(f * (1 / Scale));
        var legs = new List<LegLine>();
        foreach (LegLine l in Small.LegLines(small)) legs.Add(new(l.Hip * Scale, l.Knee * Scale, l.Foot * Scale));
        return legs;
    }
}

/// <summary>Runs the small walker in the terrain seen at its size, on its own slower clock, and gives back its state at
/// full size. Between two of its steps the state is interpolated, so that the IMU feels no steps.</summary>
public sealed class HeavyWalker : ILocomotion
{
    private readonly HeavyParams _p;
    private readonly Quadruped _q;
    private readonly double _s, _r;
    private readonly FootState[] _feet = new FootState[4];
    private double _clock;
    private Vec3 _p0, _v0, _w0;
    private Quat _q0;

    public HeavyWalker(HeavyParams p, ITerrain terrain, Vec2 spawn, double yaw)
    {
        _p = p;
        _s = p.Scale;
        _r = Math.Sqrt(_s);
        var seen = new ScaledTerrain(terrain, _s);
        _q = new Quadruped(p.Model(), seen, new TerrainFootholds(seen), spawn * (1 / _s), yaw);
        Input.Gait = WalkerGait.Auto;
        Keep();
    }

    /// <summary>The small walker inside (its own units).</summary>
    public Quadruped Model => _q;
    public ChassisParams Chassis => _p;
    public WalkerInput Input { get; } = new();
    public Vec3 Position => (_p0 + (_q.Position - _p0) * Part) * _s;
    public Vec3 Velocity => (_v0 + (_q.Velocity - _v0) * Part) * _r;
    public Vec3 AngularVelocity => (_w0 + (_q.AngularVelocity - _w0) * Part) * (1 / _r);
    public Quat Attitude
    {
        get
        {
            Quat a = _q0, b = _q.Attitude;
            double u = Part, sign = a.W * b.W + a.X * b.X + a.Y * b.Y + a.Z * b.Z < 0 ? -1 : 1;
            return new Quat(a.W + (sign * b.W - a.W) * u, a.X + (sign * b.X - a.X) * u, a.Y + (sign * b.Y - a.Y) * u, a.Z + (sign * b.Z - a.Z) * u).Normalized();
        }
    }
    private double Part => Math.Clamp(_clock / Quadruped.Dt, 0, 1);

    public bool Fallen => _q.Fallen;
    public double Raised { get => _q.Raised * _s; set { double was = _q.Position.Z; _q.Raised = value / _s; _p0 += new Vec3(0, 0, _q.Position.Z - was); } }
    public bool Trapped => _q.Trapped;
    public bool Stalled => _q.Stalled;
    public int Recoveries => _q.Recoveries;
    public int Steps => _q.Steps;
    /// <summary>Four times the weight comes down with every step.</summary>
    public double StepLoudness => 1.5 * ((ILocomotion)_q).StepLoudness;
    public bool Resting => false;
    public double Strain => _q.Strain;
    public string Status => ((ILocomotion)_q).Status;
    public (Vec3 Velocity, double Sigma)? MeasureVelocity(Rng rng) => null;

    public IReadOnlyList<FootState> Feet
    {
        get
        {
            IReadOnlyList<FootState> f = ((ILocomotion)_q).Feet;
            for (int i = 0; i < 4; i++) _feet[i] = f[i] with { World = f[i].World * _s };
            return _feet;
        }
    }

    private void Keep() => (_p0, _v0, _w0, _q0) = (_q.Position, _q.Velocity, _q.AngularVelocity, _q.Attitude);

    public IReadOnlyList<(Vec3 At, double Length)> Hips
    {
        get
        {
            var h = new (Vec3, double)[4];
            for (int i = 0; i < 4; i++) h[i] = (_q.Hips[i].At * _s, _q.Hips[i].Length * _s);
            return h;
        }
    }

    public void Trail(LimpBody l)
    {
        _q.Trail(l, 1 / _s, 1 / _r);
        _clock = 0;
        Keep();
    }

    /// <summary>As <see cref="Quadruped.Topple"/>.</summary>
    internal void Topple(Vec2 at, Quat attitude)
    {
        _q.Topple(at * (1 / _s), attitude);
        _clock = 0;
        Keep();
    }

    public void Reset(Vec2 spawn, double yaw, double? below = null)
    {
        _q.Reset(spawn * (1 / _s), yaw, below / _s);
        _clock = 0;
        Keep();
    }

    public void Shove(Vec3 dv, Vec3 dw)
    {
        _q.Shove(dv * (1 / _r), dw * _r);
        Keep();
    }

    public void Step()
    {
        _clock += Quadruped.Dt / _r;
        if (_clock < Quadruped.Dt) return;
        _clock -= Quadruped.Dt;
        _q.Input.Velocity = Input.Velocity * (1 / _r);
        _q.Input.TurnRate = Input.TurnRate * _r;
        _q.Input.Gait = Input.Gait;
        _q.Input.SitUp = Input.SitUp;
        _q.Input.RearUp = Input.RearUp;
        _q.Input.Force = Input.Force;
        _q.Input.Bold = Input.Bold;
        _q.Input.Ahead = Input.Ahead is { } a ? new(a.Seen / _r, a.Lump / _r, a.End / _r, a.Hole) : null;
        _q.Input.Low = Input.Low;
        Keep();
        _q.Step();
    }
}
