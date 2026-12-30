using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Robots.Locomotion;

/// <summary>A wheel (or a track's road wheel) in the body frame.</summary>
public readonly record struct Wheel(Vec3 Position, double Radius, double Width);

/// <summary>
/// A skid-steered rover: wheels on both sides, each side driven at its own speed. A tracked one is the same with a row
/// of road wheels per side under the belt, a raised idler at each end and more grip. Data only.
/// </summary>
public sealed record RoverParams : ChassisParams
{
    public override string Name { get; init; } = "Rover";
    public IReadOnlyList<Wheel> Wheels { get; init; } = Pairs(0.055, 0.03, (0.10, -0.015), (-0.10, -0.015));
    /// <summary>A belt runs around each side's wheels (drawing, noise).</summary>
    public bool Tracked { get; init; }
    /// <summary>Tyre or belt friction.</summary>
    public double Friction { get; init; } = 0.8;
    /// <summary>Most the motors of one side can push with [N].</summary>
    public double SideForce { get; init; } = 14;
    /// <summary>Suspension and tyre, whole unit [N/m, N·s/m].</summary>
    public double Stiff { get; init; } = 9000;
    public double Damp { get; init; } = 130;
    public double Acceleration { get; init; } = 1.5;
    public double Speed { get; init; } = 0.9;
    public double Turn { get; init; } = 2.2;

    public override double RideHeight
    {
        get
        {
            double low = 0;
            foreach (Wheel w in Wheels) low = Math.Max(low, w.Radius - w.Position.Z);
            return low;
        }
    }
    public override double TopSpeed => Speed;
    public override double CarefulSpeed => 0.3 * Speed;
    public override double TopTurn => Turn;
    public override double CarefulTurn => 0.35 * Turn;
    public override bool Strafes => false;
    public override double PowerHold { get; init; } = 0.3;
    public override double PowerMove { get; init; } = 6.0;

    public double HalfTrack
    {
        get
        {
            double y = 0;
            foreach (Wheel w in Wheels) y = Math.Max(y, w.Position.Y);
            return y;
        }
    }

    /// <summary>Wheels at (x, z) on both sides.</summary>
    public static Wheel[] Pairs(double radius, double width, params (double X, double Z)[] at) => Pairs(radius, width, 0.10, at);

    public static Wheel[] Pairs(double radius, double width, double halfTrack, params (double X, double Z)[] at)
    {
        var w = new Wheel[at.Length * 2];
        for (int i = 0; i < at.Length; i++)
        {
            w[2 * i] = new Wheel(new Vec3(at[i].X, halfTrack, at[i].Z), radius, width);
            w[2 * i + 1] = new Wheel(new Vec3(at[i].X, -halfTrack, at[i].Z), radius, width);
        }
        return w;
    }

    /// <summary>Four driven wheels: quick and frugal, stopped by a brick.</summary>
    public static readonly RoverParams Wheeled = new()
    {
        Name = "Rover", BodyMass = 1.8, Payload = 0.55, BodySize = new Vec3(0.26, 0.15, 0.07), Wheels = Pairs(0.06, 0.035, 0.105, (0.10, -0.01), (-0.10, -0.01)),
    };

    /// <summary>Tracks: slow, loud and thirsty, climbs rubble and spans gaps.</summary>
    public static readonly RoverParams TrackedUnit = new()
    {
        Name = "Tracks", Tracked = true, BodyMass = 2.6, Payload = 1.35, BodySize = new Vec3(0.28, 0.13, 0.07),
        Wheels = Pairs(0.035, 0.05, 0.10, (0.17, 0.025), (0.115, -0.03), (0.06, -0.03), (0.0, -0.03), (-0.06, -0.03), (-0.115, -0.03), (-0.17, 0.025)),
        Friction = 1.1, SideForce = 24, Speed = 0.5, Turn = 1.4, Stiff = 14000, Damp = 220, PowerHold = 0.4, PowerMove = 11,
    };

    public override ILocomotion Create(ITerrain terrain, Vec2 spawn, double yaw) => new Rover(this, terrain, spawn, yaw);

    protected override IEnumerable<BodyPart> OwnParts(IReadOnlyList<Vec3> feet, SpineBend spine)
    {
        yield return BodyPart.Box(-CentreOfMass, BodySize);
        foreach (Wheel w in Wheels)
        {
            var half = new Vec3(0, w.Width / 2, 0);
            Vec3 c = w.Position - CentreOfMass;
            yield return BodyPart.Rod(c - half, c + half, w.Radius);
        }
        if (!Tracked) yield break;
        // the belt: top run and the bottom run between the outermost wheels
        for (int s = -1; s <= 1; s += 2)
        {
            double x0 = 0, x1 = 0, top = -1, bottom = 1, wd = 0;
            foreach (Wheel w in Wheels)
            {
                x0 = Math.Min(x0, w.Position.X);
                x1 = Math.Max(x1, w.Position.X);
                top = Math.Max(top, w.Position.Z + w.Radius);
                bottom = Math.Min(bottom, w.Position.Z - w.Radius);
                wd = w.Width;
            }
            yield return BodyPart.Box(new Vec3((x0 + x1) / 2, s * HalfTrack, top - 0.004) - CentreOfMass, new Vec3(x1 - x0, wd, 0.008));
            yield return BodyPart.Box(new Vec3((x0 + x1) / 2, s * HalfTrack, bottom + 0.004) - CentreOfMass, new Vec3(0.72 * (x1 - x0), wd, 0.008));
        }
    }
}

/// <summary>
/// The rover's body. Each wheel touches the ground, and a wall or step in front of it, at its deepest rim point; the
/// tyre there is a spring-damper with a bristle for grip, and the drive moves the tyre's surface along, so a wheel
/// pushed against a step climbs it as far as grip and motor force allow. Odometry comes from the wheel encoders: a
/// spinning wheel lies.
/// </summary>
public sealed class Rover : ChassisBody
{
    private readonly RoverParams _p;
    private readonly Vec3[,] _bristle;
    private double _speed, _turn, _turnFix, _left, _right, _rolled;
    /// <summary>How far the wheels of each side have rolled [m] (drawing).</summary>
    public (double Left, double Right) Travelled { get; private set; }
    // drive force of each side in the last step, cut when it is over what the motors have
    private double _pushLeft, _pushRight;

    // what the motors push with along the body, and what is felt of it as acceleration [m/s²], smoothed
    private double _effort, _felt, _stuckFor;
    private Vec3 _was;
    private const double HeldTime = 0.05, HeldFrom = 1.5;

    public Rover(RoverParams p, ITerrain terrain, Vec2 spawn, double yaw) : base(p, terrain)
    {
        _p = p;
        _bristle = new Vec3[p.Wheels.Count, 2];
        Reset(spawn, yaw);
    }

    /// <summary>Tyre surface speed per side [m/s] (left, right), what the encoders see.</summary>
    public (double Left, double Right) WheelSpeed => (_left, _right);
    /// <summary>A side is pushing with all it has and not getting anywhere.</summary>
    public bool Straining { get; private set; }
    public override bool HeldBack => Math.Abs(_effort) > HeldFrom && Math.Sign(_effort) * (_effort - _felt) > HeldFrom;
    /// <summary>A flap on the back levers it over its own wheels.</summary>
    protected override double RightingTorque => 1.4 * _p.BodyMass * G * (_p.HalfTrack + 0.02);
    public override double StepLoudness => _p.Tracked ? 1.0 : 0.4;
    public override bool Resting => _speed == 0 && _turn == 0;
    public override string Status => Straining ? "wheels straining" : Resting ? "parked" : $"rolling {Math.Abs(_speed) * 100:F0} cm/s";

    protected override void OnReset()
    {
        _speed = _turn = _turnFix = _left = _right = _pushLeft = _pushRight = _effort = _felt = _stuckFor = 0;
        _was = Vec3.Zero;
        Array.Clear(_bristle);
    }

    public override (Vec3 Velocity, double Sigma)? MeasureVelocity(Rng rng)
    {
        double v = (_left + _right) / 2;
        return (new Vec3(v * (1 + 0.01 * rng.NextGaussian()) + 0.002 * rng.NextGaussian(), 0, 0), 0.02 + 0.08 * Math.Abs(v) + 0.03 * Math.Abs(_turn));
    }

    protected override void Drive(Mat3 r, Vec3 wW)
    {
        double wantV = Fallen ? 0 : MathUtil.Clamp(Input.Velocity.X, -_p.TopSpeed, _p.TopSpeed);
        double wantW = Fallen ? 0 : MathUtil.Clamp(Input.TurnRate, -_p.TopTurn, _p.TopTurn);
        // nose (or tail) too high against something steep: ease off before it goes over backwards
        double nose = Math.Asin(MathUtil.Clamp(r.M20, -1, 1)) * Math.Sign(wantV);
        if (nose > 0.55) wantV *= MathUtil.Clamp(1 - (nose - 0.55) / 0.15, -0.3, 1);
        double dv = _p.Acceleration * Dt * (nose > 0.55 ? 4 : 1);
        _speed += MathUtil.Clamp(wantV - _speed, -dv, dv);
        _turn += MathUtil.Clamp(wantW - _turn, -6 * Dt, 6 * Dt);
        // sliding sideways costs turn: the firmware adds wheel speed until the gyro reads the turn asked for
        _turnFix = _turn == 0 ? 0 : MathUtil.Clamp(_turnFix + 4 * (_turn - AngularVelocity.Z) * Dt, -1.5 * _p.Turn, 1.5 * _p.Turn);
        double half = _p.HalfTrack;
        double left = _speed - (_turn + _turnFix) * half, right = _speed + (_turn + _turnFix) * half;

        Vec3 axle = r * Vec3.UnitY;
        int n = _p.Wheels.Count;
        double k = _p.Stiff / n, c = _p.Damp / n, sumL = 0, sumR = 0;
        // the wheels of a side share their motors: one alone may get it all
        double capL = _p.SideForce * Math.Min(1, _p.SideForce / Math.Max(1e-9, _pushLeft)), capR = _p.SideForce * Math.Min(1, _p.SideForce / Math.Max(1e-9, _pushRight));
        double gl = 0, gr = 0, drive = 0;
        int nl = 0, nr = 0;
        bool strain = false;
        for (int i = 0; i < n; i++)
        {
            Wheel w = _p.Wheels[i];
            bool isLeft = w.Position.Y > 0;
            double s = isLeft ? left : right, share = isLeft ? capL : capR;
            Vec3 hub = Position + r * (w.Position - _p.CentreOfMass);
            Contact? ground = null, wall = null;
            Vec3 gp = default, wp = default;
            // rim points around the lower half and up the front and back
            for (int a = -5; a <= 5; a++)
            {
                double th = a * 20 * MathUtil.Deg;
                Vec3 p = hub + r * new Vec3(w.Radius * Math.Sin(th), 0, -w.Radius * Math.Cos(th));
                if (Terrain.Contact(p) is not { } hit) continue;
                if (hit.Normal.Z > 0.7) { if (ground is null || hit.Depth > ground.Value.Depth) { ground = hit; gp = p; } }
                else if (wall is null || hit.Depth > wall.Value.Depth) { wall = hit; wp = p; }
            }
            double got = s;
            for (int j = 0; j < 2; j++)
            {
                if ((j == 0 ? ground : wall) is not { } hit) { _bristle[i, j] = Vec3.Zero; continue; }
                Vec3 at = j == 0 ? gp : wp, nn = hit.Normal;
                // on an edge the round tyre is pushed toward its hub, not along the face
                Vec3 radial = (hub - at) * (1 / w.Radius);
                if (Vec3.Dot(radial, nn) < 0.9) nn = radial;
                Vec3 v = PointVelocity(at, wW);
                double vn = Vec3.Dot(v, nn), fn = Math.Max(0, k * Math.Min(hit.Depth, 0.02) - c * vn);
                Vec3 along = Vec3.Cross(axle, nn);
                along = along.Length > 0.2 ? along.Normalized() : Vec3.Zero;
                Vec3 slip = v - nn * vn - along * s; // the tyre against the ground
                Vec3 z = _bristle[i, j] + slip * Dt;
                z -= nn * Vec3.Dot(z, nn);
                Vec3 f = z * -k - slip * c;
                double mu = _p.Friction * Materials.Grip(Terrain.MaterialAt(at.X, at.Y)), lim = mu * fn, fl = f.Length;
                if (fl > lim) { f *= lim / MathUtil.OrOne(fl); z = f * (-1 / k); }
                double push = Vec3.Dot(f, along);
                if (Math.Abs(push) > share)
                {
                    // the motor cannot: the wheel turns as fast as the ground lets it
                    f += along * (Math.Sign(push) * share - push);
                    z = f * (-1 / k);
                    got = Vec3.Dot(v, along);
                    strain = true;
                }
                drive += Vec3.Dot(f, along) * Vec3.Dot(along, r * Vec3.UnitX);
                if (isLeft) sumL += Math.Abs(Vec3.Dot(f, along)); else sumR += Math.Abs(Vec3.Dot(f, along));
                _bristle[i, j] = z;
                Push(at, nn * fn + f);
            }
            if (isLeft) { gl += got; nl++; } else { gr += got; nr++; }
        }
        _pushLeft += (sumL * (_p.SideForce / Math.Max(capL, 1e-9)) - _pushLeft) * 0.05;
        _pushRight += (sumR * (_p.SideForce / Math.Max(capR, 1e-9)) - _pushRight) * 0.05;
        _left = nl > 0 ? gl / nl : 0;
        _right = nr > 0 ? gr / nr : 0;
        Vec3 fore = r * Vec3.UnitX;
        double felt = Vec3.Dot(Velocity - _was, fore) / Dt + G * fore.Z;
        _was = Velocity;
        _effort += (drive / _p.BodyMass - _effort) * (Dt / HeldTime);
        _felt += (felt - _felt) * (Dt / HeldTime);
        Straining = strain && Math.Abs(_speed) > 0.05 && Math.Abs(Vec3.Dot(Velocity, r * Vec3.UnitX)) < 0.25 * Math.Abs(_speed);
        // (spinning its wheels is no better than straining)
        _stuckFor = Math.Abs(_speed) > 0.05 && Math.Abs(Vec3.Dot(Velocity, fore)) < 0.25 * Math.Abs(_speed) ? _stuckFor + Dt : 0;
        Stalled = Straining || _stuckFor > 0.3;
        Travelled = (Travelled.Left + _left * Dt, Travelled.Right + _right * Dt);
        _rolled += (Math.Abs(_left) + Math.Abs(_right)) / 2 * Dt;
        while (_rolled >= 0.25) { _rolled -= 0.25; Steps++; }
    }
}
