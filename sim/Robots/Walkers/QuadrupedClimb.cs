using System;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;

namespace LeftBelow.Sim.Robots.Walkers;

/// <summary>
/// Climbing onto what is too high for a step: told to rear up and to go on, it does the moves of <see cref="ClimbMoves"/>. They are
/// only a plan for the body and the feet. What carries it is the same as ever: every standing foot pushes, no harder than the
/// leg is strong and within the friction of what it stands on (<see cref="ForceShare"/> shares out what the plan asks for), and
/// body and knees bump into the edge. If that is not enough it slides back or falls.
/// </summary>
public sealed partial class Quadruped
{
    private ClimbMoves? _climb;
    private int _move;
    private double _moveT, _climbYaw, _climbGround, _climbHigh, _climbLate;
    private Vec2 _edge, _climbDir;
    private Vec3 _bodyFrom, _bodyTo;
    private double _pitchFrom, _pitchTo;
    private readonly ForceShare _hold = new(4, 1);

    /// <summary>It is climbing up on something, and which move it is at (0: sitting down).</summary>
    public bool Clambering => _climb is not null;
    public int ClimbMove => _move;
    /// <summary>How far the body is from where the plan wants it [m].</summary>
    public double ClimbOff { get; private set; }
    /// <summary>(Pushing off takes all that the motors have.)</summary>
    public double Strain => _leap == LeapStage.Push ? 12 : Clambering ? 1.5 : 1;
    /// <summary>Times it got up, and times it gave up on the way.</summary>
    public int ClimbsDone { get; private set; }
    public int ClimbsFailed { get; private set; }

    /// <summary>Front feet up, to look over something. (Told to go on as well, it goes on, and up on what it comes to.)</summary>
    private bool Rear => Input.RearUp && (Input.Velocity.X <= 0.01 || Params.MostRise <= 0);

    /// <summary>Whether a block that it can get up on is right before it: begins if so.</summary>
    private bool ClimbBegins()
    {
        QuadrupedParams P = Params;
        if (P.MostRise <= 0 || !Input.RearUp || Input.Velocity.X <= 0.01 || _rearing) { _backOff = _climbWaits = false; return false; }
        bool stands = Standing == 4 && _gaitLeg < 0 && _trotPair < 0;
        if (_backOff && _terrain.RayFirm(Position, Mat3.FromQuat(Attitude) * Vec3.UnitX, 0.47) is not null) return false;
        _backOff = false;
        if (_time - _climbLooked < 0.03 && !(stands && _climbWaits)) return false;
        _climbWaits = false;
        _climbLooked = _time;
        double c = Math.Cos(Attitude.Yaw), s = Math.Sin(Attitude.Yaw), g = GroundUnder();
        var f = new Vec3(c, s, 0);
        var o = new Vec3(Position.X, Position.Y, g + 0.06);
        bool leap = Input.Bold && P.LegQuick > 0;
        if (_terrain.RayFirm(o, f, leap ? P.LeapFrom : P.ClimbFrom) is not { } hit || Math.Abs(hit.Normal.Z) > 0.3) return DropBegins(g, stands);
        var n = new Vec3(hit.Normal.X, hit.Normal.Y, 0).Normalized();
        if (-Vec3.Dot(n, f) < 0.8) return false; // (it stands askew: it turns first, or the operator does)
        Vec3 at = o + f * hit.T, on = at - n * 0.06;
        double top = _terrain.TopAt(on.X, on.Y, g + P.MostRise + 0.3), high = top - g;
        if (high < P.CrawlClimb || high > (leap ? P.MostLeap : P.MostRise) + 0.005) return false;
        if (_terrain.RayFirm(new Vec3(on.X, on.Y, top + 0.01), Vec3.UnitZ, 0.3) is not null) return false;
        (_edge, _climbDir, _climbGround, _climbHigh) = (new Vec2(at.X, at.Y), new Vec2(-n.X, -n.Y), g, high);
        _climbYaw = Math.Atan2(-n.Y, -n.X);
        double away = -((Position.X - at.X) * -n.X + (Position.Y - at.Y) * -n.Y);
        _climbSide = (Position.X - _edge.X) * -_climbDir.Y + (Position.Y - _edge.Y) * _climbDir.X;
        bool leaps = leap && LeapBegins(away, high, g);
        // (too near for a run at it, and too high to climb: some steps back)
        if (leap && !leaps && high > P.MostRise + 0.005 && away < 0.42) _backOff = true;
        if (!leaps && (away > P.ClimbFrom || high > P.MostRise + 0.005)) return false;
        if (!Ready(stands)) return false;
        if (leaps) return true;
        // the feet are set under it first, a hand's breadth from the face
        _leapPlan = new LeapPlan { Back = P.ClimbFrom - away };
        StartPlacing(true);
        return true;
    }

    /// <summary>Before an edge it cannot step down from: it leaps down.</summary>
    private bool DropBegins(double ground, bool stands)
    {
        if (Params.LegQuick <= 0 || Drop(ground) is not var (away, high, yaw)) return false;
        (_climbYaw, _climbDir, _climbGround, _climbHigh, _climbSide) = (yaw, new Vec2(Math.Cos(yaw), Math.Sin(yaw)), ground, high, 0);
        _edge = new Vec2(Position.X, Position.Y) + _climbDir * away;
        return LeapBegins(away, high, ground) && Ready(stands);
    }

    /// <summary>First it comes to a stand; true when it does stand.</summary>
    private bool Ready(bool stands)
    {
        _climbWaits = !stands;
        if (!stands)
        {
            _leap = LeapStage.None;
            return false;
        }
        (_bodyTo, _pitchTo) = (Position, 0);
        Gait = WalkerGait.Crawl;
        ResetSpine();
        Passing = PassageState.Clear;
        Array.Clear(_hold.Force);
        return true;
    }

    /// <summary>A place <paramref name="along"/> past the face and <paramref name="left"/> of the middle.</summary>
    private Vec2 Past(double along, double left) => _edge + _climbDir * along + new Vec2(-_climbDir.Y, _climbDir.X) * (left + _climbSide);
    private bool _backOff, _climbWaits;
    private double _climbSide, _climbLooked = double.NegativeInfinity;

    private void Begin(int move)
    {
        ClimbMoves c = _climb!;
        QuadrupedParams P = Params;
        (_move, _moveT, _climbLate) = (move, 0, 0);
        (_bodyFrom, _pitchFrom) = (_bodyTo, _pitchTo);
        double lean = move == 4 ? -c.Lean : move == 5 ? c.Lean : 0;
        double wide = P.Hip.Y + P.Splay;
        if (move < ClimbMoves.Moves)
        {
            Vec2 b = Past(c.X[move], lean);
            (_bodyTo, _pitchTo) = (new Vec3(b.X, b.Y, _climbGround + c.Z[move]), c.Pitch[move]);
        }
        else
        {
            // the front feet go on to where they belong, so that it does not tip over them
            Vec2 b = Past(c.Hind + Fore / 2, 0);
            (_bodyTo, _pitchTo) = (new Vec3(b.X, b.Y, _climbGround + _climbHigh + P.StandHeight - P.Hip.Z), 0);
        }
        switch (move)
        {
            case 1: Reach(0, Past(c.FrontFirst, wide)); Reach(1, Past(c.FrontFirst, -wide)); break;
            case 3: Reach(0, Past(c.FrontThen, wide)); break;
            case 4: Reach(2, Past(c.Hind, wide)); break;
            case 5: Reach(3, Past(c.Hind, -wide)); break;
            case ClimbMoves.Moves: Reach(0, Past(c.Hind + Fore, wide)); break;
        }
    }

    private void Reach(int leg, Vec2 to)
    {
        QuadrupedLeg l = Legs[leg];
        l.SwingTo = new Vec3(to.X, to.Y, _terrain.TopAt(to.X, to.Y, _climbGround + _climbHigh + 0.3));
        l.SwingFace = null;
        l.Replacing = false;
        Lift(l);
    }

    /// <summary>From the hind feet to the front ones when it stands on top [m].</summary>
    private double Fore => 1.7 * Params.Hip.X;

    private double MoveTime => _move < ClimbMoves.Moves ? _climb!.Time[_move] : 0.5;

    /// <summary>The firmware's part while it climbs: which move, and the feet that are on their way.</summary>
    private void Climb()
    {
        ClimbMoves c = _climb!;
        _moveT += Dt;
        double T = MoveTime;
        // (the second front foot goes when the first is there)
        bool both = _move is 3 or ClimbMoves.Moves;
        double step = _move == 3 ? T / 2 : _move == ClimbMoves.Moves ? 0.14 : T;
        if (both && _moveT >= step && _moveT - Dt < step) Reach(1, Past(_move == 3 ? c.FrontThen : c.Hind + Fore, -Params.Hip.Y - Params.Splay));
        bool waits = false;
        for (int i = 0; i < 4; i++)
        {
            QuadrupedLeg l = Legs[i];
            if (l.Phase == LegPhase.Free)
            {
                // it has slid off: it reaches for where it was to be, or for the ground under it
                Vec3 hip = Position + Mat3.FromQuat(Attitude) * l.Hip;
                bool up = i < 2 ? _move >= 1 : _move > 4 || _move == 4 && i == 2;
                if (up) Reach(i, new Vec2(l.SwingTo.X, l.SwingTo.Y));
                else { l.SwingTo = new Vec3(hip.X, hip.Y, _climbGround); l.SwingFace = null; Lift(l); }
            }
            if (l.Phase != LegPhase.Swing) continue;
            Arc(l, MathUtil.Clamp((_time - l.SwingStart) / step, 0, 1));
            double done = (_time - l.SwingStart) / step;
            if (done < 0.6) { waits = true; continue; }
            Vec3 off = l.SwingTo - l.Foot;
            Probe(l.Foot - new Vec3(0, 0, 0.006), out double depth, out Vec3 n);
            if (depth > 0 && n.Z > 0.6 && (done >= 1 || Math.Abs(off.Z) < 0.01 && new Vec2(off.X, off.Y).Length < 0.03)) { Touchdown(l, l.Foot); continue; }
            waits = true;
        }
        if (_moveT < T) return;
        if (waits)
        {
            if ((_climbLate += Dt) > 0.8) GiveUp();
            return;
        }
        if (_move < ClimbMoves.Moves) { Begin(_move + 1); return; }
        // it is up: the gait goes on from here
        _climb = null;
        ClimbsDone++;
        Settle();
    }

    private void GiveUp()
    {
        _climb = null;
        ClimbsFailed++;
        Settle();
    }

    private void Settle()
    {
        int walked = Steps;
        ResetFirmware(new Vec2(Position.X, Position.Y), Attitude.Yaw);
        (_mpcT, _mpcFeet) = (double.NegativeInfinity, -1);
        Steps = walked;
    }

    /// <summary>Up before the face, over the edge, and down on it.</summary>
    private void Arc(QuadrupedLeg l, double u)
    {
        Vec3 a = l.SwingFrom, b = l.SwingTo;
        double over = Math.Max(a.Z, b.Z) + 0.035;
        double Past1(Vec3 p) => (p.X - _edge.X) * _climbDir.X + (p.Y - _edge.Y) * _climbDir.Y;
        double pa = Past1(a), pb = Past1(b);
        // (up as far as the edge it keeps before the face)
        double hold = pa > -0.02 ? pa : Math.Max(pa, -0.05);
        double k1 = Smooth(MathUtil.Clamp(u / 0.5, 0, 1)), k2 = Smooth(MathUtil.Clamp((u - 0.4) / 0.4, 0, 1)), k3 = Smooth(MathUtil.Clamp((u - 0.75) / 0.25, 0, 1));
        double p = pa + (hold - pa) * k1 + (pb - hold) * k2, z = a.Z + (over - a.Z) * k1 + (b.Z - over) * k3;
        double sa = (a.X - _edge.X) * -_climbDir.Y + (a.Y - _edge.Y) * _climbDir.X, sb = (b.X - _edge.X) * -_climbDir.Y + (b.Y - _edge.Y) * _climbDir.X;
        Vec2 at = _edge + _climbDir * p + new Vec2(-_climbDir.Y, _climbDir.X) * (sa + (sb - sa) * u);
        l.Foot = new Vec3(at.X, at.Y, z);
    }

    /// <summary>Where the body is to be now.</summary>
    private void ClimbTarget(out Vec3 target, out Quat qt)
    {
        double k = Smooth(MathUtil.Clamp(_moveT / MoveTime, 0, 1));
        target = _bodyFrom + (_bodyTo - _bodyFrom) * k;
        qt = Quat.FromAxisAngle(Vec3.UnitZ, _climbYaw) * Quat.FromAxisAngle(Vec3.UnitY, -(_pitchFrom + (_pitchTo - _pitchFrom) * k));
        _rise = target.Z;
    }

    /// <summary>What the plan asks of the standing feet, as far as they can give it.</summary>
    private bool ClimbForces(Vec3 wWorld, Vec3 target, Quat qt)
    {
        QuadrupedParams P = Params;
        ClimbOff = (target - Position).Length;
        Vec3 a = (target - Position) * 140 + ((Leaping ? _vRef : _vTarget) - Velocity) * 22;
        double most = _leap == LeapStage.Land ? 30 : 14;
        if (a.Length > most) a *= most / a.Length;
        Vec3 spin = Vec3.Zero, turn = Vec3.Zero;
        if (Leaping)
        {
            a += _aRef;
            spin = Mat3.FromQuat(qt) * new Vec3(0, -_wRef, 0);
            turn = Mat3.FromQuat(qt) * new Vec3(0, -_wwRef, 0);
        }
        Vec3 f = (a + new Vec3(0, 0, G)) * P.BodyMass;
        Quat qe = qt * Attitude.Conjugate();
        Vec3 err = new Vec3(qe.X, qe.Y, qe.Z) * (qe.W < 0 ? -2 : 2), t = (err * 220 + (spin - wWorld) * 28 + turn) * _inertia.Y;
        int n = 0;
        for (int i = 0; i < 4; i++)
        {
            QuadrupedLeg l = Legs[i];
            if (l.Phase != LegPhase.Stance) { _mpcForce[i] = Vec3.Zero; continue; }
            _hold.At[n] = l.Foot;
            _hold.Normal[n] = l.On >= 0 ? _props!.NormalAt(l.On, l.Foot) : GroundNormal(l.Foot);
            _hold.Force[n] = _mpcForce[i];
            _hold.Max[n] = (l.Foot - (Position + Mat3.FromQuat(Attitude) * l.Hip)).Length > 1.02 * P.MaxReach ? 0 : P.Strength;
            n++;
        }
        _hold.Count = n;
        if (n == 0) return false;
        _hold.Friction = 0.9 * P.Friction;
        _hold.Solve(Position, f, t, 1, 0.12, Leaping ? 80 : 25);
        n = 0;
        for (int i = 0; i < 4; i++) if (Legs[i].Phase == LegPhase.Stance) _mpcForce[i] = _hold.Force[n++];
        return true;
    }
}
