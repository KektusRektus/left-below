using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Robots.Payloads;

/// <summary>Where a weapon that is fixed to the hull hits: a point in the body frame, and how wide it scatters there. The unit aims by
/// turning, so this never changes; the terminal draws it over the camera's picture.</summary>
/// <param name="At">Where the shot is after <paramref name="Range"/> [m, body frame].</param>
/// <param name="Spread">Radius of what it covers there [m].</param>
public sealed record Aim(string Weapon, Vec3 At, double Range, double Spread)
{
    /// <summary>The distance the sights are set to [m]: about where a contact is when one has to fire.</summary>
    public const double SetTo = 4;

    /// <summary>The fixed weapons of a unit. (The turret aims itself.)</summary>
    public static List<Aim> Of(WalkerParams p)
    {
        var l = new List<Aim>();
        Vec3 size = p.Chassis.BodySize;
        if (p.Shotgun is { } g) l.Add(new("GUN", g.Muzzle + Vec3.UnitX * SetTo, SetTo, SetTo * Math.Tan(g.Spread)));
        if (p.Loadout.Launcher is { } n)
        {
            // (it flies in an arc)
            double vx = n.Speed * Math.Cos(n.Elevation), t = SetTo / vx;
            l.Add(new("GRENADE", World.LauncherMuzzle(size) + new Vec3(SetTo, 0, n.Speed * Math.Sin(n.Elevation) * t - 0.5 * 9.81 * t * t), SetTo, 0));
        }
        if (p.Loadout.Flamer is { } f) l.Add(new("FLAMER", p.Tof.Position + Vec3.UnitX * f.Range, f.Range, f.Range * Math.Tan(f.Spread)));
        return l;
    }
}
