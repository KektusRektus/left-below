using System;
using System.Collections.Generic;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim;

public enum ThrownKind { Flashbang, Grenade }

/// <summary>Something in the air or rolling on the floor that will go off.</summary>
public sealed class Thrown
{
    public required ThrownKind Kind { get; init; }
    public Vec3 At { get; internal set; }
    public Vec3 Velocity { get; internal set; }
    /// <summary>Gone off, or a dud.</summary>
    public bool Spent { get; internal set; }
    internal Vec3 From;
    internal double FiresAt, ArmsAfter;
    internal LauncherParams? Of;
}

/// <summary>Flashbangs, the grenade launcher, the sounder and the utility pack.</summary>
public sealed partial class World
{
    public const double FlashFuse = 1.6, FlashRange = 7;

    private readonly List<Thrown> _thrown = new();
    public IReadOnlyList<Thrown> Thrown => _thrown;

    /// <summary>A flashbang lobbed ahead: about 3.5 m, or until something is in the way.</summary>
    public bool ThrowFlashbang(WalkerRobot w)
    {
        if (w.FlashbangsLeft <= 0 || !w.Awake || w.Fallen) return false;
        w.FlashbangsLeft--;
        Mat3 r = Mat3.FromQuat(w.Attitude);
        Vec3 fwd = r * Vec3.UnitX, size = w.Params.Chassis.BodySize;
        Vec3 from = w.Position + r * new Vec3(size.X / 2 + 0.02, 0, size.Z / 2 + 0.03);
        _thrown.Add(new Thrown { Kind = ThrownKind.Flashbang, At = from, From = from, Velocity = w.Velocity + fwd * 4.0 + new Vec3(0, 0, 2.6), FiresAt = Time + FlashFuse });
        Report(new WorldEvent(Time, "throw", from));
        return true;
    }

    /// <summary>Where a launcher sits on a body of this size.</summary>
    internal static Vec3 LauncherMuzzle(Vec3 size) => new(size.X / 2, 0.04, size.Z / 2 + 0.03);

    /// <summary>One grenade out of the launcher.</summary>
    public bool FireLauncher(WalkerRobot w)
    {
        if (w.Params.Loadout.Launcher is not { } l || w.GrenadesLeft <= 0 || Time < w.LauncherReadyAt || !w.Awake || w.Fallen) return false;
        w.GrenadesLeft--;
        w.LauncherReadyAt = Time + l.Reload;
        Mat3 r = Mat3.FromQuat(w.Attitude);
        Vec3 dir = r * new Vec3(Math.Cos(l.Elevation + w.Tilt), 0, Math.Sin(l.Elevation + w.Tilt)), size = w.Params.Chassis.BodySize;
        Vec3 from = w.Position + r * Gimbal.Muzzle(LauncherMuzzle(size), w.Tilt);
        _thrown.Add(new Thrown { Kind = ThrownKind.Grenade, At = from, From = from, Velocity = w.Velocity + dir * l.Speed, FiresAt = Time + 6, ArmsAfter = l.ArmsAfter, Of = l });
        w.Kick(dir * (-l.Recoil / w.Params.Chassis.BodyMass), Vec3.Zero);
        Report(new WorldEvent(Time, "launch", from));
        Shine(new Glow(GlowKind.Muzzle, from + dir * 0.06, 0.04, Time));
        Noise(from, 12);
        _hazards?.Ignite(from, this);
        return true;
    }

    private void StepThrown(double dt)
    {
        const double h = 0.005;
        foreach (Thrown t in _thrown)
        {
            if (t.Spent) continue;
            for (double s = 0; s < dt - 1e-9 && !t.Spent; s += h)
            {
                t.Velocity += new Vec3(0, 0, -9.81 * h);
                Vec3 step = t.Velocity * h;
                double l = step.Length;
                if (l < 1e-9) break;
                if (Terrain.RayAll(t.At, step * (1 / l), l + 0.015, null) is not { } hit) { t.At += step; continue; }
                if (t.Kind == ThrownKind.Grenade)
                {
                    if ((t.At - t.From).Length >= t.ArmsAfter) { GoOff(t); break; }
                    t.ArmsAfter = double.PositiveInfinity; // it hit before it was armed: a dud
                    if (t.Velocity.Length < 1) { t.Spent = true; break; }
                }
                // bounces: loses most of it
                double vn = Vec3.Dot(t.Velocity, hit.Normal);
                if (vn > 0) { t.At += step; continue; }
                Vec3 along = t.Velocity - hit.Normal * vn;
                if (vn < -0.8) Report(new WorldEvent(Time, "clank", t.At));
                t.Velocity = along * 0.55 - hit.Normal * (vn * 0.35);
                if (t.Velocity.Length < 0.15) t.Velocity = Vec3.Zero;
            }
            if (!t.Spent && Time >= t.FiresAt) { if (t.Kind == ThrownKind.Flashbang) GoOff(t); else t.Spent = true; }
        }
        _thrown.RemoveAll(t => t.Spent);
    }

    private void GoOff(Thrown t)
    {
        t.Spent = true;
        Vec3 at = t.At + new Vec3(0, 0, 0.05);
        if (t.Of is { } l) { Splinter(at, l); Blast(at, l.Size); return; }
        Unrest?.Noise(at, 20, Time);
        Report(new WorldEvent(Time, "flashbang", at));
        foreach (Thing th in _things)
            if (!th.Flash(at, FlashRange, Time)) { th.Hear(at, Time, 20); th.Light(at, 15, Time); }
        foreach (Robots.IRobot r in _units) r.Camera?.Rush();
        Shine(new Glow(GlowKind.Flash, at, 0.12, Time));
        _hazards?.Ignite(at, this);
    }

    /// <summary>Splinters fly from <paramref name="at"/> in all directions, each on its own line until a wall stops it. They do not ask
    /// whose unit it is, the one that fired included.</summary>
    private void Splinter(Vec3 at, LauncherParams l)
    {
        for (int i = 0; i < l.Splinters; i++)
        {
            double up = 2 * _payloadRng.NextDouble() - 1, a = 2 * Math.PI * _payloadRng.NextDouble(), c = Math.Sqrt(1 - up * up), chance = 0.5 + _payloadRng.NextDouble();
            var d = new Vec3(c * Math.Cos(a), c * Math.Sin(a), up);
            var hit = Terrain.RayAll(at, d, l.SplinterRange, null);
            double far = hit?.T ?? l.SplinterRange;
            Robots.IRobot? unit = null;
            foreach (Robots.IRobot r in _units)
                if (Struck(r, at, d) is double t && t < far) { far = t; unit = r; }
            double share = chance * (1 - far / l.SplinterRange);
            if (unit is not null) unit.Hurt(share * l.SplinterDamage * (unit is WalkerRobot w ? w.Params.Chassis.BlastShare : 1));
            else if (hit is { Material: Materials.Unknown })
            {
                Vec3 p = at + d * far;
                foreach (Thing th in _things)
                    if (!th.Dead && MathUtil.Hypot(th.Position.X - p.X, th.Position.Y - p.Y) < th.Girth + 0.05) { th.Hurt(share * l.SplinterHarm, Time); break; }
            }
        }
    }

    /// <summary>How far along a line a unit's body lies (its box, legs and all); null when it goes past.</summary>
    private static double? Struck(Robots.IRobot r, Vec3 from, Vec3 dir)
    {
        Vec3 half = r is WalkerRobot w ? w.Params.Chassis.BodySize * 0.5 : new Vec3(0.06, 0.06, 0.15);
        double legs = r is WalkerRobot v ? 0.5 * v.Params.Chassis.RideHeight : 0;
        Mat3 m = Mat3.FromQuat(r.Attitude);
        Vec3 o = m.TransposeMultiply(from - r.Position) + new Vec3(0, 0, legs), d = m.TransposeMultiply(dir);
        half += new Vec3(0, 0, legs);
        double near = 0, far = double.MaxValue;
        foreach (var (p, q, h) in new[] { (o.X, d.X, half.X), (o.Y, d.Y, half.Y), (o.Z, d.Z, half.Z) })
        {
            if (Math.Abs(q) < 1e-9) { if (Math.Abs(p) > h) return null; continue; }
            double a = (-h - p) / q, b = (h - p) / q;
            near = Math.Max(near, Math.Min(a, b));
            far = Math.Min(far, Math.Max(a, b));
        }
        return near <= far ? near : null;
    }

    /// <summary>The sounder chirps (the operator's command must already have arrived): what comes back goes out as points,
    /// like the lidar's. Returns how many echoes there were; null while it charges or none is fitted.</summary>
    public int? Chirp(WalkerRobot w)
    {
        if (w.Sounder is not { } s || !w.Awake || Time < w.SounderReadyAt) return null;
        w.SounderReadyAt = Time + s.Recharge;
        Mat3 r = Mat3.FromQuat(w.Attitude);
        var mount = new Vec3(0, 0, w.Params.Chassis.BodySize.Z / 2 + 0.05);
        Vec3 o = w.Position + r * mount;
        var sight = new UnitSight(this) { Owner = w, PastRemains = true };
        var head = new List<float>();
        var fast = new List<float>();
        var range = new List<float>();
        for (int k = 0; k < s.Rings; k++)
        {
            double el = (-20 + 15 * k) * MathUtil.Deg;
            for (int i = 0; i < s.Around; i++)
            {
                double az = 2 * Math.PI * (i + _payloadRng.NextDouble()) / s.Around;
                Vec3 d = r * LidarGeometry.Direction(az, -el, 0);
                if (sight.RayAll(o, d, s.Range, null) is not { } hit || hit.T < 0.15) continue;
                // a smooth face sends the sound on its way unless it stands nearly square to it; rough things scatter it
                double square = Math.Abs(Vec3.Dot(d, hit.Normal));
                bool soft = hit.Leaf || hit.Material == Materials.Unknown;
                double back = soft ? 0.7 : Math.Clamp(0.12 + 1.1 * square * square, 0, 1) * Math.Clamp(1.6 - hit.T / s.Range, 0, 1);
                if (_payloadRng.NextDouble() > back) continue;
                if (hit.Material == Materials.Unknown) ThingSeen(o + d * hit.T);
                head.Add((float)az);
                fast.Add((float)-el);
                range.Add((float)(hit.T + s.Noise * (1 + 0.1 * hit.T) * _payloadRng.NextGaussian()));
            }
        }
        Report(new WorldEvent(Time, "chirp", o));
        Noise(o, s.HeardRange);
        w.Chirps++;
        if (range.Count > 0)
            w.Radio?.Push(new LidarPacket
            {
                Time = Time, Echo = true, Sequence = w.Chirps, Age = new float[range.Count], Head = head.ToArray(), Fast = fast.ToArray(), Range = range.ToArray(),
                MountPosition = mount, Tilt = 0, EstimatedPosition = w.Estimator.Position, EstimatedAttitude = w.Estimator.Attitude,
                EstimatedVelocity = w.Estimator.Velocity, Gyro = w.Estimator.Gyro, ResetCount = w.ResetCount, AppliedCorrection = w.AppliedCorrection,
            });
        return range.Count;
    }

    /// <summary>The unit stops to patch itself up with the utility pack. Moving off before it is done puts it away again.</summary>
    public bool StartPatch(WalkerRobot w)
    {
        if (w.Params.Loadout.Utility is not { } u || w.UtilitySpent || w.PatchDone is not null || !w.Awake || w.Fallen || w.Airborne) return false;
        w.PatchDone = Time + u.Time;
        w.PatchFrom = w.Position;
        return true;
    }

    private void StepPatch(WalkerRobot w)
    {
        if (w.PatchDone is not double done) return;
        if (!w.Armed || w.Fallen || MathUtil.Hypot(w.Position.X - w.PatchFrom.X, w.Position.Y - w.PatchFrom.Y) > 0.15) { w.PatchDone = null; return; }
        if (Time < done) return;
        UtilityParams u = w.Params.Loadout.Utility!;
        w.PatchDone = null;
        w.UtilitySpent = true;
        w.Mend(u.Repair);
        w.Battery.Set(Math.Min(1, w.Battery.Soc + u.Charge));
        Report(new WorldEvent(Time, "patched", w.Position));
    }
}
