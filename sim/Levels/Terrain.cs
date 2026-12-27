using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

/// <summary>
/// The level's geometry: a 2.5D heightfield (floor, rubble, puddles, grass) plus 3D primitives for everything with
/// space under or behind it (walls, crates, barrels, pipes, the Thing). Reference: <c>class Terrain</c> in core.js.
/// Generators (e.g. <see cref="BunkerGenerator"/>) fill it, then call <see cref="BuildGrid"/>.
/// </summary>
public sealed class Terrain : ITerrain
{
    /// <summary>Height of the tall-grass layer [m]. Reference: <c>GRASS_H</c>.</summary>
    public const double GrassHeight = 0.16;
    /// <summary>Leaf density in tall grass [1/m]. Reference: <c>GRASS_DENS</c>.</summary>
    public const double GrassDensity = 9;

    private static readonly List<int> NoPrims = new();

    /// <summary>The paint on its walls and what is written there (null: bare).</summary>
    public Decor? Decor { get; internal set; }

    /// <summary>Side length of the square level [m].</summary>
    public double Size { get; }
    /// <summary>Heightfield grid spacing [m].</summary>
    public double Resolution { get; }
    /// <summary>Heightfield nodes per side.</summary>
    public int N { get; }
    /// <summary>World coordinate of heightfield node 0 on both axes [m] (the level is centred on 0).</summary>
    public double Origin { get; }

    /// <summary>Heightfield [m], row-major (index = iy * N + ix). float, like the reference's Float32Array.</summary>
    public float[] Heights { get; }
    /// <summary>Material index per heightfield node.</summary>
    public byte[] Materials { get; }

    private readonly List<Prim> _prims = new();
    public IReadOnlyList<Prim> Prims => _prims;

    // Broadphase: 1 m cells listing the prims whose bounds overlap them.
    private int _gridN;
    private List<int>[] _cells = Array.Empty<List<int>>();
    private int[] _stamp = Array.Empty<int>();
    private int _stampId;

    public Terrain(double size, double resolution)
    {
        Size = size;
        Resolution = resolution;
        N = (int)MathUtil.JsRound(size / resolution) + 1;
        Origin = -size / 2;
        Heights = new float[N * N];
        Materials = new byte[N * N];
    }

    public int Index(int ix, int iy) => iy * N + ix;

    // ---- primitive constructors (reference: box, aabb, cyl, ring, leaf) --------------------------------------------

    /// <summary>Box centred at <paramref name="center"/> with full <paramref name="size"/>, rotated by yaw (z), pitch (y), roll (x) [rad].</summary>
    public int AddBox(Vec3 center, Vec3 size, int material, string kind, double yaw = 0, double pitch = 0, double roll = 0) =>
        Add(new Prim
        {
            Type = PrimType.Box, Center = center, HalfExtents = new(size.X / 2, size.Y / 2, size.Z / 2),
            Rotation = Mat3.FromYawPitchRoll(yaw, pitch, roll), Material = material, Kind = kind,
        });

    /// <summary>Box with any attitude.</summary>
    public int AddBox(Vec3 center, Vec3 size, Mat3 rotation, int material, string kind) =>
        Add(new Prim { Type = PrimType.Box, Center = center, HalfExtents = size * 0.5, Rotation = rotation, Material = material, Kind = kind });

    /// <summary>A small thing that light hits and bodies step over (salvage).</summary>
    public int AddGhost(Vec3 center, Vec3 size, Mat3 rotation, int material, string kind) =>
        Add(new Prim { Type = PrimType.Box, Center = center, HalfExtents = size * 0.5, Rotation = rotation, Material = material, Kind = kind, Porous = true });

    /// <summary>Something bodies stop at and light passes (the gaps of a grate).</summary>
    public int AddPane(Vec3 center, Vec3 size, Mat3 rotation, string kind) =>
        Add(new Prim { Type = PrimType.Box, Center = center, HalfExtents = size * 0.5, Rotation = rotation, Material = Levels.Materials.PaintedSteel, Kind = kind, Clear = true });

    /// <summary>A plain box for what cameras see drawn in detail (<see cref="Prim.Drawn"/>).</summary>
    /// <param name="ghost">Bodies step over it.</param>
    public int AddDrawn(Vec3 center, Vec3 size, Mat3 rotation, int material, string kind, bool ghost = false) =>
        Add(new Prim { Type = PrimType.Box, Center = center, HalfExtents = size * 0.5, Rotation = rotation, Material = material, Kind = kind, Drawn = true, Porous = ghost });

    /// <summary>An irregular lump: what is inside all <paramref name="faces"/> (outward unit normals and distances from
    /// <paramref name="center"/>). They must close it.</summary>
    public int AddChunk(Vec3 center, (Vec3 Normal, double Distance)[] faces, int material, string kind) =>
        AddChunk(center, faces, ChunkCorners(faces), Mat3.Identity, material, kind);

    /// <summary>The same with its corners known, and turned.</summary>
    internal int AddChunk(Vec3 center, (Vec3 Normal, double Distance)[] faces, Vec3[] corners, Mat3 turn, int material, string kind) =>
        Add(new Prim
        {
            Type = PrimType.Chunk, Center = center, MadeFaces = faces, MadeCorners = corners, Material = material, Kind = kind, Rotation = turn,
            Faces = turn == Mat3.Identity ? faces : Array.ConvertAll(faces, f => (turn * f.Normal, f.Distance)), Corners = turn == Mat3.Identity ? corners : Array.ConvertAll(corners, c => turn * c),
        });

    /// <summary>The corners of a convex lump: every meeting point of three faces that no other face cuts off.</summary>
    public static Vec3[] ChunkCorners((Vec3 Normal, double Distance)[] f)
    {
        var found = new List<Vec3>();
        for (int a = 0; a < f.Length; a++)
            for (int b = a + 1; b < f.Length; b++)
                for (int c = b + 1; c < f.Length; c++)
                {
                    Vec3 bc = Vec3.Cross(f[b].Normal, f[c].Normal);
                    double det = Vec3.Dot(f[a].Normal, bc);
                    if (Math.Abs(det) < 1e-6) continue;
                    Vec3 p = (bc * f[a].Distance + Vec3.Cross(f[c].Normal, f[a].Normal) * f[b].Distance + Vec3.Cross(f[a].Normal, f[b].Normal) * f[c].Distance) * (1 / det);
                    bool inside = true;
                    foreach (var (n, d) in f) inside &= Vec3.Dot(n, p) <= d + 1e-9;
                    if (inside) found.Add(p);
                }
        return found.ToArray();
    }

    /// <summary>Axis-aligned box from its min and max corners.</summary>
    public int AddAabb(double x0, double y0, double z0, double x1, double y1, double z1, int material, string kind) =>
        AddBox(new((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2), new(x1 - x0, y1 - y0, z1 - z0), material, kind);

    public int AddCylinder(Vec3 center, Vec3 axis, double radius, double length, int material, string kind) =>
        Add(new Prim
        {
            Type = PrimType.Cylinder, Center = center, Axis = axis.Normalized(), Radius = radius, HalfLength = length / 2,
            Material = material, Kind = kind,
        });

    /// <summary>A wire, a root: a thin rod from <paramref name="a"/> to <paramref name="b"/> that light hits and bodies pass (the
    /// hazards see to what it does to them).</summary>
    public int AddThin(Vec3 a, Vec3 b, double radius, int material, string kind) =>
        Add(new Prim
        {
            Type = PrimType.Cylinder, Center = (a + b) * 0.5, Axis = (b - a).Normalized(), Radius = radius, HalfLength = (b - a).Length / 2,
            Material = material, Kind = kind, Porous = true,
        });

    public int AddRing(Vec3 center, Vec3 axis, double outerRadius, double innerRadius, double width, int material, string kind) =>
        Add(new Prim
        {
            Type = PrimType.Ring, Center = center, Axis = axis.Normalized(), Radius = outerRadius, InnerRadius = innerRadius,
            HalfLength = width / 2, Material = material, Kind = kind,
        });

    public int AddLeaf(Vec3 center, double radius, double density, string kind) =>
        Add(new Prim
        {
            Type = PrimType.Leaf, Center = center, Radius = radius, Density = density, Material = Levels.Materials.Foliage,
            Kind = kind, Porous = true,
        });

    private int Add(Prim p)
    {
        _prims.Add(p);
        // Prims added after BuildGrid (e.g. the Thing) are entered into the broadphase right away.
        if (_cells.Length > 0) Insert(_prims.Count - 1);
        return _prims.Count - 1;
    }

    // ---- broadphase ---------------------------------------------------------------------------------------------

    private static Aabb ComputeBounds(Prim p)
    {
        double ex, ey, ez;
        if (p.Type == PrimType.Chunk)
        {
            Vec3 lo = new(1e9, 1e9, 1e9), hi = new(-1e9, -1e9, -1e9);
            foreach (Vec3 v in p.Corners)
            {
                lo = new(Math.Min(lo.X, v.X), Math.Min(lo.Y, v.Y), Math.Min(lo.Z, v.Z));
                hi = new(Math.Max(hi.X, v.X), Math.Max(hi.Y, v.Y), Math.Max(hi.Z, v.Z));
            }
            lo += p.Center;
            hi += p.Center;
            return new(lo.X, lo.Y, lo.Z, hi.X, hi.Y, hi.Z);
        }
        if (p.Type == PrimType.Box)
        {
            Mat3 r = p.Rotation;
            Vec3 e = p.HalfExtents;
            ex = Math.Abs(r.M00) * e.X + Math.Abs(r.M01) * e.Y + Math.Abs(r.M02) * e.Z;
            ey = Math.Abs(r.M10) * e.X + Math.Abs(r.M11) * e.Y + Math.Abs(r.M12) * e.Z;
            ez = Math.Abs(r.M20) * e.X + Math.Abs(r.M21) * e.Y + Math.Abs(r.M22) * e.Z;
        }
        else if (p.Type == PrimType.Leaf)
        {
            ex = ey = ez = p.Radius;
        }
        else
        {
            Vec3 a = p.Axis;
            ex = Math.Abs(a.X) * p.HalfLength + Math.Sqrt(Math.Max(0, 1 - a.X * a.X)) * p.Radius;
            ey = Math.Abs(a.Y) * p.HalfLength + Math.Sqrt(Math.Max(0, 1 - a.Y * a.Y)) * p.Radius;
            ez = Math.Abs(a.Z) * p.HalfLength + Math.Sqrt(Math.Max(0, 1 - a.Z * a.Z)) * p.Radius;
        }
        Vec3 c = p.Center;
        return new(c.X - ex, c.Y - ey, c.Z - ez, c.X + ex, c.Y + ey, c.Z + ez);
    }

    /// <summary>Takes back the last prims, down to <paramref name="count"/> (a generator that tried something).</summary>
    internal void TakeBack(int count)
    {
        for (int k = _prims.Count - 1; k >= count; k--)
        {
            if (_cells.Length > 0)
            {
                var (i0, i1, j0, j1) = GridRange(_prims[k].Bounds);
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++) _cells[j * _gridN + i].Remove(k);
            }
            _prims.RemoveAt(k);
        }
    }

    /// <summary>Cuts a hole into the upright boxes of a kind (a gate into a wall). What is left of a box takes its place, the
    /// rest is added at the end.</summary>
    internal void Cut(Aabb hole, string kind)
    {
        int count = _prims.Count;
        for (int k = 0; k < count; k++)
        {
            Prim p = _prims[k];
            if (p.Kind != kind || p.Type != PrimType.Box || p.Rotation != Mat3.Identity) continue;
            Aabb b = ComputeBounds(p);
            if (hole.X0 >= b.X1 || hole.X1 <= b.X0 || hole.Y0 >= b.Y1 || hole.Y1 <= b.Y0 || hole.Z0 >= b.Z1 || hole.Z1 <= b.Z0) continue;
            var left = new List<Aabb>();
            void Keep(double x0, double y0, double z0, double x1, double y1, double z1)
            {
                if (x1 - x0 > 1e-6 && y1 - y0 > 1e-6 && z1 - z0 > 1e-6) left.Add(new Aabb(x0, y0, z0, x1, y1, z1));
            }
            double xa = Math.Max(b.X0, hole.X0), xb = Math.Min(b.X1, hole.X1), ya = Math.Max(b.Y0, hole.Y0), yb = Math.Min(b.Y1, hole.Y1);
            Keep(b.X0, b.Y0, b.Z0, xa, b.Y1, b.Z1);
            Keep(xb, b.Y0, b.Z0, b.X1, b.Y1, b.Z1);
            Keep(xa, b.Y0, b.Z0, xb, ya, b.Z1);
            Keep(xa, yb, b.Z0, xb, b.Y1, b.Z1);
            Keep(xa, ya, b.Z0, xb, yb, Math.Max(b.Z0, hole.Z0));
            Keep(xa, ya, Math.Min(b.Z1, hole.Z1), xb, yb, b.Z1);
            if (_cells.Length > 0)
            {
                var (i0, i1, j0, j1) = GridRange(p.Bounds);
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++) _cells[j * _gridN + i].Remove(k);
            }
            for (int q = 0; q < Math.Max(1, left.Count); q++)
            {
                // (nothing left: it goes where doors go that are open)
                Aabb l = left.Count > 0 ? left[q] : new Aabb(b.X0, b.Y0, DoorPlanner.Parked, b.X1, b.Y1, DoorPlanner.Parked + 0.1);
                var part = new Prim
                {
                    Type = PrimType.Box, Center = new((l.X0 + l.X1) / 2, (l.Y0 + l.Y1) / 2, (l.Z0 + l.Z1) / 2), HalfExtents = new((l.X1 - l.X0) / 2, (l.Y1 - l.Y0) / 2, (l.Z1 - l.Z0) / 2),
                    Material = p.Material, Kind = p.Kind,
                };
                if (q > 0) { Add(part); continue; }
                _prims[k] = part;
                if (_cells.Length > 0) Insert(k);
            }
        }
    }

    /// <summary>Everything whose bounds reach into <paramref name="b"/>, each once, in the order it was made.</summary>
    internal void Near(Aabb b, List<Prim> found)
    {
        var l = new List<int>();
        Near(b, l);
        foreach (int k in l) found.Add(_prims[k]);
    }

    internal void Near(Aabb b, List<int> found)
    {
        var those = new SortedSet<int>();
        var (i0, i1, j0, j1) = GridRange(b);
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
                foreach (int k in _cells[j * _gridN + i])
                {
                    Aabb o = _prims[k].Bounds;
                    if (o.X0 <= b.X1 && o.X1 >= b.X0 && o.Y0 <= b.Y1 && o.Y1 >= b.Y0 && o.Z0 <= b.Z1 && o.Z1 >= b.Z0) those.Add(k);
                }
        found.AddRange(those);
    }

    /// <summary>Whether <paramref name="p"/> is inside prim <paramref name="q"/>.</summary>
    internal static bool Inside(Vec3 p, Prim q) => q.Bounds.Contains(p) && Penetration(p, q) is not null;

    private (int I0, int I1, int J0, int J1) GridRange(Aabb b) => (
        Math.Max(0, (int)Math.Floor(b.X0 - Origin)), Math.Min(_gridN - 1, (int)Math.Floor(b.X1 - Origin)),
        Math.Max(0, (int)Math.Floor(b.Y0 - Origin)), Math.Min(_gridN - 1, (int)Math.Floor(b.Y1 - Origin)));

    private void Insert(int index)
    {
        Prim p = _prims[index];
        p.Bounds = ComputeBounds(p);
        var (i0, i1, j0, j1) = GridRange(p.Bounds);
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
                _cells[j * _gridN + i].Add(index);
        if (_stamp.Length < _prims.Count) Array.Resize(ref _stamp, _prims.Count + 16);
    }

    /// <summary>Builds the broadphase grid (1 m cells). Call once after generation. Reference: <c>buildGrid()</c>.</summary>
    public void BuildGrid()
    {
        _gridN = (int)Math.Ceiling(Size);
        _cells = new List<int>[_gridN * _gridN];
        for (int i = 0; i < _cells.Length; i++) _cells[i] = new List<int>();
        _stamp = new int[_prims.Count + 16];
        _stampId = 1;
        for (int i = 0; i < _prims.Count; i++) Insert(i);
    }

    /// <summary>Moves a primitive (something that walks) and updates the broadphase. Reference: <c>movePrim(i, c)</c>.</summary>
    public void MovePrim(int index, Vec3 center)
    {
        Prim p = _prims[index];
        var (i0, i1, j0, j1) = GridRange(p.Bounds);
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
                _cells[j * _gridN + i].Remove(index);
        p.Center = center;
        Insert(index);
    }

    /// <summary>Moves a cylinder and points it another way.</summary>
    public void TurnPrim(int index, Vec3 center, Vec3 axis)
    {
        Prim p = _prims[index];
        // (off the grid as it was, back on it as it is)
        var (i0, i1, j0, j1) = GridRange(p.Bounds);
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
                _cells[j * _gridN + i].Remove(index);
        (p.Center, p.Axis) = (center, axis);
        Insert(index);
    }

    /// <summary>Moves a box or a lump and turns it.</summary>
    public void PosePrim(int index, Vec3 center, Mat3 rotation)
    {
        Prim p = _prims[index];
        p.Stood ??= p.Rotation;
        var (i0, i1, j0, j1) = GridRange(p.Bounds);
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
                _cells[j * _gridN + i].Remove(index);
        (p.Center, p.Rotation) = (center, rotation);
        if (p.Type == PrimType.Chunk) (p.Faces, p.Corners) = (Array.ConvertAll(p.MadeFaces, f => (rotation * f.Normal, f.Distance)), Array.ConvertAll(p.MadeCorners, c => rotation * c));
        Insert(index);
    }

    /// <summary>What was put into the rooms as one thing.</summary>
    public List<Furnishing> Furnishings { get; } = new();

    private List<int> CellList(double x, double y)
    {
        int i = (int)Math.Floor(x - Origin), j = (int)Math.Floor(y - Origin);
        if (i < 0 || j < 0 || i >= _gridN || j >= _gridN) return NoPrims;
        return _cells[j * _gridN + i];
    }

    // ---- heightfield ----------------------------------------------------------------------------------------------

    public double Height(double x, double y)
    {
        double fx = (x - Origin) / Resolution, fy = (y - Origin) / Resolution;
        int ix = (int)Math.Floor(fx), iy = (int)Math.Floor(fy);
        if (ix < 0) ix = 0;
        if (iy < 0) iy = 0;
        if (ix > N - 2) ix = N - 2;
        if (iy > N - 2) iy = N - 2;
        double tx = MathUtil.Clamp(fx - ix, 0, 1), ty = MathUtil.Clamp(fy - iy, 0, 1);
        int k = iy * N + ix;
        float[] h = Heights;
        return h[k] * (1 - tx) * (1 - ty) + h[k + 1] * tx * (1 - ty) + h[k + N] * (1 - tx) * ty + h[k + N + 1] * tx * ty;
    }

    public Vec3 Normal(double x, double y)
    {
        double e = Resolution * 0.5;
        double dx = (Height(x + e, y) - Height(x - e, y)) / (2 * e);
        double dy = (Height(x, y + e) - Height(x, y - e)) / (2 * e);
        return new Vec3(-dx, -dy, 1).Normalized();
    }

    public int MaterialAt(double x, double y)
    {
        int ix = (int)MathUtil.Clamp(MathUtil.JsRound((x - Origin) / Resolution), 0, N - 1);
        int iy = (int)MathUtil.Clamp(MathUtil.JsRound((y - Origin) / Resolution), 0, N - 1);
        return Materials[iy * N + ix];
    }

    // ---- point queries ----------------------------------------------------------------------------------------------

    /// <summary>Penetration of point p into prim q, or null. Reference: <c>_penPrim(p, q)</c>.</summary>
    /// <param name="grow">The point is a ball of this radius [m].</param>
    private static Contact? Penetration(Vec3 p, Prim q, double grow = 0)
    {
        if (q.Type == PrimType.Box)
        {
            Vec3 l = q.Rotation.TransposeMultiply(p - q.Center), e = q.HalfExtents;
            double dx = e.X + grow - Math.Abs(l.X), dy = e.Y + grow - Math.Abs(l.Y), dz = e.Z + grow - Math.Abs(l.Z);
            if (dx <= 0 || dy <= 0 || dz <= 0) return null;
            int ax = 0;
            double pen = dx;
            if (dy < pen) { ax = 1; pen = dy; }
            if (dz < pen) { ax = 2; pen = dz; }
            Vec3 nl = ax switch
            {
                0 => new(MathUtil.SignOrOne(l.X), 0, 0),
                1 => new(0, MathUtil.SignOrOne(l.Y), 0),
                _ => new(0, 0, MathUtil.SignOrOne(l.Z)),
            };
            return new Contact(pen, q.Rotation * nl);
        }
        if (q.Type == PrimType.Chunk)
        {
            Vec3 l = p - q.Center, n = default;
            double depth = double.MaxValue;
            foreach (var (fn, fd) in q.Faces)
            {
                double e = fd + grow - Vec3.Dot(fn, l);
                if (e <= 0) return null;
                if (e < depth) { depth = e; n = fn; }
            }
            return new Contact(depth, n);
        }
        if (q.Type is PrimType.Cylinder or PrimType.Ring)
        {
            Vec3 d = p - q.Center;
            double ax = Vec3.Dot(d, q.Axis);
            Vec3 rad = d - q.Axis * ax;
            double rr = rad.Length;
            if (Math.Abs(ax) >= q.HalfLength + grow || rr >= q.Radius + grow) return null;
            bool ring = q.Type == PrimType.Ring;
            if (ring && rr <= q.InnerRadius - grow) return null;
            double outR = q.Radius + grow - rr, capD = q.HalfLength + grow - Math.Abs(ax), inR = ring ? rr - q.InnerRadius + grow : 9;
            if (capD <= outR && capD <= inR) return new Contact(capD, q.Axis * MathUtil.SignOrOne(ax));
            Vec3 rn = rr > 1e-9 ? rad * (1 / rr) : Vec3.UnitX;
            if (outR <= inR) return new Contact(outR, rn);
            return new Contact(inR, rn * -1);
        }
        return null;
    }

    public Contact? Contact(Vec3 p)
    {
        Contact? best = null;
        double hz = Height(p.X, p.Y);
        if (p.Z < hz)
        {
            Vec3 n = Normal(p.X, p.Y);
            best = new Contact((hz - p.Z) * n.Z, n);
        }
        foreach (int i in CellList(p.X, p.Y))
        {
            Prim q = _prims[i];
            if (q.Porous || !q.Bounds.Contains(p)) continue;
            Contact? c = Penetration(p, q);
            if (c is { } cc && (best is null || cc.Depth > best.Value.Depth)) best = cc;
        }
        return best;
    }

    /// <summary>What a ball of radius <paramref name="r"/> presses into (the deepest of all), without the solids <paramref name="but"/> names.</summary>
    public Contact? Touch(Vec3 p, double r, Func<int, bool>? but = null) => Touch(p, r, but, out _);

    /// <param name="on">Which solid that is (-1: the floor, or nothing).</param>
    internal Contact? Touch(Vec3 p, double r, Func<int, bool>? but, out int on)
    {
        on = -1;
        Contact? best = null;
        double hz = Height(p.X, p.Y);
        if (p.Z - r < hz)
        {
            Vec3 n = Normal(p.X, p.Y);
            best = new Contact((hz + r - p.Z) * n.Z, n);
        }
        // (a solid in the next cell can still be touched)
        for (int k = 0; k < 4; k++)
            foreach (int i in CellList(p.X + ((k & 1) == 0 ? -r : r), p.Y + ((k & 2) == 0 ? -r : r)))
            {
                Prim q = _prims[i];
                Aabb b = q.Bounds;
                if (q.Porous && q.Body is null || p.X < b.X0 - r || p.X > b.X1 + r || p.Y < b.Y0 - r || p.Y > b.Y1 + r || p.Z < b.Z0 - r || p.Z > b.Z1 + r || but?.Invoke(i) == true) continue;
                if (Penetration(p, q, r) is { } c && (best is null || c.Depth > best.Value.Depth)) (best, on) = (c, i);
            }
        return best;
    }

    public bool SolidAt(Vec3 p)
    {
        if (p.Z < Height(p.X, p.Y)) return true;
        foreach (int i in CellList(p.X, p.Y))
        {
            Prim q = _prims[i];
            if (!q.Porous && Penetration(p, q) is not null) return true;
        }
        return false;
    }

    /// <summary>Whether a primitive that <paramref name="counts"/> holds <paramref name="p"/> (the ground does not count).</summary>
    public bool Inside(Vec3 p, Func<Prim, bool> counts)
    {
        foreach (int i in CellList(p.X, p.Y))
        {
            Prim q = _prims[i];
            if (!q.Porous && q.Bounds.Contains(p) && counts(q) && Penetration(p, q) is not null) return true;
        }
        return false;
    }

    /// <summary>Height of the lowest thing overhead at (x, y) that begins above <paramref name="from"/> (creatures aside).</summary>
    public double RoofAt(double x, double y, double from, double most)
    {
        double z = most;
        foreach (int i in CellList(x, y))
        {
            Prim q = _prims[i];
            Aabb b = q.Bounds;
            if (q.Porous || q.Material == Levels.Materials.Unknown || b.Z0 < from || x < b.X0 || x > b.X1 || y < b.Y0 || y > b.Y1) continue;
            z = Math.Min(z, b.Z0);
        }
        return z;
    }

    /// <summary>Inside the tall-grass layer (truth for scoring). Reference: <c>inGrass(p)</c>.</summary>
    public bool InGrass(Vec3 p) =>
        MaterialAt(p.X, p.Y) == Levels.Materials.TallGrass && p.Z < Height(p.X, p.Y) + GrassHeight + 0.05 && p.Z > Height(p.X, p.Y) - 0.08;

    /// <summary>Reference: <c>vegetationAt(p, tol)</c>.</summary>
    public bool VegetationAt(Vec3 p, double tolerance = 0)
    {
        if (MaterialAt(p.X, p.Y) == Levels.Materials.TallGrass && p.Z < Height(p.X, p.Y) + GrassHeight + tolerance) return true;
        foreach (int i in CellList(p.X, p.Y))
        {
            Prim q = _prims[i];
            if (q.Type == PrimType.Leaf && (p - q.Center).Length < q.Radius + tolerance) return true;
        }
        return false;
    }

    // ---- rays ---------------------------------------------------------------------------------------------------------

    /// <summary>Ray (origin outside) against one prim. Reference: <c>_rayPrim(o, d, q, tmax, rng)</c>.</summary>
    private static RayHit? RayPrim(Vec3 o, Vec3 d, Prim q, double tMax, Rng? rng)
    {
        if (q.Clear) return null;
        switch (q.Type)
        {
            case PrimType.Box:
            {
                Vec3 olv = q.Rotation.TransposeMultiply(o - q.Center), dlv = q.Rotation.TransposeMultiply(d), ev = q.HalfExtents;
                Span<double> ol = stackalloc double[] { olv.X, olv.Y, olv.Z };
                Span<double> dl = stackalloc double[] { dlv.X, dlv.Y, dlv.Z };
                Span<double> e = stackalloc double[] { ev.X, ev.Y, ev.Z };
                double t0 = -1e9, t1 = 1e9, sg = 1;
                int ax = -1;
                for (int k = 0; k < 3; k++)
                {
                    if (Math.Abs(dl[k]) < 1e-12)
                    {
                        if (Math.Abs(ol[k]) > e[k]) return null;
                        continue;
                    }
                    double ta = (-e[k] - ol[k]) / dl[k], tb = (e[k] - ol[k]) / dl[k], s = -1;
                    if (ta > tb) { (ta, tb) = (tb, ta); s = 1; }
                    if (ta > t0) { t0 = ta; ax = k; sg = s; }
                    if (tb < t1) t1 = tb;
                    if (t0 > t1) return null;
                }
                if (t0 < 1e-4 || t0 > tMax || ax < 0) return null;
                Vec3 nl = ax == 0 ? new(sg, 0, 0) : ax == 1 ? new(0, sg, 0) : new(0, 0, sg);
                return new RayHit(t0, q.Rotation * nl, q.Material, false, q.Drawn ? Looks.Paints.Elsewhere : 0);
            }
            case PrimType.Chunk:
            {
                Vec3 oc = o - q.Center, n = default;
                double t0 = -1e9, t1 = 1e9;
                foreach (var (fn, fd) in q.Faces)
                {
                    double dn = Vec3.Dot(fn, d), gap = fd - Vec3.Dot(fn, oc);
                    if (Math.Abs(dn) < 1e-12)
                    {
                        if (gap < 0) return null;
                        continue;
                    }
                    double t = gap / dn;
                    if (dn < 0) { if (t > t0) { t0 = t; n = fn; } }
                    else if (t < t1) t1 = t;
                    if (t0 > t1) return null;
                }
                return t0 < 1e-4 || t0 > tMax ? null : new RayHit(t0, n, q.Material, false);
            }
            case PrimType.Cylinder:
            case PrimType.Ring:
            {
                Vec3 op = o - q.Center;
                double oa = Vec3.Dot(op, q.Axis), da = Vec3.Dot(d, q.Axis);
                Vec3 opp = op - q.Axis * oa, dpp = d - q.Axis * da;
                bool ring = q.Type == PrimType.Ring;
                double bestT = 0;
                Vec3 bestN = default;
                bool found = false;

                void TryT(double t, Vec3 n)
                {
                    if (t > 1e-4 && t <= tMax && (!found || t < bestT)) { bestT = t; bestN = n; found = true; }
                }

                void Side(double r, bool inner)
                {
                    double a = Vec3.Dot(dpp, dpp);
                    if (a < 1e-12) return;
                    double bq = 2 * Vec3.Dot(opp, dpp), cq = Vec3.Dot(opp, opp) - r * r, disc = bq * bq - 4 * a * cq;
                    if (disc < 0) return;
                    double sq = Math.Sqrt(disc);
                    for (int s = 0; s < 2; s++)
                    {
                        double t = s == 0 ? (-bq - sq) / (2 * a) : (-bq + sq) / (2 * a);
                        if (Math.Abs(oa + t * da) > q.HalfLength) continue;
                        Vec3 n = (opp + dpp * t) * (1 / r);
                        TryT(t, inner ? n * -1 : n);
                    }
                }

                Side(q.Radius, false);
                if (ring) Side(q.InnerRadius, true);
                if (Math.Abs(da) > 1e-12)
                {
                    for (int s = -1; s <= 1; s += 2)
                    {
                        double t = (s * q.HalfLength - oa) / da;
                        double rr = (opp + dpp * t).Length;
                        if (rr <= q.Radius && (!ring || rr >= q.InnerRadius)) TryT(t, q.Axis * s);
                    }
                }
                return found ? new RayHit(bestT, bestN, q.Material, false) : null;
            }
            case PrimType.Leaf:
            {
                Vec3 oc = o - q.Center;
                double b = Vec3.Dot(oc, d), c = Vec3.Dot(oc, oc) - q.Radius * q.Radius, disc = b * b - c;
                if (disc <= 0) return null;
                double sq = Math.Sqrt(disc), t0 = Math.Max(1e-4, -b - sq), t1 = -b + sq;
                if (t1 <= t0 || t0 > tMax) return null;
                double len = t1 - t0, pHit = 1 - Math.Exp(-q.Density * len);
                double u = rng?.NextDouble() ?? 0.5;
                if (u > pHit) return null;
                double t = t0 - Math.Log(1 - u / pHit * pHit) / q.Density;
                if (t > tMax) return null;
                return new RayHit(t, d * -1, q.Material, true);
            }
            default:
                return null;
        }
    }

    public RayHit? RayAll(Vec3 o, Vec3 d, double tMax, Rng? rng) => Ray(o, d, tMax, rng, false);

    public RayHit? RayFirm(Vec3 o, Vec3 d, double tMax) => Ray(o, d, tMax, null, true);

    private RayHit? Ray(Vec3 o, Vec3 d, double tMax, Rng? rng, bool firm)
    {
        RayHit? best = null;
        // Primitives along the ray: broadphase cells sampled every 10 cm, each prim tested once (stamp).
        _stampId++;
        int steps = (int)Math.Ceiling(tMax / 0.1);
        for (int s = 0; s <= steps; s++)
        {
            double t = Math.Min(tMax, s * 0.1);
            foreach (int pi in CellList(o.X + d.X * t, o.Y + d.Y * t))
            {
                if (_stamp[pi] == _stampId) continue;
                _stamp[pi] = _stampId;
                if (firm && _prims[pi] is { Porous: true, Body: not null }) continue;
                RayHit? h = RayPrim(o, d, _prims[pi], best?.T ?? tMax, rng);
                if (h is not null) best = h;
            }
        }
        // Heightfield march, stopping at the best primitive hit.
        double lim = best?.T ?? tMax;
        double tt = 0.01, prevT = tt;
        for (int it = 0; it < 500 && tt < lim; it++)
        {
            double x = o.X + d.X * tt, y = o.Y + d.Y * tt, z = o.Z + d.Z * tt;
            double gap = z - Height(x, y);
            if (gap <= 0)
            {
                double a = prevT, b = tt;
                for (int k = 0; k < 7; k++)
                {
                    double m = (a + b) / 2;
                    if (o.Z + d.Z * m - Height(o.X + d.X * m, o.Y + d.Y * m) > 0) a = m; else b = m;
                }
                double hx = o.X + d.X * b, hy = o.Y + d.Y * b;
                return new RayHit(b, Normal(hx, hy), MaterialAt(hx, hy), false);
            }
            double step = MathUtil.Clamp(gap * 0.5, 0.008, 0.03);
            if (rng is not null && gap < GrassHeight && MaterialAt(x, y) == Levels.Materials.TallGrass
                && rng.NextDouble() < 1 - Math.Exp(-GrassDensity * step))
                return new RayHit(tt, d * -1, Levels.Materials.TallGrass, true);
            prevT = tt;
            tt += step;
        }
        return best;
    }

    public IRayBatch? Batch()
    {
        foreach (Prim p in _prims) if (p.Type == PrimType.Leaf) return null;
        if (Array.IndexOf(Materials, (byte)Levels.Materials.TallGrass) >= 0) return null;
        if (_gridN == 0) return null;
        // the highest floor in every 1 m square, its edges included (a node counts for each square it touches)
        var top = new float[_gridN * _gridN];
        Array.Fill(top, float.NegativeInfinity);
        for (int iy = 0; iy < N; iy++)
        {
            int j0 = Math.Clamp((int)((iy - 1) * Resolution - 1e-9), 0, _gridN - 1), j1 = Math.Clamp((int)((iy + 1) * Resolution + 1e-9), 0, _gridN - 1);
            for (int ix = 0; ix < N; ix++)
            {
                float h = Heights[iy * N + ix];
                int i0 = Math.Clamp((int)((ix - 1) * Resolution - 1e-9), 0, _gridN - 1), i1 = Math.Clamp((int)((ix + 1) * Resolution + 1e-9), 0, _gridN - 1);
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++) if (h > top[j * _gridN + i]) top[j * _gridN + i] = h;
            }
        }
        return new Rays(this, top);
    }

    /// <summary>The same as <see cref="RayAll"/> without vegetation, quicker: primitives whose bounds the ray misses are
    /// skipped, and the march over the floor does not look at it while the ray is above all of it in that square. The steps are the
    /// same, so the hits are the same to the last bit.</summary>
    private sealed class Rays : IRayBatch
    {
        private readonly Terrain _t;
        private readonly float[] _top;

        public Rays(Terrain t, float[] top)
        {
            _t = t;
            _top = top;
        }

        /// <summary>How far along the ray, from <paramref name="at"/> on, it surely stays so high above the floor that the
        /// march takes its longest step (0.03).</summary>
        private double ClearTo(Vec3 o, Vec3 d, double ix, double iy, double iz, double at)
        {
            double x = o.X + d.X * at - _t.Origin, y = o.Y + d.Y * at - _t.Origin;
            int i = (int)Math.Floor(x), j = (int)Math.Floor(y), n = _t._gridN;
            if (i < 0 || j < 0 || i >= n || j >= n) return at;
            double clear = _top[j * n + i] + 0.0601;
            if (o.Z + d.Z * at <= clear) return at;
            double to = double.MaxValue;
            if (d.X != 0) to = Math.Min(to, ((d.X > 0 ? i + 1 : i) + _t.Origin - o.X) * ix);
            if (d.Y != 0) to = Math.Min(to, ((d.Y > 0 ? j + 1 : j) + _t.Origin - o.Y) * iy);
            if (d.Z < 0) to = Math.Min(to, (clear - o.Z) * iz);
            return to - 1e-9;
        }

        public RayHit? Cast(Vec3 o, Vec3 d, double tMax, RayNotes notes)
        {
            Terrain t = _t;
            if (notes.Stamp.Length < t._prims.Count) { notes.Stamp = new int[t._prims.Count + 16]; notes.Id = 0; }
            int[] stamp = notes.Stamp;
            int id = ++notes.Id;
            RayHit? best = null;
            double lim = tMax, ix = 1 / d.X, iy = 1 / d.Y, iz = 1 / d.Z;
            List<int>? last = null;
            int steps = (int)Math.Ceiling(tMax / 0.1);
            for (int s = 0; s <= steps; s++)
            {
                double at = Math.Min(tMax, s * 0.1);
                List<int> cell = t.CellList(o.X + d.X * at, o.Y + d.Y * at);
                if (ReferenceEquals(cell, last)) continue;
                last = cell;
                foreach (int pi in cell)
                {
                    if (stamp[pi] == id) continue;
                    stamp[pi] = id;
                    Prim q = t._prims[pi];
                    if (Misses(q.Bounds, o, d, ix, iy, iz, lim)) continue;
                    if (RayPrim(o, d, q, lim, null) is { } h) { best = h; lim = h.T; }
                }
            }
            double tt = 0.01, prev = tt;
            for (int it = 0; it < 500 && tt < lim; it++)
            {
                double sure = Math.Min(lim, ClearTo(o, d, ix, iy, iz, tt));
                if (tt < sure)
                {
                    for (; tt < sure && it < 500; it++) { prev = tt; tt += 0.03; }
                    it--;
                    continue;
                }
                double gap = o.Z + d.Z * tt - t.Height(o.X + d.X * tt, o.Y + d.Y * tt);
                if (gap <= 0)
                {
                    double a = prev, b = tt;
                    for (int k = 0; k < 7; k++)
                    {
                        double m = (a + b) / 2;
                        if (o.Z + d.Z * m - t.Height(o.X + d.X * m, o.Y + d.Y * m) > 0) a = m; else b = m;
                    }
                    double hx = o.X + d.X * b, hy = o.Y + d.Y * b;
                    return new RayHit(b, t.Normal(hx, hy), t.MaterialAt(hx, hy), false);
                }
                prev = tt;
                tt += MathUtil.Clamp(gap * 0.5, 0.008, 0.03);
            }
            return best;
        }

        /// <summary>The ray misses the box (made a little bigger, so rounding never decides).</summary>
        private static bool Misses(Aabb b, Vec3 o, Vec3 d, double ix, double iy, double iz, double tMax)
        {
            const double pad = 1e-6;
            double t0 = -pad, t1 = tMax + pad;
            return Slab(b.X0 - pad - o.X, b.X1 + pad - o.X, d.X, ix, ref t0, ref t1)
                || Slab(b.Y0 - pad - o.Y, b.Y1 + pad - o.Y, d.Y, iy, ref t0, ref t1)
                || Slab(b.Z0 - pad - o.Z, b.Z1 + pad - o.Z, d.Z, iz, ref t0, ref t1);
        }

        private static bool Slab(double lo, double hi, double d, double inv, ref double t0, ref double t1)
        {
            if (Math.Abs(d) < 1e-9) return lo > 1e-6 || hi < -1e-6; // along the faces
            double a = lo * inv, b = hi * inv;
            if (a > b) (a, b) = (b, a);
            if (a > t0) t0 = a;
            if (b < t1) t1 = b;
            return t0 > t1;
        }
    }

    /// <summary>Distance to the first hit, or -1. Reference: <c>raycast(o, d, tmax)</c>.</summary>
    public double Raycast(Vec3 o, Vec3 d, double tMax) => RayAll(o, d, tMax, null)?.T ?? -1;

    public double TopAt(double x, double y)
    {
        double z = Height(x, y);
        Vec3 o = new(x, y, 6), d = new(0, 0, -1);
        foreach (int i in CellList(x, y))
        {
            Prim q = _prims[i];
            if (q.Kind is "ceiling" or "thing" || (q.Porous && q.Type != PrimType.Leaf)) continue;
            if (q.Type == PrimType.Leaf)
            {
                double dx = x - q.Center.X, dy = y - q.Center.Y, r2 = q.Radius * q.Radius - dx * dx - dy * dy;
                if (r2 > 0) z = Math.Max(z, q.Center.Z + Math.Sqrt(r2) * 0.8);
                continue;
            }
            Aabb b = q.Bounds;
            if (x < b.X0 || x > b.X1 || y < b.Y0 || y > b.Y1) continue;
            RayHit? h = RayPrim(o, d, q, 7, null);
            if (h is not null) z = Math.Max(z, 6 - h.Value.T);
        }
        return z;
    }
}
