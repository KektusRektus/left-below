using System;
using Saltopto.Sim.Numerics;

namespace Saltopto.Sim.Looks;

/// <summary>Colours of things that are no level material (units and what is mounted on them), one place for the
/// simulated camera and for the game's own view. A paint is 0xRRGGBB with a bit on top, so 0 means none.</summary>
public static class Paints
{
    private static int Of(int rgb) => rgb | 1 << 24;

    public static readonly int Shell = Of(0x8C9199), Limb = Of(0x29292E), WalkerLeg = Of(0xE6EBF2), Nose = Of(0xD01010), Tube = Of(0x403D38),
        HopperHull = Of(0xD9CCB3), HopperProp = Of(0x4D4D59), LidarTower = Of(0x1F1F24), LidarHead = Of(0x525459),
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
