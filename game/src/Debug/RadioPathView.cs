using System.Collections.Generic;
using Godot;
using LeftBelow.Game.Terminal;

namespace LeftBelow.Game.Debug;

/// <summary>The way a unit's packets take, on the map: a thin line from the unit over the relays to the base station, and
/// at each hop how strong the signal is there [dBm]. The weakest hop decides. Broken and red: nothing comes through.</summary>
public partial class RadioPathView : Node3D
{
    public static readonly Color Good = new("#9ad8ff"), Weak = new("#ffb020"), Lost = new("#ff5823");
    /// <summary>Below this a packet in twenty is lost, below the other one more than half [dBm].</summary>
    public const double WeakRssi = -85, LostRssi = -91;
    /// <summary>The numbers change this often [s]: any faster and nobody can read them.</summary>
    private const double Every = 0.5;

    private readonly ImmediateMesh _mesh = new();
    private readonly List<Label3D> _labels = new();
    private double _next;

    public RadioPathView()
    {
        Name = "RadioPath";
        AddChild(new MeshInstance3D
        {
            Name = "Line", Mesh = _mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, NoDepthTest = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha },
        });
    }

    /// <summary>Not drawn at all (a film of the bare map).</summary>
    public bool Off { get; set; }

    /// <summary>How well the paths of the units that are not driven are seen.</summary>
    public float Faint { get; set; } = 0.3f;

    public static Color ColourOf(double rssi) => rssi < LostRssi ? Lost : rssi < WeakRssi ? Weak : Good;

    /// <param name="points">Unit, relays, base station (one more than hops).</param>
    /// <param name="rssi">Signal of each hop [dBm].</param>
    /// <param name="linked">Something still comes through.</param>
    /// <param name="driven">The unit the operator drives: with numbers; the others only a faint line.</param>
    public void Draw(IReadOnlyList<Vector3> points, IReadOnlyList<double> rssi, bool linked, bool driven, double delta)
    {
        Visible = !Off;
        if (Off) return;
        _mesh.ClearSurfaces();
        _mesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        for (int i = 0; i < rssi.Count; i++)
        {
            Color c = (linked ? ColourOf(rssi[i]) : Lost) with { A = driven ? 0.95f : Faint };
            Vector3 a = points[i], d = points[i + 1] - a;
            // whole when it carries, dashed when it does not
            int dashes = linked ? 1 : Mathf.Max(1, (int)(d.Length() / 0.3f));
            for (int k = 0; k < dashes; k++)
            {
                _mesh.SurfaceSetColor(c);
                _mesh.SurfaceAddVertex(a + d * ((float)k / dashes));
                _mesh.SurfaceSetColor(c);
                _mesh.SurfaceAddVertex(a + d * ((k + (linked ? 1f : 0.55f)) / dashes));
            }
        }
        _mesh.SurfaceEnd();

        _next -= delta;
        bool read = _next <= 0;
        if (read) _next = Every;
        int shown = !driven ? 0 : linked ? rssi.Count : 1;
        for (int i = 0; i < System.Math.Max(shown, _labels.Count); i++)
        {
            if (i >= _labels.Count) { _labels.Add(NewLabel()); read = true; }
            Label3D l = _labels[i];
            bool was = l.Visible;
            l.Visible = i < shown;
            if (!l.Visible) continue;
            l.Position = (points[i] + points[i + 1]) / 2;
            if (!read && was) continue;
            l.Text = linked ? $"{rssi[i]:F0} dBm" : "NO LINK";
            l.Modulate = linked ? ColourOf(rssi[i]) : Lost;
        }
    }

    private Label3D NewLabel()
    {
        var l = new Label3D
        {
            Font = TerminalStyle.Mono, FontSize = 32, OutlineSize = 24, OutlineModulate = new Color("#0a0f14"), PixelSize = 0.002f, FixedSize = true,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, Shaded = false, RenderPriority = 11, OutlineRenderPriority = 10,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        AddChild(l);
        return l;
    }
}
