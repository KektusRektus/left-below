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
        var p = new HandParams();
        Vec3 mount = ArmModel.Mount(w.Params.Chassis);
        Mat3 r = Mat3.FromQuat(w.Attitude);
        Vec3 to = toward is { } at ? r.TransposeMultiply(at - w.Position) - mount : Vec3.UnitX;
        double yaw = Math.Clamp(Math.Atan2(to.Y, to.X), -p.Side, p.Side), up = toward is null ? 0.05 : Math.Clamp(to.Z, -0.12, 0.12);
        // as far out as there is room, short of what it goes for
        Vec3 aim = default;
        for (double far = 0.18; far >= p.Least - 1e-9; far -= 0.03)
        {
            aim = GuidedHand.Within(new Vec3(far * Math.Cos(yaw), far * Math.Sin(yaw), up), w.Params.Chassis.BodySize, mount, p);
            if (((Terrain)Terrain).Touch(w.Position + r * (mount + aim), 2 * p.Radius) is null) break;
        }
        int seed = unchecked((int)(Steps * 31) + 7919 * ++_led);
        CameraSensor eye = Eye(new CameraSensor(new CameraParams { Resolution = CameraResolution.Video, HorizontalFov = 82 * MathUtil.Deg, Led = CameraLed.On, TilesX = 2 }, new TofParams { Position = Vec3.Zero, Depression = 0 },
            new UnitSight(this) { Owner = w, Detailed = true, OnArm = true }, new Rng(seed)), w);
        w.Hand = new GuidedHand(w, p, Time, aim, new Rng(seed + 1)) { Eye = eye };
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
            if (w.Hand is not { } h) continue;
            if (!w.Armed || w.Fallen || w.Limp is not null || h.Gone)
            {
                if (!h.Gone) w.ArmReport = "ARM: manual control ended";
                w.Hand = null;
                continue;
            }
            // (on its way back to where it had a signal it needs its arm by its side)
            if (w.Pilot is { Steering: true } && !h.Leaving) { h.Leave(); w.ArmReport = "ARM: folding, link lost"; }
            any = true;
            h.Step(Time, FirmwareDt, (Terrain)Terrain, _levers, _moments, Sounds);
            Film(w, h);
        }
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
        Noise(s.At, s.Kind == "lever" ? 3 + 11 * s.Loud : 1 + 4 * s.Loud, 0.5);
        foreach (WalkerRobot w in _walkers) if (w.Hand is { } h && (h.Tip - s.At).Length < 0.6) h.Heard(s.Loud * (s.Kind == "lever" ? 1 : 0.4));
    }

    /// <summary>Its camera: a picture whenever the last one is through, so a weak link shows fewer of them, not late ones.</summary>
    private void Film(WalkerRobot w, GuidedHand h)
    {
        if (h.Eye is not { } eye) return;
        if (eye.Shooting)
        {
            if (eye.Continue(Time) is not { } s) return;
            var packet = new HandPacket
            {
                Time = s.Time, Sequence = ++h.Pictures, Width = s.Width, Height = s.Height, Rgb = s.Image, Tip = h.Local, Stretch = h.Stretch, Load = h.Load, Grip = h.Grip, Holding = h.Holding is not null, Touching = h.Touching,
            };
            w.Radio?.Push(packet);
            return;
        }
        if (Time < h.NextPicture || h.Out < 0.4 || h.Leaving || w.Radio?.Carries<HandPacket>() == true) return;
        h.NextPicture = Math.Max(h.NextPicture, Time - 0.01) + 1 / h.Params.Pictures;
        var (at, attitude) = h.Lens();
        eye.Begin(Time, new TofPose(at, attitude, w.Velocity, Vec3.Zero), false, 0);
        foreach (Creatures.Thing th in _things) th.Light(at, 3, Time);
    }
}
