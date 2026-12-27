using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Work;

namespace LeftBelow.Sim.Looks;

/// <summary>The arms as they are drawn (tools/models/make_work.py): a base that turns, two links, a wrist, and at its end a gripper,
/// or a head with four tools that turns the one that is wanted to the front, or the head with the saw, the hammer and the shears.</summary>
public static class RigModel
{
    /// <summary>What the hand is doing, for the drawing.</summary>
    /// <param name="Yaw">Where the wrist points in the unit's frame [rad].</param>
    /// <param name="Feed">How far the bar of the saw is out beyond where it rests [m].</param>
    /// <param name="Slide">How far the head has run out on its slide [m].</param>
    public readonly record struct State(double Yaw, HandTool Tool, HandTool Before, double Changed, double Grip, double Angle, double Roll, double Feed = 0, double Slide = 0)
    {
        public static State Of(WalkerRobot w, Vec3 goal, double now)
        {
            if (w.Hand is { } h) return new State(h.Yaw, h.Tool, h.Before, h.Changed, h.Grip, h.Angle, h.Roll, h.Feed, h.Slide);
            // on its own it works with what the job takes
            bool busy = w.ArmJob is not null;
            HandTool t = w.ArmJob?.ToolAt(now) ?? w.Params.Loadout.Arm!.Hand.Tools[0];
            double turns = busy ? now - w.ArmJob!.Started : 0;
            if (busy && w.ArmJob!.Task == ArmTask.Dismantle) t = (turns % 7) switch { < 2 => HandTool.Driver, < 4 => HandTool.Grinder, < 5.5 => HandTool.Cutters, _ => t };
            // (in and out again, a cut at a time)
            double feed = t == HandTool.Saw && busy && w.ArmJob!.Deep > 0 ? w.ArmJob.Deep * Math.Clamp(Math.Min(turns % 7, 5.5 - turns % 7) / 1.5, 0, 1) : 0;
            return new State(Math.Atan2(goal.Y, goal.X), t, t, 1, t == HandTool.Shears ? turns / 1.6 % 1 : 0.5, busy ? 37 * turns % Math.Tau : 0, 0, feed);
        }
        public static readonly State Rest = new(0, HandTool.Gripper, HandTool.Gripper, 1, 0, 0, 0);
    }

    private const double NoseLean = 35 * MathUtil.Deg, NoseAt = 0.030;
    private static readonly Vec3 HeadPin = new(0.020, 0, 0.035), JawPin = new(-0.163, 0, 0.035);
    /// <summary>The bar of the saw: the middle of its nose, how long a link of it is, how many there are, and how far its teeth are apart.</summary>
    private static readonly Vec3 Nose = new(0.181, 0, -0.035);
    private const double BarLink = 0.110, Tooth = 0.018, NoseRadius = 0.036;
    private const int BarLinks = 11;

    private static (double Upper, double Fore, double Rise) Links(ArmParams a) => a.Model switch { "saw" => (0.275, 0.265, 0.072), "rig" => (0.180, 0.170, 0.045), _ => (0.155, 0.145, 0.032) };
    private static string File(ArmParams a) => a.Model == "arm" ? "hand" : a.Model;

    /// <summary>Where it stands: a design's place, or in the middle of the deck at the front.</summary>
    public static Vec3 Mount(ChassisParams c, ArmParams a)
    {
        foreach (BodyPart b in c.Fittings) if (b.Of is Design.PartCatalogue.Arm or Design.PartCatalogue.Rig or Design.PartCatalogue.Saw) return InBox(a, b.A, b.Size);
        Vec3 s = c.BodySize;
        return new Vec3(s.X / 2 - Foot(a) + 0.01, 0, s.Z / 2 + (Raised(c, a) ? Riser : 0));
    }
    /// <summary>On a low deck the saw stands on a frame this high [m]: without it, it would not get to the upper corners of a way.</summary>
    public const double Riser = 0.13;
    public static bool Raised(ChassisParams c, ArmParams a)
    {
        foreach (BodyPart b in c.Fittings) if (b.Of is Design.PartCatalogue.Saw) return false;
        return a.Model == "saw" && c.RideHeight + c.BodySize.Z / 2 < 0.18;
    }
    /// <summary>Where it stands when its box in a design has this middle.</summary>
    public static Vec3 InBox(ArmParams a, Vec3 centre, Vec3 size) => centre + new Vec3(size.X / 2 - Foot(a), 0, -size.Z / 2);
    private static double Foot(ArmParams a) => a.Model switch { "saw" => 0.062, "rig" => 0.040, _ => 0.026 };

    private static Mat3 Pitch(double yaw, double up) => Mat3.FromYawPitchRoll(yaw, -up, 0);
    private static double Mix(double a, double b, double k) => a + (b - a) * k;

    /// <summary>The wrist at a goal from the base, as far as it is out.</summary>
    public static Vec3 Wrist(Vec3 mount, double out_, Vec3 goal) => mount + goal * out_;

    /// <summary>The axes of its joints in the unit's frame and how its bodies are turned.</summary>
    private static (Vec3 Shoulder, Vec3 Elbow, Vec3 Wrist, double Yaw, double Up, Mat3 Upper, Mat3 Fore) Bones(ArmParams arm, Vec3 mount, double out_, Vec3 goal, State s)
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
        Vec3 elbow = shoulder + r1 * new Vec3(upper, 0, 0), wrist = elbow + r2 * new Vec3(fore, 0, 0);
        if (arm.Model == "saw" && Aside(s) * out_ is var aside && Math.Abs(aside) > 1e-6)
        {
            // the elbow goes round the line from the shoulder to the wrist
            Mat3 swing = About((wrist - shoulder).Normalized(), aside);
            (r1, r2) = (swing * r1, swing * r2);
            elbow = shoulder + r1 * new Vec3(upper, 0, 0);
        }
        return (shoulder, elbow, wrist, yaw, up1, r1, r2);
    }

    /// <summary>The head with the saw has its tools all round, and those that rest point back at the arm. So it hangs under the wrist and
    /// the elbow keeps to the side where they are not [rad from upright]: found by trying how deep they go into the links while a wall is cut.</summary>
    private static double Aside(State s)
    {
        double Of(HandTool t) => t switch { HandTool.Shears => -74 * MathUtil.Deg - 0.85 * Math.Abs(s.Roll), HandTool.Hammer => 76 * MathUtil.Deg, _ => s.Roll };
        return Mix(Of(s.Before), Of(s.Tool), s.Changed * s.Changed * (3 - 2 * s.Changed));
    }

    /// <summary>The same in a few rods, for what has to see past it: base, links, and what is at its end.</summary>
    public static (Vec3 From, Vec3 To, double Radius)[] Rods(ArmParams arm, Vec3 mount, double out_, Vec3 goal, State s)
    {
        var b = Bones(arm, mount, out_, goal, s);
        double link = arm.Model switch { "saw" => 0.026, "rig" => 0.018, _ => 0.011 };
        Vec3 end = b.Wrist + Pitch(Mix(0, s.Yaw, out_), Mix(0.35, 0, out_)) * new Vec3(arm.Hand.Fingers, 0, 0);
        return new[] { (mount, b.Shoulder, 0.8 * Foot(arm)), (b.Shoulder, b.Elbow, link), (b.Elbow, b.Wrist, 0.85 * link), (b.Wrist, end, arm.Model == "saw" ? 0.045 : 1.2 * link) };
    }

    /// <summary>Every body in the unit's frame, always as many and in the same order.</summary>
    /// <param name="goal">Where the wrist goes, from the base.</param>
    /// <param name="hand">Only what is at the wrist.</param>
    /// <param name="raised">It stands on its frame (<see cref="Raised"/>).</param>
    public static List<Placed> Pose(ArmParams arm, Vec3 mount, double out_, Vec3 goal, State s, bool hand = false, bool raised = false)
    {
        var l = new List<Placed>();
        string f = File(arm);
        var (shoulder, elbow, wrist, yaw, up1, r1, r2) = Bones(arm, mount, out_, goal, s);
        double look = Mix(0.35, 0, out_), at = Mix(0, s.Yaw, out_);
        if (!hand)
        {
            if (raised) l.Add(new(WorkModels.Of("riser", "riser"), mount, Mat3.Identity));
            l.Add(new(WorkModels.Of(f, "base"), mount, Mat3.FromYawPitchRoll(yaw, 0, 0)));
            // (folded over, it lies on its back: its actuator would be in the deck)
            l.Add(new(WorkModels.Of(f, "upper"), shoulder, up1 > Math.PI / 2 ? r1 * Mat3.FromYawPitchRoll(0, 0, Math.PI) : r1));
            l.Add(new(WorkModels.Of(f, "fore"), elbow, r2));
        }
        Mat3 rw = Pitch(at, look) * Mat3.FromYawPitchRoll(0, 0, (s.Roll + (f == "saw" ? Math.PI : 0)) * out_);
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
        static double Turn(HandTool t) => t switch { HandTool.Shears => 1, HandTool.Hammer => 0.5, _ => 0 };
        double k = s.Changed * s.Changed * (3 - 2 * s.Changed);
        Mat3 head = rw * About(Vec3.UnitY, Math.PI * Mix(Turn(s.Before), Turn(s.Tool), k));
        Vec3 at = wrist + rw * (HeadPin + new Vec3(s.Slide, 0, 0));
        l.Add(new(WorkModels.Of(f, "slide"), at, rw));
        l.Add(new(WorkModels.Of(f, "head"), at, head));
        double turned = s.Tool == HandTool.Saw ? s.Angle : 0, slid = turned * NoseRadius % Tooth - Tooth, feed = Math.Clamp(s.Feed, 0, BarLink * BarLinks);
        Vec3 Along(double x) => at + head * (Nose + new Vec3(x, 0, 0));
        l.Add(new(WorkModels.Of(f, "bar"), Along(feed), head));
        for (int i = 1; i <= BarLinks; i++) l.Add(new(WorkModels.Of(f, "rail"), Along(feed - Math.Min(i * BarLink, feed)), head)); // (rolled up: all of them in the first)
        l.Add(new(WorkModels.Of(f, "nose"), Along(feed), head * About(Vec3.UnitY, turned)));
        l.Add(new(WorkModels.Of(f, "run"), Along(slid), head));
        l.Add(new(WorkModels.Of(f, "run"), Along(-Tooth - slid), head, true));
        // the chisel comes out when it is its turn, and strikes
        double drawn = 0.075 * (1 - (s.Tool == HandTool.Hammer ? k : s.Before == HandTool.Hammer ? 1 - k : 0)) + (s.Tool == HandTool.Hammer ? 0.007 * (1 + Math.Sin(s.Angle)) / 2 : 0);
        l.Add(new(WorkModels.Of(f, "chisel"), at + head * new Vec3(0.035, 0, 0.205 - drawn), head * About(Vec3.UnitY, -Math.PI / 2)));
        Mat3 j = head * About(Vec3.UnitY, Math.PI);
        double open = 0.45 * (1 - (s.Tool == HandTool.Shears ? s.Grip : 0));
        l.Add(new(WorkModels.Of(f, "jaw"), at + head * JawPin, j * About(Vec3.UnitY, -open)));
        l.Add(new(WorkModels.Of(f, "jaw"), at + head * JawPin, j * About(Vec3.UnitY, open), true));
    }
}
