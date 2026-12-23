using System.Collections.Generic;
using Godot;
using Saltopto.Base;
using Saltopto.Sim.Numerics;

namespace Saltopto.Game.Debug;

/// <summary>
/// The site's one point cloud (<see cref="SiteMap"/>): everything any unit's sensors saw, in one colour scheme by
/// height. One per floor; the units' own views (<see cref="BaseMapView"/>) add the units and their surfaces.
/// </summary>
public partial class SiteMapView : MeshInstance3D
{
    /// <summary>How long a new cloud is not older than while things come in [s].</summary>
    private const double Every = 0.4;

    /// <summary>Time for it in one picture [ms].</summary>
    private const double Share = 1.5;

    private readonly SiteMap _map;
    private IEnumerator<bool>? _work;
    private double _wait;
    private bool _stale = true;
    private Vec3 _drawnAt;
    private int _budget = 50_000;
    private BaseMapView.Palette _palette = BaseMapView.Palette.Lidar;

    public SiteMapView(SiteMap map)
    {
        _map = map;
        Name = "SiteMap";
        CastShadow = ShadowCastingSetting.Off;
        MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, UsePointSize = true, PointSize = 3 };
    }

    public SiteMapView() : this(new SiteMap()) { }

    public SiteMap Map => _map;
    /// <summary>The unit the operator drives: far points are thinned around it.</summary>
    public Vec3 Centre { get; set; }
    /// <summary>What is drawn of the map, for every unit on the floor.</summary>
    public BaseMapView.Mode Shown { get; set; } = BaseMapView.Mode.Points;
    /// <summary>Most points drawn (0 = all), far ones thinned first (see <see cref="CloudThinning"/>).</summary>
    public int Budget { get => _budget; set { if (value != _budget) { _budget = value; _stale = true; } } }
    public BaseMapView.Palette Colours { get => _palette; set { if (value != _palette) { _palette = value; _stale = true; } } }

    public override void _Process(double delta)
    {
        Visible = Shown is BaseMapView.Mode.Points or BaseMapView.Mode.Both;
        _wait -= delta;
        if (_wait > 0) return;
        bool moved = _budget > 0 && _map.Count > _budget && (Centre - _drawnAt).Length > 1;
        using var _ = Perf.Of("cloud");
        // a little in every picture, so that a big map does not hold up any
        bool fresh = false;
        long begun = System.Diagnostics.Stopwatch.GetTimestamp();
        _work ??= _map.Refreshing().GetEnumerator();
        while (true)
        {
            if (!_work.MoveNext()) { _work = null; break; }
            if (_work.Current) { fresh = true; _work = null; break; }
            if (System.Diagnostics.Stopwatch.GetElapsedTime(begun).TotalMilliseconds > Share) return;
        }
        if (!fresh && !_stale && !moved) return;
        _wait = Every;
        _stale = false;
        _drawnAt = Centre;
        float[] p = _map.Points;
        if (_map.Count == 0) { Mesh = null; return; }
        float floor = (float)(_map.FloorZ ?? 0);
        var verts = new List<Vector3>(_map.Count);
        var colors = new List<Color>(_map.Count);
        foreach (int i in CloudThinning.Select(_map.Count, k => new Vec3(p[k * 3], p[k * 3 + 1], p[k * 3 + 2]), Centre, _budget))
        {
            // sim (x, y, z) -> Godot (x, z, -y), see SimConvert
            verts.Add(new Vector3(p[i * 3], p[i * 3 + 2], -p[i * 3 + 1]));
            colors.Add(BaseMapView.ColourOf(_palette, p[i * 3 + 2], floor));
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Points, arrays);
        Mesh = mesh;
    }
}
