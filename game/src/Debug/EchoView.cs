using Godot;
using LeftBelow.Base;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Game.Debug;

/// <summary>
/// What a sounder does, made visible: a ring runs out from the unit over the floor, and every place that answered
/// lights up as the ring reaches it, then fades within <see cref="Hold"/> s. The echoes themselves stay in the site's
/// map. The ring is far slower than sound, so that it can be seen.
/// </summary>
public partial class EchoView : Node3D
{
    public static readonly Color Colour = new("#ff7be5");
    public const double Speed = 9, Hold = 12;
    private const int Most = 1024;

    private readonly MultiMeshInstance3D _dots;
    private readonly MeshInstance3D _ring;
    private readonly StandardMaterial3D _ringMaterial = new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = Colour, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, NoDepthTest = true,
    };
    private EchoSounding? _echo;
    private double _reach, _farthest;
    private float _floor;

    public EchoView()
    {
        Name = "Echoes";
        _dots = new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new BoxMesh { Size = new Vector3(0.05f, 0.05f, 0.05f) }, InstanceCount = Most, VisibleInstanceCount = 0 },
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = Colour, NoDepthTest = true },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _ring = new MeshInstance3D { MaterialOverride = _ringMaterial, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
        var circle = new ImmediateMesh();
        circle.SurfaceBegin(Mesh.PrimitiveType.TriangleStrip);
        for (int i = 0; i <= 96; i++)
        {
            float a = Mathf.Tau * i / 96;
            var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
            circle.SurfaceAddVertex(d);
            circle.SurfaceAddVertex(d * 0.965f);
        }
        circle.SurfaceEnd();
        _ring.Mesh = circle;
        AddChild(_dots);
        AddChild(_ring);
    }

    /// <summary>A new chirp's echoes came in.</summary>
    public void Show(EchoSounding e, double floor)
    {
        _echo = e;
        _reach = 0;
        _floor = (float)floor;
        _farthest = 0;
        foreach (Vec3 p in e.Points) _farthest = System.Math.Max(_farthest, (p - e.From).Length);
    }

    public void Step(double dt)
    {
        if (_echo is not { } e) return;
        _reach += Speed * dt;
        bool running = _reach < _farthest + 1;
        _ring.Visible = running;
        _ring.Transform = new Transform3D(Basis.Identity.Scaled(Vector3.One * (float)System.Math.Max(0.01, _reach)), SimConvert.ToGodot(new Vec2(e.From.X, e.From.Y), _floor + 0.05));
        _ringMaterial.AlbedoColor = Colour with { A = (float)System.Math.Clamp(1.1 - _reach / (_farthest + 1), 0.15, 1) };
        MultiMesh mm = _dots.Multimesh;
        int n = 0;
        foreach (Vec3 p in e.Points)
        {
            double since = (_reach - (p - e.From).Length) / Speed;
            if (since < 0 || since > Hold || n >= Most) continue;
            // a flash as the ring passes, then smaller and smaller
            float k = since < 0.25 ? 2f : (float)(1 - 0.6 * since / Hold);
            mm.SetInstanceTransform(n++, new Transform3D(Basis.Identity.Scaled(Vector3.One * k), SimConvert.ToGodot(p)));
        }
        mm.VisibleInstanceCount = n;
        if (!running && n == 0) _echo = null;
    }
}
