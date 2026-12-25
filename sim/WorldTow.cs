using System;
using System.Collections.Generic;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim;

/// <summary>Towing: the arm hooks another unit on a strap, it goes limp (<see cref="LimpBody"/>) and is dragged behind.
/// Let go, one that still works is set on its feet; a wreck stays lying.</summary>
public sealed partial class World
{
    /// <summary>The arm hooks a strap on something this much further away than it reaches; to one down a pit, further yet [m].</summary>
    private const double StrapReach = 0.2, PitReach = 0.55;

    /// <summary>It would run if it stood on its feet (a hopper switches off when it tips over).</summary>
    public static bool CanRun(IRobot r) => r.Integrity > 0 && r.Battery.Soc > 0.001 && (r is Hopper h ? !h.Broken : r.Armed);

    /// <summary>Hooks <paramref name="o"/> behind <paramref name="w"/>.</summary>
    /// <param name="behind">Put there at once (they came by the lift).</param>
    internal void Hitch(WalkerRobot w, IRobot o, bool behind = false)
    {
        LimpBody l = o.Limp ?? o.GoLimp(FloorFor(o));
        if (l.By is { } other) other.Towing = null;
        l.By = w;
        w.Towing = o;
        if (behind)
        {
            Vec3 back = Mat3.FromQuat(w.Attitude) * Vec3.UnitX * -(Strap(w) + l.Half);
            l.Place(new Vec3(w.Position.X + back.X, w.Position.Y + back.Y, Terrain.Height(w.Position.X, w.Position.Y) + 0.1), l.Attitude);
        }
        l.HookFrom(w.Position);
    }

    /// <summary>The unit goes limp to be towed, and draws its legs in two seconds later.</summary>
    /// <returns>What came of it.</returns>
    public string Fold(IRobot o)
    {
        if (o.Limp is not null) return o.Limp.Folds ? "Already folded" : "Already limp";
        if (!CanRun(o)) return "No response from unit";
        if (o.Airborne) return "Unit must be on the ground";
        if (o is WalkerRobot { Towing: not null } w) w.ArmReport = Unhitch(w);
        if (o is WalkerRobot p) p.Pilot?.StartOver();
        o.GoLimp(FloorFor(o)).Fold();
        return "Folding. Standby, drive off";
    }

    /// <summary>A folded unit switches off everything but its network.</summary>
    public string Sleep(IRobot o)
    {
        if (o.Limp is not { Folds: true } l) return "Not folded";
        if (!CanRun(o)) return "No response from unit";
        if (l.Asleep) return "Already in deep sleep";
        l.Asleep = true;
        if (o is WalkerRobot w)
        {
            w.SirenOn = false;
            if (w.Turret is { } t) t.On = false;
            w.CameraOut.Clear();
        }
        else if (o is Hopper h) h.CameraOut.Clear();
        return "Deep sleep. Network only";
    }

    /// <summary>Back to standby.</summary>
    public string Wake(IRobot o)
    {
        if (o.Limp is not { Asleep: true } l) return "Not asleep";
        if (!CanRun(o)) return "No response from unit";
        l.Asleep = false;
        return "Awake. Standby";
    }

    /// <summary>A folded unit says now and then that it is there: nothing else may come from it.</summary>
    private void Beat(IRobot o)
    {
        // (one at a time: out of range they do not pile up)
        if (o.Limp is { Folds: true } l && CanRun(o) && o.Radio is { Queued: 0 } link && Time - link.LastAckTime >= BeatPeriod) link.Push(new BeatPacket { Time = Time, Asleep = l.Asleep });
    }
    private const double BeatPeriod = 0.25;

    /// <summary>A folded unit stands up again, on a strap or not.</summary>
    public string Unfold(IRobot o)
    {
        if (o.Limp is not { Folds: true } l) return "Not folded";
        if (!CanRun(o)) return "No response from unit";
        Vec3 to = l.By?.Position ?? o.Position;
        CutLoose(o);
        SetBeside(o, o, Free(o.Position, to), o.Attitude.Yaw);
        return "Unit upright";
    }

    /// <summary>The floor as a limp unit feels it: a hole is as good as covered.</summary>
    private Func<double, double, double> FloorFor(IRobot o) => (x, y) =>
    {
        double z = Terrain.Height(x, y);
        // (level with the unit that pulls it)
        return o.Limp?.By is { } by && z < Terrain.Height(by.Position.X, by.Position.Y) - 0.15 ? Terrain.Height(by.Position.X, by.Position.Y) : z;
    };

    /// <summary>From the middle of the unit that tows to the hook [m].</summary>
    private static double Strap(WalkerRobot w) => 0.5 * MathUtil.Hypot(w.Params.Chassis.BodySize.X, w.Params.Chassis.BodySize.Y) + 0.12;

    private static double MassOf(IRobot r) => r is WalkerRobot w ? w.Params.Chassis.BodyMass : ((Hopper)r).Params.BodyMass;

    /// <summary>How fast a unit goes with this behind it, 1 = as fast as ever.</summary>
    public static double TowPace(WalkerRobot w, IRobot o) => Math.Clamp(1 / (1 + 0.6 * MassOf(o) / MassOf(w)), 0.35, 1);

    /// <summary>Lets go of what is towed.</summary>
    /// <returns>What came of it.</returns>
    private string Unhitch(WalkerRobot w)
    {
        if (w.Towing is not { } o) return "";
        w.Towing = null;
        if (o.Limp is not { } l || !ReferenceEquals(l.By, w)) return "";
        // on this side of the furniture it may just be lying in
        Vec2 at = Free(o.Position, w.Position);
        if (!CanRun(o) || l.Folds)
        {
            l.Place(new Vec3(at.X, at.Y, Math.Max(l.Position.Z, Terrain.Height(at.X, at.Y) + 0.02)), l.Attitude);
            l.By = null;
            return $"ARM: {NameOf(o)} released{(l.Folds ? ", still folded" : "")}";
        }
        l.By = null;
        SetBeside(w, o, at, o.Attitude.Yaw);
        return $"ARM: {NameOf(o)} released, upright";
    }

    /// <summary>The nearest free place to <paramref name="at"/> on the way to <paramref name="to"/>.</summary>
    private Vec2 Free(Vec3 at, Vec3 to)
    {
        double level = Terrain.Height(to.X, to.Y);
        for (int i = 0; i <= 12; i++)
        {
            double u = i / 12.0, x = at.X + (to.X - at.X) * u, y = at.Y + (to.Y - at.Y) * u;
            bool free = true;
            for (int k = 0; k < 9 && free; k++)
            {
                double px = x + (k % 3 - 1) * 0.08, py = y + (k / 3 - 1) * 0.08, h = Terrain.Height(px, py);
                free = Math.Abs(h - level) < 0.15 && !Terrain.SolidAt(new Vec3(px, py, h + 0.05)) && !Terrain.SolidAt(new Vec3(px, py, h + 0.15));
            }
            if (free) return new Vec2(x, y);
        }
        return new Vec2(to.X, to.Y);
    }

    /// <summary>Every millisecond: the strap draws, and what is limp falls, slides and lies.</summary>
    private void StepLimp()
    {
        foreach (IRobot o in _units)
        {
            if (o.Limp is not { } l) continue;
            Vec3 pull = Vec3.Zero, push = Vec3.Zero;
            if (l.By is { } w)
            {
                Vec3 from = w.Position + new Vec3(0, 0, 0.04), d = from - l.HookAt;
                double far = d.Length, slack = far - Strap(w);
                if (slack > 0)
                {
                    Vec3 u = d * (1 / far), way = l.Velocity - w.Velocity;
                    pull = u * Math.Clamp(150 * slack - 12 * Vec3.Dot(way, u), 0, 40);
                }
                // not under the wheels
                double dx = l.Position.X - w.Position.X, dy = l.Position.Y - w.Position.Y, flat = MathUtil.Hypot(dx, dy), near = 0.8 * (Strap(w) + l.Half);
                if (flat < near && flat > 1e-6) push = new Vec3(dx / flat, dy / flat, 0) * (40 * (near - flat));
            }
            Vec3 was = l.Position;
            l.Step(pull, push);
            // folded by itself it knows how it lies
            if (l.By is null && l.Folds && o is WalkerRobot self) self.Believe(self.Estimator.Position + l.Position - was, self.Estimator.Attitude);
            if (l.By is not null) l.Dragged += MathUtil.Hypot(l.Position.X - was.X, l.Position.Y - was.Y);
            o.FollowLimp();
        }
    }

    /// <summary>A few times a second: whether the strap still holds, what the towed one believes, and who hears it.</summary>
    private void StepTow(WalkerRobot w)
    {
        if (w.Towing is not { } o) return;
        if (o.Limp is not { } l || !ReferenceEquals(l.By, w)) { w.Towing = null; return; } // repaired, or started again
        if (!w.Armed || w.Fallen || w.Trapped) { w.ArmReport = Unhitch(w); return; }
        if (o is WalkerRobot t)
        {
            // it knows where the other one has it
            double yaw = w.Attitude.Yaw, turn = w.Estimator.Attitude.Yaw - yaw, c = Math.Cos(turn), s = Math.Sin(turn);
            Vec3 d = o.Position - w.Position;
            t.Believe(w.Estimator.Position + new Vec3(c * d.X - s * d.Y, s * d.X + c * d.Y, d.Z), Quat.FromAxisAngle(Vec3.UnitZ, turn) * o.Attitude);
        }
        if (l.Dragged < 0.5) return;
        l.Dragged = 0;
        Report(new WorldEvent(Time, "drag", o.Position));
        Noise(o.Position, 5, 2);
    }

    /// <summary>The strap comes off without a word: one of the two leaves the floor.</summary>
    private static void CutLoose(IRobot r)
    {
        if (r is WalkerRobot { Towing: { } o } w) { w.Towing = null; if (ReferenceEquals(o.Limp?.By, w)) o.Limp!.By = null; }
        if (r.Limp is { By: { } by } l) { by.Towing = null; l.By = null; }
    }

    /// <summary>A wall (not mere furniture) between the arm and what it would hook.</summary>
    private bool Walled(Vec3 a, Vec3 b)
    {
        if (_ground is null) return false;
        for (int i = 1; i < 12; i++) if (_ground.Inside(a + (b - a) * (i / 12.0) + new Vec3(0, 0, 0.1), p => p.Kind == "wall")) return true;
        return false;
    }
}
