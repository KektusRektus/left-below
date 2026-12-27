using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

/// <summary>The same place in units <paramref name="scale"/> times as long: a body made for one size can be run at
/// another (see <c>HeavyWalker</c>).</summary>
public sealed class ScaledTerrain : ITerrain
{
    private readonly ITerrain _t;
    private readonly double _s, _i;

    public ScaledTerrain(ITerrain terrain, double scale)
    {
        _t = terrain;
        _s = scale;
        _i = 1 / scale;
    }

    public double Height(double x, double y) => _t.Height(x * _s, y * _s) * _i;
    public Vec3 Normal(double x, double y) => _t.Normal(x * _s, y * _s);
    public int MaterialAt(double x, double y) => _t.MaterialAt(x * _s, y * _s);
    public Contact? Contact(Vec3 p) => _t.Contact(p * _s) is { } c ? c with { Depth = c.Depth * _i } : null;
    public bool SolidAt(Vec3 p) => _t.SolidAt(p * _s);
    public RayHit? RayAll(Vec3 origin, Vec3 dir, double tMax, Rng? rng) => _t.RayAll(origin * _s, dir, tMax * _s, rng) is { } h ? h with { T = h.T * _i } : null;
    public RayHit? RayFirm(Vec3 origin, Vec3 dir, double tMax) => _t.RayFirm(origin * _s, dir, tMax * _s) is { } h ? h with { T = h.T * _i } : null;
    public double TopAt(double x, double y) => _t.TopAt(x * _s, y * _s) * _i;
}
