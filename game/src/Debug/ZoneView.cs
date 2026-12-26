using System;
using Godot;
using LeftBelow.Base;
using LeftBelow.Base.Exploration;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Game.Debug;

/// <summary>The places the operator has closed, on the map: a red frame, hatched, and the one that is just being drawn.</summary>
public partial class ZoneView : MeshInstance3D
{
    private const float Hatch = 0.22f;
    private static readonly Color Line = new("#ff5823"), Fill = new Color("#ff5823") with { A = 0.13f }, Thin = new Color("#ff5823") with { A = 0.45f }, Draft = new("#ffd400");

    private readonly SiteMap _map;
    private readonly ImmediateMesh _mesh = new();
    private NoGoZone[]? _shown;
    private NoGoZone? _draft, _draftShown;
    private double _floor;

    public ZoneView(SiteMap map)
    {
        _map = map;
        Name = "Zones";
        Mesh = _mesh;
        CastShadow = ShadowCastingSetting.Off;
        MaterialOverride = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, NoDepthTest = true, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, RenderPriority = 1,
        };
    }

    public ZoneView() : this(new SiteMap()) { }

    /// <summary>The one under the operator's hand (null: none).</summary>
    public NoGoZone? Drawn { set => _draft = value; }

    public override void _Process(double delta)
    {
        double floor = (_map.FloorZ ?? 0) + 0.02;
        if (ReferenceEquals(_map.Zones, _shown) && _draft == _draftShown && Math.Abs(floor - _floor) < 0.02) return;
        (_shown, _draftShown, _floor) = (_map.Zones, _draft, floor);
        _mesh.ClearSurfaces();
        if (_shown.Length == 0 && _draft is null) return;
        _mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        foreach (NoGoZone z in _shown) Area(z, Fill);
        if (_draft is { } d) Area(d, Draft with { A = 0.12f });
        _mesh.SurfaceEnd();
        _mesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        foreach (NoGoZone z in _shown) Frame(z, Line, Thin);
        if (_draft is { } e) Frame(e, Draft, null);
        _mesh.SurfaceEnd();
    }

    private void Put(double x, double y, Color c)
    {
        _mesh.SurfaceSetColor(c);
        _mesh.SurfaceAddVertex(SimConvert.ToGodot(new Vec3(x, y, _floor)));
    }

    private void Area(NoGoZone z, Color c)
    {
        Put(z.Low.X, z.Low.Y, c); Put(z.High.X, z.Low.Y, c); Put(z.High.X, z.High.Y, c);
        Put(z.Low.X, z.Low.Y, c); Put(z.High.X, z.High.Y, c); Put(z.Low.X, z.High.Y, c);
    }

    private void Frame(NoGoZone z, Color c, Color? hatch)
    {
        void Stroke(double ax, double ay, double bx, double by, Color k) { Put(ax, ay, k); Put(bx, by, k); }
        Stroke(z.Low.X, z.Low.Y, z.High.X, z.Low.Y, c);
        Stroke(z.High.X, z.Low.Y, z.High.X, z.High.Y, c);
        Stroke(z.High.X, z.High.Y, z.Low.X, z.High.Y, c);
        Stroke(z.Low.X, z.High.Y, z.Low.X, z.Low.Y, c);
        if (hatch is not { } h) return;
        // x + y = s: on one raster for all of them
        for (double s = Math.Ceiling((z.Low.X + z.Low.Y) / Hatch) * Hatch; s < z.High.X + z.High.Y; s += Hatch)
        {
            double x0 = Math.Max(z.Low.X, s - z.High.Y), x1 = Math.Min(z.High.X, s - z.Low.Y);
            Stroke(x0, s - x0, x1, s - x1, h);
        }
    }
}
