using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Robots.Locomotion;

/// <summary>A leg of a stepping unit: hip and where the foot stands under (or beside) it, both in the body frame with
/// the foot at standing height; legs of one <paramref name="Group"/> swing together.</summary>
public readonly record struct StepLeg(Vec3 Hip, Vec2 Home, int Group);

/// <summary>
/// A unit that walks by stepping: a hexapod (two groups of three legs, always a tripod on the ground) or a biped
/// ("chicken legs": two feet, balances by where it puts them). The legs are massless; what they push with is shared
/// out by <see cref="ForceShare"/> and acts on a rigid body.
/// </summary>
public sealed record StepperParams : ChassisParams
{
    public override string Name { get; init; } = "Hexapod";
    public IReadOnlyList<StepLeg> Legs { get; init; } = Array.Empty<StepLeg>();
    /// <summary>Foot half length and half width [m] (0: a point foot; a biped needs a sole to stand on).</summary>
    public Vec2 Sole { get; init; } = new(0, 0);
    /// <summary>Two feet: steps where it is falling to, all the time it moves.</summary>
    public bool Balancing { get; init; }
    /// <summary>Knees bend outward and up (insect) or backward (bird).</summary>
    public bool BirdKnee { get; init; }
    public double Stand { get; init; } = 0.12;
    /// <summary>Longest leg, hip to foot [m].</summary>
    public double Reach { get; init; } = 0.24;
    public double SwingTime { get; init; } = 0.22;
    /// <summary>All feet down between steps [s].</summary>
    public double DoubleTime { get; init; } = 0.05;
    public double StepHeight { get; init; } = 0.05;
    /// <summary>Highest step up and deepest step down it dares [m].</summary>
    public double Climb { get; init; } = 0.08;
    /// <summary>The highest obstacle it clambers over [m] (0: none), and feet that hold on to walls.</summary>
    public double MostRise { get; init; }
    public bool WallFeet { get; init; }
    public double Friction { get; init; } = 0.7;
    /// <summary>Most force per leg [N].</summary>
    public double Strength { get; init; } = 25;
    public double Speed { get; init; } = 0.3;
    public double Turn { get; init; } = 0.9;
    public double Acceleration { get; init; } = 0.6;

    /// <summary>The run (0: it does not): fastest [m/s], how fast it speeds up and slows down [m/s²], how hard it pulls into a
    /// bend [m/s²], the most a leg pushes [N], how far the body goes over a standing foot [m], how long it flies [s], and
    /// how much further ahead it steps for every m/s too fast [s].</summary>
    public double Run { get; init; }
    public double RunAcceleration { get; init; } = 3;
    public double RunBrake { get; init; } = 3.5;
    public double RunBend { get; init; } = 4;
    public double RunStrength { get; init; } = 150;
    public double RunSweep { get; init; } = 0.24;
    public double RunFlight { get; init; } = 0.12;
    public double RunPlacement { get; init; } = 0.05;
    /// <summary>How far a leg folds on its way to the front [m].</summary>
    public double RunFold { get; init; } = 0.11;

    public override double RideHeight => Stand;
    public override double RunSpeed => Math.Max(Run, Speed);
    public override double TopSpeed => Speed;
    public override double CarefulSpeed => 0.4 * Speed;
    /// <summary>On two legs a step sideways, narrow as it stands, tips it over: it turns and walks instead.</summary>
    public override bool Strafes => !Balancing;
    public override double TopTurn => Turn;
    public override double CarefulTurn => 0.4 * Turn;

    /// <summary>Six legs: slow, steady, carries much, wide.</summary>
    public static readonly StepperParams Hexapod = new()
    {
        Name = "Hexapod", BodyMass = 2.8, Payload = 1.1, BodySize = new Vec3(0.34, 0.14, 0.07), Stand = 0.13, Reach = 0.27,
        Legs = new StepLeg[]
        {
            new(new Vec3(0.14, 0.07, 0), new Vec2(0.19, 0.19), 0), new(new Vec3(0.14, -0.07, 0), new Vec2(0.19, -0.19), 1),
            new(new Vec3(0, 0.07, 0), new Vec2(0, 0.21), 1), new(new Vec3(0, -0.07, 0), new Vec2(0, -0.21), 0),
            new(new Vec3(-0.14, 0.07, 0), new Vec2(-0.19, 0.19), 0), new(new Vec3(-0.14, -0.07, 0), new Vec2(-0.19, -0.19), 1),
        },
        PowerHold = 3.0, PowerMove = 8, PowerRecover = 14, MostRise = 0.32,
    };

    /// <summary>Two bird legs: tall, narrow, quick on its feet, easily knocked over.</summary>
    public static readonly StepperParams Biped = new()
    {
        Name = "Biped", BodyMass = 1.4, Payload = 0.3, BodySize = new Vec3(0.14, 0.13, 0.13), Stand = 0.30, Reach = 0.34, Balancing = true, BirdKnee = true,
        Legs = new StepLeg[] { new(new Vec3(0, 0.05, -0.05), new Vec2(0, 0.055), 0), new(new Vec3(0, -0.05, -0.05), new Vec2(0, -0.055), 1) },
        Sole = new Vec2(0.04, 0.018), SwingTime = 0.24, DoubleTime = 0.03, StepHeight = 0.06, Climb = 0.09, Strength = 40,
        Speed = 0.45, Turn = 1.2, Acceleration = 0.5, Run = 6.5, PowerHold = 2.5, PowerMove = 5, PowerRecover = 9,
    };

    public override ILocomotion Create(ITerrain terrain, Vec2 spawn, double yaw) => new Stepper(this, terrain, spawn, yaw);

    protected override IEnumerable<BodyPart> OwnParts(IReadOnlyList<Vec3> feet, SpineBend spine)
    {
        yield return BodyPart.Box(-CentreOfMass, BodySize);
        foreach (LegLine l in LegLines(feet))
        {
            yield return BodyPart.Rod(l.Hip, l.Knee, 0.008);
            yield return BodyPart.Rod(l.Knee, l.Foot, 0.006);
            if (Sole.X > 0) yield return BodyPart.Box(l.Foot + new Vec3(0, 0, 0.004), new Vec3(2 * Sole.X, 2 * Sole.Y, 0.008));
        }
    }

    public override IReadOnlyList<LegLine> LegLines(IReadOnlyList<Vec3> feet, SpineBend spine = default)
    {
        var legs = new LegLine[Legs.Count];
        for (int i = 0; i < legs.Length; i++)
        {
            StepLeg l = Legs[i];
            Vec3 hip = l.Hip - CentreOfMass, foot = i < feet.Count ? feet[i] : new Vec3(l.Home.X, l.Home.Y, -Stand) - CentreOfMass;
            legs[i] = new(hip, Knee(hip, foot), foot);
        }
        return legs;
    }

    /// <summary>Two equal segments between hip and foot.</summary>
    public Vec3 Knee(Vec3 hip, Vec3 foot)
    {
        double seg = 0.52 * Reach;
        Vec3 d = foot - hip;
        double l = d.Length;
        if (l < 1e-6) return hip;
        double h = Math.Sqrt(Math.Max(0, seg * seg - l * l / 4));
        Vec3 bend = BirdKnee ? new Vec3(-1, 0, 0) : Vec3.UnitZ;
        Vec3 u = d * (1 / l);
        bend -= u * Vec3.Dot(bend, u);
        return hip + d * 0.5 + (bend.Length > 1e-6 ? bend.Normalized() * h : Vec3.Zero);
    }
}

/// <summary>The stepping unit's body and firmware (gait, foot placement, balance; on board).</summary>
public sealed partial class Stepper : ChassisBody
{
    private sealed class Leg
    {
        public Vec3 Foot, From, To, Normal = Vec3.UnitZ;
        public double Yaw;
        public bool Stands = true;
    }

    private readonly StepperParams _p;
    private readonly Leg[] _legs;
    private readonly FootState[] _feet;
    private readonly ForceShare _share;
    private readonly int[] _owner;
    private Vec2 _vel, _goal;
    private double _turn, _yaw, _height, _ground;
    private int _swinging = -1, _next;
    private double _phaseT, _swing;

    public Stepper(StepperParams p, ITerrain terrain, Vec2 spawn, double yaw) : base(p, terrain)
    {
        _p = p;
        _legs = new Leg[p.Legs.Count];
        for (int i = 0; i < _legs.Length; i++) _legs[i] = new Leg();
        _feet = new FootState[_legs.Length];
        int points = p.Sole.X > 0 ? 4 : 1;
        _share = new ForceShare(_legs.Length * points, 0.85 * p.Friction);
        _owner = new int[_legs.Length * points];
        Reset(spawn, yaw);
    }

    public override IReadOnlyList<FootState> Feet => _feet;
    public override IReadOnlyList<(Vec3 At, double Length)> Hips
    {
        get
        {
            var h = new (Vec3, double)[_legs.Length];
            for (int i = 0; i < h.Length; i++) h[i] = (_p.Legs[i].Hip - _p.CentreOfMass, 0.95 * _p.Reach);
            return h;
        }
    }

    public override void Trail(LimpBody l)
    {
        base.Trail(l);
        for (int i = 0; i < _legs.Length; i++)
        {
            (_legs[i].Foot, _legs[i].Stands) = (l.Feet[i], false);
            _feet[i] = new FootState(l.Feet[i], false);
        }
    }

    protected override double RightingTorque => 1.1 * _p.BodyMass * G * Math.Max(_p.BodySize.Y, _p.BodySize.X) * 0.6;
    public override double StepLoudness => _p.Balancing ? 0.7 : 0.35;
    public override string Status => _clamber is { Active: true } ? _clamber.OnWall ? "on the wall" : "clambering" : Stalled ? "no way ahead" : _swinging < 0 && !_running ? "standing" : _running ? $"running {_quick:F1} m/s" : $"walking {_vel.Length * 100:F0} cm/s";
    /// <summary>Times a foot lost its place (out of reach).</summary>
    public int Slips { get; private set; }

    /// <summary>It sits on its belly. (A biped goes on stepping then, so for it that is no sign of walking.)</summary>
    protected override bool Collapsed => (_swinging < 0 || _p.Balancing) && _height > 0.6 * _p.Stand && Position.Z - _ground < 0.55 * _p.Stand;

    protected override void OnReset()
    {
        _clamber?.Stop();
        _running = _flying = false;
        _vel = new Vec2(0, 0);
        _turn = 0;
        _swinging = -1;
        _stepping = false;
        _next = 0;
        _phaseT = 0;
        _yaw = Attitude.Yaw;
        _goal = new Vec2(Position.X, Position.Y);
        Plant();
        _height = _p.Stand;
    }

    protected override void OnUpright()
    {
        _vel = new Vec2(0, 0);
        _turn = 0;
        _swinging = -1;
        _yaw = Attitude.Yaw;
        _goal = new Vec2(Position.X, Position.Y);
        Plant();
        _height = MathUtil.Clamp(Position.Z - _ground, 0.03, _p.Stand); // stands up from where it lies
    }

    /// <summary>Every foot down at its place.</summary>
    private void Plant()
    {
        double sum = 0;
        for (int i = 0; i < _legs.Length; i++)
        {
            Leg l = _legs[i];
            Vec2 at = Home(i, new Vec2(Position.X, Position.Y), Attitude.Yaw);
            double z = GroundBelow(at.X, at.Y, Position.Z) ?? GroundBelow(Position.X, Position.Y, Position.Z) ?? 0;
            l.Foot = l.To = l.From = new Vec3(at.X, at.Y, z);
            l.Yaw = Attitude.Yaw;
            l.Stands = true;
            l.Normal = Up(at.X, at.Y);
            sum += z;
            _feet[i] = new FootState(l.Foot, true);
        }
        _ground = sum / _legs.Length;
        Array.Clear(_share.Force);
    }

    private Vec3 Up(double x, double y)
    {
        Vec3 n = Terrain.Normal(x, y);
        return n.Z > 0.75 ? n : Vec3.UnitZ;
    }

    private Vec2 Home(int i, Vec2 body, double yaw)
    {
        Vec2 h = _p.Legs[i].Home;
        double c = Math.Cos(yaw), s = Math.Sin(yaw);
        return new Vec2(body.X + c * h.X - s * h.Y, body.Y + s * h.X + c * h.Y);
    }

    protected override void Drive(Mat3 r, Vec3 wW)
    {
        if (Fallen)
        {
            for (int i = 0; i < _legs.Length; i++)
            {
                // legs folded under the body
                StepLeg g = _p.Legs[i];
                _legs[i].Foot = Position + r * (new Vec3(0.7 * g.Home.X, 0.7 * g.Home.Y, -0.3 * _p.Stand) - _p.CentreOfMass);
                _legs[i].Stands = false;
                _feet[i] = new FootState(_legs[i].Foot, false);
            }
            Stalled = _running = _flying = false;
            return;
        }
        if (Run(r, wW))
        {
            Stalled = false;
            for (int i = 0; i < _legs.Length; i++) _feet[i] = new FootState(_legs[i].Foot, _legs[i].Stands);
            return;
        }
        Command();
        Gait(r);
        Support(r, wW);
        for (int i = 0; i < _legs.Length; i++) _feet[i] = new FootState(_legs[i].Foot, _legs[i].Stands);
    }

    /// <summary>Biped: speed times turn rate it keeps its feet at [m/s²]: it goes slower round a tight bend.</summary>
    private const double BendPull = 0.3;

    /// <summary>The operator's wish, smoothed, stopped before walls, steps too high and drops.</summary>
    private void Command()
    {
        double c = Math.Cos(_yaw), s = Math.Sin(_yaw);
        Vec2 v = _p.Strafes ? Input.Velocity : new Vec2(Input.Velocity.X, 0);
        double l = v.Length, top = _p.Speed;
        if (_p.Balancing) top = Math.Min(top, BendPull / Math.Max(1e-3, Math.Abs(Input.TurnRate)));
        if (l > top) v *= top / l;
        var want = new Vec2(c * v.X - s * v.Y, s * v.X + c * v.Y);
        Stalled = false;
        if (l > 1e-3 && !Input.Force && Blocked(want * (1 / Math.Max(1e-9, want.Length))))
        {
            Stalled = true;
            want = new Vec2(0, 0);
        }
        _vel = Slew(_vel, want, _p.Acceleration * (Stalled ? 2 : 1) * Dt);
        double t = MathUtil.Clamp(Input.TurnRate, -_p.Turn, _p.Turn);
        _turn += MathUtil.Clamp(t - _turn, -4 * Dt, 4 * Dt);
        _yaw += _turn * Dt;
        // the heading asked for never runs far ahead of the body
        _yaw = Attitude.Yaw + MathUtil.Clamp(WrapAngle(_yaw - Attitude.Yaw), -0.35, 0.35);
        _goal += _vel * Dt;
        var here = new Vec2(Position.X, Position.Y);
        Vec2 lead = _goal - here;
        double max = 0.04;
        if (lead.Length > max) _goal = here + lead * (max / lead.Length);
    }

    /// <summary>Something its body would run into ahead, or nowhere to put a foot: all of it higher or deeper than it climbs.
    /// Lower lumps are no reason to stop: the body goes over them and the feet beside or onto them.</summary>
    private bool Blocked(Vec2 dir)
    {
        double half = 0.5 * MathUtil.Hypot(_p.BodySize.X, _p.BodySize.Y), g0 = _ground;
        double belly = Math.Max(g0 + _p.Climb, Position.Z - _p.CentreOfMass.Z - 0.5 * _p.BodySize.Z - 0.02);
        var side = new Vec2(-dir.Y, dir.X);
        int bad = 0;
        for (int k = -1; k <= 1; k++)
        {
            for (int j = 1; j <= 2; j++)
            {
                Vec2 p = new Vec2(Position.X, Position.Y) + dir * (half + 0.05 * j) + side * (k * 0.5 * _p.BodySize.Y);
                if (GroundBelow(p.X, p.Y, Position.Z) is not double z || z > belly) return true;
                if (Terrain.SolidAt(new Vec3(p.X, p.Y, Position.Z + _p.BodySize.Z / 2))) return true;
                if (z - g0 > _p.Climb || g0 - z > 1.5 * _p.Climb) bad++;
            }
        }
        return bad >= 4;
    }

    private void Gait(Mat3 r)
    {
        _phaseT += Dt;
        if (_swinging >= 0)
        {
            double k = _phaseT / _swing;
            if (_p.Balancing && k < 0.75) Aim(_swinging); // a biped keeps correcting where it will step
            bool down = k >= 1;
            for (int i = 0; i < _legs.Length; i++)
            {
                Leg l = _legs[i];
                if (_p.Legs[i].Group != _swinging) continue;
                double u = MathUtil.Clamp(k, 0, 1), e = u * u * (3 - 2 * u);
                double lift = _p.StepHeight + (Input.Ahead is { } a ? MathUtil.Clamp(a.Lump - 0.02, 0, 0.03) : 0) + Math.Max(0, l.To.Z - l.From.Z);
                l.Foot = new Vec3(l.From.X + (l.To.X - l.From.X) * e, l.From.Y + (l.To.Y - l.From.Y) * e,
                    l.From.Z + (l.To.Z - l.From.Z) * e + lift * 4 * u * (1 - u) * (1 - 0.3 * u));
                if (!down) continue;
                l.Foot = l.To;
                l.Stands = true;
                l.Yaw = _yaw;
                l.Normal = Up(l.To.X, l.To.Y);
            }
            if (!down) return;
            Steps++;
            _swinging = -1;
            _phaseT = 0;
            _next = 1 - _next;
            return;
        }
        bool was = _stepping;
        if (_phaseT < _p.DoubleTime || !NeedsStep(r)) return;
        _swing = _p.SwingTime;
        if (_p.Balancing)
        {
            if (!was) _phaseT = 0; // from a stand: time to shift the weight first
            int out_ = Toppling();
            if (out_ >= 0)
            {
                // it is going over a foot's outer edge: a quick step to that side, no time for anything else
                _next = _p.Legs[out_].Group;
                _swing = 0.55 * _p.SwingTime;
            }
            else if (!Shifted() && _phaseT < 0.6 && !RunsAway()) return; // first the weight goes over the foot that stays
        }
        _swinging = _next;
        _phaseT = 0;
        for (int i = 0; i < _legs.Length; i++)
            if (_p.Legs[i].Group == _swinging) { _legs[i].From = _legs[i].Foot; _legs[i].Stands = false; }
        Aim(_swinging);
    }

    /// <summary>Biped: how far beside the standing foot the capture point is when a step starts in a steady gait [m].</summary>
    private double SideOffset => 2 * Math.Abs(_p.Legs[0].Home.Y) / (1 + Math.Exp(Omega * (_p.SwingTime + _p.DoubleTime)));

    /// <summary>Biped: the leg on whose outer side the capture point has left the feet; -1: it has not.</summary>
    private int Toppling()
    {
        Vec2 xi = Capture();
        for (int i = 0; i < 2; i++)
        {
            double side = _p.Legs[i].Home.Y > 0 ? 1 : -1;
            double off = side * (-Math.Sin(_yaw) * (xi.X - _legs[i].Foot.X) + Math.Cos(_yaw) * (xi.Y - _legs[i].Foot.Y));
            if (off > 0.6 * _p.Sole.Y) return i;
        }
        return -1;
    }

    private bool Shifted()
    {
        Leg st = _legs[Staying()];
        Vec2 xi = Capture();
        double off = -Math.Sin(_yaw) * (xi.X - st.Foot.X) + Math.Cos(_yaw) * (xi.Y - st.Foot.Y);
        return Math.Abs(off) < 1.25 * SideOffset;
    }

    /// <summary>Biped: it is going forward or back beyond the foot that stays: it cannot wait for its weight to shift, or it
    /// falls over its own feet (walking a bend, where the sideways shift is late).</summary>
    private bool RunsAway()
    {
        Leg st = _legs[Staying()];
        Vec2 xi = Capture();
        double c = Math.Cos(_yaw), s = Math.Sin(_yaw), period = _p.SwingTime + _p.DoubleTime;
        double off = c * (xi.X - st.Foot.X) + s * (xi.Y - st.Foot.Y), steady = (c * _vel.X + s * _vel.Y) * period / (Math.Exp(Omega * period) - 1);
        return Math.Abs(off - steady) > 0.6 * _p.Sole.X;
    }

    /// <summary>Biped: the leg that carries it (during a step the standing one, else the one that will).</summary>
    private int Staying()
    {
        int g = _swinging >= 0 ? _swinging : _next;
        return _p.Legs[0].Group == g ? 1 : 0;
    }

    /// <summary>Biped: where on the ground it pushes. Standing: so the capture point settles between the feet; about to
    /// step: so it goes over the foot that stays; stepping: so it is where the next step wants it.</summary>
    private Vec2 PushPoint()
    {
        double w = Omega, c = Math.Cos(_yaw), s = Math.Sin(_yaw);
        Vec2 xi = Capture();
        int stay = Staying();
        Leg st = _legs[stay], other = _legs[1 - stay];
        double X(Vec2 p) => c * (p.X - st.Foot.X) + s * (p.Y - st.Foot.Y);
        double Y(Vec2 p) => -s * (p.X - st.Foot.X) + c * (p.Y - st.Foot.Y);
        Vec2 World(double x, double y) => new(st.Foot.X + c * x - s * y, st.Foot.Y + s * x + c * y);
        double side = _p.Legs[stay].Home.Y > 0 ? 1 : -1; // toward the outside of the standing foot
        double width = 2 * Math.Abs(_p.Legs[0].Home.Y), period = _p.SwingTime + _p.DoubleTime, e = Math.Exp(w * period);
        double vx = c * _vel.X + s * _vel.Y, vy = -s * _vel.X + c * _vel.Y;
        double x0 = X(xi), y0 = Y(xi);
        if (_swinging >= 0)
        {
            double back = Math.Exp(-w * Math.Max(0, _swing + _p.DoubleTime - _phaseT));
            // capture point at the end of the step in a steady walk, brought back to now
            double refX = vx * period * e / (e - 1) * back, refY = (vy * period * e / (e - 1) - side * width * e / (1 + e)) * back;
            return World(MathUtil.Clamp(2.5 * (x0 - refX), -_p.Sole.X, _p.Sole.X), MathUtil.Clamp(2.5 * (y0 - refY), -_p.Sole.Y, _p.Sole.Y));
        }
        var of = new Vec2(other.Foot.X, other.Foot.Y);
        double ox = X(of), oy = Y(of);
        bool going = _stepping;
        double wx = going ? 0.3 * ox + vx * period / (e - 1) : 0.5 * ox, wy = going ? -side * SideOffset : 0.5 * oy;
        double px = x0 + 2.0 * (x0 - wx), py = y0 + 2.0 * (y0 - wy);
        double lo = Math.Min(0, oy) - _p.Sole.Y, hi = Math.Max(0, oy) + _p.Sole.Y;
        py = MathUtil.Clamp(py, lo, hi);
        double along = Math.Abs(oy) > 1e-6 ? MathUtil.Clamp(py / oy, 0, 1) * ox : 0;
        return World(MathUtil.Clamp(px, along - _p.Sole.X, along + _p.Sole.X), py);
    }

    private bool _stepping;

    private bool NeedsStep(Mat3 r) => _stepping = WantsStep();

    private bool WantsStep()
    {
        if (_vel.Length > 0.01 || Math.Abs(_turn) > 0.02) return true;
        var body = new Vec2(Position.X, Position.Y);
        if (_p.Balancing)
        {
            // stands on both soles as long as the point it would fall to is between them
            Vec2 xi = Capture();
            Vec2 mid = new((_legs[0].Foot.X + _legs[1].Foot.X) / 2, (_legs[0].Foot.Y + _legs[1].Foot.Y) / 2);
            double c = Math.Cos(_yaw), s = Math.Sin(_yaw), dx = xi.X - mid.X, dy = xi.Y - mid.Y;
            double x = c * dx + s * dy, y = -s * dx + c * dy;
            if (Math.Abs(x) > 0.8 * _p.Sole.X || Math.Abs(y) > 0.95 * _p.Legs[0].Home.Y) return true;
            // and the feet are side by side
            double fx = c * (_legs[1].Foot.X - _legs[0].Foot.X) + s * (_legs[1].Foot.Y - _legs[0].Foot.Y);
            double fy = s * (_legs[1].Foot.X - _legs[0].Foot.X) - c * (_legs[1].Foot.Y - _legs[0].Foot.Y);
            double turn = Math.Max(Math.Abs(WrapAngle(_legs[0].Yaw - _yaw)), Math.Abs(WrapAngle(_legs[1].Yaw - _yaw)));
            return Math.Abs(fx) > 0.02 || Math.Abs(fy - 2 * _p.Legs[0].Home.Y) > 0.03 || turn > 0.15;
        }
        for (int i = 0; i < _legs.Length; i++)
        {
            Vec2 h = Home(i, body, _yaw);
            double off = MathUtil.Hypot(_legs[i].Foot.X - h.X, _legs[i].Foot.Y - h.Y);
            if (off > 0.035) { _next = _p.Legs[i].Group; return true; }
        }
        return false;
    }

    private double Omega => Math.Sqrt(G / Math.Max(0.08, Position.Z - _ground));

    /// <summary>The capture point: where a foot would have to be for the body to come to rest over it.</summary>
    private Vec2 Capture() => new(Position.X + Velocity.X / Omega, Position.Y + Velocity.Y / Omega);

    /// <summary>Chooses where the swinging feet of <paramref name="group"/> come down.</summary>
    private void Aim(int group)
    {
        double left = Math.Max(0, _swing - _phaseT);
        for (int i = 0; i < _legs.Length; i++)
        {
            if (_p.Legs[i].Group != group) continue;
            Leg l = _legs[i];
            Vec2 want;
            if (_p.Balancing)
            {
                Leg st = _legs[1 - i];
                double w = Omega, period = _p.SwingTime + _p.DoubleTime, e = Math.Exp(w * period), side = _p.Legs[i].Home.Y > 0 ? 1 : -1;
                Vec2 xi = Capture();
                double grow = Math.Exp(w * left), width = 2 * Math.Abs(_p.Legs[i].Home.Y);
                var pred = new Vec2(st.Foot.X + (xi.X - st.Foot.X) * grow, st.Foot.Y + (xi.Y - st.Foot.Y) * grow);
                double c = Math.Cos(_yaw), s = Math.Sin(_yaw);
                double vx = c * _vel.X + s * _vel.Y, vy = -s * _vel.X + c * _vel.Y;
                double bx = vx * period / (e - 1), by = vy * period / (e - 1) - side * width / (1 + e);
                want = new Vec2(pred.X - (c * bx - s * by), pred.Y - (s * bx + c * by));
                // the feet do not cross, and the leg reaches only so far from the standing one
                double dx = want.X - st.Foot.X, dy = want.Y - st.Foot.Y;
                double fx = MathUtil.Clamp(c * dx + s * dy, -0.24, 0.24), fy = side * MathUtil.Clamp(side * (-s * dx + c * dy), 0.75 * width, 0.28);
                want = new Vec2(st.Foot.X + c * fx - s * fy, st.Foot.Y + s * fx + c * fy);
            }
            else
            {
                // over its place at the middle of the next stance
                double ahead = left + 0.5 * (_p.SwingTime + 2 * _p.DoubleTime);
                Vec2 b = new Vec2(Position.X, Position.Y) + _vel * ahead;
                want = Home(i, b, Attitude.Yaw + _turn * ahead);
            }
            l.To = Foothold(want, l.From);
        }
    }

    /// <summary>The ground at <paramref name="want"/>, or the nearest place back toward where the foot was that is
    /// neither a wall, too high nor too deep.</summary>
    private Vec3 Foothold(Vec2 want, Vec3 from)
    {
        for (int k = 0; k <= 4; k++)
        {
            double u = 1 - 0.25 * k;
            double x = from.X + (want.X - from.X) * u, y = from.Y + (want.Y - from.Y) * u;
            if (GroundBelow(x, y, Position.Z) is double z && z - _ground < 1.3 * _p.Climb && _ground - z < 1.8 * _p.Climb) return new Vec3(x, y, z);
        }
        return from;
    }

    /// <summary>Pushes the body toward its pose with the standing feet.</summary>
    private void Support(Mat3 r, Vec3 wW)
    {
        double m = _p.BodyMass, sum = 0;
        int stands = 0, n = 0;
        // plane through the standing feet: a hexapod's body follows a slope
        double sx = 0, sy = 0, sxx = 0, syy = 0, sxz = 0, syz = 0, sz = 0;
        double c = Math.Cos(_yaw), s = Math.Sin(_yaw);
        for (int i = 0; i < _legs.Length; i++)
        {
            Leg l = _legs[i];
            if (!l.Stands) continue;
            Vec3 hip = Position + r * (_p.Legs[i].Hip - _p.CentreOfMass);
            if ((l.Foot - hip).Length > 1.12 * _p.Reach)
            {
                // out of reach: that foot carries nothing until its next step
                if (_swinging < 0) _next = _p.Legs[i].Group;
                Slips++;
                l.Stands = false;
                l.Foot = Position + r * (new Vec3(_p.Legs[i].Home.X, _p.Legs[i].Home.Y, -0.8 * _p.Stand) - _p.CentreOfMass);
                continue;
            }
            stands++;
            sum += l.Foot.Z;
            double dx = l.Foot.X - Position.X, dy = l.Foot.Y - Position.Y, fx = c * dx + s * dy, fy = -s * dx + c * dy;
            sx += fx; sy += fy; sz += l.Foot.Z; sxx += fx * fx; syy += fy * fy; sxz += fx * l.Foot.Z; syz += fy * l.Foot.Z;
            if (_p.Sole.X > 0)
            {
                double cy = Math.Cos(l.Yaw), sy2 = Math.Sin(l.Yaw);
                for (int a = -1; a <= 1; a += 2)
                    for (int b = -1; b <= 1; b += 2)
                    {
                        double ox = a * _p.Sole.X, oy = b * _p.Sole.Y;
                        Contact(n++, i, l.Foot + new Vec3(cy * ox - sy2 * oy, sy2 * ox + cy * oy, 0), l.Normal, _p.Strength / 2);
                    }
            }
            else Contact(n++, i, l.Foot, l.Normal, _p.Strength);
        }
        _share.Count = n;
        if (stands == 0) return;
        double mean = sum / stands;
        _ground += MathUtil.Clamp(mean - _ground, -0.4 * Dt, 0.4 * Dt);
        _height += MathUtil.Clamp(_p.Stand - _height, -0.15 * Dt, 0.15 * Dt);

        double pitch = 0, roll = 0;
        if (!_p.Balancing && stands >= 3)
        {
            double mx = sx / stands, my = sy / stands, mz = sz / stands;
            pitch = -MathUtil.Clamp((sxz / stands - mx * mz) / Math.Max(1e-4, sxx / stands - mx * mx), -0.45, 0.45);
            roll = MathUtil.Clamp((syz / stands - my * mz) / Math.Max(1e-4, syy / stands - my * my), -0.45, 0.45);
        }
        if (Input.SitUp && _vel.Length < 0.02) pitch -= 0.3; // looks up over an obstacle
        Quat want = Quat.FromAxisAngle(Vec3.UnitZ, _yaw) * Quat.FromAxisAngle(Vec3.UnitY, Math.Atan(pitch)) * Quat.FromAxisAngle(Vec3.UnitX, Math.Atan(roll));
        Quat qe = want * new Quat(Attitude.W, -Attitude.X, -Attitude.Y, -Attitude.Z);
        Vec3 err = new Vec3(qe.X, qe.Y, qe.Z) * (qe.W < 0 ? -2 : 2);

        var pos = new Vec2(_goal.X - Position.X, _goal.Y - Position.Y);
        double com = _p.CentreOfMass.Z;
        Vec3 acc = new(20 * pos.X + 9 * (_vel.X - Velocity.X), 20 * pos.Y + 9 * (_vel.Y - Velocity.Y),
            220 * (_ground + _height + com - Position.Z) - 28 * Velocity.Z);
        acc = new Vec3(MathUtil.Clamp(acc.X, -4, 4), MathUtil.Clamp(acc.Y, -4, 4), MathUtil.Clamp(acc.Z, -7, 9));
        if (_p.Balancing)
        {
            // an inverted pendulum: pushing at a point accelerates it straight away from there
            Vec2 cop = PushPoint();
            double w2 = Omega * Omega;
            acc = new Vec3(w2 * (Position.X - cop.X), w2 * (Position.Y - cop.Y), acc.Z);
        }
        Vec3 i0 = _p.Inertia;
        double iMax = Math.Max(i0.X, Math.Max(i0.Y, i0.Z));
        Vec3 torque = (err * 180 + (new Vec3(0, 0, _turn) - wW) * 26) * iMax;
        _share.Solve(Position, new Vec3(acc.X, acc.Y, acc.Z + G) * m, torque, _p.Balancing ? 0.2 : 0.5, 0.12);
        for (int k = 0; k < n; k++)
        {
            Vec3 f = _share.Force[k], nn = _share.Normal[k];
            Leg l = _legs[_owner[k]];
            double grip = Materials.Grip(Terrain.MaterialAt(l.Foot.X, l.Foot.Y));
            if (grip < 1)
            {
                // the firmware does not know the floor is slick: what it pushes sideways slides the foot away
                double fn = Vec3.Dot(f, nn), lim = grip * _p.Friction * fn;
                Vec3 ft = f - nn * fn;
                double fl = ft.Length;
                if (fl > lim && fl > 1e-9)
                {
                    f = nn * fn + ft * (lim / fl);
                    l.Foot -= ft * ((fl - lim) / fl * 0.05 * Dt / Math.Max(0.2, fn / (m * G)) / Math.Max(1, n / stands));
                    Slips++;
                }
            }
            Push(_share.At[k], f);
        }
    }

    private void Contact(int slot, int leg, Vec3 at, Vec3 normal, double max)
    {
        // keep the warm start only while the slot is still the same leg
        if (_owner[slot] != leg) { _owner[slot] = leg; _share.Force[slot] = Vec3.Zero; }
        _share.At[slot] = at;
        _share.Normal[slot] = normal;
        _share.Max[slot] = max;
    }
}
