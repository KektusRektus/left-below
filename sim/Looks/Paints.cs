using System;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Looks;

/// <summary>Colours of things that are no level material (units and what is mounted on them), one place for the
/// simulated camera and for the game's own view. A paint is 0xRRGGBB with a bit on top, so 0 means none.</summary>
public static class Paints
{
    internal static int Of(int rgb) => rgb | 1 << 24;

    /// <summary>No colour but a mark: what is there is drawn elsewhere, cameras look on through it (<see cref="Levels.Prim.Drawn"/>).</summary>
    public const int Elsewhere = -1;
    /// <summary>With this bit it is as bright as it is painted, whatever shines on it.</summary>
    public const int Glow = 1 << 25;
    public static bool Glows(int paint) => paint > 0 && (paint & Glow) != 0;

    /// <summary>A colour that is part of the material's name, as tools/models/forge.py writes it ("steel#8e9296"). Lamps glow.</summary>
    public static int Named(string body, string material)
    {
        int at = material.IndexOf('#');
        int rgb = at < 0 ? 0x808080 : System.Convert.ToInt32(material[(at + 1)..], 16);
        return Of(rgb) | (material.StartsWith("lamp") ? Glow : 0);
    }

    public static readonly int Shell = Of(0x8C9199), Limb = Of(0x29292E), WalkerLeg = Of(0xE6EBF2), Tube = Of(0x403D38),
        LidarTower = Of(0x1F1F24), LidarHead = Of(0x525459),
        TurretBase = Of(0x161616), TurretGun = Of(0x505050), TurretLens = Of(0x1D3A4A),
        Satin = Of(0x808280), Red = Of(0xC01818);

    public static int Lidar(string body, string material) => body == "tower" ? LidarTower : LidarHead;
    public static int Turret(string body, string material) => material.StartsWith("Glass") ? TurretLens : material.EndsWith("dark") ? TurretBase : TurretGun;

    /// <summary>A part by the name its material has in the CAD.</summary>
    public static int Cad(string body, string material) => material.StartsWith("ABS") ? Red : material.Contains("Satin") ? Satin : Turret(body, material);

    /// <summary>As on a screen (sRGB), 0..1.</summary>
    public static (double R, double G, double B) Screen(int paint) => ((paint >> 16 & 255) / 255.0, (paint >> 8 & 255) / 255.0, (paint & 255) / 255.0);

    /// <summary>What it throws back of the light, linear 0..1.</summary>
    public static Vec3 Linear(int paint)
    {
        var (r, g, b) = Screen(paint);
        return new Vec3(Math.Pow(r, 2.2), Math.Pow(g, 2.2), Math.Pow(b, 2.2));
    }
}
