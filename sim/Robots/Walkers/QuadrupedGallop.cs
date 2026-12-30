using System;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Robots.Walkers;

/// <summary>
/// Firmware: the gallop, for long even stretches. The feet go by a clock: the hind ones push off one shortly after the
/// other, then the front ones, and in between the body is in the air. Each foot lands where the hip will be in the middle
/// of its stance, further ahead if the body is too fast; the body plan (<see cref="BodyMpc"/>) knows when which foot will
/// be down and what it has to push meanwhile. It starts out of a full trot and ends in one: when the way ahead is no longer
/// clear, when it is asked to turn sharply, or when the body gets unsteady.
/// </summary>
public sealed partial class Quadruped
{
    private double _beat, _runT = double.NegativeInfinity;
    /// <summary>How fast the way ahead lets it run [m/s].</summary>
    private double _runMost;
    // the body's sway: nose down speeding up, up braking; into a bend [rad]
    private double _nod, _bank, _vSway;
    /// <summary>How far the feet of a pair are apart in the stride: half of it is a trot, a fifth a gallop.</summary>
    private double _apart = 0.5;

    /// <summary>When in the stride foot <paramref name="i"/> (FL, FR, HL, HR) comes down: the hind ones, half a stride later
    /// the front ones, the right one of each pair after the left.</summary>
    private double DownAt(int i) => (i < 2 ? 0.5 : 0) + (i % 2 == 1 ? _apart : 0);

    /// <summary>Whether it gallops, not trots, while it runs.</summary>
    public bool Galloping => Gait == WalkerGait.Gallop && _apart < 0.35;

    /// <summary>Share of the stride since foot <paramref name="i"/> came down, <paramref name="ahead"/> seconds from now.</summary>
    private double SinceDown(int i, double ahead)
    {
        double u = _beat + ahead / Params.Stride - DownAt(i);
        return u - Math.Floor(u);
    }

    /// <summary>Whether to gallop now: asked for more than a trot does, straight on, over even ground that stays so for as
    /// long as it takes to stop.</summary>
    private bool WantsGallop()
    {
        QuadrupedParams P = Params;
        if (P.GallopSpeed <= P.TrotMaxSpeed || Input.Gait != WalkerGait.Auto || Input.Force || Rear || Input.SitUp || Input.Low || Climbing
            || Passing != PassageState.Clear || _aside != 0) return false;
        if (Input.Velocity.X < 1.1 * P.TrotMaxSpeed || Math.Abs(Input.Velocity.Y) > 0.05) return false;
        bool running = Gait == WalkerGait.Gallop;
        if (_time - _runT >= 0.05)
        {
            _runT = _time;
            _runMost = Math.Min(SpeedFor(Runway()), Math.Max(P.TurnRadius / Math.Max(0.01, Math.Abs(Input.TurnRate)), 1.8 * P.TrotMaxSpeed));
        }
        return _runMost > 1.15 * P.TrotMaxSpeed && MixSteady > (Input.Bold ? running ? 0.02 : 0.3 : running ? 0.2 : 0.8) && (running || _vBody.Length > 0.8 * P.TrotMaxSpeed);
    }

    /// <summary>The body leans the way a runner's does: forward to speed up, back to brake, into a bend; and it rocks with the gallop,
    /// nose up as the hind feet push off.</summary>
    private Quat Sway()
    {
        double acc = MathUtil.Clamp((_vCmd.X - _vSway) / Dt, -4, 4), k = Dt / 0.12;
        _vSway = _vCmd.X;
        double turn = MathUtil.Clamp(Input.TurnRate, -Params.TrotMaxTurn, Params.TrotMaxTurn);
        _nod += (MathUtil.Clamp(Params.Sway * acc / G, -0.14, 0.14) - _nod) * k;
        _bank += (MathUtil.Clamp(-Params.Sway * _vCmd.X * turn / G, -0.25, 0.25) - _bank) * k;
        double rock = Gait != WalkerGait.Gallop ? 0 : Params.Rock * MathUtil.Clamp((0.5 - _apart) / (0.5 - Params.GallopApart), 0, 1) * Math.Sin(2 * Math.PI * (_beat - Params.RockAt));
        return Quat.FromAxisAngle(Vec3.UnitY, _nod - rock) * Quat.FromAxisAngle(Vec3.UnitX, _bank);
    }

    /// <summary>So much of its braking it counts on.</summary>
    private const double BrakeSure = 0.75;

    /// <summary>The fastest it may run with that much clear way ahead: it has to be back in a trot before the end [m/s].</summary>
    private double SpeedFor(double way)
    {
        double a = BrakeSure * Hold(Params.GallopBrake), late = 0.25, left = way - 0.42;
        return left <= 0 ? 0 : Math.Min(Params.GallopSpeed, a * (Math.Sqrt(late * late + 2 * left / a) - late));
    }

    /// <summary>How far ahead the ground stays even, without anything on it, as wide as it stands [m], as far as it knows; no
    /// further than it needs to know. What it has not seen counts as even.</summary>
    private double Runway()
    {
        QuadrupedParams P = Params;
        double v = P.GallopSpeed, look = v * v / (2 * BrakeSure * P.GallopBrake) + 0.25 * v + 0.47;
        double c = Math.Cos(Attitude.Yaw), s = Math.Sin(Attitude.Yaw), level = GroundUnder();
        var dir = new Vec2(c, s);
        var side = new Vec2(-s, c);
        var at = new Vec2(Position.X, Position.Y);
        double way = Math.Min(look, Footholds.BySight ? Input.Ahead?.End ?? look : _finder!.Blocked(at, level, dir, P.Hip.Y + P.Splay + 0.02, TopAtStand(P.StandHeight), look) ?? look);
        // (a low lump it steps on or over at a run; one bigger than that it slows down for, unless it is told to dare it)
        double rise = Input.Bold ? P.BoldRise : P.GallopRise, gap = Input.Bold ? 0.3 : 0.1;
        foreach (double off in new[] { -P.Hip.Y - P.Splay, P.Hip.Y + P.Splay })
        {
            double missing = 0;
            var from = new Vec3(at.X, at.Y, level);
            for (double d = 0; d <= way; d += 0.05)
            {
                if (Footholds.Choose(at + dir * d + side * off, from) is not Vec3 h || Math.Abs(h.Z - from.Z) > rise || Math.Abs(h.Z - level) > 2 * rise + 0.1 * d)
                {
                    if ((missing += 0.05) < gap) continue;
                    way = Math.Max(0, d - missing);
                    break;
                }
                missing = 0;
                from = h;
            }
        }
        return way;
    }

    private void StartGallop()
    {
        Gait = WalkerGait.Gallop;
        _beat = 0; _apart = 0.5; // (the front ones are the next to come down: all four stand now, the hind ones go first)
        foreach (QuadrupedLeg l in Legs) l.Unloading = false;
        _speed = 1;
    }

    /// <summary>One tick of it. Ends (all feet down one after the other) by handing over to the trot.</summary>
    private void Gallop(double vx, double wz)
    {
        QuadrupedParams P = Params;
        double stance = P.StrideDuty * P.Stride, swing = P.Stride - stance;
        _lean = _leanRate = new Vec2(0, 0);
        _speed = 1;
        // the faster, the closer the feet of a pair come down one after the other
        double fast = MathUtil.Clamp((vx - P.GallopFrom) / (P.GallopAll - P.GallopFrom), 0, 1), apart = 0.5 + (P.GallopApart - 0.5) * fast;
        _apart += MathUtil.Clamp(apart - _apart, -0.6 * Dt, 0.6 * Dt);
        _beat += Dt / P.Stride;
        _beat -= Math.Floor(_beat);
        // the plan holds the speed; the spot it steers for only goes along
        _targetXY = new Vec2(Position.X, Position.Y) + Commanded * 0.02;
        for (int i = 0; i < 4; i++)
        {
            QuadrupedLeg l = Legs[i];
            double u = SinceDown(i, 0);
            bool down = u < P.StrideDuty;
            if (l.Phase == LegPhase.Free || l.Replacing)
            {
                double until = (1 - u) * P.Stride;
                if (down || until < 0.3 * swing || FindFoothold(i, Strike(i, until, stance, wz), GallopReach) is not Vec3 next) continue;
                l.Replacing = false;
                l.SwingTo = next;
                l.SwingFace = null;
                Lift(l);
                l.SwingStart = _time - Math.Max(0, swing - until);
                l.SwingFrom = l.Foot + (l.Foot - next) * (Smooth(1 - until / swing) / Math.Max(0.05, 1 - Smooth(1 - until / swing)));
                l.SwingFrom = new Vec3(l.SwingFrom.X, l.SwingFrom.Y, next.Z);
                _aimT[i] = _time;
                continue;
            }
            if (l.Phase == LegPhase.Stance)
            {
                l.Unloading = down && (P.StrideDuty - u) * P.Stride < GallopRamp;
                if (down) continue;
                double left = (1 - u) * P.Stride;
                if (FindFoothold(i, Strike(i, left, stance, wz), GallopReach) is not Vec3 spot) continue; // it stays down this once
                l.SwingTo = spot;
                l.SwingFace = null;
                Lift(l);
                l.SwingStart = _time - Math.Max(0, swing - left);
                _aimT[i] = _time;
                continue;
            }
            double rest = (1 - u) * P.Stride;
            if (down)
            {
                // (it should stand by now: down to the ground, wherever that is)
                if (double.IsNaN(l.Groping) && l.Raise == 0) l.Foot = l.SwingTo;
                Grope(l);
                continue;
            }
            if (!double.IsNaN(l.Groping))
            {
                // it found nothing the whole stance long: on with the next step from where it is
                Lift(l);
                l.SwingStart = _time - Math.Max(0, swing - rest);
                _aimT[i] = double.NegativeInfinity;
            }
            if (rest > 0.3 * swing && _time - _aimT[i] >= 0.02)
            {
                _aimT[i] = _time;
                if (FindFoothold(i, Strike(i, rest, stance, wz), GallopReach) is Vec3 now) l.SwingTo = now;
            }
            SwingArc(l, swing);
        }
    }

    /// <summary>Where foot <paramref name="i"/> should come down in <paramref name="left"/> seconds.</summary>
    private Vec2 Strike(int i, double left, double stance, double wz)
    {
        double yaw = _targetYaw + wz * (left + 0.5 * stance), c = Math.Cos(yaw), s = Math.Sin(yaw);
        Vec2 at = new Vec2(Position.X, Position.Y) + _vBody * (left + 0.5 * stance) + (_vBody - Commanded) * Params.GallopPlacement;
        Vec3 h = Legs[i].Hip + new Vec3(0, Legs[i].Side * _splay, 0);
        return new Vec2(at.X + c * h.X - s * h.Y, at.Y + s * h.X + c * h.Y);
    }

    /// <summary>What foot <paramref name="i"/> can push on average in the <paramref name="step"/> seconds that begin
    /// <paramref name="ahead"/> seconds from now, and how much further on than now it stands then.</summary>
    private (double Most, Vec3 On) GallopLoad(int i, double ahead, double step, bool reach)
    {
        QuadrupedParams P = Params;
        QuadrupedLeg l = Legs[i];
        double sum = 0;
        for (int k = 0; k < 4; k++) sum += PlannedLoad(l, ahead + (k + 0.5) * step / 4) / 4;
        // (the first step is what is pushed now)
        if (ahead == 0 && l.Phase == LegPhase.Stance) sum = Math.Max(sum, PlannedLoad(l, 0));
        // a foot that stands now steps on by a stride's way; one in the air is counted from where it comes down
        double left = (1 - SinceDown(i, 0)) * P.Stride;
        bool next = l.Phase == LegPhase.Stance && ahead + 0.5 * step > left;
        if (l.Phase == LegPhase.Stance && !next && !reach) sum = 0;
        Vec2 on = Commanded * P.Stride;
        return (P.Strength * sum, next ? new Vec3(on.X, on.Y, 0) : Vec3.Zero);
    }

    /// <summary>How long a foot takes its weight over and hands it on [s].</summary>
    private const double GallopRamp = 0.015;
    private double GallopReach => 9; // (seen from where the hip is now; the reach is checked where it will be)
}
