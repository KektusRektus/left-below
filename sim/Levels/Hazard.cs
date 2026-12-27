using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

public enum HazardKind
{
    /// <summary>A wire across a corridor a hand above the floor, a mine at its end.</summary>
    Tripwire,
    /// <summary>Roots and cables hanging from the ceiling: thin, dark, hard to see; they hold on to what runs in.</summary>
    Lianas,
    /// <summary>Reinforcing bars sticking out of a wall at body height.</summary>
    Rebar,
    /// <summary>A leaking source: grain in the camera, upset electronics.</summary>
    Radiation,
    /// <summary>Oil on the floor: next to no grip.</summary>
    Oil,
    /// <summary>A pocket of explosive gas: a flash, a shot or a flame sets it off.</summary>
    Gas,
    /// <summary>A place the radio does not like.</summary>
    RadioShadow,
    /// <summary>A place that turns the gyro.</summary>
    Magnetic,
    /// <summary>A place that knocks and scrapes with nothing there.</summary>
    Voices,
    /// <summary>A doorway blocked but for a gap a small body fits through.</summary>
    Barricade,
    // ---- put in by HazardPlanner.More
    /// <summary>Cables that smoulder: no camera sees through the smoke, and nothing that aims by eye.</summary>
    Smoke,
    /// <summary>A cracked pipe that blows off steam every few seconds: blind, hot, and it pushes.</summary>
    Steam,
    /// <summary>A puddle with a live cable in it. A dToF sees no floor there.</summary>
    LiveWater,
}

/// <summary>One hazard of a level.</summary>
/// <param name="At">Its middle; a tripwire's mine.</param>
/// <param name="To">A tripwire's other end (otherwise the same as <paramref name="At"/>).</param>
/// <param name="Radius">How far it reaches [m].</param>
/// <param name="Strength">Radiation: dose rate at 1 m [µSv/h]; gas: share of the explosive limit in the middle; radio
/// shadow: loss in the middle [dB]; magnetic: gyro disturbance in the middle [rad/s]; smoke, steam: how thick it is in the
/// middle [1/m].</param>
/// <param name="Lines">Lianas: each one's top and bottom end; rebar: each bar's root and end.</param>
public sealed record Hazard(HazardKind Kind, Vec3 At, Vec3 To, double Radius, double Strength, IReadOnlyList<(Vec3 A, Vec3 B)> Lines)
{
    /// <summary>The prims of each of its lines: itself first, then what hangs on it.</summary>
    public IReadOnlyList<int[]> Prims { get; init; } = Array.Empty<int[]>();
}

/// <summary>
/// Puts hazards into a finished bunker, from their own random stream so everything else in the bunker stays as it was.
/// Wires, lianas and barricades go across corridors (a slice of open floor with a wall on both sides), the rest into
/// rooms. The start room stays clean, and a barricade never cuts a room off.
/// </summary>
public static class HazardPlanner
{
    /// <summary>A corridor slice: its middle, the direction along the corridor and its width [m].</summary>
    public readonly record struct Slice(Vec2 Center, bool AlongX, double Width, int I, int J, int Cells);

    public static List<Hazard> Place(Terrain ter, bool[] open, int n, double g, IReadOnlyList<Room> rooms, Room start, IReadOnlyList<Pit> pits, int count, int seed, bool[]? lanes = null, Room? keep = null)
    {
        var made = new List<Hazard>();
        if (count <= 0) return made;
        var rng = new Rng(seed * 7919 + 29);
        var look = new Rng(seed * 7919 + 31); // what each one is made of: changes nothing about where it is
        List<Slice> slices = Slices(open, n, g, ter.Origin, rooms, start);
        // every kind once before any comes twice, in an order of its own per level
        var order = new HazardKind[(int)HazardKind.Barricade + 1];
        for (int i = 0; i < order.Length; i++) order[i] = (HazardKind)i;
        for (int i = order.Length - 1; i > 0; i--)
        {
            int j = (int)(rng.NextDouble() * (i + 1));
            (order[i], order[j]) = (order[j], order[i]);
        }
        for (int k = 0; k < count; k++)
        {
            HazardKind kind = order[k % order.Length];
            Hazard? h = kind is HazardKind.Tripwire or HazardKind.Lianas or HazardKind.Barricade
                ? InCorridor(kind, ter, open, lanes ?? open, n, g, rooms, start, slices, made, rng, look)
                : InRoom(kind, ter, rooms, start, pits, made, rng, look, keep);
            if (h is not null) made.Add(h);
        }
        return made;
    }

    /// <summary>A single one in one of these rooms (null: no place for it).</summary>
    public static Hazard? One(HazardKind kind, Terrain ter, IReadOnlyList<Room> rooms, Room start, IReadOnlyList<Pit> pits, List<Hazard> made, Rng rng) => InRoom(kind, ter, rooms, start, pits, made, rng, rng, null);

    /// <summary>Smoke, steam and live water, one after the other, into a level that is otherwise finished.</summary>
    public static void More(Terrain ter, bool[] open, int n, double g, IReadOnlyList<Room> rooms, Room start, Vec2? lift, List<Hazard> made, int count, int seed)
    {
        if (count <= 0) return;
        var rng = new Rng(unchecked(seed * 7919 + 89));
        int first = (int)(3 * rng.NextDouble());
        var none = Array.Empty<(Vec3, Vec3)>();
        for (int k = 0; k < count; k++)
        {
            HazardKind kind = (HazardKind)((int)HazardKind.Smoke + (first + k) % 3);
            for (int tries = 0; tries < 60; tries++)
            {
                Room rm = rooms[(int)(rng.NextDouble() * rooms.Count)];
                var c = new Vec3(rm.Center.X + (rng.NextDouble() - 0.5) * (rm.Width - 1), rm.Center.Y + (rng.NextDouble() - 0.5) * (rm.Depth - 1), 0);
                if (ReferenceEquals(rm, start) || !rm.Big || Near(made, c, 1.5) || MathUtil.Hypot(c.X - start.Center.X, c.Y - start.Center.Y) < 5) continue;
                if (lift is Vec2 l && MathUtil.Hypot(c.X - l.X, c.Y - l.Y) < 2.2) continue;
                if (Math.Abs(ter.Height(c.X, c.Y)) > 0.03 || ter.TopAt(c.X, c.Y) > 0.05) continue; // on the bare floor
                if (kind == HazardKind.Smoke)
                {
                    TrapLooks.Smoulder(ter, rng, c);
                    made.Add(new Hazard(kind, c + new Vec3(0, 0, 0.1), c, 1.9 + 1.3 * rng.NextDouble(), 4.5 + 2 * rng.NextDouble(), none));
                    break;
                }
                if (kind == HazardKind.LiveWater)
                {
                    double rx = 0.45 + 0.35 * rng.NextDouble(), ry = 0.4 + 0.3 * rng.NextDouble();
                    Pool(ter, c, rx, ry, Materials.Water);
                    TrapLooks.LiveEnd(ter, rng, c);
                    made.Add(new Hazard(kind, c, c, Math.Max(rx, ry), 1, none));
                    break;
                }
                // steam: out of a wall, across the way
                int side = (int)(4 * rng.NextDouble());
                var way = new Vec3(side == 0 ? 1 : side == 1 ? -1 : 0, side == 2 ? 1 : side == 3 ? -1 : 0, 0);
                double z = 0.18 + 0.35 * rng.NextDouble();
                if (ter.RayAll(c + new Vec3(0, 0, z), way, 3, null) is not { } wall) continue;
                Vec3 root = c + new Vec3(0, 0, z) + way * wall.T;
                if (!ter.Inside(root + way * 0.02, q => q.Kind == "wall")) continue;
                double free = ter.RayAll(root - way * 0.05, way * -1, 1.8, null)?.T ?? 1.8;
                if (free < 1.1) continue;
                TrapLooks.Cracked(ter, rng, root, way);
                made.Add(new Hazard(kind, root - way * 0.06, root - way * (free - 0.05), 0.75, 7, none));
                break;
            }
        }
    }

    /// <summary>A puddle with a ragged edge on the bare floor.</summary>
    private static void Pool(Terrain ter, Vec3 c, double rx, double ry, int stuff)
    {
        for (int iy = 0; iy < ter.N; iy++)
            for (int ix = 0; ix < ter.N; ix++)
            {
                double x = (ter.Origin + ix * ter.Resolution - c.X) / rx, y = (ter.Origin + iy * ter.Resolution - c.Y) / ry;
                if (x * x + y * y > 2) continue;
                double a = Math.Atan2(y, x), edge = 1 + 0.12 * Math.Sin(3 * a + c.X) + 0.08 * Math.Sin(5 * a + c.Y);
                if (x * x + y * y < edge * edge && ter.Materials[ter.Index(ix, iy)] == Materials.ConcreteFloor) ter.Materials[ter.Index(ix, iy)] = (byte)stuff;
            }
    }

    /// <summary>Corridor slices outside rooms: 1 to 1.8 m of open cells between two walls, three cells deep.</summary>
    public static List<Slice> Slices(bool[] open, int n, double g, double o, IReadOnlyList<Room> rooms, Room start)
    {
        var found = new List<Slice>();
        bool Open(bool alongX, int a, int b) // a along the corridor, b across
        {
            int i = alongX ? a : b, j = alongX ? b : a;
            return i >= 0 && j >= 0 && i < n && j < n && open[j * n + i];
        }
        for (int dir = 0; dir < 2; dir++)
        {
            bool alongX = dir == 0;
            for (int a = 2; a < n - 2; a++)
                for (int b = 1; b < n - 1; b++)
                {
                    if (!Open(alongX, a, b) || Open(alongX, a, b - 1)) continue;
                    int e = b;
                    while (Open(alongX, a, e)) e++;
                    int w = e - b;
                    if (w is < 4 or > 7) continue;
                    bool same = true;
                    for (int s = -1; s <= 1 && same; s++)
                    {
                        same = !Open(alongX, a + s, b - 1) && !Open(alongX, a + s, e);
                        for (int q = b; q < e && same; q++) same = Open(alongX, a + s, q);
                    }
                    if (!same) continue;
                    double along = o + (a + 0.5) * g, across = o + (b + w / 2.0) * g;
                    var c = alongX ? new Vec2(along, across) : new Vec2(across, along);
                    bool inRoom = false;
                    foreach (Room r in rooms)
                        inRoom |= r.Big && Math.Abs(c.X - r.Center.X) < r.Width / 2 && Math.Abs(c.Y - r.Center.Y) < r.Depth / 2;
                    if (inRoom || MathUtil.Hypot(c.X - start.Center.X, c.Y - start.Center.Y) < 2.5) continue;
                    found.Add(new Slice(c, alongX, w * g, alongX ? a : b, alongX ? b : a, w));
                }
        }
        return found;
    }

    private static Hazard? InCorridor(HazardKind kind, Terrain ter, bool[] open, bool[] lanes, int n, double g, IReadOnlyList<Room> rooms, Room start, List<Slice> slices, List<Hazard> made, Rng rng, Rng look)
    {
        for (int tries = 0; tries < 30 && slices.Count > 0; tries++)
        {
            Slice s = slices[(int)(rng.NextDouble() * slices.Count)];
            if (Near(made, new Vec3(s.Center.X, s.Center.Y, 0), 1.6)) continue;
            Vec3 side = s.AlongX ? Vec3.UnitY : Vec3.UnitX, along = s.AlongX ? Vec3.UnitX : Vec3.UnitY;
            double half = s.Width / 2;
            var mid = new Vec3(s.Center.X, s.Center.Y, 0);
            if (kind == HazardKind.Tripwire)
            {
                double z = 0.07 + 0.06 * rng.NextDouble(), end = rng.NextDouble() < 0.5 ? 1 : -1;
                Vec3 mine = mid + side * (end * (half - 0.05)) + new Vec3(0, 0, z), far = mid - side * (end * half) + new Vec3(0, 0, z);
                TrapLooks.Mine(ter, look, mine, far, along, side * end);
                return new Hazard(kind, mine, far, 1.6, 1, Array.Empty<(Vec3, Vec3)>());
            }
            if (kind == HazardKind.Lianas)
            {
                int m = 7 + (int)(rng.NextDouble() * 6);
                double what = look.NextDouble(); // roots, cables, chains
                int stuff = what < 0.5 ? Materials.Foliage : what < 0.8 ? Materials.Rubber : Materials.RustySteel;
                var lines = new List<(Vec3, Vec3)>();
                var prims = new List<int[]>();
                for (int i = 0; i < m; i++)
                {
                    Vec3 top = mid + side * ((rng.NextDouble() * 2 - 1) * (half - 0.05)) + along * ((rng.NextDouble() - 0.5) * 0.8) + new Vec3(0, 0, BunkerGenerator.WallHeight);
                    var bottom = new Vec3(top.X + (rng.NextDouble() - 0.5) * 0.3, top.Y + (rng.NextDouble() - 0.5) * 0.3, 0.04 + 0.5 * rng.NextDouble() * rng.NextDouble());
                    int first = ter.AddThin(top, bottom, 0.003 + 0.004 * rng.NextDouble(), stuff, "liana");
                    // some have side roots or frayed strands
                    if (look.NextDouble() < 0.5)
                    {
                        Vec3 fork = top + (bottom - top) * (0.4 + 0.5 * look.NextDouble());
                        ter.AddThin(fork, fork + new Vec3((look.NextDouble() - 0.5) * 0.4, (look.NextDouble() - 0.5) * 0.4, -0.1 - 0.3 * look.NextDouble()), 0.002, stuff, "liana");
                    }
                    lines.Add((top, bottom));
                    prims.Add(From(first, ter));
                }
                return new Hazard(kind, mid, mid, 0.8, 1, lines) { Prims = prims };
            }
            if (!Around(lanes, n, g, ter.Origin, rooms, start, s)) continue; // the only way: leave it open
            // two slabs leaning in the doorway, a slot between them; a third over the slot makes a hole
            double gap = 0.20 + 0.05 * rng.NextDouble(), at = (rng.NextDouble() - 0.5) * (s.Width - gap - 0.3), roof = 0.24 + 0.08 * rng.NextDouble();
            void Slab(double from, double to, double z0, double z1)
            {
                if (to - from < 0.02) return;
                Vec3 c = mid + side * ((from + to) / 2) + new Vec3(0, 0, (z0 + z1) / 2);
                ter.AddBox(c, s.AlongX ? new Vec3(0.10, to - from, z1 - z0) : new Vec3(to - from, 0.10, z1 - z0), Materials.Concrete, "barricade");
            }
            TrapLooks.Barricade(ter, look, Slab, mid, side, along, half, at, gap, roof);
            return new Hazard(kind, mid + side * at, mid + side * at, gap / 2, roof, Array.Empty<(Vec3, Vec3)>());
        }
        return null;
    }

    private static Hazard? InRoom(HazardKind kind, Terrain ter, IReadOnlyList<Room> rooms, Room start, IReadOnlyList<Pit> pits, List<Hazard> made, Rng rng, Rng look, Room? keep)
    {
        for (int tries = 0; tries < 40; tries++)
        {
            Room rm = rooms[(int)(rng.NextDouble() * rooms.Count)];
            if (ReferenceEquals(rm, start) || ReferenceEquals(rm, keep) || !rm.Big || MathUtil.Hypot(rm.Center.X - start.Center.X, rm.Center.Y - start.Center.Y) < 3) continue;
            var c = new Vec3(rm.Center.X + (rng.NextDouble() - 0.5) * (rm.Width - 0.8), rm.Center.Y + (rng.NextDouble() - 0.5) * (rm.Depth - 0.8), 0);
            if (Near(made, c, 1.2)) continue;
            bool pit = false;
            foreach (Pit p in pits) pit |= p.Contains(c.X, c.Y, 0.4);
            if (pit) continue;
            var none = Array.Empty<(Vec3, Vec3)>();
            switch (kind)
            {
                case HazardKind.Radiation:
                    if (ter.TopAt(c.X, c.Y) > 0.05) continue;
                    TrapLooks.Source(ter, look, c);
                    return new Hazard(kind, c + new Vec3(0, 0, 0.09), c, 5, 60000 + 90000 * rng.NextDouble(), none);
                case HazardKind.Oil:
                {
                    double rx = 0.5 + 0.4 * rng.NextDouble(), ry = 0.45 + 0.35 * rng.NextDouble();
                    for (int iy = 0; iy < ter.N; iy++)
                        for (int ix = 0; ix < ter.N; ix++)
                        {
                            double x = (ter.Origin + ix * ter.Resolution - c.X) / rx, y = (ter.Origin + iy * ter.Resolution - c.Y) / ry;
                            // a ragged edge
                            double a = Math.Atan2(y, x), edge = 1 + 0.12 * Math.Sin(3 * a + c.X) + 0.08 * Math.Sin(5 * a + c.Y);
                            if (x * x + y * y < edge * edge && ter.Materials[ter.Index(ix, iy)] == Materials.ConcreteFloor) ter.Materials[ter.Index(ix, iy)] = Materials.Oil;
                        }
                    TrapLooks.Leaker(ter, look, c, rx, ry);
                    return new Hazard(kind, c, c, Math.Max(rx, ry), 1, none);
                }
                case HazardKind.Rebar:
                {
                    // out of the nearest wall, across the way at the height of a small body
                    bool alongX = rng.NextDouble() < 0.5;
                    double sign = rng.NextDouble() < 0.5 ? 1 : -1;
                    var inward = alongX ? new Vec3(-sign, 0, 0) : new Vec3(0, -sign, 0);
                    int m = 3 + (int)(rng.NextDouble() * 4);
                    var bars = new List<(Vec3, Vec3)>();
                    var prims = new List<int[]>();
                    for (int i = 0; i < m; i++)
                    {
                        double off = (rng.NextDouble() - 0.5) * 0.9, len = 0.5 + 0.5 * rng.NextDouble(), z = 0.05 + 0.4 * rng.NextDouble();
                        Vec3 root = alongX ? new Vec3(rm.Center.X + sign * rm.Width / 2, c.Y + off, z) : new Vec3(c.X + off, rm.Center.Y + sign * rm.Depth / 2, z);
                        Vec3 axis = (inward + new Vec3((rng.NextDouble() - 0.5) * 0.5, (rng.NextDouble() - 0.5) * 0.5, (rng.NextDouble() - 0.3) * 0.3)).Normalized();
                        int first = ter.AddCylinder(root + axis * (len / 2), axis, 0.006, len, Materials.RustySteel, "rebar");
                        if (look.NextDouble() < 0.4) // a lump of the wall still on it
                            ter.AddChunk(root + axis * (len * (0.4 + 0.4 * look.NextDouble())), Rubble.Lump(look, new Vec3(0.09, 0.07, 0.06), Mat3.FromYawPitchRoll(6 * look.NextDouble(), 0.4, 0)), Materials.Concrete, "rebar");
                        bars.Add((root, root + axis * len));
                        prims.Add(From(first, ter));
                    }
                    Vec3 at = alongX ? new Vec3(rm.Center.X + sign * rm.Width / 2, c.Y, 0.25) : new Vec3(c.X, rm.Center.Y + sign * rm.Depth / 2, 0.25);
                    return new Hazard(kind, at, at, 1.0, 1, bars) { Prims = prims };
                }
                case HazardKind.Gas: return new Hazard(kind, c + new Vec3(0, 0, 0.3), c, 1.3 + 0.7 * rng.NextDouble(), 1.2 + 0.8 * rng.NextDouble(), none);
                case HazardKind.RadioShadow: return new Hazard(kind, c, c, 2.2 + rng.NextDouble(), 45, none);
                case HazardKind.Magnetic:
                    TrapLooks.Coil(ter, look, c);
                    return new Hazard(kind, c, c, 1.8 + rng.NextDouble(), (rng.NextDouble() < 0.5 ? -1 : 1) * (0.05 + 0.05 * rng.NextDouble()), none);
                case HazardKind.Voices:
                    TrapLooks.Speaker(ter, look, c);
                    return new Hazard(kind, c + new Vec3(0, 0, 0.8), c, 5, 1, none);
            }
        }
        return null;
    }

    private static int[] From(int first, Terrain ter)
    {
        var l = new int[ter.Prims.Count - first];
        for (int i = 0; i < l.Length; i++) l[i] = first + i;
        return l;
    }

    private static bool Near(List<Hazard> made, Vec3 p, double d)
    {
        foreach (Hazard h in made) if (MathUtil.Hypot(h.At.X - p.X, h.At.Y - p.Y) < d) return true;
        return false;
    }

    /// <summary>With slice <paramref name="s"/> closed, every room that could be reached from the start still can.</summary>
    /// <param name="open">Cells a unit can stand in: the open cells, or a finer grid of them.</param>
    public static bool Around(bool[] open, int coarse, double coarseCell, double o, IReadOnlyList<Room> rooms, Room start, Slice s)
    {
        int n = (int)Math.Round(Math.Sqrt(open.Length)), per = n / coarse;
        var closed = (bool[])open.Clone();
        for (int k = 0; k < s.Cells * per; k++)
            for (int q = 0; q < per; q++) closed[s.AlongX ? (s.J * per + k) * n + s.I * per + q : (s.J * per + q) * n + s.I * per + k] = false;
        bool[] before = Rooms(open, coarse, coarseCell, o, rooms, start), after = Rooms(closed, coarse, coarseCell, o, rooms, start);
        for (int i = 0; i < before.Length; i++) if (before[i] && !after[i]) return false;
        return true;
    }

    /// <summary>The rooms that can be reached from the start over the cells of <paramref name="open"/>.</summary>
    public static bool[] Rooms(bool[] open, int coarse, double coarseCell, double o, IReadOnlyList<Room> rooms, Room start)
    {
        int n = (int)Math.Round(Math.Sqrt(open.Length)), per = n / coarse;
        double g = coarseCell / per;
        var seen = new bool[n * n];
        var q = new Queue<int>();
        int a = (int)Math.Floor((start.Center.Y - o) / g) * n + (int)Math.Floor((start.Center.X - o) / g);
        seen[a] = true;
        q.Enqueue(a);
        while (q.Count > 0)
        {
            int c = q.Dequeue();
            for (int d = 0; d < 4; d++)
            {
                int m = c + d switch { 0 => 1, 1 => -1, 2 => n, _ => -n };
                if (m < 0 || m >= n * n || seen[m] || !open[m]) continue;
                seen[m] = true;
                q.Enqueue(m);
            }
        }
        var got = new bool[rooms.Count];
        for (int i = 0; i < got.Length; i++) got[i] = Enter(seen, n, g, o, rooms[i]);
        return got;
    }

    /// <summary>Whether any seen cell lies well inside the room.</summary>
    private static bool Enter(bool[] seen, int n, double g, double o, Room r)
    {
        int i0 = (int)((r.Center.X - 0.3 * r.Width - o) / g), i1 = (int)((r.Center.X + 0.3 * r.Width - o) / g);
        int j0 = (int)((r.Center.Y - 0.3 * r.Depth - o) / g), j1 = (int)((r.Center.Y + 0.3 * r.Depth - o) / g);
        for (int j = j0; j <= j1; j++) for (int i = i0; i <= i1; i++) if (seen[j * n + i]) return true;
        return false;
    }
}
