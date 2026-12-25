using Godot;
using LeftBelow.Base;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Game.Debug;

/// <summary>What the small instruments said, drawn on the base station's map: moving radar targets, the way sounds came
/// from, rings where dose, gas or the magnetic field were high, and how strong a transmitter was heard.</summary>
public partial class InstrumentMarksView : MeshInstance3D
{
    private readonly ImmediateMesh _mesh = new();
    private BaseStation? _station;
    private int _seen = -1;

    public static Color ColourOf(MarkKind k) => k switch
    {
        MarkKind.Radar => HopperDebugView.MovingColour,
        MarkKind.Unit => HopperDebugView.UnitColour,
        MarkKind.Sound => new Color("#3fc6ff"),
        MarkKind.Dose => new Color("#7dff3f"),
        MarkKind.Gas => new Color("#ffd400"),
        MarkKind.Salvage => new Color("#ffb000"),
        MarkKind.Door => new Color("#ff5823"),
        MarkKind.Beacon => new Color("#ff3d8b"),
        _ => new Color("#d65cff"),
    };

    /// <summary>A transmitter's strength [dBm]: dark blue where it is hardly heard, white and red next to it.</summary>
    public static Color Strength(double dbm)
    {
        float k = Mathf.Clamp(((float)dbm + 100) / 58, 0, 1);
        return k < 0.5f ? new Color("#27408a").Lerp(new Color("#4fd3e8"), k * 2) : new Color("#4fd3e8").Lerp(ColourOf(MarkKind.Beacon), k * 2 - 1);
    }

    public InstrumentMarksView()
    {
        Name = "InstrumentMarks";
        Mesh = _mesh;
        CastShadow = ShadowCastingSetting.Off;
        MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, NoDepthTest = true };
    }

    /// <summary>While it works nothing is read.</summary>
    public SimThread? Runner { get; set; }

    public void Attach(BaseStation station)
    {
        _station = station;
        _seen = -1;
        _mesh.ClearSurfaces();
    }

    public override void _Process(double delta)
    {
        if (_station is null || Runner is { Busy: true } || _station.Instruments.Received == _seen) return;
        _seen = _station.Instruments.Received;
        _mesh.ClearSurfaces();
        var marks = _station.Instruments.Marks;
        if (marks.Count == 0) return;
        double floor = (_station.Map.FloorZ ?? 0) + 0.03;
        _mesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        foreach (Mark m in marks)
        {
            Color c = m.Kind == MarkKind.Beacon ? Strength(m.Value) : ColourOf(m.Kind);
            void Line(Vec3 a, Vec3 b)
            {
                _mesh.SurfaceSetColor(c);
                _mesh.SurfaceAddVertex(SimConvert.ToGodot(a));
                _mesh.SurfaceSetColor(c);
                _mesh.SurfaceAddVertex(SimConvert.ToGodot(b));
            }
            Vec3 at = new(m.Point.X, m.Point.Y, floor);
            if (m.Kind == MarkKind.Sound) { Line(at + m.Direction * 0.3, at + m.Direction * 2.5); continue; }
            if (m.Kind == MarkKind.Salvage)
            {
                // a diamond standing on the floor, taller for what is worth more
                double h = MathUtil.Clamp(0.15 + m.Value / 400, 0.15, 0.6), s = 0.07;
                Vec3 top = at + new Vec3(0, 0, h);
                foreach (Vec3 k in new[] { new Vec3(s, 0, h / 2), new Vec3(0, s, h / 2), new Vec3(-s, 0, h / 2), new Vec3(0, -s, h / 2) }) { Line(at, at + k); Line(at + k, top); }
                continue;
            }
            if (m.Kind == MarkKind.Door)
            {
                // a post, with a bar for each degree of shut
                Line(at, at + new Vec3(0, 0, 1.0));
                for (int i = 0; i <= (int)m.Value; i++) { double z = 1.0 - 0.15 * i; Line(at + new Vec3(-0.15, 0, z), at + new Vec3(0.15, 0, z)); Line(at + new Vec3(0, -0.15, z), at + new Vec3(0, 0.15, z)); }
                continue;
            }
            if (m.Kind == MarkKind.Beacon)
            {
                // a post with a foot: the stronger, the taller
                double h = 0.08 + 0.6 * MathUtil.Clamp((m.Value + 100) / 58, 0, 1);
                Line(at, at + new Vec3(0, 0, h));
                Line(at + new Vec3(-0.06, 0, h), at + new Vec3(0.06, 0, h));
                Line(at + new Vec3(0, -0.06, h), at + new Vec3(0, 0.06, h));
                continue;
            }
            // the higher the reading, the bigger the ring
            double r = m.Kind switch
            {
                MarkKind.Radar or MarkKind.Unit => 0.15,
                MarkKind.Dose => MathUtil.Clamp(0.08 * System.Math.Log10(m.Value), 0.08, 0.4),
                MarkKind.Gas => MathUtil.Clamp(m.Value / 300, 0.08, 0.4),
                _ => MathUtil.Clamp(m.Value / 1000, 0.08, 0.4),
            };
            const int n = 10;
            for (int i = 0; i < n; i++)
            {
                double a = 2 * System.Math.PI * i / n, b = 2 * System.Math.PI * (i + 1) / n;
                Line(at + new Vec3(r * System.Math.Cos(a), r * System.Math.Sin(a), 0), at + new Vec3(r * System.Math.Cos(b), r * System.Math.Sin(b), 0));
            }
            if (m.Kind is MarkKind.Radar or MarkKind.Unit) Line(at, at + new Vec3(0, 0, 0.5));
        }
        _mesh.SurfaceEnd();
    }
}
