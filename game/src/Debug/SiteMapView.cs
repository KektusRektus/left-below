using System.Collections.Generic;
using Godot;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Game.Debug;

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
    private float[] _snapped = System.Array.Empty<float>();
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
        MaterialOverride = Dots;
        Dots.SetShaderParameter("dot", _dot);
        Dots.SetShaderParameter("fine_near", _fineNear);
    }

    /// <summary>The dots of the map. A dot is as wide as set; with <c>fine_near</c> it shrinks the nearer it is than <c>REF</c> metres, so what is close
    /// does not hide what is behind.</summary>
    internal ShaderMaterial Dots { get; } = new()
    {
        Shader = new Shader
        {
            Code = """
                shader_type spatial;
                render_mode unshaded, shadows_disabled;
                uniform float dot = 3.0;
                uniform float cut = 1000.0;
                uniform bool fine_near = true;
                const float REF = 8.0;
                varying vec3 colour;
                void vertex() {
                    colour = COLOR.rgb;
                    float away = PROJECTION_MATRIX[3][3] > 0.5 ? REF : length((MODELVIEW_MATRIX * vec4(VERTEX, 1.0)).xyz); // (a plan has no near and far)
                    if (VERTEX.y > cut) VERTEX = vec3(0.0, -1000.0, 0.0);
                    POINT_SIZE = max(1.0, dot * (fine_near ? clamp(away / REF, 0.25, 1.0) : 1.0));
                }
                void fragment() {
                    ALBEDO = OUTPUT_IS_SRGB ? colour : mix(pow((colour + 0.055) / 1.055, vec3(2.4)), colour / 12.92, lessThan(colour, vec3(0.04045)));
                }
                """,
        },
    };

    private int _oldFrom, _things = -1;
    private float _dot = 3;
    private bool _fineNear = true;
    private double _raster;
    /// <summary>Width of a dot [pixels].</summary>
    public float Dot { get => _dot; set { if (value != _dot) Dots.SetShaderParameter("dot", _dot = value); } }
    /// <summary>What is higher than this is left out [m].</summary>
    public float Cut { set => Dots.SetShaderParameter("cut", value); }
    /// <summary>What is from an earlier run is as bright as the rest.</summary>
    public bool OldBright { get; set; }
    /// <summary>Near dots are drawn smaller than far ones.</summary>
    public bool FineNear { get => _fineNear; set { if (value != _fineNear) Dots.SetShaderParameter("fine_near", _fineNear = value); } }
    /// <summary>The dots lie on a fixed raster of this size [m]; 0: where they were measured.</summary>
    public double Raster { get => _raster; set { if (value != _raster) { _raster = value; _stale = true; } } }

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
        bool moved = _budget > 0 && _snapped.Length / 3 > _budget && (Centre - _drawnAt).Length > 1;
        int things = _map.MovablesVersion;
        if (!_fresh && !_stale && !moved && things == _things) return;
        _things = things;
        float floor = (float)(_map.FloorZ ?? 0);
        if (_fresh || _stale)
        {
            (float[] all, int old) = (_map.Points, 3 * _map.OldFrom);
            if (_raster > 0)
            {
                float[] now = CloudRaster.Snap(all[..old], _raster, floor), then = CloudRaster.Snap(all[old..], _raster, floor);
                (all, old) = ([.. now, .. then], now.Length);
            }
            (_snapped, _oldFrom) = (all, old / 3);
        }
        _fresh = _stale = false;
        _drawnAt = Centre;
        float[] p = _snapped;
        int count = p.Length / 3;
        var verts = new List<Vector3>(count);
        var colors = new List<Color>(count);
        foreach (int i in CloudThinning.Select(count, k => new Vec3(p[k * 3], p[k * 3 + 1], p[k * 3 + 2]), Centre, _budget))
        {
            // sim (x, y, z) -> Godot (x, z, -y), see SimConvert
            verts.Add(new Vector3(p[i * 3], p[i * 3 + 2], -p[i * 3 + 1]));
            Color c = BaseMapView.ColourOf(_palette, p[i * 3 + 2], floor);
            colors.Add(OldBright || i < _oldFrom ? c : c.Darkened(0.55f)); // (from an earlier run)
        }
        // what can be pushed about is shown like the rest, though nothing is matched against it
        List<Vec3> about = _map.Movables();
        var loose = new float[3 * about.Count];
        for (int i = 0; i < about.Count; i++) (loose[3 * i], loose[3 * i + 1], loose[3 * i + 2]) = ((float)about[i].X, (float)about[i].Y, (float)about[i].Z);
        if (_raster > 0) loose = CloudRaster.Snap(loose, _raster, floor);
        for (int i = 0; i < loose.Length; i += 3)
        {
            verts.Add(new Vector3(loose[i], loose[i + 2], -loose[i + 1]));
            colors.Add(BaseMapView.ColourOf(_palette, loose[i + 2], floor));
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
