using System;
using System.Collections.Generic;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Looks;

/// <summary>Where an arm is and what it is at, whichever of them it is; how it looks there is <see cref="RigModel"/>'s.</summary>
public static class ArmModel
{
    /// <summary>For the arm this unit has.</summary>
    public static Vec3 Mount(WalkerParams p) => RigModel.Mount(p.Chassis, p.Loadout.Arm ?? new ArmParams());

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
        double t = time - job.Started, far = Math.Max(1e-6, d.Length), k = Math.Min((w.Params.Loadout.Arm is { Model: not "arm" } big ? 0.9 * big.Hand.Wrist : 0.96 * new HandParams().Wrist), far) / far;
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
}
