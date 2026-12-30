using System;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Robots.Walkers;

/// <summary>Firmware: the gaits (crawl, trot), sitting and rearing up, and the body pose they aim for.</summary>
public sealed partial class Quadruped
{
    private Vec2 _targetXY;
    private double _targetYaw;
    private int _gaitLeg = -1;
    private double _gaitT;
    private Vec2 _lean, _leanRate;
    private int _skipLeg = -1;
    private double _speed;
    private double _pitch;        // sitting: nose up about the hind hips [rad]
    private double _bodyPitch;    // following the feet (a step up, a box, a wall) [rad]
    private int _trotPair = -1;
    private double _trotT;
    private bool _rearing;
    private Vec3 _rearHit, _rearDir;
    private readonly Vec3[] _rearSpot = new Vec3[2];
    private Vec3? _rearFace;
    private Vec2 _vCmd;           // the walking speed asked for, eased [m/s]
    private Vec2 _vBody;          // the body's horizontal velocity, smoothed over a step [m/s]

    /// <summary>How far it sits up, 0..1.</summary>
    public double SitAmount => _pitch / Params.SitPitch;
    /// <summary>Rearing up against something (front feet on top of it or against its face).</summary>
    public bool Rearing => _rearing;
    public WalkerGait Gait { get; private set; }

    private void ResetFirmware(Vec2 spawn, double yaw)
    {
        _targetXY = spawn;
        _targetYaw = yaw;
        _climb = null;
        _leap = LeapStage.None;
        _gaitLeg = _skipLeg = _trotPair = -1;
        _lean = _leanRate = _vBody = _vCmd = new Vec2(0, 0);
        _speed = _pitch = _bodyPitch = 0;
        if (Gait == WalkerGait.Gallop) Gait = WalkerGait.Crawl;
        _rearing = false;
        _rightT = _rightOkT = 0;
        foreach (QuadrupedLeg l in Legs) l.Replacing = false;
        ResetMixer();
        ResetPassage();
    }

    private double _runDown;
    /// <summary>Faster than this it hardly turns while it brakes [m/s].</summary>
    private const double BrakeFirst = 3;

    private void GallopOn()
    {
        QuadrupedParams P = Params;
        bool on = WantsGallop();
        double want = on ? Math.Min(Input.Velocity.X, _runMost) : 0.9 * P.TrotMaxSpeed;
        double dv = want - _vCmd.X, acc = Hold(dv < 0 ? P.GallopBrake : P.GallopAccel) * Dt;
        _vCmd = new Vec2(_vCmd.X + MathUtil.Clamp(dv, -acc, acc), 0);
        // (a sharp turn at full speed would throw it over: the more it turns, the slower it runs, and the other way round)
        // (and what it holds the floor with goes either into the brakes or into the bend: from full speed it brakes first)
        double pull = Hold(P.GallopTurn) * (dv < -0.2 && _vCmd.X > BrakeFirst ? 0.25 : 1);
        double most = Math.Min(P.TrotMaxTurn, pull / Math.Max(0.1, _vCmd.X)), wz = MathUtil.Clamp(Input.TurnRate, -most, most);
        _targetYaw += wz * Dt;
        double yaw = Attitude.Yaw, dyaw = Math.Atan2(Math.Sin(_targetYaw - yaw), Math.Cos(_targetYaw - yaw));
        if (Math.Abs(dyaw) > 0.15) _targetYaw = yaw + Math.Sign(dyaw) * 0.15;
        if (!on && _vBody.Length < 1.15 * P.TrotMaxSpeed)
        {
            // down with what is in the air, and on in a trot
            foreach (QuadrupedLeg l in Legs) if (l.Phase == LegPhase.Swing && !l.Replacing) { SwingArc(l, 0.6 * (1 - P.StrideDuty) * P.Stride); }
            if (Standing < 4 && (_runDown += Dt) < 0.6) return;
            foreach (QuadrupedLeg l in Legs) l.Unloading = false;
            // (a foot that has nothing to stand on yet is for the crawl to put down)
            Gait = Standing < 4 ? WalkerGait.Crawl : WalkerGait.Trot;
            return;
        }
        _runDown = 0;
        Gallop(_vCmd.X, wz);
    }

    private bool Walking => Math.Abs(Input.Velocity.X) + Math.Abs(Input.Velocity.Y) > 1e-3 || Math.Abs(Input.TurnRate) > 1e-3;

    private void Walk()
    {
        QuadrupedParams P = Params;
        _vBody += (new Vec2(Velocity.X, Velocity.Y) - _vBody) * (Dt / 0.1);
        UpdateMixer();
        if (Gait == WalkerGait.Gallop)
        {
            // (running, a foot that has lost its hold is not waited for: it goes on with the next step)
            GallopOn();
            return;
        }
        // a lost foot is put back down first, one at a time, and the gait waits for it (after a step it has begun)
        if (ReplaceFreeLegs() && _gaitLeg < 0 && _trotPair < 0)
        {
            // (and it stands still meanwhile, on the hip springs: the trot's plan needs a pair to land on)
            if (_vBody.Length < CrawlFrom) Gait = WalkerGait.Crawl;
            _vCmd = new Vec2(0, 0);
            return;
        }
        // the gait changes only between steps; rearing is done in the crawl
        bool between = _gaitLeg < 0 && _trotPair < 0;
        if (between && Gait == WalkerGait.Trot && Standing == 4 && WantsGallop()) { StartGallop(); GallopOn(); return; }
        if (between && !(Gait == WalkerGait.Trot && _vBody.Length > CrawlFrom && Standing == 4)) Gait = Rear || Input.Force || _rearing || Climbing || Passing is not PassageState.Clear ? WalkerGait.Crawl : Input.Gait == WalkerGait.Auto ? MixedGait() : Input.Gait;
        if (Rear && !_rearing && between && _pitch <= 0) StartRear();
        if (!Rear) _rearing = false;
        // sitting up: only between steps, and no walking until it is back on its feet (rearing with nothing ahead
        // to put the front feet on is sitting up)
        bool sit = Input.SitUp || (Rear && !_rearing);
        if ((sit && between) || _pitch > 0)
        {
            double want = sit ? P.SitPitch : 0;
            _pitch = Math.Abs(want - _pitch) < P.SitRate * Dt ? want : _pitch + Math.Sign(want - _pitch) * P.SitRate * Dt;
            _leanRate += (_lean * -(8.0 * 8.0) - _leanRate * (2 * 8.0)) * Dt;
            _lean += _leanRate * Dt;
            _speed = 0;
            _vCmd = new Vec2(0, 0);
            return;
        }
        double vMax = Gait == WalkerGait.Trot ? P.TrotMaxSpeed : P.MaxSpeed;
        if (Gait == WalkerGait.Trot && (Climbing || Input.Force || Rear || Input.Gait == WalkerGait.Crawl)) vMax = P.MaxSpeed;
        double vx = MathUtil.Clamp(Input.Velocity.X, -vMax, vMax), vy = MathUtil.Clamp(Input.Velocity.Y, -vMax, vMax) * 0.6;
        double wMax = Gait == WalkerGait.Trot ? P.TrotMaxTurn : P.MaxTurn;
        double wz = MathUtil.Clamp(Input.TurnRate, -wMax, wMax);
        bool walking = Walking;
        if (_climbWaits) (vx, vy, wz, walking) = (0, 0, 0, false);
        if (_backOff) (vx, vy, wz) = (-0.7 * vMax, 0, 0);
        if (_rearing)
        {
            // walk up to what it rears against, then stand while the front feet go up
            double gap = Vec3.Dot(_rearHit - Nose, _rearDir);
            vx = gap > RearGap ? P.MaxSpeed : 0;
            vy = wz = 0;
            walking = gap > RearGap;
        }
        SteerPassage(ref vx, ref vy, ref wz, ref walking);
        if (Narrow)
        {
            Inch();
            return;
        }
        // trotting, it looks ahead as far as it needs to stop: a drop or a rise more than a step high there (or no
        // foothold at all) and it brakes now, rather than run over the edge with no foot to stop on
        if (Gait == WalkerGait.Trot && !_rearing && (vx != 0 || vy != 0) && EdgeAhead(new Vec2(vx, vy))) vx = vy = 0;
        if (!_rearing && !Climbing && !Input.Force) Halt(ref vx, ref vy);
        // speed changes are eased in (the feet are placed for the speed the body is about to have)
        Vec2 dv = new Vec2(vx, vy) - _vCmd;
        double acc = Hold(Accel) * Dt;
        if (dv.Length > acc) dv *= acc / dv.Length;
        _vCmd += dv;
        vx = _vCmd.X;
        vy = _vCmd.Y;
        // the target pose walks on but never runs more than 5 cm ahead of the body; stalled (no foothold ahead) it
        // still leans on as far as the feet allow, so it can shove something in its way until a foothold frees up
        if (_gaitLeg >= 0 || _trotPair >= 0 || walking)
        {
            // slow down smoothly as the standing feet near the end of their leash (instead of a hard stop there)
            double slack = MathUtil.Clamp((1 - Drift()) / 0.35, 0, 1);
            _speed += (slack - _speed) * Math.Min(1, Dt / 0.15);
            double c = Math.Cos(_targetYaw), s = Math.Sin(_targetYaw);
            _targetXY += new Vec2(c * vx - s * vy, s * vx + c * vy) * (Dt * _speed);
            _targetYaw += wz * Dt * _speed;
        }
        Vec2 ahead = _targetXY - new Vec2(Position.X, Position.Y);
        if (ahead.Length > 0.05) _targetXY = new Vec2(Position.X, Position.Y) + ahead * (0.05 / ahead.Length);
        double yaw = Attitude.Yaw, dyaw = Math.Atan2(Math.Sin(_targetYaw - yaw), Math.Cos(_targetYaw - yaw));
        if (Math.Abs(dyaw) > 0.1) _targetYaw = yaw + Math.Sign(dyaw) * 0.1;
        if (Gait == WalkerGait.Trot)
        {
            Trot(vx, vy, wz);
            return;
        }
        if (_off > Tipping && !_rearing)
        {
            // it is going over: whatever was asked for, the body goes back over the middle of its feet and they step
            // to where they stand best under it
            var mid = new Vec2(0, 0);
            int n = 0;
            foreach (QuadrupedLeg l in Legs) if (l.Phase == LegPhase.Stance) { mid += new Vec2(l.Foot.X, l.Foot.Y); n++; }
            Vec2 back = n > 0 ? mid * (1.0 / n) - new Vec2(Position.X, Position.Y) : new Vec2(0, 0);
            _targetXY = new Vec2(Position.X, Position.Y) + back * Math.Min(1, 0.05 / Math.Max(1e-9, back.Length));
            _vCmd = new Vec2(0, 0);
            vx = vy = wz = 0;
        }
        Crawl(vx, vy, wz, walking);
    }

    /// <summary>Before a brink it knows of it comes to a stand with its front feet still on the ground. Backwards and sideways, where it sees nothing,
    /// a foot that has just reached down and found nothing stops it for a moment: what comes next it goes by what that foot felt.</summary>
    private void Halt(ref double vx, ref double vy)
    {
        if (vx > 0 && Input.Ahead is { Hole: true } way)
        {
            double room = way.End - Params.Hip.X - (Gait == WalkerGait.Trot ? BeforeBrink : 2 * BeforeBrink) - vx * Params.SwingTime;
            double most = room <= 0 ? 0 : Math.Sqrt(2 * Accel * room);
            if (_vCmd.X > most) _vCmd = _vCmd with { X = Math.Max(most, _vCmd.X - Hold(BrinkBrake) * Dt) };
            vx = Math.Min(vx, most);
        }
        if (_time - _voidT > VoidFor || vx > 0.02 || vx == 0 && vy == 0) return;
        double c = Math.Cos(Attitude.Yaw), s = Math.Sin(Attitude.Yaw);
        if ((c * vx - s * vy) * (_voidAt.X - Position.X) + (s * vx + c * vy) * (_voidAt.Y - Position.Y) <= 0) return;
        vx = vy = 0;
        double v = _vCmd.Length;
        if (v > 0) _vCmd *= Math.Max(0, v - Hold(BrinkBrake) * Dt) / v;
    }

    private const double BeforeBrink = 0.07, VoidFor = 1.0, BrinkBrake = 1.5;
    private Vec2 _voidAt;
    private double _voidT = double.NegativeInfinity;

    /// <summary>Whether the ground in the direction of <paramref name="vWant"/> (body frame), within the distance the
    /// trot needs to stop plus a step, has no foothold a trotting foot can take.</summary>
    private bool EdgeAhead(Vec2 vWant)
    {
        QuadrupedParams P = Params;
        double c = Math.Cos(Attitude.Yaw), s = Math.Sin(Attitude.Yaw);
        Vec2 dir = new Vec2(c * vWant.X - s * vWant.Y, s * vWant.X + c * vWant.Y);
        dir *= 1 / dir.Length;
        double v = _vCmd.Length, look = v * v / (2 * Hold(Accel)) + v * Params.SwingTime + P.StepAhead;
        foreach (QuadrupedLeg l in Legs)
        {
            // the feet leading that way
            Vec2 foot = new(l.Foot.X - Position.X, l.Foot.Y - Position.Y);
            if (foot.X * dir.X + foot.Y * dir.Y < 0) continue;
            Vec2 at = new Vec2(l.Foot.X, l.Foot.Y) + dir * look;
            if (Around(at, l.Foot, P.TrotClimb, 0.09, 9) is null) return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- crawl

    private void Crawl(double vx, double vy, double wz, bool walking)
    {
        QuadrupedParams P = Params;
        bool rearUp = _rearing && Vec3.Dot(_rearHit - Nose, _rearDir) <= RearGap;
        if (_gaitLeg < 0)
        {
            // pick the leg farthest from where it should stand (a free gait: walking, turning or settling after)
            // but among the feet that need it, prefer one whose lifting needs little sideways lean from where the
            // body leans now (that gives the classic crawl order: two legs of one side, then two of the other)
            int pick = -1;
            double best = double.MinValue, minErr = walking ? 0.01 : SettleError;
            Vec2 now = _targetXY + _lean;
            for (int i = 0; i < 4; i++)
            {
                QuadrupedLeg l = Legs[i];
                if (l.Phase != LegPhase.Stance) continue;
                double e = rearUp && i < 2 ? (_rearSpot[i] - l.Foot).Length
                    : (Landing(i, vx, vy, wz) - new Vec2(l.Foot.X, l.Foot.Y)).Length + (l.Face is null ? 0 : 1);
                // a leg stretched near the end of its reach (left behind on a slope or below a step) goes first
                Vec3 hipNow = Position + Mat3.FromQuat(Attitude) * l.Hip;
                e += 2 * Math.Max(0, (l.Foot - hipNow).Length / P.MaxReach - 0.9);
                if (e <= minErr || i == _skipLeg) continue;
                if (!ThreeDown(i, out Vec2[] t3)) continue;
                double shift = (InTriangle(now, t3, 1 - P.Lean) - now).Length;
                double score = e - LeanCost * shift;
                if (score > best) { best = score; pick = i; }
            }
            if (pick < 0)
            {
                double w0 = 4;
                _leanRate += (_lean * -(w0 * w0) - _leanRate * (2 * w0)) * Dt;
                _lean += _leanRate * Dt;
                return;
            }
            _gaitLeg = pick;
            _skipLeg = -1;
            _gaitT = 0;
        }
        int leg = _gaitLeg;
        QuadrupedLeg L = Legs[leg];
        if (L.Phase == LegPhase.Free || !ThreeDown(leg, out Vec2[] tri))
        {
            // lost the leg (or another one) meanwhile: start over (a foot already in the air still comes down)
            if (L.Phase == LegPhase.Swing)
            {
                SwingArc(L, P.SwingTime);
                if (L.Phase == LegPhase.Swing) return;
            }
            _gaitLeg = -1;
            return;
        }
        double tShift = P.ShiftTime, tSwing = P.SwingTime;
        _gaitT += Dt;
        // lean: move the body target into the triangle of the three feet that stay down (shrunk toward its
        // centroid, so the weight is well inside), easing in over the shift
        Vec2 wantLean = InTriangle(_targetXY, tri, 1 - P.Lean) - _targetXY;
        // gently: a quick lean is a horizontal push at hip height, which tips the body over the support edge
        // (critically damped, so the lean starts and stops without a jolt)
        double wn = 3.0 / (P.ShiftTime * 0.5 + 0.1);
        _leanRate += ((wantLean - _lean) * (wn * wn) - _leanRate * (2 * wn)) * Dt;
        _lean += _leanRate * Dt;
        KeepFeetInReach();
        if (L.Phase == LegPhase.Swing || L.Unloading)
        {
            // on three feet the body may walk on only inside their triangle
            Vec2 at = _targetXY + _lean, inside = InTriangle(at, tri, 1 - 0.5 * P.Lean);
            _targetXY += inside - at;
        }

        // lift only once the weight is over the three other feet (or after waiting long enough)
        var body = new Vec2(Position.X, Position.Y);
        bool over = (InTriangle(body, tri, 1 - 0.5 * P.Lean) - body).Length < 0.004;
        // a leg the lean has stretched to the end of its reach must go now (inside the triangle, if not well inside)
        Vec3 hipL = Position + Mat3.FromQuat(Attitude) * L.Hip;
        if (!over && (L.Foot - hipL).Length > ReachLimit * P.MaxReach && (InTriangle(body, tri, 1) - body).Length < 0.004) over = true;
        if (L.Phase == LegPhase.Stance && !L.Unloading && !over && _gaitT >= 4 * tShift)
        {
            // the weight never got over the other three: lifting now would tip it, so try another leg
            _skipLeg = leg;
            _gaitLeg = -1;
            return;
        }
        if (L.Phase == LegPhase.Stance && !L.Unloading && _gaitT >= tShift && over)
        {
            Vec3? spot;
            Vec3? face = null;
            if (rearUp && leg < 2)
            {
                spot = _rearSpot[leg];
                face = _rearFace;
                if (!Reachable(leg, spot.Value, face)) spot = null;
            }
            else spot = FindFoothold(leg, Landing(leg, vx, vy, wz), StepReach);
            // a step to (nearly) where the foot already is gains nothing: stepping in place forever at an edge is
            // being stuck too
            if (spot is Vec3 sp && !rearUp && L.Face is null
                && new Vec2(sp.X - L.Foot.X, sp.Y - L.Foot.Y).Length < 0.015 && Math.Abs(sp.Z - L.Foot.Z) < 0.01) spot = null;
            if (spot is null)
            {
                Stalled = true; // nowhere to step: stand and wait for another command
                _gaitLeg = -1;
                _skipLeg = leg;
                return;
            }
            Stalled = false;
            L.SwingTo = spot.Value;
            L.SwingFace = face;
            L.Unloading = true; // hand its weight to the other three first
        }
        if (L.Phase == LegPhase.Stance && L.Unloading && L.Load <= 0.02) Lift(L);
        if (L.Phase == LegPhase.Swing)
        {
            SwingArc(L, tSwing);
            if (L.Phase == LegPhase.Stance) _gaitLeg = -1;
        }
    }

    /// <summary>The other three feet are down (stance); their positions.</summary>
    private bool ThreeDown(int leg, out Vec2[] tri)
    {
        tri = new Vec2[3];
        for (int i = 0, m = 0; i < 4; i++)
        {
            if (i == leg) continue;
            if (Legs[i].Phase != LegPhase.Stance) return false;
            tri[m++] = new Vec2(Legs[i].Foot.X, Legs[i].Foot.Y);
        }
        return true;
    }

    /// <summary>Puts lost feet back on the ground: a free leg (not fallen) steps to where it should stand, at once
    /// and outside the gait's order (it carries nothing, so there is nothing to hand over first).</summary>
    /// <returns>Whether a leg is still being put back.</returns>
    private bool ReplaceFreeLegs()
    {
        bool busy = false;
        int down = Standing;
        for (int i = 0; i < 4; i++)
        {
            QuadrupedLeg l = Legs[i];
            if (l.Phase == LegPhase.Swing && l.Replacing)
            {
                SwingArc(l, Params.SwingTime);
                if (l.Phase == LegPhase.Stance) l.Replacing = false;
                else busy = true;
            }
        }
        for (int i = 0; i < 4; i++)
        {
            QuadrupedLeg l = Legs[i];
            if (l.Phase != LegPhase.Free) continue;
            if (_gaitLeg == i) _gaitLeg = -1;
            // meanwhile it holds the foot under the hip
            l.CommandWant = LegKinematics.FromAngles(0, 0, _stand, l.Side) + new Vec3(0, l.Side * _splay, 0);
            // (one at a time, or it would stand on two; lying on its belly it stands on none: all of them at once)
            if (busy && down > 1) continue;
            busy = true;
            Vec3? spot = FindFoothold(i, Landing(i, 0, 0, 0), StepReach);
            if (spot is null) continue;
            l.SwingTo = spot.Value;
            l.SwingFace = null;
            l.Replacing = true;
            Lift(l);
        }
        return busy;
    }

    private double _off;
    /// <summary>This far off the attitude it wants, a crawl looks after itself first [rad].</summary>
    private const double Tipping = 0.17;

    /// <summary>Faster than this it does not change from the trot to the crawl [m/s].</summary>
    private const double CrawlFrom = 0.15;

    private int Standing
    {
        get
        {
            int n = 0;
            foreach (QuadrupedLeg l in Legs) if (l.Phase == LegPhase.Stance) n++;
            return n;
        }
    }

    /// <summary>Whether leg <paramref name="li"/>, handing its load off, may lift a little early: it is the crawl's
    /// stepping leg and no other leg is off the ground.</summary>
    private bool EarlyLiftOk(int li)
    {
        if (Gait != WalkerGait.Crawl || li != _gaitLeg) return false;
        for (int i = 0; i < 4; i++)
            if (i != li && Legs[i].Phase != LegPhase.Stance) return false;
        return true;
    }

    private void Lift(QuadrupedLeg L)
    {
        L.Unloading = false;
        L.SwingFrom = L.Foot;
        L.SwingOver = OnTheWay(L.Foot, L.SwingTo);
        L.SwingStart = _time;
        L.Face = L.SwingFace;
        L.On = -1;
        L.Phase = LegPhase.Swing;
        (L.Raise, L.Tripped, L.Groping) = (0, false, double.NaN);
    }

    /// <summary>Holds the body target back where a foot that stays down would end up too far from where it should
    /// stand under the body (its hip, splayed out): the gait has to catch up with a step first, so the walk slows to
    /// what the legs can keep up with and the support area keeps its shape.</summary>
    private void KeepFeetInReach()
    {
        QuadrupedParams P = Params;
        double lim = LeashLength;
        double c = Math.Cos(_targetYaw), s = Math.Sin(_targetYaw);
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < 4; i++)
            {
                QuadrupedLeg l = Legs[i];
                if (l.Phase != LegPhase.Stance || i == _gaitLeg || l.Face is not null) continue; // the stepping leg goes anyway
                Vec3 h = l.Hip + new Vec3(0, l.Side * _splay, 0);
                Vec2 home = _targetXY + new Vec2(c * h.X - s * h.Y, s * h.X + c * h.Y);
                Vec2 d = home - new Vec2(l.Foot.X, l.Foot.Y);
                double len = d.Length;
                if (len > lim) _targetXY -= d * ((len - lim) / len);
            }
        if (_rearing) return;
        // and in 3-D: on a slope (the body pitched, its hips higher over the feet behind) a foot within the leash may
        // still be out of the leg's reach; the body waits for that leg to step instead of pulling it off its foothold
        Mat3 rt = Mat3.FromQuat(Quat.FromAxisAngle(Vec3.UnitZ, _targetYaw) * Quat.FromAxisAngle(Vec3.UnitY, -(_bodyPitch + _pitch)));
        double reach = ReachLimit * P.MaxReach;
        for (int i = 0; i < 4; i++)
        {
            QuadrupedLeg l = Legs[i];
            if (l.Phase != LegPhase.Stance || i == _gaitLeg || l.Face is not null) continue;
            Vec3 hip = new Vec3(_targetXY.X + _lean.X, _targetXY.Y + _lean.Y, Position.Z) + rt * l.Hip;
            Vec3 d = l.Foot - hip;
            double dz = Math.Abs(d.Z), h = new Vec2(d.X, d.Y).Length;
            if (dz >= reach || h < 1e-9) continue;
            double hMax = Math.Sqrt(reach * reach - dz * dz);
            if (h > hMax) _targetXY += new Vec2(d.X, d.Y) * ((h - hMax) / h);
        }
    }

    /// <summary>How far (of its reach) a standing leg may be stretched before the body waits for it to step.</summary>
    private const double ReachLimit = 0.95;

    /// <summary>The largest distance of a standing foot (not the stepping one) from its home spot, as a fraction of
    /// the leash.</summary>
    private double Drift()
    {
        QuadrupedParams P = Params;
        double lim = LeashLength, worst = 0;
        double c = Math.Cos(_targetYaw), s = Math.Sin(_targetYaw);
        for (int i = 0; i < 4; i++)
        {
            QuadrupedLeg l = Legs[i];
            if (l.Phase != LegPhase.Stance || i == _gaitLeg || l.Face is not null) continue;
            Vec3 h = l.Hip + new Vec3(0, l.Side * _splay, 0);
            Vec2 home = _targetXY + new Vec2(c * h.X - s * h.Y, s * h.X + c * h.Y);
            worst = Math.Max(worst, (home - new Vec2(l.Foot.X, l.Foot.Y)).Length / lim);
        }
        return worst;
    }

    /// <summary>How far a foot that stays down may get from its home spot, in step lengths.</summary>
    private const double Leash = 1.4;

    /// <summary>How far a foot that stays down may get from its home spot [m]: in the trot as far as a step reaches
    /// (its feet land well ahead and the Raibert correction moves them more).</summary>
    private double LeashLength => Gait == WalkerGait.Trot ? StepReach : Leash * Math.Max(Params.StepAhead, Params.StepAside);

    // ---------------------------------------------------------------- trot

    private readonly double[] _aimT = new double[4];
    private static readonly int[][] Pairs = { new[] { 0, 3 }, new[] { 1, 2 } };

    /// <summary>Trot: a diagonal pair swings while the other stands, then they swap; in a short double support the
    /// landed pair takes the weight over while the next one hands it off. Feet land where the hip will be at
    /// mid-stance, plus a correction for how much faster or slower than asked the body moves (Raibert: a body
    /// running ahead is caught by a longer step), so it balances itself dynamically.</summary>
    private void Trot(double vx, double vy, double wz)
    {
        QuadrupedParams P = Params;
        double ts = P.TrotSwing, td = P.TrotDouble;
        double lead = ts + (ts + td) / 2;
        // no lean in a trot
        _leanRate += (_lean * -(16.0 * 16.0) - _leanRate * (2 * 16.0)) * Dt;
        _lean += _leanRate * Dt;
        KeepFeetInReach();
        if (_trotPair < 0)
        {
            foreach (QuadrupedLeg l in Legs) if (l.Phase != LegPhase.Stance) return; // a lost foot goes down first
            double e0 = PairError(0, vx, vy, wz, lead), e1 = PairError(1, vx, vy, wz, lead);
            if (!Walking && Math.Max(e0, e1) < SettleError) return;
            int first = e0 >= e1 ? 0 : 1;
            if (!LiftPair(first, vx, vy, wz, lead) && !LiftPair(1 - first, vx, vy, wz, lead))
            {
                // nowhere to go with either: it brakes on all four, rather than be carried off its own feet
                _vCmd = new Vec2(0, 0);
                return;
            }
        }
        _trotT += Dt;
        foreach (int i in Pairs[_trotPair])
        {
            QuadrupedLeg L = Legs[i];
            if (L.Phase != LegPhase.Swing || L.Replacing) continue;
            // (until it is well on its way the foot goes on correcting where it comes down)
            if (_trotT < 0.6 * ts && _time - _aimT[i] >= 0.02)
            {
                _aimT[i] = _time;
                if (FindFoothold(i, Landing(i, vx, vy, wz, lead - _trotT, ts - _trotT), TrotReach) is Vec3 now)
                {
                    L.SwingTo = now;
                    L.SwingOver = Math.Max(L.SwingOver, OnTheWay(L.SwingFrom, now));
                }
            }
            SwingArc(L, ts);
        }
        int next = 1 - _trotPair;
        // a foot that has not come down yet (it ran into something, or the ground is lower than it thought): the other pair
        // goes on standing until it does
        bool late = false;
        foreach (int i in Pairs[_trotPair]) late |= Legs[i].Phase == LegPhase.Swing && !Legs[i].Replacing;
        if (_trotT >= ts && late && (_late += Dt) < LateMost) _trotT = ts - Dt;
        else if (_trotT >= ts)
        {
            double e = PairError(next, vx, vy, wz, lead);
            bool go = Walking || e >= SettleError || PairError(_trotPair, vx, vy, wz, lead) >= SettleError;
            if (go) foreach (int i in Pairs[next]) Legs[i].Unloading = true;
            if (_trotT >= ts + td)
            {
                foreach (int i in Pairs[next]) Legs[i].Unloading = false;
                // a foot of the swinging pair that has not landed by now has nothing to stand on
                foreach (int i in Pairs[_trotPair])
                    if (Legs[i].Phase == LegPhase.Swing && !Legs[i].Replacing) Drop(Legs[i]);
                _trotPair = -1;
                // (all four down: the crawl may take over here (a gap to line up with, the operator, the mixer), so the next pair stays down)
                // (but not while it still runs: a crawl with that much way on tips over its own feet; the trot slows down first)
                bool toCrawl = _vBody.Length > CrawlFrom ? false : Passing is not PassageState.Clear || Climbing || Input.Force || Rear || Input.Gait == WalkerGait.Crawl
                    || (Input.Gait == WalkerGait.Auto && MixedGait() == WalkerGait.Crawl);
                if (go && !toCrawl && !WantsGallop()) LiftPair(next, vx, vy, wz, lead);
            }
        }
    }

    private double PairError(int pair, double vx, double vy, double wz, double lead)
    {
        double e = 0;
        foreach (int i in Pairs[pair]) e = Math.Max(e, (Landing(i, vx, vy, wz, lead, Params.TrotSwing) - new Vec2(Legs[i].Foot.X, Legs[i].Foot.Y)).Length);
        return e;
    }

    /// <summary>Lifts a diagonal pair toward their footholds; false (and stalled) if one of them has none.</summary>
    private bool LiftPair(int pair, double vx, double vy, double wz, double lead)
    {
        var spots = new Vec3[2];
        for (int k = 0; k < 2; k++)
        {
            int i = Pairs[pair][k];
            if (Legs[i].Phase != LegPhase.Stance) return false;
            if (FindFoothold(i, Landing(i, vx, vy, wz, lead, Params.TrotSwing), TrotReach) is not Vec3 spot)
            {
                Stalled = true;
                return false;
            }
            spots[k] = spot;
        }
        Stalled = false;
        for (int k = 0; k < 2; k++)
        {
            QuadrupedLeg L = Legs[Pairs[pair][k]];
            L.SwingTo = spots[k];
            L.SwingFace = null;
            Lift(L);
        }
        _trotPair = pair;
        _trotT = _late = 0;
        return true;
    }

    private double _late;
    /// <summary>So long the trot waits for a foot that is late [s].</summary>
    private const double LateMost = 0.2;

    private void Drop(QuadrupedLeg l)
    {
        Mat3 r = Mat3.FromQuat(Attitude);
        LetGo(l, r.TransposeMultiply(l.Foot - (Position + r * l.Hip)));
    }

    // ---------------------------------------------------------------- swing and touchdown

    /// <summary>Moves a swinging foot along its path; lands it at the end, or early where it meets the top of
    /// something. A step up or down (or onto a face) goes up first, then across, then down, so the foot clears the
    /// edge; a level step is one smooth arc.</summary>
    private void SwingArc(QuadrupedLeg L, double tSwing)
    {
        double u = MathUtil.Clamp((_time - L.SwingStart) / tSwing, 0, 1);
        Vec3 a = L.SwingFrom, b = L.SwingTo, to;
        if (L.Face is Vec3 face)
        {
            // onto a face: forward low to its foot, then up along it (a curve through a point just off its base)
            double k = Smooth(u);
            Vec3 c = new Vec3(b.X, b.Y, a.Z + 0.03) + face * 0.04;
            L.Foot = a * ((1 - k) * (1 - k)) + c * (2 * k * (1 - k)) + b * (k * k);
            if (u >= 1) Touchdown(L, b);
            return;
        }
        if (!double.IsNaN(L.Groping)) { Grope(L); return; }
        if (Math.Abs(b.Z - a.Z) > 0.03 || L.SwingOver > Math.Max(a.Z, b.Z) + 0.015)
        {
            // (up a step: high enough over its edge; down one: no higher than it started; over what lies between: clear of
            // it, as far as the leg folds)
            double peak = Math.Max(Math.Max(a.Z + 0.02, b.Z + StepUp), Math.Min(L.SwingOver + Params.Clearance, Position.Z + Params.Hip.Z - Params.MinReach));
            // (rising it already moves on a little: straight up under the hip the leg would have to fold too far)
            if (u < 0.35)
            {
                double k = Smooth(u / 0.35), m = 0.3 * k;
                to = new Vec3(a.X + (b.X - a.X) * m, a.Y + (b.Y - a.Y) * m, a.Z + (peak - a.Z) * k);
            }
            else if (u < 0.7)
            {
                double k = 0.3 + 0.7 * Smooth((u - 0.35) / 0.35);
                to = new Vec3(a.X + (b.X - a.X) * k, a.Y + (b.Y - a.Y) * k, peak);
            }
            else to = new Vec3(b.X, b.Y, peak + (b.Z - peak) * Smooth((u - 0.7) / 0.3));
        }
        else
        {
            double lift = StepUp + Math.Max(0, b.Z - a.Z);
            to = a + (b - a) * Smooth(u) + new Vec3(0, 0, lift * Math.Sin(Math.PI * u));
        }
        if (L.Raise > 0) to += new Vec3(0, 0, L.Raise * (u < 0.7 ? 1 : 1 - Smooth((u - 0.7) / 0.3)));
        if (Trips(L, ref to, tSwing)) return;
        L.Foot = to;
        if (u > 0.5)
        {
            // met the top of something on the way down (a stone that rolled in, a floor higher than it thought): stand on it
            Probe(L.Foot, out double depth, out Vec3 n);
            if (depth > 0 && n.Z > 0.5)
            {
                Touchdown(L, L.Foot + n * Math.Min(depth, 0.05));
                return;
            }
        }
        if (u >= 1) Grope(L);
    }

    /// <summary>Times a foot ran into something on its way, and times it found no ground where it thought there was some.</summary>
    public int Stumbles { get; private set; }
    public int Missteps { get; private set; }

    /// <summary>How fast a foot that ran into something is pulled up [m/s], and how long its step may wait for that [s].</summary>
    private const double PullUp = 1.6, TripWait = 0.12;

    /// <summary>The reflex of a foot that hits something from the side: up along it and over, and its step waits for it that
    /// long (in a gallop it does not: the clock goes on). Returns true while it does not follow its path.</summary>
    /// <param name="to">Where the path takes it now; a foot that hung behind catches up with it at a pace.</param>
    private bool Trips(QuadrupedLeg L, ref Vec3 to, double tSwing)
    {
        Vec3 step = to - L.Foot;
        if (L.Tripped)
        {
            double most = Math.Max(2.5, 3 * (L.SwingTo - L.SwingFrom).Length / tSwing) * Dt;
            if (step.Length > most) to = L.Foot + (step *= most / step.Length);
        }
        var along = new Vec3(step.X, step.Y, 0);
        if (along.Length < 1e-7) return false;
        Probe(to, out double depth, out Vec3 n);
        if (depth <= 0 || n.Z > 0.5 || Vec3.Dot(along, n) >= 0) return false;
        along = along.Normalized();
        if (!L.Tripped)
        {
            L.Tripped = true;
            Stumbles++;
            if (Gait != WalkerGait.Gallop) _tripLeft = TripWait;
        }
        Footholds.Bumped(L.Foot, along);
        // (not as high as the leg can: with one foot up there it hangs on it and goes over)
        double top = Math.Min(Position.Z + Params.Hip.Z - 1.05 * Params.MinReach, GroundUnder() + Params.CrawlClimb);
        if (L.Foot.Z < top && L.Raise < 0.12)
        {
            L.Raise += PullUp * Dt;
            // (up along its face: a hair off it)
            L.Foot += new Vec3(n.X, n.Y, 0) * Math.Min(depth, 0.002) + new Vec3(0, 0, PullUp * Dt);
            if (_tripLeft > 0) { _tripLeft -= Dt; L.SwingStart += Dt; }
            return true;
        }
        // it cannot get over that: down again on this side of it
        L.SwingTo = new Vec3(L.Foot.X - 0.02 * along.X, L.Foot.Y - 0.02 * along.Y, L.SwingFrom.Z);
        L.SwingFrom = L.Foot;
        L.SwingOver = Math.Max(L.Foot.Z, L.SwingTo.Z);
        L.SwingStart = Math.Min(L.SwingStart, _time - 0.7 * tSwing);
        L.Raise = 0;
        return false;
    }

    private double _tripLeft;

    /// <summary>How fast a foot feels down for ground that was not where it thought [m/s].</summary>
    private const double GropeSpeed = 0.9;

    /// <summary>The end of a step: the foot stands if there is ground under it. If not, it goes on down until it meets some, and
    /// the body, which stands its legs' height over where the feet are, comes down after it. When the leg is out and the body
    /// low, nothing is there: it notes that and takes another place.</summary>
    private void Grope(QuadrupedLeg L)
    {
        double pace = Gait == WalkerGait.Gallop ? 2.5 * GropeSpeed : GropeSpeed;
        bool first = double.IsNaN(L.Groping);
        Vec3 down = L.Foot - new Vec3(0, 0, first ? 0.002 : pace * Dt);
        Probe(down, out double depth, out Vec3 n);
        if (depth > 0) { Touchdown(L, !first ? down + n * Math.Min(depth, 0.02) : depth < 0.0025 ? L.Foot : L.Foot + n * Math.Min(depth - 0.002, 0.05)); return; }
        if (first) (L.Groping, L.Thought) = (_time, L.SwingTo.Z);
        Mat3 r = Mat3.FromQuat(Attitude);
        Vec3 hip = Position + r * L.Hip, rel = r.TransposeMultiply(down - hip);
        double deep = L.Thought - down.Z;
        // (backwards and sideways it goes blind: there it stops while a foot is still looking for the ground)
        if (deep > 0.04 && _vCmd.X <= 0.02 && _time - _voidT > VoidFor) (_voidAt, _voidT) = (new Vec2(down.X, down.Y), _time - 0.6 * VoidFor);
        // (it may have thought it steps up onto something that it ran into, and that was a wall: no hole before it is as low as the other feet and more)
        double high = Math.Max(0, L.Thought - GroundUnder());
        if (_time - L.Groping > GropeLong + high / pace || deep > GropeMost + high)
        {
            Missteps++;
            Footholds.Missed(down);
            (_voidAt, _voidT) = (new Vec2(down.X, down.Y), _time);
            L.Groping = double.NaN;
            L.Replacing = false;
            LetGo(L, r.TransposeMultiply(L.Foot - hip));
            return;
        }
        // (as far as the leg goes; the body follows)
        L.Foot = LegKinematics.InLimits(Params, rel, L.Side) ? down : hip + r * LegKinematics.Clamp(Params, rel, L.Side);
        L.SwingTo = L.Foot - new Vec3(0, 0, Math.Min(0.02, (_time - L.Groping) * 0.3));
    }

    /// <summary>So much lower than it thought a foot still looks for the ground [m], and for so long [s].</summary>
    private const double GropeMost = 0.13, GropeLong = 0.3;

    private static double Smooth(double u) => u * u * (3 - 2 * u);

    private void Touchdown(QuadrupedLeg L, Vec3 at)
    {
        L.Foot = at;
        L.Phase = LegPhase.Stance;
        L.Load = 0;
        L.Unloading = false;
        (L.Raise, L.Tripped, L.Groping) = (0, false, double.NaN);
        Steps++;
        Plant(L);
        if (L.Face is null) Footholds.Touched(Array.IndexOf(Legs, L), L.Foot);
    }

    /// <summary>Notes what a foot that just came down stands on.</summary>
    private void Plant(QuadrupedLeg l)
    {
        if (l.Face is Vec3 face)
        {
            // against a face: whatever is just behind it
            l.On = _props?.Penetration(l.Foot - face * 0.015, out _, out _) ?? -1;
            if (l.On >= 0) l.OnLocal = _props!.ToLocal(l.On, l.Foot);
            return;
        }
        l.On = _props?.PropAt(l.Foot, 0.012) ?? -1;
        if (l.On < 0) return;
        if (_props!.NormalAt(l.On, l.Foot).Z < 0.5)
        {
            // on the steep side of a stone: it slips straight off to the floor
            l.On = -1;
            l.Foot = new Vec3(l.Foot.X, l.Foot.Y, _props.Ground.TopAt(l.Foot.X, l.Foot.Y));
            FootSlips++;
            return;
        }
        l.OnLocal = _props.ToLocal(l.On, l.Foot);
    }

    /// <summary>A foot on a loose object moves with it; if the object has rolled or slid out from under it (the foot
    /// is on its side, not its top), the foot drops to whatever is below.</summary>
    private void FollowProp(QuadrupedLeg l)
    {
        if (l.On < 0 || _props is null) return;
        Vec3 at = _props.ToWorld(l.On, l.OnLocal);
        if (l.Face is null && _props.NormalAt(l.On, at).Z < 0.5)
        {
            l.On = -1;
            l.Foot = new Vec3(at.X, at.Y, _props.Ground.TopAt(at.X, at.Y));
            l.Slipping = true;
            FootSlips++;
            return;
        }
        l.Foot = at;
    }

    // ---------------------------------------------------------------- where to step

    /// <summary>A foot this far from where it should stand is re-placed even with no command [m].</summary>
    private const double SettleError = 0.03;

    /// <summary>Time for a leg to take up or hand over its weight [s].</summary>
    private const double LoadTime = 0.08;

    /// <summary>The share of its strength a leg is expected to push with <paramref name="ahead"/> seconds from now:
    /// a standing leg ramps its load up or (handing it off) down, a swinging leg pushes from when it lands, a free
    /// one not at all (for the body MPC).</summary>
    private double PlannedLoad(QuadrupedLeg l, double ahead)
    {
        double ramp = LoadRamp;
        if (Gait == WalkerGait.Gallop && !l.Replacing && l.Phase != LegPhase.Free)
        {
            // by the clock
            int i = Array.IndexOf(Legs, l);
            double u = SinceDown(i, ahead);
            if (u >= Params.StrideDuty) return 0;
            return MathUtil.Clamp(Math.Min(u, Params.StrideDuty - u) * Params.Stride / ramp + 0.3, 0, 1);
        }
        switch (l.Phase)
        {
            case LegPhase.Stance:
                return l.Unloading ? Math.Max(0, l.Load - ahead / ramp) : Math.Min(1, l.Load + ahead / ramp);
            case LegPhase.Swing:
                double dur = l.Replacing || Gait != WalkerGait.Trot ? Params.SwingTime : Params.TrotSwing;
                double land = l.SwingStart + dur - _time;
                if (!double.IsNaN(l.Groping)) land = 0.02; // (any moment now)
                return ahead <= land ? 0 : Math.Min(1, (ahead - land) / ramp);
            default:
                return 0;
        }
    }

    private double LoadRamp => Gait switch { WalkerGait.Gallop => GallopRamp, WalkerGait.Trot => Params.TrotDouble, _ => LoadTime };
    /// <summary>A gait that balances by moving on: the body plan carries it.</summary>
    private bool Dynamic => Gait is WalkerGait.Trot or WalkerGait.Gallop;

    /// <summary>How much a needed sideways lean counts against a leg when choosing which one steps [m/m].</summary>
    private const double LeanCost = 1.5;

    /// <summary>The walking speed that is asked of the body now, in the world [m/s].</summary>
    private Vec2 Commanded
    {
        get
        {
            double c = Math.Cos(_targetYaw), s = Math.Sin(_targetYaw);
            return new Vec2(c * _vCmd.X - s * _vCmd.Y, s * _vCmd.X + c * _vCmd.Y) * _speed;
        }
    }

    /// <summary>Where leg <paramref name="i"/> should land: under its hip at the pose the body will have half a stance
    /// after the touchdown. The crawl keeps steps inside an ellipse (StepAhead along, StepAside across) so the
    /// support area keeps its shape; the trot is limited only by the leg's reach and adds the Raibert correction.</summary>
    /// <param name="lead">Trot: from now to the middle of the foot's stance [s].</param>
    /// <param name="swing">Trot: from now until it comes down [s].</param>
    private Vec2 Landing(int i, double vx, double vy, double wz, double lead = -1, double swing = 0)
    {
        QuadrupedParams P = Params;
        bool trot = lead >= 0;
        if (!trot) lead = P.SwingTime + 1.5 * (P.ShiftTime + P.SwingTime);
        double turn = MathUtil.Clamp(wz * lead, -0.35, 0.35), yawTd = _targetYaw + turn, c = Math.Cos(_targetYaw), s = Math.Sin(_targetYaw);
        double gx = vx * lead, gy = vy * lead;
        // a step may put the foot only so far in front of (or behind) its hip: longer steps would bring the hind
        // feet up under the front ones and leave no support area (an ellipse in the body frame: along, across);
        // the trot's steps are short in time, so they may be longer
        double ax = trot ? P.StepAhead * 1.5 : P.StepAhead, ay = trot ? P.StepAside * 1.5 : P.StepAside;
        double el = Math.Sqrt(gx * gx / (ax * ax) + gy * gy / (ay * ay));
        if (el > 1) { gx /= el; gy /= el; }
        Vec2 at = _targetXY + new Vec2(c * gx - s * gy, s * gx + c * gy);
        if (trot)
        {
            // where the body will be when the foot comes down, as fast as it really goes; half a stance on at the speed it
            // is asked for; and as much further as it is too fast (that is where a body on legs this long comes to rest)
            Vec2 v = Commanded, body = new Vec2(Position.X, Position.Y), over = _vBody - v;
            at = body + (_targetXY - body) * 0.4 + _vBody * swing + v * (0.5 * (P.TrotSwing + P.TrotDouble)) + over * P.TrotPlacement;
            Vec2 off = at - body;
            if (off.Length > P.StepAhead * 1.8) at = body + off * (P.StepAhead * 1.8 / off.Length);
        }
        double cy = Math.Cos(yawTd), sy = Math.Sin(yawTd);
        Vec3 h = Legs[i].Hip + new Vec3(0, Legs[i].Side * _splay, 0);
        return new Vec2(at.X + cy * h.X - sy * h.Y, at.Y + sy * h.X + cy * h.Y);
    }

    /// <summary>The point of the triangle <paramref name="t"/>, shrunk toward its centroid to <paramref name="scale"/>,
    /// nearest to <paramref name="p"/>.</summary>
    private static Vec2 InTriangle(Vec2 p, Vec2[] t, double scale)
    {
        Vec2 c = (t[0] + t[1] + t[2]) * (1.0 / 3);
        var v = new Vec2[3];
        for (int i = 0; i < 3; i++) v[i] = c + (t[i] - c) * scale;
        // inside: all edge cross products have the same sign
        double s0 = Cross(v[1] - v[0], p - v[0]), s1 = Cross(v[2] - v[1], p - v[1]), s2 = Cross(v[0] - v[2], p - v[2]);
        if ((s0 >= 0 && s1 >= 0 && s2 >= 0) || (s0 <= 0 && s1 <= 0 && s2 <= 0)) return p;
        Vec2 best = c;
        double bd = double.MaxValue;
        for (int i = 0; i < 3; i++)
        {
            Vec2 a = v[i], b = v[(i + 1) % 3], ab = b - a;
            double u = MathUtil.Clamp(((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / Math.Max(1e-12, ab.X * ab.X + ab.Y * ab.Y), 0, 1);
            Vec2 q = a + ab * u;
            double d = (q - p).Length;
            if (d < bd) { bd = d; best = q; }
        }
        return best;
    }

    private static double Cross(Vec2 a, Vec2 b) => a.X * b.Y - a.Y * b.X;

    /// <summary>The wanted spot (no farther than <paramref name="reach"/> from the hip, horizontally), or the
    /// nearest acceptable one: a shorter step first (something in the way ahead), then spots around it within 12 cm.</summary>
    private Vec3? FindFoothold(int leg, Vec2 want, double reach)
    {
        QuadrupedParams P = Params;
        QuadrupedLeg L = Legs[leg];
        Vec3 hipNow = Position + Mat3.FromQuat(Attitude) * L.Hip;
        Vec2 fromHip = want - new Vec2(hipNow.X, hipNow.Y);
        if (fromHip.Length > reach) want = new Vec2(hipNow.X, hipNow.Y) + fromHip * (reach / fromHip.Length);
        Vec3 from = L.Foot;
        double level = GroundUnder();
        // (a leg reaches higher than the body can follow: with one foot far over the others it goes over)
        bool Good(Vec3 h) => Reachable(leg, h, null) && (Input.Force || Narrow || Math.Abs(h.Z - level) < HighestStep);
        // (in a crawl a step too long for what is there is made shorter first: that keeps the feet apart)
        bool trot = Dynamic;
        if (!Narrow && !Input.Force && (trot || ChooseFoothold(want, from) is Vec3 mid && Good(mid)) && Around(want, from, trot ? P.TrotClimb : P.CrawlClimb, 0.075, reach, leg) is Vec3 best) return best;
        if (ChooseFoothold(want, from) is Vec3 v && Good(v)) return v;
        var back = new Vec2(from.X, from.Y);
        if (L.Phase == LegPhase.Free) back = new Vec2(hipNow.X, hipNow.Y);
        for (double f = 0.75; f > 0.2; f -= 0.25)
            if (ChooseFoothold(back + (want - back) * f, from) is Vec3 u && Good(u)) return u;
        for (double r = 0.04; r <= 0.12 + 1e-9; r += 0.04)
            for (int k = 0; k < 8; k++)
            {
                double a = k * Math.PI / 4;
                if (ChooseFoothold(want + new Vec2(Math.Cos(a) * r, Math.Sin(a) * r), from) is Vec3 w && Good(w)) return w;
            }
        // the operator insists: a poor spot (a brink, a leaning lump) is better than none
        if (Input.Force)
            for (double f = 1; f > 0.2; f -= 0.25)
                if (Footholds.ChooseAny(back + (want - back) * f, from) is Vec3 any && Reachable(leg, any, null)) return any;
        return null;
    }

    /// <summary>So much higher or lower than the feet that stand it sets a foot at most, unless told to force it [m].</summary>
    private const double HighestStep = 0.16;

    /// <summary>With a foot at <paramref name="spot"/> the crawl still stands on a wide base. (At a brink, or between lumps,
    /// each foot by itself found a place near the others, until all four stood on a spot hardly bigger than a hand and it
    /// went over.)</summary>
    private bool Spread(int leg, Vec3 spot)
    {
        if (Narrow || Gait != WalkerGait.Crawl || Input.Force || _rearing || Legs[leg].Phase == LegPhase.Free) return true;
        double c = Math.Cos(_targetYaw), s = Math.Sin(_targetYaw);
        bool Apart(int other, double least, bool along)
        {
            QuadrupedLeg o = Legs[other];
            if (o.Phase != LegPhase.Stance) return true;
            double sign = along ? leg < 2 ? 1 : -1 : Legs[leg].Side;
            double Gap(Vec3 p)
            {
                double dx = p.X - o.Foot.X, dy = p.Y - o.Foot.Y;
                return sign * (along ? c * dx + s * dy : -s * dx + c * dy);
            }
            // (one that stands too close already may still get better)
            double now = Gap(Legs[leg].Foot), then = Gap(spot);
            return then >= least || then > now + 0.01;
        }
        return Apart(leg ^ 2, Params.Hip.X, true) && Apart(leg ^ 1, 1.5 * Params.Hip.Y, false);
    }

    /// <summary>The best place for a foot near <paramref name="want"/>: on level ground just there; on broken ground the one
    /// that is near, level, about as high as the other feet stand and not on the slope of something, looked for all round.
    /// Null: none within <paramref name="wide"/> a foot can take.</summary>
    /// <param name="climb">How much higher or lower than the feet that stand it may be [m].</param>
    /// <param name="leg">Whose foot it is, for what it reaches (-1: not asked).</param>
    private Vec3? Around(Vec2 want, Vec3 from, double climb, double wide, double reach, int leg = -1)
    {
        double level = GroundUnder();
        bool Can(Vec3 h) => Math.Abs(h.Z - level) <= climb && (leg < 0 || Reachable(leg, h, null) && Spread(leg, h));
        double Cost(Vec3 h, double off) => off + 1.2 * Math.Abs(h.Z - level) + 0.12 * (1 - Facing(h).Z) / 0.13;
        Vec3? best = null;
        double least = double.MaxValue;
        if (Footholds.Choose(want, from) is Vec3 there && Can(there))
        {
            least = Cost(there, 0) - WorthMoving;
            if (least < 0.02) return there;
            best = there;
        }
        Vec3 hip = leg < 0 ? default : Position + Mat3.FromQuat(Attitude) * Legs[leg].Hip;
        for (double r = 0.025; r <= wide + 1e-9 && r < least; r += 0.025)
            for (int k = 0; k < 8; k++)
            {
                double a = k * Math.PI / 4;
                Vec2 at = want + new Vec2(Math.Cos(a) * r, Math.Sin(a) * r);
                if (leg >= 0 && MathUtil.Hypot(at.X - hip.X, at.Y - hip.Y) > reach) continue;
                if (Footholds.Choose(at, from) is not Vec3 h || Cost(h, r) is var cost && cost >= least || !Can(h)) continue;
                (best, least) = (h, cost);
            }
        return best;
    }

    /// <summary>So much better another place has to be before the foot leaves its rhythm for it [m].</summary>
    private const double WorthMoving = 0.05;

    /// <summary>Which way the ground at a foothold it thinks of faces, as far as it knows.</summary>
    private Vec3 Facing(Vec3 h) => Footholds.Normal(h) ?? GroundNormal(h);

    /// <summary>What a foot has to be lifted over on its way from <paramref name="a"/> to <paramref name="b"/> [m].</summary>
    private double OnTheWay(Vec3 a, Vec3 b)
    {
        double top = Math.Max(a.Z, b.Z);
        for (int k = 1; k < 6; k++)
        {
            double u = k / 6.0, z = Footholds.Over(new Vec2(a.X + (b.X - a.X) * u, a.Y + (b.Y - a.Y) * u), a.Z);
            // (a wall or a post beside the path is not stepped over)
            if (z < top + 0.12) top = Math.Max(top, z);
        }
        return top;
    }

    /// <summary>Farthest a new foothold may be from its hip, horizontally [m]: what the leg reaches at standing
    /// height, less a margin for the body to move on.</summary>
    private double StepReach => Math.Sqrt(Math.Max(0, Params.MaxReach * Params.MaxReach - _stand * _stand)) * 0.8;

    /// <summary>The trot may reach farther (the step is short in time, and the Raibert correction needs room).</summary>
    private double TrotReach => StepReach * 1.15;

    /// <summary>The leg can stand on <paramref name="spot"/>: at the pose the body would take with that foot there
    /// (its height and pitch follow the feet), the joints reach it with some margin. That allows stepping up onto a
    /// box or down a step about half a leg high, and rejects a pit.</summary>
    private bool Reachable(int leg, Vec3 spot, Vec3? face)
    {
        if (double.IsNaN(spot.Z) || spot.Z < -10) return false;
        if (Gait == WalkerGait.Gallop) return Math.Abs(spot.Z - Position.Z + Params.StandHeight - Params.Hip.Z) < (Input.Bold ? 0.11 : 0.07);
        Pose(leg, spot, face is not null, false, out Vec3 target, out Quat qt);
        Mat3 Rt = Mat3.FromQuat(qt);
        for (int j = 0; j < 4; j++)
        {
            QuadrupedLeg l = Legs[j];
            if (j != leg && l.Phase == LegPhase.Free) continue;
            Vec3 f = j == leg ? spot : l.Phase == LegPhase.Swing ? l.SwingTo : l.Foot;
            Vec3 r = Rt.TransposeMultiply(f - (target + Rt * l.Hip));
            // the stepping leg with a margin; the others must just still reach where they stand (trotting, for a moment
            // only: they lift next)
            if (!LegKinematics.InLimits(Params, r, l.Side, j == leg ? -0.04 : Dynamic ? 0.035 : 0)) return false;
        }
        return true;
    }

    // ---------------------------------------------------------------- body pose

    /// <summary>How quickly the walking speed may change [m/s²].</summary>
    private const double Accel = 0.6;

    /// <summary>Hip height over a foot put against a face [m] (below it: the leg reaches forward and up).</summary>
    private const double FaceClear = -0.02;
    /// <summary>How close the nose walks up to what it rears against [m].</summary>
    private const double RearGap = 0.09;

    /// <summary>The body pose the firmware aims for.</summary>
    private void BodyTarget(out Vec3 target, out Quat qt)
    {
        if (Fallen || Trapped)
        {
            target = Position;
            qt = Attitude;
            _rise = Position.Z;
            return;
        }
        if (Leaping)
        {
            LeapTarget(out target, out qt);
            return;
        }
        if (Clambering)
        {
            ClimbTarget(out target, out qt);
            return;
        }
        if (Gait == WalkerGait.Gallop)
        {
            // (the feet that stand change all the time and now and then there are none: it keeps to the ground, not to them)
            _rise = GroundUnder() + Params.StandHeight - Params.Hip.Z;
            target = new Vec3(_targetXY.X, _targetXY.Y, _rise);
            qt = Quat.FromAxisAngle(Vec3.UnitZ, _targetYaw) * Sway();
            return;
        }
        Pose(-1, default, false, true, out target, out qt);
        // it stands up at a pace: asked for all at once, a body that has come down on its belly is thrown off its feet
        _rise = Math.Min(target.Z, Math.Max(Math.Min(_rise, Position.Z + 0.02), Position.Z - 0.02) + RiseRate * Dt);
        target = new Vec3(target.X, target.Y, _rise);
        if (Gait == WalkerGait.Trot && !_rearing) qt *= Sway();
        else (_nod, _bank, _vSway) = (0, 0, _vCmd.X);
    }

    private double _rise;
    /// <summary>How fast the body is lifted where it is lower than it should be [m/s].</summary>
    private const double RiseRate = 0.35;

    /// <summary>The body pose for the feet where they are (or, with <paramref name="leg"/> &gt;= 0, with that foot at
    /// <paramref name="spot"/>): each end of the body (front, hind) stands its legs' height over its feet, the body
    /// pitches to match (a step up, a box, a wall), within limits; sitting up adds its own pitch.</summary>
    private void Pose(int leg, Vec3 spot, bool face, bool filter, out Vec3 target, out Quat qt)
    {
        QuadrupedParams P = Params;
        double hF = EndHeight(0, leg, spot, face), hH = EndHeight(2, leg, spot, face);
        if (double.IsNaN(hF) && double.IsNaN(hH)) hF = hH = Position.Z + P.Hip.Z;
        else if (double.IsNaN(hF)) hF = hH;
        else if (double.IsNaN(hH)) hH = hF;
        double lim = _rearing ? P.RearPitch : P.MaxPitch;
        double want = MathUtil.Clamp(Math.Atan2(hF - hH, 2 * P.Hip.X), -lim, lim), pitch = want;
        if (filter)
        {
            double rate = 0.8 * Dt;
            _bodyPitch = Math.Abs(want - _bodyPitch) < rate ? want : _bodyPitch + Math.Sign(want - _bodyPitch) * rate;
            pitch = _bodyPitch;
        }
        Quat qy = Quat.FromAxisAngle(Vec3.UnitZ, _targetYaw);
        Quat qp = qy * Quat.FromAxisAngle(Vec3.UnitY, -pitch);
        qt = qy * Quat.FromAxisAngle(Vec3.UnitY, -(pitch + _pitch));
        // the middle between the two ends' heights, but (the pitch eased in lags a change) neither end higher than it
        // wants: a front foot going up a step must not lift the hind hips off their feet before the body tilts
        double sp = P.Hip.X * Math.Sin(pitch), zc = Math.Min((hF + hH) / 2, Math.Min(hF - sp, hH + sp));
        target = new Vec3(_targetXY.X + _lean.X, _targetXY.Y + _lean.Y, zc - P.Hip.Z * Math.Cos(pitch));
        if (_pitch > 0)
        {
            // sitting: the body pitches nose up about its hind hips, which stay where they stood but sink to
            // SitHeight; the front hips rise and the front legs stand straighter
            double s01 = _pitch / P.SitPitch;
            var rear = new Vec3(-P.Hip.X, 0, P.Hip.Z);
            Vec3 o = Mat3.FromQuat(qp) * rear - Mat3.FromQuat(qt) * rear;
            target += new Vec3(o.X, o.Y, o.Z - s01 * (P.StandHeight - P.SitHeight));
        }
    }

    /// <summary>Hip height wanted at one end of the body (legs <paramref name="first"/> and the next): as near the
    /// standing height over its feet as both of them allow; NaN if neither foot is down or stepping.</summary>
    private double EndHeight(int first, int leg, Vec3 spot, bool face)
    {
        QuadrupedParams P = Params;
        double sum = 0, hi = double.MinValue, lo = double.MaxValue;
        int n = 0;
        for (int j = first; j < first + 2; j++)
        {
            QuadrupedLeg l = Legs[j];
            Vec3 f;
            bool fc;
            if (j == leg) { f = spot; fc = face; }
            else if (l.Phase == LegPhase.Free)
            {
                // (one that lost its hold comes down again about where it stood: left out, the body stood up straight over the
                // other one, high on a lump, and went over backwards)
                QuadrupedLeg other = Legs[j ^ 1];
                if (other.Phase != LegPhase.Stance || other.Face is not null || (j ^ 1) == leg) continue;
                sum += Math.Min(other.Foot.Z, Math.Max(l.Stood, other.Foot.Z - 0.2)) + _stand;
                n++;
                continue;
            }
            else { f = l.Phase == LegPhase.Swing ? l.SwingTo : l.Foot; fc = l.Face is not null; }
            // (a foot against a face may be a little above its hip: the leg reaches forward and up)
            // (a foot on its way to something higher: the body goes up once it stands there, not on the word of a sensor)
            QuadrupedLeg mate = Legs[j ^ 1];
            double on = !fc && l.Phase == LegPhase.Swing && mate.Phase == LegPhase.Stance && mate.Face is null && (j ^ 1) != leg ? Math.Min(f.Z, mate.Foot.Z) : f.Z;
            sum += on + (fc ? FaceClear : _stand);
            hi = Math.Max(hi, f.Z + (fc ? -0.12 : 0.08));
            // (no higher than the leg reaches from where the hip is now: a foot far behind or aside, on a slope say,
            // lets that end of the body sink rather than pull the foot off)
            Vec3 hip = Position + Mat3.FromQuat(Attitude) * l.Hip;
            double h = new Vec2(f.X - hip.X, f.Y - hip.Y).Length, r = ReachLimit * P.MaxReach;
            double top = fc ? 0.2 : Math.Min(0.22, Math.Sqrt(Math.Max(0, r * r - h * h)));
            lo = Math.Min(lo, f.Z + top);
            n++;
        }
        if (lo == double.MaxValue) return double.NaN;
        return hi > lo ? (hi + lo) / 2 : MathUtil.Clamp(sum / n, hi, lo);
    }

    // ---------------------------------------------------------------- rearing up

    /// <summary>Looks straight ahead (at body height and low over the ground) for something to rear up against;
    /// plans where the front feet go: on top of it if it is low enough, else against its face.</summary>
    private void StartRear()
    {
        QuadrupedParams P = Params;
        var dir = new Vec3(Math.Cos(_targetYaw), Math.Sin(_targetYaw), 0);
        var left = new Vec3(-dir.Y, dir.X, 0);
        double g = (Legs[0].Foot.Z + Legs[1].Foot.Z) / 2;
        Vec3 nose = Nose;
        RayHit? hit = null;
        Vec3 o = default;
        foreach (double z in new[] { Position.Z, g + 0.05 })
        {
            o = new Vec3(nose.X, nose.Y, z);
            hit = _terrain.RayFirm(o, dir, 0.35);
            if (hit is { } h && Math.Abs(h.Normal.Z) < 0.5) break;
            hit = null;
        }
        if (hit is not { } hh) return; // nothing to rear against: it just sits up
        Vec3 at = o + dir * hh.T;
        var n = new Vec3(hh.Normal.X, hh.Normal.Y, 0).Normalized();
        _rearHit = at;
        _rearDir = dir;
        double top = _terrain.TopAt(at.X + dir.X * 0.05, at.Y + dir.Y * 0.05);
        _rearFace = top - g <= 0.22 ? null : n;
        for (int k = 0; k < 2; k++)
        {
            double lat = Legs[k].Side * (P.Hip.Y + P.Splay);
            Vec3 p = at + left * lat;
            if (_rearFace is null)
            {
                p += dir * 0.05;
                _rearSpot[k] = new Vec3(p.X, p.Y, _terrain.TopAt(p.X, p.Y));
            }
            else _rearSpot[k] = new Vec3(p.X + n.X * 0.004, p.Y + n.Y * 0.004, g + 0.28);
        }
        _rearing = true;
    }
}
