using System;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Robots.Locomotion;

/// <summary>
/// The biped's run. One foot at a time, and between two of them it flies. On the ground the leg pushes the body up as hard
/// as the next flight needs, along the line from the foot to the middle of the body, so that it does not tip; the faster it
/// goes, the shorter it stands and the harder it pushes. The speed is held by where it steps: right under the middle of the
/// stance it goes on as it is, further ahead it slows down, further back it speeds up. (Raibert's hopping machines ran so.)
/// </summary>
public sealed partial class Stepper
{
    private bool _running, _flying;
    private int _runLeg;
    private double _runT, _stance, _flight, _impulse, _quick, _clear, _clearAt = double.NegativeInfinity;
    private readonly Vec3[] _heel = new Vec3[2];

    /// <summary>It runs: both feet leave the ground between two steps.</summary>
    public bool Running => _running;
    /// <summary>How hard the leg pushes at the most in this step [N].</summary>
    public double RunPush { get; private set; }

    /// <summary>How far the leg reaches down when it lands [m]: a little bent, so that it can still give.</summary>
    private double LegLength => 0.93 * _p.Stand;

    private bool WantsRun()
    {
        if (_p.RunSpeed <= _p.TopSpeed || Input.Force || Input.RearUp || Input.SitUp || Input.Low || Input.Velocity.X < 1.1 * _p.TopSpeed) return false;
        if (Time - _clearAt >= 0.05) (_clearAt, _clear) = (Time, Clear());
        return FastFor(_clear) > (_running ? 1.2 : 2) * _p.TopSpeed;
    }

    /// <summary>The fastest it may go with that much clear way ahead [m/s].</summary>
    private double FastFor(double way)
    {
        double a = 0.62 * _p.RunBrake, late = 0.25, left = way - 0.4;
        return left <= 0 ? 0 : a * (Math.Sqrt(late * late + 2 * left / a) - late);
    }

    /// <summary>How far ahead nothing is in the way and the ground neither rises nor drops by more than it takes in its stride.</summary>
    private double Clear()
    {
        double v = Math.Min(_p.RunSpeed, _quick + 1), look = v * v / (1.24 * _p.RunBrake) + 0.3 * v + 0.7;
        // (round a bend: along the bend)
        double yaw = _yaw, bend = MathUtil.Clamp(Input.TurnRate, -_p.Turn, _p.Turn) / Math.Max(1, _quick), z0 = _ground;
        double x = Position.X, y = Position.Y;
        for (double d = 0; d < look; d += 0.06)
        {
            x += 0.06 * Math.Cos(yaw);
            y += 0.06 * Math.Sin(yaw);
            yaw += MathUtil.Clamp(bend, -1.2, 1.2) * 0.06;
            double lo = double.MaxValue, hi = double.MinValue;
            for (int k = -1; k <= 1; k++)
            {
                double px = x - Math.Sin(yaw) * k * 0.09, py = y + Math.Cos(yaw) * k * 0.09;
                if (GroundBelow(px, py, z0 + _p.Stand + 0.5 * _p.BodySize.Z) is not double z) return d;
                (lo, hi) = (Math.Min(lo, z), Math.Max(hi, z));
            }
            if (hi - z0 > (Input.Bold ? 0.09 : 0.05) || z0 - lo > (Input.Bold ? 0.16 : 0.09)) return d;
            z0 += MathUtil.Clamp(0.5 * (lo + hi) - z0, -0.02, 0.02);
        }
        return look;
    }

    /// <summary>One tick of the run; false: it walks.</summary>
    private bool Run(Mat3 r, Vec3 wW)
    {
        bool want = _p.Balancing && WantsRun();
        if (!_running)
        {
            // off out of a full stride, the standing leg pushes
            if (!want || _swinging < 0 || Math.Cos(_yaw) * Velocity.X + Math.Sin(_yaw) * Velocity.Y < 0.6 * _p.TopSpeed) return false;
            (_running, _quick) = (true, _vel.Length);
            _runLeg = Staying();
            for (int i = 0; i < 2; i++) _heel[i] = Mat3.FromQuat(Quat.FromAxisAngle(Vec3.UnitZ, _yaw)).TransposeMultiply(_legs[i].Foot - Position);
            _legs[1 - _runLeg].Stands = false;
            Land();
        }
        // the speed asked for, the bend
        double c = Math.Cos(_yaw), s = Math.Sin(_yaw);
        double go = want ? Math.Min(Input.Velocity.X, Math.Min(_p.RunSpeed, FastFor(_clear))) : 0;
        _quick += MathUtil.Clamp(go - _quick, -_p.RunBrake * Dt, _p.RunAcceleration * Dt);
        // (never far from what it does: a step changes the speed only by so much)
        double does = c * Velocity.X + s * Velocity.Y;
        _quick = MathUtil.Clamp(_quick, Math.Max(0, does - 1.2), Math.Max(0.5, does + 0.8));
        double most = Math.Min(_p.Turn * 1.5, _p.RunBend / Math.Max(0.5, _quick)), turn = MathUtil.Clamp(Input.TurnRate, -most, most);
        _turn += MathUtil.Clamp(turn - _turn, -6 * Dt, 6 * Dt);
        _yaw = Attitude.Yaw + MathUtil.Clamp(WrapAngle(_yaw + _turn * Dt - Attitude.Yaw), -0.35, 0.35);
        _vel = new Vec2(c * _quick, s * _quick);
        _goal = new Vec2(Position.X, Position.Y);
        _runT += Dt;
        _height = _p.Stand;
        if (_flying)
        {
            _share.Count = 0;
            // the next foot goes to where it is needed as the body comes down, the other one folds
            Carry(_runLeg, (_flight + _stance + _runT) / (_stance + 1.85 * _flight));
            Carry(1 - _runLeg, _runT / (_stance + 1.85 * _flight));
            Leg l = _legs[_runLeg];
            double floor = GroundBelow(l.Foot.X, l.Foot.Y, Position.Z) ?? _ground;
            if (l.Foot.Z <= floor + 1e-4 && Velocity.Z < 0 || _runT > 0.5)
            {
                l.Foot = new Vec3(l.Foot.X, l.Foot.Y, floor);
                l.Normal = Up(l.Foot.X, l.Foot.Y);
                Land();
            }
            return true;
        }
        Carry(1 - _runLeg, (_flight + _runT) / (_stance + 1.85 * _flight));
        Stance(r, wW);
        Leg st = _legs[_runLeg];
        if (_runT < _stance && (st.Foot - Position).Length < 1.05 * _p.Reach + 0.05) return true;
        // off: slow enough and nothing more to run for, it walks on with the other foot
        st.Stands = false;
        _heel[_runLeg] = Mat3.FromQuat(Quat.FromAxisAngle(Vec3.UnitZ, _yaw)).TransposeMultiply(st.Foot - Position);
        if (_quick < 0.8 * _p.TopSpeed && !want && MathUtil.Hypot(Velocity.X, Velocity.Y) < 1.3 * _p.TopSpeed)
        {
            _running = _flying = false;
            st.Stands = true;
            _swinging = _p.Legs[1 - _runLeg].Group;
            (_phaseT, _swing, _stepping) = (0, 0.7 * _p.SwingTime, true);
            _legs[1 - _runLeg].From = _legs[1 - _runLeg].Foot;
            _next = _swinging;
            Aim(_swinging);
            return true;
        }
        _runLeg = 1 - _runLeg;
        (_flying, _runT) = (true, 0);
        return true;
    }

    /// <summary>The foot is down: how long it stands and how hard it has to push.</summary>
    private void Land()
    {
        Steps++;
        (_flying, _runT) = (false, 0);
        Leg l = _legs[_runLeg];
        (l.Stands, l.Yaw) = (true, _yaw);
        _ground = l.Foot.Z;
        double v = Math.Max(0.3, MathUtil.Hypot(Velocity.X, Velocity.Y));
        // as long as the leg can stay on the spot without leaning too far; and hop enough for the other leg to get through
        _stance = MathUtil.Clamp(Sweep(out _) / v, 0.03, 0.16);
        _flight = _p.RunFlight * MathUtil.Clamp(v / 1.5, 0.35, 1);
        double up = 0.5 * G * _flight + 2.5 * (LegLength + 0.01 - (Position.Z - _p.CentreOfMass.Z - _ground));
        _impulse = _p.BodyMass * (Math.Max(0.1, up) - Velocity.Z + G * _stance);
        RunPush = Math.Min(_p.RunStrength, _impulse * Math.PI / (2 * _stance));
    }

    private void Stance(Mat3 r, Vec3 wW)
    {
        Leg l = _legs[_runLeg];
        double fz = RunPush * Math.Sin(Math.PI * Math.Min(1, (_runT + 0.5 * Dt) / _stance));
        Vec3 arm = Position - l.Foot;
        double h = Math.Max(0.1, arm.Z);
        // along the leg; the attitude takes what little it needs besides
        double lean = Math.Atan(MathUtil.Clamp(_quick * _turn / G, -0.3, 0.3)), nod = MathUtil.Clamp(0.05 * _quick, 0, 0.28);
        Quat want = Quat.FromAxisAngle(Vec3.UnitZ, _yaw) * Quat.FromAxisAngle(Vec3.UnitY, nod) * Quat.FromAxisAngle(Vec3.UnitX, -lean);
        Quat qe = want * new Quat(Attitude.W, -Attitude.X, -Attitude.Y, -Attitude.Z);
        Vec3 err = new Vec3(qe.X, qe.Y, qe.Z) * (qe.W < 0 ? -2 : 2), i0 = _p.Inertia;
        // (turned so that it is right by the middle of the next step: in the air nothing holds it)
        Vec3 w = (err * (1 / (_stance + _flight)) + new Vec3(0, 0, _turn) - wW) * 90;
        Vec3 torque = new(w.X * i0.X, w.Y * i0.Y, w.Z * i0.Z);
        double grip = Materials.Grip(Terrain.MaterialAt(l.Foot.X, l.Foot.Y)) * _p.Friction * fz;
        // torque about x and y by pushing a little beside the middle; about z by turning the sole
        double fx = (arm.X * fz - torque.Y) / h, fy = (arm.Y * fz + torque.X) / h;
        double side = MathUtil.Hypot(fx, fy);
        if (side > grip && side > 1e-9) { fx *= grip / side; fy *= grip / side; Slips++; }
        Push(l.Foot, new Vec3(fx, fy, fz));
        double sole = 0.5 * _p.Sole.X * grip;
        Twist(new Vec3(0, 0, MathUtil.Clamp(torque.Z, -sole, sole)));
    }

    /// <summary>How far the body goes over the foot in the step to come [m], and how much further ahead than for a steady run
    /// it steps: to brake or to speed up hard the foot stays on one side of the body, and is down for a shorter while (it holds
    /// only up to a certain slant).</summary>
    private double Sweep(out double further)
    {
        double c = Math.Cos(_yaw), s = Math.Sin(_yaw);
        further = MathUtil.Clamp(_p.RunPlacement * (c * (Velocity.X - _vel.X) + s * (Velocity.Y - _vel.Y)), -0.09, 0.09);
        return _p.RunSweep - 1.1 * Math.Abs(further);
    }

    /// <summary>Where foot <paramref name="i"/> has to come down, from the middle of the body and in its heading.</summary>
    private Vec2 Footfall(int i)
    {
        double c = Math.Cos(_yaw), s = Math.Sin(_yaw), v = Math.Max(0.3, MathUtil.Hypot(Velocity.X, Velocity.Y));
        double sweep = Sweep(out double further), stance = MathUtil.Clamp(sweep / v, 0.03, 0.16);
        double along = c * Velocity.X + s * Velocity.Y, across = -s * Velocity.X + c * Velocity.Y;
        double aside = across - (-s * _vel.X + c * _vel.Y);
        return new Vec2(0.5 * along * stance + further, 0.5 * across * stance + MathUtil.Clamp(1.2 * _p.RunPlacement * aside, -0.1, 0.1) + (_p.Legs[i].Home.Y > 0 ? 1 : -1) * 0.012);
    }

    /// <summary>A leg on its way from where it left the ground to where it comes down next, folded in the middle.</summary>
    /// <param name="k">How much of the way it has gone, 0 to 1.</param>
    private void Carry(int i, double k)
    {
        k = MathUtil.Clamp(k, 0, 1);
        double e = k * k * (3 - 2 * k), c = Math.Cos(_yaw), s = Math.Sin(_yaw), low = -LegLength - _p.CentreOfMass.Z;
        Vec2 to = Footfall(i);
        double x = _heel[i].X + (to.X - _heel[i].X) * e, y = _heel[i].Y + (to.Y - _heel[i].Y) * e;
        double z = _heel[i].Z + (low - _heel[i].Z) * e + _p.RunFold * 4 * k * (1 - k);
        Vec3 at = Position + new Vec3(c * x - s * y, s * x + c * y, z);
        if (GroundBelow(at.X, at.Y, Position.Z) is double floor && k < 1) at = at with { Z = Math.Max(at.Z, floor + 0.01) };
        (_legs[i].Foot, _legs[i].Stands) = (at, false);
    }
}
