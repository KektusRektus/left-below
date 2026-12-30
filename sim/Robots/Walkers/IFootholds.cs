using System;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Robots.Walkers;

/// <summary>Decides where a foot may go: the ground point at or near the wanted spot, or null if there is no safe
/// ground there (no data, too steep, a hole, a no-step zone).</summary>
public interface IFootholds
{
    Vec3? Choose(Vec2 wanted, Vec3 from);
    /// <summary>The same in a tight gap, where feet have to go right next to the walls.</summary>
    Vec3? ChooseTight(Vec2 wanted, Vec3 from) => Choose(wanted, from);
    /// <summary>The operator forces the way: whatever ground is there, however poor.</summary>
    Vec3? ChooseAny(Vec2 wanted, Vec3 from) => Choose(wanted, from);
    /// <summary>How high what lies there reaches, for a foot swung over it from <paramref name="fromZ"/> [m].</summary>
    double Over(Vec2 at, double fromZ);
    /// <summary>Which way the ground there faces (null: ask the ground itself).</summary>
    Vec3? Normal(Vec3 at) => null;
    /// <summary>It knows only what the unit does (else the truth): whether something is in the way is then a question for its
    /// memory, not for the world.</summary>
    bool BySight => false;
    /// <summary>Foot <paramref name="leg"/> came down there and stands.</summary>
    void Touched(int leg, Vec3 at) { }
    /// <summary>It ran into something there on its way <paramref name="along"/>.</summary>
    void Bumped(Vec3 at, Vec3 along) { }
    /// <summary>It reached down as far as that and found nothing.</summary>
    void Missed(Vec3 at) { }
}

/// <summary>
/// Simulation-only footholds from the true terrain: any spot is fine, its height is the true ground height. With
/// <paramref name="forbidden"/> it refuses spots (tests: a planner that knows where the pits are). For a body by itself,
/// in tests and labs; a unit with sensors goes by <see cref="Firmware.FeltFootholds"/>.
/// </summary>
public sealed class TerrainFootholds : IFootholds
{
    private readonly ITerrain _terrain;
    private readonly Func<Vec2, bool>? _forbidden;

    public TerrainFootholds(ITerrain terrain, Func<Vec2, bool>? forbidden = null)
    {
        _terrain = terrain;
        _forbidden = forbidden;
    }

    /// <summary>How far from a drop or a ledge a foothold must be [m].</summary>
    public const double EdgeMargin = 0.03;

    /// <summary>Room a body needs over the ground to walk under something [m].</summary>
    private const double Headroom = 0.21;

    public Vec3? Choose(Vec2 wanted, Vec3 from) => Choose(wanted, from, EdgeMargin, 0.05);

    public Vec3? ChooseTight(Vec2 wanted, Vec3 from)
    {
        // a wall right beside the foot is fine (a few millimetres off it), a drop is not
        if (Choose(wanted, from, 0.004, 0.05) is not Vec3 z) return null;
        for (int k = 0; k < 4; k++)
        {
            double a = k * Math.PI / 2;
            if (Top(wanted.X + EdgeMargin * Math.Cos(a), wanted.Y + EdgeMargin * Math.Sin(a), from.Z) < z.Z - 0.05) return null;
        }
        return z;
    }

    public Vec3? ChooseAny(Vec2 wanted, Vec3 from) => new Vec3(wanted.X, wanted.Y, Top(wanted.X, wanted.Y, from.Z));

    public double Over(Vec2 at, double fromZ) => Top(at.X, at.Y, fromZ);

    private Vec3? Choose(Vec2 wanted, Vec3 from, double margin, double step)
    {
        if (_forbidden?.Invoke(wanted) == true) return null;
        double z = Top(wanted.X, wanted.Y, from.Z);
        // not right at the brink of a drop or a ledge: a foot there would slip off the edge
        for (int k = 0; k < 4; k++)
        {
            double a = k * Math.PI / 2;
            if (Math.Abs(Top(wanted.X + margin * Math.Cos(a), wanted.Y + margin * Math.Sin(a), from.Z) - z) > step) return null;
        }
        return new Vec3(wanted.X, wanted.Y, z);
    }

    /// <summary>The top of what is there; under something the body can walk under (a lintel, a bed), the ground.</summary>
    private double Top(double x, double y, double fromZ)
    {
        double t = _terrain.TopAt(x, y);
        if (t < fromZ + Headroom) return t;
        double g = _terrain.Height(x, y);
        // (a height field that itself rises, and walls, stay what they are)
        if (g > fromZ + 0.1) return t;
        var o = new Vec3(x, y, Math.Max(g, fromZ) + 0.1);
        if (_terrain.SolidAt(o)) return t;
        double floor = _terrain.RayFirm(o, new Vec3(0, 0, -1), 2) is { } d ? o.Z - d.T : g;
        double up = _terrain.RayFirm(o, Vec3.UnitZ, Headroom) is { } u ? o.Z + u.T : double.MaxValue;
        return up - floor >= Headroom - 0.015 ? floor : t;
    }
}
