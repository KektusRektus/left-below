using System.Collections.Generic;
using Godot;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Game.Debug;

/// <summary>
/// One unit on the map as the operator would see it: built only from received packets. The surface triangles from its
/// 8x8 zone grids (<see cref="BaseStation.TakeChunkUpdates"/>; the points of all units together are drawn by
/// <see cref="SiteMapView"/>), and the robot
/// where the base station believes it is (from the last packets, run on to now and corrected by scan matching, so it moves smoothly). That
/// pose and the map share one frame; the true robot does not (reference: <c>robotM</c> at <c>sim.lastRx</c>).
/// </summary>
public partial class BaseMapView : Node3D
{
    public enum Mode { Points, Surface, Both, Off }

    private BaseStation _station;
    private int _serial = -1;
    private readonly MeshInstance3D _pending;
    private readonly Node3D _surfaceRoot;
    private readonly Node3D _ghost;
    private readonly Dictionary<int, MeshInstance3D> _chunks = new();
    private readonly StandardMaterial3D _surfaceMaterial = new()
    {
        VertexColorUseAsAlbedo = true, Roughness = 0.9f, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };

    /// <summary>The site's cloud, shared by the units on the floor: what is shown of it holds for all of them.</summary>
    public SiteMapView Cloud { get; }
    public Mode Shown => Cloud.Shown;

    /// <summary>Lidar: smooth blue-to-yellow by height. Workspace: hard height bands in the terminal's neutral
    /// workspace colours (Cassette Terminal <c>ws-*</c>, docs/UI.md).</summary>
    public enum Palette { Lidar, Workspace }

    public Palette Colours
    {
        get => _palette;
        set
        {
            _palette = value;
            Cloud.Colours = value;
            _serial = -1; // redraw the points (surface chunks take the new colours as they are updated)
            _ghostMaterial.AlbedoColor = value == Palette.Workspace ? WorkspaceRobot : new Color(0.3f, 0.95f, 1f);
            foreach (var (paint, m) in _inks) m.SetShaderParameter("tint", Tint(paint));
        }
    }
    private Palette _palette = Palette.Lidar;
    private static readonly StandardMaterial3D _ghostMaterial = new() { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.3f, 0.95f, 1f) };

    /// <summary>Workspace bands, from the floor up: floor (ws-axis), low clutter (ws-sel), waist high (ws-dim), head
    /// high (ws-ink), above (ws-muted).</summary>
    public static readonly Color[] WorkspaceBands =
    {
        new("#3b5468"), new("#3fc6ff"), new("#ffb020"), new("#e6edf3"), new("#7c8b99"),
    };
    public static readonly float[] WorkspaceLimits = { 0.08f, 0.4f, 1.0f, 1.8f };
    /// <summary>The unit where the base station believes it is (ws-edit) and a spin scan in progress (ws-hover).</summary>
    public static readonly Color WorkspaceRobot = new("#ffd400");
    public static readonly Color WorkspacePending = new("#9ad8ff");

    private Color ColourOf(float z, float floor) => ColourOf(_palette, z, floor);

    public static Color ColourOf(Palette palette, float z, float floor)
    {
        if (palette == Palette.Lidar) return HeightColor(z, floor);
        float h = z - floor;
        for (int i = 0; i < WorkspaceLimits.Length; i++)
            if (h < WorkspaceLimits[i]) return WorkspaceBands[i];
        return WorkspaceBands[^1];
    }

    public BaseMapView(BaseStation station, SiteMapView cloud)
    {
        Cloud = cloud;
        _station = station;
        Name = "BaseMap";
        _surfaceRoot = new Node3D { Name = "Surface" };
        _pending = new MeshInstance3D { Name = "PendingSpin", MaterialOverride = cloud.Dots, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _fresh = new MeshInstance3D { Name = "Fresh", MaterialOverride = cloud.Dots, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _ghost = BuildGhost();
    }

    /// <summary>The robot as the base station knows it (follow this when the true level is hidden).</summary>
    public Node3D Robot => _ghost;
    /// <summary>The unit goes by itself (false: carried by another one, not drawn on its own).</summary>
    public bool Afoot { get; set; } = true;

    /// <summary>The follow target (the camera follows it); the robot itself is drawn by <see cref="DrawWire"/>.</summary>
    private static Node3D BuildGhost() => new() { Name = "BaseRobot", Visible = false };

    private readonly MeshInstance3D _wire = new() { Name = "RobotWire", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    private readonly ImmediateMesh _wireMesh = new();
    private object? _wirePacket;
    private static readonly LeftBelow.Sim.Robots.HopperParams HopperDesign = new();
    /// <summary>What the unit sent in looks like (the operator knows what went in); null: the hopper.</summary>
    public LeftBelow.Sim.Robots.Locomotion.ChassisParams? Design { get; set; }

    /// <summary>The unit is filled in under its wireframe (false where the true one is shown in the same place).</summary>
    public bool Filled { get => _filled; set { _filled = value; _wirePacket = null; } }
    private bool _filled = true;
    private LeftBelow.Sim.Looks.ChassisModel? _model;
    private ModelNodes? _fill;
    private Node3D? _fillRoot;

    private static readonly Shader DrawnShader = new()
    {
        Code = "shader_type spatial;\nrender_mode unshaded;\nuniform vec3 tint : source_color;\nvoid fragment() { vec3 n = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz); ALBEDO = tint * (0.62 + 0.38 * n.y + 0.16 * n.x); }",
    };
    private static readonly Dictionary<int, ShaderMaterial> _inks = new();

    /// <summary>A paint as the map draws it: how bright it is, in the colour units have there.</summary>
    private static Color Tint(int paint)
    {
        var (r, g, b) = LeftBelow.Sim.Looks.Paints.Screen(paint);
        double light = 0.3 * r + 0.6 * g + 0.1 * b;
        bool marked = r > 1.6 * b && r > 0.6; // stripes and caps stay the brightest
        return _ghostMaterial.AlbedoColor * (float)(marked ? 1.0 : 0.12 + 0.90 * light);
    }

    private static ShaderMaterial Drawn(int paint)
    {
        if (_inks.TryGetValue(paint, out ShaderMaterial? m)) return m;
        _inks[paint] = m = new ShaderMaterial { Shader = DrawnShader };
        m.SetShaderParameter("tint", Tint(paint));
        return m;
    }

    /// <summary>The unit's model posed from the packet: the feet its joints report, wheels and rotors at rest.</summary>
    private void DrawFill(PlacedFrame f, Vec3[]? now)
    {
        if (_fill is null)
        {
            _model = Design is { } d ? new LeftBelow.Sim.Looks.ChassisModel(d) : new LeftBelow.Sim.Looks.ChassisModel(HopperDesign);
            _ghost.AddChild(_fillRoot = new Node3D());
            _fill = new ModelNodes(_fillRoot, _model.Parts, _model.Joints, p => Drawn(p.Paint));
        }
        _fillRoot!.Visible = Filled;
        if (!Filled) return;
        IReadOnlyList<Vec3> feet = now ?? System.Array.Empty<Vec3>();
        if (Design is null) feet = new[] { f.Packet.StanceFoot is Vec3 sf ? Mat3.FromQuat(f.Packet.EstimatedAttitude).TransposeMultiply(sf) : new Vec3(0, 0, -HopperDesign.LegExtended) };
        _model!.Pose(feet, default, _fill.At, _fill.Turn);
        _fill.Place(lit: true);
    }

    /// <summary>
    /// Lines at the unit where it is not filled in, and what goes with it: its nose, a cross at every standing foot. In the body frame, from packets only: a hopper's hub, prop arms
    /// and leg (to its believed stance foot, or hanging straight in flight); a walker's body box and legs (hip, knee
    /// from the leg's own inverse kinematics, foot from the joint encoders). Standing feet get a cross.
    /// </summary>
    private void DrawWire(PlacedFrame f, Vec3[]? now, byte stance)
    {
        _wireMesh.ClearSurfaces();
        _wireMesh.SurfaceBegin(Mesh.PrimitiveType.Lines, _ghostMaterial);
        Mat3 r = Mat3.Identity;
        Vec3 o = Vec3.Zero;
        void Line(Vec3 a, Vec3 b) { _wireMesh.SurfaceAddVertex(SimConvert.ToGodot(a)); _wireMesh.SurfaceAddVertex(SimConvert.ToGodot(b)); }
        void BodyLine(Vec3 a, Vec3 b) => Line(o + r * a, o + r * b);
        void Cross(Vec3 at, double s)
        {
            Line(at - new Vec3(s, 0, 0), at + new Vec3(s, 0, 0));
            Line(at - new Vec3(0, s, 0), at + new Vec3(0, s, 0));
            Line(at, at + new Vec3(0, 0, 2 * s));
        }
        void Ring(Vec3 c, Vec3 u, Vec3 v, double rad)
        {
            const int n = 12;
            for (int k = 0; k < n; k++)
            {
                double a0 = 2 * Mathf.Pi * k / n, a1 = 2 * Mathf.Pi * (k + 1) / n;
                BodyLine(c + u * (rad * System.Math.Cos(a0)) + v * (rad * System.Math.Sin(a0)),
                         c + u * (rad * System.Math.Cos(a1)) + v * (rad * System.Math.Sin(a1)));
            }
        }

        if (Design is { } design)
        {
            Vec3[] feet = now ?? System.Array.Empty<Vec3>();
            foreach (LeftBelow.Sim.Robots.Locomotion.BodyPart part in Filled ? design.Fittings : design.Parts(feet))
            {
                if (part.Shape == LeftBelow.Sim.Robots.Locomotion.PartShape.Cylinder)
                {
                    if (part.Radius < 0.012) { BodyLine(part.A, part.B); continue; } // a limb
                    // a wheel or a duct: both rims
                    Vec3 ax = (part.B - part.A).Normalized(), u = Vec3.Cross(ax, System.Math.Abs(ax.Z) < 0.9 ? Vec3.UnitZ : Vec3.UnitX).Normalized();
                    Ring(part.A, u, Vec3.Cross(ax, u), part.Radius);
                    Ring(part.B, u, Vec3.Cross(ax, u), part.Radius);
                    continue;
                }
                Vec3 h = part.Size * 0.5;
                for (int k = 0; k < 4; k++)
                {
                    // the 12 edges of a box
                    double sy = (k & 1) == 0 ? 1 : -1, sz = (k & 2) == 0 ? 1 : -1;
                    BodyLine(part.A + new Vec3(-h.X, sy * h.Y, sz * h.Z), part.A + new Vec3(h.X, sy * h.Y, sz * h.Z));
                    BodyLine(part.A + new Vec3(sy * h.X, -h.Y, sz * h.Z), part.A + new Vec3(sy * h.X, h.Y, sz * h.Z));
                    BodyLine(part.A + new Vec3(sy * h.X, sz * h.Y, -h.Z), part.A + new Vec3(sy * h.X, sz * h.Y, h.Z));
                }
            }
            double front = design.BodySize.X / 2;
            BodyLine(new Vec3(front, 0, 0), new Vec3(front + 0.06, 0, 0)); // nose
            for (int i = 0; i < feet.Length; i++)
                if ((stance & (1 << i)) != 0) Cross(o + r * feet[i], 0.02);
        }
        else
        {
            var hp = HopperDesign;
            if (!Filled) Ring(Vec3.Zero, new Vec3(1, 0, 0), new Vec3(0, 1, 0), 0.03); // hub
            BodyLine(Vec3.Zero, new Vec3(0.05, 0, 0)); // nose
            foreach (var (at, axis) in new[]
            {
                (new Vec3(0, hp.ArmRadius, hp.ArmHeight), new Vec3(1, 0, 0)), (new Vec3(0, -hp.ArmRadius, hp.ArmHeight), new Vec3(1, 0, 0)),
                (new Vec3(hp.ArmRadius, 0, hp.ArmHeight), new Vec3(0, 1, 0)), (new Vec3(-hp.ArmRadius, 0, hp.ArmHeight), new Vec3(0, 1, 0)),
            })
            {
                if (Filled) break;
                BodyLine(Vec3.Zero, at);
                Vec3 u = Vec3.Cross(axis, new Vec3(0, 0, 1));
                Ring(at, u, new Vec3(0, 0, 1), 0.017); // the prop disc faces along its thrust axis
            }
            if (f.Packet.StanceFoot is Vec3 sf)
            {
                // the robot's foot offset is in its own (uncorrected) frame: turn it with the correction
                Mat3 re = Mat3.FromQuat(f.Packet.EstimatedAttitude);
                Vec3 foot = o + r * re.TransposeMultiply(sf);
                if (!Filled) Line(o, foot);
                Cross(foot, 0.015);
            }
            else if (!Filled) BodyLine(Vec3.Zero, new Vec3(0, 0, -hp.LegExtended));
        }
        _wireMesh.SurfaceEnd();
    }

    public BaseMapView() : this(null!, new SiteMapView()) { }

    public override void _Ready()
    {
        AddChild(_surfaceRoot);
        AddChild(_pending);
        AddChild(_ghost);
        _wire.Mesh = _wireMesh;
        _ghost.AddChild(_wire);
        AddChild(_fresh);
        Hear(_station);
        ApplyMode();
    }

    /// <summary>A new base station (robot reset): forget what was drawn.</summary>
    public void Attach(BaseStation station)
    {
        Hear(station);
        _placed = false;
        _feet = null;
        _station = station;
        _serial = -1;
        foreach (MeshInstance3D m in _chunks.Values) m.QueueFree();
        _chunks.Clear();
        _waiting.Clear();
        _pending.Mesh = null;
        _ghost.Visible = false;
        _wireMesh.ClearSurfaces();
    }

    public void SetMode(Mode mode)
    {
        Cloud.Shown = mode;
        ApplyMode();
    }

    public void NextMode()
    {
        Cloud.Shown = (Mode)(((int)Shown + 1) % 4);
        ApplyMode();
    }

    private void ApplyMode()
    {
        _surfaceRoot.Visible = Shown is Mode.Surface or Mode.Both;
        _pending.Visible = Shown != Mode.Off;
    }

    /// <summary>Height colour: dark blue on the floor to pale yellow 2 m up (a common lidar palette).</summary>
    private static Color HeightColor(float z, float floor)
    {
        float k = Mathf.Clamp((z - floor) / 2f, 0, 1);
        return new Color(0.15f + 0.85f * k, 0.35f + 0.55f * k, 0.9f - 0.5f * k);
    }

    public override void _Process(double delta)
    {
        bool busy = Cloud.Runner is { Busy: true };
        if (_station is not null) Glide(delta, busy);
        if (_station is null || busy) return;
        ApplyMode(); // another unit's keys may have changed it
        ShowFresh();
        if (_station.LastFrame is PlacedFrame f)
        {
            _ghost.Visible = _wire.Visible = Afoot;
            if (!_placed) _ghost.Transform = new Transform3D(SimConvert.ToGodot(Mat3.FromQuat(f.Attitude)), SimConvert.ToGodot(f.Position));
            bool stepping = Step(delta);
            if (stepping || !ReferenceEquals(f.Packet, _wirePacket)) { _wirePacket = f.Packet; DrawWire(f, _feet, _station.Track.FeetStance); DrawFill(f, _feet); }
        }
        if (Shown is Mode.Surface or Mode.Both)
        {
            UpdateSurface();
            if (_waiting.Count > 0) DrawChunks();
        }
        if (_station.DisplaySerial == _serial) return;
        _serial = _station.DisplaySerial;
        using var _ = Perf.Of("surface");
        UpdatePending();
    }

    /// <summary>Time of the simulation [s]; without it the unit is where the last packet had it.</summary>
    public System.Func<double>? Clock { get; set; }
    /// <summary>Between two packets the unit is drawn on along its way; what a new one says otherwise it takes up over about so long [s].</summary>
    private const double Settle = 0.10, Level = 0.06, TooFar = 1.5;
    private bool _placed;
    private double _clock;
    private Vec3 _at, _goal, _speed;
    private double _turn;
    private Quat _aim;
    private Quaternion _look = Quaternion.Identity;

    /// <summary>Moves the unit for this picture. While the simulation works on another thread it goes on as it went.</summary>
    private void Glide(double delta, bool busy)
    {
        double went = delta;
        if (!busy)
        {
            double now = Clock?.Invoke() ?? _station.Track.Time;
            if (_station.WhereAt(now) is not { } here || _station.WhereAt(now + 0.02) is not { } soon) { _placed = false; return; }
            went = System.Math.Max(0, now - _clock);
            _clock = now;
            (_goal, _aim) = here;
            Vec3 way = (soon.Position - here.Position) * 50;
            _speed = new Vec3(way.X, way.Y, 0);
            _turn = 50 * System.Math.IEEERemainder(soon.Attitude.Yaw - here.Attitude.Yaw, 2 * System.Math.PI);
        }
        else if (_placed && delta < 0.1)
        {
            _clock += delta;
            _goal += _speed * delta;
            _aim = Quat.FromAxisAngle(Vec3.UnitZ, _turn * delta) * _aim;
        }
        if (!_placed || (_goal - _at).Length > TooFar) (_at, _look, _placed) = (_goal, Turned(_aim), true);
        else
        {
            _at = _goal + (_at + _speed * went - _goal) * System.Math.Exp(-delta / Settle);
            _look = new Quaternion(Vector3.Up, (float)(_turn * went)) * _look;
        }
        _look = _look.Slerp(Turned(_aim), (float)(1 - System.Math.Exp(-delta / Level))).Normalized();
        _ghost.Transform = new Transform3D(new Basis(_look), SimConvert.ToGodot(_at));
    }

    private static Quaternion Turned(Quat q) => SimConvert.ToGodot(Mat3.FromQuat(q)).GetRotationQuaternion();

    private Vec3[]? _feet;
    private int _steps = -1;
    private double _stepped;

    /// <summary>The legs go from where they were heard to be to where they are heard to be now.</summary>
    /// <returns>They are still on their way.</returns>
    private bool Step(double delta)
    {
        UnitTrack t = _station.Track;
        if (t.Feet is not { } feet) { _feet = null; return false; }
        if (t.Steps != _steps) (_steps, _stepped) = (t.Steps, 0);
        else _stepped += delta;
        if (_feet is null || _feet.Length != feet.Length) { _feet = (Vec3[])feet.Clone(); return true; }
        if (_stepped > 0.4) return false;
        double k = 1 - System.Math.Exp(-delta / 0.04);
        for (int i = 0; i < feet.Length; i++) _feet[i] += (feet[i] - _feet[i]) * k;
        return true;
    }

    /// <summary>What was seen in the last moment while the unit is quick, shown at once: the site's cloud is only made anew every half second,
    /// and a run is metres further by then.</summary>
    private readonly List<(double Time, float[] Points)> _news = new();
    private readonly MeshInstance3D _fresh;
    private const double NewsFor = 1.2, Quick = 0.6;
    private bool _newsCame;
    private BaseStation? _heard;

    private void Hear(BaseStation? station)
    {
        if (ReferenceEquals(station, _heard)) return;
        if (_heard is not null) _heard.Looked -= Take;
        _heard = station;
        if (station is not null) station.Looked += Take;
        _news.Clear();
        _newsCame = true;
    }

    public override void _ExitTree() => Hear(null);

    /// <summary>(On the simulation's thread, while the views keep their hands off.)</summary>
    private void Take(Vec3 from, IReadOnlyList<Vec3> points)
    {
        if (_heard is not { } s || s.Track.Velocity.Length < Quick || points.Count == 0) return;
        var p = new float[3 * points.Count];
        for (int i = 0; i < points.Count; i++) (p[3 * i], p[3 * i + 1], p[3 * i + 2]) = ((float)points[i].X, (float)points[i].Y, (float)points[i].Z);
        _news.Add((s.Track.Time, p));
        _newsCame = true;
    }

    private void ShowFresh()
    {
        _fresh.Visible = Shown is Mode.Points or Mode.Both;
        if (_news.RemoveAll(n => n.Time < _clock - NewsFor) == 0 && !_newsCame) return;
        _newsCame = false;
        int count = 0;
        foreach (var (_, p) in _news) count += p.Length;
        if (count == 0) { _fresh.Mesh = null; return; }
        var all = new float[count];
        int k = 0;
        foreach (var (_, p) in _news) { p.CopyTo(all, k); k += p.Length; }
        float floor = (float)(Cloud.Map.FloorZ ?? 0);
        if (Cloud.Raster > 0) all = CloudRaster.Snap(all, Cloud.Raster, floor);
        var verts = new Vector3[all.Length / 3];
        var colours = new Color[verts.Length];
        for (int i = 0; i < verts.Length; i++)
        {
            verts[i] = new Vector3(all[3 * i], all[3 * i + 2], -all[3 * i + 1]);
            colours[i] = ColourOf(all[3 * i + 2], floor);
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Color] = colours;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Points, arrays);
        _fresh.Mesh = mesh;
    }

    /// <summary>A spin scan in progress (not in the map until the whole turn is registered): orange points.</summary>
    private void UpdatePending()
    {
        IReadOnlyList<PlacedFrame> frames = _station.PendingSpin;
        if (frames.Count == 0) { _pending.Mesh = null; return; }
        var verts = new List<Vector3>();
        foreach (PlacedFrame f in frames)
            foreach (var (pt, _) in Mapper.FramePoints(f.Packet, f.Position, f.Attitude))
                verts.Add(SimConvert.ToGodot(pt));
        if (verts.Count == 0) { _pending.Mesh = null; return; }
        var colors = new Color[verts.Count];
        System.Array.Fill(colors, _palette == Palette.Workspace ? WorkspacePending : new Color(1f, 0.55f, 0.15f));
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = colors;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Points, arrays);
        _pending.Mesh = mesh;
    }

    /// <summary>Surfaces that changed and are not drawn yet.</summary>
    private readonly SortedDictionary<int, ChunkMesh> _waiting = new();
    private readonly List<int> _drawn = new();

    /// <summary>A few in every picture: after a map was moved it is all of them. None while they are not shown.</summary>
    private void DrawChunks()
    {
        using var _ = Perf.Of("surface");
        float floor = (float)(_station.Map.FloorZ ?? 0);
        long begun = System.Diagnostics.Stopwatch.GetTimestamp();
        _drawn.Clear();
        foreach (var (chunk, cm) in _waiting)
        {
            if (!_chunks.TryGetValue(chunk, out MeshInstance3D? mi))
            {
                mi = new MeshInstance3D { Name = $"Chunk{chunk}", MaterialOverride = _surfaceMaterial };
                _surfaceRoot.AddChild(mi);
                _chunks[chunk] = mi;
            }
            mi.Mesh = BuildChunk(cm, floor);
            _drawn.Add(chunk);
            if (System.Diagnostics.Stopwatch.GetElapsedTime(begun).TotalMilliseconds > 2) break;
        }
        foreach (int c in _drawn) _waiting.Remove(c);
    }

    private void UpdateSurface()
    {
        List<(int Chunk, ChunkMesh Mesh)> updates = _station.TakeChunkUpdates(out bool clearAll, 4); // (a few in every picture)
        if (clearAll)
        {
            foreach (MeshInstance3D m in _chunks.Values) m.QueueFree();
            _chunks.Clear();
            _waiting.Clear();
        }
        foreach (var (chunk, cm) in updates) _waiting[chunk] = cm;
    }

    private ArrayMesh? BuildChunk(ChunkMesh cm, float floor)
    {
        int nv = cm.Triangles * 3;
        if (nv == 0) return null;
        var verts = new Vector3[nv];
        var normals = new Vector3[nv];
        var colors = new Color[nv];
        float[] p = cm.Positions;
        for (int t = 0; t < cm.Triangles; t++)
        {
            for (int c = 0; c < 3; c++)
            {
                int i = t * 9 + c * 3;
                verts[t * 3 + c] = new Vector3(p[i], p[i + 2], -p[i + 1]);
                colors[t * 3 + c] = ColourOf(p[i + 2], floor);
            }
            Vector3 n = (verts[t * 3 + 1] - verts[t * 3]).Cross(verts[t * 3 + 2] - verts[t * 3]).Normalized();
            if (n.Y < 0) n = -n; // seen from above or from the open side: good enough for a debug view
            normals[t * 3] = normals[t * 3 + 1] = normals[t * 3 + 2] = n;
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.Color] = colors;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
