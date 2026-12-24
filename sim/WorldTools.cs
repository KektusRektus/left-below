using System;
using System.Collections.Generic;
using Saltopto.Sim.Hazards;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Robots.Payloads;
using Saltopto.Sim.Robots.Walkers;

namespace Saltopto.Sim;

/// <summary>A door of the level as it is now.</summary>
public sealed class DoorState
{
    public required Door Door { get; init; }
    /// <summary><see cref="Door.Shut"/>, <see cref="Door.Ajar"/>, <see cref="Door.Open"/> or <see cref="Door.Blown"/>.</summary>
    public int State { get; internal set; }
    internal double MovedAt;
    internal int Target;
}

/// <summary>A charge on the floor, counting down.</summary>
public sealed class Charge
{
    public required Vec3 At { get; init; }
    /// <summary>Where its open side looks: ahead of the unit that set it.</summary>
    public double Yaw { get; init; }
    public required double FiresAt { get; set; }
    public bool Spent { get; internal set; }
    internal double NextBeep;
}

public enum ArmTask { OpenDoor, CloseDoor, PickUp, CutWire }

/// <summary>What the arm is busy with. It is given up when the unit moves off.</summary>
public sealed record ArmJob(ArmTask Task, string What, int Index, double Started, double Done, Vec3 From);

/// <summary>Doors, manipulators, breaching charges and what is carried out.</summary>
public sealed partial class World
{
    public const double ChargeDelay = 8, ChargeSize = 1.3;
    /// <summary>A blast this big or bigger takes doors off their hinges, within this distance for each unit of size [m].</summary>
    public const double BreachSize = 1.2, BreachReach = 0.95;

    private readonly List<DoorState> _doors = new();
    private readonly List<Charge> _charges = new();
    private IReadOnlyList<SalvageItem> _salvage = Array.Empty<SalvageItem>();
    private bool[] _taken = Array.Empty<bool>();
    private BunkerLevel? _site;
    private Terrain? _ground;

    public IReadOnlyList<DoorState> Doors => _doors;
    public IReadOnlyList<Charge> Charges => _charges;
    public IReadOnlyList<SalvageItem> Salvage => _salvage;
    public bool Taken(int item) => _taken[item];

    /// <summary>Everything in the level that can be opened, blown up or carried off, as it was generated.</summary>
    public void AddFixtures(BunkerLevel level)
    {
        level.Restore();
        _site = level;
        _ground = level.Terrain;
        foreach (Door d in level.Doors) _doors.Add(new DoorState { Door = d, State = Door.Shut, Target = Door.Shut });
        _salvage = level.Salvage;
        _taken = new bool[_salvage.Count];
    }

    // ---------------------------------------------------------------- the arm

    /// <summary>Where the arm sits: the middle of the front of the body.</summary>
    private static Vec3 Shoulder(WalkerRobot w) => w.Position + Mat3.FromQuat(w.Attitude) * new Vec3(w.Params.Chassis.BodySize.X / 2, 0, 0);

    /// <summary>What the arm would do from here (null: nothing in reach), nearest first.</summary>
    public (ArmTask Task, string What, int Index)? ArmReach(WalkerRobot w)
    {
        if (w.Params.Loadout.Arm is not { } arm) return null;
        Vec3 s = Shoulder(w), fwd = Mat3.FromQuat(w.Attitude) * Vec3.UnitX;
        (ArmTask, string, int)? best = null;
        double bd = double.MaxValue;
        void Try(Vec3 at, double extra, ArmTask t, string what, int index)
        {
            double dx = at.X - s.X, dy = at.Y - s.Y, l = MathUtil.Hypot(dx, dy);
            if (l > arm.Reach + extra || l >= bd || Math.Abs(at.Z - s.Z) > arm.Reach + 0.25 || dx * fwd.X + dy * fwd.Y < -0.05 - 0.3 * l) return;
            bd = l;
            best = (t, what, index);
        }
        if (arm.Cut is not null && _hazards is { } hz)
            for (int i = 0; i < hz.Hazards.Count; i++)
            {
                Hazard h = hz.Hazards[i];
                if (h.Kind != HazardKind.Tripwire || hz.Spent(h)) continue;
                Vec3 d = h.To - h.At;
                double u = MathUtil.Clamp(Vec3.Dot(s - h.At, d) / Math.Max(1e-9, Vec3.Dot(d, d)), 0, 1);
                Try(h.At + d * u, 0, ArmTask.CutWire, "trip wire", i);
            }
        for (int i = 0; i < _salvage.Count; i++)
            if (!_taken[i]) Try(_salvage[i].At, 0, ArmTask.PickUp, _salvage[i].Kind.Name, i);
        for (int i = 0; i < _doors.Count; i++)
        {
            Door d = _doors[i].Door;
            if (_doors[i].State is not (Door.Shut or Door.Open) || _doors[i].Target != _doors[i].State) continue;
            // the nearest point of the doorway; an open one stands along the wall behind it
            Vec3 across = d.AlongX ? Vec3.UnitY : Vec3.UnitX;
            double u = MathUtil.Clamp(Vec3.Dot(s - d.At, across), -d.Width / 2, d.Width / 2);
            bool open = _doors[i].State == Door.Open;
            Try(new Vec3(d.At.X, d.At.Y, s.Z) + across * u, open ? 0.35 : 0.05, open ? ArmTask.CloseDoor : ArmTask.OpenDoor, "door", i);
        }
        return best;
    }

    /// <summary>The arm sets about the nearest thing in reach (the operator's command must already have arrived).</summary>
    /// <returns>What it said: what it started, or why it did not.</returns>
    public string UseArm(WalkerRobot w)
    {
        if (w.Params.Loadout.Arm is not { } arm) return "No manipulator fitted";
        if (!w.Armed || w.Fallen || w.Airborne) return "Arm: the unit must stand";
        if (w.ArmJob is { } busy) { w.ArmJob = null; return $"Arm: gave up on the {busy.What}"; }
        if (ArmReach(w) is not var (task, what, index)) return "Arm: nothing in reach";
        double time;
        switch (task)
        {
            case ArmTask.OpenDoor:
                DoorLock how = _doors[index].Door.Lock;
                if (how == DoorLock.Welded) return "Arm: the door is welded. It takes a charge";
                time = arm.Turn * (how == DoorLock.Rusted ? 4 : 1);
                if (how == DoorLock.Rusted) what = "rusted door";
                break;
            case ArmTask.CloseDoor: time = arm.Turn; break;
            case ArmTask.CutWire: time = arm.Cut!.Value; break;
            default:
                if (w.Carried + _salvage[index].Kind.Mass > arm.Basket + 1e-9) return $"Arm: no room for the {what} ({_salvage[index].Kind.Mass:F2} kg, basket {w.Carried:F1}/{arm.Basket:F1} kg)";
                time = arm.Grab;
                break;
        }
        w.ArmJob = new ArmJob(task, what, index, Time, Time + time, w.Position);
        return task switch
        {
            ArmTask.OpenDoor => $"Arm: opening the {what}, {time:F0} s. Hold still",
            ArmTask.CloseDoor => $"Arm: closing the door, {time:F0} s. Hold still",
            ArmTask.CutWire => $"Arm: cutting the {what}, {time:F0} s. Hold still",
            _ => $"Arm: picking up {what}, {time:F0} s. Hold still",
        };
    }

    private void StepArm(WalkerRobot w)
    {
        if (w.ArmJob is not { } j) return;
        if (!w.Armed || w.Fallen || (w.Position - j.From).Length > 0.15) { w.ArmJob = null; w.ArmReport = $"Arm: lost hold of the {j.What}"; return; }
        if (j.Task == ArmTask.OpenDoor && _doors[j.Index].Door.Lock == DoorLock.Rusted && Time - _creakClock > 3)
        {
            // it can be heard
            _creakClock = Time;
            Report(new WorldEvent(Time, "creak", w.Position));
            foreach (Creatures.Thing th in _things) th.Hear(w.Position, Time, 7);
        }
        if (Time < j.Done) return;
        w.ArmJob = null;
        switch (j.Task)
        {
            case ArmTask.OpenDoor or ArmTask.CloseDoor:
                DoorState d = _doors[j.Index];
                if (d.State == Door.Blown) return;
                d.Target = j.Task == ArmTask.OpenDoor ? Door.Open : Door.Shut;
                d.MovedAt = Time;
                if (j.Task == ArmTask.OpenDoor) Report(new WorldEvent(Time, "door", d.Door.At + new Vec3(0, 0, 0.6)));
                w.ArmReport = j.Task == ArmTask.OpenDoor ? "Arm: the door swings open" : "Arm: the door is shut";
                break;
            case ArmTask.CutWire:
                _hazards!.Disarm(_hazards.Hazards[j.Index]);
                Report(new WorldEvent(Time, "snip", w.Position));
                w.ArmReport = "Arm: wire cut. The charge is dead";
                break;
            default:
                if (_taken[j.Index]) return;
                _taken[j.Index] = true;
                SalvageItem it = _salvage[j.Index];
                _ground!.MovePrim(it.Prim, it.At with { Z = -12 });
                w.Basket.Add(it.Kind);
                Report(new WorldEvent(Time, "pickup", w.Position));
                w.ArmReport = $"Arm: {it.Kind.Name} in the basket ({w.Carried:F1} kg, worth {w.CarriedValue:F0})";
                break;
        }
    }

    private double _creakClock;

    private void StepDoors()
    {
        foreach (DoorState d in _doors)
        {
            if (d.State == d.Target || Time - d.MovedAt < 0.45) continue;
            if (d.Target == Door.Shut && d.State == Door.Ajar && InTheWay(d)) continue; // waits until the doorway is free
            d.MovedAt = Time;
            Set(d, d.State + Math.Sign(d.Target - d.State));
            if (d.State == Door.Shut) Report(new WorldEvent(Time, "door_shut", d.Door.At + new Vec3(0, 0, 0.6)));
        }
    }

    private bool InTheWay(DoorState d)
    {
        foreach (Robots.IRobot r in _units) if (MathUtil.Hypot(r.Position.X - d.Door.At.X, r.Position.Y - d.Door.At.Y) < d.Door.Width * 0.7) return true;
        foreach (Creatures.Thing t in _things) if (!t.Dead && MathUtil.Hypot(t.Position.X - d.Door.At.X, t.Position.Y - d.Door.At.Y) < 0.5) return true;
        return false;
    }

    private void Set(DoorState d, int state)
    {
        d.State = state;
        DoorPlanner.Set(_ground!, d.Door, state);
        foreach (int c in d.Door.Cells) _site!.Open[c] = state is Door.Open or Door.Blown;
        _site!.Changed();
    }

    // ---------------------------------------------------------------- charges

    /// <summary>Sets a breaching charge down where the unit stands. It goes off by itself: back away.</summary>
    public bool DropCharge(WalkerRobot w)
    {
        if (w.ChargesLeft <= 0 || !w.Armed || w.Airborne || w.Fallen) return false;
        w.ChargesLeft--;
        Vec3 at = Shoulder(w);
        if (Terrain.SolidAt(at)) at = w.Position;
        _charges.Add(new Charge { At = OnFloor(at) + new Vec3(0, 0, 0.05), Yaw = w.Attitude.Yaw, FiresAt = Time + ChargeDelay });
        Report(new WorldEvent(Time, "charge", at));
        return true;
    }

    private void StepCharges()
    {
        foreach (Charge c in _charges)
        {
            if (c.Spent) continue;
            if (Time < c.FiresAt)
            {
                if (Time >= c.NextBeep) { c.NextBeep = Time + (c.FiresAt - Time < 2.5 ? 0.25 : 1); Report(new WorldEvent(Time, "beep", c.At)); }
                continue;
            }
            c.Spent = true;
            Blast(c.At, ChargeSize, kind: "breach");
        }
    }

    /// <summary>What a blast does to the building: doors, barricades, other charges and mines close to it.</summary>
    private void Breach(Vec3 at, double size)
    {
        foreach (Charge c in _charges) if (!c.Spent && (c.At - at).Length < size) c.FiresAt = Math.Min(c.FiresAt, Time + 0.1);
        _hazards?.SetOff(at, size, Time);
        if (size < BreachSize || _ground is null) return;
        double reach = BreachReach * size;
        foreach (DoorState d in _doors)
        {
            Vec3 across = d.Door.AlongX ? Vec3.UnitY : Vec3.UnitX, to = at - d.Door.At;
            double u = MathUtil.Clamp(Vec3.Dot(to, across), -d.Door.Width / 2, d.Door.Width / 2);
            Vec3 off = to - across * u;
            if (d.State == Door.Blown || MathUtil.Hypot(off.X, off.Y) > reach) continue;
            d.Target = Door.Blown;
            Set(d, Door.Blown);
            Report(new WorldEvent(Time, "collapse", d.Door.At));
        }
        bool fell = false;
        for (int i = 0; i < _ground.Prims.Count; i++)
        {
            Prim p = _ground.Prims[i];
            if (p.Kind is not ("barricade" or "prop")) continue;
            Vec3 c = p.Center;
            if (c.Z < -5 || MathUtil.Hypot(c.X - at.X, c.Y - at.Y) > reach + 0.35) continue;
            _ground.MovePrim(i, c with { Z = -12 });
            fell = true;
        }
        if (!fell) return;
        _site?.Changed();
        Report(new WorldEvent(Time, "collapse", at));
    }

    /// <summary>What the arm's camera makes out in front of it: things to take, doors, wires; body frame.</summary>
    internal List<Protocol.Find> Look(WalkerRobot w)
    {
        var found = new List<Protocol.Find>();
        if (w.Params.Loadout.Arm is null) return found;
        Mat3 r = Mat3.FromQuat(w.Attitude);
        Vec3 eye = Shoulder(w) + new Vec3(0, 0, 0.05);
        bool Sees(Vec3 at, double range, double near)
        {
            Vec3 d = at - eye;
            double l = d.Length;
            if (l > range || Vec3.Dot(d, r * Vec3.UnitX) < 0.45 * l) return false;
            return Terrain.RayAll(eye, d * (1 / Math.Max(1e-6, l)), Math.Max(0.02, l - near), null) is null;
        }
        for (int i = 0; i < _salvage.Count; i++)
            if (!_taken[i] && Sees(_salvage[i].At, 2.2, 0.12))
                found.Add(new Protocol.Find(Protocol.FindKind.Salvage, r.TransposeMultiply(_salvage[i].At - w.Position), _salvage[i].Kind.Value, _salvage[i].Kind.Name));
        foreach (DoorState d in _doors)
            if (d.State == Door.Shut && Sees(new Vec3(d.Door.At.X, d.Door.At.Y, 0.62), 2.5, 0.35))
                found.Add(new Protocol.Find(Protocol.FindKind.Door, r.TransposeMultiply(d.Door.At - w.Position), (int)d.Door.Lock,
                    d.Door.Lock switch { DoorLock.Shut => "door", DoorLock.Rusted => "door, rusted in", _ => "door, welded" }));
        return found;
    }
}
