using System;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Robots.Walkers;

/// <summary>What the passage check makes of the way ahead.</summary>
public enum PassageState
{
    /// <summary>Clear for the normal stance (or not walking forward).</summary>
    Clear,
    /// <summary>A gap it fits through: lining up in front of it.</summary>
    Aligning,
    /// <summary>Drawing the feet in (and crouching) before it goes in.</summary>
    Tucking,
    /// <summary>In the gap.</summary>
    Through,
    /// <summary>The gap ahead is smaller than the body: it stops in front of it.</summary>
    TooTight,
}

/// <summary>
/// Firmware: squeezing through gaps hardly bigger than the body. Walking forward it checks the way (see
/// <see cref="PassageFinder"/>). Is the way too narrow or too low for the normal stance but a gap ahead fits the body
/// (plus <see cref="QuadrupedParams.PassMargin"/>), it lines up with it, draws its feet in under the hips, crouches as
/// far as needed and crawls through on the gap's middle line, shifting its weight fore and aft instead of sideways.
/// The operator only keeps walking forward; letting go stops it, walking back backs it out along the same line.
/// </summary>
public sealed partial class Quadruped
{
    private PassageFinder? _finder, _over;
    private Passage _gap;
    private double _splay, _stand, _passT, _tuckT, _tightT = -1;
    private double _gapTop, _along, _alongRate;
    private int _inchDir;
    private bool _inching;

    /// <summary>Where the passage check stands.</summary>
    public PassageState Passing { get; private set; }
    /// <summary>The gap it goes for (or finds too tight), if any.</summary>
    public Passage? Gap => Passing == PassageState.Clear ? null : _gap;
    /// <summary>How high the shell's top is over the ground when the hips stand this high over the feet [m].</summary>
    private double TopAtStand(double stand) => stand - Params.Hip.Z + _top;
    /// <summary>Feet drawn in: the stance is as narrow as the body.</summary>
    private bool Narrow => Passing is PassageState.Tucking or PassageState.Through;
    /// <summary>A swinging foot rises no higher than the crouched leg can fold.</summary>
    private double StepUp => Math.Min(Params.StepHeight + _brace, Math.Max(0.02, _stand - Params.MinReach - 0.008));
    /// <summary>So much higher it steps now for what it has seen ahead [m].</summary>
    private double _brace;
    /// <summary>How much of a lump its sensors have seen where it steps next, 0..1.</summary>
    private double Seen => Input.Ahead is { } a ? MathUtil.Clamp((a.Lump - 0.02) / 0.05, 0, 1) : 0;

    private void ResetPassage()
    {
        _finder ??= new PassageFinder(_terrain, Params.TrotClimb);
        _over ??= new PassageFinder(_terrain, Params.CrawlClimb);
        _climbT = double.NegativeInfinity;
        Passing = PassageState.Clear;
        _splay = Params.Splay;
        _stand = Params.StandHeight;
        _passT = _time;
        _tightT = -1;
        _aside = 0;
        _gapNear = _noGapT = double.NegativeInfinity;
    }

    /// <summary>How much higher than usual it stands [m].</summary>
    public double Raised
    {
        get => Math.Max(0, _stand - Params.StandHeight);
        set
        {
            double up = value - Raised;
            _stand += up;
            Position += new Vec3(0, 0, up);
            _lastTarget += new Vec3(0, 0, up);
        }
    }

    private double GroundUnder()
    {
        double z = 0;
        int n = 0;
        foreach (QuadrupedLeg l in Legs) if (l.Phase == LegPhase.Stance) { z += l.Foot.Z; n++; }
        return n > 0 ? z / n : Position.Z - _stand + Params.Hip.Z;
    }

    /// <summary>Checks the way and, squeezing, takes over the walking command. Returns true while it does.</summary>
    private bool SteerPassage(ref double vx, ref double vy, ref double wz, ref bool walking)
    {
        QuadrupedParams P = Params;
        double tuckSplay = P.PassSplay, rate = 0.08 * Dt;
        double wantSplay = Narrow ? tuckSplay : P.Splay;
        double wantStand = Narrow ? Math.Min(P.StandHeight, _gapTop - TopAtStand(0) - 0.006) : Input.Low ? P.PassCrouch : P.StandHeight + P.RoughStand * (Climbing ? 1.25 : Math.Max(Roughness, Seen));
        _brace += ((Narrow ? 0 : 0.03 * Seen) - _brace) * Math.Min(1, Dt / 0.1);
        _splay += MathUtil.Clamp(wantSplay - _splay, -rate, rate);
        _stand += MathUtil.Clamp(wantStand - _stand, -rate, rate);
        if (!P.Squeeze || _rearing || Input.SitUp || Input.Force) { Passing = PassageState.Clear; _aside = 0; return false; }
        bool forward = Input.Velocity.X > 0.01, back = Input.Velocity.X < -0.01;
        double normalWidth = 2 * (P.Hip.Y + P.Splay) + 0.02;
        var at = new Vec2(Position.X, Position.Y);
        if (!Narrow) _inching = false;
        if (Passing is PassageState.Clear or PassageState.TooTight)
        {
            if (!forward) { Passing = PassageState.Clear; _aside = 0; return false; }
            if (_time - _passT >= 0.1)
            {
                _passT = _time;
                double yaw = Attitude.Yaw;
                var dir = new Vec2(Math.Cos(yaw), Math.Sin(yaw));
                double[] heights = { TopAtStand(P.StandHeight) + 0.004, TopAtStand((P.StandHeight + P.PassCrouch) / 2) + 0.004, TopAtStand(P.PassCrouch) + 0.006 };
                // round it if there is room for that, else through it: walking round takes a moment, squeezing through half a minute
                double look = P.BodySize.X / 2 + 0.4;
                bool own = Input.Velocity.Y == 0;
                _aside = own ? Sidestep(dir, normalWidth / 2, heights[0], look, 0, MaxAside, out _asideNear) : 0;
                Passage? g = _aside != 0 ? null : _finder!.Find(at, GroundUnder(), dir, _wide, P.PassMargin, normalWidth, heights, look);
                // (that gap was none: over it, not through)
                if (g is not null && _time < _noGapT) { g = null; _climbT = _time; }
                if (g is { Fits: false })
                {
                    // no way past it: slowly over it, if it is no higher than a careful foot gets, or a long way round
                    if (_over!.Blocked(at, GroundUnder(), dir, _wide / 2, heights[0] + P.RoughStand, look) is null) { g = null; _climbT = _time; }
                    else if (own && (_aside = Sidestep(dir, normalWidth / 2, heights[0], look, MaxAside, FarAside, out _asideNear)) != 0) g = null;
                }
                if (_aside != 0 || _time - _tightT > 0.8) Passing = PassageState.Clear;
                if (g is { } gap && Math.Abs(Vec2Cross(dir, gap.Mouth - at)) < 0.35)
                {
                    _gap = gap;
                    if (!gap.Fits)
                    {
                        // stop in front of it (a nose length off), unless the operator only brushes past
                        if (Dot(gap.Mouth - at, dir) < P.BodySize.X / 2 + 0.12) { Passing = PassageState.TooTight; _tightT = _time; }
                    }
                    else if (gap.Width < normalWidth || gap.Height < heights[0])
                    {
                        _gapTop = gap.Height;
                        Passing = PassageState.Aligning;
                    }
                }
            }
            if (Passing == PassageState.TooTight) vx = Math.Min(vx, 0);
            if (Passing != PassageState.Aligning)
            {
                if (_aside != 0)
                {
                    // round it, and no nearer to it before there is room: as fast ahead as leaves the time for it
                    double pace = Gait == WalkerGait.Trot ? AsidePace : 0.6 * P.MaxSpeed;
                    vy = MathUtil.Clamp(4 * _aside, -pace, pace);
                    vx = Math.Min(vx, Math.Max(0, _asideNear - P.BodySize.X / 2 - 0.08) * pace / Math.Abs(_aside));
                }
                return false;
            }
        }
        Vec2 axis = _gap.Axis, left = new(-axis.Y, axis.X);
        double axisYaw = Math.Atan2(axis.Y, axis.X);
        double err = Math.Atan2(Math.Sin(axisYaw - _targetYaw), Math.Cos(axisYaw - _targetYaw));
        double lat = Dot(_targetXY - _gap.Mouth, left), along = Dot(_targetXY - _gap.Mouth, axis);
        double vMax = P.MaxSpeed, va = 0;
        // no further into it for a long while: among rubble that was no way through
        if (Passing == PassageState.Aligning && _gapState == PassageState.Clear || along > _gapNear + 0.02 || !forward || _gapState != Passing) (_gapNear, _gapT) = (along, _time);
        _gapState = Passing;
        if (_time - _gapT > GapPatience)
        {
            _noGapT = _time + 5;
            Passing = _gapState = PassageState.Clear;
            return false;
        }
        if (Passing == PassageState.Aligning)
        {
            if (!forward) { Passing = PassageState.Clear; return false; }
            double stop = -(P.BodySize.X / 2 + 0.06);
            va = MathUtil.Clamp((stop - along) * 1.5, -vMax, vMax);
            if (Math.Abs(lat) < 0.004 && Math.Abs(err) < 1.5 * MathUtil.Deg && Math.Abs(stop - along) < 0.03 && SwingsDone)
            {
                Passing = PassageState.Tucking;
                _tuckT = _time;
            }
        }
        else if (Passing == PassageState.Tucking)
        {
            // wait for the stance to be drawn in: every foot inside the body's width
            _inchDir = 0;
            bool inside = Math.Abs(_splay - tuckSplay) < 1e-3 && Math.Abs(_stand - wantStand) < 1e-3;
            foreach (QuadrupedLeg l in Legs)
                inside &= l.Phase == LegPhase.Stance && Math.Abs(Dot(new Vec2(l.Foot.X, l.Foot.Y) - _gap.Mouth, left)) < _gap.Width / 2 - 0.002;
            if (inside) Passing = PassageState.Through;
            else if (!forward && !back && _time - _tuckT > 6) Passing = PassageState.Clear;
        }
        if (Passing == PassageState.Through)
        {
            va = forward ? 0.8 * vMax : back ? -0.8 * vMax : 0;
            if (_time - _passT >= 0.1)
            {
                _passT = _time;
                double g = GroundUnder();
                // out of it: room for the normal stance along the whole body and a little ahead
                if ((back || along > 0) && RoomFor(at, g, axis, left, normalWidth / 2, TopAtStand(P.StandHeight) + 0.01)) Passing = PassageState.Clear;
                else if (forward && _finder!.Blocked(at + axis * (P.BodySize.X / 2 - 0.02), g, axis, _wide / 2, TopAtStand(_stand), 0.08) is not null)
                {
                    // it gets lower or bends inside: crouch deeper if that helps, else stop here
                    double low = TopAtStand(P.PassCrouch) + 0.006;
                    if (_gapTop > low + 1e-6 && _finder.Blocked(at + axis * (P.BodySize.X / 2 - 0.02), g, axis, _wide / 2, low, 0.08) is null) _gapTop = low;
                    _wedged = true;
                }
                else _wedged = false;
            }
            if (_wedged && va > 0) va = 0;
            if (Math.Abs(_stand - wantStand) > 2e-3) va = 0;
            _inchDir = Math.Sign(va);
        }
        // (whoever only turns, and goes neither on nor back, wants out of it: among rubble a gap is no wall)
        _turnT = !forward && !back && Math.Abs(Input.TurnRate) > 0.05 ? _turnT + Dt : 0;
        if (_turnT > 0.6 && Passing != PassageState.Aligning) Passing = PassageState.Clear;
        if (Passing == PassageState.Clear) return false;
        // along the gap's middle line, turned with it
        double vl = MathUtil.Clamp(-1.5 * lat, -0.5 * vMax, 0.5 * vMax);
        Vec2 v = axis * va + left * vl;
        double c = Math.Cos(_targetYaw), s = Math.Sin(_targetYaw);
        vx = c * v.X + s * v.Y;
        vy = -s * v.X + c * v.Y;
        wz = MathUtil.Clamp(1.5 * err, -P.MaxTurn, P.MaxTurn);
        walking = Passing != PassageState.Through || va != 0;
        return true;
    }

    private bool _wedged;
    /// <summary>How long it tries without getting any further [s].</summary>
    private const double GapPatience = 6;
    private double _gapNear, _gapT, _noGapT;
    private PassageState _gapState;
    private double _climbT, _turnT;
    /// <summary>On its way over something too high for a trot: in the crawl, stood up tall.</summary>
    public bool Climbing => _time - _climbT < 1.2;
    private double _aside, _asideNear;

    /// <summary>How far to the side (left +) the way is clear for the normal stance when it is not straight on: a table
    /// leg or a corner in the way is walked round. 0: straight on is clear, or there is no way round within
    /// <paramref name="most"/> (nearer than <paramref name="from"/> was looked at already).</summary>
    private double Sidestep(Vec2 dir, double half, double top, double look, double from, double most, out double near)
    {
        double ground = GroundUnder();
        near = double.PositiveInfinity;
        if (_finder!.Blocked(_targetXY, ground, dir, half, top, look) is not double d) return 0;
        near = d;
        var left = new Vec2(-dir.Y, dir.X);
        for (double off = from + 0.02; off <= most + 1e-9; off += 0.02)
            foreach (int side in new[] { 1, -1 })
                if (_finder.Blocked(_targetXY + left * (side * off), ground, dir, half, top, look) is null) return side * (off + 0.01);
        return 0;
    }

    /// <summary>Farthest it steps aside by itself, and where there is no other way at all [m].</summary>
    private const double MaxAside = 0.28, FarAside = 0.6;
    /// <summary>How fast it does that in a trot [m/s].</summary>
    private const double AsidePace = 0.2;

    /// <summary>No trotting pair in the air: the narrow gait moves one foot at a time and would leave the pair hanging.</summary>
    private bool SwingsDone
    {
        get
        {
            if (_trotPair >= 0) return false;
            for (int i = 0; i < 4; i++) if (i != _gaitLeg && Legs[i].Phase == LegPhase.Swing) return false;
            return true;
        }
    }

    /// <summary>Room to both sides and above for a stance of half width <paramref name="half"/>, from the body's tail
    /// to a little ahead of its nose.</summary>
    private bool RoomFor(Vec2 at, double ground, Vec2 axis, Vec2 left, double half, double top)
    {
        double hx = Params.BodySize.X / 2;
        for (double x = -hx - 0.02; x <= hx + 0.1; x += 0.04)
        {
            Vec2 p = at + axis * x;
            foreach (double z in new[] { 0.07, 0.13, top })
            {
                var o = new Vec3(p.X, p.Y, ground + z);
                if (_terrain.SolidAt(o)) return false;
                foreach (int k in new[] { -1, 1 })
                    if (_terrain.RayFirm(o, new Vec3(left.X * k, left.Y * k, 0), half) is { Leaf: false }) return false;
            }
        }
        return true;
    }

    /// <summary>
    /// The gait of the narrow stance. Its feet stand on two lines hardly wider than the body, so leaning sideways gains
    /// nothing; instead the body slides along the gap: back behind the middle of the feet, then both front feet step,
    /// one after the other; forward past the middle, then both hind feet. Every step starts only once the body, coasting
    /// on, would come to rest well inside the three feet that stay down.
    /// </summary>
    private void Inch()
    {
        QuadrupedParams P = Params;
        Vec2 axis = _gap.Axis, left = new(-axis.Y, axis.X);
        double Along(Vec2 p) => Dot(p - _gap.Mouth, axis);
        double Off(Vec2 p) => Dot(p - _gap.Mouth, left);
        var body = new Vec2(Position.X, Position.Y);
        if (!_inching)
        {
            // take over from the crawl where the body target is
            _inching = true;
            _targetXY += _lean;
            _lean = _leanRate = _vCmd = new Vec2(0, 0);
            _along = Along(_targetXY);
            _alongRate = 0;
            _skipLeg = -1;
            _speed = 0;
            if (_gaitLeg >= 0 && Legs[_gaitLeg].Phase == LegPhase.Stance) { Legs[_gaitLeg].Unloading = false; _gaitLeg = -1; }
        }
        double yawWant = Math.Atan2(axis.Y, axis.X), dyaw = Math.Atan2(Math.Sin(yawWant - _targetYaw), Math.Cos(yawWant - _targetYaw));
        _targetYaw += MathUtil.Clamp(dyaw, -P.MaxTurn * Dt, P.MaxTurn * Dt);

        double wide = 2 * (P.Hip.X - Math.Max(0, P.InchMargin + P.InchStep - KneeRoom(_stand))), half = P.Hip.Y + _splay, step = _inchDir * P.InchStep;
        double front = double.PositiveInfinity, hind = double.PositiveInfinity;
        double sgn = _inchDir < 0 ? -1 : 1;
        for (int i = 0; i < 4; i++)
        {
            double a = sgn * Along(new Vec2(Legs[i].Foot.X, Legs[i].Foot.Y));
            if (i < 2) front = Math.Min(front, a);
            else hind = Math.Min(hind, a);
        }
        front *= sgn;
        hind *= sgn;
        // where each pair belongs, from where the other one stands
        double centre = -(P.BodySize.X / 2 + 0.06);
        double frontGoal = Passing == PassageState.Tucking ? centre + wide / 2 : hind + wide + Math.Max(0, step);
        double hindGoal = Passing == PassageState.Tucking ? centre - wide / 2 : front - wide + Math.Min(0, step);
        Vec2 Goal(int i) => _gap.Mouth + axis * (i < 2 ? frontGoal : hindGoal) + left * (Legs[i].Side * half);

        double want = _along;
        if (_gaitLeg < 0)
        {
            double worst = Passing == PassageState.Tucking ? 0.004 : 0.012;
            if (_inchDir != 0 || Passing == PassageState.Tucking)
                for (int i = 0; i < 4; i++)
                {
                    if (i == _skipLeg || Legs[i].Phase != LegPhase.Stance || !ThreeDown(i, out _)) continue;
                    Vec2 d = Goal(i) - new Vec2(Legs[i].Foot.X, Legs[i].Foot.Y);
                    double lag = d.Length;
                    // not backwards while going on (it would only undo the last step)
                    if (_inchDir != 0 && Dot(d, axis) * _inchDir < 0 && Math.Abs(Dot(d, left)) < 0.01) continue;
                    if (lag > worst) { worst = lag; _gaitLeg = i; }
                }
            _gaitT = 0;
            if (_gaitLeg < 0) _skipLeg = -1;
        }
        if (_gaitLeg >= 0)
        {
            QuadrupedLeg l = Legs[_gaitLeg];
            if (l.Phase == LegPhase.Free) _gaitLeg = -1;
            else if (l.Phase == LegPhase.Swing)
            {
                SwingArc(l, P.SwingTime);
                if (l.Phase == LegPhase.Stance) _gaitLeg = -1;
            }
            else if (!ThreeDown(_gaitLeg, out Vec2[] tri) || !Between(tri, Off(body), out double lo, out double hi)) _gaitLeg = -1;
            else
            {
                _gaitT += Dt;
                double m = Math.Min(P.InchMargin, 0.5 * (hi - lo));
                want = MathUtil.Clamp(_along, lo + m, hi - m);
                double coast = Along(body) + Dot(new Vec2(Velocity.X, Velocity.Y), axis) * Math.Sqrt(_stand / G);
                bool over = coast > lo + 0.7 * m && coast < hi - 0.7 * m;
                if (!over) l.Unloading = false;
                else if (!l.Unloading)
                {
                    if (FindFoothold(_gaitLeg, Goal(_gaitLeg), StepReach) is { } spot && MathUtil.Hypot(spot.X - l.Foot.X, spot.Y - l.Foot.Y) > 0.003)
                    {
                        Stalled = false;
                        l.SwingTo = spot;
                        l.SwingFace = null;
                        l.Unloading = true;
                    }
                    else
                    {
                        Stalled = true;
                        _skipLeg = _gaitLeg;
                        _gaitLeg = -1;
                    }
                }
                if (l.Unloading && l.Load <= 0.02) Lift(l);
                else if (_gaitT > 3)
                {
                    l.Unloading = false;
                    _skipLeg = _gaitLeg;
                    _gaitLeg = -1;
                }
            }
        }
        const double w = 9;
        _alongRate += ((want - _along) * (w * w) - _alongRate * (2 * w)) * Dt;
        // (faster, the leg dampers push the feet harder than they grip)
        _alongRate = MathUtil.Clamp(_alongRate, -0.12, 0.12);
        _along += _alongRate * Dt;
        double off = Off(_targetXY);
        off -= MathUtil.Clamp(off, -0.04 * Dt, 0.04 * Dt);
        _targetXY = _gap.Mouth + axis * _along + left * off;
    }

    /// <summary>How far outward of its hip (front feet ahead, hind feet behind) a foot may stand before its knee comes
    /// down on the floor, the hips this high [m].</summary>
    private double KneeRoom(double stand)
    {
        double seg = Params.Segment, d = 0.12;
        for (; d > 0; d -= 0.005)
        {
            double c = Math.Sqrt(d * d + stand * stand), bow = Math.Sqrt(Math.Max(0, seg * seg - c * c / 4));
            if (stand / 2 - bow * d / c >= 0.02) break;
        }
        return d;
    }

    /// <summary>The stretch of the line along the gap, <paramref name="off"/> from its middle, that lies in the
    /// triangle.</summary>
    private bool Between(Vec2[] tri, double off, out double lo, out double hi)
    {
        Vec2 axis = _gap.Axis, left = new(-axis.Y, axis.X);
        lo = double.PositiveInfinity;
        hi = double.NegativeInfinity;
        for (int i = 0; i < 3; i++)
        {
            Vec2 a = tri[i] - _gap.Mouth, b = tri[(i + 1) % 3] - _gap.Mouth;
            double u = Dot(a, left) - off, v = Dot(b, left) - off;
            if (u > 0 == v > 0) continue;
            double x = Dot(a, axis) + (Dot(b, axis) - Dot(a, axis)) * (u / (u - v));
            lo = Math.Min(lo, x);
            hi = Math.Max(hi, x);
        }
        return hi > lo + 0.01;
    }

    private Vec3? ChooseFoothold(Vec2 at, Vec3 from) => Narrow ? Footholds.ChooseTight(at, from) : Footholds.Choose(at, from);

    private static double Dot(Vec2 a, Vec2 b) => a.X * b.X + a.Y * b.Y;
    private static double Vec2Cross(Vec2 a, Vec2 b) => a.X * b.Y - a.Y * b.X;
}
