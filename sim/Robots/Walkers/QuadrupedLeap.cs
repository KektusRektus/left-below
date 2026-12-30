using System;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Robots.Walkers;

/// <summary>
/// A leap planned beforehand: how far the body moves back and crouches [m], how fast it leaves the ground, forward and up
/// [m/s], how long the push and the flight take [s], the force of the push [N] and how far behind the middle of the body its feet stand [m].
/// </summary>
public readonly record struct LeapPlan(double Back, double Forward, double Up, double Push, double Flight, double Force, double Behind)
{
    /// <summary>
    /// Finds the leap that takes the least force: the body is pushed evenly from its crouch to nearly straight legs, flies as anything thrown does,
    /// and on the way neither the nose nor the tucked feet may touch the edge. Null if the legs are not strong or not
    /// quick enough, or would slip.
    /// </summary>
    /// <param name="away">From the middle of the body to the face [m].</param>
    /// <param name="high">Height of the block over the feet [m]; below zero for a drop, which begins at the face.</param>
    /// <param name="room">Free height over the ground [m].</param>
    public static LeapPlan? For(QuadrupedParams p, double away, double high, double room)
    {
        LeapPlan? best = null;
        double low = p.LeapCrouch - p.Hip.Z, over = Math.Max(high, 0) + p.MinReach - p.Hip.Z + 0.03, nose = p.BodySize.X / 2 + 0.01, most = 0.96 * p.MaxReach;
        for (double hips = p.LeapStretch; hips > p.LeapStretch - 0.05; hips -= 0.015)
            for (double back = 0; back <= 0.121; back += 0.02)
                for (double up = 1.0; up <= p.LegQuick; up += 0.05)
                {
                    double off = hips - p.Hip.Z, stroke = off - low, push = 2 * stroke / up, top = off + up * up / (2 * G);
                    if (top < over || top + 0.06 > room) continue;
                    for (double on = 0.2; on <= 2.4; on += 0.1)
                    {
                        if (Math.Sqrt(up * up + on * on) > p.LegQuick) break;
                        double force = p.BodyMass * Math.Sqrt(Math.Pow(up / push + G, 2) + Math.Pow(on / push, 2)), slant = on / push / (up / push + G);
                        if (slant > 0.8 * p.Friction || force > 0.8 * 4 * p.Strength) continue;
                        if (best is { } b && b.Force <= force) continue;
                        // the feet have to reach the ground until the end of the push, the front ones under a raised nose too
                        double behind = Under(low, off, slant, on * push / 2);
                        if (high < 0 && away + back + behind < p.Hip.X + 0.025) continue; // (its feet stand on top)
                        double last = behind + on * push / 2, front = hips + Nose * p.Hip.X;
                        if (front * front + last * last + p.Splay * p.Splay > most * most) continue;
                        // the body from the start of the push: where its nose and its hind feet pass the edge
                        double x0 = -away - back + on * push / 2, t1 = (-nose - x0) / on, t2 = (p.Hip.X + 0.04 - x0) / on;
                        double Height(double t) => t < 0 ? 0 : off + up * t - G * t * t / 2;
                        if (high >= 0 && Height(t1) < over || Height(t2) < over) continue;
                        double lands = (up + Math.Sqrt(up * up + 2 * G * Math.Max(0, off - high - p.StandHeight + p.Hip.Z))) / G;
                        best = new(back, on, up, push, high < 0 ? lands : t2, force, behind);
                    }
                }
        return best;
    }

    /// <summary>How far behind the middle of the body the feet stand in the crouch, so that the push goes through it all the way (from
    /// the heights of the body and the slant of the push).</summary>
    private static double Under(double low, double off, double slant, double way) => (low * slant + off * slant - way) / 2;

    /// <summary>How far nose up it takes off [rad].</summary>
    internal const double Nose = 0.12;
    private const double G = 9.81;
}

/// <summary>
/// Leaping up on a block: told to run, to rear up and to go on at once. A plan is made from the height of the edge
/// (<see cref="LeapPlan"/>); all four legs push it through, the body then flies on its own, the feet tucked up, and they are put down
/// again as soon as they are past the edge. Nothing helps it in the air.
/// </summary>
public sealed partial class Quadruped
{
    private enum LeapStage { None, Place, Crouch, Push, Flight, Land }
    private LeapStage _leap;
    private LeapPlan _leapPlan;
    private double _leapT;
    private Vec3 _leapFrom, _vRef, _aRef;
    private Vec3 _leapV, _leapStart, _leapAt;
    private double _wRef, _wwRef;

    /// <summary>It is leaping (from the crouch to standing again).</summary>
    public bool Leaping => _leap != LeapStage.None;
    private bool Setting => _leap == LeapStage.Place;
    public bool InFlight => _leap == LeapStage.Flight;
    public int Leaps { get; private set; }
    public LeapPlan Leap => _leapPlan;

    private bool LeapBegins(double away, double high, double ground)
    {
        QuadrupedParams P = Params;
        // the way up has to be free, and there has to be somewhere to land
        double room = double.PositiveInfinity;
        double from0 = high < 0 ? 0.2 : 0.05, to = high < 0 ? 0.65 : 0.45;
        for (double d = -away; d < to; d += 0.08)
        {
            Vec2 at = Past(d, 0);
            double from = d < 0 || high < 0 ? ground + P.RideHeight + 0.05 : ground + high + 0.02;
            if (_terrain.RayFirm(new Vec3(at.X, at.Y, from), Vec3.UnitZ, 1.2) is { } h) room = Math.Min(room, from + h.T - ground);
            if (d < from0) continue;
            foreach (double side in new[] { -P.Hip.Y - P.Splay, 0, P.Hip.Y + P.Splay })
            {
                Vec2 on = Past(d, side);
                if (Math.Abs(_terrain.TopAt(on.X, on.Y, ground + Math.Max(high, 0) + 0.3) - ground - high) > 0.035) return false;
            }
        }
        if (LeapPlan.For(P, away, high, room) is not { } plan) return false;
        _leapPlan = plan;
        StartPlacing(false);
        return true;
    }

    private void StartPlacing(bool toClimb) =>
        (_leap, _leapT, _leapFrom, _leapStart, _placing, _leapPlaced, _toClimb) = (LeapStage.Place, 0, Position, Position, -1, 0, toClimb);
    private bool _toClimb;

    /// <summary>Where a foot has to stand so that the push goes through the middle of the body.</summary>
    private Vec2 PushFrom(QuadrupedLeg l)
    {
        QuadrupedParams P = Params;
        LeapPlan p = _leapPlan;
        double along = (_leapStart.X - _edge.X) * _climbDir.X + (_leapStart.Y - _edge.Y) * _climbDir.Y;
        return Past(along - p.Back - p.Behind + (l.Front ? P.Hip.X : -P.Hip.X), l.Side * (P.Hip.Y + P.Splay));
    }

    /// <summary>Before it crouches the feet that stand badly are set right, one after the other.</summary>
    private void PlaceFeet()
    {
        const double step = 0.11;
        if (_placing >= 0)
        {
            QuadrupedLeg l = Legs[_placing];
            double u = MathUtil.Clamp((_time - l.SwingStart) / step, 0, 1);
            Vec3 at = l.SwingFrom + (l.SwingTo - l.SwingFrom) * Smooth(u);
            l.Foot = at + new Vec3(0, 0, 0.03 * Math.Sin(Math.PI * u));
            if (u < 1) return;
            Touchdown(l, l.SwingTo);
            (_placing, _leapT) = (-1, 0);
        }
        if (_leapT < 0.06 || ClimbOff > 0.02 && _leapT < 0.4) return;
        double worst = 0.02;
        for (int k = 0; k < 4; k++)
        {
            // (the hind ones first: the body sits back over them)
            int i = (k + 2) % 4;
            if (k == 2 && _placing >= 0) break;
            QuadrupedLeg l = Legs[i];
            Vec2 want = PushFrom(l);
            double off = l.Phase == LegPhase.Free ? 1 : new Vec2(l.Foot.X - want.X, l.Foot.Y - want.Y).Length;
            if (off > worst) (worst, _placing) = (off, i);
        }
        if (_placing < 0 || _leapPlaced++ > 7)
        {
            if (_toClimb)
            {
                (_leap, _bodyTo, _pitchTo) = (LeapStage.None, TargetPosition, 0);
                _climb = ClimbMoves.For(Params.Climbs, _climbHigh);
                Begin(0);
                return;
            }
            (_leap, _leapT, _placing) = (LeapStage.Crouch, 0, -1);
            _leapFrom = Position;
            _leapAt = _leapStart - new Vec3(_climbDir.X, _climbDir.Y, 0) * _leapPlan.Back;
            return;
        }
        Vec2 to = PushFrom(Legs[_placing]);
        Legs[_placing].SwingTo = new Vec3(to.X, to.Y, _terrain.TopAt(to.X, to.Y, _climbGround + 0.05));
        Legs[_placing].SwingFace = null;
        Legs[_placing].Replacing = false;
        Lift(Legs[_placing]);
    }
    private int _placing = -1, _leapPlaced;

    /// <summary>How far ahead the ground ends in a drop it can leap down (more than a step, no more than it leaps up), measured from the
    /// middle of the body, and how deep that is [m] and which way the edge faces [rad]; null if there is none.</summary>
    private (double Away, double High, double Yaw)? Drop(double ground)
    {
        double yaw = Attitude.Yaw, c = Math.Cos(yaw), s = Math.Sin(yaw);
        double End(double side)
        {
            for (double d = 0.06; d < 0.36; d += 0.01)
                if (_terrain.TopAt(Position.X + c * d - s * side, Position.Y + s * d + c * side, ground + 0.3) < ground - Params.CrawlClimb) return d;
            return double.NaN;
        }
        double left = End(0.08), right = End(-0.08), mid = End(0);
        if (double.IsNaN(left + right + mid)) return null;
        double turn = Math.Atan2(right - left, 0.16), beyond = mid + 0.25;
        if (Math.Abs(turn) > 0.5) return null;
        double low = _terrain.TopAt(Position.X + c * beyond, Position.Y + s * beyond, ground + 0.3) - ground;
        return low < -Params.MostLeap - 0.005 ? null : (mid * Math.Cos(turn), low, yaw + turn);
    }

    private const double CrouchTime = 0.28;

    /// <summary>The firmware's part of a leap: which stage, and the feet in the air.</summary>
    private void LeapOn()
    {
        QuadrupedParams P = Params;
        _leapT += Dt;
        Mat3 r = Mat3.FromQuat(Attitude);
        double Along(Vec3 p) => (p.X - _edge.X) * _climbDir.X + (p.Y - _edge.Y) * _climbDir.Y;
        switch (_leap)
        {
            case LeapStage.Place:
                PlaceFeet();
                break;
            case LeapStage.Crouch when _leapT >= CrouchTime + 0.05:
                (_leap, _leapT, _leapFrom) = (LeapStage.Push, 0, Position);
                _leapV = new Vec3(_climbDir.X * _leapPlan.Forward, _climbDir.Y * _leapPlan.Forward, _leapPlan.Up);
                break;
            case LeapStage.Push when Vec3.Dot(Velocity - _leapV, _leapV) >= 0 || _leapT >= 1.3 * _leapPlan.Push || Standing == 0:
                foreach (QuadrupedLeg l in Legs)
                {
                    l.SwingTo = l.Foot;
                    l.SwingFace = null;
                    l.Replacing = false;
                    Lift(l);
                }
                (_leap, _leapT) = (LeapStage.Flight, 0);
                Leaps++;
                break;
            case LeapStage.Flight:
            case LeapStage.Land:
                double top = _climbGround + _climbHigh;
                foreach (QuadrupedLeg l in Legs)
                {
                    if (l.Phase == LegPhase.Stance) continue;
                    if (l.Phase == LegPhase.Free) { l.SwingTo = l.Foot; Lift(l); }
                    Vec3 hip = Position + r * l.Hip, now = r.TransposeMultiply(l.Foot - hip);
                    // tucked up until it is past the edge; then down, and ahead by what the body still moves on
                    // (the front ones wait for the rear to be nearly over it: then all four come down at about the same time, the front ones
                    // far enough ahead to brake)
                    double lead = MathUtil.Clamp((l.Front ? 0.09 : 0.02) * (Velocity.X * _climbDir.X + Velocity.Y * _climbDir.Y), 0, 0.12);
                    bool past = Along(Position) > (l.Front ? P.Hip.X - 0.05 : P.Hip.X - 0.01) && Velocity.Z < 0.4;
                    Vec3 want = past ? new Vec3(lead, l.Side * P.Splay, -0.95 * P.MaxReach) : new Vec3(-0.02, l.Side * 0.03, -P.MinReach - 0.005);
                    Vec3 go = want - now;
                    double most = (past ? 1 : 1) * P.LegQuick * Dt;
                    if (go.Length > most) go *= most / go.Length;
                    l.Foot = hip + r * (now + go);
                    if (_leap == LeapStage.Flight && _leapT < 0.04) continue;
                    Probe(l.Foot, out double depth, out Vec3 n);
                    if (depth > 0 && n.Z > 0.6) { l.Foot += n * depth; Touchdown(l, l.Foot); }
                }
                if (_leap == LeapStage.Flight && Standing > 0)
                {
                    (_leap, _leapT, _leapFrom) = (LeapStage.Land, 0, Position);
                    _vRef = Velocity;
                }
                if (_leap == LeapStage.Land && _leapT > 0.35 && Standing == 4 && new Vec2(Velocity.X, Velocity.Y).Length < 0.25 || _leapT > 1.2)
                {
                    _leap = LeapStage.None;
                    if (Position.Z > top + 0.05) ClimbsDone++; else ClimbsFailed++;
                    Settle();
                }
                break;
        }
    }

    /// <summary>Where the body is to be now, how fast, and what it takes to go there.</summary>
    private void LeapTarget(out Vec3 target, out Quat qt)
    {
        QuadrupedParams P = Params;
        LeapPlan plan = _leapPlan;
        var on = new Vec3(_climbDir.X, _climbDir.Y, 0);
        double low = _climbGround + P.LeapCrouch - P.Hip.Z, pitch = 0;
        (_vRef, _aRef, _wRef, _wwRef) = (Vec3.Zero, Vec3.Zero, 0, 0);
        target = Position;
        switch (_leap)
        {
            case LeapStage.Place:
                // (over the feet that stay)
                target = new Vec3(_leapStart.X, _leapStart.Y, _climbGround + P.RideHeight - 0.02) - on * plan.Back;
                if (_placing >= 0)
                {
                    double cx = 0, cy = 0;
                    for (int i = 0; i < 4; i++) if (i != _placing) { cx += Legs[i].Foot.X / 3; cy += Legs[i].Foot.Y / 3; }
                    target = new Vec3(0.3 * target.X + 0.7 * cx, 0.3 * target.Y + 0.7 * cy, target.Z);
                }
                break;
            case LeapStage.Crouch:
                double k = Smooth(MathUtil.Clamp(_leapT / CrouchTime, 0, 1));
                target = _leapFrom + (new Vec3(_leapAt.X, _leapAt.Y, low) - _leapFrom) * k;
                pitch = LeapNose * k;
                break;
            case LeapStage.Push:
                double t = _leapT, u = MathUtil.Clamp(t / plan.Push, 0, 1);
                var v = on * plan.Forward + Vec3.UnitZ * plan.Up;
                _aRef = v * (1 / plan.Push);
                _vRef = _aRef * t;
                target = _leapFrom + _aRef * (t * t / 2);
                // it leaves nose up, turning just so fast that it comes down level
                double rate = -LeapNose / Math.Max(plan.Flight, 0.1);
                pitch = LeapNose + rate * plan.Push * u * u / 2;
                (_wRef, _wwRef) = (rate * u, rate / plan.Push);
                break;
            case LeapStage.Flight:
                _vRef = Velocity;
                pitch = LeapNose * MathUtil.Clamp(1 - _leapT / Math.Max(plan.Flight, 0.1), 0, 1);
                break;
            case LeapStage.Land:
                // over the feet that stand, and up on them
                double x = 0, y = 0;
                int n = 0;
                foreach (QuadrupedLeg l in Legs) if (l.Phase == LegPhase.Stance) { Vec3 h = Mat3.FromQuat(Attitude) * l.Hip; x += l.Foot.X - h.X; y += l.Foot.Y - h.Y; n++; }
                if (Legs[2].Phase != LegPhase.Stance && Legs[3].Phase != LegPhase.Stance)
                {
                    // (on its front feet alone it does not brake: the rear still has to come over the edge)
                    target = new Vec3(Position.X, Position.Y, Math.Min(Position.Z, _climbGround + _climbHigh + P.RideHeight));
                    _vRef = new Vec3(Velocity.X, Velocity.Y, 0);
                }
                else if (n > 0) target = new Vec3(x / n, y / n, _climbGround + _climbHigh + P.RideHeight);
                break;
        }
        qt = Quat.FromAxisAngle(Vec3.UnitZ, _climbYaw) * Quat.FromAxisAngle(Vec3.UnitY, -pitch);
        _rise = target.Z;
    }

    private const double LeapNose = LeapPlan.Nose;
}
