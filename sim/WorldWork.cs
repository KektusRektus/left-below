using System;
using System.Collections.Generic;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Work;

namespace LeftBelow.Sim;

/// <summary>What arms take apart, cut open and put right, and what becomes of the pieces.</summary>
public sealed partial class World
{
    /// <summary>What the arms here cannot do by themselves yet (null: they can do everything), and who is told when it was done by hand.</summary>
    internal Func<string, (int Done, int Of)?>? Untaught { get; set; }
    internal Func<string, string?>? ByHand { get; set; }
    private bool Knows(string kind) => Untaught?.Invoke(kind) is null;

    private const double WorkDt = 0.005, WorkG = 9.81, StowTime = 0.55, ReturnTime = 0.35;

    private readonly List<WorkPiece> _works = new();
    private double _workClock, _coreClock, _aloneClock;
    private readonly HashSet<Thing> _cored = new(ReferenceEqualityComparer.Instance);
    /// <summary>Letters go where their pockets go.</summary>
    private readonly List<(WorkPiece Letter, Remains On)> _letters = new();

    public IReadOnlyList<WorkPiece> Works => _works;

    /// <summary>Something more to work on. Its solids are of this run only.</summary>
    /// <param name="first">Its boxes are in the terrain already, from here on (-1: they are not).</param>
    public WorkPiece AddWork(WorkPiece w, int first = -1)
    {
        WorkSolids.Take(w, first >= 0 ? WorkSolids.From(w, first) : WorkSolids.Lay((Terrain)Terrain, w));
        WorkSolids.Settle((Terrain)Terrain, w);
        _works.Add(w);
        return w;
    }

    /// <summary>The nearest thing before a unit that its arm has a tool for (null: none).</summary>
    /// <param name="near">No further from the front of the unit than this [m].</param>
    internal WorkPiece? WorkBefore(WalkerRobot w, double near)
    {
        if (w.Params.Loadout.Arm is not { } arm) return null;
        WorkPiece? best = null;
        Vec3 nose = Shoulder(w);
        double yaw = w.Attitude.Yaw;
        foreach (WorkPiece p in _works)
        {
            if (p.Finished || p.Carving is not null) continue; // (furniture is laid out for each unit anew)
            Vec3 d = p.Nearest(nose) - nose;
            double far = MathUtil.Hypot(d.X, d.Y), off = Math.IEEERemainder(Math.Atan2(d.Y, d.X) - yaw, Math.Tau);
            if (far > near || far > 0.2 && Math.Abs(off) > 1.9) continue;
            bool can = false;
            foreach (var (_, tool) in p.Marks(arm.Has)) can |= arm.Has(tool);
            if (can) (best, near) = (p, far);
        }
        return best;
    }

    /// <summary>Everything of it is back in its place, as if nobody had touched it (the test lab).</summary>
    internal void Renew(WorkPiece w)
    {
        var none = new double[w.Joints.Count + w.Parts.Count];
        foreach (Joint j in w.Joints) j.Done = false;
        foreach (WorkPart p in w.Parts) (p.Torn, p.Tip, p.Speed) = (false, 0, Vec3.Zero);
        w.Bits.Clear();
        foreach (int i in w.Litter) ((Terrain)Terrain).MovePrim(i, Terrain_.Prims[i].Center with { Z = -12 });
        w.Litter.Clear();
        w.Recall(none);
        Rods.Settle((Terrain)Terrain, w, double.PositiveInfinity);
        (w.Finished, w.Moving, w.Automatic) = (false, false, false);
        WorkSolids.Settle((Terrain)Terrain, w);
        Report(new WorldEvent(Time, "tick", w.Middle, 0.3));
    }

    /// <summary>A letter in the pocket of one of the dead.</summary>
    /// <param name="read">It is out.</param>
    internal WorkPiece AddLetter(Remains on, Action read)
    {
        var (at, turn) = Pocket(on);
        WorkPiece w = AddWork(WorkKinds.Letter(at, turn));
        w.OnOut = _ => read();
        _letters.Add((w, on));
        return w;
    }

    /// <summary>Nobody has to pull it out any more: it was read where it is.</summary>
    internal void Forget(Remains on)
    {
        foreach (var (w, o) in _letters)
        {
            if (!ReferenceEquals(o, on) || w.Finished) continue;
            foreach (WorkPart p in w.Parts) if (p.State == PartState.Seated) p.State = PartState.Gone;
            (w.Finished, w.Version) = (true, w.Version + 1);
        }
    }

    /// <summary>Somebody went through the papers of a cabinet without taking anything out by hand: the drawer is open, and there is nothing
    /// more to look for in it.</summary>
    internal void Leaf(WorkPiece w)
    {
        if (w.Finished) return;
        foreach (WorkPart p in w.Parts) if (p.Role == PartRole.Drawer) p.Out = Math.Max(p.Out, 0.9 * p.Travel);
        // (a folder that is being pulled out goes on doing that)
        bool held = false;
        foreach (WorkPart p in w.Parts) held |= p.Role == PartRole.Paper && p.State != PartState.Seated;
        w.Version++;
        if (!held) w.Finished = true;
    }

    /// <summary>The breast pocket, or the one at the back of somebody who lies on their face: it opens towards the head and a little
    /// away from the body.</summary>
    private static (Vec3 At, Mat3 Turn) Pocket(Remains b)
    {
        IReadOnlyList<Vec3> p = b.Points;
        Vec3 up = (p[Levels.Remains.Neck] - p[Levels.Remains.Waist]).Normalized(), belly = Vec3.Cross(p[Levels.Remains.ShoulderL] - p[Levels.Remains.ShoulderR], up).Normalized();
        if (belly.Z < -0.3) belly *= -1;
        Vec3 out_ = (up * 0.55 + belly * 0.83).Normalized(), across = Vec3.Cross(out_, belly).Normalized();
        if (across.Length < 0.5) across = Vec3.Cross(out_, Vec3.UnitZ).Normalized();
        Vec3 at = p[Levels.Remains.Waist] + (p[Levels.Remains.Neck] - p[Levels.Remains.Waist]) * 0.62 + belly * 0.10 + across * 0.04;
        return (at, Columns(across, out_, Vec3.Cross(across, out_)));
    }

    private static Mat3 Columns(Vec3 x, Vec3 y, Vec3 z) => new(x.X, y.X, z.X, x.Y, y.Y, z.Y, x.Z, y.Z, z.Z);

    // ---------------------------------------------------------------- what moves by itself

    private void StepWorks()
    {
        if (Time - _workClock < WorkDt - 1e-9) return;
        double dt = Math.Min(0.02, Time - _workClock);
        _workClock = Time;
        foreach (var (w, on) in _letters)
        {
            if (w.Finished || on.Asleep && w.Version > 0) continue;
            (w.At, w.Turn) = Pocket(on);
            w.Version++;
        }
        StepServices();
        StepProps(dt);
        foreach (WorkPiece w in _works)
        {
            if (!w.Finished) foreach (WorkPart p in w.Parts) if (p.State == PartState.Seated && p.Role is PartRole.Block or PartRole.Mesh && w.Clear(p.Behind) && w.Loose(p)) Release(w, p);
            if (w.Spread && !w.Finished && w.Count.Done is var cuts && cuts != w.Seen) (w.Seen, w.Moving) = (cuts, true);
            if (!w.Finished && w.Complete()) Finish(w);
            if (!w.Finished && w.Blind) Probe(w);
            if (w.Moving) Move(w, dt);
        }
        if (Time - _coreClock < 0.5) return;
        _coreClock = Time;
        Unmark();
        for (int i = 0; i < _things.Count; i++) if (_things[i].Dead && _cored.Add(_things[i])) DropCore(_things[i], i);
    }

    private void Move(WorkPiece w, double dt)
    {
        bool any = w.Spread && Rods.Settle((Terrain)Terrain, w, Time, p => _units.Exists(r => MathUtil.Hypot(r.Position.X - p.X, r.Position.Y - p.Y) < Girth(r) + 0.05), at =>
        {
            Report(new WorldEvent(Time, w.Kind == TrapKinds.Bars ? "clatter" : "paper", at, 0.4));
            Noise(at, w.Kind == TrapKinds.Bars ? 6 : 2, 0.4);
        });
        foreach (Bit b in w.Bits)
        {
            if (b.Lies) continue;
            any = true;
            b.Speed -= new Vec3(0, 0, WorkG * dt);
            b.At += b.Speed * dt;
            double floor = Terrain.Height(b.At.X, b.At.Y) + 0.004;
            if (b.At.Z > floor) continue;
            b.At = b.At with { Z = floor };
            if (b.Speed.Z < -0.5)
            {
                Report(new WorldEvent(Time, "tick", b.At, 0.2));
                b.Speed = new Vec3(0.5 * b.Speed.X, 0.5 * b.Speed.Y, -0.3 * b.Speed.Z);
            }
            else b.Lies = true;
        }
        foreach (WorkPart p in w.Parts)
        {
            if (p.State is not (PartState.Falling or PartState.Stowing or PartState.Returning)) continue;
            any = true;
            if (p.State == PartState.Falling) { if (p.Role == PartRole.Mesh) Over(w, p, dt); else if (w.Plain) Crumble(w, p); else if (p.Role is PartRole.Block or PartRole.Bystander) Topple(w, p, dt); else Fall(w, p, dt); continue; }
            double k = Math.Min(1, (Time - p.Since) / (p.State == PartState.Stowing ? StowTime : ReturnTime));
            Vec3 to = p.To!();
            double ease = k * k * (3 - 2 * k);
            p.At = p.From + (to - p.From) * ease + new Vec3(0, 0, (p.State == PartState.Stowing ? 0.35 : 0) * k * (1 - k));
            if (k < 1) continue;
            if (p.State == PartState.Returning) (p.State, p.Out) = (PartState.Seated, 0);
            else p.State = PartState.Gone;
        }
        w.Version++;
        w.Moving = any;
        WorkSolids.Settle((Terrain)Terrain, w);
    }

    /// <summary>Straight down, turning over on its flat side.</summary>
    private void Fall(WorkPiece w, WorkPart p, double dt)
    {
        double tall = p.Loot is { } k ? k.Size.Z / 2 : p.Solids.Length > 0 ? p.Solids[0].Size.Z / 2 : 0.012;
        bool flat = p.Loot is null || p.Role == PartRole.Paper;
        p.Speed -= new Vec3(0, 0, WorkG * dt);
        p.At += p.Speed * dt;
        if (flat && p.Tip < Math.PI / 2)
        {
            double step = Math.Min(6 * dt, Math.PI / 2 - p.Tip);
            p.Tip += step;
            p.Turn = p.Turn * Mat3.FromQuat(Quat.FromAxisAngle(Vec3.UnitX, step));
        }
        // (a cover is held in its middle, a find stands on its foot)
        double under = p.Loot is not null && !flat ? 0.002 : Math.Max(0.004, tall * Math.Cos(p.Tip)), floor = Terrain.Height(p.At.X, p.At.Y) + under;
        if (p.At.Z > floor) return;
        p.At = p.At with { Z = floor };
        if (p.Speed.Z < -0.4)
        {
            double loud = p.Role == PartRole.Paper ? 0.1 : Math.Min(1, 0.25 * -p.Speed.Z);
            Report(new WorldEvent(Time, p.Role == PartRole.Paper ? "paper" : "clatter", p.At, loud));
            Noise(p.At, 2 + 6 * loud, 0.4);
        }
        p.Speed = Vec3.Zero;
        if (flat && p.Tip < Math.PI / 2 - 1e-6) return;
        p.State = PartState.Lying;
        if (p.Loot is not { } find) return;
        p.State = PartState.Gone;
        Lay(find, null, OnFloor(p.At) + new Vec3(0, 0, find.Size.Z / 2), 0);
    }

    /// <summary>A block goes over its far lower edge, something that stood behind it over its front.</summary>
    private void Topple(WorkPiece w, WorkPart p, double dt)
    {
        bool block = p.Role == PartRole.Block;
        double high = block ? WorkKinds.BlockHigh : 1.05, thick = block ? WorkKinds.WallThick : 0.31;
        double lean = p.Tip - Math.Atan2(thick, high); // (from where it would stand on its edge)
        p.Speed = new Vec3(p.Speed.X + (1.5 * WorkG / high * Math.Sin(Math.Max(0.12, lean)) + 0.6) * dt, 0, 0);
        p.Tip = Math.Min(Math.PI / 2, p.Tip + p.Speed.X * dt);
        double way = block ? -w.Side : 1;
        var edge = new Vec3(0, way * thick / 2, 0);
        Mat3 over = Mat3.FromQuat(Quat.FromAxisAngle(Vec3.UnitX, -way * p.Tip));
        p.At = w.World(p.Seat + p.Turned * (edge + over * (edge * -1)));
        p.Turn = w.Turn * p.Turned * over;
        if (p.Tip < Math.PI / 2 - 1e-9) return;
        Vec3 there = w.World(p.Seat + p.Turned * new Vec3(0, way * (thick + high) / 2, 0));
        p.State = block ? PartState.Gone : PartState.Lying;
        Report(new WorldEvent(Time, block ? "wall_falls" : "locker_falls", there, 1));
        Noise(there, block ? 20 : 14);
        Shake(there, 0.6 * ShakeOfBlast);
        if (!block) return;
        Billow(there, 0.5, 14);
        // whoever stands there has it on their back
        foreach (Robots.IRobot r in _units)
        {
            Vec3 l = w.Local(r.Position);
            if (Math.Abs(l.X) < WorkKinds.BlockWide / 2 && l.Y * way > 0 && l.Y * way < high + thick && l.Z < 0.6) r.Hurt(0.35);
        }
        Opened(w);
    }

    private void Opened(WorkPiece w)
    {
        if (_site is not { } level) return;
        foreach (int c in w.Cells) level.Open[c] = true;
        level.Changed();
    }

    // ---------------------------------------------------------------- what comes of it

    /// <summary>The fingers opened on something that was out of its place.</summary>
    private void LetGo(WalkerRobot? by, WorkPiece w, WorkPart p)
    {
        (p.From, p.Since, p.Speed, p.Tip) = (p.At, Time, Vec3.Zero, 0);
        w.Moving = true;
        if (p.Socket is not null)
        {
            (p.State, p.To) = (PartState.Returning, () => w.Home(p));
            return;
        }
        if (p.Loot is not { } find || by is null) { p.State = PartState.Falling; return; }
        ArmParams arm = by.Params.Loadout.Arm!;
        if (by.Carried + find.Mass > arm.Basket + 1e-9)
        {
            by.ArmReport = $"ARM: basket full. {find.Name} {find.Mass:F2} kg, load {by.Carried:F1}/{arm.Basket:F1} kg";
            p.State = PartState.Falling;
            return;
        }
        (p.State, p.To) = (PartState.Stowing, () => by.Position + Mat3.FromQuat(by.Attitude) * new Vec3(-0.2 * by.Params.Chassis.BodySize.X, 0, by.Params.Chassis.BodySize.Z / 2 + 0.02));
        Load(by, find);
    }

    private void Load(WalkerRobot by, SalvageKind find)
    {
        by.Basket.Add(find);
        Report(new WorldEvent(Time, "pickup", by.Position));
        by.ArmReport = $"ARM: {find.Name} loaded. {by.Carried:F1} kg, value {by.CarriedValue:F0}";
    }

    /// <summary>Nothing holds the block of a wall any more, or the mesh behind it.</summary>
    private void Release(WorkPiece w, WorkPart p)
    {
        (p.State, p.Since, p.Tip, p.Speed, w.Moving) = (PartState.Falling, Time, 0, Vec3.Zero, true);
        w.Version++;
        if (p.Role == PartRole.Mesh) { (p.At, p.Turn) = w.Leaning(p, 0); return; }
        // away from whoever cut it
        WalkerRobot? near = null;
        foreach (WalkerRobot r in _walkers) if (r.Params.Loadout.Arm is not null && (near is null || (r.Position - w.At).Length < (near.Position - w.At).Length)) near = r;
        w.Side = near is not null && w.Local(near.Position).Y < 0 ? -1 : 1;
        Report(new WorldEvent(Time, "wall_gives", w.At + new Vec3(0, 0, 0.5), 0.8));
        foreach (WorkPart o in w.Parts)
        {
            if (o.Role == PartRole.Bystander && o.State == PartState.Seated && w.Side > 0) o.State = PartState.Falling;
            if (o.Role == PartRole.Mesh) w.Hang(o);
        }
    }

    private void Finish(WorkPiece w)
    {
        (w.Finished, w.Version) = (true, w.Version + 1);
        if (w.Kind == "circuit" && w.Of >= 0 && w.Of < _doors.Count && _doors[w.Of] is { State: not Door.Blown } d)
        {
            (d.Target, d.MovedAt) = (Door.Open, Time + 0.6);
            Report(new WorldEvent(Time, "door_power", w.Middle, 0.6));
            Report(new WorldEvent(Time, "door", d.Door.At + new Vec3(0, 0, 0.6)));
            Noise(d.Door.At, 8);
        }
        if (w.Service) { Served(w); return; }
        bool byHand = !w.Automatic;
        foreach (WalkerRobot r in _walkers)
            if (r.Hand is not null && (r.Position - w.At).Length < 1.6)
            {
                r.ArmReport = w.Kind switch { "circuit" => "Circuit closed. Door opening", "wall" => "Wall open", "furniture" => w.CameOf, TrapKinds.Bars => "Rebar trap cut away", TrapKinds.Vines => "Vines down. Way clear", _ => r.ArmReport };
                if (!byHand) continue;
                byHand = false;
                if (ByHand?.Invoke(w.Kind) is { } said) r.ArmReport = said;
            }
        w.OnFinished?.Invoke();
    }

    /// <summary>It parted something that was still live: a cable under current, a hose under pressure, a band under tension, a gun's trigger.</summary>
    private void Shock(WalkerRobot w, Vec3 at, Peril how)
    {
        w.Hurt(how switch { Peril.Spring => 0.08, Peril.Round => 0.04, _ => 0.05 });
        w.ArmReport = how switch
        {
            Peril.Steam => "ARM: hose was under pressure. Close the valve first", Peril.Spring => "ARM: band was under tension. Release the brake first",
            Peril.Round => "ARM: gun fired. Pull the safety pin first", _ => "ARM: cable was live. Pull the isolator first",
        };
        Report(new WorldEvent(Time, how switch { Peril.Steam => "steam", Peril.Spring => "whip", Peril.Round => "stray", _ => "shock" }, at, 0.8));
        Noise(at, how switch { Peril.Round => 25, Peril.Spring => 12, _ => 9 });
        if (how == Peril.Round) Shine(new Glow(GlowKind.Muzzle, at, 0.07, Time));
        if (how == Peril.Current && w.Radio is { } r) r.JamUntil = Time + 1.2;
        if (how is Peril.Current or Peril.Round) _hazards?.Ignite(at, this);
    }

    /// <summary>A blast opens what is thin enough.</summary>
    private void BlowOpen(WorkPiece w, Vec3 at, double reach)
    {
        if (w.Kind != "wall" || w.Finished || w.Plain && !w.Fell) return;
        Vec3 l = w.Local(at);
        if (w.Plain)
        {
            // (a mesh in the open does not stand up to that)
            if (Math.Abs(l.X) < WorkKinds.BlockWide / 2 + 0.3 * reach && Math.Abs(l.Y - w.Parts[^1].Seat.Y) < reach) foreach (Joint j in w.Joints) (j.Done, j.Progress) = (true, 1);
            return;
        }
        double across = Math.Max(0, Math.Abs(l.X) - WorkKinds.BlockWide / 2);
        if (MathUtil.Hypot(across, l.Y) > reach) return;
        foreach (Joint j in w.Joints) (j.Done, j.Progress) = (true, 1);
        w.Side = l.Y < 0 ? -1 : 1;
        foreach (WorkPart p in w.Parts)
        {
            if (p.Role == PartRole.Bystander) { p.State = PartState.Lying; (p.At, p.Turn) = w.Flat(p); }
            else p.State = PartState.Gone;
        }
        (w.Finished, w.Version) = (true, w.Version + 1);
        WorkSolids.Settle((Terrain)Terrain, w);
        Report(new WorldEvent(Time, "collapse", w.At));
        Billow(w.At, 0.5, 16);
        Opened(w);
    }

    // ---------------------------------------------------------------- machines that were stopped

    /// <summary>What is worth having of it broke off with its housing.</summary>
    private void DropCore(Thing t, int index)
    {
        string? kind = Array.Find(WorkKinds.Machines, k => k.Equals(t.Breed.Name, StringComparison.OrdinalIgnoreCase));
        if (kind is null) return;
        var (wide, depth, front, high) = WorkKinds.Footprint(kind);
        for (int k = 0; k < 24; k++)
        {
            double a = 0.6 + k * Math.Tau / 12, far = k < 12 ? 0.55 : 0.8, x = t.Position.X + far * Math.Cos(a), y = t.Position.Y + far * Math.Sin(a);
            if (_site is { } level && !level.IsOpen(x, y) || Math.Abs(Terrain.Height(x, y) - Terrain.Height(t.Position.X, t.Position.Y)) > 0.05) continue;
            // its front to where there is room
            double yaw = a - Math.PI / 2;
            Mat3 r = Mat3.FromYawPitchRoll(yaw, 0, 0);
            var at = new Vec3(x, y, Terrain.Height(x, y));
            bool free = true;
            for (double u = -wide / 2; u <= wide / 2 + 1e-9 && free; u += wide / 4)
                for (double v = front - depth; v <= front + 0.35 && free; v += 0.1)
                    foreach (double z in new[] { 0.05, 0.5 * high, high }) if (Terrain.SolidAt(at + r * new Vec3(u, v, z))) free = false;
            foreach (Robots.IRobot o in _units) free &= MathUtil.Hypot(o.Position.X - x, o.Position.Y - y) > 0.4;
            if (!free) continue;
            WorkPiece w = WorkKinds.Machine(kind, at, yaw, 7 + 31 * index + (_site?.Seed ?? 0), 1);
            w.Key = $"core-{index}";
            AddWork(w);
            _cores.Add((w, new WorkSpec(w.Key, kind, at, yaw, 7 + 31 * index + (_site?.Seed ?? 0), 1, 0, Array.Empty<int>())));
            Report(new WorldEvent(Time, "clatter", at, 0.8));
            return;
        }
    }
    private readonly List<(WorkPiece Piece, WorkSpec From)> _cores = new();

    // ---------------------------------------------------------------- the scanner that looks into walls

    /// <summary>What a scanner sees of the wall ahead of it. A weak one is thin and has a few bars; the rest are a mesh in half a metre
    /// and more, or have solid ground behind them.</summary>
    internal Protocol.WallReading ScanWall(Vec3 eye, Vec3 dir, Rng rng)
    {
        const double near = 0.9;
        if (Terrain.RayAll(eye, dir, near, null) is not { } hit || Math.Abs(hit.Normal.Z) > 0.6 || hit.Material is not (Levels.Materials.Concrete or Levels.Materials.Brick)) return new(double.PositiveInfinity, null, 0, false, false);
        double far = hit.T + 0.004 * rng.NextGaussian();
        WorkPiece? weak = _works.Find(w => w.Kind == "wall" && !w.Finished && !w.Plain && Math.Abs(w.Local(eye + dir * (hit.T + 0.05)).Y) < 0.08 && Math.Abs(w.Local(eye + dir * hit.T).X) < WorkKinds.WallWide / 2);
        if ((weak?.Thick ?? Through(eye + dir * hit.T, dir)) is not { } thick) return new(far, null, -1, false, false);
        int bars = -1;
        if (weak is not null) { bars = 0; foreach (Joint j in weak.Joints) if (j.Kind == JointKind.Bar && !j.Done) bars++; }
        bool behind = Terrain.RayAll(eye + dir * (hit.T + thick + 0.01), dir, 0.45, null) is not null;
        return new(far, Math.Max(0.01, thick + 0.006 * rng.NextGaussian()), bars, true, behind);
    }

    // ---------------------------------------------------------------- the arm by itself

    /// <summary>What an arm would do to it by itself (null: it has not got what it takes, or it is done).</summary>
    private static ArmTask? JobOf(ArmParams arm, WorkPiece w)
    {
        if (w.Finished || w.Service || w.Kind is "letter" or "cabinet") return null; // (those are read)
        foreach (Joint j in w.Joints) if (!arm.Has(j.With(arm.Has))) return null;
        if (w.Spread) return ArmTask.Clear;
        if (w.Kind is "wall" or "furniture") return ArmTask.Demolish;
        if (!arm.Has(HandTool.Gripper)) return null;
        return w.Kind == "circuit" ? ArmTask.Rewire : ArmTask.Dismantle;
    }

    /// <summary>The point before it that is nearest to an arm.</summary>
    private static Vec3 Before(WorkPiece w, Vec3 from)
    {
        if (w.Spread) return w.Nearest(from);
        if (w.Next() is { } n) return w.Mirrored(from) ? w.World(w.Local(n.At) with { Y = -w.Local(n.At).Y }) : n.At;
        return w.World(new Vec3(0, w.Mirrored(from) ? -0.07 : 0.1, w.Centre.Z));
    }

    /// <summary>How long it still takes it [s].</summary>
    private static double Remaining(WorkPiece w)
    {
        double did = 0;
        if (w.Lined) return Math.Max(4, w.AutoTime);
        if (w.Plain)
        {
            // the front of it from outside, its back from within the opening
            double all = 0;
            foreach (Joint j in w.Joints) if (j.Behind >= 0 == w.Fell) { all += Weight(j); did += Weight(j) * j.Share; }
            return Math.Max(4, (w.Fell ? w.BackTime : w.AutoTime) * (1 - did / Math.Max(1, all)));
        }
        var (_, of) = w.Count;
        foreach (Joint j in w.Joints) if (!w.Lined || j.Line) did += j.Share;
        foreach (WorkPart p in w.Parts) if (p.Role is not (PartRole.Block or PartRole.Bystander) && (p.Off || p.State == PartState.Plugged)) did++;
        return w.AutoTime * Math.Max(0.15, 1 - did / Math.Max(1, of));
    }

    /// <summary>About how long each takes [s].</summary>
    private static double Weight(Joint j) => j.Kind switch { JointKind.Seam => 20, JointKind.Spot => 3.5, _ => 3 };

    /// <summary>What it takes for what is left to do from here, one tool after the other, and until which share of its time.</summary>
    private static (HandTool Tool, double Until)[] Tools(WorkPiece w)
    {
        var l = new List<(HandTool, double)>();
        double all = 0;
        foreach (Joint j in w.Joints)
        {
            if (j.Done || w.Plain && j.Behind >= 0 != w.Fell || w.Lined && !j.Line) continue;
            all += Weight(j);
            if (l.Count > 0 && l[^1].Item1 == j.Tool) l[^1] = (j.Tool, all); else l.Add((j.Tool, all));
        }
        return l.ConvertAll(t => (t.Item1, t.Item2 / Math.Max(1e-9, all))).ToArray();
    }

    /// <summary>What an arm cuts a trap with.</summary>
    private static HandTool Blade(ArmParams arm, WorkPiece w) => w.Joints[0].With(arm.Has);

    /// <summary>What of a trap an arm gets at from where its unit stands.</summary>
    private static List<Joint> Within(WalkerRobot by, WorkPiece w)
    {
        Vec3 s = Shoulder(by);
        double reach = by.Params.Loadout.Arm!.Reach + 0.12;
        return new List<Joint>(w.Joints).FindAll(j => !j.Done && w.World(j.At) is var p && MathUtil.Hypot(p.X - s.X, p.Y - s.Y) < reach && p.Z - s.Z < reach);
    }

    /// <summary>How long it takes over that [s].</summary>
    private static double Trimming(WalkerRobot by, WorkPiece w) => 1.5 + w.AutoTime / w.Joints.Count * Within(by, w).Count;

    private void Trim(WalkerRobot by, WorkPiece w)
    {
        w.Automatic = true;
        foreach (Joint j in Within(by, w)) if (j.After < 0 || w.Joints[j.After].Done) (j.Done, j.Progress) = (true, 1);
        w.Version++;
        var (done, of) = w.Count;
        by.ArmReport = done < of ? $"ARM: cuts left {of - done}. Drive up to them" : w.Kind == TrapKinds.Bars ? "ARM: rebar trap cut away" : "ARM: vines down. Way clear";
    }

    /// <summary>It can be heard while it works, and it notices when somebody else has finished it.</summary>
    /// <returns>There is nothing left to do.</returns>
    private bool WorkAlone(WalkerRobot w, ArmJob j)
    {
        if (_works[j.Index].Finished) { w.ArmJob = null; return true; }
        if (Time - _aloneClock < 0.2) return false;
        _aloneClock = Time;
        double turns = (Time - j.Started) % 7;
        if (j.Task == ArmTask.Rewire) return false;
        // it saws and stops to look, in turns
        HandTool? now = j.ToolAt(Time);
        string? what = j.Task == ArmTask.Clear ? (Time - j.Started) % 2.5 is > 1.5 and < 1.7 ? _works[j.Index].Kind == TrapKinds.Bars ? "bar_cut" : "snip" : null : j.Task == ArmTask.Demolish ? now == HandTool.Hammer ? "hammer" : now == HandTool.Shears ? (Time - j.Started) % 1.6 < 0.2 ? "bar_cut" : null : turns < 5.5 ? "saw" : null : turns < 2 ? "screw" : turns < 4 ? "grind" : null;
        if (what is null) return false;
        Report(new WorldEvent(Time, what, j.At ?? w.Position, 0.8));
        Noise(j.At ?? w.Position, what is "saw" or "hammer" ? 22 : what == "bar_cut" ? 14 : what == "grind" ? 9 : 3, 0.12);
        return false;
    }

    /// <summary>All that was left to do is done at once.</summary>
    private void Complete(WalkerRobot by, WorkPiece w)
    {
        w.Automatic = true;
        if (w.Blind) { (w.Joints[0].Done, w.Joints[0].Progress) = (true, 1); Array.Fill(w.Joints[0].Cut, 1); return; }
        if (w.Plain)
        {
            // (it does not reach the back of a wall from outside)
            bool back = w.Fell;
            foreach (Joint j in w.Joints) if (j.Behind >= 0 == back) { (j.Done, j.Progress) = (true, 1); Array.Fill(j.Cut, 1); }
            w.Version++;
            by.ArmReport = "ARM: done";
            return;
        }
        foreach (Joint j in w.Joints) { if (w.Lined && !j.Line) continue; (j.Done, j.Progress) = (true, 1); Array.Fill(j.Cut, 1); }
        by.ArmReport = w.Kind switch { "wall" => "Wall open", "furniture" => w.CameOf, "circuit" => "Circuit closed. Door opening", _ => $"ARM: {w.Name} dismantled" };
        foreach (WorkPart p in w.Parts)
        {
            if (p.State != PartState.Seated || p.Role is PartRole.Block or PartRole.Bystander) continue;
            if (p.Stays) { p.Out = p.Travel; continue; }
            if (p.Socket is not null) { p.State = PartState.Plugged; continue; }
            (p.At, p.Turn) = w.Where(p);
            p.State = PartState.Held;
            w.OnOut?.Invoke(p);
            LetGo(by, w, p);
        }
        w.Version++;
        w.Moving = true;
    }

    // ---------------------------------------------------------------- how it is kept

    private List<WorkState> KeepWorks()
    {
        var l = new List<WorkState>();
        KeepCuts(l);
        KeepProps(l);
        foreach (var (_, s) in _cores) l.Add(new WorkState(s.Key + ":" + s.Kind, new[] { s.At.X, s.At.Y, s.At.Z, s.Yaw, s.Seed })); // (first where it is, then how far)
        foreach (WorkPiece w in _works) if (w.Key.Length > 0 && w.Touched) l.Add(new WorkState(w.Key, w.Keep()));
        return l;
    }

    private void RecallWorks(IReadOnlyList<WorkState> l)
    {
        foreach (WorkState s in l)
        {
            if (s.Key.StartsWith("prop-", StringComparison.Ordinal) || s.Key.StartsWith("furniture-", StringComparison.Ordinal) || RecallCut(s)) continue; // (props come later)
            if (s.Key.Split(':') is [var key, var kind] && s.Did.Count == 5)
            {
                var spec = new WorkSpec($"old{key}", kind, new Vec3(s.Did[0], s.Did[1], s.Did[2]), s.Did[3], (int)s.Did[4], 1, 0, Array.Empty<int>());
                _cores.Add((AddWork(spec.Make()), spec));
                continue;
            }
            WorkPiece? w = _works.Find(o => o.Key == s.Key) ?? _works.Find(o => o.Key == "old" + s.Key);
            if (w is null) continue;
            w.Recall(s.Did);
            WorkSolids.Settle((Terrain)Terrain, w);
            if (w.Spread)
            {
                Rods.Settle((Terrain)Terrain, w, double.PositiveInfinity);
                w.Seen = w.Count.Done;
                if (w.Finished) w.OnFinished?.Invoke();
            }
            foreach (WorkPart p in w.Parts)
                if (p.Role == PartRole.Block && p.State != PartState.Seated)
                {
                    if (w.Plain) Litter(w);
                    if (w.Finished || !w.Plain) Opened(w); // (with a mesh in it nobody gets through yet)
                }
            w.Finished |= w.Blind && w.Joints[0].Share > KeptRock;
            Retire(w);
        }
    }
}
