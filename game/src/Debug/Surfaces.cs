using System;
using Godot;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Game.Debug;

/// <summary>Coarse textures for bare concrete, made here instead of loaded: 2.5 cm to a dot, laid on in world coordinates, so
/// no wall needs coordinates of its own. They only darken the colour underneath.</summary>
public static class Surfaces
{
    private const int Size = 128;
    private const float Metres = 3.2f;
    private static ImageTexture? _wall, _floor, _paint, _cloth;

    /// <summary>Cast against boards: joints of the shuttering, holes of the ties, streaks where water ran down.</summary>
    public static ImageTexture Wall => _wall ??= Make(11, (x, y, rng, k) =>
    {
        if (y % 64 == 0 || x == (y < 64 ? 0 : 64)) k *= 0.62;
        else if (y % 64 == 1) k *= 1.08;
        int tx = Math.Abs(x % 64 - 32), ty = y % 64;
        if (tx is 16 or 17 && ty is 16 or 17 or 47 or 48) k *= 0.5;
        return k;
    }, streaks: true);

    /// <summary>Screed: blotches, a joint cut every 3.2 m, a crack.</summary>
    public static ImageTexture Floor => _floor ??= Make(23, (x, y, rng, k) =>
    {
        if (x == 0 || y == 0) k *= 0.6;
        double crack = 70 + 9 * Math.Sin(x * 2 * Math.PI / Size) + 4 * Math.Sin(x * 10 * Math.PI / Size) + (Hash(x / 3, 5, 77) - 0.5) * 4;
        if (x is > 14 and < 96 && Math.Abs(y - crack) < 0.7) k *= 0.55;
        return k;
    }, streaks: false);

    /// <summary>Old paint on steel: rubbed, chipped, with runs of dirt.</summary>
    public static ImageTexture Paint => _paint ??= Make(37, (x, y, rng, k) =>
    {
        double chips = Smooth(x, y, 32, 41) * 0.35 + Smooth(x, y, 4, 43) * 0.65;
        return chips > 0.835 ? k * 0.55 : chips > 0.80 ? k * 1.10 : k;
    }, streaks: true);

    /// <summary>Canvas: a coarse weave, faded in patches.</summary>
    public static ImageTexture Cloth => _cloth ??= Make(53, (x, y, rng, k) => k * ((x + y) % 2 == 0 ? 1.0 : 0.9), streaks: false);

    /// <summary>Lays a texture on a material, whatever shape it is on.</summary>
    /// <param name="metres">What one repeat of it covers.</param>
    public static void Lay(StandardMaterial3D m, Texture2D texture, float metres = Metres)
    {
        m.AlbedoTexture = texture;
        m.TextureFilter = BaseMaterial3D.TextureFilterEnum.NearestWithMipmaps;
        m.Uv1Triplanar = m.Uv1WorldTriplanar = true;
        m.Uv1TriplanarSharpness = 8;
        m.Uv1Scale = Vector3.One / metres;
    }

    private static ImageTexture Make(int seed, Func<int, int, Rng, double, double> marks, bool streaks)
    {
        var rng = new Rng(seed);
        Image image = Image.CreateEmpty(Size, Size, false, Image.Format.Rgb8);
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                double k = 0.86 + 0.20 * (Smooth(x, y, 32, seed) - 0.5) + 0.16 * (Smooth(x, y, 8, seed + 1) - 0.5) + 0.12 * (rng.NextDouble() - 0.5);
                if (streaks) k -= 0.16 * Math.Max(0, Smooth(x, 0, 4, seed + 2) - 0.6) / 0.4 * Smooth(x, y, 64, seed + 3);
                if (rng.NextDouble() < 0.012) k *= 0.7; // (blowholes)
                k = marks(x, y, rng, k);
                float v = (float)Math.Clamp(Math.Round(k * 16) / 16, 0, 1);
                image.SetPixel(x, y, new Color(v, v * 0.995f, v * 0.985f));
            }
        image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }

    /// <summary>Smooth noise in 0…1 that goes on at the edges.</summary>
    private static double Smooth(int x, int y, int cell, int seed)
    {
        int n = Size / cell, i = x / cell, j = y / cell;
        double u = (double)(x % cell) / cell, v = (double)(y % cell) / cell;
        (u, v) = (u * u * (3 - 2 * u), v * v * (3 - 2 * v));
        double At(int a, int b) => Hash(a % n, b % n, seed);
        return (At(i, j) * (1 - u) + At(i + 1, j) * u) * (1 - v) + (At(i, j + 1) * (1 - u) + At(i + 1, j + 1) * u) * v;
    }

    private static double Hash(int a, int b, int seed)
    {
        uint h = (uint)(a * 374761393 + b * 668265263 + seed * 1442695041);
        h = (h ^ (h >> 13)) * 1274126177;
        return ((h ^ (h >> 16)) & 0xFFFF) / 65535.0;
    }
}
