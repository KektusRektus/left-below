using System;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Robots.Walkers;

/// <summary>
/// Firmware: the gait mixer (<see cref="WalkerGait.Auto"/>). One number, <see cref="GaitMix"/>, says how much the
/// moment calls for the trot (1) rather than the crawl (0): the speed asked for, times how even the ground ahead is,
/// times how steady the body stands. The mix moves smoothly (up slowly, down quickly: caution wins); the trot's
/// speed and turn limits shrink with it, so on worsening ground it slows down first, and below a threshold it
/// changes to the crawl (between steps, with hysteresis so it does not flicker).
/// </summary>
public sealed partial class Quadruped
{
    private double _mix, _mixT = -1, _slipsSeen;
    private bool _slipped;

    /// <summary>0 = crawl, 1 = trot: how much the speed asked for, the ground ahead and the body's steadiness call
    /// for the trot (worked out also when the gait is chosen by hand, for the display).</summary>
    public double GaitMix => _mix;
    /// <summary>How much faster (or more turning) than the crawl can manage is asked for, 0..1.</summary>
    public double MixDemand { get; private set; }
    /// <summary>How even the ground ahead is (1) or broken: steps, edges, a slope, no foothold (0).</summary>
    public double MixGround { get; private set; }
    /// <summary>How steady the body is (1) or tilted, rocking or slipping (0).</summary>
    public double MixSteady { get; private set; }

    /// <summary>Above this mix the mixer trots, below <see cref="MixToCrawl"/> it crawls.</summary>
    private const double MixToTrot = 0.6, MixToCrawl = 0.35;
    /// <summary>How quickly the mix rises toward what is called for, and falls [s].</summary>
    private const double MixRise = 0.35, MixFall = 0.12;
    /// <summary>How often the ground ahead is looked at again [s].</summary>
    private const double MixLookEvery = 0.05;
    /// <summary>How much farther the mixer looks than the trot's own braking distance [m].</summary>
    private const double MixLookExtra = 0.32;

    private void ResetMixer()
    {
        _mix = 0;
        _mixT = -1;
        _slipsSeen = FootSlips;
        _slipped = false;
        MixDemand = 0;
        MixGround = MixSteady = 1;
    }

    /// <summary>Moves the mix toward what the moment calls for; called every tick before the gait is chosen.</summary>
    private void UpdateMixer()
    {
        QuadrupedParams P = Params;
        // the speed asked for: up to what the crawl does comfortably, nothing calls for the trot
        double v = Input.Velocity.Length, w = Math.Abs(Input.TurnRate);
        double dv = MathUtil.Clamp((v - 0.8 * P.MaxSpeed) / (0.5 * P.TrotMaxSpeed - 0.8 * P.MaxSpeed), 0, 1);
        double dw = MathUtil.Clamp((w - 0.8 * P.MaxTurn) / (0.5 * P.TrotMaxTurn - 0.8 * P.MaxTurn), 0, 1);
        MixDemand = Math.Max(dv, dw);
        if (_time - _mixT >= MixLookEvery || _mixT < 0)
        {
            _mixT = _time;
            MixGround = GroundAhead(v);
        }
        // steadiness: tilted or rocking, or a foot just slipped (that counts for a while)
        Vec3 up = Mat3.FromQuat(Attitude) * Vec3.UnitZ;
        double tilt = Math.Acos(MathUtil.Clamp(up.Z, -1, 1)), rock = new Vec2(AngularVelocity.X, AngularVelocity.Y).Length;
        _slipped = FootSlips != _slipsSeen;
        _slipsSeen = FootSlips;
        MixSteady = _slipped || Fallen || Trapped ? 0 : 1 - MathUtil.Clamp(Math.Max((tilt - 0.12) / 0.4, (rock - 0.8) / 3), 0, 1);
        double want = MixDemand * MixGround * MixSteady;
        _mix += (want - _mix) * Math.Min(1, Dt / (want > _mix ? MixRise : MixFall));
    }

    /// <summary>The gait the mixer picks now (with hysteresis about the current one).</summary>
    private WalkerGait MixedGait() =>
        Gait == WalkerGait.Trot ? (_mix < MixToCrawl ? WalkerGait.Crawl : WalkerGait.Trot)
            : (_mix > MixToTrot ? WalkerGait.Trot : WalkerGait.Crawl);

    /// <summary>The share (0..1) of the trot's extra speed over the crawl's it may use now: all of it on good ground,
    /// less and less as the mix falls toward the crawl.</summary>
    private double MixedTrotShare => Input.Bold ? 1 : Input.Gait == WalkerGait.Auto
        ? MathUtil.Clamp((_mix - MixToCrawl) / (MixToTrot - MixToCrawl), 0, 1) * (1 - 0.45 * Roughness) : 1;

    /// <summary>How broken the ground is that it trots over, 0 (level) to 1 (as rough as a trot takes).</summary>
    private double Roughness => MathUtil.Clamp((1 - MixGround) / RoughCost, 0, 1);

    /// <summary>How even the ground is along the way it is asked to go, as far as the trot needs to stop and a step
    /// more: 1 for level footholds all the way, less the higher the steps up and down between them are and the steeper it
    /// is, 0 where a trotting foot does not get on: a step higher than <see cref="QuadrupedParams.TrotClimb"/>, or no
    /// foothold, for longer than a step reaches over. A single lump is no reason to stop: a foot goes over or beside it.</summary>
    private double GroundAhead(double v)
    {
        QuadrupedParams P = Params;
        double c = Math.Cos(Attitude.Yaw), s = Math.Sin(Attitude.Yaw);
        Vec2 dir = v > 1e-6
            ? new Vec2(c * Input.Velocity.X - s * Input.Velocity.Y, s * Input.Velocity.X + c * Input.Velocity.Y) * (1 / v)
            : new Vec2(c, s);
        // (as far as it needs to slow down to a crawl and stop, plus the body and a step: the front feet are that far
        // ahead of where it is)
        double vt = Math.Max(_vCmd.Length, P.TrotMaxSpeed), look = vt * vt / (2 * Accel) + vt * P.SwingTime + P.StepAhead + MixLookExtra;
        double zRef = 0, worst = 0;
        int n = 0;
        foreach (QuadrupedLeg l in Legs)
            if (l.Phase == LegPhase.Stance) { zRef += l.Foot.Z; n++; }
        zRef = n > 0 ? zRef / n : Position.Z - P.StandHeight;
        var side = new Vec2(-dir.Y, dir.X);
        foreach (double off in new[] { -P.Hip.Y - P.Splay, P.Hip.Y + P.Splay })
        {
            var from = new Vec3(Position.X, Position.Y, zRef);
            int missing = 0;
            // (what begins at the end of the look is followed to where it ends)
            for (double d = 0; d <= look + 1e-9 || missing > 0; d += 0.05)
            {
                Vec2 at = new Vec2(Position.X, Position.Y) + dir * d + side * off;
                if (Footholds.Choose(at, from) is not Vec3 h || Math.Abs(h.Z - from.Z) > P.TrotClimb)
                {
                    // (a heap's worst lumps matter when it gets to them; a whole floor higher or lower, from afar)
                    if (++missing * 0.05 > (d - missing * 0.05 < look - LumpLater && !Input.Bold ? MostMissing : WholeStep)) return 0;
                    worst = Math.Max(worst, 0.6);
                    continue;
                }
                missing = 0;
                worst = Math.Max(worst, MathUtil.Clamp((Math.Abs(h.Z - from.Z) - 0.02) / (P.TrotClimb - 0.02), 0, 1));
                double slope = Math.Acos(MathUtil.Clamp(GroundNormal(h).Z, -1, 1));
                worst = Math.Max(worst, MathUtil.Clamp((slope - 8 * MathUtil.Deg) / (22 * MathUtil.Deg), 0, 1));
                from = h;
            }
        }
        return 1 - RoughCost * worst;
    }

    /// <summary>A stretch without a foothold longer than this ends the trot [m].</summary>
    private const double MostMissing = 0.2;
    /// <summary>One longer than this is no lump but a step, a wall or a pit [m]; it looks this much less far for lumps [m].</summary>
    private const double WholeStep = 0.4, LumpLater = 0.17;
    /// <summary>How much of the mix the most broken ground a trot still crosses takes away.</summary>
    private const double RoughCost = 0.35;
}
