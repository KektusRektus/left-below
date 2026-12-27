using System;
using System.Collections.Generic;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Sensors;
using LeftBelow.Sim.Work;

namespace LeftBelow.Sim;

/// <summary>The arms that are led by the operator, and what they can move.</summary>
public sealed partial class World
{
    private readonly List<SwitchLever> _levers = new();
    private double[] _moments = Array.Empty<double>();
    private int _led;

    public IReadOnlyList<SwitchLever> Levers => _levers;
    public void AddLever(SwitchLever l)
    {
        _levers.Add(l);
        _moments = new double[_levers.Count];
    }

    /// <summary>The operator takes a unit's arm in hand (the command must already have arrived), or puts it away again.</summary>
    /// <param name="toward">What it starts out for (null: straight ahead).</param>
    /// <returns>What it said.</returns>
    public string Lead(WalkerRobot w, Vec3? toward = null)
    {
        if (w.Params.Loadout.Arm is null) return "ARM not fitted";
        if (w.Hand is { } now) { now.Leave(); return "ARM: folding"; }
        if (!w.Armed || w.Fallen || w.Airborne || w.Limp is not null) return "ARM: unit not upright";
        if (w.Towing is not null) return "ARM holds the tow. Release it first";
        if (w.ArmJob is { } busy) return $"ARM: busy, {busy.What}";
        HandParams p = w.Params.Loadout.Arm.Hand;
        Vec3 mount = ArmModel.Mount(w.Params);
        Mat3 r = Mat3.FromQuat(w.Attitude);
        // a tall one goes down on its legs first
        bool low = p.Swivel > 0 && (toward is not { } goal || goal.Z < (w.Position + r * mount).Z + 0.25 || _works.Exists(k => !k.Finished && (k.Nearest(goal) - goal).Length < 0.01));
        Vec3 stands = w.Position - Vec3.UnitZ * (low ? w.Params.Chassis.Kneel : 0);
        Vec3 to = toward is { } at ? r.TransposeMultiply(at - stands) - mount : Vec3.UnitX;
        double yaw = Math.Clamp(Math.Atan2(to.Y, to.X), -p.Side, p.Side), up = toward is null ? 0.05 : Math.Clamp(to.Z, -0.12, 0.12);
        // as far out as there is room, short of what it goes for: nothing on the way there (a cover is thin, and behind it is a hollow)
        Vec3 way = new(Math.Cos(yaw), Math.Sin(yaw), 0);
        bool Free(double far) => ((Terrain)Terrain).Touch(stands + r * (mount + GuidedHand.Within(way * far + Vec3.UnitZ * up, w.Params.Chassis.BodySize, mount, p)), 1.5 * p.Radius) is null;
        double reach = p.Least;
        bool room = true;
        for (double far = 0.05; far <= 0.13 + p.Fingers + 1e-9 && (room = Free(far)); far += 0.015) reach = Math.Max(reach, far);
        if (!room && p.Swivel > 0 && reach <= p.Least && !Free(p.Least)) return "ARM: no room to unfold. Back off";
        Vec3 aim = GuidedHand.Within(way * reach + Vec3.UnitZ * up, w.Params.Chassis.BodySize, mount, p);
        int seed = unchecked((int)(Steps * 31) + 7919 * ++_led);
        CameraSensor eye = Eye(new CameraSensor(new CameraParams { Resolution = CameraResolution.Video, HorizontalFov = 82 * MathUtil.Deg, Led = CameraLed.On, TilesX = 2 }, new TofParams { Position = Vec3.Zero, Depression = 0 },
            new UnitSight(this) { Owner = w, Detailed = true, OnArm = true }, new Rng(seed)), w);
        w.Hand = new GuidedHand(w, p, Time, aim, new Rng(seed + 1)) { Eye = eye, Low = low, Shocked = (at, how) => Shock(w, at, how), Released = (piece, part) => LetGo(w, piece, part) };
        return "ARM: manual control";
    }

    /// <summary>With its hand out a unit only creeps.</summary>
    private static void Creep(WalkerRobot w)
    {
        if (w.Hand is not { } h) return;
        double v = w.Input.Velocity.Length;
        if (v > h.Params.Creep) w.Input.Velocity *= h.Params.Creep / v;
        w.Input.TurnRate = Math.Clamp(w.Input.TurnRate, -h.Params.CreepTurn, h.Params.CreepTurn);
    }

    private void StepHands()
    {
        bool any = false;
        foreach (WalkerRobot w in _walkers)
        {
            if (w.Hand is not { } h) { w.Input.Low = false; continue; }
            w.Input.Low = h.Low && !h.Leaving;
            if (!w.Armed || w.Fallen || w.Limp is not null || h.Gone)
            {
                if (!h.Gone) w.ArmReport = "ARM: manual control ended";
                w.Hand = null;
                continue;
            }
            // (on its way back to where it had a signal it needs its arm by its side)
            if (w.Pilot is { Steering: true } && !h.Leaving) { h.Leave(); w.ArmReport = "ARM: folding, link lost"; }
            any = true;
            h.Step(Time, FirmwareDt, (Terrain)Terrain, _levers, _moments, _works, Sounds);
            Lean(h.LeansOn.Prim, h.Tip, h.LeansOn.Force, FirmwareDt);
            Film(w, h);
        }
        if (any || _ofHands.Count > 0) StepBlades();
        for (int i = 0; i < _levers.Count; i++)
        {
            SwitchLever l = _levers[i];
            double moment = _moments[i];
            _moments[i] = 0;
            if (l.Held && !l.Give(moment) || moment == 0 && l.AtRest) continue;
            double struck = l.Step(moment, FirmwareDt);
            if (any && SwitchLever.Loud(struck) is > 0 and var loud) Sounds(new GuidedHand.Sound("lever", l.Pin, loud));
            if (Steps % (10 * FirmwareDivider) == 0 || l.AtRest || l.Held) l.Draw();
        }
    }

    /// <summary>What a hand does is heard, the harder the further.</summary>
    private void Sounds(GuidedHand.Sound s)
    {
        Report(new WorldEvent(Time, s.Kind, s.At, s.Loud));
        if (s.Kind == "grasp") return;
        double reach = s.Kind switch
        {
            "lever" => 3 + 11 * s.Loud, "saw" or "hammer" => 7 + 20 * s.Loud, "concrete_cracks" => 16, "grind" => 3 + 9 * s.Loud, "screw" => 1 + 3 * s.Loud, "bar_cut" or "jam" => 14, "shears" => 6, "drawer" => 4, _ => 1 + 4 * s.Loud,
        };
        Noise(s.At, reach, s.Kind is "saw" or "hammer" or "grind" or "screw" ? 0.12 : 0.5);
        foreach (WalkerRobot w in _walkers) if (w.Hand is { } h && (h.Tip - s.At).Length < 0.6) h.Heard(s.Loud * (s.Kind is "lever" or "saw" or "hammer" ? 1 : s.Kind == "grind" ? 0.7 : 0.4));
    }

    /// <summary>What it is at, for the operator's panel: how much of it is done, what is next, and where in the picture there is
    /// something to do.</summary>
    private static (string Name, int Done, int Of, string Next, List<HandMark> Marks) Job(WalkerRobot unit, GuidedHand h, CameraParams eye, Vec3 at, Quat turned)
    {
        var marks = new List<HandMark>();
        if (h.At is not { } w) return ("", 0, 0, "", marks);
        Mat3 r = Mat3.FromQuat(turned);
        double wide = Math.Tan(eye.HorizontalFov / 2);
        int width = eye.Width, height = eye.Height;
        bool Has(HandTool t) => Array.IndexOf(h.ToolList, t) >= 0;
        foreach (var (p, tool) in w.Marks(Has))
        {
            Vec3 d = r.TransposeMultiply(OnSide(w, unit, p) - at);
            if (d.X < 0.02) continue;
            double x = -d.Y / d.X / wide, y = -d.Z / d.X / wide * width / height;
            if (Math.Abs(x) < 1 && Math.Abs(y) < 1) marks.Add(new HandMark((x + 1) / 2, (y + 1) / 2, (int)tool, tool == h.Tool));
        }
        var (done, of) = w.Count;
        string next = "";
        if (w.Next(Has, h.Tip) is { } n) next = Has(n.Tool) ? n.What : $"{n.What}: other arm required";
        if (w.Blade && Bursts(w.Name)) next = "will explode if cut";
        return (w.Name, done, of, next, marks);
    }

    /// <summary>A place on a wall as it is on the unit's side of it.</summary>
    private static Vec3 OnSide(WorkPiece w, WalkerRobot unit, Vec3 p)
    {
        if (!w.Mirrored(unit.Position)) return p;
        Vec3 l = w.Local(p);
        return w.World(l with { Y = -l.Y });
    }

    /// <summary>How far the next step is off, and whether it can be done from here.</summary>
    private static (double? Ahead, int Range) Way(WalkerRobot w, GuidedHand h)
    {
        if (h.At is not { } at || at.Next(null, h.Tip) is not { } n) return (null, 0);
        Mat3 r = Mat3.FromQuat(w.Attitude);
        Vec3 from = r.TransposeMultiply(OnSide(at, w, n.At) - w.Position) - ArmModel.Mount(w.Params), d = from - h.Local;
        double away = MathUtil.Hypot(from.X, from.Y), most = MathUtil.Hypot(Math.Max(0, away - h.Params.Fingers), from.Z - h.Params.Rise);
        // (what its slide does by itself is not the operator's to do)
        if (h.Params.Slide > 0 && h.Slide > 0) return (null, 0);
        return (d.X * Math.Cos(h.Yaw) + d.Y * Math.Sin(h.Yaw), most > h.Params.Wrist + 0.01 ? 1 : away < h.Params.Least - 0.01 ? -1 : 0);
    }

    /// <summary>Its camera: a picture whenever the last one is through, so a weak link shows fewer of them, not late ones.</summary>
    private void Film(WalkerRobot w, GuidedHand h)
    {
        if (h.Eye is not { } eye) return;
        if (eye.Shooting)
        {
            if (eye.Continue(Time) is not { } s) return;
            (string job, int done, int of, string next, List<HandMark> marks) = Job(w, h, eye.Params, h.Shot.At, h.Shot.Turned);
            (double? ahead, int range) = Way(w, h);
            var packet = new HandPacket
            {
                Tool = (int)h.Tool, Spin = h.Spin, Heat = h.Heat, Tripped = h.Tripped, Stalled = h.Stalled, Jammed = h.Jammed, Work = job, Done = done, Of = of, Next = next, Marks = marks, Ahead = ahead, Range = range, Askew = h.Tool == HandTool.Saw && h.Askew > GuidedHand.TooAskew - 0.06,
                Time = s.Time, Sequence = ++h.Pictures, Width = s.Width, Height = s.Height, Rgb = s.Image, Tip = h.Local, Stretch = h.Stretch, Load = h.Load, Grip = h.Grip, Holding = h.Holding is not null, Touching = h.Touching,
            };
            w.Radio?.Push(packet);
            return;
        }
        if (Time < h.NextPicture || h.Out < 0.4 || h.Leaving || w.Radio?.Carries<HandPacket>() == true) return;
        h.NextPicture = Math.Max(h.NextPicture, Time - 0.01) + 1 / h.Params.Pictures;
        var (at, attitude) = h.Lens();
        h.Shot = (at, attitude);
        eye.Begin(Time, new TofPose(at, attitude, w.Velocity, Vec3.Zero), false, 0);
        foreach (Creatures.Thing th in _things) th.Light(at, 3, Time);
    }
}
