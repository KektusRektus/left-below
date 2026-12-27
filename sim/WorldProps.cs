using System;
using System.Collections.Generic;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Work;
using Placed = LeftBelow.Sim.Work.Placed;

namespace LeftBelow.Sim;

/// <summary>Something before a unit that its saw or its shears can cut up.</summary>
/// <param name="Index">Which piece of furniture of the level it is (-1: it is a part of the building).</param>
/// <param name="Name">What the operator reads.</param>
/// <param name="Face">What the arm goes to first.</param>
/// <param name="Way">An arm by itself can cut a way through it from here.</param>
/// <param name="TooClose">Whoever leads the arm by hand has no room to turn the saw to it.</param>
public sealed record PropSpot(int Index, string Name, Vec3 Face, bool Way, bool TooClose);

/// <summary>
/// Everything that stands and hangs about can be cut up. Led by hand a saw parts it along the plane of its blade, wherever the operator
/// holds that and as far as they take it; an arm by itself cuts a way through. What comes of it falls, tips and lies (<see cref="Tumble"/>).
/// </summary>
public sealed partial class World
{
    /// <summary>In an <see cref="ArmOption"/>: a prop that nobody has started on.</summary>
    internal const int AnyProp = -3;
    /// <summary>A way is so wide to either side of the unit, narrower where something is in the way, and so high; what is hardly higher is cut right up [m].</summary>
    private static readonly double[] WayHalf = { 0.35, 0.31, 0.27 };
    private const double WayHigh = 0.62, NoTop = 0.85, LeastLeft = 0.06, PropNear = 0.75, PropThick = 1.25, MostAside = 0.6, HandRoom = 0.17, NextTo = 0.15;
    /// <summary>A line is looked at in pieces of this length, no further before the blade than this; it is laid out anew when the hand has moved so far [m].</summary>
    private const double Cell = 0.025, BladeNear = 0.36, Follows = 0.004, Squares = 0.62, Flat = 0.17, Light = 9, Shatters = 1.5, LineOver = 0.03;

    private Tumble? _tumble;
    private Carving?[] _furniture = Array.Empty<Carving?>();
    /// <summary>Pipes, ducts, props: by their first shape.</summary>
    private readonly SortedDictionary<int, Carving> _fittings = new();
    private readonly Dictionary<int, Carving> _fittingOf = new();
    private readonly List<int> _uprooted = new();
    private bool _bringingBack;
    private double _bladeClock;

    /// <summary>Shapes of the level that are not where they were built any more, or will not be for long. Only ever grows.</summary>
    public IReadOnlyList<int> Uprooted => _uprooted;

    /// <summary>What was cut loose, as where the middle of each thing is, how heavy it is and whether it lies still (for tests and drawings).</summary>
    public IEnumerable<(string Name, Vec3 At, double Mass, bool Still, bool Fixed, int Shapes)> Pieces()
    {
        if (_tumble is null) yield break;
        foreach (Body b in _tumble.All) yield return (b.Of.Name, b.Centre, b.Mass, b.Still, b.Fixed, b.Shards.Count);
    }

    // ---------------------------------------------------------------- what there is

    /// <summary>What was in the room, as what it is called there; steel that was built to last does not go to pieces when it falls.</summary>
    private static bool Fragile(string name) => name is not ("accumulators" or "barrels" or "cable drum" or "console" or "filter" or "generator" or "water pump" or "stove" or "switchgear" or "tank" or "lathe" or "periscope"
        or "gas bottles" or "ammunition" or "tyres" or "rack" or "trolley" or "wheelchair" or "basins");

    /// <summary>What is built in can be cut too: what of it, and what one calls it.</summary>
    private static string? FittingName(string kind) => kind switch { "pipe" or "valve" => "pipes", "duct" => "air duct", "lamp" => "lamp", "prop" => "pit prop", "slab" => "concrete slab", _ => null };

    /// <summary>What goes off when a blade gets into it.</summary>
    private static bool Bursts(string name) => name is "gas bottles" or "ammunition";

    private Carving FurnitureOf(int i)
    {
        Terrain t = _ground!;
        if (_furniture.Length < t.Furnishings.Count) Array.Resize(ref _furniture, t.Furnishings.Count);
        if (_furniture[i] is { } c) return c;
        Furnishing f = t.Furnishings[i];
        var its = new List<int>();
        for (int k = f.First; k < f.First + f.Count; k++) its.Add(k);
        return _furniture[i] = new Carving(t, _tumble ??= new Tumble(t), $"prop-f{i}", f.Name, Fragile(f.Name), f, its);
    }

    /// <summary>All of what a shape is a part of: whatever of the same sort it touches.</summary>
    private Carving? FittingOf(int prim)
    {
        Terrain t = _ground!;
        if (_fittingOf.TryGetValue(prim, out Carving? known) && known.Fresh) return known;
        if (FittingName(t.Prims[prim].Kind) is not { } name || t.Prims[prim] is { Body: not null } || t.Prims[prim].Center.Z < -1) return null;
        var its = new SortedSet<int> { prim };
        var next = new Queue<int>();
        next.Enqueue(prim);
        var near = new List<int>();
        while (next.Count > 0 && its.Count < 60)
        {
            Prim p = t.Prims[next.Dequeue()];
            if (Shard.Solid(p) is not { } solid) continue;
            Aabb b = p.Bounds;
            near.Clear();
            t.Near(new Aabb(b.X0 - 0.012, b.Y0 - 0.012, b.Z0 - 0.012, b.X1 + 0.012, b.Y1 + 0.012, b.Z1 + 0.012), near);
            foreach (int i in near)
                if (!its.Contains(i) && FittingName(t.Prims[i].Kind) == name && t.Prims[i].Body is null && Shard.Solid(t.Prims[i]) is { } o && Placed.Touch(solid, o, 0.012)) { its.Add(i); next.Enqueue(i); }
        }
        var c = new Carving(t, _tumble ??= new Tumble(t), $"prop-p{its.Min}", name, name == "lamp", null, its);
        _fittings[its.Min] = c;
        foreach (int i in its) _fittingOf[i] = c;
        return c;
    }

    /// <summary>Whatever can be cut and is no further from a point than this.</summary>
    private List<Carving> Props(Vec3 at, double within)
    {
        var l = new List<Carving>();
        if (_ground is not { } t) return l;
        for (int i = 0; i < t.Furnishings.Count; i++)
        {
            Furnishing f = t.Furnishings[i];
            if (MathUtil.Hypot(f.At.X - at.X, f.At.Y - at.Y) < 2.3 + within) l.Add(FurnitureOf(i));
        }
        var near = new List<int>();
        t.Near(new Aabb(at.X - within, at.Y - within, at.Z - within, at.X + within, at.Y + within, at.Z + within), near);
        foreach (int i in near)
        {
            // (what fell off a cupboard and rolled away is still a piece of it)
            Carving? c = t.Prims[i].Body?.Of ?? (FittingName(t.Prims[i].Kind) is null ? null : FittingOf(i));
            if (c is not null && !l.Contains(c)) l.Add(c);
        }
        return l;
    }

    /// <summary>Every shard near a point, and where it is.</summary>
    /// <param name="moving">Also of what does not lie still.</param>
    private List<(Body Body, Shard Shard, Placed Solid)> Shards(Vec3 at, double within, bool moving = false)
    {
        var l = new List<(Body, Shard, Placed)>();
        var box = new Aabb(at.X - within, at.Y - within, at.Z - within, at.X + within, at.Y + within, at.Z + within);
        foreach (Carving c in Props(at, within))
            foreach (Body b in c.Bodies)
                if ((b.Still || moving) && Placed.Near(b.Bounds, box, 0))
                    for (int i = 0; i < b.Shards.Count; i++) if (Placed.Near(b.Solids[i].Bounds, box, 0)) l.Add((b, b.Shards[i], b.Solids[i]));
        return l;
    }

    private static (double In, double Out)? Pierced(Placed s, Vec3 o, Vec3 d, double grow = 0)
    {
        double a = double.NegativeInfinity, b = double.PositiveInfinity;
        foreach (var (n, far) in s.Faces)
        {
            double q = Vec3.Dot(n, d), gap = far + grow - Vec3.Dot(n, o);
            if (Math.Abs(q) < 1e-9) { if (gap < 0) return null; continue; }
            if (q < 0) a = Math.Max(a, gap / q); else b = Math.Min(b, gap / q);
            if (a > b) return null;
        }
        return (a, b);
    }

    private static Vec3 Ahead(WalkerRobot w) => ((Mat3.FromQuat(w.Attitude) * Vec3.UnitX) with { Z = 0 }).Normalized();

    /// <summary>A frame that looks at whoever comes that way: y towards them, z up.</summary>
    private static Mat3 Facing(Vec3 way) => Mat3.FromYawPitchRoll(Math.Atan2(way.X, -way.Y), 0, 0);

    /// <summary>The way to look at a shard: square to the side of it that is before one, if that is about there.</summary>
    private static Vec3 Square(Body b, Shard s, Vec3 way, double within)
    {
        Vec3 best = way;
        double most = Math.Cos(within);
        if (s.Form != ShardForm.Round || Math.Abs((b.Turn * s.Axis(2)).Z) < 0.9)
            for (int k = 0; k < 3; k++)
            {
                Vec3 a = b.Turn * s.Axis(k);
                if (Math.Abs(a.Z) > 0.35) continue;
                a = (a with { Z = 0 }).Normalized();
                if (Vec3.Dot(a, way) < 0) a *= -1;
                if (Vec3.Dot(a, way) is var d && d > most) (most, best) = (d, a);
            }
        return best;
    }

    /// <summary>What a unit has before it: a line of sight at the height of what is in its way, or a leg within reach.</summary>
    private (Body Body, Shard Shard)? PropAhead(WalkerRobot w)
    {
        if (w.Params.Loadout.Arm is not { } arm || !arm.Has(HandTool.Saw) && !arm.Has(HandTool.Shears) || _ground is not { } t) return null;
        Vec3 way = Ahead(w), s = Shoulder(w), side = new(-way.Y, way.X, 0);
        double floor = Terrain.Height(s.X, s.Y), best = PropNear, thin = arm.Has(HandTool.Shears) ? 0.72 : 0;
        (Body, Shard)? hit = null, leg = null;
        Vec3 to = default;
        foreach (var (b, one, solid) in Shards(s with { Z = floor + 0.35 }, 1))
        {
            if (arm.Has(HandTool.Saw) || one.Thin)
                for (double z = 0.10; z < 0.62; z += 0.07)
                    foreach (double u in new[] { 0.0, -0.12, 0.12, -0.20, 0.20 })
                        if (Pierced(solid, s with { Z = floor + z } + side * u, way) is { Out: > 0 } p && Math.Max(0, p.In) + 0.05 * Math.Abs(u) is var far && far < best) (best, hit) = (far, (b, one));
            if (!one.Thin || solid.Bounds.Z0 > floor + 0.7) continue;
            Vec3 q = NearestOf(b, one, s with { Z = floor + 0.18 }, floor), d = q - s;
            double near = MathUtil.Hypot(d.X, d.Y), ahead = d.X * way.X + d.Y * way.Y;
            if (near < thin && ahead > 0.25 * near && Math.Abs(d.X * side.X + d.Y * side.Y) < MostAside) (thin, leg, to) = (near, (b, one), (d with { Z = 0 }).Normalized());
        }
        if ((hit ?? leg) is not { } found) return null;
        // (not through a wall)
        double off = hit is null ? thin : best;
        Vec3 dir = hit is null ? to : way, at = s with { Z = floor + 0.3 };
        return off > 0.05 && t.Inside(at + dir * (0.5 * off), p => p.Kind == "wall") || t.Inside(at + dir * (off - 0.02), p => p.Kind == "wall") ? null : found;
    }

    /// <summary>Where shears get at a thin part best: the point of it nearest to them, not right at its ends and not too high.</summary>
    private static Vec3 NearestOf(Body b, Shard s, Vec3 from, double floor)
    {
        Vec3 a = b.Turn * s.Axis(s.Along), at = b.World(s.At);
        double h = s.Size(s.Along) - 0.03, lo = -h, hi = h;
        if (Math.Abs(a.Z) > 0.3)
        {
            double z0 = (floor + 0.10 - at.Z) / a.Z, z1 = (floor + 0.62 - at.Z) / a.Z;
            (lo, hi) = (Math.Max(lo, Math.Min(z0, z1)), Math.Min(hi, Math.Max(z0, z1)));
            if (lo > hi) return at + a * (Math.Abs(lo) < h ? lo : 0);
        }
        return at + a * Math.Clamp(Vec3.Dot(from - at, a), lo, hi);
    }

    /// <summary>What a unit has before it to cut up (null: nothing).</summary>
    public PropSpot? PropBefore(WalkerRobot w)
    {
        if (PropAhead(w) is not { } f) return null;
        WorkPiece? p = Bursts(f.Body.Of.Name) ? null : LayWay(w, f.Body, f.Shard);
        Vec3 s = Shoulder(w), way = Ahead(w), face = f.Body.World(f.Shard.At);
        // (straight ahead, or else beside that: a door may stand open there)
        double near = double.PositiveInfinity;
        Vec3 side = new(-way.Y, way.X, 0), low = s with { Z = Terrain.Height(s.X, s.Y) };
        foreach (double u in new[] { 0.0, -0.12, 0.12, -0.20, 0.20 })
        {
            if (u != 0 && Math.Abs(u) > 0.15 && !double.IsInfinity(near)) break;
            for (int i = 0; i < f.Body.Shards.Count; i++)
                for (double z = 0.10; z < 0.62; z += 0.08)
                    if (Pierced(f.Body.Solids[i], low + side * u + new Vec3(0, 0, z), way) is { Out: > 0 } hit && Math.Max(0, hit.In) is var far && far < near - 0.03) (near, face) = (far, low + way * far + new Vec3(0, 0, 0.3));
        }
        return new PropSpot(Array.IndexOf(_furniture, f.Body.Of), f.Body.Of.Name, face, p is not null, near < HandRoom);
    }

    /// <summary>What a blade had better not get into, before a unit.</summary>
    public bool DangerBefore(WalkerRobot w) => PropAhead(w) is { } f && Bursts(f.Body.Of.Name);

    // ---------------------------------------------------------------- a way through, by an arm by itself

    /// <summary>It starts: the lines are on it.</summary>
    internal WorkPiece? StartOnProp(WalkerRobot w)
    {
        if (PropAhead(w) is not { } f || Bursts(f.Body.Of.Name) || LayWay(w, f.Body, f.Shard) is not { } p) return null;
        p.LaidAt = Time;
        return AddWork(p);
    }

    /// <summary>The lines round a way through what is before a unit (null: it is too thick, or there is nothing in the way).</summary>
    private WorkPiece? LayWay(WalkerRobot w, Body first, Shard at)
    {
        ArmParams arm = w.Params.Loadout.Arm!;
        if (!arm.Has(HandTool.Saw)) return null;
        Vec3 s = Shoulder(w), way = Ahead(w);
        s = s with { Z = Terrain.Height(s.X, s.Y) };
        Mat3 r = Facing(Square(first, at, way, Math.PI / 4));
        Vec3 Out = r * Vec3.UnitY, X = r * Vec3.UnitX;
        var bodies = new List<Body>();
        foreach (var (b, _, _) in Shards(s with { Z = s.Z + 0.35 } + way * 0.4, 1.3)) if (!bodies.Contains(b) && !Bursts(b.Of.Name)) bodies.Add(b);
        (Vec3 Lo, Vec3 Hi) Extent(Placed b)
        {
            Vec3 lo = new(1e9, 1e9, 1e9), hi = lo * -1;
            foreach (Vec3 c in b.Points)
            {
                Vec3 p = r.TransposeMultiply(c - s);
                (lo, hi) = (new Vec3(Math.Min(lo.X, p.X), Math.Min(lo.Y, p.Y), Math.Min(lo.Z, p.Z)), new Vec3(Math.Max(hi.X, p.X), Math.Max(hi.Y, p.Y), Math.Max(hi.Z, p.Z)));
            }
            return (lo, hi);
        }
        // everything from here on is seen from the shoulder: y is how far something is this side of it
        double Deep(Body b, bool far)
        {
            double y = double.NaN;
            foreach (Placed k in b.Solids)
            {
                var (lo, hi) = Extent(k);
                if (lo.Z > WayHigh || lo.Y > -0.05 || lo.X > WayHalf[^1] || hi.X < -WayHalf[^1]) continue;
                y = double.IsNaN(y) ? (far ? lo.Y : hi.Y) : far ? Math.Min(y, lo.Y) : Math.Max(y, hi.Y);
            }
            return y;
        }
        // (what stands right behind it is in the way too: an open door is not all of a locker)
        var with = new List<Body> { first };
        bodies.Remove(first);
        for (bool more = true; more;)
        {
            more = false;
            double front = double.NegativeInfinity, behind = double.PositiveInfinity;
            foreach (Body b in with) if (Deep(b, false) is var y && !double.IsNaN(y)) (front, behind) = (Math.Max(front, y), Math.Min(behind, Deep(b, true)));
            foreach (Body b in bodies)
            {
                if (Deep(b, false) is not (< 0 and var y) || Deep(b, true) is var end && (y < behind - NextTo || Math.Max(front, y) - Math.Min(behind, end) > PropThick || y > front + NextTo)) continue;
                with.Add(b);
                bodies.Remove(b);
                more = true;
                break;
            }
        }
        double plane = double.NegativeInfinity, back = double.PositiveInfinity, left = 1e9, right = -1e9, top = 0;
        foreach (Body b in with)
            foreach (Placed k in b.Solids)
            {
                var (lo, hi) = Extent(k);
                top = Math.Max(top, hi.Z);
                if (lo.Z > WayHigh || lo.Y > -0.05) continue;
                (left, right) = (Math.Min(left, lo.X), Math.Max(right, hi.X));
                if (lo.X > WayHalf[0] || hi.X < -WayHalf[0]) continue;
                (plane, back) = (Math.Max(plane, Math.Min(hi.Y, -0.05)), Math.Min(back, lo.Y));
            }
        double thick = plane - back;
        // (deeper than the saw is long: from further in it goes on)
        bool beyond = bodies.Exists(b => Deep(b, false) is < 0 and var y && y > back - 1);
        if (left >= right || thick is not (> 0 and < PropThick) || plane <= -PropNear) return null;
        double half = WayHalf[^1];
        foreach (double h in WayHalf)
        {
            bool free = true;
            foreach (int side in new[] { -1, 1 })
                foreach (double z in new[] { 0.10, 0.35, 0.60 })
                    foreach (double y in new[] { 0.05, 0.14, 0.23 }) free &= !Terrain.SolidAt((s + X * (side * (h + 0.05)) + Out * (plane + y)) with { Z = s.Z + z });
            if (!free) continue;
            half = h;
            break;
        }
        bool over = top > NoTop, l = left < -half - LeastLeft, q = right > half + LeastLeft;
        double high = over ? WayHigh : top + 0.01; // (what is not higher than that is cut from top to bottom)
        var joints = new List<Joint>();
        var origin = new Vec3(0, plane - thick / 2, 0);
        void Line(Vec3 a, Vec3 b)
        {
            int n = Math.Max(4, (int)Math.Round((b - a).Length / Cell));
            var cut = new double[n];
            var on = new double[n];
            int solid = 0;
            for (int i = 0; i < n; i++)
            {
                Vec3 p = a + (b - a) * ((i + 0.5) / n);
                on[i] = double.NaN;
                foreach (Body m in with)
                    foreach (Placed k in m.Solids)
                        if (Pierced(k, s + r * p, Out * -1, 0.004) is { } d && d.Out > -0.03 && d.In < thick + 0.02) on[i] = double.IsNaN(on[i]) ? Math.Max(0, d.In) : Math.Min(on[i], Math.Max(0, d.In));
                if (double.IsNaN(on[i])) cut[i] = 1; else solid++;
            }
            if (solid > 0) joints.Add(new Joint { Kind = JointKind.Seam, At = a - origin, To = b - origin, Deep = Math.Clamp(thick, 0.02, 0.075), Cut = cut, On = on });
        }
        double mid = Math.Clamp((left + right) / 2, -half + 0.05, half - 0.05);
        if (l) Line(new Vec3(-half, plane, 0.01), new Vec3(-half, plane, high));
        if (over) Line(new Vec3(l ? -half : Math.Max(left, -half), plane, high), new Vec3(q ? half : Math.Min(right, half), plane, high));
        if (q) Line(new Vec3(half, plane, high), new Vec3(half, plane, 0.01));
        if (!l && !q && !over) Line(new Vec3(mid, plane, 0.01), new Vec3(mid, plane, high));
        if (joints.Count == 0) return null;
        double time = 0;
        foreach (Joint j in joints) time += 1.5 + 8 * j.Length * (1 - j.Share);
        return new WorkPiece
        {
            Kind = "furniture", Name = first.Of.Name, At = s + r * origin, Turn = r, Joints = joints, Carving = first.Of, Lined = true, Behind = beyond, Thick = thick, Ease = 5, AutoTime = 2 + time,
            Way = (new Vec3(l ? -half : -9, -thick / 2 - 0.02, -0.2), new Vec3(q ? half : 9, thick / 2 + 0.02, over ? WayHigh : 9)),
            Reach = 0.75 + thick / 2, Centre = new Vec3(0, 0, 0.30), Stuff = at.Material,
        };
    }

    /// <summary>The lines are cut: everything between them comes out, and what holds together there is cut up smaller.</summary>
    private void OpenWay(WorkPiece w)
    {
        Vec3 way = w.Turn * -Vec3.UnitY;
        var bodies = new List<Body>();
        void Look()
        {
            bodies.Clear();
            foreach (var (b, _, _) in Shards(w.World(new Vec3(0, 0, 0.35)), 1.2 + w.Thick / 2, true)) if (!bodies.Contains(b) && !Bursts(b.Of.Name)) bodies.Add(b);
        }
        foreach (Joint j in w.Joints)
        {
            Vec3 a = w.World(j.At), d = (w.World(j.To) - a).Normalized();
            Look();
            foreach (Body b in bodies.ToArray()) Slit(b, new Slice(a, d, way, -LineOver, j.Length + LineOver, w.Thick + 0.02));
        }
        // (at least a good part of the thing stands in the way)
        for (int round = 0; round < 3; round++)
        {
            Look();
            bool any = false;
            foreach (Body b in bodies.ToArray())
            {
                if (b.Fixed || b.Shards.Count == 1 && b.Shards[0] is var one && (one.Opened() is null || one.Soft)) continue;
                double inside = 0;
                foreach (Shard s in b.Shards) if (w.Local(b.World(s.At)) is var p && p.X > w.Way.Lo.X && p.X < w.Way.Hi.X && p.Y > w.Way.Lo.Y && p.Y < w.Way.Hi.Y && p.Z < w.Way.Hi.Z) inside += s.Mass;
                if (inside < 0.6 * b.Mass) continue;
                Shatter(b);
                any = true;
            }
            if (!any) break;
        }
        // what is one thick piece and too heavy to shove is halved until it is not
        for (int round = 0; round < 4; round++)
        {
            Look();
            bool any = false;
            foreach (Body b in bodies.ToArray())
            {
                Vec3 c = w.Local(b.Centre);
                if (b.Fixed || b.Shards.Count > 1 || b.Mass <= Light || Math.Abs(c.X) > 0.45 || c.Y < w.Way.Lo.Y || c.Y > w.Way.Hi.Y || c.Z > w.Way.Hi.Z || b.Bounds.Z1 - b.Bounds.Z0 < 0.08) continue;
                Vec3 lo = new(1e9, 1e9, 1e9), hi = lo * -1;
                foreach (Vec3 p in b.Solids[0].Points) { Vec3 q = w.Local(p); (lo, hi) = (new Vec3(Math.Min(lo.X, q.X), Math.Min(lo.Y, q.Y), 0), new Vec3(Math.Max(hi.X, q.X), Math.Max(hi.Y, q.Y), 0)); }
                // (across its longer side, from above)
                Vec3 along = hi.X - lo.X > hi.Y - lo.Y ? Vec3.UnitY : Vec3.UnitX;
                any |= Slit(b, new Slice(b.Centre + Vec3.UnitZ * 0.6, w.Turn * along, -Vec3.UnitZ, -1, 1, 1.2));
            }
            if (!any) break;
        }
        // what is left standing by itself is pushed over
        Look();
        foreach (Body b in bodies)
        {
            Vec3 c = w.Local(b.Centre);
            if (b.Fixed || c.X < Math.Max(w.Way.Lo.X, -0.5) || c.X > Math.Min(w.Way.Hi.X, 0.5) || c.Y < w.Way.Lo.Y || c.Y > w.Way.Hi.Y || c.Z > w.Way.Hi.Z || b.Mass > 15 || b.Bounds.Z1 - b.Bounds.Z0 < Flat) continue;
            Tumble.Wake(b);
            (b.Speed, b.Spin) = (b.Speed + way * 0.4, b.Spin + Vec3.Cross(Vec3.UnitZ, way) * 2.5);
        }
        w.Through = true;
    }

    // ---------------------------------------------------------------- the blade in the operator's hands

    /// <summary>What the tool in a hand would get at now goes with it: the plane of the blade as a line on what is before it, or the thin parts
    /// round the shears. While a blade is in it the line stays where it is.</summary>
    private void StepBlades()
    {
        bool look = Time - _bladeClock >= 0.05 - 1e-9;
        if (look) _bladeClock = Time;
        foreach (WalkerRobot w in _walkers)
        {
            if (w.Hand is not { } h)
            {
                if (_ofHands.Remove(w, out WorkPiece? left)) Withdraw(left);
                continue;
            }
            _ofHands.TryGetValue(w, out WorkPiece? now);
            h.Spent &= h.Triggered;
            if (h.Clears is not null && !h.Triggered && look && Vec3.Dot(h.Tip - h.ClearsAt, h.ClearsWay) < 0) h.Clears = null;
            if (now is { Blade: true })
            {
                Joint line = now.Joints[0];
                bool begun = line.Share > now.Begun + 1e-6;
                if (begun && (line.Done || !h.Triggered && h.Cutting <= 0)) { Finish(w, h, now); now = null; }
                else if (begun) continue;
            }
            else if (now is not null && look)
            {
                bool bit = false;
                foreach (Joint j in now.Joints)
                {
                    if (!j.Done || j.Seen) continue;
                    j.Seen = bit = true;
                    Bite(w, now, j);
                }
                if (!bit && h.Grip > 0.15 && h.Tool == HandTool.Shears) continue;
            }
            if (!look && now is not null) continue;
            bool saws = h.Tool == HandTool.Saw && h.Out >= 1 && h.Changed >= 1 && !h.Leaving, shears = h.Tool is HandTool.Shears && h.Out >= 1 && !h.Leaving;
            if (now is not null && saws == now.Blade && (saws || shears) && (h.Tip - now.LaidTip).Length < Follows && Math.Abs(h.Wants - now.LaidTurn) < 1e-6 && (w.Position - now.LaidFrom).Length < Follows && Time < now.LaidAt + 0.5) continue;
            // (it does not start on the next one before the trigger was let go)
            WorkPiece? next = saws && !h.Spent && !h.Tripped ? LayBlade(w, h) : shears ? LayShears(w, h) : null;
            if (now is not null) Withdraw(now);
            _ofHands.Remove(w);
            if (next is null) continue;
            (next.LaidAt, next.LaidTip, next.LaidTurn, next.LaidFrom, next.Begun) = (Time, h.Tip, h.Wants, w.Position, next.Joints[0].Share);
            _ofHands[w] = AddWork(next);
        }
    }

    private readonly Dictionary<WalkerRobot, WorkPiece> _ofHands = new(ReferenceEqualityComparer.Instance);

    /// <summary>The plane of a blade on what is before it: a line as far as the arm takes it, and what of it there is something to cut on.</summary>
    private WorkPiece? LayBlade(WalkerRobot w, GuidedHand h)
    {
        Mat3 body = Mat3.FromQuat(w.Attitude);
        Vec3 way = ((body * new Vec3(Math.Cos(h.Yaw), Math.Sin(h.Yaw), 0)) with { Z = 0 }).Normalized(), tip = h.Tip;
        List<(Body Body, Shard Shard, Placed Solid)> near = Shards(tip + way * 0.4, 1.5);
        if (near.Count == 0) return null;
        // what is before the blade: straight ahead, or else a little along it
        double turn = h.Wants;
        Vec3 up = new Vec3(0, 0, Math.Cos(turn)) + new Vec3(-way.Y, way.X, 0) * Math.Sin(turn);
        (Body Body, Shard Shard)? hit = null;
        for (int k = 0; k < 25; k++)
        {
            double u = 0.015 * ((k + 1) / 2) * (k % 2 == 0 ? 1 : -1);
            double best = 0.05 + BladeNear;
            int both = 0;
            Vec3 from = tip + up * u - way * 0.05;
            foreach (var (b, s, solid) in near)
            {
                if (Pierced(solid, from, way, 0.002) is not { Out: > 0 } p) continue;
                both |= Sides(s, solid, from, way, up);
                if (p.In < best) (best, hit) = (p.In, (b, s));
            }
            // (what it only grazes it does not cut)
            if (hit is not null && both == 3) break;
            hit = null;
        }
        if (hit is not { } on || Terrain.RayAll(tip - way * 0.05, way, BladeNear, null) is { } first && _ground!.Inside(tip + way * (first.T - 0.05 + 0.01), p => p.Kind == "wall")) return null;
        Vec3 into = Square(on.Body, on.Shard, way, Squares);
        Mat3 r = Facing(into);
        Vec3 X = r * Vec3.UnitX, along = new Vec3(0, 0, Math.Cos(turn)) + X * Math.Sin(turn), mount = ArmModel.Mount(w.Params);
        // how far the arm gets the blade along it, and what there is on the way
        Vec3 to = body.TransposeMultiply(into);
        double square = Math.Atan2(to.Y, to.X), front = double.PositiveInfinity, thick = 0;
        for (double u = -0.2; u <= 0.201; u += Cell)
            foreach (var (b, _, solid) in near) if (ReferenceEquals(b, on.Body) && Pierced(solid, tip + along * u, into, 0.002) is { } p && p.Out > -0.02) front = Math.Min(front, Math.Max(-0.03, p.In));
        if (double.IsInfinity(front)) return null;
        bool Reaches(double u, double deep)
        {
            Vec3 p = tip + along * u + into * deep;
            if (p.Z < Terrain.Height(p.X, p.Y) + 0.012) return false;
            Vec3 aim = body.TransposeMultiply(p - w.Position) - mount;
            for (int k = 0; k <= 2; k++)
            {
                Vec3 rest = aim - to * (0.5 * k * h.Params.Slide);
                if ((h.Within(rest) - rest).Length > 0.012) continue;
                // (the wrist turns the blade back to it, and does not have to do that all the way)
                double yaw = Math.Atan2(rest.Y, rest.X), off = Math.IEEERemainder(square - yaw, Math.Tau);
                off = Math.Sign(off) * Math.Max(0, Math.Abs(off) - GuidedHand.TooAskew + 0.12);
                Vec3 wrist = rest - new Vec3(Math.Cos(yaw + off), Math.Sin(yaw + off), 0) * h.Params.Fingers;
                if (Math.Abs(off) <= h.Params.Swivel && MathUtil.Hypot(MathUtil.Hypot(wrist.X, wrist.Y), wrist.Z - h.Params.Rise) < h.Params.Wrist) return true;
            }
            return false;
        }
        var cells = new SortedDictionary<int, List<(double In, double Out, Body Of, Shard Shard)>>();
        foreach (int side in new[] { 1, -1 })
            for (int i = side > 0 ? 0 : -1; Math.Abs(i) <= 60; i += side)
            {
                var l = new List<(double In, double Out, Body Of, Shard Shard)>();
                double least = double.PositiveInfinity;
                int both = 0;
                foreach (var (b, s, solid) in near)
                {
                    if (Pierced(solid, tip + along * (i * Cell), into, 0.002) is not { } p || p.Out <= -0.02 || p.In > front + PropThick) continue;
                    both |= Sides(s, solid, tip + along * (i * Cell), into, along);
                    l.Add((p.In, p.Out, b, s));
                    least = Math.Min(least, Math.Max(-0.03, p.In));
                }
                if (!Reaches(i * Cell, Math.Min(least, front + 0.10)) && i != 0) break;
                if (both != 3) l.Clear();
                cells[i] = l;
                foreach (var (In, Out, b, _) in l) if (ReferenceEquals(b, on.Body)) (front, thick) = (Math.Min(front, Math.Max(-0.03, In)), Math.Max(thick, Out));
            }
        int lo = 0, n = cells.Count;
        foreach (int i in cells.Keys) lo = Math.Min(lo, i);
        int hi = lo + n - 1;
        var found = new List<(double In, double Out, Body Of, Shard Shard)>[n];
        foreach (var (i, l) in cells) found[i - lo] = l;
        thick = Math.Clamp(thick - front, 0.01, PropThick);
        int a0 = -1, a1 = -1;
        var at = new double[n];
        double hard = 0, soft = 0;
        for (int i = 0; i < n; i++)
        {
            at[i] = double.NaN;
            foreach (var (In, Out, _, s) in found[i])
            {
                if (Out < front - 0.01 || In > front + thick) continue;
                at[i] = double.IsNaN(at[i]) ? Math.Max(0, In - front) : Math.Min(at[i], Math.Max(0, In - front));
                if (s.Material is Materials.PaintedSteel or Materials.RustySteel) hard++; else if (s.Material == Materials.Concrete) (hard, soft) = (hard + 2, soft - 0.8); else soft++;
            }
            if (double.IsNaN(at[i])) continue;
            if (a0 < 0) a0 = i;
            a1 = i;
        }
        if (a0 < 0) return null;
        n = a1 - a0 + 1;
        var cut = new double[n];
        var some = new double[n];
        for (int i = 0; i < n; i++) (some[i], cut[i]) = (at[a0 + i], double.IsNaN(at[a0 + i]) ? 1 : 0);
        Vec3 origin = (tip + into * (front + thick / 2)) with { Z = Terrain.Height(tip.X, tip.Y) };
        Vec3 L(double u) => r.TransposeMultiply(tip + along * u + into * front - origin);
        return new WorkPiece
        {
            Kind = "furniture", Name = on.Body.Of.Name, At = origin, Turn = r, Carving = on.Body.Of, Blade = true, Thick = thick, Ease = (9 * soft + 5 * hard) / Math.Max(1, soft + hard),
            Joints = new[] { new Joint { Kind = JointKind.Seam, At = L((lo + a0 - 0.5) * Cell), To = L((lo + a1 + 0.5) * Cell), Deep = Math.Clamp(thick, 0.012, 0.075), Cut = cut, On = some, Open = (lo + a0 > lo, lo + a1 < hi) } },
            Centre = L(0), Reach = 0, Stuff = on.Shard.Material, AutoTime = 10,
        };
    }

    /// <summary>On which sides of a blade there is something of a shape, enough for a cut (bits: 1 this side, 2 the other).</summary>
    private static int Sides(Shard s, Placed solid, Vec3 from, Vec3 into, Vec3 along)
    {
        Vec3 n = Vec3.Cross(along, into) * Math.Min(Carving.Bite, 0.6 * s.Least);
        return (Pierced(solid, from + n, into, 0.001) is { Out: > 0 } ? 1 : 0) | (Pierced(solid, from - n, into, 0.001) is { Out: > 0 } ? 2 : 0);
    }

    /// <summary>The thin parts round a pair of shears (null: there are none).</summary>
    private WorkPiece? LayShears(WalkerRobot w, GuidedHand h)
    {
        Vec3 way = Ahead(w), tip = h.Tip;
        Mat3 r = Facing(way);
        Vec3 origin = tip with { Z = Terrain.Height(tip.X, tip.Y) };
        var near = new List<(double Far, Joint J, string Name, Body Of)>();
        foreach (var (b, s, solid) in Shards(tip, 0.4))
        {
            if (!s.Thin) continue;
            Vec3 a = b.Turn * s.Axis(s.Along), m = b.World(s.At);
            double half = s.Size(s.Along) - 0.012, u = Math.Clamp(Vec3.Dot(tip - m, a), -half, half);
            Vec3 q = m + a * u;
            if (q.Z < origin.Z + 0.025) continue;
            double far = (q - tip).Length;
            if (far > 0.34) continue;
            Vec3 L(double v) => r.TransposeMultiply(m + a * Math.Clamp(v, -half, half) - origin);
            near.Add((far, new Joint { Kind = JointKind.Bar, At = L(u), Free = true, Radius = s.Across, Shard = s.Id, Bitten = L(u), Path = new[] { L(u - 0.07), L(u + 0.07) } }, b.Of.Name, b));
        }
        if (near.Count == 0) return null;
        near.Sort((x, y) => x.Far.CompareTo(y.Far));
        // (shards count for themselves in each thing: only one thing at a time)
        Carving of = near[0].Of.Of;
        near.RemoveAll(x => !ReferenceEquals(x.Of.Of, of));
        if (near.Count > 6) near.RemoveRange(6, near.Count - 6);
        return new WorkPiece { Kind = "furniture", Name = of.Name, At = origin, Turn = r, Carving = of, Joints = near.ConvertAll(x => x.J), Centre = near[0].J.At, Reach = 0.02, Thick = 0.05, AutoTime = 10 };
    }

    /// <summary>The blade is out of it, or through: wherever it was, it is parted.</summary>
    private void Finish(WalkerRobot w, GuidedHand h, WorkPiece p)
    {
        Joint j = p.Joints[0];
        Vec3 at = p.World(j.At), d = (p.World(j.To) - at).Normalized(), way = p.Turn * -Vec3.UnitY;
        int n = j.Cut.Length;
        bool any = false, loose = false;
        int before = Loose();
        for (int i = 0; i < n; i++)
        {
            if (j.Cut[i] < 1) continue;
            int k = i;
            bool solid = false;
            while (k < n && j.Cut[k] >= 1) solid |= !double.IsNaN(j.On![k++]);
            if (solid)
            {
                double from = i * j.Length / n - (i == 0 && j.Open.Start ? LineOver : 0), to = k * j.Length / n + (k == n && j.Open.End ? LineOver : 0);
                var bodies = new List<Body>();
                foreach (var (b, _, _) in Shards(at + d * (0.5 * (from + to)), 0.5 * (to - from) + p.Thick + 0.1, true)) if (!bodies.Contains(b)) bodies.Add(b);
                foreach (Body b in bodies)
                {
                    int was = b.Of.Done.Count;
                    loose |= Slit(b, new Slice(at, d, way, from, to, p.Thick + 0.004), out bool touched);
                    any |= touched;
                    if (touched && Bursts(b.Of.Name)) Burst(at + d * (0.5 * (from + to)), b.Of.Name);
                }
            }
            i = k - 1;
        }
        Withdraw(p);
        _ofHands.Remove(w);
        h.Spent = h.Triggered;
        // (what was cut is not in the way of the blade that is still in it)
        h.Clears = i => _ground!.Prims[i].Body is not null || _ground.Prims[i].Kind == Carving.Piece;
        (h.ClearsAt, h.ClearsWay) = (at - way * 0.02, way);
        if (!any) return;
        w.ArmReport = !loose ? "Cut. Still holds" : Loose() > before ? "Cut loose" : "Cut in two";
        if (loose && ByHand?.Invoke("furniture") is { } said) w.ArmReport = said;
    }

    /// <summary>How many things lie or stand about that a saw made.</summary>
    private int Loose()
    {
        int n = 0;
        if (_tumble is not null) foreach (Body b in _tumble.All) if (!b.Fixed) n++;
        return n;
    }

    private void Bite(WalkerRobot w, WorkPiece p, Joint j)
    {
        if (p.Carving!.Find(j.Shard) is not { } f) return;
        Uproot(p.Carving);
        bool loose = p.Carving.Snip(j.Shard, Vec3.Dot(f.Body.Local(p.World(j.Bitten)) - f.Shard.At, f.Shard.Axis(f.Shard.Along)));
        Changed(f.Body);
        if (Bursts(p.Name)) Burst(p.World(j.Bitten), p.Name);
        w.ArmReport = loose ? "Cut off" : "Cut. Still holds";
        if (loose && ByHand?.Invoke("furniture") is { } said) w.ArmReport = said;
    }

    // ---------------------------------------------------------------- what comes of it

    private bool Slit(Body b, Slice c) => Slit(b, c, out _);

    /// <summary>A blade goes through everything that can be cut there: along <paramref name="way"/> to either side of a point and so deep (tests, and what else cuts one day).</summary>
    /// <returns>Something came loose.</returns>
    public bool CutThrough(Vec3 at, Vec3 way, Vec3 into, double half, double deep)
    {
        way = way.Normalized();
        into = (into - way * Vec3.Dot(way, into)).Normalized();
        var bodies = new List<Body>();
        foreach (var (b, _, _) in Shards(at + into * (0.5 * deep), half + 0.5 * deep, true)) if (!bodies.Contains(b)) bodies.Add(b);
        bool loose = false;
        foreach (Body b in bodies)
        {
            Vec3 mid = b.Centre;
            loose |= Slit(b, new Slice(at, way, into, -half, half, deep), out bool touched);
            if (touched && Bursts(b.Of.Name)) Burst(mid, b.Of.Name);
        }
        return loose;
    }

    /// <param name="touched">There was something of it where the blade went.</param>
    private bool Slit(Body b, Slice c, out bool touched)
    {
        touched = b.Of.Reaches(b, c);
        if (!touched) return false;
        Uproot(b.Of);
        bool loose = b.Of.Cut(b, c);
        Changed(b);
        return loose;
    }

    private void Shatter(Body b)
    {
        Uproot(b.Of);
        Aabb was = b.Bounds;
        double mass = b.Mass;
        b.Of.Break(b.Id);
        Changed(b);
        if (_bringingBack) return;
        Vec3 middle = new((was.X0 + was.X1) / 2, (was.Y0 + was.Y1) / 2, was.Z0 + 0.1);
        Billow(middle, Math.Min(0.5, 0.4 * MathUtil.Hypot(was.X1 - was.X0, was.Y1 - was.Y0)), mass > 20 ? 7 : 3);
        Report(new WorldEvent(Time, mass > 12 ? "locker_falls" : "clatter", middle, Math.Min(1, 0.4 + mass / 40)));
        Noise(middle, mass > 12 ? 14 : 7);
    }

    /// <summary>Gas under pressure, or powder: it does not wait to be cut twice.</summary>
    private void Burst(Vec3 at, string name)
    {
        if (_bringingBack) return;
        foreach (Body b in _tumble!.All) if (b.Of.Name == name && !b.Fixed && (b.Centre - at).Length < 1) { Tumble.Wake(b); b.Speed += (b.Centre - at).Normalized() * 2 + Vec3.UnitZ; }
        Blast(at, name == "ammunition" ? 1.0 : 0.7);
    }

    private void Uproot(Carving c)
    {
        if (!c.Whole) return;
        foreach (int i in c.Built()) _uprooted.Add(i);
        // (once is enough, however often it is put together again)
        var once = new HashSet<int>();
        _uprooted.RemoveAll(i => !once.Add(i));
    }

    /// <summary>Something has become of it: what lies on it or leans on it feels that, and what a blade was to follow is not there any more.</summary>
    private void Changed(Body b)
    {
        foreach (Body o in b.Of.Bodies) { _tumble!.Wake(o.Bounds); if (!o.Still) o.Settled = false; }
        _tumble!.Wake(b.Bounds);
        foreach (Remains r in _remains)
        {
            if (r.Gone || (r.Middle - b.Centre).Length > 2.5) continue;
            r.Wake();
            r.Around.Clear();
            r.TouchedAt = Time;
        }
        Opened(b.Of);
    }

    private readonly List<Body> _broken = new();
    private readonly List<Mover> _movers = new();

    /// <summary>What was cut loose moves on.</summary>
    private void StepProps(double dt)
    {
        for (int i = _works.Count - 1; i >= 0; i--)
        {
            WorkPiece w = _works[i];
            if (w.Carving is null || !w.Lined) continue;
            if (!w.Finished) { if (!w.Through && w.Joints is var l && l[0].Done && AllDone(l)) OpenWay(w); }
            else if (Time > w.LaidAt + 1) Withdraw(w);
            if (w.Complete()) w.LaidAt = Time;
        }
        if (_tumble is not { All.Count: > 0 } t) return;
        _movers.Clear();
        foreach (IRobot u in _units)
        {
            if (u.Limp is not null) continue;
            bool near = false;
            foreach (Body b in t.All) near |= !b.Fixed && Placed.Near(b.Bounds, new Aabb(u.Position.X, u.Position.Y, u.Position.Z, u.Position.X, u.Position.Y, u.Position.Z), 0.8);
            if (!near) continue;
            Vec3 half = u is WalkerRobot walker ? walker.Params.Chassis.BodySize * 0.5 : new Vec3(0.09, 0.07, 0.05);
            _movers.Add(new Mover(new Placed(Hull.Box(half + new Vec3(0.02, 0.02, 0.015)), u.Position, Mat3.FromQuat(u.Attitude)), u.Velocity, 9 * MassOf(u), (b, came) => Lands(u, b, came)));
        }
        if (!t.Moves && _movers.Count == 0) return;
        _broken.Clear();
        int steps = Math.Max(1, (int)Math.Ceiling(dt / 0.0026));
        for (int k = 0; k < steps; k++) t.Step(dt / steps, _movers, Struck);
        foreach (Body b in _broken) if (b.Breaks && b.Of.Bodies.Contains(b)) Shatter(b);
        var opened = new List<Carving>();
        foreach (Body b in t.All)
        {
            if (!b.Still) { b.Show(_ground!); Solid(b, false); b.Settled = false; continue; }
            if (b.Settled) continue;
            b.Show(_ground!);
            // (as long as somebody stands in it, it is not in their way)
            bool free = !_units.Exists(r => MathUtil.Hypot(Math.Max(0, Math.Max(b.Bounds.X0 - r.Position.X, r.Position.X - b.Bounds.X1)), Math.Max(0, Math.Max(b.Bounds.Y0 - r.Position.Y, r.Position.Y - b.Bounds.Y1))) < Girth(r) && Inside(b, r));
            bool low = b.Bounds.Z1 - Terrain.Height(b.Centre.X, b.Centre.Y) < Flat;
            // (and what is light it shoves along)
            Solid(b, free && !low && b.Mass > Light);
            b.Settled = free;
            if (!opened.Contains(b.Of)) opened.Add(b.Of);
        }
        foreach (Carving c in opened) Opened(c);

        static bool AllDone(IReadOnlyList<Joint> l)
        {
            foreach (Joint j in l) if (!j.Done) return false;
            return true;
        }
    }

    private bool Inside(Body b, IRobot r)
    {
        var at = new Placed(Hull.Box((r is WalkerRobot w ? w.Params.Chassis.BodySize * 0.5 : new Vec3(0.09, 0.07, 0.05)) + new Vec3(0.01, 0.01, 0.1)), r.Position, Mat3.FromQuat(r.Attitude));
        foreach (Placed s in b.Solids) if (Placed.Touch(at, s, 0)) return true;
        return false;
    }

    private void Solid(Body b, bool solid) { foreach (Shard s in b.Shards) _ground!.Prims[s.Prim].Porous = !solid; }

    private void Struck(Body b, Vec3 at, double fast)
    {
        if (fast > Shatters && b.Breaks && !_broken.Contains(b)) _broken.Add(b);
        if (fast < 0.7 || Time < b.HeardAt + 0.25) return;
        b.HeardAt = Time;
        bool big = b.Mass > 15 && fast > 1.2;
        Report(new WorldEvent(Time, big ? "locker_falls" : "clatter", at, Math.Clamp(0.2 * fast * (big ? 1.5 : 1), 0.1, 1)));
        Noise(at, big ? 14 : 3 + Math.Min(5, 2 * fast), big ? 1 : 0.3);
        if (big && fast > 2) { Shake(at, 0.2 * ShakeOfBlast); Billow(at with { Z = Terrain.Height(at.X, at.Y) + 0.1 }, 0.3, 3); }
    }

    private void Lands(IRobot r, Body b, double came)
    {
        if (came < 1 || Time < b.HurtAt + 0.6 || b.Speed.Z > -0.4) return;
        b.HurtAt = Time;
        r.Hurt(Math.Min(0.15, 0.003 * b.Mass * came));
    }

    /// <summary>Somebody leans on something: it gives, if it can.</summary>
    /// <param name="force">[N].</param>
    private void Lean(int prim, Vec3 at, Vec3 force, double dt)
    {
        if (prim < 0 || _ground is not { } t || t.Prims[prim].Body is not { Fixed: false } b || force.Length < 1) return;
        // (what is heavy does not even notice)
        if (b.Still && force.Length < 0.2 * Tumble.G * b.Mass) return;
        Tumble.Wake(b);
        b.Settled = false;
        b.Push(force * dt, at);
    }

    /// <summary>Where nothing of it stands any more one can walk, and where a piece of it came to stand one cannot.</summary>
    private void Opened(Carving c)
    {
        if (_site is not { } level) return;
        double g = level.OpenCell;
        if (c.Of is { } f)
            foreach (int k in f.Cells)
            {
                bool solid = false;
                foreach (double u in new[] { 0.25, 0.5, 0.75 })
                    foreach (double v in new[] { 0.25, 0.5, 0.75 })
                        foreach (double z in new[] { 0.12, 0.35, 0.6 }) solid |= Terrain.SolidAt(new Vec3(level.Terrain.Origin + (k % level.OpenN + u) * g, level.Terrain.Origin + (k / level.OpenN + v) * g, z));
                level.Open[k] = !solid;
            }
        level.Changed();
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
        if (index >= _furniture.Length || _furniture[index] is not { Whole: false } c) return;
        foreach (WorkPiece w in _works.ToArray()) if (ReferenceEquals(w.Carving, c)) Withdraw(w);
        c.Restore();
        _furniture[index] = null;
        Opened(c);
        if (c.Of is { } f) Report(new WorldEvent(Time, "tick", f.At, 0.3));
    }

    internal bool Cut(int index) => index < _furniture.Length && _furniture[index] is { Whole: false };

    // ---------------------------------------------------------------- how it is kept

    private void KeepProps(List<WorkState> l)
    {
        foreach (Carving? c in _furniture) if (c is { Whole: false }) l.Add(new WorkState(c.Key, c.Keep()));
        foreach (Carving c in _fittings.Values) if (!c.Whole) l.Add(new WorkState(c.Key, c.Keep()));
    }

    private void RecallProps(IReadOnlyList<WorkState> all)
    {
        _bringingBack = true;
        foreach (WorkState s in all)
        {
            if (_ground is null || !s.Key.StartsWith("prop-", StringComparison.Ordinal) || !int.TryParse(s.Key.AsSpan(6), out int i) || i < 0) continue;
            Carving? c = s.Key[5] == 'f' ? i < _ground.Furnishings.Count ? FurnitureOf(i) : null : i < _ground.Prims.Count ? FittingOf(i) : null;
            if (c is null) continue;
            Uproot(c);
            c.Recall(s.Did);
            foreach (Body b in c.Bodies) Solid(b, b.Fixed || b.Still && b.Mass > Light && b.Bounds.Z1 - Terrain.Height(b.Centre.X, b.Centre.Y) >= Flat);
            Opened(c);
        }
        _bringingBack = false;
    }
}
