using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Robots.Locomotion;

/// <summary>
/// A small ducted quadcopter (a "tinywhoop"): flies over rubble, pits and tripwires, sees little for long, is heard by
/// everything. Holds its height over the floor with a rangefinder, its place with optical flow.
/// </summary>
public sealed record ScoutParams : ChassisParams
{
    public override string Name { get; init; } = "Scout";
    /// <summary>Cruise height over what is below, how high it goes on request, highest it climbs over things [m].</summary>
    public double Hover { get; init; } = 0.6;
    public double High { get; init; } = 1.5;
    public double Speed { get; init; } = 1.0;
    public double Turn { get; init; } = 2.0;
    public double MaxTilt { get; init; } = 22 * MathUtil.Deg;
    /// <summary>Most thrust over the weight.</summary>
    public double ThrustToWeight { get; init; } = 2.2;
    public double RotorRadius { get; init; } = 0.02;

    public override double RideHeight => BodySize.Z / 2;
    public override double TopSpeed => Speed;
    public override double CarefulSpeed => 0.35 * Speed;
    public override double TopTurn => Turn;
    public override double CarefulTurn => 0.5 * Turn;

    public static readonly ScoutParams Whoop = new()
    {
        CellsLeft = 1, BodyMass = 0.085, Payload = 0.02, BodySize = new Vec3(0.11, 0.11, 0.035), PowerHold = 11, PowerMove = 2, PowerRecover = 8,
    };

    public override ILocomotion Create(ITerrain terrain, Vec2 spawn, double yaw) => new Scout(this, terrain, spawn, yaw);

    protected override IEnumerable<BodyPart> OwnParts(IReadOnlyList<Vec3> feet, SpineBend spine)
    {
        double o = BodySize.X / 2 - RotorRadius - 0.003;
        yield return BodyPart.Box(-CentreOfMass, new Vec3(0.045, 0.03, 0.02));
        for (int i = 0; i < 4; i++)
        {
            var c = new Vec3((i & 1) == 0 ? o : -o, (i & 2) == 0 ? o : -o, 0) - CentreOfMass;
            yield return BodyPart.Rod(c - new Vec3(0, 0, 0.007), c + new Vec3(0, 0, 0.007), RotorRadius + 0.003);
            yield return BodyPart.Rod(-CentreOfMass, c, 0.003);
        }
    }
}

/// <summary>The scout in flight: thrust along its own axis, tilts to accelerate, bumps off walls with its ducts, flips
/// itself over after a crash. H lands it (it rests without power), rearing up makes it climb.</summary>
public sealed partial class Scout : ChassisBody
{
    private readonly ScoutParams _p;
    private Vec2 _hold;
    private Vec2 _vel;
    private double _floor, _yaw, _flown, _spool;
    /// <summary>How surely something is in its way, 0 to 1.</summary>
    private double _held;
    /// <summary>The speed it leans on what is in its way with [m/s].</summary>
    private const double Lean = 0.2;
    private bool _landed;

    public Scout(ScoutParams p, ITerrain terrain, Vec2 spawn, double yaw) : base(p, terrain)
    {
        _p = p;
        Reset(spawn, yaw);
    }

    /// <summary>Height over what is below, from its rangefinder [m].</summary>
    public double Altitude { get; private set; }
    public bool Landed => _landed;
    protected override double RightingTorque => 1.5 * _p.BodyMass * G * _p.BodySize.X;
    private double _foulUntil;
    /// <summary>Something in the rotors: no thrust for this long.</summary>
    public void Foul(double seconds) => _foulUntil = Math.Max(_foulUntil, Time + seconds);
    public bool Fouled => Time < _foulUntil;
    public override bool Resting => _landed || Fallen;
    public override string Status => Fouled ? "rotors fouled" : _landed ? "landed" : $"flying {Altitude * 100:F0} cm up";

    protected override void OnReset()
    {
        _landed = true;
        _spool = 0;
        _held = 0;
        _foulUntil = 0;
        _vel = new Vec2(0, 0);
        _hold = new Vec2(Position.X, Position.Y);
        _floor = Position.Z - _p.RideHeight;
        _yaw = Attitude.Yaw;
    }

    protected override void OnUpright()
    {
        _hold = new Vec2(Position.X, Position.Y);
        _vel = new Vec2(0, 0);
        _yaw = Attitude.Yaw;
        _spool = 0;
        _landed = true;
    }

    public override (Vec3 Velocity, double Sigma)? MeasureVelocity(Rng rng)
    {
        if (_landed) return (Vec3.Zero, 0.01);
        if (Altitude > 2.5 || Fallen) return null; // too high for the flow camera
        Vec3 v = Mat3.FromQuat(Attitude).TransposeMultiply(Velocity);
        double s = 0.02 + 0.03 * Altitude;
        return (new Vec3(v.X + s * rng.NextGaussian(), v.Y + s * rng.NextGaussian(), v.Z + 0.02 * rng.NextGaussian()), 1.5 * s);
    }

    protected override void Drive(Mat3 r, Vec3 wW)
    {
        Altitude = Position.Z - (GroundBelow(Position.X, Position.Y, Position.Z) ?? Position.Z);
        if (Fallen) { _landed = false; return; }
        bool land = Input.SitUp;
        if (land && ShellContact && Altitude < _p.RideHeight + 0.02) _landed = true;
        if (!land) _landed = false;
        if (_landed) { _spool = 0; _hold = new Vec2(Position.X, Position.Y); _yaw = Attitude.Yaw; _vel = new Vec2(0, 0); Stalled = false; return; }
        if (Fouled)
        {
            _spool = 0;
            _vel = new Vec2(0, 0);
            _hold = new Vec2(Position.X, Position.Y);
            return;
        }
        _spool = Math.Min(1, _spool + Dt / 0.3);

        double c = Math.Cos(_yaw), s = Math.Sin(_yaw);
        Vec2 v = Input.Velocity;
        if (v.Length > _p.Speed) v *= _p.Speed / v.Length;
        var want = new Vec2(c * v.X - s * v.Y, s * v.X + c * v.Y);
        // held up by something: it leans on it no more than lightly (at full tilt its ducts catch on the wall and it goes over)
        double asked = _vel.Length;
        bool stuck = want.Length > 0.1 && asked > 0.15 && Velocity.X * _vel.X + Velocity.Y * _vel.Y < 0.1 * asked * asked;
        _held = MathUtil.Clamp(_held + (stuck ? Dt : -Dt) / 0.15, 0, 1);
        if (_held >= 1 && _vel.Length > Lean) _vel *= Lean / _vel.Length;
        else _vel = Slew(_vel, want, 1.6 * Dt);
        _yaw += MathUtil.Clamp(Input.TurnRate, -_p.Turn, _p.Turn) * Dt;
        _yaw = Attitude.Yaw + MathUtil.Clamp(WrapAngle(_yaw - Attitude.Yaw), -0.4, 0.4);
        _hold += _vel * Dt;
        var here = new Vec2(Position.X, Position.Y);
        Vec2 lead = _hold - here;
        if (lead.Length > 0.15) _hold = here + lead * (0.15 / lead.Length);
        Stalled = want.Length > 0.1 && Velocity.X * want.X + Velocity.Y * want.Y < 0.1 * want.Length * want.Length && lead.Length > 0.14;

        // what is below, looking a little ahead; the wanted height rises quickly and sinks slowly
        double below = Position.Z - Altitude;
        if (GroundBelow(Position.X + 0.35 * _vel.X, Position.Y + 0.35 * _vel.Y, Position.Z) is double g2) below = Math.Max(below, g2);
        _floor += MathUtil.Clamp(below - _floor, -0.5 * Dt, 1.2 * Dt);
        double height = land ? Math.Max(0, Altitude - 0.25) : Input.RearUp ? _p.High : _p.Hover;
        double az = land ? 4 * (-0.35 - Velocity.Z) : MathUtil.Clamp(9 * (_floor + height - Position.Z), -2, 2) - 4.5 * Velocity.Z;
        Vec3 acc = new(4 * (_hold.X - here.X) + 3.2 * (_vel.X - Velocity.X), 4 * (_hold.Y - here.Y) + 3.2 * (_vel.Y - Velocity.Y), 0);
        double side = MathUtil.Hypot(acc.X, acc.Y), maxSide = G * Math.Tan(_p.MaxTilt);
        if (side > maxSide) acc *= maxSide / side;
        Vec3 axis = new Vec3(acc.X, acc.Y, G + az).Normalized();
        Vec3 up = new(r.M02, r.M12, r.M22);
        double thrust = _p.BodyMass * (G + az) / Math.Max(0.6, up.Z);
        Lift(up * (_spool * MathUtil.Clamp(thrust, 0, _p.ThrustToWeight * _p.BodyMass * G)));
        // air drag
        Lift(Velocity * (-0.25 * _p.BodyMass));

        // tilt the thrust to where it is wanted and hold the heading
        Vec3 err = Vec3.Cross(up, axis) + new Vec3(0, 0, WrapAngle(_yaw - Attitude.Yaw) * 0.4);
        double i = _p.Inertia.Z;
        Vec3 t = (err * 260 - wW * 24) * i;
        double max = 0.35 * _p.BodyMass * G * _p.BodySize.X;
        if (t.Length > max) t *= max / t.Length;
        Twist(t * _spool);

        _flown += Dt;
        if (_flown >= 1.2) { _flown = 0; Steps++; }
    }
}
