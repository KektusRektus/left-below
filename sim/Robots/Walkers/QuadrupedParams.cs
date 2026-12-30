using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;

namespace LeftBelow.Sim.Robots.Walkers;

/// <summary>
/// A small four-legged walker (not in the reference). Body x forward, y left, z up. Each leg is two equal segments
/// (hip to knee, knee to foot); for the physics a leg is one force carrier between hip and foot: a 3D spring-damper
/// with a strength limit, a friction cone at the foot and a reach limit (|hip - foot| between
/// <see cref="MinReach"/> and <see cref="MaxReach"/>). Joint torques are not simulated.
/// </summary>
public sealed record QuadrupedParams : ChassisParams
{
    public override string Name { get; init; } = "Walker";
    /// <summary>A ridge along the top of the body (a handle over the sensor bay) this high above the top face [m]: on
    /// its back the walker never lies flat, it rests tipped onto one side, from where it can roll itself over.</summary>
    public double ShellRidge { get; init; } = 0.03;
    /// <summary>Hip of the front-left leg in the body frame [m]; the others are mirrored (FL, FR, HL, HR).</summary>
    public Vec3 Hip { get; init; } = new(0.12, 0.08, -0.03);
    /// <summary>Length of each of the two leg segments [m].</summary>
    public double Segment { get; init; } = 0.13;
    /// <summary>The knees of all four legs point back (they catch less on what lies under the belly); off: those of the hind
    /// ones forward, toward the front ones.</summary>
    public bool KneesBack { get; init; } = true;
    /// <summary>Hip to foot with the knee at its straightest (152°) and most bent (30°) [m].</summary>
    public double MaxReach => 2 * Segment * 0.97;
    public double MinReach => 0.067;
    /// <summary>Joint limits [rad]: abduction (the leg swung out sideways, + outward; far out so it can lever the
    /// body over from its back), hip swing fore and aft (0 = straight down).</summary>
    public double AbductionMin { get; init; } = -20 * System.Math.PI / 180;
    public double AbductionMax { get; init; } = 180 * System.Math.PI / 180;
    public double HipSwingMax { get; init; } = 135 * System.Math.PI / 180;
    /// <summary>A leg not standing (free) drives its foot toward where it is told; pressed into something it pushes
    /// like this spring [N/m] (up to <see cref="Strength"/>). How fast a free foot moves [m/s].</summary>
    public double FreeStiff { get; init; } = 3000;
    public double FreeSpeed { get; init; } = 1.5;
    /// <summary>Steepest the body tilts nose up or down to follow its feet (climbing) [rad], and when rearing up
    /// against an obstacle.</summary>
    public double MaxPitch { get; init; } = 35 * System.Math.PI / 180;
    public double RearPitch { get; init; } = 55 * System.Math.PI / 180;
    /// <summary>Trot: gain of the foot placement on the velocity error (Raibert) [s].</summary>
    public double TrotPlacement { get; init; } = 0.12;
    /// <summary>Standing height of the hips above the feet [m].</summary>
    public double StandHeight { get; init; } = 0.18;
    /// <summary>The highest block it tries to climb up on [m], how near it goes to it first (the middle of the body from its
    /// face) [m], and the moves it does it with, for a few heights.</summary>
    public double MostRise { get; init; } = 0.38;
    public double ClimbFrom { get; init; } = 0.21;
    /// <summary>Leaping up: the highest block [m], from how far (the middle of the body from its face) [m], how fast the leg
    /// drives can stretch a leg [m/s], and the hips over the feet in the crouch and as they leave the ground [m].</summary>
    public double MostLeap { get; init; } = 0.42;
    public double LeapFrom { get; init; } = 0.55;
    public double LegQuick { get; init; } = 3.2;
    public double LeapCrouch { get; init; } = 0.085;
    public double LeapStretch { get; init; } = 0.21;
    public IReadOnlyList<ClimbMoves> Climbs { get; init; } = ClimbMoves.Learned;

    /// <summary>Trotting, the standing feet's forces come from a convex MPC of the body (planned over a short
    /// horizon, inside each foot's friction pyramid); off (and in the crawl, rearing up or getting up) they are
    /// the hip springs below.</summary>
    public bool UseMpc { get; init; } = true;
    /// <summary>How often the MPC plans again when no foot comes down or lifts meanwhile [s].</summary>
    public double MpcPeriod { get; init; } = 0.025;
    /// <summary>Leg spring and damper, vertical and horizontal [N/m, N·s/m].</summary>
    public double StiffZ { get; init; } = 600;
    public double DampZ { get; init; } = 22;
    public double StiffXY { get; init; } = 150;
    public double DampXY { get; init; } = 12;
    /// <summary>Body attitude PD made with the standing feet [N·m/rad], [N·m·s/rad].</summary>
    public double AttitudeStiff { get; init; } = 60;
    public double AttitudeDamp { get; init; } = 1.4;
    /// <summary>Share of that attitude control used in the crawl (on three feet the hip springs hold the tilt).</summary>
    public double CrawlAttitude { get; init; } = 0.1;
    /// <summary>Most force one leg can push with [N].</summary>
    public double Strength { get; init; } = 25;
    /// <summary>Foot friction coefficient.</summary>
    public double Friction { get; init; } = 0.7;

    /// <summary>Crawl gait: before each step the body leans over the other three feet (shift), then the leg swings.</summary>
    public double ShiftTime { get; init; } = 0.15;
    public double SwingTime { get; init; } = 0.17;
    /// <summary>Farthest a foot lands in front of its hip (half a step) [m].</summary>
    public double StepAhead { get; init; } = 0.08;
    /// <summary>Longest sideways reach of a step from under the hip [m] (the stance is narrow).</summary>
    public double StepAside { get; init; } = 0.035;
    /// <summary>The feet stand this much further out than the hips [m]: a wider support area.</summary>
    public double Splay { get; init; } = 0.05;
    /// <summary>Squeeze through gaps hardly bigger than the body (see Quadruped's passage check): on or off, how much
    /// wider than the body a gap must be [m], the splay while in it (feet right under the hips) and the lowest crouch
    /// (hips over the feet) [m].</summary>
    public bool Squeeze { get; init; } = true;
    public double PassMargin { get; init; } = 0.01;
    public double PassSplay { get; init; } = -0.004;
    public double PassCrouch { get; init; } = 0.10;
    /// <summary>In a gap: how far a pair of feet steps, and how far inside the feet that stay down the body keeps while
    /// one is up [m].</summary>
    public double InchStep { get; init; } = 0.07;
    public double InchMargin { get; init; } = 0.035;
    /// <summary>Swing foot clearance over the higher of lift-off and touchdown [m].</summary>
    public double StepHeight { get; init; } = 0.06;
    /// <summary>Highest step up or down it takes in a trot, slower the higher it is [m]; for more it changes to the crawl.</summary>
    public double TrotClimb { get; init; } = 0.09;
    /// <summary>The same in the crawl [m].</summary>
    public double CrawlClimb { get; init; } = 0.13;
    /// <summary>How much a swinging foot clears what lies under its path [m].</summary>
    public double Clearance { get; init; } = 0.025;
    /// <summary>How much higher it stands on broken ground, so that the belly and the feet have more room [m].</summary>
    public double RoughStand { get; init; } = 0.02;
    /// <summary>How far inside the support triangle the body keeps its weight during a step (0 = anywhere in it,
    /// 1 = on its centroid).</summary>
    public double Lean { get; init; } = 0.4;
    /// <summary>Fastest walk [m/s] and turn [rad/s].</summary>
    public double MaxSpeed { get; init; } = 0.12;
    public double MaxTurn { get; init; } = 0.4;
    /// <summary>Fastest turn when trotting [rad/s] (the pairs re-place two feet at a time, so it turns much faster).</summary>
    public double TrotMaxTurn { get; init; } = 1.2;
    /// <summary>Sitting up: nose-up pitch [rad], height of the hind hips [m], how fast it pitches [rad/s].</summary>
    public double SitPitch { get; init; } = 25 * System.Math.PI / 180;
    public double SitHeight { get; init; } = 0.13;
    public double SitRate { get; init; } = 0.6;
    /// <summary>Trot: time a diagonal pair is in the air [s].</summary>
    public double TrotSwing { get; init; } = 0.15;
    /// <summary>Trot: all four down while the weight passes from one pair to the other [s].</summary>
    public double TrotDouble { get; init; } = 0.04;
    /// <summary>Trot: fastest walk [m/s].</summary>
    public double TrotMaxSpeed { get; init; } = 0.4;

    /// <summary>Gallop: fastest [m/s], how hard it pulls into a bend, how fast it speeds up and slows down [m/s²], and the
    /// tightest bend it takes without slowing down [m].</summary>
    public double GallopSpeed { get; init; } = 3.6;
    /// <summary>How far the body rocks with every stride of the gallop [rad], and from when in the stride its nose goes up.</summary>
    public double Rock { get; init; } = 0.08788;
    public double RockAt { get; init; } = 0;
    public double GallopTurn { get; init; } = 2.8;
    public double TurnRadius { get; init; } = 1.0;
    /// <summary>The highest thing it runs over without slowing down [m], and the highest one when it is told to dare it.</summary>
    public double GallopRise { get; init; } = 0.035;
    public double BoldRise { get; init; } = 0.09;
    public double GallopAccel { get; init; } = 2;
    public double GallopBrake { get; init; } = 2.5;
    /// <summary>How much the body leans into its own speeding up, braking and turning (1 = as much as would balance it).</summary>
    public double Sway { get; init; } = 0.4267;
    /// <summary>Gallop: one stride [s], the share of it each foot stands, and the foot placement's gain on the speed that is
    /// too much [s].</summary>
    public double Stride { get; init; } = 0.1372;
    public double StrideDuty { get; init; } = 0.5078;
    /// <summary>Running is a trot up to the first speed and a gallop from the second one [m/s], where the feet of a pair come
    /// down this share of the stride one after the other.</summary>
    public double GallopFrom { get; init; } = 1.3;
    public double GallopAll { get; init; } = 2.0;
    public double GallopApart { get; init; } = 0.06;
    /// <summary>Gallop, the body plan's weights: on tilting and nodding and how fast it nods, on the forces (per N², larger
    /// spreads the push more evenly), on the height and on the speed.</summary>
    public Vec3 GallopLevel { get; init; } = new(43.1, 81.4, 0.03);
    public double GallopEven { get; init; } = 3e-4;
    public double GallopHeight { get; init; } = 67.39;
    public double GallopHold { get; init; } = 1;
    /// <summary>So much harder while it is faster than it should be.</summary>
    public double GallopStop { get; init; } = 10;
    public double GallopPlacement { get; init; } = 0;

    // ---- as an undercarriage
    public override double RideHeight => StandHeight - Hip.Z;
    public override double Kneel => StandHeight - PassCrouch;
    public override double TopSpeed => TrotMaxSpeed;
    public override double RunSpeed => GallopSpeed;
    public override double CarefulSpeed => MaxSpeed;
    public override double TopTurn => TrotMaxTurn;
    public override double CarefulTurn => MaxTurn;
    public override double PowerRecover { get; init; } = 6.0;

    public override ILocomotion Create(ITerrain terrain, Vec2 spawn, double yaw) =>
        new Quadruped(this, terrain, new TerrainFootholds(terrain), spawn, yaw) { Input = { Gait = WalkerGait.Auto } };

    /// <summary>The joint in the back: how far it bends each way [rad] (0: the body is one piece), where it is, before the
    /// middle or behind it [m], how fast it goes [rad/s], [rad/s²] and how stiff its drive is [1/s].</summary>
    public double SpineMost { get; init; } = 0.5;
    public double SpineAtX { get; init; } = -0.02;
    public double SpineSpeed { get; init; } = 14;
    public double SpineAcceleration { get; init; } = 900;
    public double SpineDrive { get; init; } = 90;
    /// <summary>How much of the body's moment of inertia swings with the rear half.</summary>
    public double SpineShare { get; init; } = 0.25;
    /// <summary>In the gallop: how far it folds and stretches with the stride [rad], when in the stride it is half folded and
    /// folding, and how far it is folded in the middle of that [rad]. In a bend: how much of the curve the back takes.</summary>
    public double SpineSwing { get; init; } = 0.3075;
    public double SpineAt { get; init; } = 1;
    public double SpineSet { get; init; } = 0.2364;
    public double SpineTurn { get; init; } = 0.2406;
    /// <summary>How far the halves twist against each other with the stride of the gallop [rad], and when in it.</summary>
    public double SpineTwist { get; init; } = 0.01375;
    public double SpineTwistAt { get; init; } = 0.5792;
    internal Vec3 SpineAt3 => new(SpineAtX, 0, 0);
    public override Vec3? SpineJoint => SpineMost > 0 ? SpineAt3 : null;

    protected override IEnumerable<BodyPart> OwnParts(IReadOnlyList<Vec3> feet, SpineBend spine)
    {
        if (spine.Straight) yield return BodyPart.Box(Vec3.Zero, BodySize);
        else
        {
            // (the shapes have no turn of their own: the rear half as slices that follow the bend)
            double x = BodySize.X / 2, front = x - SpineAtX, rear = x + SpineAtX;
            yield return BodyPart.Box(new Vec3(SpineAtX + front / 2, 0, 0), new Vec3(front, BodySize.Y, BodySize.Z));
            for (int k = 0; k < 4; k++)
                yield return BodyPart.Box(spine.Bent(new Vec3(SpineAtX - (k + 0.5) * rear / 4, 0, 0), SpineAt3), new Vec3(rear / 4, BodySize.Y, BodySize.Z));
        }
        foreach (LegLine l in LegLines(feet, spine))
        {
            yield return BodyPart.Rod(l.Hip, l.Knee, 0.007);
            yield return BodyPart.Rod(l.Knee, l.Foot, 0.007);
        }
    }

    public override IReadOnlyList<LegLine> LegLines(IReadOnlyList<Vec3> feet, SpineBend spine = default)
    {
        var legs = new LegLine[4];
        for (int i = 0; i < 4; i++)
        {
            Vec3 hip = spine.Bent(new(i < 2 ? Hip.X : -Hip.X, (i & 1) == 0 ? Hip.Y : -Hip.Y, Hip.Z), SpineAt3);
            int side = hip.Y >= 0 ? 1 : -1;
            Vec3 foot = i < feet.Count ? feet[i] : hip + new Vec3(0, side * Splay, -StandHeight);
            Vec3 knee = hip + LegKinematics.Knee(this, foot - hip, side, hip.X > 0 || KneesBack ? -1 : 1);
            legs[i] = new(hip, knee, foot);
        }
        return legs;
    }
}
