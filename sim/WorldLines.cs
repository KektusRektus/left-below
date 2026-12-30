using System;
using System.Collections.Generic;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Radio;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim;

public enum LineTask { Put, Take, Join, Tie }

/// <summary>Something a unit can do with a line where it stands.</summary>
/// <param name="Line">Its own one (put, tie) or the one that lies there (take, join).</param>
/// <param name="Away">To the end that lies there [m]; <paramref name="Turn"/>: which way, from straight ahead [rad].</param>
public sealed record LineOption(LineTask Task, Line Line, double Away = 0, double Turn = 0);

/// <summary>Fibres and power cables (<see cref="Line"/>): laid as the unit goes; put down and taken up again; broken by blasts,
/// shutting doors and creatures that step on them.</summary>
public sealed partial class World
{
    private readonly Rng _fibreRng = new(6277);
    /// <summary>Chance a second that a creature standing on a fibre breaks it; a power cable is tougher.</summary>
    public const double TreadBreak = 0.05, CableTread = 0.3;
    /// <summary>Round the end of a live power cable [m], a unit that lies folded charges this much of its battery a second.</summary>
    public const double FieldRadius = 1.5, FieldRate = 0.008;
    /// <summary>A ride down takes this much off a spool [m].</summary>
    public const double ShaftLength = 8;
    /// <summary>A unit this near to an end can take it; this near to the entry it can connect a spool there [m].</summary>
    private const double LineReach = 0.9, EntryReach = 1.6;

    private readonly List<Line> _lines = new();
    /// <summary>Everything that was laid on this floor, in the order it was connected.</summary>
    public IReadOnlyList<Line> Lines => _lines;
    /// <summary>Which floor this is, and where a line can begin here (null: only at the end of another).</summary>
    internal int Storey { get; set; }
    internal Vec3? LineSource { get; set; }

    /// <summary>What the operator calls it.</summary>
    public static string NameOf(LineKind k) => k == LineKind.Fibre ? "FIBRE" : "POWER CABLE";

    /// <summary>A closed spool on the unit.</summary>
    public static void FitLine(WalkerRobot w, LineKind kind, double length) => w.Hold(kind, new Line { Kind = kind, Left = length, By = w });

    /// <summary>Whether something of this kind that works begins on this floor.</summary>
    internal bool AnyLine(LineKind kind) => _lines.Exists(l => l.Kind == kind && l.Fed);

    /// <summary>Connects the unit's closed spool at a place, to the end of <paramref name="to"/> or to the entry.</summary>
    public void TieLine(WalkerRobot w, LineKind kind, Vec3 at, Line? to = null)
    {
        if (w.On(kind) is not { Tied: false } l) return;
        int id = 1000 * Storey;
        foreach (Line o in _lines) id = Math.Max(id, o.Id);
        Vec3 from = OnFloor(at) + new Vec3(0, 0, 0.01);
        l.Tie(id + 1, to, from, to is { Told.Count: > 0 } ? to.Told[^1] : from);
        _lines.Add(l);
        if (kind == LineKind.Fibre && w.Radio is { } r) r.Wired = l.Live;
    }

    /// <summary>What a unit can do with lines where it stands.</summary>
    public List<LineOption> LineOptions(WalkerRobot w)
    {
        var l = new List<LineOption>();
        if (!w.Armed || w.Fallen || w.Airborne || w.Limp is not null) return l;
        foreach (LineKind k in new[] { LineKind.Fibre, LineKind.Power })
        {
            Line? mine = w.On(k);
            if (mine is { Tied: true }) { l.Add(new(LineTask.Put, mine)); continue; }
            if (mine is not null && LineSource is { } s && MathUtil.Hypot(s.X - w.Position.X, s.Y - w.Position.Y) < EntryReach) l.Add(new(LineTask.Tie, mine));
            foreach (Line o in _lines)
            {
                if (o.Kind != k || o.By is not null || o.Next is not null || o.Down || !o.Fed) continue;
                if (mine is null ? !o.Whole || o.Left <= 0 || !Hauls(w, k) : !w.Params.Loadout.Reconnector) continue;
                double dx = o.End.X - w.Position.X, dy = o.End.Y - w.Position.Y, away = MathUtil.Hypot(dx, dy);
                if (away > LineReach || Math.Abs(o.End.Z - Terrain.Height(w.Position.X, w.Position.Y)) > 0.4) continue;
                l.Add(new(mine is null ? LineTask.Take : LineTask.Join, o, away, Math.IEEERemainder(Math.Atan2(dy, dx) - w.Attitude.Yaw, Math.Tau)));
            }
        }
        return l;
    }

    /// <summary>A power cable's spool is for the heaviest units.</summary>
    public static bool Hauls(WalkerRobot w, LineKind k) => w.Params.Chassis.Payload >= (k == LineKind.Power ? CableParams.LeastPayload : FibreParams.LeastPayload);

    /// <summary>The unit does it, if it still can.</summary>
    public string UseLine(WalkerRobot w, LineOption o)
    {
        string name = NameOf(o.Line.Kind);
        if (!LineOptions(w).Exists(n => n.Task == o.Task && ReferenceEquals(n.Line, o.Line))) return $"{name} out of reach";
        Report(new WorldEvent(Time, "spool", w.Position));
        switch (o.Task)
        {
            case LineTask.Put:
                PutLine(w, o.Line);
                return $"{name} end on the floor, {o.Line.Left:F0} m left";
            case LineTask.Take:
                Lift(o.Line);
                o.Line.By = w;
                w.Hold(o.Line.Kind, o.Line);
                return $"{name} taken, {o.Line.Left:F0} m left";
            case LineTask.Join:
                Lift(o.Line);
                TieLine(w, o.Line.Kind, o.Line.End, o.Line);
                return $"{name} connected, {w.On(o.Line.Kind)!.Left:F0} m left";
            default:
                TieLine(w, o.Line.Kind, LineSource!.Value);
                return $"{name} connected, {o.Line.Left:F0} m left";
        }
    }

    /// <summary>The unit's lines stay where it is: it leaves the bunker, or it is a wreck. A closed spool goes with it.</summary>
    internal void LayLines(IRobot r)
    {
        if (r is not WalkerRobot w) return;
        if (w.Fibre is { Tied: true } f) PutLine(w, f);
        if (w.Cable is { Tied: true } c) PutLine(w, c);
    }

    /// <summary>The spool stands on the floor behind the unit, the line's end with it.</summary>
    private void PutLine(WalkerRobot w, Line l)
    {
        l.By = null;
        w.Hold(l.Kind, null);
        Vec3 back = Mat3.FromQuat(w.Attitude) * Vec3.UnitX * -(0.5 * w.Params.Chassis.BodySize.X + 0.12);
        var at = new Vec3(w.Position.X + back.X, w.Position.Y + back.Y, 0);
        if (Terrain.SolidAt(OnFloor(at) + new Vec3(0, 0, 0.06)) || Math.Abs(Terrain.Height(at.X, at.Y) - Terrain.Height(w.Position.X, w.Position.Y)) > 0.1 || Walled(w.Position, OnFloor(at) + new Vec3(0, 0, 0.1))) at = w.Position;
        double left = l.Left;
        l.Lay(OnFloor(at) + new Vec3(0, 0, 0.01), Believed(w, at), 0);
        l.Left = left;
        Stand(l);
    }

    /// <summary>A place near the unit as the unit has it on its map.</summary>
    private Vec3 Believed(WalkerRobot w, Vec3 at)
    {
        double turn = w.Estimator.Attitude.Yaw - w.Attitude.Yaw, c = Math.Cos(turn), s = Math.Sin(turn), dx = at.X - w.Position.X, dy = at.Y - w.Position.Y;
        return new Vec3(w.Estimator.Position.X + c * dx - s * dy, w.Estimator.Position.Y + s * dx + c * dy, 0.01);
    }

    private readonly List<Looks.StrandLook> _strands = new();
    private readonly Dictionary<Line, (Vec3 At, Looks.Sight Look)> _reels = new();

    /// <summary>What cameras see of the lines: how they lie, and the spools that stand on the floor.</summary>
    private void SeeLines(List<Looks.Sight> l)
    {
        for (int i = 0; i < _lines.Count; i++)
        {
            Line o = _lines[i];
            if (i >= _strands.Count) _strands.Add(new(o));
            else if (!ReferenceEquals(_strands[i].Of, o)) _strands[i] = new(o);
            _strands[i].AddTo(l);
            if (o.By is not null || o.Next is not null || o.Down || !o.Whole || o.Prim < 0) continue;
            if (!_reels.TryGetValue(o, out var reel) || (reel.At - o.End).Length > 1e-6)
            {
                Vec3 way = o.Path.Count > 1 ? o.End - o.Path[^2] : Vec3.UnitX;
                Looks.PartModel m = Looks.PartModel.Of(o.Kind == LineKind.Fibre ? Design.PartCatalogue.Fibre : Design.PartCatalogue.Cable)!;
                Mat3 turn = Looks.PartModel.Turn(Math.Atan2(way.Y, way.X));
                reel = (o.End, new Looks.Sight());
                reel.Look.Add(m.Mesh, m.On(o.End - new Vec3(0, 0, 0.01), turn), turn);
                _reels[o] = reel;
            }
            l.Add(reel.Look);
        }
    }

    private static Vec3 ReelOf(LineKind k) => k == LineKind.Fibre ? new Vec3(0.07, 0.05, 0.07) : new Vec3(0.14, 0.1, 0.14);

    private void Stand(Line l)
    {
        if (Terrain is not Terrain t || !l.Whole || l.Down) return;
        Vec3 at = l.End + new Vec3(0, 0, 0.5 * ReelOf(l.Kind).Z);
        if (l.Prim < 0) l.Prim = t.AddDrawn(at, ReelOf(l.Kind), Mat3.Identity, l.Kind == LineKind.Fibre ? Materials.BlueHdpe : Materials.PaintedSteel, "salvage", ghost: true);
        else t.MovePrim(l.Prim, at);
    }

    private void Lift(Line l)
    {
        if (l.Prim >= 0) ((Terrain)Terrain).MovePrim(l.Prim, l.End with { Z = -12 });
    }

    /// <summary>The unit's lines when it comes here by the lift from <paramref name="from"/>: down the shaft they go with it, as long as
    /// they reach. Up again they do not: nothing winds them back.</summary>
    internal void BringLines(World from, WalkerRobot was, WalkerRobot now, bool down, Vec3 shaft)
    {
        foreach (LineKind k in new[] { LineKind.Fibre, LineKind.Power })
        {
            now.Hold(k, null);
            if (was.On(k) is not { } l) continue;
            was.Hold(k, null);
            if (!l.Tied)
            {
                l.By = now;
                now.Hold(k, l);
            }
            else if (down && l.Live && l.Left > ShaftLength)
            {
                double left = l.Left - ShaftLength;
                l.By = null;
                l.Down = true;
                FitLine(now, k, left);
                TieLine(now, k, shaft, l);
                // (from the shaft to where the unit gets out is in the price of the ride)
                now.On(k)!.Lay(OnFloor(now.Position) + new Vec3(0, 0, 0.01), Believed(now, now.Position), 0);
                now.On(k)!.Left = left;
            }
            else
            {
                from.PutLine(was, l);
                now.ArmReport = down ? $"{NameOf(k)} too short for the lift. End stays above" : $"{NameOf(k)} end stays below";
            }
        }
    }

    private void Snap(Line l, int at, string why)
    {
        double left = l.Left;
        WalkerRobot? w = l.By;
        Vec3 there = l.Path[Math.Min(at, l.Path.Count - 1)];
        Lift(l);
        l.Break(at, why);
        if (w is not null) Lose(w, l.Kind, left, why);
        Report(new WorldEvent(Time, "fibre", w?.Position ?? there));
    }

    /// <summary>What the unit pays out is dead. With a reconnector the rest on the spool is good for another try.</summary>
    private static void Lose(WalkerRobot w, LineKind k, double left, string why)
    {
        w.Hold(k, null);
        string more = "";
        if (w.Params.Loadout.Reconnector && left > 1) { FitLine(w, k, left); more = $". {left:F0} m still on the spool"; }
        if (k == LineKind.Fibre && w.Radio is { } r) r.Wired = false;
        w.ArmReport = $"{NameOf(k)} cut, {why}. On {(k == LineKind.Fibre ? "radio" : "battery")}{more}";
    }

    /// <summary>Every radio that was ever on this floor (a relay stays when its unit is gone).</summary>
    private readonly List<RadioLink> _links = new();

    private void StepLines(double dt)
    {
        for (int i = 0; i < _lines.Count; i++)
        {
            Line l = _lines[i];
            if (l.By is { } w)
            {
                // (it is broken further up, perhaps on another floor)
                if (!l.Live && l.WasLive)
                {
                    l.WasLive = false;
                    l.By = null;
                    Lose(w, l.Kind, l.Left, "further up");
                    Report(new WorldEvent(Time, "fibre", w.Position));
                    continue;
                }
                l.WasLive = l.Live;
                l.Lay(OnFloor(w.Position) + new Vec3(0, 0, 0.01), Believed(w, w.Position));
                if (l.Left <= 0 || !CanRun(w))
                {
                    if (l.Left <= 0) w.ArmReport = $"{NameOf(l.Kind)} spool empty. End stays here";
                    PutLine(w, l);
                    Report(new WorldEvent(Time, "spool", w.Position));
                }
            }
            if (!l.Whole) continue;
            double tread = TreadBreak * (l.Kind == LineKind.Fibre ? 1 : CableTread) * dt;
            foreach (Thing th in _things)
                if (!th.Dead && th.Moving && l.Near(th.Position with { Z = 0 }, 0.12) is >= 0 and var at && _fibreRng.NextDouble() < tread * th.Breed.Chew) { Snap(l, at, "trampled"); break; }
            if (!l.Whole) continue;
            foreach (DoorState d in _doors)
                if (d.State == Door.Shut && Time - d.MovedAt < 0.1 && d.MovedAt > 0 && l.Near(d.Door.At, 0.3) is >= 0 and var at) { Snap(l, at, "door closed on it"); break; }
        }
        StepFields(dt);

        // a unit on a fibre is a base station for the others, and so is a fibre's end on the floor
        var ends = new List<Vec3>();
        foreach (Line l in _lines) if (l.Kind == LineKind.Fibre && l.Serves) ends.Add(l.End + new Vec3(0, 0, 0.12));
        foreach (WalkerRobot w in _walkers) if (w.Radio is { } r) r.Wired = w.Fibre is { Live: true };
        foreach (IRobot r in _units)
        {
            if (r.Radio is not { } link) continue;
            var nodes = new List<Vec3>(ends);
            foreach (WalkerRobot w in _walkers) if (!ReferenceEquals(w, r) && w.Armed && w.Fibre is { Live: true }) nodes.Add(w.Position + new Vec3(0, 0, 0.12));
            link.SetWiredNodes(nodes);
        }
        StepMesh();
        // and every relay carries every unit
        if (_links.Count < 2) return;
        foreach (RadioLink l in _links)
        {
            var others = new List<Vec3>();
            foreach (RadioLink o in _links) if (!ReferenceEquals(o, l)) others.AddRange(o.Relays);
            l.SetShared(others);
        }
    }

    /// <summary>Power: the unit on the cable uses none of its own, and round the cable's end whoever lies folded charges, with the
    /// batteries it carries.</summary>
    private void StepFields(double dt)
    {
        var fields = new List<Vec3>();
        foreach (Line l in _lines) if (l.Kind == LineKind.Power && l.Serves) fields.Add(l.End);
        foreach (WalkerRobot w in _walkers)
        {
            w.Battery.Fed = w.Cable is { Live: true };
            if (w.Battery.Fed) fields.Add(w.Position);
        }
        foreach (IRobot r in _units)
        {
            r.Battery.Charging = false;
            // (one that went flat lies there as well)
            if (fields.Count == 0 || _derelicts.Contains(r) || r.Integrity <= 0 || r.Limp is not { Folds: true } && r.Battery.Soc > 0.001 && CanRun(r)) continue;
            if (!fields.Exists(f => MathUtil.Hypot(f.X - r.Position.X, f.Y - r.Position.Y) < FieldRadius && Math.Abs(f.Z - r.Position.Z) < 0.8)) continue;
            r.Battery.Charging = r.Battery.Soc < 1;
            r.Battery.Set(r.Battery.Soc + FieldRate * dt);
            if (r is WalkerRobot { Spares: { Count: > 0 } spares })
                foreach (Spare s in spares)
                    if (s.Kind.Battery && s.Left < s.Kind.Full) { s.Left = Math.Min(s.Kind.Full, s.Left + FieldRate * dt); r.Battery.Charging = true; }
            // enough to start: on standby, and it goes on charging
            if (!CanRun(r) && r.Battery.Soc > 0.03 && r.Limp?.By is null && r is not Hopper { Broken: true })
            {
                SetBeside(r, r, new Vec2(r.Position.X, r.Position.Y), r.Attitude.Yaw);
                Fold(r);
            }
        }
    }

    /// <summary>For the next time (<paramref name="run"/>: for a save in the middle of a run). After a run nothing is left on the spools.</summary>
    private List<LineState> KeepLines(bool run)
    {
        var l = new List<LineState>();
        foreach (Line o in _lines) if (run || o.Fed) l.Add(o.Save(run));
        return l;
    }

    private void Recall(IReadOnlyList<LineState> l)
    {
        foreach (Line o in _lines) Lift(o);
        _lines.Clear();
        foreach (LineState s in l)
        {
            if (s.Path.Count == 0) continue;
            var o = Line.Of(s);
            _lines.Add(o);
        }
    }

    /// <summary>After <see cref="Recall(FloorState,LinkParams,Rng,BunkerLevel)"/>: finds what each line hangs on, here or on a floor above.</summary>
    internal void HangLines(Func<int, Line?> above)
    {
        foreach (Line l in _lines)
        {
            if (l.FeedId != 0 && l.Feed is null)
            {
                Line? to = _lines.Find(o => o.Id == l.FeedId) ?? (above(l.FeedId) is { Down: true } up ? up : null);
                if (to is null) l.Orphan(); else { double left = to.Left; l.Hang(to); to.Left = left; }
            }
            l.WasLive = l.Live;
        }
        foreach (Line l in _lines) if (l.By is null && l.Next is null) Stand(l);
    }

    /// <summary>One network: every unit whose radio works passes on what the others send. One that is destroyed, has no
    /// power or is jammed does not.</summary>
    private void StepMesh()
    {
        if (_units.Count < 2 && _links.Count < 2) return;
        foreach (IRobot r in _units)
        {
            if (r.Radio is not { } link) continue;
            var mates = new List<RadioMate>();
            foreach (IRobot o in _units)
                if (!ReferenceEquals(o, r) && o.Radio is { } on && o.Integrity > 0 && o.Battery.Soc > 0.001 && Time >= on.JamUntil && !on.Down)
                    mates.Add(new RadioMate(on, o.Position + new Vec3(0, 0, 0.08), on.ExtraLoss));
            link.SetMates(mates);
        }
    }
}
