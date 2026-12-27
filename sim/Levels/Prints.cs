using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

/// <summary>Makes what is stencilled, written, scratched and pasted on the walls, dot by dot: the same for the cameras and the game.</summary>
public static class Prints
{
    public static readonly Vec3 Black = new(0.025, 0.025, 0.025), Red = new(0.30, 0.035, 0.02), White = new(0.66, 0.66, 0.60), Coal = new(0.05, 0.045, 0.04), Chalk = new(0.60, 0.61, 0.58), Yellow = new(0.62, 0.44, 0.05),
        Dried = new(0.085, 0.022, 0.014), Powder = new(0.58, 0.57, 0.50), Scratch = new(0.62, 0.60, 0.55);

    /// <summary>Five dots across, seven down.</summary>
    private static readonly Dictionary<char, string> Font = new()
    {
        ['A'] = "01110 10001 10001 11111 10001 10001 10001", ['B'] = "11110 10001 10001 11110 10001 10001 11110", ['C'] = "01111 10000 10000 10000 10000 10000 01111", ['D'] = "11110 10001 10001 10001 10001 10001 11110",
        ['E'] = "11111 10000 10000 11110 10000 10000 11111", ['F'] = "11111 10000 10000 11110 10000 10000 10000", ['G'] = "01111 10000 10000 10011 10001 10001 01111", ['H'] = "10001 10001 10001 11111 10001 10001 10001",
        ['I'] = "01110 00100 00100 00100 00100 00100 01110", ['J'] = "00111 00010 00010 00010 00010 10010 01100", ['K'] = "10001 10010 10100 11000 10100 10010 10001", ['L'] = "10000 10000 10000 10000 10000 10000 11111",
        ['M'] = "10001 11011 10101 10101 10001 10001 10001", ['N'] = "10001 11001 10101 10101 10011 10001 10001", ['O'] = "01110 10001 10001 10001 10001 10001 01110", ['P'] = "11110 10001 10001 11110 10000 10000 10000",
        ['Q'] = "01110 10001 10001 10001 10101 10010 01101", ['R'] = "11110 10001 10001 11110 10100 10010 10001", ['S'] = "01111 10000 10000 01110 00001 00001 11110", ['T'] = "11111 00100 00100 00100 00100 00100 00100",
        ['U'] = "10001 10001 10001 10001 10001 10001 01110", ['V'] = "10001 10001 10001 10001 10001 01010 00100", ['W'] = "10001 10001 10001 10101 10101 11011 10001", ['X'] = "10001 10001 01010 00100 01010 10001 10001",
        ['Y'] = "10001 10001 01010 00100 00100 00100 00100", ['Z'] = "11111 00001 00010 00100 01000 10000 11111",
        ['0'] = "01110 10001 10011 10101 11001 10001 01110", ['1'] = "00100 01100 00100 00100 00100 00100 01110", ['2'] = "01110 10001 00001 00110 01000 10000 11111", ['3'] = "11110 00001 00001 01110 00001 00001 11110",
        ['4'] = "00010 00110 01010 10010 11111 00010 00010", ['5'] = "11111 10000 11110 00001 00001 10001 01110", ['6'] = "01110 10000 10000 11110 10001 10001 01110", ['7'] = "11111 00001 00010 00100 01000 01000 01000",
        ['8'] = "01110 10001 10001 01110 10001 10001 01110", ['9'] = "01110 10001 10001 01111 00001 00001 01110",
        ['.'] = "00000 00000 00000 00000 00000 00100 00100", [':'] = "00000 00100 00100 00000 00100 00100 00000", ['?'] = "01110 10001 00001 00110 00100 00000 00100", ['!'] = "00100 00100 00100 00100 00100 00000 00100",
        ['-'] = "00000 00000 00000 11111 00000 00000 00000", ['/'] = "00001 00001 00010 00100 01000 10000 10000", ['>'] = "00100 00010 11111 11111 11111 00010 00100", ['<'] = "00100 01000 11111 11111 11111 01000 00100",
    };

    /// <summary>Whether everything in it can be written.</summary>
    public static bool Writes(string text) { foreach (char c in text) if (c is not (' ' or '\n') && !Font.ContainsKey(c)) return false; return true; }

    /// <summary>Letters through a stencil: straight, with some of the paint gone.</summary>
    public static Print Stencil(string text, Vec3 colour, Rng rng, double gone = 0.10) => Letters(text, colour, rng, gone, 0, 1);

    /// <summary>The same by hand: no letter stands quite where the one before it did.</summary>
    public static Print Scrawl(string text, Vec3 colour, Rng rng) => Letters(text, colour, rng, 0.05, 2, 2);

    private static Print Letters(string text, Vec3 colour, Rng rng, double gone, int off, int fine)
    {
        string[] lines = text.Split('\n');
        int wide = 0;
        foreach (string s in lines) wide = Math.Max(wide, s.Length);
        int w = (6 * wide - 1) * fine + 2 * off, h = (9 * lines.Length - 2) * fine + 2 * off;
        var dots = new byte[w * h];
        for (int l = 0; l < lines.Length; l++)
        {
            int drift = 0;
            for (int k = 0; k < lines[l].Length; k++)
            {
                if (off > 0) drift = Math.Clamp(drift + (int)(3 * rng.NextDouble()) - 1, -off, off);
                int side = off > 0 ? (int)(3 * rng.NextDouble()) - 1 : 0;
                if (!Font.TryGetValue(lines[l][k], out string? g)) continue;
                for (int y = 0; y < 7; y++)
                    for (int x = 0; x < 5; x++)
                    {
                        if (g[6 * y + x] != '1') continue;
                        for (int b = 0; b < fine; b++)
                            for (int a = 0; a < fine; a++)
                            {
                                int px = (6 * k + x) * fine + a + off + side, py = (9 * l + y) * fine + b + off + drift;
                                if (px >= 0 && py >= 0 && px < w && py < h && rng.NextDouble() > gone) dots[py * w + px] = 1;
                            }
                    }
            }
        }
        return new Print { W = w, H = h, Dots = dots, Colours = new[] { colour } };
    }

    /// <summary>Strokes in fives, <paramref name="count"/> of them in rows of <paramref name="row"/> fives.</summary>
    public static Print Tally(int count, int row, Vec3 colour, Rng rng)
    {
        int fives = (count + 4) / 5, rows = (fives + row - 1) / row, w = 13 * Math.Min(row, fives), h = 14 * rows;
        var dots = new byte[w * h];
        for (int i = 0; i < count; i++)
        {
            int five = i / 5, x0 = 13 * (five % row) + 1, y0 = 14 * (five / row) + 1, k = i % 5;
            if (k < 4)
            {
                int x = x0 + 1 + 2 * k, top = (int)(2 * rng.NextDouble()), end = 9 + (int)(2 * rng.NextDouble()), bend = (int)(3 * rng.NextDouble()) - 1;
                for (int y = top; y <= end; y++) Dot(x + (y > 5 ? bend : 0), y0 + y);
            }
            else for (int s = 0; s <= 10; s++) Dot(x0 - 1 + s, y0 + 8 - (int)(0.7 * s));
        }
        void Dot(int x, int y) { if (x >= 0 && y >= 0 && x < w && y < h) dots[y * w + x] = 1; }
        return new Print { W = w, H = h, Dots = dots, Colours = new[] { colour } };
    }

    /// <summary>A stain, or powder that was poured there: dense in the middle, ragged outside.</summary>
    public static Print Blot(int w, int h, Vec3 colour, Rng rng, double dense = 0.75)
    {
        var dots = new byte[w * h];
        double at = 100 * rng.NextDouble();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double u = (x + 0.5) / w * 2 - 1, v = (y + 0.5) / h * 2 - 1, r = Math.Sqrt(u * u + v * v);
                double edge = 0.55 + 0.45 * Decor.Smooth(at + 2.2 * u, 2.2 * v);
                if (r < edge && rng.NextDouble() < dense * Math.Min(1, 3 * (edge - r) + 0.25)) dots[y * w + x] = 1;
            }
        return new Print { W = w, H = h, Dots = dots, Colours = new[] { colour } };
    }

    /// <summary>Pasted on the wall: a drawing over a line or two. A corner is torn off, damp got into it.</summary>
    /// <param name="drawing">Rows of dots: '.' paper, '#' ink, 'o' the second colour, 'x' the third.</param>
    public static Print Poster(IReadOnlyList<string> drawing, string text, Vec3 paper, Vec3 ink, Vec3 second, Vec3 third, Rng rng)
    {
        const int w = 47, h = 58;
        var dots = new byte[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) dots[y * w + x] = (byte)(x is 0 or w - 1 || y is 0 or h - 1 ? 2 : 1);
        int left = (w - 2 * drawing[0].Length) / 2;
        for (int y = 0; y < drawing.Count; y++)
            for (int x = 0; x < drawing[y].Length; x++)
                if (drawing[y][x] is '#' or 'o' or 'x')
                    for (int k = 0; k < 4; k++)
                        if (3 + 2 * y + k / 2 is var py && left + 2 * x + k % 2 is var px && py < h && px >= 0 && px < w) dots[py * w + px] = (byte)(drawing[y][x] switch { '#' => 2, 'o' => 3, _ => 4 });
        string[] lines = text.Split('\n');
        for (int l = 0; l < lines.Length; l++)
        {
            int x0 = (w - (6 * lines[l].Length - 1)) / 2, y0 = h - 9 * (lines.Length - l) - 1;
            for (int k = 0; k < lines[l].Length; k++)
                if (Font.TryGetValue(lines[l][k], out string? g))
                    for (int y = 0; y < 7; y++) for (int x = 0; x < 5; x++) if (g[6 * y + x] == '1' && x0 + 6 * k + x is >= 0 and < w and var px) dots[(y0 + y) * w + px] = 2;
        }
        // a corner is gone
        int torn = (int)(16 * rng.NextDouble()), which = (int)(4 * rng.NextDouble());
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int a = which % 2 == 0 ? x : w - 1 - x, b = which < 2 ? y : h - 1 - y;
                if (a + b < torn + 3 * Decor.Smooth(0.5 * x, 0.5 * y)) dots[y * w + x] = 0;
            }
        return new Print { W = w, H = h, Dots = dots, Colours = new[] { paper, ink, second, third } };
    }
}
