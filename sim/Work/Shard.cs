using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Work;

/// <summary>What a <see cref="Shard"/> is drawn as.</summary>
internal enum ShardForm { Box, Round, Ring, Lump }

/// <summary>A board, a post, a plate of something that can be cut up. Where it is counts from the frame of its <see cref="Body"/>.</summary>
internal sealed class Shard
{
    public int Id, Prim = -1, Material;
    public ShardForm Form;
    /// <summary>The middle of it, how it is turned (round: its axis is z) and half its size along its own axes [m].</summary>
    public Vec3 At, Half;
    public Mat3 Turn = Mat3.Identity;
    /// <summary>A ring: how wide the hole is, from the middle [m].</summary>
    public double Inner;
    public required Hull Shape;
    /// <summary>[kg/m3]: much of it is hollow.</summary>
    public double Density;
    /// <summary>It is fixed to the building.</summary>
    public bool Held;
    /// <summary>It is one of the plates that something hollow is made of.</summary>
    public bool Plate;

    /// <summary>Shears get round what is no thicker than this, half [m].</summary>
    public const double ThinHalf = 0.026;
    private const double WoodThick = 0.018, SteelThick = 0.010, Sliver = 0.006;

    public Vec3 Axis(int k) => k == 0 ? Turn * Vec3.UnitX : k == 1 ? Turn * Vec3.UnitY : Turn * Vec3.UnitZ;
    public double Size(int k) => k == 0 ? Half.X : k == 1 ? Half.Y : Half.Z;
    /// <summary>Which of its axes is the longest one.</summary>
    public int Along => Half.Z >= Half.X && Half.Z >= Half.Y ? 2 : Half.X >= Half.Y ? 0 : 1;
    /// <summary>Half of its second longest side [m].</summary>
    public double Across { get { int a = Along; return Math.Max(Size((a + 1) % 3), Size((a + 2) % 3)); } }
    public double Least => Math.Min(Half.X, Math.Min(Half.Y, Half.Z));
    /// <summary>Shears get round it: a leg, a rail, a post, a pipe.</summary>
    public bool Thin => Form != ShardForm.Ring && Across <= ThinHalf && Size(Along) > Math.Max(0.04, 1.5 * Across);
    public bool Soft => Material is Materials.Dirt or Materials.Foliage or Materials.Rubber or Materials.BlueHdpe or Materials.DarkRock;
    private bool Metal => Material is Materials.PaintedSteel or Materials.RustySteel;

    public double Mass => Density * Shape.Weigh().Volume * (Form == ShardForm.Ring ? 1 - Inner * Inner / (Half.X * Half.X) : 1);

    /// <summary>A shape of the level as a shard, in the frame of the level (null: nothing one can cut).</summary>
    public static Shard? Of(Prim p, int index)
    {
        if (p.Center.Z < -1 || p.Clear) return null;
        Shard s;
        switch (p.Type)
        {
            case PrimType.Box:
                s = new Shard { Form = ShardForm.Box, Half = p.HalfExtents, Turn = p.Rotation, Shape = Hull.Box(p.HalfExtents) };
                break;
            case PrimType.Cylinder or PrimType.Ring:
                s = new Shard
                {
                    Form = p.Type == PrimType.Ring ? ShardForm.Ring : ShardForm.Round, Half = new Vec3(p.Radius, p.Radius, p.HalfLength), Turn = AlongZ(p.Axis), Inner = p.InnerRadius,
                    Shape = Hull.Prism(p.Radius, p.HalfLength, p.Radius < 0.03 ? 8 : 14),
                };
                break;
            case PrimType.Chunk:
                s = new Shard { Form = ShardForm.Lump, Turn = p.Rotation, Shape = Lump(p) };
                var (lo, hi) = s.Shape.Extent();
                (s.Half, s.Shape, s.At) = ((hi - lo) * 0.5, s.Shape.Moved((lo + hi) * -0.5), p.Rotation * ((lo + hi) * 0.5));
                break;
            default: return null;
        }
        (s.Prim, s.Material, s.At) = (index, p.Material, s.At + p.Center);
        s.Density = s.Material switch
        {
            // (what is big and of steel is mostly air, and what is thin is a tube or a sheet)
            Materials.PaintedSteel or Materials.RustySteel => s.Least > 0.05 ? 220 : s.Across > 0.05 ? 1100 : 3000, Materials.Concrete => 2200, Materials.Wood => s.Least > 0.06 ? 250 : 600, _ => 250,
        };
        return s;
    }

    private static Hull Lump(Prim p)
    {
        double r = 0;
        foreach (Vec3 c in p.MadeCorners) r = Math.Max(r, c.Length);
        Hull h = Hull.Box(new Vec3(r + 0.1, r + 0.1, r + 0.1));
        foreach (var (n, d) in p.MadeFaces) h = h.Behind(n, d) ?? h;
        return h;
    }

    public static Mat3 AlongZ(Vec3 z)
    {
        Vec3 x = (Math.Abs(z.X) < 0.8 ? Vec3.UnitX - z * z.X : Vec3.UnitY - z * z.Y).Normalized(), y = Vec3.Cross(z, x);
        return new Mat3(x.X, y.X, z.X, x.Y, y.Y, z.Y, x.Z, y.Z, z.Z);
    }

    /// <summary>The solid of a shape of the level that something falls against, where it is now.</summary>
    public static Placed? Solid(Prim p)
    {
        if (p.Knocked is { } was && was.Center == p.Center && was.Rotation == p.Rotation && was.Axis == p.Axis) return was.Solid;
        Hull? h = p.Knocked?.Solid.Of ?? p.Type switch
        {
            PrimType.Box => Hull.Box(p.HalfExtents), PrimType.Cylinder or PrimType.Ring => Hull.Prism(p.Radius, p.HalfLength, p.Radius < 0.03 ? 8 : 12), PrimType.Chunk => Lump(p), _ => null,
        };
        if (h is null) return null;
        var s = new Placed(h, p.Center, p.Type is PrimType.Cylinder or PrimType.Ring ? AlongZ(p.Axis) : p.Rotation);
        p.Knocked = (s, p.Center, p.Rotation, p.Axis);
        return s;
    }

    /// <summary>Its place in the level.</summary>
    public int Lay(Terrain t, Vec3 at, Mat3 turn, string kind) => Form switch
    {
        ShardForm.Box => t.AddBox(at, Half * 2, turn, Material, kind),
        ShardForm.Round => t.AddCylinder(at, turn * Vec3.UnitZ, Half.X, 2 * Half.Z, Material, kind),
        _ => t.AddChunk(at, Shape.Faces, Shape.Points, turn, Material, kind),
    };

    /// <summary>What of it is behind a plane (in the frame of its body), or null when that is next to nothing.</summary>
    public Shard? Behind(Vec3 n, double d)
    {
        Vec3 m = Turn.TransposeMultiply(n);
        double far = d - Vec3.Dot(n, At);
        if (Shape.Behind(m, far) is not { } h) return null;
        if (ReferenceEquals(h, Shape)) return this;
        var (lo, hi) = h.Extent();
        Vec3 half = (hi - lo) * 0.5, mid = (hi + lo) * 0.5;
        double thick = double.PositiveInfinity;
        foreach (Vec3 p in h.Points) thick = Math.Min(thick, Vec3.Dot(m, p));
        if (far - thick < Math.Min(Sliver, 0.8 * Least)) return null;
        bool square = Form == ShardForm.Box ? Math.Max(Math.Abs(m.X), Math.Max(Math.Abs(m.Y), Math.Abs(m.Z))) > 0.99999 : Form == ShardForm.Round && Math.Abs(m.Z) > 0.99999;
        return new Shard
        {
            Form = square ? Form : ShardForm.Lump, At = At + Turn * mid, Half = Form == ShardForm.Round && square ? Half with { Z = half.Z } : half, Turn = Turn,
            Shape = h.Moved(mid * -1), Material = Material, Density = Density, Held = Held, Plate = Plate,
        };
    }

    /// <summary>What it is made of when one looks inside: plates round something hollow, pieces of a ring (null: it is what it looks like).</summary>
    public List<Shard>? Opened()
    {
        if (Plate || Form == ShardForm.Lump) return null;
        var l = new List<Shard>();
        double mass = Mass;
        void Add(ShardForm form, Vec3 at, Vec3 half, Hull shape) => l.Add(new Shard { Form = form, At = At + Turn * at, Half = half, Turn = Turn, Shape = shape, Material = Material, Held = Held, Plate = true });
        void Board(Vec3 at, Vec3 half) => Add(ShardForm.Box, at, half, Hull.Box(half));
        double t = (Metal ? SteelThick : WoodThick) / 2;
        if (Form == ShardForm.Ring)
        {
            const int n = 12;
            for (int i = 0; i < n; i++) Segment(i, n, Half.X, Inner, Half.Z);
        }
        else if (!Metal && Material != Materials.Wood || Least < (Metal ? 0.045 : 0.075)) return null;
        else if (Form == ShardForm.Box)
        {
            foreach (int s in new[] { -1, 1 })
            {
                Board(new Vec3(0, 0, s * (Half.Z - t)), new Vec3(Half.X, Half.Y, t));
                Board(new Vec3(0, s * (Half.Y - t), 0), new Vec3(Half.X, t, Half.Z - 2 * t));
                Board(new Vec3(s * (Half.X - t), 0, 0), new Vec3(t, Half.Y - 2 * t, Half.Z - 2 * t));
            }
        }
        else
        {
            if (!Metal) return null; // (a log)
            const int n = 12;
            foreach (int s in new[] { -1, 1 }) Add(ShardForm.Round, new Vec3(0, 0, s * (Half.Z - t)), new Vec3(Half.X, Half.X, t), Hull.Prism(Half.X, t, 14));
            for (int i = 0; i < n; i++) Segment(i, n, Half.X, Half.X - 0.016, Half.Z - 2 * t);
        }
        double all = 0;
        foreach (Shard s in l) all += s.Shape.Weigh().Volume;
        foreach (Shard s in l) s.Density = mass / all;
        return l;

        void Segment(int i, int n, double outer, double inner, double high)
        {
            Vec3 a = new(Math.Cos(Math.Tau * i / n), Math.Sin(Math.Tau * i / n), 0), b = new(Math.Cos(Math.Tau * (i + 1) / n), Math.Sin(Math.Tau * (i + 1) / n), 0), low = new(0, 0, -high);
            Hull h = Hull.Pillar(new List<Vec3> { a * inner + low, a * outer + low, b * outer + low, b * inner + low }, 2 * high);
            var (lo, hi) = h.Extent();
            Vec3 mid = (lo + hi) * 0.5;
            Add(ShardForm.Lump, mid, (hi - lo) * 0.5, h.Moved(mid * -1));
        }
    }

    /// <summary>Where a line goes in and out of it (null: past it). In the frame of its body.</summary>
    public (double In, double Out)? Pierced(Vec3 o, Vec3 d, double grow)
    {
        Vec3 l = Turn.TransposeMultiply(o - At), v = Turn.TransposeMultiply(d);
        double a = double.NegativeInfinity, b = double.PositiveInfinity;
        foreach (var (n, far) in Shape.Faces)
        {
            double q = Vec3.Dot(n, v), gap = far + grow - Vec3.Dot(n, l);
            if (Math.Abs(q) < 1e-9) { if (gap < 0) return null; continue; }
            if (q < 0) a = Math.Max(a, gap / q); else b = Math.Min(b, gap / q);
            if (a > b) return null;
        }
        return (a, b);
    }
}
