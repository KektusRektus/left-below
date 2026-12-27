using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

/// <summary>How the garrison of a bunker ended, as far as its rooms can tell: what lies where, what is written on the walls and what
/// colour they are. The notes tell the same (story/notes).</summary>
public enum Fate { None, Fire, Gas, Fever, Machines, Count }

/// <summary>How the walls and the floor of some rooms are painted. Colours are linear RGB 0…1.</summary>
/// <param name="Upper">Above the dado, up to the ceiling.</param>
/// <param name="Dado">From the floor to <paramref name="High"/> [m] (0: none).</param>
/// <param name="Line">A stripe on top of it, <paramref name="Thick"/> [m] high.</param>
/// <param name="Wear">How much of the paint has come off, 0…1.</param>
public sealed record Finish(Vec3 Upper, Vec3 Dado, double High, Vec3 Line, double Thick, double Wear)
{
    /// <summary>The dado is tiled.</summary>
    public bool Tiles { get; init; }
    /// <summary>The line is a slanting yellow and black one.</summary>
    public bool Warning { get; init; }
    /// <summary>Hands went along here until there was no paint left, at the height of a shoulder.</summary>
    public bool Rubbed { get; init; }
    /// <summary>Something settled on the lowest part of the wall.</summary>
    public bool Residue { get; init; }
    /// <summary>The floor is laid with squares of these two colours (null: bare).</summary>
    public (Vec3 A, Vec3 B)? Floor { get; init; }
}

/// <summary>A picture made of dots: something stencilled, written, scratched or pasted on a wall or on the floor.</summary>
public sealed class Print
{
    public required int W { get; init; }
    public required int H { get; init; }
    /// <summary>Row by row from the top left, 0 = nothing there, else a colour of <see cref="Colours"/> from 1 on.</summary>
    public required byte[] Dots { get; init; }
    public required IReadOnlyList<Vec3> Colours { get; init; }
    public byte At(int x, int y) => x < 0 || y < 0 || x >= W || y >= H ? (byte)0 : Dots[y * W + x];
}

/// <summary>A print where it is.</summary>
/// <param name="Right">Along its lines, as seen by whoever reads it; its other side goes up by <c>Normal × Right</c>.</param>
public sealed record Decal(Print Print, Vec3 At, Vec3 Normal, Vec3 Right, double Width, double Height, string Says)
{
    public Vec3 Up => Vec3.Cross(Normal, Right);
}

/// <summary>The paint of a level and what is on it: only colours, nothing one could touch. The cameras of the units and the game's own
/// view get it from here.</summary>
public sealed class Decor
{
    private readonly bool[] _open;
    private readonly byte[] _map;
    private readonly int _n;
    private readonly double _cell, _origin;
    private readonly List<Decal>?[] _near;
    private readonly int _bins;

    /// <param name="map">For every open cell which finish it has.</param>
    internal Decor(Fate fate, bool[] open, byte[] map, int n, double cell, double origin, IReadOnlyList<Finish> finishes, IReadOnlyList<Decal> decals)
    {
        (Fate, _open, _map, _n, _cell, _origin, Finishes, Decals) = (fate, open, map, n, cell, origin, finishes, decals);
        _bins = (int)Math.Ceiling(n * cell);
        _near = new List<Decal>?[_bins * _bins];
        foreach (Decal d in decals)
        {
            double r = 0.5 * MathUtil.Hypot(d.Width, d.Height);
            for (int j = Bin(d.At.Y - r); j <= Bin(d.At.Y + r); j++)
                for (int i = Bin(d.At.X - r); i <= Bin(d.At.X + r); i++)
                    (_near[j * _bins + i] ??= new()).Add(d);
        }
    }

    private int Bin(double v) => Math.Clamp((int)Math.Floor(v - _origin), 0, _bins - 1);

    public Fate Fate { get; }
    public IReadOnlyList<Finish> Finishes { get; }
    public IReadOnlyList<Decal> Decals { get; }
    public int N => _n;
    public double Cell => _cell;
    public double Origin => _origin;

    private int CellOf(double x, double y)
    {
        int i = (int)Math.Floor((x - _origin) / _cell), j = (int)Math.Floor((y - _origin) / _cell);
        return i < 0 || j < 0 || i >= _n || j >= _n ? -1 : j * _n + i;
    }

    /// <summary>Which finish an open cell has (255: there is wall).</summary>
    public byte FinishOf(int cell) => _open[cell] ? _map[cell] : (byte)255;

    /// <summary>The colour of concrete at a place.</summary>
    /// <param name="bare">Without any paint.</param>
    /// <param name="floor">It is the floor of the level.</param>
    public Vec3 On(Vec3 p, Vec3 normal, Vec3 bare, bool floor)
    {
        Vec3 c = bare;
        double nx = normal.X, ny = normal.Y;
        if (floor)
        {
            if (normal.Z < 0.9 || p.Z < -0.03) return bare;
            int k = CellOf(p.X, p.Y);
            if (k < 0 || !_open[k]) return bare;
            if (Finishes[_map[k]].Floor is var (a, b))
            {
                bool odd = ((int)Math.Floor(p.X / Square) + (int)Math.Floor(p.Y / Square) & 1) != 0;
                double worn = 0.6 * Smooth(p.X * 1.7, p.Y * 1.7) + 0.4 * Smooth(p.X * 9, p.Y * 9);
                if (worn < 0.70) c = odd ? a : b;
            }
        }
        else
        {
            if (Math.Abs(normal.Z) > 0.3) return bare;
            // painted is only what is a wall: open before it, closed behind it
            int before = CellOf(p.X + 0.12 * nx, p.Y + 0.12 * ny), behind = CellOf(p.X - 0.08 * nx, p.Y - 0.08 * ny);
            if (before < 0 || !_open[before] || behind >= 0 && _open[behind]) return bare;
            c = Wall(Finishes[_map[before]], Math.Abs(nx) > Math.Abs(ny) ? p.Y : p.X, p.Z, bare);
        }
        if (_near[Bin(p.Y) * _bins + Bin(p.X)] is { } l)
            foreach (Decal d in l)
            {
                Vec3 o = p - d.At;
                if (Math.Abs(Vec3.Dot(o, d.Normal)) > 0.03 || Vec3.Dot(normal, d.Normal) < 0.8) continue;
                double u = Vec3.Dot(o, d.Right) / d.Width + 0.5, v = 0.5 - Vec3.Dot(o, d.Up) / d.Height;
                if (u < 0 || v < 0 || u >= 1 || v >= 1) continue;
                if (d.Print.At((int)(u * d.Print.W), (int)(v * d.Print.H)) is > 0 and var dot) c = d.Print.Colours[dot - 1];
            }
        return c;
    }

    /// <summary>A square of the floor covering [m].</summary>
    public const double Square = 0.3;
    /// <summary>A tile of the wall [m], and the height the hands were at.</summary>
    public const double Tile = 0.15, Hands = 1.36;

    /// <summary>(The game's shader does the same: game/src/Debug/WallPaint.cs.)</summary>
    private static Vec3 Wall(Finish f, double along, double z, Vec3 bare)
    {
        double chips = 0.6 * Smooth(along * 5, z * 5) + 0.4 * Smooth(along * 19 + 7, z * 19);
        double least = 0.93 - f.Wear * (0.22 + 0.30 * Math.Exp(-z / 0.25));
        if (f.Rubbed)
        {
            double off = (z - Hands - 0.05 * (Smooth(along * 0.9, 3.5) - 0.5)) / 0.085;
            least -= 0.85 * Math.Exp(-off * off);
        }
        if (chips > least) return bare;
        Vec3 c;
        if (f.High > 0 && z < f.High)
        {
            c = f.Dado;
            if (f.Tiles && (Frac(along / Tile) < 0.06 || Frac(z / Tile) < 0.06)) c *= 0.45;
        }
        else if (f.High > 0 && z < f.High + f.Thick) c = f.Warning ? Frac((along + z) / 0.24) < 0.5 ? new(0.66, 0.46, 0.05) : new(0.03, 0.03, 0.03) : f.Line;
        else c = f.Upper;
        if (f.Residue && z < 0.10 + 0.22 * Smooth(along * 2.3, 11.5)) c = c * 0.45 + new Vec3(0.46, 0.44, 0.24) * 0.55;
        // (water ran down it)
        double run = Smooth(along * 7, 0.5) - 0.62;
        if (run > 0) c *= 1 - 0.9 * run * Smooth(along * 1.3, z * 0.8);
        return c;
    }

    private static double Frac(double v) => v - Math.Floor(v);

    /// <summary>Smooth noise, 0…1.</summary>
    internal static double Smooth(double x, double y)
    {
        double i = Math.Floor(x), j = Math.Floor(y), u = x - i, v = y - j;
        (u, v) = (u * u * (3 - 2 * u), v * v * (3 - 2 * v));
        return (Hash((int)i, (int)j) * (1 - u) + Hash((int)i + 1, (int)j) * u) * (1 - v) + (Hash((int)i, (int)j + 1) * (1 - u) + Hash((int)i + 1, (int)j + 1) * u) * v;
    }

    private static double Hash(int a, int b)
    {
        uint h = unchecked((uint)(a * 374761393 + b * 668265263));
        h = unchecked((h ^ (h >> 13)) * 1274126177);
        return ((h ^ (h >> 16)) & 0xFFFF) / 65535.0;
    }
}
