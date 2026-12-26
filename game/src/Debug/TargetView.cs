using System.Collections.Generic;
using Godot;
using LeftBelow.Game.Terminal;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Game.Debug;

/// <summary>On the map of a floor: a box round everything of the job that a unit has seen, with its name and how far the unit is from
/// it; a faint circle where the rest is presumed; and the base station's antennas, which hang where no sensor looks.</summary>
public partial class TargetView : Node3D
{
    private const double Every = 0.25;
    private static readonly Color Far = new("#5f86a0");
    /// <summary>What somebody wrote: not of the job.</summary>
    public static readonly Color Paper = new("#d9cfa8");
    private readonly ImmediateMesh _mesh = new();
    private readonly List<Label3D> _labels = new();
    private readonly List<(Vec3 At, string Name)> _masts = new();
    private double _next;

    public TargetView()
    {
        Name = "Targets";
        AddChild(new MeshInstance3D
        {
            Mesh = _mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, NoDepthTest = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, RenderPriority = 9,
            },
        });
    }

    /// <summary>An antenna of the base station.</summary>
    public void Mast(Vec3 at, string name) => _masts.Add((at, name));

    /// <param name="from">Where the unit believes it is (null: nobody is here to measure from).</param>
    public void Show(IReadOnlyList<ObjectiveMark> marks, IReadOnlyList<ObjectiveMark> notes, Vec3? from, double delta)
    {
        _next -= delta;
        if (_next > 0) return;
        _next = Every;
        _mesh.ClearSurfaces();
        int used = 0;
        if (marks.Count + notes.Count + _masts.Count > 0)
        {
            _mesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
            foreach (ObjectiveMark m in marks)
            {
                if (m.Rough)
                {
                    Circle(m);
                    Label(used++, new Vec3(m.Center.X, m.Center.Y, 0.05), $"{m.Name}, presumed", Presumed, 18);
                    continue;
                }
                Box(m, TerminalStyle.Acc);
                double far = from is { } f ? MathUtil.Hypot(m.Center.X - f.X, m.Center.Y - f.Y) : 0;
                Label(used++, m.Center + new Vec3(0, 0, m.Half.Z + 0.06), $"{m.Name}{(from is null ? "" : far < 9.95 ? $"  {far:F1} m" : $"  {far:F0} m")}", TerminalStyle.Acc, 20);
            }
            foreach (ObjectiveMark m in notes)
            {
                Box(m, Paper);
                Label(used++, m.Center + new Vec3(0, 0, m.Half.Z + 0.06), m.Name, Paper, 18);
            }
            foreach (var (at, name) in _masts)
            {
                // it hangs from the ceiling
                Line(at, at + new Vec3(0, 0, 0.35), Far);
                foreach (var (a, b) in new[] { (-0.12, 0.10), (0.12, 0.10) }) Line(at, at + new Vec3(a, 0, b), Far);
                Label(used++, at + new Vec3(0, 0, 0.38), name, Far, 26);
            }
            _mesh.SurfaceEnd();
        }
        for (int i = used; i < _labels.Count; i++) _labels[i].Visible = false;
    }

    private static readonly Color Presumed = TerminalStyle.Acc with { A = 0.55f };

    /// <summary>Dashes on the floor round where it may be.</summary>
    private void Circle(ObjectiveMark m)
    {
        const int dashes = 36;
        Vec3 At(double k) => new(m.Center.X + m.Area * System.Math.Cos(k * System.Math.Tau / dashes), m.Center.Y + m.Area * System.Math.Sin(k * System.Math.Tau / dashes), 0.03);
        for (int k = 0; k < dashes; k++) Line(At(k), At(k + 0.5), Presumed);
    }

    private void Box(ObjectiveMark m, Color bright)
    {
        Color dim = bright with { A = 0.28f };
        Mat3 r = Mat3.FromYawPitchRoll(m.Yaw, 0, 0);
        Vec3 h = m.Half + new Vec3(0.03, 0.03, 0.03);
        Vec3 At(double x, double y, double z) => m.Center + r * new Vec3(x * h.X, y * h.Y, z * h.Z);
        foreach (int a in new[] { -1, 1 })
            foreach (int b in new[] { -1, 1 })
            {
                foreach (var (from, to) in new[] { (At(-1, a, b), At(1, a, b)), (At(a, -1, b), At(a, 1, b)), (At(a, b, -1), At(a, b, 1)) })
                {
                    Line(from, to, dim);
                    // the corners
                    Vec3 k = (to - from) * 0.22;
                    Line(from, from + k, bright);
                    Line(to, to - k, bright);
                }
            }
    }

    private void Line(Vec3 a, Vec3 b, Color c)
    {
        _mesh.SurfaceSetColor(c);
        _mesh.SurfaceAddVertex(SimConvert.ToGodot(a));
        _mesh.SurfaceSetColor(c);
        _mesh.SurfaceAddVertex(SimConvert.ToGodot(b));
    }

    private void Label(int i, Vec3 at, string text, Color colour, int size)
    {
        if (i == _labels.Count)
        {
            _labels.Add(new Label3D
            {
                Font = TerminalStyle.Mono, OutlineSize = 20, OutlineModulate = new Color("#0a0f14"), PixelSize = 0.0018f, FixedSize = true, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                NoDepthTest = true, Shaded = false, RenderPriority = 11, OutlineRenderPriority = 10, VerticalAlignment = VerticalAlignment.Bottom,
            });
            AddChild(_labels[i]);
        }
        Label3D l = _labels[i];
        (l.Visible, l.Text, l.Modulate, l.FontSize, l.Position) = (true, text, colour, size, SimConvert.ToGodot(at));
    }
}
