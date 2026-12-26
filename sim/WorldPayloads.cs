using System;
using System.Collections.Generic;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim;

/// <summary>A lure on the floor.</summary>
public sealed class Decoy
{
    public required Vec3 At { get; init; }
    public required double Until { get; init; }
    internal double Next;
}

/// <summary>A directional mine on the floor: live a few seconds after it was set, fires at what comes before it.</summary>
public sealed class Claymore
{
    public required Vec3 At { get; init; }
    public required Vec3 Facing { get; init; }
    public required double LiveAt { get; init; }
    public bool Spent { get; internal set; }
}

/// <summary>What units leave behind, throw and fire (the operator's commands must already have arrived).</summary>
public sealed partial class World
{
    private double _payloadClock;
    private readonly List<Decoy> _decoys = new();
    private readonly List<Claymore> _claymores = new();
    private readonly Rng _payloadRng = new(4447);
    public IReadOnlyList<Decoy> Decoys => _decoys;
    public IReadOnlyList<Claymore> Claymores => _claymores;

    public const double DecoyTime = 60, DecoyRange = 9, ClaymoreRange = 3.0, ClaymoreDelay = 4;
    /// <summary>It covers what is in front of it within this much (cosine of the half-angle), and goes off when something is this near [m].</summary>
    public const double ClaymoreCone = 0.8, ClaymoreTrigger = 0.8 * ClaymoreRange;

    public bool DropDecoy(WalkerRobot w)
    {
        if (w.DecoysLeft <= 0 || !w.Awake) return false;
        w.DecoysLeft--;
        _decoys.Add(new Decoy { At = OnFloor(w.Position), Until = Time + DecoyTime, Next = Time + 3 });
        return true;
    }

    public bool SetClaymore(WalkerRobot w)
    {
        if (w.MinesLeft <= 0 || !w.Awake || w.Airborne || w.Fallen) return false;
        w.MinesLeft--;
        double yaw = w.Attitude.Yaw;
        _claymores.Add(new Claymore { At = OnFloor(w.Position) + new Vec3(0, 0, 0.06), Facing = new Vec3(Math.Cos(yaw), Math.Sin(yaw), 0), LiveAt = Time + ClaymoreDelay });
        return true;
    }

    public bool LightFlamer(WalkerRobot w)
    {
        if (w.Params.Loadout.Flamer is not { } f || w.FlamerSpent || !w.Awake) return false;
        w.FlamerSpent = true;
        w.FlameUntil = Time + f.Burn;
        Report(new WorldEvent(Time, "flame", w.Position));
        return true;
    }

    public bool SwitchSiren(WalkerRobot w)
    {
        if (w.Params.Loadout.Siren is null || !w.Awake) return false;
        w.SirenOn = !w.SirenOn;
        return true;
    }

    public bool SwitchTurret(WalkerRobot w)
    {
        if (w.Turret is not { } t || !w.Awake) return false;
        t.On = !t.On;
        return true;
    }

    private Vec3 OnFloor(Vec3 p) => new(p.X, p.Y, Terrain.Height(p.X, p.Y));

    private bool Clear(Vec3 from, Thing th, double range)
    {
        Vec3 d = th.Position - from;
        double l = d.Length;
        return l < range && (Terrain.RayAll(from, d * (1 / l), l, null) is not { } hit || hit.Material == Levels.Materials.Unknown);
    }

    private void StepPayloads(double dt)
    {
        StepDoors();
        StepCharges();
        StepLines(dt);
        StepThrown(dt);
        // (what a hopper drops it does not lift any more)
        foreach (Robots.Hopper h in _robots)
            if (h.Params.RelaysPacked is > 0 and var packed && h.Radio is { } net) h.Lift(h.Params.Loadout.Mass - Design.PartCatalogue.RelayMass * Math.Max(0, packed - net.RelaysLeft));
        foreach (WalkerRobot w in _walkers) { StepArm(w); StepTow(w); StepPatch(w); }
        for (int i = _decoys.Count - 1; i >= 0; i--)
        {
            Decoy d = _decoys[i];
            if (Time > d.Until) { _decoys.RemoveAt(i); continue; }
            if (Time < d.Next) continue;
            d.Next = Time + 1.5;
            Report(new WorldEvent(Time, "decoy", d.At));
            foreach (Thing th in _things) th.Lure(d.At, DecoyRange, Time);
        }
        foreach (Claymore c in _claymores)
        {
            if (c.Spent || Time < c.LiveAt) continue;
            bool In(Thing th)
            {
                Vec3 d = th.Position - c.At;
                double l = MathUtil.Hypot(d.X, d.Y);
                return !th.Dead && (d.X * c.Facing.X + d.Y * c.Facing.Y) > ClaymoreCone * l && Clear(c.At + new Vec3(0, 0, 0.05), th, ClaymoreRange);
            }
            bool fire = false;
            foreach (Thing th in _things) fire |= In(th) && MathUtil.Hypot(th.Position.X - c.At.X, th.Position.Y - c.At.Y) < ClaymoreTrigger;
            if (!fire) continue;
            c.Spent = true;
            foreach (Thing th in _things) if (In(th)) th.Hurt(300, Time);
            // most of it goes forward
            Blast(c.At + c.Facing * 0.3, 0.6);
        }
        foreach (WalkerRobot w in _walkers)
        {
            if (!w.Armed) { w.SirenOn = false; if (w.Turret is { } off) off.On = false; continue; }
            Mat3 r = Mat3.FromQuat(w.Attitude);
            Vec3 fwd = r * (Gimbal.Turn(w.Tilt) * Vec3.UnitX), eye = w.Position + r * w.Params.Tof.Position;
            if (Time < w.FlameUntil && w.Params.Loadout.Flamer is { } f)
            {
                Snap(eye + fwd);
                foreach (Thing th in _things)
                {
                    // (the part of it that is nearest to the jet)
                    double flat = MathUtil.Hypot(th.Position.X - eye.X, th.Position.Y - eye.Y), jet = eye.Z + flat * fwd.Z / Math.Max(0.1, MathUtil.Hypot(fwd.X, fwd.Y));
                    Vec3 d = th.Position with { Z = MathUtil.Clamp(jet, th.Position.Z - th.Tall / 2, th.Position.Z + th.Tall / 2) } - eye;
                    double l = d.Length;
                    if (th.Dead || !Clear(eye, th, f.Range + 0.5)) continue;
                    if (Vec3.Dot(d, fwd) > Math.Cos(f.Spread) * l && l < f.Range) th.Hurt(f.Harm * dt, Time);
                    else th.Repel(Time, 5);
                }
                foreach (Thing th in _things) th.Light(eye, 15, Time);
                _hazards?.Ignite(eye + fwd * 0.8, this);
            }
            if (w.SirenOn && w.Siren is { } s)
            {
                if (Time - _sirenClock >= 0.5)
                {
                    _sirenClock = Time;
                    Report(new WorldEvent(Time, "siren", w.Position));
                    Unrest?.Noise(w.Position, s.HeardRange, Time, 0.05);
                }
                foreach (Thing th in _things)
                {
                    double l = MathUtil.Hypot(th.Position.X - w.Position.X, th.Position.Y - w.Position.Y);
                    if (l < s.Range) th.Repel(Time, 1.5);
                    else th.Hear(w.Position, Time, s.HeardRange);
                }
            }
            if (w.Turret is { On: true } t) Aim(w, t, eye, dt);
        }
    }

    private double _sirenClock;

    private void Aim(WalkerRobot w, Turret t, Vec3 eye, double dt)
    {
        TurretParams p = t.Params;
        Vec3 top = w.Position + new Vec3(0, 0, w.Params.Chassis.BodySize.Z / 2 + 0.06);
        Thing? target = null;
        double best = p.Range;
        foreach (Thing th in _things)
        {
            double l = MathUtil.Hypot(th.Position.X - top.X, th.Position.Y - top.Y);
            if (!th.Dead && l < best && Clear(top, th, p.Range)) { best = l; target = th; }
        }
        t.Tracking = target is not null;
        double want = target is null ? 0 : Math.IEEERemainder(Math.Atan2(target.Position.Y - top.Y, target.Position.X - top.X) - w.Attitude.Yaw, 2 * Math.PI);
        double e = Math.IEEERemainder(want - t.Bearing, 2 * Math.PI);
        t.Bearing = Math.IEEERemainder(t.Bearing + MathUtil.Clamp(e, -p.Slew * dt, p.Slew * dt), 2 * Math.PI);
        double up = target is null ? 0 : MathUtil.Clamp(Math.Atan2(target.Position.Z - top.Z, Math.Max(0.1, best)), Looks.TurretModel.Lowest, Looks.TurretModel.Highest);
        t.Elevation += MathUtil.Clamp(up - t.Elevation, -p.Slew * dt, p.Slew * dt);
        if (target is null || Math.Abs(e) > 0.06 || t.Rounds <= 0 || Time < t.ReadyAt) return;
        t.ReadyAt = Time + p.Cycle;
        t.Rounds--;
        double shake = p.Scatter + 0.10 * Math.Min(1, w.Velocity.Length); // worse on the move
        double off = Math.Abs(e + shake * _payloadRng.NextGaussian()) * best;
        if (off < target.Girth) target.Hurt(p.Harm * (0.75 + 0.5 * _payloadRng.NextDouble()), Time);
        double a = w.Attitude.Yaw + t.Bearing;
        w.Kick(new Vec3(-Math.Cos(a), -Math.Sin(a), 0) * (0.12 / w.Params.Chassis.BodyMass), Vec3.Zero);
        Report(new WorldEvent(Time, "turret", top));
        Mat3 att = Mat3.FromQuat(w.Attitude);
        Shine(new Glow(GlowKind.Muzzle, w.Position + att * (Looks.TurretModel.Muzzle(w.Params.Chassis.BodySize, t.Bearing, t.Elevation) + Looks.TurretModel.Aim(t.Bearing, t.Elevation) * 0.04), 0.045, Time));
        Noise(top, 15, 0.5);
        _hazards?.Ignite(top, this);
    }
}
