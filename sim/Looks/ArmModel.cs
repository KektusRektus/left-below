using System;
using System.Collections.Generic;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Looks;

/// <summary>The arm's drawing (assets-src/Uarm.obj), folded in the file: a base that turns about the vertical through
/// the origin and four equal links side by side, each with a level axis at the end of the one before it, then the gripper.
/// Folded, the links lie to and fro behind the base. Only how it looks: what it reaches is in <see cref="ArmParams"/>.</summary>
public static class ArmModel
{
    /// <summary>Length of a link and height of the first axis [m].</summary>
    public const double Link = 0.075, AxisHeight = 0.008;
    public const int Links = 4;
    /// <summary>The gripper folded looks up a little, or it would be in the deck.</summary>
    private const double GripperUp = 25 * MathUtil.Deg;
    public static readonly string[] Names = { "Ubase", "U1", "U2", "U3", "U4", "Uefektor" };
    public static readonly Dictionary<string, MeshLook> Bodies = MeshLook.Load("arm", Paints.Cad);

    /// <summary>Where its base stands: in the design's place, or on the deck of a standard unit beside the lidar.</summary>
    public static Vec3 Mount(ChassisParams c)
    {
        foreach (BodyPart b in c.Fittings) if (b.Of == PartCatalogue.Arm) return InBox(b.A);
        Vec3 s = c.BodySize;
        return new Vec3(s.X / 2 - 0.03, Math.Min(0.045, s.Y / 2 - 0.013), s.Z / 2);
    }

    /// <summary>For the arm this unit has.</summary>
    public static Vec3 Mount(WalkerParams p) => p.Loadout.Arm is { Model: not "arm" } arm ? RigModel.Mount(p.Chassis, arm) : Mount(p.Chassis);

    /// <summary>Its base when the folded arm fills the catalogue's box round <paramref name="centre"/>.</summary>
    public static Vec3 InBox(Vec3 centre) => centre + new Vec3(0.028, -0.002, -0.012);

    /// <summary>How far it is stretched out for its job, 0..1.</summary>
    public static double Stretch(ArmJob? job, double time)
    {
        if (job is null) return 0;
        double s = MathUtil.Clamp(Math.Min(time - job.Started, job.Done - time) / 0.8, 0, 1);
        return s * s * (3 - 2 * s);
    }

    /// <summary>Where the gripper goes for its job, from the base: to what it works on, or as near as it comes.</summary>
    private static Vec3 Goal(WalkerRobot w, double time)
    {
        ChassisParams c = w.Params.Chassis;
        if (w.ArmJob is not { At: { } at } job) return new Vec3(0.20, 0, 0.03 - c.RideHeight - Mount(w.Params).Z);
        Vec3 d = Mat3.FromQuat(w.Attitude).TransposeMultiply(at - w.Position) - Mount(w.Params);
        // it works: to and fro, up and down
        double t = time - job.Started, far = Math.Max(1e-6, d.Length), k = Math.Min(w.Params.Loadout.Arm is { Model: not "arm" } big ? 0.9 * big.Hand.Wrist : 0.96 * Links * Link, far) / far;
        Vec3 goal = d * k, eye = w.Params.Tof.Position - Mount(w.Params);
        // it keeps its hand where its camera sees it, however high the thing is
        double before = goal.X - eye.X;
        if (before < 0.12) (before, goal) = (0.12, goal with { X = eye.X + 0.12 }); // (over the deck, or it would be under the lens)
        goal = goal with { Z = MathUtil.Clamp(goal.Z, eye.Z - 0.55 * before, eye.Z - 0.12 * before) };
        return goal + new Vec3(0, 0.012 * Math.Sin(5.1 * t), 0.016 * Math.Sin(3.4 * t));
    }

    /// <summary>What the arm is at now: how far out, and where the gripper goes.</summary>
    public static (double Out, Vec3 Goal) Now(WalkerRobot w, double time)
    {
        ChassisParams c = w.Params.Chassis;
        if (w.Hand is { } led) return (led.Out * led.Out * (3 - 2 * led.Out), led.WristGoal);
        if (w.Towing?.Limp is not { } l) return (Stretch(w.ArmJob, time), Goal(w, time));
        // it points at what hangs on the strap, over the deck
        Vec3 d = Mat3.FromQuat(w.Attitude).TransposeMultiply(l.HookAt - w.Position) - Mount(w.Params);
        double far = Math.Max(1e-6, MathUtil.Hypot(d.X, d.Y)), k = Math.Min(0.24, far) / far;
        return (1, new Vec3(d.X * k, d.Y * k, 0.05));
    }

    /// <summary>Position and turn of every body in the unit's frame, in the order of <see cref="Names"/>: from folded (0) to the
    /// gripper at <paramref name="goal"/> (1), the links in an even bend over the straight line there.</summary>
    /// <param name="level">The gripper is held level (false: it hangs down with the arm).</param>
    public static (Vec3 At, Mat3 Turn)[] Pose(Vec3 mount, double stretch, Vec3 goal, bool level = false)
    {
        double ahead = MathUtil.Hypot(goal.X, goal.Y), up = goal.Z - AxisHeight, far = Math.Min(MathUtil.Hypot(ahead, up), 0.985 * Links * Link);
        double rise = Math.Atan2(up, ahead), low = 0, high = 1.6;
        for (int i = 0; i < 40; i++)
        {
            double k = (low + high) / 2;
            if (2 * Link * (Math.Cos(0.5 * k) + Math.Cos(1.5 * k)) > far) low = k; else high = k;
        }
        Mat3 turn = PartModel.Turn(stretch * Math.Atan2(goal.Y, goal.X));
        var pose = new (Vec3, Mat3)[Names.Length];
        pose[0] = (mount, turn);
        var p = new Vec3(0, 0, AxisHeight); // the axis of the next body, in the file's axes
        for (int i = 0; i <= Links; i++)
        {
            bool back = i % 2 == 0 && i < Links; // drawn pointing backwards
            double folded = back ? Math.PI : i == Links ? GripperUp : 0, out_ = i == Links ? level ? 0 : Math.Min(0, 1.5 * rise) : rise + low * (1.5 - i);
            double a = folded + (out_ - folded) * stretch;
            Mat3 r = TurretModel.Raise(a - (back ? Math.PI : 0));
            var axis = new Vec3(0, i % 2 == 0 ? 0 : Link, AxisHeight);
            pose[i + 1] = (mount + turn * (p - r * axis), turn * r);
            p += new Vec3(0, -Math.Cos(a), Math.Sin(a)) * Link;
        }
        return pose;
    }

    /// <summary>The two fingers of a hand that is led (from, to in the unit's frame), at a pose of <see cref="Pose"/>.</summary>
    /// <param name="closed">0..1.</param>
    public static (Vec3 From, Vec3 To)[] Fingers((Vec3 At, Mat3 Turn)[] pose, double closed)
    {
        Vec3 wrist = Wrist(pose);
        Mat3 r = pose[^1].Turn;
        Vec3 ahead = r * new Vec3(0, -1, 0), up = r * Vec3.UnitZ;
        double open = 0.022 - 0.016 * closed;
        return new[] { (wrist + ahead * 0.018 + up * 0.009, wrist + ahead * 0.052 + up * open), (wrist + ahead * 0.018 - up * 0.009, wrist + ahead * 0.052 - up * open) };
    }
    public const double FingerRadius = 0.0045;

    /// <summary>The middle of the gripper's axis in a pose of <see cref="Pose"/>.</summary>
    public static Vec3 Wrist((Vec3 At, Mat3 Turn)[] pose) => pose[^1].At + pose[^1].Turn * new Vec3(0, 0, AxisHeight);
}
