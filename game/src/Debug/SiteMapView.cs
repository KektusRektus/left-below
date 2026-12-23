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

    private readonly SiteMap _map;
    private IEnumerator<bool>? _work;
    private double _wait;
    private bool _wanted, _fresh;
    private Vector3[]? _verts;
    private Color[] _colours = System.Array.Empty<Color>();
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
    /// <summary>The thread that makes the cloud (<see cref="Work"/>).</summary>
    public SimThread? Runner { get; set; }
    /// <summary>The unit the operator drives: far points are thinned around it.</summary>
    public Vec3 Centre { get; set; }
    /// <summary>What is drawn of the map, for every unit on the floor.</summary>
    public BaseMapView.Mode Shown { get; set; } = BaseMapView.Mode.Points;
    /// <summary>Most points drawn (0 = all), far ones thinned first (see <see cref="CloudThinning"/>).</summary>
    public int Budget { get => _budget; set { if (value != _budget) { _budget = value; _stale = true; } } }
    public BaseMapView.Palette Colours { get => _palette; set { if (value != _palette) { _palette = value; _stale = true; } } }

    /// <summary>Goes on with the next cloud for about <paramref name="ms"/>, down to the points and colours to be drawn. Runs
    /// beside the pictures.</summary>
    public void Work(double ms)
    {
        if (!_wanted || _verts is not null) return;
        long begun = System.Diagnostics.Stopwatch.GetTimestamp();
        _work ??= _map.Refreshing().GetEnumerator();
        while (true)
        {
            if (!_work.MoveNext()) { _work = null; break; }
            if (_work.Current) { _fresh = true; _work = null; break; }
            if (System.Diagnostics.Stopwatch.GetElapsedTime(begun).TotalMilliseconds > ms) return;
        }
        bool moved = _budget > 0 && _map.Count > _budget && (Centre - _drawnAt).Length > 1;
        if (!_fresh && !_stale && !moved) return;
        _fresh = _stale = false;
        _drawnAt = Centre;
        float[] p = _map.Points;
        float floor = (float)(_map.FloorZ ?? 0);
        var verts = new List<Vector3>(_map.Count);
        var colors = new List<Color>(_map.Count);
        foreach (int i in CloudThinning.Select(_map.Count, k => new Vec3(p[k * 3], p[k * 3 + 1], p[k * 3 + 2]), Centre, _budget))
        {
            // sim (x, y, z) -> Godot (x, z, -y), see SimConvert
            verts.Add(new Vector3(p[i * 3], p[i * 3 + 2], -p[i * 3 + 1]));
            colors.Add(BaseMapView.ColourOf(_palette, p[i * 3 + 2], floor));
        }
        _colours = colors.ToArray();
        _verts = verts.ToArray();
    }

    public override void _Process(double delta)
    {
        Visible = Shown is BaseMapView.Mode.Points or BaseMapView.Mode.Both;
        _wait -= delta;
        if (_wait > 0 || Runner is { Busy: true }) return;
        _wanted = GetParent() is Node3D { Visible: true }; // (another floor's can wait)
        if (_verts is null) return;
        using var _ = Perf.Of("cloud");
        _wait = Every;
        _wanted = false;
        (Vector3[] verts, _verts) = (_verts, null);
        if (verts.Length == 0) { Mesh = null; return; }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Color] = _colours;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Points, arrays);
        Mesh = mesh;
    }
}
