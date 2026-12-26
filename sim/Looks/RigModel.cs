using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Work;

namespace LeftBelow.Sim.Looks;

/// <summary>The arms as they are drawn (tools/models/make_work.py): a base that turns, two links, a wrist, and at its end a gripper,
/// or a head with four tools that turns the one that is wanted to the front, or the saw with the shears folded over it.</summary>
public static class RigModel
{
    /// <summary>What the hand is doing, for the drawing.</summary>
    /// <param name="Yaw">Where the wrist points in the unit's frame [rad].</param>
    public readonly record struct State(double Yaw, HandTool Tool, HandTool Before, double Changed, double Grip, double Angle, double Roll)
    {
        public static State Of(WalkerRobot w, Vec3 goal, double now)
        {
            if (w.Hand is { } h) return new State(h.Yaw, h.Tool, h.Before, h.Changed, h.Grip, h.Angle, h.Roll);
            // on its own it works with what the job takes
            bool busy = w.ArmJob is not null;
            HandTool t = w.Params.Loadout.Arm!.Hand.Tools[0];
            double turns = busy ? now - w.ArmJob!.Started : 0;
            if (busy && w.ArmJob!.Task == ArmTask.Dismantle) t = (turns % 7) switch { < 2 => HandTool.Driver, < 4 => HandTool.Grinder, < 5.5 => HandTool.Cutters, _ => t };
            return new State(Math.Atan2(goal.Y, goal.X), t, t, 1, 0.5, busy ? 37 * turns % Math.Tau : 0, 0);
        }
        public static readonly State Rest = new(0, HandTool.Gripper, HandTool.Gripper, 1, 0, 0, 0);
    }

    private const double NoseLean = 35 * MathUtil.Deg, NoseAt = 0.030;
    private static readonly Vec3 HeadPin = new(0.020, 0, 0.035), Blade = new(0.050, 0, -0.035), JawPin = new(-0.106, 0, 0.035);

    private static (double Upper, double Fore, double Rise) Links(ArmParams a) => a.Model switch { "saw" => (0.275, 0.265, 0.072), "rig" => (0.180, 0.170, 0.045), _ => (0.155, 0.145, 0.032) };
    private static string File(ArmParams a) => a.Model == "arm" ? "hand" : a.Model;

    /// <summary>Where it stands: a design's place, or in the middle of the deck at the front.</summary>
    public static Vec3 Mount(ChassisParams c, ArmParams a)
    {
        foreach (BodyPart b in c.Fittings) if (b.Of is Design.PartCatalogue.Arm or Design.PartCatalogue.Rig or Design.PartCatalogue.Saw) return InBox(a, b.A, b.Size);
        Vec3 s = c.BodySize;
        return new Vec3(s.X / 2 - Foot(a) + 0.01, 0, s.Z / 2);
    }
    /// <summary>Where it stands when its box in a design has this middle.</summary>
    public static Vec3 InBox(ArmParams a, Vec3 centre, Vec3 size) => centre + new Vec3(size.X / 2 - Foot(a), 0, -size.Z / 2);
    private static double Foot(ArmParams a) => a.Model switch { "saw" => 0.062, "rig" => 0.040, _ => 0.026 };

    private static Mat3 Pitch(double yaw, double up) => Mat3.FromYawPitchRoll(yaw, -up, 0);
    private static double Mix(double a, double b, double k) => a + (b - a) * k;

    /// <summary>The wrist at a goal from the base, as far as it is out.</summary>
    public static Vec3 Wrist(Vec3 mount, double out_, Vec3 goal) => mount + goal * out_;

    /// <summary>The axes of its joints in the unit's frame and how its bodies are turned.</summary>
    private static (Vec3 Shoulder, Vec3 Elbow, Vec3 Wrist, double Yaw, double Up, Mat3 Upper, Mat3 Fore) Bones(ArmParams arm, Vec3 mount, double out_, Vec3 goal)
    {
        var (upper, fore, rise) = Links(arm);
        double h = MathUtil.Hypot(goal.X, goal.Y), v = goal.Z - rise, d = Math.Clamp(MathUtil.Hypot(h, v), Math.Abs(upper - fore) + 0.02, upper + fore - 0.001);
        double line = Math.Atan2(v, h);
        double a1 = line + Math.Acos(Math.Clamp((upper * upper + d * d - fore * fore) / (2 * upper * d), -1, 1));
        double a2 = Math.Atan2(d * Math.Sin(line) - upper * Math.Sin(a1), d * Math.Cos(line) - upper * Math.Cos(a1));
        // folded: the upper link back over the deck, the other forward on top of it
        double yaw = out_ * Math.Atan2(goal.Y, goal.X), up1 = Mix(Math.PI - 0.05, a1, out_), up2 = Mix(0.13, a2, out_);
        Vec3 shoulder = mount + new Vec3(0, 0, rise);
        Mat3 r1 = Pitch(yaw, up1), r2 = Pitch(yaw, up2);
        Vec3 elbow = shoulder + r1 * new Vec3(upper, 0, 0);
        return (shoulder, elbow, elbow + r2 * new Vec3(fore, 0, 0), yaw, up1, r1, r2);
    }

    /// <summary>The same in a few rods, for what has to see past it: base, links, and what is at its end.</summary>
    public static (Vec3 From, Vec3 To, double Radius)[] Rods(ArmParams arm, Vec3 mount, double out_, Vec3 goal, State s)
    {
        var b = Bones(arm, mount, out_, goal);
        double link = arm.Model switch { "saw" => 0.026, "rig" => 0.018, _ => 0.011 };
        Vec3 end = b.Wrist + Pitch(Mix(0, s.Yaw, out_), Mix(0.35, 0, out_)) * new Vec3(arm.Hand.Fingers, 0, 0);
        return new[] { (mount, b.Shoulder, 0.8 * Foot(arm)), (b.Shoulder, b.Elbow, link), (b.Elbow, b.Wrist, 0.85 * link), (b.Wrist, end, arm.Model == "saw" ? 0.05 : 1.2 * link) };
    }

    /// <summary>Every body in the unit's frame, always as many and in the same order.</summary>
    /// <param name="goal">Where the wrist goes, from the base.</param>
    /// <param name="hand">Only what is at the wrist.</param>
    public static List<Placed> Pose(ArmParams arm, Vec3 mount, double out_, Vec3 goal, State s, bool hand = false)
    {
        var l = new List<Placed>();
        string f = File(arm);
        var (shoulder, elbow, wrist, yaw, up1, r1, r2) = Bones(arm, mount, out_, goal);
        double look = Mix(0.35, 0, out_), at = Mix(0, s.Yaw, out_);
        if (!hand)
        {
            l.Add(new(WorkModels.Of(f, "base"), mount, Mat3.FromYawPitchRoll(yaw, 0, 0)));
            // (folded over, it lies on its back: its actuator would be in the deck)
            l.Add(new(WorkModels.Of(f, "upper"), shoulder, up1 > Math.PI / 2 ? r1 * Mat3.FromYawPitchRoll(0, 0, Math.PI) : r1));
            l.Add(new(WorkModels.Of(f, "fore"), elbow, r2));
        }
        Mat3 rw = Pitch(at, look) * Mat3.FromYawPitchRoll(0, 0, s.Roll * out_);
        l.Add(new(WorkModels.Of(f, "wrist"), wrist, rw));
        if (f == "saw") Saw(l, wrist, rw, s); else if (f == "rig") Head(l, wrist, rw, s); else Gripper(l, wrist, rw, s);
        return l;
    }

    private static Mat3 About(Vec3 axis, double a) => Mat3.FromQuat(Quat.FromAxisAngle(axis, a));

    private static void Gripper(List<Placed> l, Vec3 wrist, Mat3 rw, State s)
    {
        const string f = "hand";
        Vec3 at = wrist + rw * new Vec3(0.0155, 0, 0);
        double open = 0.0135 * (1 - s.Grip) + 0.0006;
        l.Add(new(WorkModels.Of(f, "nose"), at, rw));
        l.Add(new(WorkModels.Of(f, "finger"), at + rw * new Vec3(0, 0, open), rw));
        l.Add(new(WorkModels.Of(f, "finger"), at + rw * new Vec3(0, 0, -open), rw, true));
    }

    private static void Head(List<Placed> l, Vec3 wrist, Mat3 rw, State s)
    {
        const string f = "rig";
        var axis = new Vec3(Math.Cos(NoseLean), 0, -Math.Sin(NoseLean));
        double from = (int)s.Before, to = (int)s.Tool, way = to - from;
        if (way > 2) way -= 4;
        if (way < -2) way += 4;
        double k = s.Changed * s.Changed * (3 - 2 * s.Changed);
        Mat3 nose = rw * About(axis, (from + way * k) * Math.PI / 2);
        Vec3 at = wrist + rw * new Vec3(NoseAt, 0, 0);
        Mat3 Tool(HandTool t) => nose * About(axis, -(int)t * Math.PI / 2);
        l.Add(new(WorkModels.Of(f, "nose"), at, nose));
        double Closed(HandTool t) => s.Tool == t ? s.Grip : 0;
        Mat3 g = Tool(HandTool.Gripper);
        double open = 0.018 * (1 - Closed(HandTool.Gripper)) + 0.0006;
        l.Add(new(WorkModels.Of(f, "finger"), at + g * new Vec3(0, 0, open), g));
        l.Add(new(WorkModels.Of(f, "finger"), at + g * new Vec3(0, 0, -open), g, true));
        l.Add(new(WorkModels.Of(f, "bit"), at, Tool(HandTool.Driver) * About(Vec3.UnitX, s.Tool == HandTool.Driver ? s.Angle : 0)));
        Mat3 d = Tool(HandTool.Grinder);
        l.Add(new(WorkModels.Of(f, "disc"), at + d * new Vec3(0.047, 0, 0), d * About(Vec3.UnitY, s.Tool == HandTool.Grinder ? s.Angle : 0)));
        Mat3 c = Tool(HandTool.Cutters);
        double jaw = 0.42 * (1 - Closed(HandTool.Cutters));
        l.Add(new(WorkModels.Of(f, "jaw"), at + c * new Vec3(0.045, 0, 0), c * About(Vec3.UnitY, -jaw)));
        l.Add(new(WorkModels.Of(f, "jaw"), at + c * new Vec3(0.045, 0, 0), c * About(Vec3.UnitY, jaw), true));
    }

    private static void Saw(List<Placed> l, Vec3 wrist, Mat3 rw, State s)
    {
        const string f = "saw";
        double from = s.Before == HandTool.Shears ? 1 : 0, to = s.Tool == HandTool.Shears ? 1 : 0, k = s.Changed * s.Changed * (3 - 2 * s.Changed);
        Mat3 head = rw * About(Vec3.UnitY, -Math.PI * Mix(from, to, k));
        Vec3 at = wrist + rw * HeadPin;
        l.Add(new(WorkModels.Of(f, "head"), at, head));
        l.Add(new(WorkModels.Of(f, "blade"), at + head * Blade, head * About(Vec3.UnitY, s.Tool == HandTool.Saw ? s.Angle : 0)));
        Mat3 j = head * About(Vec3.UnitY, Math.PI);
        double open = 0.45 * (1 - (s.Tool == HandTool.Shears ? s.Grip : 0));
        l.Add(new(WorkModels.Of(f, "jaw"), at + head * JawPin, j * About(Vec3.UnitY, -open)));
        l.Add(new(WorkModels.Of(f, "jaw"), at + head * JawPin, j * About(Vec3.UnitY, open), true));
    }
}
