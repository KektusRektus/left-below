using System;
using System.Collections.Generic;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim;

/// <summary>Something an arm put on the floor again: a find or a spare.</summary>
public sealed class Dropped
{
    public SalvageKind? Find { get; init; }
    public Spare? Spare { get; init; }
    public required Vec3 At { get; init; }
    public double Yaw { get; init; }
    /// <summary>Somebody took it.</summary>
    public bool Gone { get; internal set; }
    internal int Prim { get; init; }
    public string Name => Find?.Name ?? Spare!.Kind.Name;
    public double Mass => Find?.Mass ?? Spare!.Kind.Mass;
}

/// <summary>What is in the basket of an arm: put down, picked up again, and used on this unit or one beside it.</summary>
public sealed partial class World
{
    private readonly List<Dropped> _put = new();
    /// <summary>In the order it was put down, what is gone included.</summary>
    public IReadOnlyList<Dropped> PutDown => _put;

    /// <summary>How long changing a battery takes, against picking something up.</summary>
    private const double SwapTime = 1.8;

    /// <summary>What lies in a place of the basket: the spares first, then the finds.</summary>
    private static bool At(WalkerRobot w, int place, out Spare? spare, out SalvageKind? find)
    {
        (spare, find) = (null, null);
        if (place < 0 || place >= w.Spares.Count + w.Basket.Count) return false;
        if (place < w.Spares.Count) spare = w.Spares[place]; else find = w.Basket[place - w.Spares.Count];
        return true;
    }

    /// <summary>Puts one thing out of the basket on the floor before the unit.</summary>
    public string Drop(WalkerRobot w, int place)
    {
        if (w.Params.Loadout.Arm is null) return "ARM not fitted";
        if (!w.Armed || w.Fallen || w.Airborne || w.Limp is not null) return "ARM: unit not upright";
        if (w.ArmJob is { } busy) return $"ARM: busy, {busy.What}";
        if (!At(w, place, out Spare? spare, out SalvageKind? find)) return "ARM: basket empty";
        string name = find?.Name ?? spare!.Kind.Name;
        Vec3 size = find?.Size ?? spare!.Kind.Size;
        if (Free(w, size) is not { } at) return $"ARM: no room to put down {name}";
        if (spare is not null) w.Spares.RemoveAt(place); else w.Basket.RemoveAt(place - w.Spares.Count);
        Lay(find, spare, at, w.Attitude.Yaw);
        Report(new WorldEvent(Time, "pickup", at));
        return $"ARM: {name} on the floor";
    }

    private void Lay(SalvageKind? find, Spare? spare, Vec3 at, double yaw)
    {
        int prim = find is not null && Looks.WorkModels.HasFind(find.Name) ? ((Terrain)Terrain).AddDrawn(at, find.Size, Mat3.FromYawPitchRoll(yaw, 0, 0), find.Material, "salvage", ghost: true) : ((Terrain)Terrain).AddGhost(at, find?.Size ?? spare!.Kind.Size, Mat3.FromYawPitchRoll(yaw, 0, 0),
            find?.Material ?? (spare!.Kind.Battery ? Levels.Materials.BlueHdpe : Levels.Materials.PaintedSteel), "salvage");
        _put.Add(new Dropped { Find = find, Spare = spare, At = at, Yaw = yaw, Prim = prim });
    }

    /// <summary>A place on the floor within the arm's reach with nothing on it, straight ahead if there is one.</summary>
    private Vec3? Free(WalkerRobot w, Vec3 size)
    {
        Vec3 s = Shoulder(w);
        double yaw = w.Attitude.Yaw, reach = w.Params.Loadout.Arm!.Reach;
        foreach (double far in new[] { 0.55, 0.75, 0.35 })
            foreach (double turn in new[] { 0, 0.5, -0.5, 1.0, -1.0 })
            {
                double x = s.X + far * reach * Math.Cos(yaw + turn), y = s.Y + far * reach * Math.Sin(yaw + turn), z = Terrain.Height(x, y);
                if (Math.Abs(z - Terrain.Height(w.Position.X, w.Position.Y)) > 0.1 || Terrain.SolidAt(new Vec3(x, y, z + 0.04)) || Terrain.SolidAt(new Vec3(x, y, z + 0.15)) || Walled(s, new Vec3(x, y, z + 0.1))) continue;
                bool taken = false;
                foreach (Dropped d in _put) taken |= !d.Gone && MathUtil.Hypot(d.At.X - x, d.At.Y - y) < 0.13;
                if (!taken) return new Vec3(x, y, z + size.Z / 2);
            }
        return null;
    }

    /// <summary>What a thing in the basket could be used for from here: on the unit itself, and on every one in reach. A find or a
    /// flat battery: nothing.</summary>
    public List<ArmOption> UsesOf(WalkerRobot w, int place)
    {
        var l = new List<ArmOption>();
        if (w.Params.Loadout.Arm is not { } arm || !At(w, place, out Spare? spare, out _) || spare is null) return l;
        ArmTask task = spare.Kind.Battery ? ArmTask.Swap : ArmTask.Load;
        bool Helps(Robots.IRobot r) => spare.Missing(r) > (spare.Kind.Battery ? 0.01 : 0.5);
        if (Helps(w)) l.Add(new(task, "itself", place, 0, 0, w));
        Vec3 s = Shoulder(w), fwd = Mat3.FromQuat(w.Attitude) * Vec3.UnitX;
        foreach (Robots.IRobot o in _units)
        {
            if (ReferenceEquals(o, w) || _derelicts.Contains(o) || o.Trapped || !Helps(o) || Walled(s, o.Position)) continue;
            double dx = o.Position.X - s.X, dy = o.Position.Y - s.Y, away = MathUtil.Hypot(dx, dy), ahead = dx * fwd.X + dy * fwd.Y;
            if (away > arm.Reach + HalfOf(o) || Math.Abs(o.Position.Z - s.Z) > arm.Reach + 0.25 || ahead < -0.05 - 0.3 * away) continue;
            l.Add(new(task, NameOf(o), place, away, Math.Atan2(fwd.X * dy - fwd.Y * dx, ahead), o) { At = o.Position });
        }
        l.Sort((a, b) => a.Away.CompareTo(b.Away));
        return l;
    }

    /// <summary>From the middle of a unit to where an arm can work on it [m].</summary>
    private static double HalfOf(Robots.IRobot o) => o is WalkerRobot b ? 0.5 * MathUtil.Hypot(b.Params.Chassis.BodySize.X, b.Params.Chassis.BodySize.Y) : 0.05;

    /// <summary>The arm puts a thing out of the basket into a unit (<see cref="UsesOf"/>).</summary>
    public string Use(WalkerRobot w, ArmOption choice)
    {
        if (!w.Armed || w.Fallen || w.Airborne || w.Limp is not null) return "ARM: unit not upright";
        if (w.ArmJob is { } busy) return $"ARM: busy, {busy.What}";
        if (UsesOf(w, choice.Index).Find(choice.SameAs) is not { Unit: { } on } now || !At(w, now.Index, out Spare? it, out _)) return $"ARM: {choice.What} out of reach";
        bool self = ReferenceEquals(on, w);
        string who = self ? "self" : now.What;
        double time = w.Params.Loadout.Arm!.Grab * (it!.Kind.Battery ? SwapTime : 1);
        w.ArmJob = new ArmJob(now.Task, now.What, -1, Time, Time + time, w.Position, on, on.Position)
        {
            At = self ? null : now.At,
            Finish = () =>
            {
                bool dead = !CanRun(on);
                double was = it.Left;
                it.Into(on);
                Report(new WorldEvent(Time, "patched", on.Position));
                if (!it.Kind.Battery)
                {
                    if (it.Left < 0.5) w.Spares.Remove(it);
                    return $"ARM: {it.Kind.Name} loaded, {who}, {was - it.Left:F0} pcs";
                }
                if (dead && on is { Integrity: > 0 } && on.Battery.Soc > 0.001 && on is not Robots.Hopper { Broken: true }) SetUpright(w, on); // (it starts again)
                return $"ARM: battery changed, {who}, {on.Battery.Soc * 100:F0} %. Old one {it.Left * 100:F0} %";
            },
        };
        return it.Kind.Battery ? $"ARM: changing battery, {who}, {time:F0} s. Hold position" : $"ARM: loading {it.Kind.Name}, {who}, {time:F0} s. Hold position";
    }

    /// <summary>What lies on the floor, for the next time.</summary>
    /// <param name="all">The job's own things too (a save in the middle of a run).</param>
    private List<DroppedState> KeepDropped(bool all)
    {
        var l = new List<DroppedState>();
        foreach (Dropped d in _put)
            if (!d.Gone && (all || !ReferenceEquals(d.Find, Site.Recorder))) l.Add(new DroppedState(d.Spare?.Kind.Id ?? d.Find!.Name, d.Spare?.Left ?? 1, d.At, d.Yaw));
        return l;
    }

    private void Recall(IReadOnlyList<DroppedState> l)
    {
        foreach (DroppedState d in l)
        {
            Spare? spare = SpareKind.Find(d.What) is { } k ? new Spare { Kind = k, Left = d.Left } : null;
            SalvageKind? find = spare is null ? SalvageKind.Named(d.What) : null;
            if (spare is not null || find is not null) Lay(find, spare, d.At, d.Yaw);
        }
    }
}
