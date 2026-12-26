using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Robots.Payloads;

/// <summary>Where a weapon that is fixed to the hull hits: a point in the body frame, and how wide it scatters there. Sideways
/// the unit aims by turning, up and down with the tilt of its <see cref="Gimbal"/>; the terminal draws it over the camera's picture.</summary>
/// <param name="At">Where the shot is after <paramref name="Range"/> [m, body frame].</param>
/// <param name="Spread">Radius of what it covers there [m].</param>
public sealed record Aim(string Weapon, Vec3 At, double Range, double Spread)
{
    /// <summary>The distance the sights are set to [m]: about where a contact is when one has to fire.</summary>
    public const double SetTo = 4;

    /// <summary>The fixed weapons of a unit. (The turret aims itself.)</summary>
    public static List<Aim> Of(WalkerParams p, double tilt = 0)
    {
        Vec3 ahead = Gimbal.Turn(tilt) * Vec3.UnitX;
        var l = new List<Aim>();
        Vec3 size = p.Chassis.BodySize;
        if (p.Shotgun is { } g) l.Add(new("GUN", Gimbal.Muzzle(g.Muzzle, tilt) + ahead * SetTo, SetTo, SetTo * Math.Tan(g.Spread)));
        if (p.Loadout.Launcher is { } n)
        {
            // (it flies in an arc)
            double up = n.Elevation + tilt, t = SetTo / n.Speed;
            l.Add(new("GRENADE", Gimbal.Muzzle(World.LauncherMuzzle(size), tilt) + new Vec3(SetTo * Math.Cos(up), 0, SetTo * Math.Sin(up) - 0.5 * 9.81 * t * t), SetTo, 0));
        }
        if (p.Loadout.Flamer is { } f) l.Add(new("FLAMER", p.Tof.Position + ahead * f.Range, f.Range, f.Range * Math.Tan(f.Spread)));
        return l;
    }
}
