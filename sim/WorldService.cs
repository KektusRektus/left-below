using System;
using System.Collections.Generic;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Work;

namespace LeftBelow.Sim;

/// <summary>Changing a battery, loading a weapon and repairing by hand: the unit that is looked after holds out a tray before the arm, and
/// nothing has happened to it until all on the tray is done.</summary>
public sealed partial class World
{
    private sealed class Service
    {
        public required WalkerRobot By { get; init; }
        public required Robots.IRobot On { get; init; }
        public required WorkPiece Piece { get; init; }
        /// <summary>What comes of it, and what is said then.</summary>
        public required Func<string> Done { get; init; }
        /// <summary>Where the tray is from the unit with the arm, and where the other unit was.</summary>
        public required Vec3 At { get; init; }
        public required Mat3 Turn { get; init; }
        public required Vec3 Apart { get; init; }
        public double DoneAt { get; set; } = double.PositiveInfinity;
    }
    private readonly List<Service> _services = new();
    private const double TrayStays = 1.0;

    /// <summary>What firmware an arm needs to do this by itself (null: none).</summary>
    public static string? FirmwareOf(ArmTask t) => t switch { ArmTask.Swap => ServiceKinds.Battery, ArmTask.Load => ServiceKinds.Reload, ArmTask.Repair => ServiceKinds.Repair, _ => null };

    /// <summary>How often this was done by hand, of how many times (null: the arm does it by itself).</summary>
    public (int Done, int Of)? Unlearnt(ArmTask t) => FirmwareOf(t) is { } kind ? Untaught?.Invoke(kind) : null;

    /// <summary>The operator does by hand what the arm would do by itself: a battery, a load (<see cref="UsesOf"/>) or a repair (<see cref="ArmOptions"/>).</summary>
    public string Serve(WalkerRobot w, ArmOption choice)
    {
        if (w.Params.Loadout.Arm is not { } arm) return "ARM not fitted";
        if (!w.Armed || w.Fallen || w.Airborne || w.Limp is not null) return "ARM: unit not upright";
        if (w.Hand is not null) return "ARM: under manual control";
        if (w.ArmJob is { } busy) return $"ARM: busy, {busy.What}";
        bool repair = choice.Task == ArmTask.Repair;
        if ((repair ? ArmOptions(w) : UsesOf(w, choice.Index)).Find(choice.SameAs) is not { Unit: { } on } now) return $"ARM: {choice.What} out of reach";
        if (!arm.Has(HandTool.Gripper)) return "ARM: gripper required";
        Spare? it = null;
        if (!repair && (!At(w, now.Index, out it, out _) || it is null)) return "ARM: basket empty";
        WorkPiece piece = repair ? ServiceKinds.ForRepair() : it!.Kind.Battery ? ServiceKinds.ForBattery(it.Kind) : ServiceKinds.ForLoading(it.Kind, (int)Math.Min(it.Left, it.Missing(on)));

        HandParams p = arm.Hand;
        bool self = ReferenceEquals(on, w);
        Vec3 mount = ArmModel.Mount(w.Params), other = Mat3.FromQuat(w.Attitude).TransposeMultiply(on.Position - w.Position);
        double dir = self ? 0 : Math.Clamp(Math.Atan2(other.Y - mount.Y, other.X - mount.X), -1.4, 1.4), far = p.Fingers + 0.69 * p.Wrist;
        Vec3 at = mount + new Vec3(far * Math.Cos(dir), far * Math.Sin(dir), 0), half = w.Params.Chassis.BodySize * 0.5;
        // (down to a lower one, but not into the deck nor into the floor)
        bool deck = Math.Abs(at.X) < half.X + 0.10 && Math.Abs(at.Y) < half.Y + 0.10;
        if (!self && !deck) at = at with { Z = Math.Max(mount.Z - Math.Min(0.06, w.Params.Chassis.RideHeight + mount.Z - w.Params.Chassis.Kneel - 0.02), Math.Min(mount.Z, other.Z - 0.05)) };
        Mat3 turn = Mat3.FromYawPitchRoll(dir + Math.PI / 2, 0, 0);
        piece.Rails = turn.TransposeMultiply((self ? mount with { X = Math.Max(mount.X, half.X), Z = Math.Min(at.Z, half.Z) } : other) - at);
        var s = new Service { By = w, On = on, Piece = piece, At = at, Turn = turn, Apart = on.Position - w.Position, Done = () => repair ? Mended(w, on, now.What) : Filled(w, it!, on) };
        Hold(s);
        for (int i = 0; i < 12; i++)
            if (Terrain.SolidAt(piece.World(new Vec3((i % 3 - 1) * ServiceKinds.Size.X, i / 3 % 2 == 0 ? -ServiceKinds.Size.Y : 0.03, i < 6 ? 0.03 : ServiceKinds.Size.Z)))) return "ARM: no room for the service tray. Back off";
        AddWork(piece);
        string said = Lead(w, piece.Middle);
        if (w.Hand is null) { Withdraw(piece); return said; }
        _services.Add(s);
        Report(new WorldEvent(Time, "drawer", piece.Middle, 0.4));
        return $"ARM: {piece.Name}, {(self ? "self" : now.What)}. Manual control";
    }

    private static void Hold(Service s)
    {
        Mat3 r = Mat3.FromQuat(s.By.Attitude);
        Vec3 at = s.By.Position + r * s.At;
        Mat3 turn = r * s.Turn;
        // (a unit that stands still sways a little all the same)
        if ((at - s.Piece.At).Length < 1e-4 && (turn * Vec3.UnitX - s.Piece.Turn * Vec3.UnitX).Length < 1e-3 && (turn * Vec3.UnitZ - s.Piece.Turn * Vec3.UnitZ).Length < 1e-3) return;
        (s.Piece.At, s.Piece.Turn) = (at, turn);
        s.Piece.Version++;
    }

    private void StepServices()
    {
        for (int i = _services.Count - 1; i >= 0; i--)
        {
            Service s = _services[i];
            Hold(s);
            bool away = !_units.Contains(s.On) || (s.On.Position - s.By.Position - s.Apart).Length > 0.12 && !ReferenceEquals(s.On, s.By);
            if (s.Piece.Finished)
            {
                if (Time < s.DoneAt + TrayStays) continue;
                if (s.By.Hand is { Leaving: false } h) h.Leave();
            }
            else if (s.By.Hand is { Leaving: false } && !away) continue;
            else
            {
                s.By.ArmReport = away ? $"ARM: {NameOf(s.On)} moved. {char.ToUpperInvariant(s.Piece.Name[0])}{s.Piece.Name[1..]} aborted" : $"ARM: {s.Piece.Name} aborted";
                if (s.By.Hand is { Leaving: false } h) h.Leave();
            }
            _services.RemoveAt(i);
            Withdraw(s.Piece);
            Report(new WorldEvent(Time, "drawer", s.Piece.Middle, 0.4));
        }
    }

    /// <summary>All on a tray is done.</summary>
    private void Served(WorkPiece w)
    {
        if (_services.Find(s => ReferenceEquals(s.Piece, w)) is not { } s) { w.OnFinished?.Invoke(); return; } // (one of the lab)
        s.DoneAt = Time;
        string said = s.Done();
        s.By.ArmReport = ByHand?.Invoke(w.Kind) is { } more ? $"{said}. {more}" : said;
    }

    private void Withdraw(WorkPiece w)
    {
        int i = _works.IndexOf(w);
        if (i < 0) return;
        _works.RemoveAt(i);
        if (i < _workLooks.Count) _workLooks.RemoveAt(i);
        foreach (WalkerRobot r in _walkers)
            if (r.ArmJob is { Task: ArmTask.Dismantle or ArmTask.Demolish or ArmTask.Rewire } j && j.Index > i) r.ArmJob = j with { Index = j.Index - 1 };
    }

    // ---------------------------------------------------------------- what comes of it, by hand or not

    /// <summary>A thing out of the basket is in the unit.</summary>
    private string Filled(WalkerRobot w, Spare it, Robots.IRobot on)
    {
        string who = ReferenceEquals(on, w) ? "self" : NameOf(on);
        if (!w.Spares.Contains(it)) return $"ARM: {it.Kind.Name} missing";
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
    }

    /// <summary>A utility pack nearby went into the unit.</summary>
    private string Mended(WalkerRobot w, Robots.IRobot o, string what)
    {
        if (PackFor(w, o) is not { } from) return "ARM: utility pack missing";
        UtilityParams u = from.Params.Loadout.Utility!;
        bool dead = !CanRun(o);
        from.UtilitySpent = true;
        o.Mend(u.Repair);
        o.Battery.Set(Math.Min(1, o.Battery.Soc + u.Charge));
        if (dead) SetUpright(w, o);
        Report(new WorldEvent(Time, "patched", o.Position));
        return $"ARM: {(ReferenceEquals(o, w) ? "self" : what)} {(dead ? "back online" : "repaired")}, hull {o.Integrity * 100:F0} %";
    }
}
