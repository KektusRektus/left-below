using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

/// <summary>A room of the bunker layout (5x5 grid of 4 m cells).</summary>
/// <param name="I">Grid column.</param>
/// <param name="J">Grid row.</param>
/// <param name="Center">Room centre [m].</param>
/// <param name="Width">Extent along x [m].</param>
/// <param name="Depth">Extent along y [m] (<c>h</c> in the reference).</param>
/// <param name="Big">Big rooms get furniture; small ones are just junctions.</param>
public sealed record Room(int I, int J, Vec2 Center, double Width, double Depth, bool Big);

/// <summary>Standing water: an ellipse on the floor (the heightfield is lowered and set to water).</summary>
public sealed record Puddle(Vec3 Center, double RadiusX, double RadiusY);

/// <summary>A text marker in the level (e.g. "way in").</summary>
public sealed record LevelLabel(string Text, Vec3 Position);

/// <summary>A hole in the floor full of rebar (not in the reference): <paramref name="HalfX"/> × <paramref name="HalfY"/>
/// half sizes [m], <paramref name="Depth"/> below the floor [m]. A robot that drops in is caught in the bars.</summary>
public sealed record Pit(Vec2 Center, double HalfX, double HalfY, double Depth)
{
    public bool Contains(double x, double y, double margin = 0) =>
        Math.Abs(x - Center.X) < HalfX + margin && Math.Abs(y - Center.Y) < HalfY + margin;
}

/// <summary>A generated bunker: geometry plus the layout facts the game needs (rooms, spawn, open cells).</summary>
public sealed class BunkerLevel
{
    public required int Seed { get; init; }
    public required Terrain Terrain { get; init; }
    /// <summary>Walkable 0.25 m cells (row-major, <see cref="OpenN"/> per side); true = carved out.</summary>
    public required bool[] Open { get; init; }
    public required int OpenN { get; init; }
    /// <summary>Open-cell size [m].</summary>
    public required double OpenCell { get; init; }
    public required IReadOnlyList<Room> Rooms { get; init; }
    public required int StartRoom { get; init; }
    /// <summary>Where the robot is dropped in.</summary>
    public required Vec2 Spawn { get; init; }
    /// <summary>The entry point (way in / way out).</summary>
    public required Vec2 Base { get; init; }
    /// <summary>The outer gate (null: none, as in the reference and further down).</summary>
    public Gate? Gate { get; init; }

    /// <summary>The middle of the open cell nearest to <paramref name="p"/>, or p itself when its own cell is open.</summary>
    public Vec2 NearestOpen(Vec2 p)
    {
        int ci = (int)Math.Floor((p.X - Terrain.Origin) / OpenCell), cj = (int)Math.Floor((p.Y - Terrain.Origin) / OpenCell);
        if (ci >= 0 && cj >= 0 && ci < OpenN && cj < OpenN && Open[cj * OpenN + ci]) return p;
        Vec2 best = p;
        double bd = double.MaxValue;
        for (int k = 0; k < Open.Length; k++)
        {
            if (!Open[k]) continue;
            var c = new Vec2(Terrain.Origin + (k % OpenN + 0.5) * OpenCell, Terrain.Origin + (k / OpenN + 0.5) * OpenCell);
            double d = MathUtil.Hypot(c.X - p.X, c.Y - p.Y);
            if (d < bd) (bd, best) = (d, c);
        }
        return best;
    }
    private bool[]? _walk;

    /// <summary>Whether the floor is carved out there.</summary>
    public bool IsOpen(double x, double y)
    {
        int i = (int)Math.Floor((x - Terrain.Origin) / OpenCell), j = (int)Math.Floor((y - Terrain.Origin) / OpenCell);
        return i >= 0 && j >= 0 && i < OpenN && j < OpenN && Open[j * OpenN + i];
    }

    /// <summary>Open cells one gets to on foot from the way in: through no shut door, no barricade and no furniture, and with
    /// something to spare on both sides. Looked up once; <see cref="Changed"/> forgets it.</summary>
    public bool[] Walk()
    {
        if (_walk is not null) return _walk;
        int n = OpenN;
        bool Free(int k) => k >= 0 && k < Open.Length && Open[k] && !Furnished(k);
        bool[] From(Func<int, bool> on)
        {
            var seen = new bool[Open.Length];
            var next = new Queue<int>();
            Vec2 s = NearestOpen(Spawn);
            int start = (int)((s.Y - Terrain.Origin) / OpenCell) * n + (int)((s.X - Terrain.Origin) / OpenCell);
            next.Enqueue(start);
            seen[start] = true;
            while (next.Count > 0)
            {
                int k = next.Dequeue();
                foreach (int m in new[] { k - 1, k + 1, k - n, k + n })
                    if (m >= 0 && m < seen.Length && !seen[m] && on(m)) { seen[m] = true; next.Enqueue(m); }
            }
            return seen;
        }
        // room to spare: at least two cells wide (one is less than some units)
        return _walk = From(k => Free(k) && (Free(k - 1) || Free(k + 1)) && (Free(k - n) || Free(k + n)));
    }

    /// <summary>One can get well into this room on foot.</summary>
    public bool CanWalkIn(Room r)
    {
        bool[] walk = Walk();
        int there = 0;
        for (double y = r.Center.Y - 1; y <= r.Center.Y + 1; y += OpenCell)
            for (double x = r.Center.X - 1; x <= r.Center.X + 1; x += OpenCell)
            {
                int i = (int)((x - Terrain.Origin) / OpenCell), j = (int)((y - Terrain.Origin) / OpenCell);
                if (i >= 0 && j >= 0 && i < OpenN && j < OpenN && walk[j * OpenN + i]) there++;
            }
        return there >= 12;
    }

    /// <summary>The middle of the cell nearest to <paramref name="p"/> one can walk to.</summary>
    public Vec2 NearestWalked(Vec2 p)
    {
        bool[] walk = Walk();
        Vec2 best = Spawn;
        double bd = double.MaxValue;
        for (int k = 0; k < walk.Length; k++)
        {
            if (!walk[k]) continue;
            var c = new Vec2(Terrain.Origin + (k % OpenN + 0.5) * OpenCell, Terrain.Origin + (k / OpenN + 0.5) * OpenCell);
            double d = MathUtil.Hypot(c.X - p.X, c.Y - p.Y);
            if (d < bd) (bd, best) = (d, c);
        }
        return best;
    }

    public required IReadOnlyList<Puddle> Puddles { get; init; }
    public required IReadOnlyList<LevelLabel> Labels { get; init; }
    /// <summary>Rebar pits (none in the reference bunker).</summary>
    public IReadOnlyList<Pit> Pits { get; init; } = Array.Empty<Pit>();
    /// <summary>Traps and bad places (none in the reference bunker).</summary>
    public IReadOnlyList<Hazard> Hazards { get; init; } = Array.Empty<Hazard>();
    /// <summary>What was put in afterwards for one job (<see cref="Plant"/>); not there the next time.</summary>
    public IReadOnlyList<Hazard> Planted => _planted;
    private readonly List<Hazard> _planted = new();

    /// <summary>One more hazard of this kind in a room one can walk into. False: no room for it.</summary>
    public bool Plant(HazardKind kind, Rng rng)
    {
        var rooms = new List<Room>();
        foreach (Room r in Rooms) if (r.Big && !IsSealed(r) && CanWalkIn(r) && (Lift is not { } l || MathUtil.Hypot(r.Center.X - l.X, r.Center.Y - l.Y) > 3)) rooms.Add(r);
        if (rooms.Count == 0) return false;
        var there = new List<Hazard>(Hazards);
        there.AddRange(_planted);
        if (HazardPlanner.One(kind, Terrain, rooms, Rooms[StartRoom], Pits, there, rng) is not { } h) return false;
        _planted.Add(h);
        return true;
    }
    /// <summary>What each room was for, in the order of <see cref="Rooms"/> (empty: an undressed bunker).</summary>
    public IReadOnlyList<RoomUse> Uses { get; init; } = Array.Empty<RoomUse>();
    /// <summary>Doors across corridors, shut at the start.</summary>
    public IReadOnlyList<Door> Doors { get; init; } = Array.Empty<Door>();
    /// <summary>Grilles of the ventilation.</summary>
    public IReadOnlyList<Vent> Vents { get; init; } = Array.Empty<Vent>();
    /// <summary>What an arm can take apart, cut open or put right.</summary>
    public IReadOnlyList<Work.WorkSpec> Works { get; init; } = Array.Empty<Work.WorkSpec>();
    /// <summary>The dead, where they lie.</summary>
    public IReadOnlyList<Remains> Remains { get; init; } = Array.Empty<Remains>();
    /// <summary>Things worth carrying out.</summary>
    public IReadOnlyList<SalvageItem> Salvage { get; init; } = Array.Empty<SalvageItem>();
    /// <summary>The freight lift further down (null: none).</summary>
    public Vec2? Lift { get; init; }
    /// <summary>Rooms that cannot be reached without opening a door, in the order of <see cref="Rooms"/> (empty: none).</summary>
    public IReadOnlyList<bool> Sealed { get; init; } = Array.Empty<bool>();
    public bool IsSealed(Room r)
    {
        for (int i = 0; i < Sealed.Count; i++) if (Sealed[i] && ReferenceEquals(Rooms[i], r)) return true;
        return false;
    }

    private sbyte[]? _standing;

    /// <summary>Whether something that stands as tall as a man (furniture, a barricade) is in the middle of open cell
    /// <paramref name="k"/>. Looked up once; <see cref="Changed"/> forgets it.</summary>
    public bool Furnished(int k)
    {
        _standing ??= new sbyte[Open.Length];
        if (_standing[k] != 0) return _standing[k] > 0;
        double x = Terrain.Origin + (k % OpenN + 0.5) * OpenCell, y = Terrain.Origin + (k / OpenN + 0.5) * OpenCell;
        bool there = false;
        foreach (double z in new[] { 0.5, 0.8, 1.05 }) there |= Terrain.Inside(new Vec3(x, y, z), Bulky);
        _standing[k] = (sbyte)(there ? 1 : -1);
        return there;
    }

    private static bool Bulky(Prim p) =>
        p.Material != Levels.Materials.Unknown && p.Kind is not ("liana" or "cable" or "wire" or "rag" or "pipe" or "duct" or "lamp" or "mine" or "source" or "rebar" or "door" or "door frame");

    /// <summary>Something was moved, opened or blown up.</summary>
    public void Changed() => (_standing, _walk) = (null, null);

    private Vec3[]? _homes;
    private bool[]? _openThen;
    private int _furnishings;

    /// <summary>Remembers the level as generated.</summary>
    public BunkerLevel Keep()
    {
        _homes = new Vec3[Terrain.Prims.Count];
        for (int i = 0; i < _homes.Length; i++) _homes[i] = Terrain.Prims[i].Center;
        _openThen = (bool[])Open.Clone();
        _furnishings = Terrain.Furnishings.Count;
        return this;
    }

    /// <summary>Puts back everything that was opened, blown up or taken: a new run on the same level.</summary>
    public void Restore()
    {
        if (_homes is null) return;
        for (int i = 0; i < _homes.Length; i++)
        {
            Prim p = Terrain.Prims[i];
            if (p.Stood is { } was) (p.Rotation, p.Axis) = (was, p.Type == PrimType.Box ? p.Axis : was * Vec3.UnitZ);
            if (p.Center != _homes[i] || p.Stood is not null) Terrain.MovePrim(i, _homes[i]);
            p.Stood = null;
        }
        if (Terrain.Furnishings.Count > _furnishings) Terrain.Furnishings.RemoveRange(_furnishings, Terrain.Furnishings.Count - _furnishings);
        // (what a run put there is of no other run)
        for (int i = _homes.Length; i < Terrain.Prims.Count; i++) Terrain.MovePrim(i, Terrain.Prims[i].Center with { Z = -12 });
        _openThen!.CopyTo(Open, 0);
        foreach (Vent v in Vents) v.Sealed = false;
        Changed();
    }
}

/// <summary>
/// Procedural bunker: 5x5 grid of rooms, a random maze of L-shaped corridors with a few loops, walls around every
/// carved cell, a ceiling, then furniture, rubble, puddles and pipes. Reference: <c>Terrain.genBunker(seed)</c>.
/// </summary>
/// <summary>Layout options of a generated bunker (not in the reference; the defaults reproduce it exactly).</summary>
/// <param name="Rooms">Rooms per side of the square grid (4 m cells).</param>
/// <param name="Debris">Scales the chance of fallen ceiling slabs and rubble heaps per room (1 = reference).</param>
/// <param name="Pits">Rebar pits to dig (from their own random stream, so the rest of the bunker is the same).</param>
/// <param name="Hazards">Traps and bad places (<see cref="HazardPlanner"/>, their own random stream too).</param>
public sealed record BunkerOptions(int Rooms = 5, double Debris = 1.0, int Pits = 0, int Hazards = 0)
{
    /// <summary>How much furniture, broken concrete, pipework and litter the rooms hold (<see cref="BunkerDresser"/>, its
    /// own random stream; 0 = none, 1 = usual).</summary>
    public double Dressing { get; init; }
    /// <summary>Doors across corridors (<see cref="DoorPlanner"/>).</summary>
    public int Doors { get; init; }
    /// <summary>Things worth carrying out, besides those behind doors (<see cref="SalvagePlanner"/>).</summary>
    public int Salvage { get; init; }
    /// <summary>A second helping of furniture, put in last (<see cref="BunkerDresser.More"/>).</summary>
    public double Extra { get; init; }
    /// <summary>Grilles of the ventilation at most (<see cref="VentPlanner"/>).</summary>
    public int Vents { get; init; }
    /// <summary>Smoke, steam and live water besides the other hazards (<see cref="HazardPlanner.More"/>).</summary>
    public int Air { get; init; }
    /// <summary>How many of the dead are left (<see cref="RemainsPlanner"/>, put in after everything else; 0 = none, 1 = usual).</summary>
    public double Dead { get; init; }
    /// <summary>The outer gate in a wall of the first room (<see cref="GatePlanner"/>).</summary>
    public bool Gate { get; init; }
    /// <summary>A freight lift to the floor below (<see cref="LiftPlanner"/>).</summary>
    public bool Lift { get; init; }
    /// <summary>What an arm works on (<see cref="WorkPlanner"/>, put in last): machines to take apart, bricked-up doorways, and
    /// doors whose circuit has to be put right.</summary>
    public int Machines { get; init; }
    public int Walls { get; init; }
    public int Circuits { get; init; }
    /// <summary>The walls are painted and written on (<see cref="DecorPlanner"/>; only colours).</summary>
    public bool Paint { get; init; }
    /// <summary>How the garrison ended.</summary>
    public Fate Fate { get; init; }
    /// <summary>How far down this is (0 = the top floor): what lies about is better.</summary>
    public int Floor { get; init; }

    /// <summary>Laid out like a real fort (<see cref="FortPlan"/>) instead of the reference's maze. <see cref="Rooms"/> is
    /// then only a measure of how big it is.</summary>
    public bool Fort { get; init; }
    /// <summary>What a fort's floor is mostly for.</summary>
    public FortTheme Theme { get; init; }

    /// <summary>Side of the terrain square [m]: the room grid plus a 2 m margin all round; a fort has thicker walls and
    /// takes more.</summary>
    public double Size => Fort ? Rooms * 5.0 + 6 : Rooms * 4.0 + 4;
}

public static class BunkerGenerator
{
    /// <summary>Wall height [m].</summary>
    public const double WallHeight = 2.4;

    public static BunkerLevel Generate(int seed, double size = 24, double resolution = 0.05) =>
        Generate(seed, new BunkerOptions(), size, resolution);

    public static BunkerLevel Generate(int seed, BunkerOptions options, double? size = null, double resolution = 0.05) =>
        options.Fort ? Fort(seed, options, resolution) : Build(seed, options, size ?? options.Size, resolution);

    /// <summary>A floor of a fort: its plan carved out, walls, wreckage and water, furniture, traps, doors and finds.</summary>
    private static BunkerLevel Fort(int seed, BunkerOptions options, double resolution)
    {
        const double g = 0.25;
        var ter = new Terrain(options.Size, resolution);
        var rng = new Rng(unchecked(seed * 7919 + 13));
        Floor(ter, rng);
        int n = (int)MathUtil.JsRound(ter.Size / g);
        double o = ter.Origin;
        FortPlan plan = FortPlan.Make(new Rng(unchecked(seed * 7919 + 83)), n, options.Theme, options.Floor == 0, options.Lift);
        var open = new bool[n * n];
        void Carve(CellRect r) { for (int j = r.Y0; j < r.Y1; j++) for (int i = r.X0; i < r.X1; i++) open[j * n + i] = true; }
        var rooms = new List<Room>();
        var uses = new List<RoomUse>();
        Room? start = null, lift = null;
        foreach (FortPlan.Space s in plan.Spaces)
        {
            CellRect a = s.Area;
            Carve(a);
            if (s.Passage) continue;
            var rm = new Room(rooms.Count, 0, new Vec2(o + (a.X0 + a.X1) * g / 2, o + (a.Y0 + a.Y1) * g / 2), a.W * g, a.H * g, a.W >= 9 && a.H >= 9 && s.Use != RoomUse.GasLock);
            rooms.Add(rm);
            uses.Add(s.Use);
            if (s == plan.Start) start = rm;
            if (s == plan.LiftHall) lift = rm;
        }
        foreach (CellRect w in plan.Ways) Carve(w);
        Walls(ter, open, n, g);

        var puddles = new List<Puddle>();
        for (int r = 0; r < rooms.Count; r++)
        {
            Room rm = rooms[r];
            // water stands where there were pipes
            double wet = uses[r] is RoomUse.Wash or RoomUse.Plant or RoomUse.Kitchen ? 0.55 : 0.18;
            if (rm == start || rm == lift || !rm.Big || rng.NextDouble() >= wet) continue;
            var p = new Vec2(rm.Center.X + (rng.NextDouble() - 0.5) * (rm.Width - 1.2), rm.Center.Y + (rng.NextDouble() - 0.5) * (rm.Depth - 1.2));
            puddles.Add(Flood(ter, p, 0.35 + rng.NextDouble() * 0.5, 0.3 + rng.NextDouble() * 0.4));
        }
        var pits = DigPits(ter, open, n, g, rooms, start!, options.Pits, seed, lift);
        bool[]? lanes = null;
        if (options.Dressing > 0) lanes = BunkerDresser.Dress(ter, open, n, g, rooms, start!, options.Dressing, options.Debris, seed, uses).Lanes;
        ter.BuildGrid();
        return Finish(ter, open, lanes, n, g, rooms, start!, uses, puddles, pits, options, seed, lift);
    }

    private static void Floor(Terrain ter, Rng rng)
    {
        // concrete with a few millimetres of unevenness
        var nz = new ValueNoise(rng);
        for (int iy = 0; iy < ter.N; iy++)
            for (int ix = 0; ix < ter.N; ix++)
            {
                int k = ter.Index(ix, iy);
                double x = ter.Origin + ix * ter.Resolution, y = ter.Origin + iy * ter.Resolution;
                ter.Heights[k] = (float)(0.01 + (nz.Sample(x * 5, y * 5) - 0.5) * 0.008);
                ter.Materials[k] = Levels.Materials.ConcreteFloor;
            }
    }

    private static Puddle Flood(Terrain ter, Vec2 p, double rx, double ry)
    {
        for (int iy = 0; iy < ter.N; iy++)
            for (int ix = 0; ix < ter.N; ix++)
            {
                double px = ter.Origin + ix * ter.Resolution, py = ter.Origin + iy * ter.Resolution;
                double ex = (px - p.X) / rx, ey = (py - p.Y) / ry, d = ex * ex + ey * ey;
                if (d >= 1) continue;
                int k = ter.Index(ix, iy);
                ter.Heights[k] = (float)(ter.Heights[k] - 0.03 * (1 - d));
                ter.Materials[k] = Levels.Materials.Water;
            }
        return new Puddle(new Vec3(p.X, p.Y, 0.0), rx, ry);
    }

    private static BunkerLevel Build(int seed, BunkerOptions options, double size, double resolution)
    {
        var ter = new Terrain(size, resolution);
        var rng = new Rng(unchecked(seed * 7919 + 13));
        double o = ter.Origin, S = ter.Size;
        Floor(ter, rng);

        // Open space on a 0.25 m grid.
        const double g = 0.25;
        int n = (int)MathUtil.JsRound(S / g);
        var open = new bool[n * n];
        (int I, int J) CellAt(double x, double y) => ((int)Math.Floor((x - o) / g), (int)Math.Floor((y - o) / g));
        void Carve(double x0, double y0, double x1, double y1)
        {
            var (i0, j0) = CellAt(Math.Min(x0, x1), Math.Min(y0, y1));
            var (i1, j1) = CellAt(Math.Max(x0, x1), Math.Max(y0, y1));
            for (int j = Math.Max(1, j0); j <= Math.Min(n - 2, j1); j++)
                for (int i = Math.Max(1, i0); i <= Math.Min(n - 2, i1); i++)
                    open[j * n + i] = true;
        }

        // Rooms on a square grid (5x5 in the reference) of 4 m cells.
        const double C = 4.0;
        int nc = options.Rooms;
        double off = -nc * C / 2;
        double Cen(int a) => off + (a + 0.5) * C;
        var rooms = new List<Room>();
        for (int j = 0; j < nc; j++)
            for (int i = 0; i < nc; i++)
            {
                bool big = rng.NextDouble() < 0.72;
                double w = big ? 1.8 + rng.NextDouble() * 1.7 : 1.1;
                double h = big ? 1.8 + rng.NextDouble() * 1.7 : 1.1;
                double cx = Cen(i) + (rng.NextDouble() - 0.5) * (C - w - 0.4) * 0.5;
                double cy = Cen(j) + (rng.NextDouble() - 0.5) * (C - h - 0.4) * 0.5;
                rooms.Add(new Room(i, j, new Vec2(cx, cy), w, h, big));
                Carve(cx - w / 2, cy - h / 2, cx + w / 2, cy + h / 2);
            }
        Room R(int i, int j) => rooms[j * nc + i];

        // Maze over the room grid (randomised depth-first search), then a few extra links for loops.
        var seen = new bool[nc * nc];
        var edges = new List<((int I, int J) A, (int I, int J) B)>();
        var start = (I: 0, J: (int)Math.Floor(rng.NextDouble() * nc));
        var stack = new List<(int I, int J)> { start };
        seen[start.J * nc + start.I] = true;
        var nb = new List<(int I, int J)>(4);
        while (stack.Count > 0)
        {
            var (ci, cj) = stack[^1];
            nb.Clear();
            foreach (var (a, b) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                int ii = ci + a, jj = cj + b;
                if (ii >= 0 && jj >= 0 && ii < nc && jj < nc && !seen[jj * nc + ii]) nb.Add((ii, jj));
            }
            if (nb.Count == 0)
            {
                stack.RemoveAt(stack.Count - 1);
                continue;
            }
            var next = nb[(int)Math.Floor(rng.NextDouble() * nb.Count)];
            seen[next.J * nc + next.I] = true;
            edges.Add(((ci, cj), next));
            stack.Add(next);
        }
        for (int j = 0; j < nc; j++)
            for (int i = 0; i < nc; i++)
            {
                if (i + 1 < nc && rng.NextDouble() < 0.18) edges.Add(((i, j), (i + 1, j)));
                if (j + 1 < nc && rng.NextDouble() < 0.18) edges.Add(((i, j), (i, j + 1)));
            }
        foreach (var (ea, eb) in edges)
        {
            Room A = R(ea.I, ea.J), B = R(eb.I, eb.J);
            double wd = 0.5 + rng.NextDouble() * 0.3;
            // L-shaped corridor: along x at A's y, then along y at B's x.
            Carve(A.Center.X, A.Center.Y - wd, B.Center.X, A.Center.Y + wd);
            Carve(B.Center.X - wd, A.Center.Y - wd, B.Center.X + wd, B.Center.Y + wd);
        }

        Walls(ter, open, n, g);

        // Furnishing of the dead.
        Vec2 InRoom(Room rm, double m)
        {
            double x = rm.Center.X + (rng.NextDouble() - 0.5) * (rm.Width - 2 * m);
            double y = rm.Center.Y + (rng.NextDouble() - 0.5) * (rm.Depth - 2 * m);
            return new Vec2(x, y);
        }
        Room startRoom = R(start.I, start.J);
        var puddles = new List<Puddle>();
        foreach (Room rm in rooms)
        {
            if (!rm.Big || ReferenceEquals(rm, startRoom)) continue;
            double roll = rng.NextDouble();
            if (roll < 0.35)
            {
                int n2 = 1 + (int)Math.Floor(rng.NextDouble() * 3);
                for (int q = 0; q < n2; q++)
                {
                    Vec2 p = InRoom(rm, 0.45);
                    double sz = 0.35 + rng.NextDouble() * 0.25;
                    ter.AddBox(new(p.X, p.Y, sz / 2), new(sz, sz, sz), Levels.Materials.Wood, "crate", rng.NextDouble() * 3);
                }
            }
            if (rng.NextDouble() < 0.35)
            {
                Vec2 p = InRoom(rm, 0.4);
                ter.AddCylinder(new(p.X, p.Y, 0.44), new(0, 0, 1), 0.29, 0.88, Levels.Materials.RustySteel, "barrel");
                if (rng.NextDouble() < 0.5)
                    ter.AddCylinder(new(p.X + 0.6, p.Y + 0.1, 0.3), new(1, 0.2, 0), 0.29, 0.88, Levels.Materials.PaintedSteel, "barrel");
            }
            if (rng.NextDouble() < 0.3) // a bunk bed frame
            {
                Vec2 p = InRoom(rm, 0.6);
                double yaw = rng.NextDouble() < 0.5 ? 0 : Math.PI / 2;
                ter.AddBox(new(p.X, p.Y, 0.42), new(1.9, 0.8, 0.05), Levels.Materials.PaintedSteel, "bed", yaw);
                ter.AddBox(new(p.X, p.Y, 1.2), new(1.9, 0.8, 0.05), Levels.Materials.PaintedSteel, "bed", yaw);
            }
            if (rng.NextDouble() < 0.3 * options.Debris) // part of the ceiling came down
            {
                Vec2 p = InRoom(rm, 0.5);
                ter.AddBox(new(p.X, p.Y, 0.25), new(1.2, 0.9, 0.12), Levels.Materials.Concrete, "slab", rng.NextDouble() * 3, 0.35, 0.1);
                StampRubble(ter, p.X + 0.4, p.Y - 0.3, 0.45, 0.18, rng);
            }
            if (rng.NextDouble() < 0.4 * options.Debris)
            {
                Vec2 p = InRoom(rm, 0.4);
                double r = 0.3 + rng.NextDouble() * 0.3;
                double height = 0.08 + rng.NextDouble() * 0.12;
                StampRubble(ter, p.X, p.Y, r, height, rng);
            }
            if (rng.NextDouble() < 0.3) // standing water
            {
                Vec2 p = InRoom(rm, 0.6);
                double rx = 0.35 + rng.NextDouble() * 0.4, ry = 0.3 + rng.NextDouble() * 0.3;
                puddles.Add(Flood(ter, p, rx, ry));
            }
            if (rng.NextDouble() < 0.5) // a pipe along the ceiling
            {
                bool alongX = rm.Width > rm.Depth;
                ter.AddCylinder(new(rm.Center.X, rm.Center.Y, 2.1), alongX ? new(1, 0, 0) : new(0, 1, 0),
                    0.05 + rng.NextDouble() * 0.04, (alongX ? rm.Width : rm.Depth) + 2, Levels.Materials.RustySteel, "pipe");
            }
        }

        var pits = DigPits(ter, open, n, g, rooms, startRoom, options.Pits, seed);
        IReadOnlyList<RoomUse> uses = Array.Empty<RoomUse>();
        bool[]? lanes = null; // where nothing stands (null: as open)
        if (options.Dressing > 0) (uses, lanes) = BunkerDresser.Dress(ter, open, n, g, rooms, startRoom, options.Dressing, options.Debris, seed);
        ter.BuildGrid();
        return Finish(ter, open, lanes, n, g, rooms, startRoom, uses, puddles, pits, options, seed, null);
    }

    /// <summary>Traps, doors, the lift and finds, and the level put together.</summary>
    /// <param name="hall">Where the lift belongs (null: anywhere far).</param>
    private static BunkerLevel Finish(Terrain ter, bool[] open, bool[]? lanes, int n, double g, List<Room> rooms, Room startRoom, IReadOnlyList<RoomUse> uses, List<Puddle> puddles, List<Pit> pits,
        BunkerOptions options, int seed, Room? hall)
    {
        var hazards = HazardPlanner.Place(ter, open, n, g, rooms, startRoom, pits, options.Hazards, seed, lanes, hall);
        var (doors, locked) = DoorPlanner.Place(ter, open, lanes, n, g, rooms, startRoom, hazards, options.Doors, seed, hall);
        Vec2? lift = options.Lift ? LiftPlanner.Place(ter, lanes ?? open, rooms, locked, startRoom, new Vec2(startRoom.Center.X, startRoom.Center.Y), hazards, seed, hall) : null;
        List<SalvageItem> salvage = SalvagePlanner.Place(ter, lanes ?? open, rooms, locked, startRoom, options.Salvage, options.Floor, seed);
        // (after the rest and each from its own random stream: what was there before stays where it was)
        List<Vent> vents = VentPlanner.Place(ter, open, n, g, rooms, startRoom, options.Vents, seed);
        HazardPlanner.More(ter, open, n, g, rooms, startRoom, lift, hazards, options.Air, seed);
        Gate? gate = null;
        if (options.Gate)
        {
            ter.BuildGrid();
            gate = GatePlanner.Place(ter, open, n, g, startRoom, seed);
        }
        if (options.Extra > 0)
        {
            var free = new List<(Vec2, double)> { (new Vec2(startRoom.Center.X, startRoom.Center.Y), 1.3) };
            if (gate is not null) foreach (double side in new[] { -0.75, 0, 0.75 }) free.Add((gate.From(side, 0.1), 0.6));
            foreach (Door d in doors) free.Add((new Vec2(d.At.X, d.At.Y), 1.05));
            foreach (Vent v in vents) free.Add((v.At, 0.35));
            foreach (SalvageItem s in salvage) free.Add((new Vec2(s.At.X, s.At.Y), 0.3));
            if (lift is Vec2 pad) free.Add((pad, 1.4));
            foreach (Hazard h in hazards)
            {
                double r = h.Kind is HazardKind.Tripwire or HazardKind.Barricade ? 0.8 : h.Kind is HazardKind.Oil or HazardKind.LiveWater ? h.Radius : 0.5;
                for (int i = 0; i <= 3; i++) free.Add((new Vec2(h.At.X + (h.To.X - h.At.X) * i / 3, h.At.Y + (h.To.Y - h.At.Y) * i / 3), r));
            }
            BunkerDresser.More(ter, open, n, g, rooms, startRoom, uses, options.Extra, free, seed);
            ter.BuildGrid();
            if (options.Fate != Fate.None)
            {
                BunkerDresser.More(ter, open, n, g, rooms, startRoom, uses, options.Extra, free, seed, options.Fate);
                ter.BuildGrid();
            }
        }
        var spawn = new Vec2(startRoom.Center.X + 0.3, startRoom.Center.Y);
        var baseXy = new Vec2(startRoom.Center.X - startRoom.Width / 2 + 0.3, startRoom.Center.Y - startRoom.Depth / 2 + 0.3);
        if (gate is not null) (spawn, baseXy) = (gate.From(0, 1.8), gate.From(0, 0.3));
        IReadOnlyList<Remains> dead = Array.Empty<Remains>();
        if (options.Dead > 0)
        {
            var free = new List<(Vec2, double)> { (spawn, 0.65) };
            foreach (Door d in doors) free.Add((new Vec2(d.At.X, d.At.Y), 1.0));
            foreach (SalvageItem s in salvage) free.Add((new Vec2(s.At.X, s.At.Y), 0.2));
            if (lift is Vec2 pad) free.Add((pad, 1.0));
            if (gate is not null) free.Add((baseXy, 0.3));
            dead = RemainsPlanner.Lay(ter, BunkerDresser.Look(ter, open, n, g, rooms, startRoom, free, seed), rooms, startRoom, uses, locked, gate, options.Floor, options.Dead, seed, options.Fate);
        }
        var clear = new List<(Vec2, double)> { (spawn, 1.0) };
        if (gate is not null) foreach (double side in new[] { -0.75, 0, 0.75 }) clear.Add((gate.From(side, 0.1), 0.6));
        foreach (Door d in doors) clear.Add((new Vec2(d.At.X, d.At.Y), 1.05));
        foreach (SalvageItem s in salvage) clear.Add((new Vec2(s.At.X, s.At.Y), 0.35));
        foreach (Remains r in dead) foreach (Vec3 p in r.Points) clear.Add((new Vec2(p.X, p.Y), 0.25));
        if (lift is Vec2 plate) clear.Add((plate, 1.4));
        foreach (Hazard h in hazards) for (int i = 0; i <= 3; i++) clear.Add((new Vec2(h.At.X + (h.To.X - h.At.X) * i / 3, h.At.Y + (h.To.Y - h.At.Y) * i / 3), 0.6));
        List<Work.WorkSpec> works = WorkPlanner.Place(ter, open, n, g, rooms, startRoom, doors, salvage, clear, options, seed);
        if (options.Paint) ter.Decor = DecorPlanner.Paint(ter, open, n, g, rooms, startRoom, uses, gate, lift, doors, dead, options.Fate, options.Floor, seed);
        return new BunkerLevel
        {
            Works = works, Remains = dead, Gate = gate,
            Seed = seed, Terrain = ter, Open = open, OpenN = n, OpenCell = g, Rooms = rooms,
            StartRoom = rooms.IndexOf(startRoom), Spawn = spawn, Base = baseXy, Puddles = puddles, Pits = pits, Hazards = hazards, Uses = uses,
            Lift = lift, Doors = doors, Vents = vents, Salvage = salvage, Sealed = locked,
            Labels = new[] { new LevelLabel("way in", new Vec3(baseXy.X, baseXy.Y, 1.4)) },
        }.Keep();
    }

    /// <summary>Every closed cell touching open space is wall, merged into boxes (row runs extended downwards); a ceiling
    /// over everything.</summary>
    private static void Walls(Terrain ter, bool[] open, int n, double g)
    {
        double o = ter.Origin, S = ter.Size;
        var wall = new bool[n * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                if (open[j * n + i]) continue;
                bool touch = false;
                for (int b = -1; b <= 1 && !touch; b++)
                    for (int a = -1; a <= 1; a++)
                    {
                        int ii = i + a, jj = j + b;
                        if (ii >= 0 && jj >= 0 && ii < n && jj < n && open[jj * n + ii]) { touch = true; break; }
                    }
                wall[j * n + i] = touch;
            }
        var used = new bool[n * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                if (!wall[j * n + i] || used[j * n + i]) continue;
                int i1 = i;
                while (i1 + 1 < n && wall[j * n + i1 + 1] && !used[j * n + i1 + 1]) i1++;
                int j1 = j;
                while (true)
                {
                    int jj = j1 + 1;
                    if (jj >= n) break;
                    bool ok = true;
                    for (int a = i; a <= i1; a++)
                        if (!wall[jj * n + a] || used[jj * n + a]) { ok = false; break; }
                    if (!ok) break;
                    j1 = jj;
                }
                for (int b = j; b <= j1; b++)
                    for (int a = i; a <= i1; a++)
                        used[b * n + a] = true;
                ter.AddAabb(o + i * g, o + j * g, 0, o + (i1 + 1) * g, o + (j1 + 1) * g, WallHeight, Levels.Materials.Concrete, "wall");
            }
        ter.AddAabb(o, o, WallHeight, o + S, o + S, WallHeight + 0.25, Levels.Materials.Concrete, "ceiling");
    }

    /// <summary>
    /// Rebar pits (new, not in the reference): a 0.5-0.7 m deep hole of 0.9-1.5 m in a room other than the start, with
    /// bent reinforcing bars standing up from the bottom to about the floor and a few lying across. The cells over
    /// the hole are taken out of the open-space grid (the Thing walks round it, the cabinet is never put on it).
    /// </summary>
    private static List<Pit> DigPits(Terrain ter, bool[] open, int n, double g, List<Room> rooms, Room start, int count, int seed, Room? keep = null)
    {
        var pits = new List<Pit>();
        if (count <= 0) return pits;
        var rng = new Rng(seed * 7919 + 17);
        double res = ter.Resolution, o = ter.Origin;
        for (int tries = 0; pits.Count < count && tries < count * 30; tries++)
        {
            Room rm = rooms[(int)Math.Floor(rng.NextDouble() * rooms.Count)];
            if (rm == start || rm == keep || rm.Width < 2.2 || rm.Depth < 2.2) continue;
            double hx = 0.45 + rng.NextDouble() * 0.3, hy = 0.45 + rng.NextDouble() * 0.3, depth = 0.5 + rng.NextDouble() * 0.2;
            var c = new Vec2(rm.Center.X + (rng.NextDouble() - 0.5) * (rm.Width - 2 * hx - 0.8),
                             rm.Center.Y + (rng.NextDouble() - 0.5) * (rm.Depth - 2 * hy - 0.8));
            var pit = new Pit(c, hx, hy, depth);
            bool clash = false;
            foreach (Pit q in pits) clash |= q.Contains(c.X, c.Y, hx + hy + 0.5);
            if (clash) continue;
            for (int iy = 0; iy < ter.N; iy++)
                for (int ix = 0; ix < ter.N; ix++)
                {
                    double px = o + ix * res, py = o + iy * res;
                    if (!pit.Contains(px, py)) continue;
                    int k = ter.Index(ix, iy);
                    ter.Heights[k] = (float)-depth;
                    ter.Materials[k] = Levels.Materials.DarkRock;
                }
            int bars = 7 + (int)(rng.NextDouble() * 6);
            for (int b = 0; b < bars; b++)
            {
                double bx = c.X + (rng.NextDouble() - 0.5) * 2 * (hx - 0.05), by = c.Y + (rng.NextDouble() - 0.5) * 2 * (hy - 0.05);
                var axis = new Vec3((rng.NextDouble() - 0.5) * 0.7, (rng.NextDouble() - 0.5) * 0.7, 1).Normalized();
                double len = depth + 0.05 + rng.NextDouble() * 0.15;
                ter.AddCylinder(new Vec3(bx, by, -depth) + axis * (len / 2), axis, 0.006, len, Levels.Materials.RustySteel, "rebar");
            }
            for (int b = 0; b < 3; b++) // bars lying across, a little below the rim
            {
                bool alongX = rng.NextDouble() < 0.5;
                double z = -0.1 - rng.NextDouble() * 0.25, off = (rng.NextDouble() - 0.5) * 2 * ((alongX ? hy : hx) - 0.1);
                Vec3 at = alongX ? new Vec3(c.X, c.Y + off, z) : new Vec3(c.X + off, c.Y, z);
                ter.AddCylinder(at, alongX ? new Vec3(1, 0, 0) : new Vec3(0, 1, 0), 0.006, 2 * (alongX ? hx : hy) + 0.2, Levels.Materials.RustySteel, "rebar");
            }
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                    if (pit.Contains(o + (i + 0.5) * g, o + (j + 0.5) * g, g / 2)) open[j * n + i] = false;
            pits.Add(pit);
        }
        return pits;
    }

    /// <summary>Raises a bump of gravel/rock in the heightfield. Reference: <c>Terrain.stampRubble</c>.</summary>
    public static void StampRubble(Terrain ter, double cx, double cy, double r, double height, Rng rng)
    {
        int N = ter.N;
        double res = ter.Resolution, o = ter.Origin;
        float[] hf = ter.Heights;
        int iy0 = Math.Max(0, (int)Math.Floor((cy - r - o) / res)), iy1 = Math.Min(N - 1, (int)Math.Ceiling((cy + r - o) / res));
        int ix0 = Math.Max(0, (int)Math.Floor((cx - r - o) / res)), ix1 = Math.Min(N - 1, (int)Math.Ceiling((cx + r - o) / res));
        for (int iy = iy0; iy <= iy1; iy++)
            for (int ix = ix0; ix <= ix1; ix++)
            {
                double dx = o + ix * res - cx, dy = o + iy * res - cy, d = MathUtil.Hypot(dx, dy) / r;
                if (d >= 1) continue;
                int k = ter.Index(ix, iy);
                hf[k] = (float)Math.Max(hf[k], 0.01 + height * (1 - d * d) * (0.75 + 0.5 * rng.NextDouble()));
                ter.Materials[k] = (byte)(rng.NextDouble() < 0.5 ? Levels.Materials.Gravel : Levels.Materials.DarkRock);
            }
    }
}
