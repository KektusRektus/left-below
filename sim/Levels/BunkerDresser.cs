using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

/// <summary>
/// Furnishes and wrecks a finished bunker (not in the reference): every room gets a use and the furniture that goes with
/// it, pipes, ducts, lamps and loose cables overhead, parts of the ceiling and walls that came down, and small stones
/// along the walls. Its own random stream, so the layout stays the one the seed always gave.
/// <para>Nothing closes a way: before a thing is put down, the floor plan is flooded from the entry with a unit half a
/// metre wide and with one 0.38 m wide, and every room each could reach before it must still reach.</para>
/// </summary>
public sealed class BunkerDresser
{
    /// <summary>Width that stays passable [m].</summary>
    public const double Lane = 0.52;
    private const double Q = 0.125;

    private readonly Terrain _ter;
    private readonly bool[] _open;
    private readonly int _n, _m;
    private readonly double _g;
    private readonly IReadOnlyList<Room> _rooms;
    private readonly Room _start;
    private readonly Rng _rng;
    // on a grid of Q: something stands here; closer than half a lane to something
    private readonly bool[] _solid;
    private bool[] _tight, _narrow;
    private readonly List<(int I, int J)> _disc = new(), _small = new();
    // per room: the cell nearest its middle each unit gets to (-1: none)
    private readonly int[] _reachable, _squeezed;
    private int _reached;
    // cells each unit gets to
    private bool[] _seen = Array.Empty<bool>(), _slim = Array.Empty<bool>();

    private BunkerDresser(Terrain ter, bool[] open, int n, double g, IReadOnlyList<Room> rooms, Room start, int seed, int stream = 41)
    {
        (_ter, _open, _n, _g, _rooms, _start) = (ter, open, n, g, rooms, start);
        _rng = new Rng(unchecked(seed * 7919 + stream));
        _m = (int)Math.Round(n * g / Q);
        _solid = new bool[_m * _m];
        _tight = new bool[_m * _m];
        _narrow = new bool[_m * _m];
        int r = (int)Math.Ceiling(Lane / 2 / Q);
        for (int j = -r; j <= r; j++)
            for (int i = -r; i <= r; i++)
                if (MathUtil.Hypot(i, j) * Q <= Lane / 2) _disc.Add((i, j));
        for (int j = -1; j <= 1; j++) for (int i = -1; i <= 1; i++) _small.Add((i, j));
        _reachable = new int[rooms.Count];
        _squeezed = new int[rooms.Count];
    }

    /// <returns>What each room was for, and where a unit 0.38 m wide can stand (a finer grid than the open cells).</returns>
    public static (IReadOnlyList<RoomUse> Uses, bool[] Lanes) Dress(Terrain ter, bool[] open, int n, double g, IReadOnlyList<Room> rooms, Room start, double amount, double debris, int seed, IReadOnlyList<RoomUse>? given = null)
    {
        var d = new BunkerDresser(ter, open, n, g, rooms, start, seed);
        IReadOnlyList<RoomUse> uses = d.Run(amount, debris, given);
        var lanes = new bool[d._narrow.Length];
        for (int k = 0; k < lanes.Length; k++) lanes[k] = !d._narrow[k];
        return (uses, lanes);
    }

    /// <summary>A second helping of furniture for a level that is otherwise finished: what is there stays where it is, and
    /// the ways that were open stay open.</summary>
    /// <param name="amount">1 = about four more pieces in a room of 7 m².</param>
    /// <param name="free">Places where nothing may stand: middle and radius.</param>
    /// <param name="fate">Instead of that: what was carried in towards the end.</param>
    public static void More(Terrain ter, bool[] open, int n, double g, IReadOnlyList<Room> rooms, Room start, IReadOnlyList<RoomUse> uses, double amount, IReadOnlyList<(Vec2 At, double Radius)> free, int seed, Fate fate = Fate.None)
    {
        if (amount <= 0 || uses.Count == 0) return;
        var d = new BunkerDresser(ter, open, n, g, rooms, start, seed, fate == Fate.None ? 53 : 71) { _free = free };
        d.Survey();
        d._stands = new bool[d._solid.Length];
        foreach (Prim p in ter.Prims) if (p.Kind is not ("wall" or "ceiling" or "door"))
        {
            d.Stands(p);
            if (p.Kind is not ("door frame" or "pipe" or "duct" or "cable" or "wire" or "lamp" or "rubble" or "slab" or "rebar" or "clutter" or "paper" or "salvage")) d._pieces.Add(p);
        }
        for (int i = 0; i < rooms.Count; i++)
        {
            Room rm = rooms[i];
            if (!rm.Big || ReferenceEquals(rm, start) && uses[i] != RoomUse.Entrance) continue;
            if (fate != Fate.None)
            {
                foreach (FurnitureKind k in Furniture.Left(fate, uses[i])) if (d._rng.NextDouble() < 0.8 * amount) d.Put(rm, k);
                continue;
            }
            FurnitureKind[] kinds = Furniture.MoreOf(uses[i]);
            int want = (int)Math.Round((3 + 3 * d._rng.NextDouble()) * amount * Math.Min(2, rm.Width * rm.Depth / 7)), first = (int)(2 * d._rng.NextDouble());
            for (int k = 0; k < want; k++) d.Put(rm, kinds[(first + k) % kinds.Length]);
        }
    }

    /// <summary>Where anything stands or spans at any height a piece of furniture has: a unit goes under a bunk, a cupboard
    /// does not (null: only what is in a unit's way counts).</summary>
    private bool[]? _stands;

    /// <summary>The furniture put in so far.</summary>
    private readonly List<Prim> _pieces = new();

    /// <summary>Whether what was built from shape <paramref name="first"/> on stands through another piece (a chair pushed under a
    /// table does not).</summary>
    private bool Through(int first)
    {
        for (int k = first; k < _ter.Prims.Count; k++)
        {
            Prim p = _ter.Prims[k];
            Aabb a = p.Bounds;
            foreach (Prim q in _pieces)
            {
                Aabb b = q.Bounds;
                if (a.X0 > b.X1 || a.X1 < b.X0 || a.Y0 > b.Y1 || a.Y1 < b.Y0 || a.Z0 > b.Z1 || a.Z1 < b.Z0) continue;
                if (Pokes(p, q) || Pokes(q, p)) return true;
            }
        }
        return false;
    }

    /// <summary>Some of <paramref name="p"/>, its very edges aside, is inside <paramref name="q"/>.</summary>
    private static bool Pokes(Prim p, Prim q)
    {
        Vec3 h = p.HalfExtents;
        Vec3 x = p.Rotation * Vec3.UnitX, y = p.Rotation * Vec3.UnitY, z = p.Rotation * Vec3.UnitZ;
        if (p.Type != PrimType.Box)
        {
            z = p.Axis;
            x = (Math.Abs(z.X) < 0.8 ? Vec3.UnitX - z * z.X : Vec3.UnitY - z * z.Y).Normalized();
            y = Vec3.Cross(z, x);
            h = new Vec3(0.7 * p.Radius, 0.7 * p.Radius, p.HalfLength);
        }
        int nx = Steps(h.X), ny = Steps(h.Y), nz = Steps(h.Z);
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < ny; j++)
                for (int k = 0; k < nz; k++)
                    if (Terrain.Inside(p.Center + x * At(i, nx, h.X) + y * At(j, ny, h.Y) + z * At(k, nz, h.Z), q)) return true;
        return false;
        static int Steps(double half) => half < 0.03 ? 1 : Math.Min(24, 2 + (int)(half / 0.04));
        static double At(int i, int n, double half) => n == 1 ? 0 : (2.0 * i / (n - 1) - 1) * (half - 0.012);
    }

    private void Stands(Prim p)
    {
        Aabb b = p.Bounds;
        if (p.Porous || b.Z0 > 1.7 || b.Z1 < 0.10) return;
        int Clamp(double v) => Math.Clamp((int)Math.Floor((v - _ter.Origin) / Q), 0, _m - 1);
        for (int j = Clamp(b.Y0); j <= Clamp(b.Y1); j++)
            for (int i = Clamp(b.X0); i <= Clamp(b.X1); i++)
                for (int k = 1; k < 6 && !_stands![j * _m + i]; k++)
                    _stands[j * _m + i] = Terrain.Inside(new Vec3(_ter.Origin + (i + 0.5) * Q, _ter.Origin + (j + 0.5) * Q, b.Z0 + (b.Z1 - b.Z0) * k / 6), p);
    }

    /// <summary>For something that is put into a finished level afterwards: knows what stands where.</summary>
    internal static BunkerDresser Look(Terrain ter, bool[] open, int n, double g, IReadOnlyList<Room> rooms, Room start, IReadOnlyList<(Vec2 At, double Radius)> free, int seed)
    {
        var d = new BunkerDresser(ter, open, n, g, rooms, start, seed, 53) { _free = free };
        d.Survey();
        return d;
    }

    /// <summary>Floor one can be on.</summary>
    internal bool Open(Vec2 p)
    {
        int i = (int)((p.X - _ter.Origin) / _g), j = (int)((p.Y - _ter.Origin) / _g);
        return i >= 0 && j >= 0 && i < _n && j < _n && _open[j * _n + i];
    }

    /// <summary>A place at a wall of a room for something that stands, with room before it to work on it; it counts as there then.</summary>
    /// <param name="before">So much floor is free before its front [m].</param>
    /// <returns>The middle of its back on the wall, and how it is turned (y points into the room).</returns>
    internal (Vec2 Back, double Yaw)? Spot(Room rm, double width, double depth, double before, double height, Rng rng)
    {
        for (int tries = 0; tries < 10; tries++)
        {
            int side = (int)(4 * rng.NextDouble());
            Vec2 inward = side switch { 0 => new(0, 1), 1 => new(0, -1), 2 => new(1, 0), _ => new(-1, 0) };
            double along = (rng.NextDouble() - 0.5) * Math.Max(0, (side < 2 ? rm.Width : rm.Depth) - width - 0.1);
            var back = new Vec2(rm.Center.X + (side < 2 ? along : -inward.X * rm.Width / 2), rm.Center.Y + (side < 2 ? -inward.Y * rm.Depth / 2 : along));
            double yaw = Math.Atan2(-inward.X, inward.Y);
            var across = new Vec2(inward.Y, -inward.X);
            bool free = true;
            for (double u = -width / 2; u <= width / 2 + 0.01 && free; u += width / 8)
            {
                Vec2 wall = back + across * u - inward * 0.05;
                free &= _ter.SolidAt(new Vec3(wall.X, wall.Y, 0.3));
                for (double v = 0.03; v < depth + before && free; v += 0.07)
                {
                    Vec2 p = back + across * u + inward * v;
                    free &= Open(p) && Math.Abs(_ter.Height(p.X, p.Y)) < 0.03;
                    for (double z = 0.05; z < (v < depth + 0.05 ? height + 0.1 : 0.45) && free; z += 0.12) free &= !_ter.SolidAt(new Vec3(p.X, p.Y, z));
                }
            }
            if (!free) continue;
            Vec2 c = back + inward * (depth / 2);
            var cells = new List<int>();
            if (!Stamp(null, c.X, c.Y, width / 2, depth / 2 - 0.04, yaw, cells) || !Claim(cells)) continue;
            return (back, yaw);
        }
        return null;
    }

    /// <summary>Whether something that lies there (lines with a thickness) leaves every way open; if so, it counts as there.</summary>
    internal bool Leaves(IEnumerable<(Vec3 A, Vec3 B, double Radius)> lines)
    {
        var cells = new SortedSet<int>();
        foreach (var (a, b, r) in lines)
        {
            int steps = Math.Max(1, (int)Math.Ceiling((b - a).Length / Q));
            for (int s = 0; s <= steps; s++)
            {
                Vec3 p = a + (b - a) * (s / (double)steps);
                if (p.Z - r > 0.40) continue;
                int i0 = (int)Math.Floor((p.X - r - _ter.Origin) / Q), i1 = (int)Math.Floor((p.X + r - _ter.Origin) / Q), j0 = (int)Math.Floor((p.Y - r - _ter.Origin) / Q), j1 = (int)Math.Floor((p.Y + r - _ter.Origin) / Q);
                for (int j = Math.Max(0, j0); j <= Math.Min(_m - 1, j1); j++)
                    for (int i = Math.Max(0, i0); i <= Math.Min(_m - 1, i1); i++)
                        if (MathUtil.Hypot(_ter.Origin + (i + 0.5) * Q - p.X, _ter.Origin + (j + 0.5) * Q - p.Y) < r + 0.3 * Q && !_solid[j * _m + i]) cells.Add(j * _m + i);
            }
        }
        return Claim(new List<int>(cells), start: 0.45);
    }

    private IReadOnlyList<(Vec2 At, double Radius)> _free = Array.Empty<(Vec2, double)>();

    private IReadOnlyList<RoomUse> Run(double amount, double debris, IReadOnlyList<RoomUse>? given)
    {
        Survey();

        // uses: spread over the bunker, none missing in a big one
        RoomUse[] all = { RoomUse.Barracks, RoomUse.Office, RoomUse.Plant, RoomUse.Store, RoomUse.Control, RoomUse.Wash };
        for (int i = all.Length - 1; i > 0; i--)
        {
            int j = (int)(_rng.NextDouble() * (i + 1));
            (all[i], all[j]) = (all[j], all[i]);
        }
        var uses = new RoomUse[_rooms.Count];
        int next = 0;
        for (int i = 0; i < uses.Length; i++) uses[i] = given is not null ? given[i] : _rooms[i].Big ? all[next++ % all.Length] : RoomUse.Store;

        for (int i = 0; i < uses.Length; i++)
        {
            Room rm = _rooms[i];
            if (!rm.Big || ReferenceEquals(rm, _start) || uses[i] == RoomUse.Lift) continue;
            // the wreckage first: furniture then stands where there is still room for it
            if (_rng.NextDouble() < 0.40 * debris) CeilingFall(rm);
            if (_rng.NextDouble() < 0.45 * debris) WallFall(rm, uses[i]);
            FurnitureKind[] kinds = Furniture.Of(uses[i]);
            int want = (int)Math.Round((2.5 + 3.5 * _rng.NextDouble()) * amount * Math.Min(given is null ? 1.3 : 2.6, rm.Width * rm.Depth / 7));
            for (int k = 0; k < want; k++) Put(rm, kinds[k % kinds.Length]);
            Room here = rm;
            Try(() => Overhead(here));
        }
        Corridors(debris);
        Litter((int)(6 * _rooms.Count * amount * Math.Min(2, 0.5 + 0.5 * debris)));
        return uses;
    }

    /// <summary>What stands where now, and how far each unit gets. (A door counts as open: what is behind it is furnished
    /// too, and has to stay passable.)</summary>
    private void Survey()
    {
        _ter.BuildGrid(); // bounds of what is there already (the caller builds it again when all is in)
        for (int k = 0; k < _solid.Length; k++)
        {
            double x = _ter.Origin + (k % _m + 0.5) * Q, y = _ter.Origin + (k / _m + 0.5) * Q;
            _solid[k] = _ter.Height(x, y) < -0.10 || !Free(x, y, 0) && _ter.SolidAt(new Vec3(x, y, 1.2)); // a pit, a wall
        }
        var there = new HashSet<int>();
        foreach (Prim p in _ter.Prims) if (p.Kind is not ("wall" or "ceiling" or "door")) Footprint(p, there);
        foreach (int k in there) _solid[k] = true;
        for (int k = 0; k < _solid.Length; k++) _solid[k] |= High(k);
        _tight = Widen(_solid, _disc);
        _narrow = Widen(_solid, _small);
        Flood(_narrow, out bool[] slim);
        _reached = Flood(_tight, out bool[] seen);
        (_seen, _slim) = (seen, slim);
        for (int i = 0; i < _rooms.Count; i++) (_reachable[i], _squeezed[i]) = (Nearest(seen, _rooms[i]), Nearest(slim, _rooms[i]));
    }

    // ---------------------------------------------------------------- the floor plan

    private int Cell(Vec2 p) => (int)Math.Floor((p.Y - _ter.Origin) / Q) * _m + (int)Math.Floor((p.X - _ter.Origin) / Q);

    private int Nearest(bool[] seen, Room rm)
    {
        int best = -1, c = Cell(rm.Center), w = (int)(Math.Max(rm.Width, rm.Depth) / 2 / Q);
        double bd = 1e9;
        for (int b = -w; b <= w; b++)
            for (int a = -w; a <= w; a++)
            {
                int k = c + b * _m + a;
                double d = a * a + b * b;
                if (k < 0 || k >= seen.Length || !seen[k] || d >= bd || Math.Abs(a) * Q > 0.40 * rm.Width || Math.Abs(b) * Q > 0.40 * rm.Depth) continue;
                bd = d;
                best = k;
            }
        return best;
    }

    /// <summary>Marks the cells under a turned rectangle (half sizes <paramref name="hx"/>, <paramref name="hy"/>); false if one was marked already.</summary>
    private bool Stamp(bool[]? map, double cx, double cy, double hx, double hy, double yaw, List<int>? cells = null)
    {
        bool free = true;
        double c = Math.Cos(yaw), s = Math.Sin(yaw), r = MathUtil.Hypot(hx, hy) + Q;
        int i0 = Math.Max(0, (int)Math.Floor((cx - r - _ter.Origin) / Q)), i1 = Math.Min(_m - 1, (int)Math.Floor((cx + r - _ter.Origin) / Q));
        int j0 = Math.Max(0, (int)Math.Floor((cy - r - _ter.Origin) / Q)), j1 = Math.Min(_m - 1, (int)Math.Floor((cy + r - _ter.Origin) / Q));
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                double dx = _ter.Origin + (i + 0.5) * Q - cx, dy = _ter.Origin + (j + 0.5) * Q - cy;
                if (Math.Abs(c * dx + s * dy) > hx + 0.25 * Q || Math.Abs(-s * dx + c * dy) > hy + 0.25 * Q) continue;
                free &= !_solid[j * _m + i];
                if (map is not null) map[j * _m + i] = true;
                cells?.Add(j * _m + i);
            }
        return free;
    }

    private void Widen(bool[] tight, int cell, List<(int I, int J)> disc)
    {
        int ci = cell % _m, cj = cell / _m;
        foreach (var (a, b) in disc)
        {
            int i = ci + a, j = cj + b;
            if (i >= 0 && j >= 0 && i < _m && j < _m) tight[j * _m + i] = true;
        }
    }

    private bool[] Widen(bool[] solid, List<(int I, int J)> disc)
    {
        var t = new bool[solid.Length];
        for (int k = 0; k < solid.Length; k++) if (solid[k]) Widen(t, k, disc);
        return t;
    }

    private int Flood(bool[] tight, out bool[] seen)
    {
        seen = new bool[tight.Length];
        var q = new Queue<int>();
        int a = Cell(_start.Center), count = 0;
        seen[a] = true;
        q.Enqueue(a);
        while (q.Count > 0)
        {
            int c = q.Dequeue();
            count++;
            for (int d = 0; d < 4; d++)
            {
                int k = c + d switch { 0 => 1, 1 => -1, 2 => _m, _ => -_m };
                if (k < 0 || k >= tight.Length || seen[k] || tight[k]) continue;
                seen[k] = true;
                q.Enqueue(k);
            }
        }
        return count;
    }

    /// <summary>Takes the cells if every way stays open.</summary>
    /// <param name="start">So much stays free round the middle of the first room [m].</param>
    private bool Claim(List<int> cells, bool take = true, double start = 1.3)
    {
        foreach (int k in cells)
        {
            double x = _ter.Origin + (k % _m + 0.5) * Q, y = _ter.Origin + (k / _m + 0.5) * Q;
            if (MathUtil.Hypot(x - _start.Center.X, y - _start.Center.Y) < start) return false;
            foreach (Room r in _rooms) if (MathUtil.Hypot(x - r.Center.X, y - r.Center.Y) < 0.40) return false; // the middle stays free
            foreach (var (at, radius) in _free) if (MathUtil.Hypot(x - at.X, y - at.Y) < radius) return false;
        }
        if (cells.Count == 0) return true;
        var tight = (bool[])_tight.Clone();
        var narrow = (bool[])_narrow.Clone();
        foreach (int k in cells) { Widen(tight, k, _disc); Widen(narrow, k, _small); }
        // most things leave every way round them open: seen from close by, without flooding the whole plan
        bool here = Around(cells, _tight, tight, _seen, out int lost), there = Around(cells, _narrow, narrow, _slim, out _);
        for (int i = 0; i < _rooms.Count && here; i++) here &= _reachable[i] < 0 || !tight[_reachable[i]];
        for (int i = 0; i < _rooms.Count && there; i++) there &= _squeezed[i] < 0 || !narrow[_squeezed[i]];
        if (here && there)
        {
            if (!take) return true;
            for (int k = 0; k < tight.Length; k++) { _seen[k] &= !tight[k]; _slim[k] &= !narrow[k]; }
            Take(cells, tight, narrow, _reached - lost);
            return true;
        }
        int closed = 0;
        for (int k = 0; k < tight.Length; k++) if (tight[k] && !_tight[k]) closed++;
        int reached = Flood(tight, out bool[] seen);
        for (int i = 0; i < _rooms.Count; i++) if (_reachable[i] >= 0 && !seen[_reachable[i]]) return false;
        if (reached < _reached - closed - 20) return false; // cuts off a corner of a room
        Flood(narrow, out bool[] slim);
        for (int i = 0; i < _rooms.Count; i++) if (_squeezed[i] >= 0 && !slim[_squeezed[i]]) return false;
        if (!take) return true;
        (_seen, _slim) = (seen, slim);
        Take(cells, tight, narrow, reached);
        return true;
    }

    private void Take(List<int> cells, bool[] tight, bool[] narrow, int reached)
    {
        _narrow = narrow;
        _tight = tight;
        _reached = reached;
        foreach (int k in cells) _solid[k] = true;
    }

    /// <summary>Whether everything that was reached near <paramref name="cells"/> and is still free hangs together within
    /// 2 m of them: then whatever was reached before still is.</summary>
    /// <param name="lost">Reached cells that are closed now.</param>
    private bool Around(List<int> cells, bool[] before, bool[] after, bool[] seen, out int lost)
    {
        int i0 = _m, i1 = 0, j0 = _m, j1 = 0;
        foreach (int k in cells) { i0 = Math.Min(i0, k % _m); i1 = Math.Max(i1, k % _m); j0 = Math.Min(j0, k / _m); j1 = Math.Max(j1, k / _m); }
        int far = (int)(2 / Q);
        (i0, j0, i1, j1) = (Math.Max(0, i0 - far), Math.Max(0, j0 - far), Math.Min(_m - 1, i1 + far), Math.Min(_m - 1, j1 + far));
        int w = i1 - i0 + 1, h = j1 - j0 + 1, first = -1, free = 0;
        lost = 0;
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                int k = j * _m + i;
                if (!seen[k]) continue;
                if (after[k]) { lost++; continue; }
                free++;
                first = k;
            }
        if (lost == 0) return true;
        if (free == 0) return false;
        var got = new bool[w * h];
        var q = new Queue<int>();
        got[(first / _m - j0) * w + first % _m - i0] = true;
        q.Enqueue(first);
        int count = 0;
        while (q.Count > 0)
        {
            int c = q.Dequeue(), ci = c % _m, cj = c / _m;
            count++;
            for (int d = 0; d < 4; d++)
            {
                int i = ci + d switch { 0 => 1, 1 => -1, _ => 0 }, j = cj + d switch { 2 => 1, 3 => -1, _ => 0 };
                if (i < i0 || j < j0 || i > i1 || j > j1 || after[j * _m + i] || got[(j - j0) * w + i - i0]) continue;
                got[(j - j0) * w + i - i0] = true;
                q.Enqueue(j * _m + i);
            }
        }
        return count == free;
    }

    /// <summary>Builds something and keeps it only if every way stays open round what really stands there now.</summary>
    /// <returns>The cells it takes; null: taken back.</returns>
    /// <param name="ground">It changes the floor itself.</param>
    private List<int>? Try(Action build, bool ground = false)
    {
        int before = _ter.Prims.Count;
        float[]? heights = ground ? (float[])_ter.Heights.Clone() : null;
        byte[]? floor = ground ? (byte[])_ter.Materials.Clone() : null;
        build();
        var cells = new HashSet<int>();
        for (int k = before; k < _ter.Prims.Count; k++) Footprint(_ter.Prims[k], cells);
        if (ground) for (int k = 0; k < _solid.Length; k++) if (!_solid[k] && High(k)) cells.Add(k);
        cells.RemoveWhere(k => _solid[k]);
        var list = new List<int>(cells);
        list.Sort();
        if (Claim(list)) return list;
        _ter.TakeBack(before);
        heights?.CopyTo(_ter.Heights, 0);
        floor?.CopyTo(_ter.Materials, 0);
        return null;
    }

    private bool High(int k) => _ter.Height(_ter.Origin + (k % _m + 0.5) * Q, _ter.Origin + (k / _m + 0.5) * Q) > 0.10;

    /// <summary>Cells where <paramref name="p"/> is in the way of a unit up to 0.4 m tall.</summary>
    private void Footprint(Prim p, HashSet<int> cells)
    {
        Aabb b = p.Bounds;
        if (p.Porous || b.Z0 > 0.40 || b.Z1 < 0.10) return;
        int Clamp(double v) => Math.Clamp((int)Math.Floor((v - _ter.Origin) / Q), 0, _m - 1);
        cells.Add(Clamp((b.Y0 + b.Y1) / 2) * _m + Clamp((b.X0 + b.X1) / 2));
        if (b.X1 - b.X0 < 0.05 && b.Y1 - b.Y0 < 0.05) return;
        for (int j = Clamp(b.Y0); j <= Clamp(b.Y1); j++)
            for (int i = Clamp(b.X0); i <= Clamp(b.X1); i++)
            {
                bool hit = false;
                for (double z = 0.10; z < 0.41 && !hit; z += 0.05)
                    hit = Terrain.Inside(new Vec3(_ter.Origin + (i + 0.5) * Q, _ter.Origin + (j + 0.5) * Q, z), p);
                if (hit) cells.Add(j * _m + i);
            }
    }

    private bool Free(double x, double y, double r)
    {
        int i = (int)Math.Floor((x - _ter.Origin) / Q), j = (int)Math.Floor((y - _ter.Origin) / Q), w = (int)Math.Ceiling(r / Q);
        for (int b = -w; b <= w; b++)
            for (int a = -w; a <= w; a++)
            {
                if (MathUtil.Hypot(a, b) * Q > r + 0.5 * Q) continue;
                int ii = i + a, jj = j + b;
                if (ii < 0 || jj < 0 || ii >= _m || jj >= _m || !_open[(int)(jj * Q / _g) * _n + (int)(ii * Q / _g)]) return false;
            }
        return true;
    }

    // ---------------------------------------------------------------- furniture

    private void Put(Room rm, FurnitureKind kind)
    {
        for (int tries = 0; tries < 14; tries++)
        {
            Vec2 back;
            double yaw; // the piece's x axis; its y points into the room
            if (kind.AtWall)
            {
                int side = (int)(4 * _rng.NextDouble());
                Vec2 inward = side switch { 0 => new(0, 1), 1 => new(0, -1), 2 => new(1, 0), _ => new(-1, 0) };
                double along = (_rng.NextDouble() - 0.5) * ((side < 2 ? rm.Width : rm.Depth) - kind.Width);
                var at = new Vec2(rm.Center.X + (side < 2 ? along : 0), rm.Center.Y + (side < 2 ? 0 : along));
                // from the middle outwards until the wall
                int steps = 0;
                while (steps < 40 && Free(at.X - inward.X * 0.05, at.Y - inward.Y * 0.05, 0)) { at -= inward * 0.05; steps++; }
                if (steps is 0 or 40) continue;
                back = at + inward * 0.02;
                yaw = Math.Atan2(-inward.X, inward.Y) + (_rng.NextDouble() < 0.2 ? (_rng.NextDouble() - 0.5) * 0.25 : 0); // some were pushed aside
            }
            else
            {
                yaw = _rng.NextDouble() * Math.Tau;
                back = new Vec2(rm.Center.X + (_rng.NextDouble() - 0.5) * (rm.Width - 0.3), rm.Center.Y + (_rng.NextDouble() - 0.5) * (rm.Depth - 0.3));
            }
            var outward = new Vec2(-Math.Sin(yaw), Math.Cos(yaw));
            Vec2 c = back + outward * (kind.Depth / 2);
            var cells = new List<int>();
            if (!Stamp(null, c.X, c.Y, kind.Width / 2, kind.Depth / 2 - (kind.AtWall ? 0.06 : 0), yaw, cells) || !Claim(cells, take: false)) continue;
            if (_stands is { } there && cells.Exists(k => there[k])) continue;
            int first = _ter.Prims.Count;
            if (Try(() => kind.Build(new Stand(_ter, _rng, new Vec3(back.X, back.Y, 0.008), Mat3.FromYawPitchRoll(yaw, 0, 0)))) is not { } taken) continue;
            List<int> shut = kind.Tall ? CloseTo(taken) : new();
            // (a table in a bunk goes again, and nothing else notices: the numbers drawn and the ways stay as they were)
            if (Through(first))
            {
                _ter.TakeBack(first);
                if (_stands is not null) continue;
            }
            for (int k = first; k < _ter.Prims.Count; k++) _pieces.Add(_ter.Prims[k]);
            _ter.Furnishings.Add(new Furnishing(kind.Name, first, _ter.Prims.Count - first, new Vec3(back.X, back.Y, 0), yaw, shut.ToArray()));
            if (_stands is not null) for (int k = first; k < _ter.Prims.Count; k++) Stands(_ter.Prims[k]);
            return;
        }
    }

    /// <summary>What walks on two legs goes round these cells.</summary>
    /// <returns>Those that were open.</returns>
    private List<int> CloseTo(List<int> cells)
    {
        var shut = new List<int>();
        foreach (int k in cells)
        {
            double fx = (k % _m + 0.5) * Q / _g, fy = (k / _m + 0.5) * Q / _g;
            int c = (int)fy * _n + (int)fx;
            if (!_open[c] || !Covered((int)fx, (int)fy)) continue;
            _open[c] = false;
            shut.Add(c);
        }
        return shut;
    }

    private bool Covered(int i, int j)
    {
        int per = (int)Math.Round(_g / Q), solid = 0;
        for (int b = 0; b < per; b++)
            for (int a = 0; a < per; a++) if (_solid[(j * per + b) * _m + i * per + a]) solid++;
        return solid == per * per;
    }

    // ---------------------------------------------------------------- what came down

    private bool Disc(Vec2 c, double r, out List<int> cells)
    {
        cells = new List<int>();
        int w = (int)Math.Ceiling(r / Q), ci = (int)Math.Floor((c.X - _ter.Origin) / Q), cj = (int)Math.Floor((c.Y - _ter.Origin) / Q);
        for (int j = cj - w; j <= cj + w; j++)
            for (int i = ci - w; i <= ci + w; i++)
                if (i >= 0 && j >= 0 && i < _m && j < _m && MathUtil.Hypot(i - ci, j - cj) * Q <= r && !_solid[j * _m + i]) cells.Add(j * _m + i);
        return cells.Count > 0;
    }

    /// <summary>A piece of the ceiling is on the floor: a heap, a slab or two leaning on it with bars torn out, a hole's
    /// edge of bars hanging above.</summary>
    private void CeilingFall(Room rm)
    {
        for (int tries = 0; tries < 10; tries++)
        {
            var c = new Vec2(rm.Center.X + (_rng.NextDouble() - 0.5) * (rm.Width - 0.6), rm.Center.Y + (_rng.NextDouble() - 0.5) * (rm.Depth - 0.6));
            double r = 0.4 + 0.45 * _rng.NextDouble(), h = 0.12 + 0.28 * _rng.NextDouble();
            if (!Disc(c, 0.85 * r, out var cells) || !Claim(cells, take: false)) continue;
            if (Try(() => Rubble.Heap(_ter, _rng, c, r, h, 12 + (int)(22 * _rng.NextDouble()), 0.28 + 0.22 * _rng.NextDouble(), Rubble.Stuff.Concrete, Free), ground: true) is null) continue;
            int slabs = (int)(2.4 * _rng.NextDouble());
            for (int i = 0; i < slabs; i++)
            {
                var size = new Vec3(0.7 + 0.6 * _rng.NextDouble(), 0.5 + 0.4 * _rng.NextDouble(), 0.10 + 0.06 * _rng.NextDouble());
                double a = _rng.NextDouble() * Math.Tau, lean = 0.2 + 0.5 * _rng.NextDouble();
                Mat3 rot = Mat3.FromYawPitchRoll(a, lean, (_rng.NextDouble() - 0.5) * 0.4);
                // its high end on the heap, its low end on the floor
                var at = new Vec3(c.X + Math.Cos(a) * 0.35 * size.X, c.Y + Math.Sin(a) * 0.35 * size.X, 0.5 * size.X * Math.Sin(lean) + 0.03 + 0.5 * h * i);
                if (!Free(at.X, at.Y, 0.45 * size.X)) continue;
                Try(() =>
                {
                    _ter.AddChunk(at, Rubble.Lump(_rng, size, rot), Materials.Concrete, "slab");
                    Rubble.Bars(_ter, _rng, at, size, rot, 2 + (int)(4 * _rng.NextDouble()));
                });
            }
            for (int i = 3 + (int)(5 * _rng.NextDouble()); i > 0; i--)
            {
                double a = _rng.NextDouble() * Math.Tau, q = r * (0.6 + 0.4 * _rng.NextDouble()), l = 0.15 + 0.4 * _rng.NextDouble();
                var top = new Vec3(c.X + q * Math.Cos(a), c.Y + q * Math.Sin(a), BunkerGenerator.WallHeight);
                Vec3 dir = new Vec3(-Math.Cos(a) * 0.5 * _rng.NextDouble(), -Math.Sin(a) * 0.5 * _rng.NextDouble(), -1).Normalized();
                _ter.AddCylinder(top + dir * (l / 2), dir, 0.006, l, Materials.RustySteel, "rebar");
            }
            return;
        }
    }

    /// <summary>A wall shed its face: a flat heap at its foot.</summary>
    private void WallFall(Room rm, RoomUse use)
    {
        bool alongX = _rng.NextDouble() < 0.5;
        double side = _rng.NextDouble() < 0.5 ? 1 : -1, off = _rng.NextDouble() - 0.5;
        var c = new Vec2(rm.Center.X + (alongX ? off * (rm.Width - 0.6) : side * (rm.Width / 2 - 0.15)), rm.Center.Y + (alongX ? side * (rm.Depth / 2 - 0.15) : off * (rm.Depth - 0.6)));
        double r = 0.35 + 0.3 * _rng.NextDouble();
        if (!Disc(c, 0.7 * r, out var cells) || !Claim(cells, take: false)) return;
        Rubble.Stuff stuff = use is RoomUse.Wash or RoomUse.Plant ? Rubble.Stuff.Brick : _rng.NextDouble() < 0.3 ? Rubble.Stuff.Rock : Rubble.Stuff.Concrete;
        Try(() => Rubble.Heap(_ter, _rng, c, r, 0.05 + 0.15 * _rng.NextDouble(), 10 + (int)(18 * _rng.NextDouble()), 0.2 + 0.15 * _rng.NextDouble(), stuff, Free), ground: true);
    }

    /// <summary>Heaps at the side of corridors.</summary>
    private void Corridors(double debris)
    {
        List<HazardPlanner.Slice> slices = HazardPlanner.Slices(_open, _n, _g, _ter.Origin, _rooms, _start);
        if (slices.Count == 0) return;
        int heaps = (int)Math.Round(0.3 * _rooms.Count * debris), lamps = _rooms.Count / 2;
        for (int i = 0; i < heaps; i++)
        {
            HazardPlanner.Slice s = slices[(int)(_rng.NextDouble() * slices.Count)];
            Vec2 across = s.AlongX ? new Vec2(0, 1) : new Vec2(1, 0);
            Vec2 c = s.Center + across * ((_rng.NextDouble() < 0.5 ? 1 : -1) * (s.Width / 2 - 0.1));
            double r = 0.25 + 0.3 * _rng.NextDouble();
            if (!Disc(c, 0.7 * r, out var cells) || !Claim(cells, take: false)) continue;
            Try(() => Rubble.Heap(_ter, _rng, c, r, 0.04 + 0.14 * _rng.NextDouble(), 7 + (int)(12 * _rng.NextDouble()), 0.14 + 0.16 * _rng.NextDouble(),
                _rng.NextDouble() < 0.3 ? Rubble.Stuff.Brick : Rubble.Stuff.Concrete, Free), ground: true);
        }
        for (int i = 0; i < lamps; i++)
        {
            HazardPlanner.Slice s = slices[(int)(_rng.NextDouble() * slices.Count)];
            Lamp(s.Center, s.AlongX);
        }
    }

    /// <summary>Small stones and bits, only close to walls and furniture: the lane between stays clean.</summary>
    private void Litter(int count)
    {
        for (int tries = 0; count > 0 && tries < 40 * count; tries++)
        {
            int k = (int)(_rng.NextDouble() * _m * _m);
            if (_solid[k] || !_tight[k]) continue;
            double x = _ter.Origin + (k % _m + _rng.NextDouble()) * Q, y = _ter.Origin + (k / _m + _rng.NextDouble()) * Q;
            if (MathUtil.Hypot(x - _start.Center.X, y - _start.Center.Y) < 1.3 || !Free(x, y, 0) || _ter.Height(x, y) < -0.02) continue;
            count--;
            if (_ter.TopAt(x, y) > 0.04) continue;
            double l = 0.03 + 0.07 * _rng.NextDouble() * _rng.NextDouble();
            var size = new Vec3(l, l * (0.5 + 0.4 * _rng.NextDouble()), l * (0.35 + 0.4 * _rng.NextDouble()));
            if (_rng.NextDouble() < 0.12)
            {
                double a = _rng.NextDouble() * Math.Tau;
                _ter.AddCylinder(new Vec3(x, y, _ter.Height(x, y) + 0.03), new Vec3(Math.Cos(a), Math.Sin(a), 0), 0.03, 0.10, Materials.RustySteel, "tin");
                continue;
            }
            _ter.AddChunk(new Vec3(x, y, _ter.Height(x, y) + 0.35 * size.Z), Rubble.Lump(_rng, size, Mat3.FromYawPitchRoll(_rng.NextDouble() * Math.Tau, 0.2 * _rng.NextDouble(), 0)),
                _rng.NextDouble() < 0.7 ? Materials.Concrete : Materials.DarkRock, "rubble");
        }
    }

    // ---------------------------------------------------------------- overhead

    private void Overhead(Room rm)
    {
        if (_rng.NextDouble() < 0.7) Pipes(rm);
        if (_rng.NextDouble() < 0.35) Duct(rm);
        if (_rng.NextDouble() < 0.7) Lamp(rm.Center + new Vec2((_rng.NextDouble() - 0.5) * 0.5, (_rng.NextDouble() - 0.5) * 0.5), rm.Width > rm.Depth);
        for (int i = (int)(3 * _rng.NextDouble()); i > 0; i--) Cable(rm);
    }

    /// <summary>One to three pipes along a wall under the ceiling, with brackets, sometimes a valve or a leak's worth of
    /// pipe hanging loose.</summary>
    private void Pipes(Room rm)
    {
        bool alongX = _rng.NextDouble() < 0.5;
        double side = _rng.NextDouble() < 0.5 ? 1 : -1, len = (alongX ? rm.Width : rm.Depth) - 0.1;
        var s = new Stand(_ter, _rng, new Vec3(rm.Center.X + (alongX ? 0 : side * rm.Width / 2), rm.Center.Y + (alongX ? side * rm.Depth / 2 : 0), 0),
            Mat3.FromYawPitchRoll(alongX ? (side > 0 ? Math.PI : 0) : side > 0 ? Math.PI / 2 : -Math.PI / 2, 0, 0));
        int n = 1 + (int)(3 * _rng.NextDouble());
        double y = 0.10, z = s.In(1.75, 2.2);
        for (int i = 0; i < n; i++)
        {
            double r = s.In(0.02, 0.06);
            int m = s.Chance(0.3) ? Materials.PaintedSteel : Materials.RustySteel;
            double broken = s.Chance(0.25) ? s.In(-0.2, 0.3) * len : len / 2;
            s.Rod(new Vec3(-len / 2, y, z), new Vec3(broken, y, z), r, m, "pipe");
            if (broken < len / 2)
            {
                // the rest hangs down
                double l = Math.Min(len / 2 - broken, 1.1), a = s.In(0.4, 1.2);
                s.Rod(new Vec3(broken + 0.05, y, z), new Vec3(broken + 0.05 + l * Math.Cos(a), y + 0.05, z - l * Math.Sin(a)), r, m, "pipe");
            }
            else if (s.Chance(0.4)) Furniture.Valve(s, new Vec3(s.In(-0.3, 0.3) * len, y + r, z), Vec3.UnitY);
            for (double x = -len / 2 + 0.25; x < Math.Min(broken, len / 2); x += 0.9) s.Box(x, y / 2, z - r - 0.012, 0.03, y + r, 0.012, Materials.RustySteel, "pipe");
            z -= 2 * r + s.In(0.04, 0.1);
        }
    }

    /// <summary>An air duct under the ceiling; now and then one section came down at one end.</summary>
    private void Duct(Room rm)
    {
        bool alongX = rm.Width > rm.Depth;
        double len = (alongX ? rm.Width : rm.Depth) - 0.05, w = 0.24 + 0.16 * _rng.NextDouble(), h = 0.18 + 0.1 * _rng.NextDouble();
        double off = (_rng.NextDouble() - 0.5) * ((alongX ? rm.Depth : rm.Width) - w - 0.6);
        int parts = Math.Max(2, (int)(len / 0.85)), down = _rng.NextDouble() < 0.4 ? (int)(parts * _rng.NextDouble()) : -1;
        double l = len / parts;
        for (int i = 0; i < parts; i++)
        {
            double u = -len / 2 + l * (i + 0.5);
            Vec2 c = rm.Center + (alongX ? new Vec2(u, off) : new Vec2(off, u));
            double pitch = i == down ? 0.35 + 0.4 * _rng.NextDouble() : 0;
            double z = BunkerGenerator.WallHeight - 0.06 - h / 2 - (pitch > 0 ? 0.5 * l * Math.Sin(pitch) : 0);
            _ter.AddBox(new Vec3(c.X, c.Y, z), new Vec3(l - 0.01, w, h), Mat3.FromYawPitchRoll(alongX ? 0 : Math.PI / 2, pitch, 0), Materials.PaintedSteel, "duct");
            _ter.AddBox(new Vec3(c.X, c.Y, z), new Vec3(0.03, w + 0.04, h + 0.04), Mat3.FromYawPitchRoll(alongX ? 0 : Math.PI / 2, pitch, 0), Materials.RustySteel, "duct");
        }
    }

    /// <summary>A strip lamp: on the ceiling, or hanging by one end.</summary>
    private void Lamp(Vec2 at, bool alongX)
    {
        double yaw = alongX ? 0 : Math.PI / 2, top = BunkerGenerator.WallHeight;
        bool loose = _rng.NextDouble() < 0.35;
        double pitch = loose ? 0.5 + 0.8 * _rng.NextDouble() : 0, l = 0.7;
        Mat3 rot = Mat3.FromYawPitchRoll(yaw, pitch, 0);
        double z = top - 0.04 - (loose ? 0.12 + 0.5 * l * Math.Sin(pitch) : 0);
        var c = new Vec3(at.X, at.Y, z);
        _ter.AddBox(c, new Vec3(l, 0.12, 0.05), rot, Materials.PaintedSteel, "lamp");
        foreach (int side in new[] { -1, 1 })
            if (_rng.NextDouble() < 0.75) _ter.AddCylinder(c + rot * new Vec3(0, side * 0.03, -0.04), rot * Vec3.UnitX, 0.013, l - 0.06, Materials.Concrete, "lamp");
        if (!loose) return;
        Vec3 hung = c + rot * new Vec3(-l / 2 + 0.03, 0, 0.03);
        _ter.AddThin(hung, new Vec3(hung.X, hung.Y, top), 0.003, Materials.Rubber, "cable");
    }

    /// <summary>A cable off its hooks, sagging between two points of the ceiling.</summary>
    private void Cable(Room rm)
    {
        Vec3 P() => new(rm.Center.X + (_rng.NextDouble() - 0.5) * rm.Width, rm.Center.Y + (_rng.NextDouble() - 0.5) * rm.Depth, BunkerGenerator.WallHeight - 0.01);
        Vec3 a = P(), b = P();
        double sag = 0.2 + 0.9 * _rng.NextDouble(), r = 0.004 + 0.005 * _rng.NextDouble();
        const int n = 6;
        Vec3 At(int i)
        {
            double t = (double)i / n;
            return a + (b - a) * t - Vec3.UnitZ * (4 * sag * t * (1 - t));
        }
        for (int i = 0; i < n; i++) _ter.AddThin(At(i), At(i + 1), r, Materials.Rubber, "cable");
    }
}
