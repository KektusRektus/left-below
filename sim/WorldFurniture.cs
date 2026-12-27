using System;
using System.Collections.Generic;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Work;

namespace LeftBelow.Sim;

/// <summary>Something before a unit that its saw or its shears can cut up.</summary>
/// <param name="Index">Which piece of furniture of the level.</param>
/// <param name="Face">What the arm goes to first.</param>
/// <param name="TooDeep">No saw comes out at the other side from here, and there is nothing for shears either.</param>
/// <param name="TooClose">Whoever leads the arm by hand has no room to turn the saw to it.</param>
public sealed record FurnitureSpot(int Index, string Name, Vec3 Face, bool TooDeep, bool TooClose);

/// <summary>Saws go through furniture, and shears take the legs off it. What to cut is laid out before a unit when it starts, whichever side
/// it stands on; what holds and what falls then is for <see cref="Carving"/>.</summary>
public sealed partial class World
{
    /// <summary>In an <see cref="ArmOption"/>: furniture that nobody has started on.</summary>
    internal const int AnyFurniture = -3;
    /// <summary>A window is so wide to either side of the unit, narrower where something is in the way, and so high; what is hardly higher is cut right up [m].</summary>
    private static readonly double[] WindowHalf = { 0.35, 0.31, 0.27 };
    private const double WindowHigh = 0.62, NoTop = 0.85, LeastLeft = 0.06, FurnitureNear = 0.75, FurnitureThick = 1.25, FurnitureEase = 5, BarsBehind = 0.45, MostAside = 0.6, HandRoom = 0.17, NextTo = 0.15;
    private const int MostBars = 8;

    private Carving?[]? _carvings;
    private readonly List<int> _uprooted = new();
    private bool _bringingBack;

    /// <summary>Shapes of the level that are not where they were built any more, or will not be for long: furniture that was cut into. Only ever grows.</summary>
    public IReadOnlyList<int> Uprooted => _uprooted;

    private Carving? CarvingOf(int i)
    {
        if (_ground is not { } t) return null;
        if (_carvings is null || _carvings.Length < t.Furnishings.Count) Array.Resize(ref _carvings, t.Furnishings.Count);
        return _carvings[i] ??= new Carving(t, i, t.Furnishings[i], () => Time)
        {
            Landed = (at, loud, big) =>
            {
                Report(new WorldEvent(Time, big ? "locker_falls" : "clatter", at, big ? 1 : 0.6 * loud));
                Noise(at, big ? 14 : 3 + 5 * loud, big ? 1 : 0.3);
            },
            Fell = (lo, hi, mass) =>
            {
                if (_bringingBack || hi.Z < 0.35 && mass < 8) return;
                Vec3 middle = new((lo.X + hi.X) / 2, (lo.Y + hi.Y) / 2, 0.2);
                Billow(middle, Math.Min(0.5, 0.4 * MathUtil.Hypot(hi.X - lo.X, hi.Y - lo.Y)), mass > 20 ? 7 : 3);
                if (mass > 20) { Shake(middle, 0.25 * ShakeOfBlast); Report(new WorldEvent(Time, "locker_falls", middle, 0.8)); Noise(middle, 14); }
                foreach (Robots.IRobot r in _units)
                    if (r.Position.X > lo.X && r.Position.X < hi.X && r.Position.Y > lo.Y && r.Position.Y < hi.Y && hi.Z > r.Position.Z + 0.1) r.Hurt(Math.Min(0.15, 0.003 * mass));
            },
        };
    }

    /// <summary>Its axes as whoever comes from there sees them: x to the right hand of what looks at them, y towards them.</summary>
    private static Mat3 FrameFor(Furnishing f, Vec3 way)
    {
        double yaw = Math.Atan2(way.X, -way.Y); // (y against the way it looks)
        return Mat3.FromYawPitchRoll(f.Yaw + Math.Round((yaw - f.Yaw) / (Math.PI / 2)) * (Math.PI / 2), 0, 0);
    }

    /// <summary>What a unit has before it: a line of sight at the height of what is in its way, or a leg within reach.</summary>
    private (Carving Of, Shard At)? FurnitureAhead(WalkerRobot w)
    {
        if (w.Params.Loadout.Arm is not { } arm || !arm.Has(HandTool.Saw) && !arm.Has(HandTool.Shears) || _ground is not { } t || t.Furnishings.Count == 0) return null;
        Vec3 way = ((Mat3.FromQuat(w.Attitude) * Vec3.UnitX) with { Z = 0 }).Normalized(), s = Shoulder(w), side = new(-way.Y, way.X, 0);
        double floor = Terrain.Height(s.X, s.Y), best = FurnitureNear, thin = arm.Has(HandTool.Shears) ? 0.72 : 0;
        (Carving, Shard)? hit = null, leg = null;
        for (int i = 0; i < t.Furnishings.Count; i++)
        {
            Furnishing f = t.Furnishings[i];
            if (MathUtil.Hypot(f.At.X - s.X, f.At.Y - s.Y) > 3 || Forbidden(f)) continue;
            Carving c = CarvingOf(i)!;
            if (c.Moves) continue;
            foreach (Shard b in c.Shards)
            {
                if (arm.Has(HandTool.Saw) || b.Thin)
                    for (double z = 0.10; z < 0.62; z += 0.07)
                        foreach (double u in new[] { 0.0, -0.12, 0.12, -0.20, 0.20 })
                            if (b.Pierced(s with { Z = floor + z } + side * u, way, 0) is { Out: > 0 } p && Math.Max(0, p.In) + 0.05 * Math.Abs(u) is var far && far < best) (best, hit) = (far, (c, b));
                if (!b.Thin || b.At.Z - b.Half.Length > floor + 0.7) continue;
                Vec3 q = Bite(b, s with { Z = floor + 0.18 }, floor), d = q - s;
                double near = MathUtil.Hypot(d.X, d.Y), ahead = d.X * way.X + d.Y * way.Y;
                if (near < thin && ahead > 0.25 * near && Math.Abs(d.X * side.X + d.Y * side.Y) < MostAside) (thin, leg) = (near, (c, b));
            }
        }
        if ((hit ?? leg) is not { } found) return null;
        // (not through a wall)
        double to = hit is null ? thin : best;
        Vec3 dir = hit is null ? ((Bite(leg!.Value.Item2, s, floor) - s) with { Z = 0 }).Normalized() : way;
        return to > 0.05 && t.Inside(s with { Z = floor + 0.3 } + dir * (0.5 * to), p => p.Kind == "wall") || t.Inside(s with { Z = floor + 0.3 } + dir * (to - 0.02), p => p.Kind == "wall") ? null : found;
    }

    /// <summary>Nobody saws into those.</summary>
    private static bool Forbidden(Furnishing f) => f.Name is "gas bottles" or "ammunition";

    /// <summary>What is before a unit that must not be cut (null: nothing).</summary>
    public string? DangerBefore(WalkerRobot w)
    {
        if (w.Params.Loadout.Arm is not { } arm || !arm.Has(HandTool.Saw) || _ground is not { } t) return null;
        Vec3 way = ((Mat3.FromQuat(w.Attitude) * Vec3.UnitX) with { Z = 0 }).Normalized(), s = Shoulder(w);
        foreach (Furnishing f in t.Furnishings)
        {
            if (!Forbidden(f) || MathUtil.Hypot(f.At.X - s.X, f.At.Y - s.Y) > 3) continue;
            for (int i = f.First; i < f.First + f.Count; i++)
            {
                Aabb b = t.Prims[i].Bounds;
                for (double x = 0.05; x < 0.6; x += 0.05)
                    foreach (double u in new[] { -0.15, 0, 0.15 })
                        if (s + way * x + new Vec3(-way.Y, way.X, 0) * u is var p && p.X > b.X0 && p.X < b.X1 && p.Y > b.Y0 && p.Y < b.Y1) return f.Name;
            }
        }
        return null;
    }

    /// <summary>Where shears get at a thin part best: the point of it nearest to them, not right at its ends and not too high.</summary>
    private static Vec3 Bite(Shard b, Vec3 from, double floor)
    {
        Vec3 a = b.Axis(b.Along);
        double h = b.Size(b.Along) - 0.03, lo = -h, hi = h;
        if (Math.Abs(a.Z) > 0.3)
        {
            double z0 = (floor + 0.10 - b.At.Z) / a.Z, z1 = (floor + 0.62 - b.At.Z) / a.Z;
            (lo, hi) = (Math.Max(lo, Math.Min(z0, z1)), Math.Min(hi, Math.Max(z0, z1)));
            if (lo > hi) return b.At + a * (Math.Abs(lo) < h ? lo : 0);
        }
        return b.At + a * Math.Clamp(Vec3.Dot(from - b.At, a), lo, hi);
    }

    /// <summary>What the saw or the shears of a unit would start on before it (null: no furniture there).</summary>
    public FurnitureSpot? FurnitureBefore(WalkerRobot w)
    {
        if (FurnitureAhead(w) is not { } f) return null;
        WorkPiece? p = Lay(w, f.Of, f.At, false);
        return new FurnitureSpot(f.Of.Index, f.Of.Of.Name, p?.Next() is { } n ? n.At : f.At.At, p is null, p is { Lined: true } && p.Local(Shoulder(w)).Y - p.Thick / 2 < HandRoom);
    }

    /// <summary>It starts: the lines are on it. What somebody has begun from there already goes on.</summary>
    /// <param name="hand">The operator leads the arm.</param>
    internal WorkPiece? StartOnFurniture(WalkerRobot w, bool hand)
    {
        if (FurnitureAhead(w) is not { } f || Lay(w, f.Of, f.At, hand) is not { } p) return null;
        for (int i = _works.Count - 1; i >= 0; i--)
        {
            WorkPiece o = _works[i];
            if (!ReferenceEquals(o.Carving, f.Of) || o.Finished) continue;
            Vec3 l = o.Local(p.At);
            if (Vec3.Dot(o.Turn * Vec3.UnitY, p.Turn * Vec3.UnitY) > 0.99 && Math.Abs(l.X) < 0.15 && Math.Abs(l.Y) < 0.1 && o.Joints.Count == p.Joints.Count) return o;
            if (!o.Touched) Withdraw(o);
        }
        p.LaidAt = Time;
        return AddWork(p);
    }

    /// <summary>What there is to cut from where a unit stands: a window for the saw, and thin parts for the shears (null: nothing).</summary>
    private WorkPiece? Lay(WalkerRobot w, Carving c, Shard at, bool hand)
    {
        ArmParams arm = w.Params.Loadout.Arm!;
        Vec3 s = Shoulder(w), way = ((Mat3.FromQuat(w.Attitude) * Vec3.UnitX) with { Z = 0 }).Normalized();
        double floor = Terrain.Height(s.X, s.Y);
        s = s with { Z = floor };
        Mat3 r = FrameFor(c.Of, way);
        Vec3 Out = r * Vec3.UnitY, X = r * Vec3.UnitX;
        (Vec3 Lo, Vec3 Hi) Extent(Shard b)
        {
            Vec3 lo = new(1e9, 1e9, 1e9), hi = lo * -1;
            for (int i = 0; i < 8; i++)
            {
                Vec3 p = r.TransposeMultiply(b.Corner(i) - s);
                (lo, hi) = (new Vec3(Math.Min(lo.X, p.X), Math.Min(lo.Y, p.Y), Math.Min(lo.Z, p.Z)), new Vec3(Math.Max(hi.X, p.X), Math.Max(hi.Y, p.Y), Math.Max(hi.Z, p.Z)));
            }
            return (lo, hi);
        }
        // everything from here on is seen from the shoulder: y is how far something is this side of it
        List<List<Shard>> groups = c.Groups();
        List<Shard> with = groups.Find(g => g.Contains(at)) ?? new List<Shard>();
        groups.Remove(with);
        // (what stands right behind it is in the way too: an open door is not all of a locker)
        double Deep(List<Shard> g, bool far)
        {
            double y = double.NaN;
            foreach (Shard b in g)
            {
                var (lo, hi) = Extent(b);
                if (lo.Z > WindowHigh || lo.Y > -0.05 || lo.X > WindowHalf[^1] || hi.X < -WindowHalf[^1]) continue;
                y = double.IsNaN(y) ? (far ? lo.Y : hi.Y) : far ? Math.Min(y, lo.Y) : Math.Max(y, hi.Y);
            }
            return y;
        }
        for (bool more = true; more;)
        {
            more = false;
            double front = Deep(with, false), behind = Deep(with, true);
            foreach (List<Shard> g in groups)
            {
                if (Deep(g, false) is not (< 0 and var y) || Deep(g, true) is var end && (y < behind - NextTo || Math.Max(front, y) - Math.Min(behind, end) > FurnitureThick || y > front + NextTo)) continue;
                with = new List<Shard>(with);
                with.AddRange(g);
                groups.Remove(g);
                more = true;
                break;
            }
        }
        double plane = double.NegativeInfinity, back = double.PositiveInfinity, left = 1e9, right = -1e9, top = 0;
        foreach (Shard b in with)
        {
            var (lo, hi) = Extent(b);
            top = Math.Max(top, hi.Z);
            if (lo.Z > WindowHigh || lo.Y > -0.05) continue;
            if (!b.Thin) (left, right) = (Math.Min(left, lo.X), Math.Max(right, hi.X));
            if (lo.X > WindowHalf[0] || hi.X < -WindowHalf[0]) continue;
            (plane, back) = (Math.Max(plane, Math.Min(hi.Y, -0.05)), Math.Min(back, lo.Y));
        }
        double thick = plane - back;
        // (deeper than the saw is long: from further in it goes on)
        bool beyond = groups.Exists(g => Deep(g, false) is < 0 and var y && y > back - 1);
        var joints = new List<Joint>();
        bool lines = false;
        double x0 = -9, x1 = 9, z1 = 9, half = WindowHalf[^1];
        if (arm.Has(HandTool.Saw) && left < right && thick is > 0 and < FurnitureThick && plane > -FurnitureNear && (!hand || plane < -HandRoom))
        {
            foreach (double h in WindowHalf)
            {
                bool free = true;
                foreach (int side in new[] { -1, 1 })
                    foreach (double z in new[] { 0.10, 0.35, 0.60 })
                        foreach (double y in new[] { 0.05, 0.14, 0.23 }) free &= !Terrain.SolidAt((s + X * (side * (h + 0.05)) + Out * (plane + y)) with { Z = floor + z });
                if (!free) continue;
                half = h;
                break;
            }
            bool over = top > NoTop, l = left < -half - LeastLeft, q = right > half + LeastLeft;
            double high = over ? WindowHigh : Math.Min(top, WindowHigh + 0.02);
            void Line(Vec3 a, Vec3 b)
            {
                int n = Math.Max(4, (int)Math.Round((b - a).Length / 0.025));
                var cut = new double[n];
                var on = new double[n];
                int solid = 0;
                for (int i = 0; i < n; i++)
                {
                    Vec3 p = a + (b - a) * ((i + 0.5) / n);
                    on[i] = double.NaN;
                    foreach (Shard m in with)
                        if (m.Pierced(s + r * p, Out * -1, 0.004) is { } d && d.Out > -0.03 && d.In < thick + 0.02) on[i] = double.IsNaN(on[i]) ? Math.Max(0, d.In) : Math.Min(on[i], Math.Max(0, d.In));
                    if (double.IsNaN(on[i])) cut[i] = 1; else solid++;
                }
                if (solid > 0) joints.Add(new Joint { Kind = JointKind.Seam, At = a, To = b, Deep = Math.Clamp(thick, 0.02, 0.075), Cut = cut, On = on });
            }
            // where only thin things cross the edge there is nothing for a saw
            double mid = Math.Clamp((left + right) / 2, -half + 0.05, half - 0.05);
            if (l) { x0 = -half; Line(new Vec3(-half, plane, 0.02), new Vec3(-half, plane, high)); }
            if (over) { z1 = WindowHigh; Line(new Vec3(l ? -half : Math.Max(left, -half), plane, high), new Vec3(q ? half : Math.Min(right, half), plane, high)); }
            if (q) { x1 = half; Line(new Vec3(half, plane, high), new Vec3(half, plane, 0.02)); }
            if (!l && !q && !over) Line(new Vec3(mid, plane, 0.02), new Vec3(mid, plane, high));
            lines = joints.Count > 0;
        }
        if (arm.Has(HandTool.Shears))
        {
            var near = new List<(double Far, Joint J)>();
            foreach (Shard b in c.Shards)
            {
                if (!b.Thin) continue;
                Vec3 q = Bite(b, s with { Z = floor + 0.18 }, floor), p = r.TransposeMultiply(q - s), a = r.TransposeMultiply(b.Axis(b.Along));
                double far = MathUtil.Hypot(p.X, p.Y);
                if (far > arm.Reach + 0.02 || p.Y > -0.10 || p.Z is < 0.04 or > 0.66 || Math.Abs(p.X) > MostAside || !double.IsInfinity(plane) && p.Y < plane - BarsBehind) continue;
                double u = Vec3.Dot(q - b.At, b.Axis(b.Along)), h = b.Size(b.Along);
                near.Add((far, new Joint
                {
                    Kind = JointKind.Bar, At = p, Free = true, Radius = b.Across, Shard = b.Id, Bitten = p,
                    Path = new[] { p + a * (Math.Max(-h + 0.02, u - 0.06) - u), p + a * (Math.Min(h - 0.02, u + 0.06) - u) },
                }));
            }
            near.Sort((a, b) => a.Far.CompareTo(b.Far));
            for (int i = 0; i < Math.Min(MostBars, near.Count); i++) joints.Add(near[i].J);
        }
        if (joints.Count == 0) return null;
        if (!lines) { plane = joints[0].At.Y + joints[0].Radius; thick = 0.05; }
        // from here on from the middle of it, on the floor
        var origin = new Vec3(0, plane - thick / 2, 0);
        double time = 0;
        for (int i = 0; i < joints.Count; i++)
        {
            Joint j = joints[i];
            joints[i] = new Joint
            {
                Kind = j.Kind, At = j.At - origin, To = j.To - origin, Deep = j.Deep, Cut = j.Cut, On = j.On, Free = j.Free, Radius = j.Radius, Shard = j.Shard, Bitten = j.At - origin,
                Path = Array.ConvertAll(j.Path, p => p - origin),
            };
            if (lines == j.Line) time += j.Line ? 1.5 + 8 * j.Length * (1 - j.Share) : 3.5;
        }
        var low = new Vec3(x0, 0, -0.2);
        return new WorkPiece
        {
            Kind = "furniture", Name = c.Of.Name, At = s + r * origin, Turn = r, Joints = joints, Carving = c, Lined = lines, Behind = beyond, Thick = thick, Ease = FurnitureEase, AutoTime = 2 + time,
            Window = lines ? (new Vec3((x0 + x1) / 2, 0, (low.Z + z1) / 2), new Vec3((x1 - x0) / 2, thick / 2 + 0.02, (z1 - low.Z) / 2)) : null,
            Reach = 0.75 + thick / 2, Centre = new Vec3(0, 0, 0.30), Stuff = with.Count > 0 ? with[0].Material : Materials.Wood,
        };
    }

    // ---------------------------------------------------------------- what comes of it

    private void StepFurniture(double dt)
    {
        for (int i = _works.Count - 1; i >= 0; i--)
        {
            WorkPiece w = _works[i];
            if (w.Carving is not { } c) continue;
            if (w.Finished) { if (Time > w.LaidAt + 1) Withdraw(w); continue; }
            foreach (Joint j in w.Joints)
            {
                if (j.Shard < 0 || !j.Done || j.Seen) continue;
                j.Seen = true;
                if (c.Find(j.Shard) is not { } s) continue;
                Uproot(c);
                c.Snip(j.Shard, Vec3.Dot(w.World(j.Bitten) - s.At, s.Axis(s.Along)));
                After(c, w);
            }
            if (w.Lined && !c.Moving && w.Window is { } hole && Through(w.Joints))
            {
                Uproot(c);
                c.Window(w.World(hole.Middle), Math.Atan2(w.Turn.M10, w.Turn.M00), hole.Half);
                w.Through = true;
                After(c, w);
            }
            if (w.Complete()) w.LaidAt = Time;
        }
        if (_carvings is null) return;
        foreach (Carving? c in _carvings)
        {
            if (c is not { Moves: true }) continue;
            c.Step(Time, dt, (lo, hi) => _units.Exists(r => r.Position.X > lo.X - Girth(r) && r.Position.X < hi.X + Girth(r) && r.Position.Y > lo.Y - Girth(r) && r.Position.Y < hi.Y + Girth(r)));
            if (!c.Moves) Opened(c);
        }

        static bool Through(IReadOnlyList<Joint> l)
        {
            foreach (Joint j in l) if (j.Line && !j.Done) return false;
            return true;
        }
    }

    private void Uproot(Carving c)
    {
        if (c.Done.Count > 0) return;
        for (int i = c.Of.First; i < c.Of.First + c.Of.Count; i++) if (!_uprooted.Contains(i)) _uprooted.Add(i);
    }

    /// <summary>A cut has come of it: what is laid out goes by what is still there.</summary>
    private void After(Carving c, WorkPiece by)
    {
        foreach (WorkPiece w in _works)
        {
            if (!ReferenceEquals(w.Carving, c) || w.Finished) continue;
            // (what goes over is not where the lines are any more)
            foreach (Joint j in w.Joints)
                if (!j.Done && (c.Moving || j.Shard >= 0 && c.Find(j.Shard) is null || j.Line && !ReferenceEquals(w, by))) (j.Done, j.Seen, j.Progress) = (true, true, 1);
        }
        foreach (Remains b in _remains)
        {
            if (b.Gone || (b.Middle - c.Of.At).Length > 2.5) continue;
            b.Wake();
            b.Around.Clear();
            b.TouchedAt = Time;
        }
        Opened(c);
    }

    /// <summary>Where nothing of it stands any more one can walk.</summary>
    private void Opened(Carving c)
    {
        if (_site is not { } level) return;
        double g = level.OpenCell;
        foreach (int k in c.Of.Cells)
        {
            bool solid = false;
            foreach (double u in new[] { 0.25, 0.5, 0.75 })
                foreach (double v in new[] { 0.25, 0.5, 0.75 })
                    foreach (double z in new[] { 0.12, 0.35, 0.6 }) solid |= Terrain.SolidAt(new Vec3(level.Terrain.Origin + (k % level.OpenN + u) * g, level.Terrain.Origin + (k / level.OpenN + v) * g, z));
            level.Open[k] = !solid;
        }
        level.Changed();
    }

    /// <summary>What was laid out and not touched goes again.</summary>
    private void ForgetFurniture()
    {
        for (int i = _works.Count - 1; i >= 0; i--)
        {
            WorkPiece p = _works[i];
            if (p.Carving is null || p.Finished || p.Touched || Time < p.LaidAt + 2) continue;
            int at = i;
            if (!_walkers.Exists(r => r.Hand is not null && (r.Position - p.At).Length < 2 || r.ArmJob is { Task: ArmTask.Demolish } j && j.Index == at)) Withdraw(p);
        }
    }

    /// <summary>A place a piece of furniture closed: behind a wall that is a room all the same.</summary>
    private bool Behindhand(int cell)
    {
        if (_ground is null) return false;
        foreach (Furnishing f in _ground.Furnishings) if (Array.IndexOf(f.Cells, cell) >= 0) return true;
        return false;
    }

    /// <summary>It is put together again (the test lab).</summary>
    internal void Rebuild(int index)
    {
        if (_carvings is null || index >= _carvings.Length || _carvings[index] is not { Done.Count: > 0 } c) return;
        foreach (WorkPiece w in _works.ToArray()) if (ReferenceEquals(w.Carving, c)) Withdraw(w);
        c.Restore();
        _carvings[index] = null;
        Opened(c);
        Report(new WorldEvent(Time, "tick", c.Of.At, 0.3));
    }

    internal bool Cut(int index) => _carvings is { } l && index < l.Length && l[index] is { Done.Count: > 0 };

    // ---------------------------------------------------------------- how it is kept

    private void KeepFurniture(List<WorkState> l)
    {
        if (_carvings is null) return;
        foreach (Carving? c in _carvings) if (c is { Done.Count: > 0 }) l.Add(new WorkState($"furniture-{c.Index}", c.Done.ToArray()));
    }

    private bool RecallFurniture(WorkState s)
    {
        if (!s.Key.StartsWith("furniture-", StringComparison.Ordinal)) return false;
        if (_ground is null || !int.TryParse(s.Key.AsSpan(10), out int i) || i < 0 || i >= _ground.Furnishings.Count || CarvingOf(i) is not { } c) return true;
        _bringingBack = true;
        Uproot(c);
        c.Again(s.Did);
        _bringingBack = false;
        Opened(c);
        return true;
    }
}
