using System;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Numerics;

namespace Saltopto.Sim.Robots.Walkers;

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
    private PassageFinder? _finder;
    private Passage _gap;
    private double _splay, _stand, _passT, _tuckT, _tightT = -1;
    private double _gapTop;

    /// <summary>Where the passage check stands.</summary>
    public PassageState Passing { get; private set; }
    /// <summary>The gap it goes for (or finds too tight), if any.</summary>
    public Passage? Gap => Passing == PassageState.Clear ? null : _gap;
    /// <summary>How high the shell's top is over the ground when the hips stand this high over the feet [m].</summary>
    private double TopAtStand(double stand) => stand - Params.Hip.Z + Params.BodySize.Z / 2 + Params.ShellRidge;
    /// <summary>Feet drawn in: the stance is as narrow as the body.</summary>
    private bool Narrow => Passing is PassageState.Tucking or PassageState.Through;
    /// <summary>A swinging foot rises no higher than the crouched leg can fold.</summary>
    private double StepUp => Math.Min(Params.StepHeight, Math.Max(0.02, _stand - Params.MinReach - 0.008));

    private void ResetPassage()
    {
        _finder ??= new PassageFinder(_terrain);
        Passing = PassageState.Clear;
        _splay = Params.Splay;
        _stand = Params.StandHeight;
        _passT = _time;
        _tightT = -1;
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
        double wantStand = Narrow ? Math.Min(P.StandHeight, _gapTop - TopAtStand(0) - 0.006) : P.StandHeight;
        _splay += MathUtil.Clamp(wantSplay - _splay, -rate, rate);
        _stand += MathUtil.Clamp(wantStand - _stand, -rate, rate);
        if (!P.Squeeze || _rearing || Input.SitUp) { Passing = PassageState.Clear; return false; }
        bool forward = Input.Velocity.X > 0.01, back = Input.Velocity.X < -0.01;
        double normalWidth = 2 * (P.Hip.Y + P.Splay) + 0.02;
        var at = new Vec2(Position.X, Position.Y);
        if (Passing is PassageState.Clear or PassageState.TooTight)
        {
            if (!forward) { Passing = PassageState.Clear; return false; }
            if (_time - _passT >= 0.1)
            {
                _passT = _time;
                double yaw = Attitude.Yaw;
                var dir = new Vec2(Math.Cos(yaw), Math.Sin(yaw));
                double[] heights = { TopAtStand(P.StandHeight) + 0.004, TopAtStand((P.StandHeight + P.PassCrouch) / 2) + 0.004, TopAtStand(P.PassCrouch) + 0.006 };
                Passage? g = _finder!.Find(at, GroundUnder(), dir, P.BodySize.Y, P.PassMargin, normalWidth, heights, P.BodySize.X / 2 + 0.4);
                if (_time - _tightT > 0.8) Passing = PassageState.Clear;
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
            if (Passing != PassageState.Aligning) return false;
        }
        Vec2 axis = _gap.Axis, left = new(-axis.Y, axis.X);
        double axisYaw = Math.Atan2(axis.Y, axis.X);
        double err = Math.Atan2(Math.Sin(axisYaw - _targetYaw), Math.Cos(axisYaw - _targetYaw));
        double lat = Dot(_targetXY - _gap.Mouth, left), along = Dot(_targetXY - _gap.Mouth, axis);
        double vMax = P.MaxSpeed, va = 0;
        if (Passing == PassageState.Aligning)
        {
            if (!forward) { Passing = PassageState.Clear; return false; }
            double stop = -(P.BodySize.X / 2 + 0.06);
            va = MathUtil.Clamp((stop - along) * 1.5, -vMax, vMax);
            if (Math.Abs(lat) < 0.004 && Math.Abs(err) < 1.5 * MathUtil.Deg && Math.Abs(stop - along) < 0.03)
            {
                Passing = PassageState.Tucking;
                _tuckT = _time;
            }
        }
        else if (Passing == PassageState.Tucking)
        {
            // wait for the stance to be drawn in: every foot inside the body's width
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
                if (RoomFor(at, g, axis, left, normalWidth / 2, TopAtStand(P.StandHeight) + 0.01)) Passing = PassageState.Clear;
                else if (forward && _finder!.Blocked(at + axis * (P.BodySize.X / 2 - 0.02), g, axis, P.BodySize.Y / 2, TopAtStand(_stand), 0.08) is not null)
                {
                    // it gets lower or bends inside: crouch deeper if that helps, else stop here
                    double low = TopAtStand(P.PassCrouch) + 0.006;
                    if (_gapTop > low + 1e-6 && _finder.Blocked(at + axis * (P.BodySize.X / 2 - 0.02), g, axis, P.BodySize.Y / 2, low, 0.08) is null) _gapTop = low;
                    _wedged = true;
                }
                else _wedged = false;
            }
            if (_wedged && va > 0) va = 0;
            if (Math.Abs(_stand - wantStand) > 2e-3) va = 0;
        }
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
                    if (_terrain.RayAll(o, new Vec3(left.X * k, left.Y * k, 0), half, null) is { Leaf: false }) return false;
            }
        }
        return true;
    }

    /// <summary>Where the weight goes over the feet that stay down. In a gap the body cannot lean sideways: it moves
    /// fore or aft along the gap instead, until it is inside their triangle.</summary>
    private Vec2 OverFeet(Vec2 p, Vec2[] tri, double scale)
    {
        if (!Narrow) return InTriangle(p, tri, scale);
        Vec2 axis = _gap.Axis;
        // (a narrow stance has a thin triangle: less margin when that is all there is)
        for (double k = scale; ; k += 0.15)
        {
            for (double x = 0; x <= 0.08; x += 0.002)
                foreach (int sgn in new[] { 1, -1 })
                {
                    Vec2 q = p + axis * (x * sgn);
                    if ((InTriangle(q, tri, Math.Min(k, 1)) - q).Length < 1e-6) return q;
                }
            if (k >= 1) return InTriangle(p, tri, 1);
        }
    }

    private Vec3? ChooseFoothold(Vec2 at, Vec3 from) => Narrow ? Footholds.ChooseTight(at, from) : Footholds.Choose(at, from);

    private static double Dot(Vec2 a, Vec2 b) => a.X * b.X + a.Y * b.Y;
    private static double Vec2Cross(Vec2 a, Vec2 b) => a.X * b.Y - a.Y * b.X;
}
