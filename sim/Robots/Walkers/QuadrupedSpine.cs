using System;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;

namespace LeftBelow.Sim.Robots.Walkers;

/// <summary>
/// The joint in the back of the small walker: the front half carries the electronics and is the body frame, the rear half
/// with the hind hips swings under it (tuck) and to the sides. In the gallop it folds as the hind legs come forward and
/// stretches as they push off, so they reach further; in a bend the back follows the curve; on rubble the halves twist, and
/// the rear one lies as the ground under the hind feet does.
/// </summary>
public sealed partial class Quadruped
{
    private Vec3[] _hipsHome = Array.Empty<Vec3>();
    private double _tuckRate, _tuckKick;

    /// <summary>How the back is bent now.</summary>
    public SpineBend Spine { get; private set; }

    private void ResetSpine()
    {
        Spine = default;
        _tuckRate = _tuckKick = 0;
        for (int i = 0; i < 4; i++) (Legs[i].Hip, Legs[i].HipRate) = (_hipsHome[i], Vec3.Zero);
    }

    /// <summary>Drives the joint one tick on; the hips go with it.</summary>
    private void BendSpine()
    {
        QuadrupedParams P = Params;
        if (P.SpineMost <= 0) return;
        double tuck = 0, turn = 0, twist = 0;
        if (!Fallen && !Trapped && !Narrow && !_rearing && Passing == PassageState.Clear)
        {
            double fast = Gait == WalkerGait.Gallop ? MathUtil.Clamp((0.5 - _apart) / (0.5 - P.GallopApart), 0, 1) : 0;
            if (fast > 0)
            {
                tuck = fast * (P.SpineSet + P.SpineSwing * Math.Sin(2 * Math.PI * (_beat - P.SpineAt)));
                twist = fast * P.SpineTwist * Math.Sin(2 * Math.PI * (_beat - P.SpineTwistAt));
            }
            else
            {
                Vec3 left = Legs[2].Phase == LegPhase.Swing ? Legs[2].SwingTo : Legs[2].Foot, right = Legs[3].Phase == LegPhase.Swing ? Legs[3].SwingTo : Legs[3].Foot;
                if (Legs[2].Phase != LegPhase.Free && Legs[3].Phase != LegPhase.Free) twist = 0.7 * Math.Atan2(left.Z - right.Z, 2 * (P.Hip.Y + P.Splay));
            }
            // (the curve it goes round, over the length between its hips; on the spot it stays straight)
            double v = _vCmd.X;
            if (v > 0.1) turn = -P.SpineTurn * 2 * P.Hip.X * MathUtil.Clamp(Input.TurnRate, -P.TrotMaxTurn, P.TrotMaxTurn) / Math.Max(v, 0.3);
        }
        if (Input.Spine is { } told && !Walking) (tuck, turn, twist) = (told.Tuck, told.Turn, told.Twist);
        tuck = MathUtil.Clamp(tuck, -P.SpineMost, P.SpineMost);
        turn = MathUtil.Clamp(turn, -P.SpineMost, P.SpineMost);
        twist = MathUtil.Clamp(twist, -0.7 * P.SpineMost, 0.7 * P.SpineMost);
        double follow = Gait == WalkerGait.Gallop ? 8 : 1.5;
        // a stiff drive: it follows within its speed and its acceleration
        double w = P.SpineDrive, acc = MathUtil.Clamp(w * w * (tuck - Spine.Tuck) - 2 * w * _tuckRate, -P.SpineAcceleration, P.SpineAcceleration);
        _tuckRate = MathUtil.Clamp(_tuckRate + acc * Dt, -P.SpineSpeed, P.SpineSpeed);
        _tuckKick = acc;
        Spine = new SpineBend(Spine.Tuck + _tuckRate * Dt, Spine.Turn + MathUtil.Clamp(turn - Spine.Turn, -1.5 * Dt, 1.5 * Dt),
            Spine.Twist + MathUtil.Clamp(twist - Spine.Twist, -follow * Dt, follow * Dt));
        for (int i = 2; i < 4; i++)
        {
            Vec3 h = Spine.Bent(_hipsHome[i], P.SpineAt3);
            (Legs[i].HipRate, Legs[i].Hip) = ((h - Legs[i].Hip) * (1 / Dt), h);
        }
    }

    /// <summary>What swinging the rear half does to the rest [N·m, body frame]: it turns the other way.</summary>
    private Vec3 SpineKick => Params.SpineMost <= 0 ? Vec3.Zero : new Vec3(0, Params.SpineShare * _inertia.Y * _tuckKick, 0);

    /// <summary>A point of the body with the back as it is bent now.</summary>
    private Vec3 Bent(Vec3 p) => Params.SpineMost <= 0 ? p : Spine.Bent(p, Params.SpineAt3);
}
