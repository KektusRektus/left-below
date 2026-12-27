using System;
using System.Collections.Generic;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Work;

namespace LeftBelow.Sim;

/// <summary>A door of the level as it is now.</summary>
public sealed class DoorState
{
    public required Door Door { get; init; }
    /// <summary><see cref="Door.Shut"/>, <see cref="Door.Ajar"/>, <see cref="Door.Open"/> or <see cref="Door.Blown"/>.</summary>
    public int State { get; internal set; }
    internal double MovedAt;
    /// <summary>What has struck it from inside.</summary>
    internal int Blows;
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

public enum ArmTask { OpenDoor, CloseDoor, PickUp, CutWire, Upright, Repair, Tow, SealVent, Operate, Take, Swap, Load, Dismantle, Demolish, Rewire, Clear }

/// <summary>What the arm is busy with. It is given up when the unit moves off.</summary>
/// <param name="Unit">The unit it works on (null: it is no unit), which was at <paramref name="Was"/>.</param>
public sealed record ArmJob(ArmTask Task, string What, int Index, double Started, double Done, Vec3 From, Robots.IRobot? Unit = null, Vec3 Was = default)
{
    /// <summary>Where the gripper works (null: on the unit itself).</summary>
    public Vec3? At { get; init; }
    /// <summary>The bar of a saw goes this deep in it [m].</summary>
    public double Deep { get; init; }
    /// <summary>The tools it takes one after the other, each until this share of the time (empty: the one it always has).</summary>
    public IReadOnlyList<(HandTool Tool, double Until)> Tools { get; init; } = Array.Empty<(HandTool, double)>();
    /// <summary>The tool it has in front now (null: whichever).</summary>
    internal HandTool? ToolAt(double now)
    {
        double k = (now - Started) / Math.Max(1e-9, Done - Started);
        foreach (var (t, until) in Tools) if (k <= until) return t;
        return Tools.Count > 0 ? Tools[^1].Tool : null;
    }
    /// <summary>What comes of it, and what is said then (<see cref="ArmTask.Operate"/>).</summary>
    internal Func<string>? Finish { get; init; }
}

/// <summary>Something the arm could do from where the unit stands.</summary>
/// <param name="Index">Which door, find or trap (-1: a unit).</param>
/// <param name="Away">How far it is from the arm [m], and <paramref name="Bearing"/> to the left of straight ahead [rad].</param>
public sealed record ArmOption(ArmTask Task, string What, int Index, double Away, double Bearing, Robots.IRobot? Unit = null)
{
    /// <summary>The point it would work at.</summary>
    public Vec3 At { get; init; }
    public bool SameAs(ArmOption o) => Task == o.Task && Index == o.Index && ReferenceEquals(Unit, o.Unit);
}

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
        AddRemains(level);
        foreach (WorkSpec s in level.Works) AddWork(s.Make(), s.First);
    }

    /// <summary>One more thing to carry out than the level had.</summary>
    internal void AddSalvage(SalvageItem item)
    {
        _salvage = new List<SalvageItem>(_salvage) { item };
        Array.Resize(ref _taken, _salvage.Count);
    }

    // ---------------------------------------------------------------- the arm

    /// <summary>Where the arm sits: the middle of the front of the body.</summary>
    private static Vec3 Shoulder(WalkerRobot w) => w.Position + Mat3.FromQuat(w.Attitude) * new Vec3(w.Params.Chassis.BodySize.X / 2, 0, 0);

    /// <summary>What the arm would do from here (null: nothing in reach): the nearest thing.</summary>
    public ArmOption? ArmReach(WalkerRobot w) => ArmOptions(w) is { Count: > 0 } l ? l[0] : null;

    /// <summary>Everything the arm could do from here, nearest first; what the unit does to itself comes last.</summary>
    public List<ArmOption> ArmOptions(WalkerRobot w)
    {
        var l = new List<ArmOption>();
        if (w.Params.Loadout.Arm is not { } arm || w.Towing is not null) return l;
        Vec3 s = Shoulder(w), fwd = Mat3.FromQuat(w.Attitude) * Vec3.UnitX;
        void Try(Vec3 at, double extra, ArmTask t, string what, int index, Robots.IRobot? unit = null)
        {
            double dx = at.X - s.X, dy = at.Y - s.Y, away = MathUtil.Hypot(dx, dy), ahead = dx * fwd.X + dy * fwd.Y;
            if (away > arm.Reach + extra || Math.Abs(at.Z - s.Z) > arm.Reach + (unit is { Trapped: true } ? 0.6 : 0.25) || ahead < -0.05 - 0.3 * away) return;
            l.Add(new(t, what, index, away, Math.Atan2(fwd.X * dy - fwd.Y * dx, ahead), unit) { At = at });
        }
        if (_hazards is { } hz)
            for (int i = 0; i < hz.Hazards.Count; i++)
            {
                Hazard h = hz.Hazards[i];
                if (h.Kind != HazardKind.Tripwire || hz.Spent(h)) continue;
                Vec3 d = h.To - h.At;
                double u = MathUtil.Clamp(Vec3.Dot(s - h.At, d) / Math.Max(1e-9, Vec3.Dot(d, d)), 0, 1);
                Try(h.At + d * u, 0, ArmTask.CutWire, "tripwire", i);
            }
        for (int i = 0; i < _salvage.Count && arm.Basket > 0; i++)
            if (!_taken[i]) Try(_salvage[i].At, 0, ArmTask.PickUp, _salvage[i].Kind.Name, i);
        for (int i = 0; i < _put.Count && arm.Basket > 0; i++)
            if (!_put[i].Gone) Try(_put[i].At, 0, ArmTask.Take, _put[i].Name, i);
        for (int i = 0; i < _doors.Count; i++)
        {
            Door d = _doors[i].Door;
            if (_doors[i].State is not (Door.Shut or Door.Open) || _doors[i].Target != _doors[i].State) continue;
            // the nearest point of the doorway; an open one stands along the wall behind it
            Vec3 across = d.AlongX ? Vec3.UnitY : Vec3.UnitX;
            if (!arm.Doors) continue;
            double u = MathUtil.Clamp(Vec3.Dot(s - d.At, across), -d.Width / 2, d.Width / 2);
            bool open = _doors[i].State == Door.Open;
            Try(new Vec3(d.At.X, d.At.Y, s.Z) + across * u, open ? 0.35 : 0.05, open ? ArmTask.CloseDoor : ArmTask.OpenDoor, "door", i);
        }
        for (int i = 0; i < _works.Count; i++) if (_works[i].Carving is null && JobOf(arm, _works[i]) is { } job && Knows(_works[i].Kind)) Try(Before(_works[i], s), 0.1, job, _works[i].Name, i);
        if (Knows("wall") && WallBefore(w) is { } wall) Try(wall.Face, 0.3, ArmTask.Demolish, "concrete wall", AnyWall);
        if (Knows("furniture") && FurnitureBefore(w) is { TooDeep: false } piece) Try(piece.Face, 0.3, ArmTask.Demolish, piece.Name, AnyFurniture);
        foreach (Robots.IRobot o in _units)
        {
            if (ReferenceEquals(o, w) || !arm.Helps) continue;
            double half = HalfOf(o);
            bool deep = o.Trapped;
            if (o.Limp?.By is null && !Walled(s, o.Position)) Try(o.Position, half + (deep ? PitReach : StrapReach), ArmTask.Tow, NameOf(o), -1, o);
            if (deep || _derelicts.Contains(o)) continue;
            if (o.Fallen && CanRun(o) && o.Limp is null) Try(o.Position, half, ArmTask.Upright, NameOf(o), -1, o);
            if (Worn(o) && PackFor(w, o) is not null) Try(o.Position, half, ArmTask.Repair, NameOf(o), -1, o);
        }
        if (_site is { } level && arm.Doors)
            for (int i = 0; i < level.Vents.Count; i++)
                if (!level.Vents[i].Sealed) Try(level.Vents[i].Middle, 0.1, ArmTask.SealVent, "vent", i);
        // (a stable order for what is equally far)
        for (int i = 1; i < l.Count; i++)
            for (int k = i; k > 0 && Rank(l[k]) < Rank(l[k - 1]); k--) (l[k], l[k - 1]) = (l[k - 1], l[k]);
        if (arm.Helps && Worn(w) && PackFor(w, w) is not null) l.Add(new(ArmTask.Repair, "itself", -1, 0, 0, w));
        return l;
    }

    /// <summary>The nearest first; towing a unit comes after what else could be done to it, and one that is quite all right last.</summary>
    private static double Rank(ArmOption o) => o.Away + (o.Task != ArmTask.Tow ? 0 : o.Unit is { Fallen: false, Trapped: false } u && CanRun(u) ? 10 : 0.01);

    private static string The(ArmJob j) => j.What == "itself" ? "the repair" : "the " + j.What;
    public static string NameOf(Robots.IRobot o) => o is WalkerRobot w ? w.Params.Chassis.Name.ToLowerInvariant() : "hopper";
    /// <summary>A utility pack would do it good: damaged, destroyed, or its battery flat.</summary>
    private static bool Worn(Robots.IRobot o) => o.Integrity < 0.995 || !CanRun(o);

    /// <summary>The nearest unused utility pack by the unit with the arm or by the one to be repaired, on any unit, a wreck too.</summary>
    private WalkerRobot? PackFor(WalkerRobot w, Robots.IRobot patient)
    {
        double within = w.Params.Loadout.Arm!.PackWithin, best = double.MaxValue;
        WalkerRobot? found = null;
        foreach (WalkerRobot o in _walkers)
        {
            if (o.Params.Loadout.Utility is null || o.UtilitySpent || o.PatchDone is not null) continue;
            double d = Math.Min((o.Position - w.Position).Length, (o.Position - patient.Position).Length);
            if (d < within && d < best) (best, found) = (d, o);
        }
        return found;
    }

    /// <summary>The arm sets about something in reach (the operator's command must already have arrived): what was chosen,
    /// or the nearest. While it is busy it gives up instead.</summary>
    /// <returns>What it said: what it started, or why it did not.</returns>
    public string UseArm(WalkerRobot w, ArmOption? choice = null)
    {
        if (w.Params.Loadout.Arm is not { } arm) return "ARM not fitted";
        if (!w.Armed || w.Fallen || w.Airborne) return "ARM: unit not upright";
        if (w.Hand is not null) return "ARM: under manual control";
        if (w.Towing is not null) return Unhitch(w);
        if (w.ArmJob is { } busy) { w.ArmJob = null; return $"ARM: {busy.What} aborted"; }
        List<ArmOption> all = ArmOptions(w);
        ArmOption? now = choice is null ? all.Count > 0 ? all[0] : null : all.Find(choice.SameAs);
        if (now is null) return choice is null ? "ARM: nothing in reach" : $"ARM: {choice.What} out of reach";
        if (Unlearnt(now.Task) is not null) return Serve(w, now);
        (ArmTask task, string what, int index) = (now.Task, now.What, now.Index);
        if (index == AnyFurniture)
        {
            if (StartOnFurniture(w, false) is not { } piece) return $"ARM: {what} out of reach";
            index = _works.IndexOf(piece);
        }
        if (index == AnyWall)
        {
            if (WallBefore(w) is not { } wall) return "ARM: wall out of reach";
            index = _works.IndexOf(Mark(wall));
        }
        double time;
        switch (task)
        {
            case ArmTask.OpenDoor:
                DoorLock how = _doors[index].Door.Lock;
                if (Unpowered(_doors[index])) return "ARM: door has no power. Its circuit is beside it";
                if (how == DoorLock.Welded) return "ARM: door welded. Breaching charge required";
                time = arm.Turn * (how == DoorLock.Rusted ? 4 : 1);
                if (how == DoorLock.Rusted) what = "rusted door";
                break;
            case ArmTask.CloseDoor: time = arm.Turn; break;
            case ArmTask.CutWire: time = arm.Cut; break;
            case ArmTask.Dismantle or ArmTask.Demolish or ArmTask.Rewire: time = Remaining(_works[index]); break;
            case ArmTask.Clear: time = Trimming(w, _works[index]); break;
            case ArmTask.SealVent: time = 1.5 * arm.Turn; break;
            case ArmTask.Upright: time = arm.Lift; break;
            case ArmTask.Tow: time = now.Unit!.Trapped ? 2 * arm.Hook : arm.Hook; break;
            case ArmTask.Repair: time = PackFor(w, now.Unit!)!.Params.Loadout.Utility!.Time; break;
            default:
                double weighs = task == ArmTask.Take ? _put[index].Mass : _salvage[index].Kind.Mass;
                if (w.Carried + weighs > arm.Basket + 1e-9) return $"ARM: basket full. {what} {weighs:F2} kg, load {w.Carried:F1}/{arm.Basket:F1} kg";
                time = arm.Grab;
                break;
        }
        w.ArmJob = new ArmJob(task, what, index, Time, Time + time, w.Position, now.Unit, now.Unit?.Position ?? Vec3.Zero) { At = ReferenceEquals(now.Unit, w) ? null : now.At, Tools = task == ArmTask.Demolish ? Tools(_works[index]) : task == ArmTask.Clear ? new[] { (Blade(arm, _works[index]), 1.0) } : Array.Empty<(HandTool, double)>(), Deep = task == ArmTask.Demolish ? _works[index].Thick : 0 };
        return task switch
        {
            ArmTask.OpenDoor => $"ARM: opening {what}, {time:F0} s. Hold position",
            ArmTask.CloseDoor => $"ARM: closing door, {time:F0} s. Hold position",
            ArmTask.CutWire => $"ARM: cutting {what}, {time:F0} s. Hold position",
            ArmTask.Dismantle => $"ARM: dismantling {what}, {time:F0} s. Hold position",
            ArmTask.Demolish when _works[index].Fell => $"ARM: cutting the rear mesh, {time:F0} s. Hold position",
            ArmTask.Demolish when _works[index] is { Carving: not null, Lined: false } => $"ARM: cutting {what}, {time:F0} s. Hold position",
            ArmTask.Demolish => $"ARM: sawing {what}, {time:F0} s. Hold position",
            ArmTask.Rewire => $"ARM: rewiring {what}, {time:F0} s. Hold position",
            ArmTask.Clear => $"ARM: cutting {what}, {time:F0} s. Hold position",
            ArmTask.SealVent => $"ARM: sealing vent, {time:F0} s. Hold position",
            ArmTask.Upright => $"ARM: righting {what}, {time:F0} s. Hold position",
            ArmTask.Tow => $"ARM: hooking {what}, {time:F0} s. Hold position",
            ArmTask.Repair => $"ARM: repairing {(now.Unit == w ? "self" : what)}, {time:F0} s. Hold position",
            _ => $"ARM: picking up {what}, {time:F0} s. Hold position",
        };
    }

    /// <summary>The arm works on something that is not the world's (a breaker, a drawer).</summary>
    /// <param name="finish">What comes of it when it is done, and what is said then.</param>
    internal string Operate(WalkerRobot w, string what, string doing, Vec3 at, double time, Func<string> finish)
    {
        if (!w.Armed || w.Fallen || w.Airborne) return "ARM: unit not upright";
        if (w.Hand is not null) return "ARM: under manual control";
        if (w.ArmJob is { } busy) return $"ARM: busy, {busy.What}";
        w.ArmJob = new ArmJob(ArmTask.Operate, what, -1, Time, Time + time, w.Position) { At = at, Finish = finish };
        return $"ARM: {doing}, {time:F0} s. Hold position";
    }

    private void StepArm(WalkerRobot w)
    {
        if (w.ArmJob is not { } j) return;
        if (!w.Armed || w.Fallen || (w.Position - j.From).Length > 0.15) { w.ArmJob = null; w.ArmReport = ReferenceEquals(j.Unit, w) && j.Task == ArmTask.Repair ? "ARM: repair aborted" : ReferenceEquals(j.Unit, w) ? "ARM: unit moved. Aborted" : $"ARM: lost grip, {j.What}"; return; }
        if (j.Unit is { } held && !ReferenceEquals(held, w))
        {
            if (j.Task == ArmTask.Upright && !held.Fallen) { w.ArmJob = null; w.ArmReport = $"ARM: {j.What} upright"; return; } // it helped along
            // (one that struggles to get up rolls about a little)
            if (!_units.Contains(held) || (held.Position - j.Was).Length > (held.Fallen ? 0.5 : 0.25)) { w.ArmJob = null; w.ArmReport = $"ARM: {j.What} moved. Aborted"; return; }
        }
        if (j.Task == ArmTask.OpenDoor && _doors[j.Index].Door.Lock == DoorLock.Rusted && Time - _creakClock > 3)
        {
            // it can be heard
            _creakClock = Time;
            Report(new WorldEvent(Time, "creak", w.Position));
            Noise(w.Position, 7);
        }
        if (j.Task is ArmTask.Dismantle or ArmTask.Demolish or ArmTask.Rewire or ArmTask.Clear && WorkAlone(w, j)) return;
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
                w.ArmReport = j.Task == ArmTask.OpenDoor ? "ARM: door open" : "ARM: door closed";
                break;
            case ArmTask.Dismantle or ArmTask.Demolish or ArmTask.Rewire:
                Complete(w, _works[j.Index]);
                break;
            case ArmTask.Clear:
                Trim(w, _works[j.Index]);
                break;
            case ArmTask.CutWire:
                _hazards!.Disarm(_hazards.Hazards[j.Index]);
                Report(new WorldEvent(Time, "snip", w.Position));
                w.ArmReport = "ARM: wire cut. Mine safe";
                break;
            case ArmTask.SealVent:
                _site!.Vents[j.Index].Sealed = true;
                Report(new WorldEvent(Time, "door", _site.Vents[j.Index].Middle));
                w.ArmReport = "ARM: vent sealed";
                break;
            case ArmTask.Operate or ArmTask.Swap or ArmTask.Load:
                w.ArmReport = j.Finish!();
                break;
            case ArmTask.Upright:
                SetUpright(w, j.Unit!);
                w.ArmReport = $"ARM: {j.What} upright";
                break;
            case ArmTask.Tow:
                Hitch(w, j.Unit!);
                Report(new WorldEvent(Time, "pickup", w.Position));
                w.ArmReport = $"ARM: {j.What} in tow. Release: R";
                break;
            case ArmTask.Repair:
                w.ArmReport = Mended(w, j.Unit!, j.What);
                break;
            case ArmTask.Take:
                Dropped lay = _put[j.Index];
                if (lay.Gone) return;
                lay.Gone = true;
                ((Terrain)Terrain).MovePrim(lay.Prim, lay.At with { Z = -12 });
                if (lay.Spare is { } s) w.Spares.Add(s); else w.Basket.Add(lay.Find!);
                Report(new WorldEvent(Time, "pickup", w.Position));
                w.ArmReport = $"ARM: {lay.Name} loaded. {w.Carried:F1} of {w.Params.Loadout.Arm!.Basket:F1} kg";
                break;
            default:
                if (_taken[j.Index]) return;
                _taken[j.Index] = true;
                SalvageItem it = _salvage[j.Index];
                _ground!.MovePrim(it.Prim, it.At with { Z = -12 });
                w.Basket.Add(it.Kind);
                Report(new WorldEvent(Time, "pickup", w.Position));
                w.ArmReport = $"ARM: {it.Kind.Name} loaded. {w.Carried:F1} kg, value {w.CarriedValue:F0}";
                break;
        }
    }

    /// <summary>Stands a unit on its feet where it lies and starts it again.</summary>
    private void SetUpright(WalkerRobot by, Robots.IRobot o) => SetBeside(by, o, new Vec2(o.Position.X, o.Position.Y), o.Attitude.Yaw);

    /// <summary>A unit is put on the floor by another one. That one knows where it put it; its own drift comes along.</summary>
    internal void SetBeside(Robots.IRobot by, Robots.IRobot o, Vec2 at, double yaw)
    {
        double byYaw = by.Attitude.Yaw;
        (Vec3 est, double estYaw) = by is WalkerRobot b ? (b.Estimator.Position, b.Estimator.Attitude.Yaw) : (by.Position, byYaw);
        double turn = estYaw - byYaw, c = Math.Cos(turn), sn = Math.Sin(turn), dx = at.X - by.Position.X, dy = at.Y - by.Position.Y;
        double height = o is Robots.Hopper h ? h.Params.LegExtended : ((WalkerRobot)o).Params.Chassis.RideHeight;
        double below = Math.Max(by.Position.Z, Terrain.Height(at.X, at.Y)) + 0.5; // (not on the duct over them)
        o.PutDown(at, yaw, new Vec3(est.X + c * dx - sn * dy, est.Y + sn * dx + c * dy, est.Z - by.Position.Z + Terrain.TopAt(at.X, at.Y, below) + height), yaw + turn, below);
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

    /// <summary>Its magnet holds it: nobody has put its circuit right yet.</summary>
    private bool Unpowered(DoorState d)
    {
        if (d.Door.Lock != DoorLock.Powered) return false;
        int of = _doors.IndexOf(d);
        return _works.Exists(w => w.Kind == "circuit" && w.Of == of && !w.Finished);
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
        // (a door that is open, whatever opened it, has no use for its circuit any more, and may stand before it)
        if (state == Door.Shut || d.Door.Lock != DoorLock.Powered) return;
        int of = _doors.IndexOf(d);
        foreach (Work.WorkPiece w in _works) if (w.Of == of) Retire(w);
    }

    /// <summary>The circuit of a door that is no longer shut: nothing to do on it.</summary>
    private void Retire(Work.WorkPiece w)
    {
        if (w.Kind == "circuit" && !w.Finished && w.Of >= 0 && w.Of < _doors.Count && _doors[w.Of].State != Door.Shut) (w.Finished, w.Version) = (true, w.Version + 1);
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
        _breached.Add(new Play.Spot(at.X, at.Y, at.Z));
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
        foreach (WorkPiece p in _works) BlowOpen(p, at, reach);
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
        foreach (Dropped d in _put)
            if (!d.Gone && Sees(d.At, 2.2, 0.12)) found.Add(new Protocol.Find(Protocol.FindKind.Salvage, r.TransposeMultiply(d.At - w.Position), d.Find?.Value ?? 0, d.Name));
        foreach (DoorState d in _doors)
            if (d.State == Door.Shut && Sees(new Vec3(d.Door.At.X, d.Door.At.Y, 0.62), 2.5, 0.35))
                found.Add(new Protocol.Find(Protocol.FindKind.Door, r.TransposeMultiply(d.Door.At - w.Position), (int)d.Door.Lock,
                    d.Door.Lock switch { DoorLock.Shut => "door", DoorLock.Rusted => "door, rusted in", DoorLock.Powered => Unpowered(d) ? "door, no power" : "door", _ => "door, welded" }));
        return found;
    }
}
