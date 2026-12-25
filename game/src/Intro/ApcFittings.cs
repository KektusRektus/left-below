using System;
using System.Collections.Generic;
using Godot;
using LeftBelow.Game.Debug;
using LeftBelow.Game.Terminal;

namespace LeftBelow.Game.Intro;

/// <summary>
/// What is on and in the APC of the opening scene as far as the operator sees it: roof stowage, aerials, the lid's inside and the operator's station
/// round the screen. All of it is boxes, rods and rings put down here, in metres, in the vehicle's own axes (-Z is ahead, the
/// floor inside is at 0.55, the roof at 2.1). The hull itself is <c>APC/Body</c>. Built in the editor too; see docs/TWEAKING.md.
/// </summary>
[Tool]
public partial class ApcFittings : Node3D
{
    private enum Of { Paint, Inside, Panel, Metal, Rubber, Steel, Canvas, Paper, Red, Ochre, Glass, Lamp, Led, Key, Day }

    private Color _hull = new(0.22f, 0.23f, 0.19f), _inside = new(0.30f, 0.33f, 0.28f);
    /// <summary>The colour of the fittings outside; the hull's own is the material of <c>APC/Body</c>.</summary>
    [Export] public Color HullPaint { get => _hull; set { _hull = value; Rebuild(); } }
    [Export] public Color InsidePaint { get => _inside; set { _inside = value; Rebuild(); } }

    /// <summary>The units on the right-hand monitor.</summary>
    public IReadOnlyList<string> Codes { get; set; } = new[] { "H-01" };

    private readonly Dictionary<(bool Rod, Of Of), List<Transform3D>> _sets = new();
    private readonly Dictionary<Of, Material> _materials = new();
    private Node3D? _lid;

    public override void _Ready() => Rebuild();

    public void Rebuild()
    {
        if (!IsInsideTree()) return;
        foreach (Node c in GetChildren()) { RemoveChild(c); c.QueueFree(); }
        if (_lid is not null && IsInstanceValid(_lid)) { _lid.GetParent()?.RemoveChild(_lid); _lid.QueueFree(); }
        _lid = null;
        _materials.Clear();
        Roof();
        Cabin();
        Station();
        Put(this);
        Screens();
        // (the hull is a shape of its own in the scene; it gets the same old paint, but not in the editor, which would save the picture into the scene)
        if (!Engine.IsEditorHint() && GetNodeOrNull<GeometryInstance3D>("../Body") is { MaterialOverride: StandardMaterial3D hull }) Surfaces.Lay(hull, Surfaces.Paint, 1.6f);
        if (GetNodeOrNull<Node3D>("../HatchHinge") is not { } hinge) return;
        LidInside();
        hinge.AddChild(_lid = new Node3D { Name = "LidFittings" });
        Put(_lid);
    }

    // ---------------------------------------------------------------- pieces

    private void Box(Of of, float x, float y, float z, float w, float h, float d, float rx = 0, float ry = 0, float rz = 0) =>
        Add(false, of, new Transform3D(Basis.FromEuler(new Vector3(rx, ry, rz)) * Basis.FromScale(new Vector3(w, h, d)), new Vector3(x, y, z)));

    private void Rod(Of of, Vector3 a, Vector3 b, float radius)
    {
        Vector3 d = b - a, up = d.Normalized(), side = (Mathf.Abs(up.Y) > 0.9f ? Vector3.Right : Vector3.Up).Cross(up).Normalized();
        Add(true, of, new Transform3D(new Basis(side * 2 * radius, d, side.Cross(up) * 2 * radius), (a + b) / 2));
    }

    private void Pipe(Of of, float radius, params Vector3[] way)
    {
        for (int i = 1; i < way.Length; i++) Rod(of, way[i - 1], way[i], radius);
    }

    /// <summary>A ring round <paramref name="axis"/>, of short rods.</summary>
    private void Ring(Of of, Vector3 at, Vector3 axis, float radius, float tube, int n = 14)
    {
        Vector3 u = (Mathf.Abs(axis.Y) > 0.9f ? Vector3.Right : Vector3.Up).Cross(axis).Normalized(), v = axis.Cross(u);
        Vector3 At(int i) => at + radius * (Mathf.Cos(i * Mathf.Tau / n) * u + Mathf.Sin(i * Mathf.Tau / n) * v);
        for (int i = 0; i < n; i++)
        {
            Vector3 a = At(i), b = At(i + 1), over = (b - a).Normalized() * tube * Mathf.Tan(Mathf.Pi / n); // (the joints close)
            Rod(of, a - over, b + over, tube);
        }
    }

    private void Add(bool rod, Of of, Transform3D t)
    {
        if (!_sets.TryGetValue((rod, of), out var l)) _sets[(rod, of)] = l = new();
        l.Add(t);
    }

    /// <summary>Draws what was put down so far, one batch per shape and material.</summary>
    private void Put(Node3D to)
    {
        foreach (var ((rod, of), list) in _sets)
        {
            Mesh mesh = rod ? new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 1, RadialSegments = 14, Rings = 1 } : new BoxMesh();
            var many = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = list.Count };
            for (int i = 0; i < list.Count; i++) many.SetInstanceTransform(i, list[i]);
            to.AddChild(new MultiMeshInstance3D { Name = $"{of}{(rod ? "Rod" : "Box")}", Multimesh = many, MaterialOverride = MaterialOf(of) });
        }
        _sets.Clear();
    }

    private Material MaterialOf(Of of)
    {
        if (_materials.TryGetValue(of, out Material? there)) return there;
        static StandardMaterial3D Plain(Color c, float rough, float metal = 0) => new() { AlbedoColor = c, Roughness = rough, Metallic = metal };
        static StandardMaterial3D Lit(Color c) => new() { AlbedoColor = c, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        StandardMaterial3D Worn(Color c, float rough, float metal) { StandardMaterial3D m = Plain(c, rough, metal); Surfaces.Lay(m, Surfaces.Paint, 0.9f); return m; }
        static StandardMaterial3D Cloth(Color c) { StandardMaterial3D m = Plain(c, 1); Surfaces.Lay(m, Surfaces.Cloth, 0.6f); return m; }
        return _materials[of] = of switch
        {
            Of.Paint => Worn(_hull * 1.25f, 0.55f, 0.2f),
            Of.Inside => Worn(_inside, 0.7f, 0.1f),
            Of.Panel => Worn(new Color(0.36f, 0.335f, 0.28f), 0.75f, 0),
            Of.Metal => Plain(new Color(0.075f, 0.078f, 0.08f), 0.6f, 0.3f),
            Of.Rubber => Plain(new Color(0.028f, 0.028f, 0.03f), 0.85f),
            Of.Steel => Plain(new Color(0.42f, 0.42f, 0.41f), 0.45f, 0.7f),
            Of.Canvas => Cloth(new Color(0.27f, 0.245f, 0.175f)),
            Of.Paper => Plain(new Color(0.62f, 0.58f, 0.47f), 1),
            Of.Red => Plain(new Color(0.42f, 0.07f, 0.045f), 0.5f),
            Of.Ochre => Plain(new Color(0.55f, 0.36f, 0.05f), 0.6f),
            Of.Key => Plain(new Color(0.50f, 0.47f, 0.40f), 0.7f),
            Of.Glass => Plain(new Color(0.03f, 0.045f, 0.05f), 0.08f, 0.3f),
            Of.Lamp => Lit(new Color(1.0f, 0.66f, 0.30f)),
            Of.Led => Lit(new Color(1.0f, 0.60f, 0.08f)),
            _ => Lit(new Color(0.40f, 0.42f, 0.41f)),
        };
    }

    // ---------------------------------------------------------------- the roof

    private void Roof()
    {
        const float r = 2.1f;
        // welds and bolts of the plates
        foreach (float z in new[] { -0.45f, -1.05f }) { Box(Of.Paint, 0, r, z, 1.96f, 0.016f, 0.05f); for (int i = -6; i <= 6; i++) Rod(Of.Metal, new(i * 0.15f, r, z), new(i * 0.15f, r + 0.018f, z), 0.011f); }
        // coaming of the hatch, vision blocks in front of it
        Ring(Of.Paint, new(0, r + 0.005f, 0.6f), Vector3.Up, 0.475f, 0.028f, 24);
        foreach (float a in new[] { -0.85f, 0, 0.85f })
        {
            float x = 0.62f * Mathf.Sin(a), z = 0.6f - 0.62f * Mathf.Cos(a);
            Box(Of.Metal, x, r + 0.05f, z, 0.24f, 0.10f, 0.11f, ry: -a);
            Box(Of.Paint, x, r + 0.108f, z, 0.27f, 0.016f, 0.15f, ry: -a);
        }
        // the driver's hatch and a ventilator
        Rod(Of.Paint, new(-0.42f, r, -1.33f), new(-0.42f, r + 0.045f, -1.33f), 0.27f);
        Ring(Of.Metal, new(-0.42f, r + 0.02f, -1.33f), Vector3.Up, 0.28f, 0.014f, 20);
        Pipe(Of.Steel, 0.011f, new(-0.52f, r + 0.045f, -1.22f), new(-0.52f, r + 0.10f, -1.22f), new(-0.32f, r + 0.10f, -1.22f), new(-0.32f, r + 0.045f, -1.22f));
        Rod(Of.Metal, new(0.36f, r, -0.78f), new(0.36f, r + 0.07f, -0.78f), 0.07f);
        Rod(Of.Paint, new(0.36f, r + 0.07f, -0.78f), new(0.36f, r + 0.11f, -0.78f), 0.13f);
        // rails, with a tarpaulin, a crate, a can and a drum of cable tied to them
        foreach (int s in new[] { -1, 1 })
        {
            Rod(Of.Metal, new(s * 0.93f, r + 0.13f, -1.55f), new(s * 0.93f, r + 0.13f, 2.3f), 0.013f);
            for (float z = -1.55f; z < 2.4f; z += 0.77f) Rod(Of.Metal, new(s * 0.93f, r - 0.02f, z), new(s * 0.93f, r + 0.13f, z), 0.011f);
            for (int i = 0; i < 3; i++) // smoke launchers
            {
                var at = new Vector3(s * (0.60f + 0.10f * i), r + 0.06f, -1.60f);
                Rod(Of.Metal, at, at + new Vector3(s * 0.03f * i, 0.09f, -0.16f), 0.036f);
            }
        }
        Rod(Of.Canvas, new(-0.77f, r + 0.10f, -0.98f), new(-0.75f, r + 0.10f, -0.02f), 0.10f);
        foreach (float z in new[] { -0.8f, -0.22f }) Ring(Of.Rubber, new(-0.76f, r + 0.10f, z), Vector3.Back, 0.104f, 0.009f, 12);
        Box(Of.Ochre, 0.74f, r + 0.10f, -0.12f, 0.20f, 0.19f, 0.36f, ry: 0.06f);
        Box(Of.Metal, 0.74f, r + 0.15f, -0.12f, 0.21f, 0.012f, 0.37f, ry: 0.06f);
        Box(Of.Paint, 0.76f, r + 0.15f, -0.52f, 0.15f, 0.28f, 0.24f, ry: -0.05f);
        for (int i = 0; i < 4; i++) Ring(Of.Rubber, new(-0.12f, r + 0.022f + 0.022f * i, -0.80f), Vector3.Up, 0.17f + 0.008f * (i % 2), 0.012f, 32);
        // aerials: two whips, and the mast the units are led from, with its lead into the hatch
        foreach (var (x, z, h, lean) in new[] { (-0.86f, -1.45f, 2.3f, 0.10f), (0.86f, 1.9f, 2.6f, 0.05f) })
        {
            Rod(Of.Rubber, new(x, r - 0.02f, z), new(x, r + 0.16f, z), 0.032f);
            Pipe(Of.Metal, 0.007f, new(x, r + 0.16f, z), new(x + 0.3f * lean, r + 0.5f * h, z + 0.4f * lean), new(x + lean, r + h, z + 1.5f * lean));
        }
        Rod(Of.Metal, new(0.86f, r - 0.05f, -1.10f), new(0.86f, r + 0.75f, -1.10f), 0.030f);
        Rod(Of.Steel, new(0.86f, r + 0.75f, -1.10f), new(0.86f, r + 1.35f, -1.10f), 0.019f);
        Box(Of.Panel, 0.86f, r + 1.22f, -1.16f, 0.20f, 0.30f, 0.05f, rx: -0.06f);
        Box(Of.Metal, 0.86f, r + 0.38f, -1.02f, 0.12f, 0.18f, 0.08f);
        Pipe(Of.Rubber, 0.010f, new(0.86f, r + 1.1f, -1.12f), new(0.90f, r + 0.6f, -1.09f), new(0.88f, r + 0.30f, -1.04f), new(0.62f, r + 0.02f, -0.90f), new(0.52f, r + 0.015f, -0.30f), new(0.56f, r + 0.02f, 0.22f), new(0.40f, r + 0.05f, 0.42f), new(0.34f, r - 0.15f, 0.44f));
        // the searchlight (its light is APC/Searchlight)
        Rod(Of.Metal, new(0.56f, r, -1.42f), new(0.56f, r + 0.22f, -1.42f), 0.022f);
        Rod(Of.Paint, new(0.56f, r + 0.32f, -1.30f), new(0.56f, r + 0.30f, -1.52f), 0.115f);
        Rod(Of.Lamp, new(0.56f, r + 0.30f, -1.52f), new(0.56f, r + 0.299f, -1.53f), 0.10f);
        AddChild(new Label3D
        {
            Name = "Number", Text = "417", Position = new Vector3(0.12f, r + 0.004f, -1.33f), Rotation = new Vector3(-Mathf.Pi / 2, 0, 0), FontSize = 96, PixelSize = 0.0024f, OutlineSize = 0,
            Font = TerminalStyle.MonoBold, Modulate = new Color(0.60f, 0.57f, 0.48f, 0.75f), Shaded = true,
        });
    }

    /// <summary>In the hinge's axes: the lid's middle is 0.42 ahead of it.</summary>
    private void LidInside()
    {
        var mid = new Vector3(0, -0.012f, -0.42f);
        Rod(Of.Canvas, mid, mid - new Vector3(0, 0.02f, 0), 0.36f);
        Ring(Of.Rubber, mid + new Vector3(0, 0.005f, 0), Vector3.Up, 0.405f, 0.014f, 24);
        Rod(Of.Steel, mid, mid - new Vector3(0, 0.10f, 0), 0.028f);
        Vector3 wheel = mid - new Vector3(0, 0.095f, 0);
        Ring(Of.Red, wheel, Vector3.Up, 0.125f, 0.013f, 18);
        for (int i = 0; i < 3; i++)
        {
            var d = new Vector3(Mathf.Cos(i * Mathf.Tau / 3 + 0.4f), 0, Mathf.Sin(i * Mathf.Tau / 3 + 0.4f));
            Rod(Of.Red, wheel, wheel + 0.125f * d, 0.009f);
            // bolts it draws in
            Rod(Of.Steel, mid - new Vector3(0, 0.035f, 0) + 0.05f * d, mid - new Vector3(0, 0.035f, 0) + 0.40f * d, 0.014f);
        }
        Box(Of.Metal, 0, 0.03f, -0.02f, 0.30f, 0.05f, 0.07f);
    }

    // ---------------------------------------------------------------- inside

    private void Cabin()
    {
        const float wall = 0.99f, roof = 1.945f;
        // ribs, floor plates, benches at the back
        foreach (float z in new[] { -0.95f, -0.32f, 0.10f, 1.12f, 1.7f, 2.3f })
        {
            foreach (int s in new[] { -1, 1 }) Box(Of.Inside, s * wall, 1.25f, z, 0.07f, 1.4f, 0.05f);
            Box(Of.Inside, 0, roof - 0.02f, z, 1.98f, 0.06f, 0.05f);
        }
        for (float z = -1.3f; z < 2.4f; z += 0.3f) Box(Of.Metal, 0, 0.56f, z, 1.9f, 0.02f, 0.28f);
        foreach (int s in new[] { -1, 1 })
        {
            Box(Of.Canvas, s * 0.78f, 0.95f, 1.65f, 0.36f, 0.09f, 1.35f);
            Box(Of.Canvas, s * 0.93f, 1.30f, 1.65f, 0.07f, 0.45f, 1.35f);
            // pipes and cables along the roof
            Rod(Of.Ochre, new(s * 0.88f, 1.88f, -1.45f), new(s * 0.88f, 1.88f, 2.4f), 0.022f);
            for (int i = 0; i < 3; i++) Rod(i == 1 ? Of.Metal : Of.Rubber, new(s * (0.80f - 0.035f * i), 1.90f, -1.45f), new(s * (0.80f - 0.035f * i), 1.90f, 2.4f), 0.013f);
        }
        // inside of the hatch: ring, bolts, a grip on either side
        Ring(Of.Inside, new(0, roof - 0.005f, 0.6f), Vector3.Up, 0.455f, 0.030f, 24);
        for (int i = 0; i < 12; i++) { float a = i * Mathf.Tau / 12; Vector3 p = new(0.515f * Mathf.Cos(a), roof, 0.6f + 0.515f * Mathf.Sin(a)); Rod(Of.Steel, p, p - new Vector3(0, 0.02f, 0), 0.014f); }
        foreach (int s in new[] { -1, 1 }) Pipe(Of.Steel, 0.012f, new(s * 0.60f, 1.94f, 0.48f), new(s * 0.60f, 1.86f, 0.50f), new(s * 0.60f, 1.86f, 0.70f), new(s * 0.60f, 1.94f, 0.72f));
        // the driver's place ahead, daylight in his slits
        for (int i = -1; i <= 1; i++)
        {
            Box(Of.Metal, i * 0.27f, 1.70f, -1.47f, 0.24f, 0.12f, 0.05f);
            Box(Of.Day, i * 0.27f, 1.70f, -1.443f, 0.17f, 0.04f, 0.004f);
        }
        Box(Of.Canvas, 0, 1.25f, -0.98f, 0.42f, 0.62f, 0.09f, rx: -0.12f);
        Box(Of.Canvas, 0, 1.62f, -1.02f, 0.24f, 0.14f, 0.08f, rx: -0.12f);
        // two racks of equipment
        foreach (int s in new[] { -1, 1 })
        {
            Box(Of.Metal, s * 0.70f, 1.22f, -0.74f, 0.50f, 1.30f, 0.34f);
            foreach (int e in new[] { -1, 1 }) Box(Of.Steel, s * 0.70f + e * 0.245f, 1.22f, -0.56f, 0.022f, 1.30f, 0.025f);
            float y = 0.62f;
            int n = 0;
            foreach (float h in new[] { 0.20f, 0.13f, 0.17f, 0.09f, 0.17f, 0.13f, 0.17f, 0.09f })
            {
                float mid = y + h / 2, x = s * 0.70f;
                y += h + 0.008f;
                Box(n % 3 == 1 ? Of.Inside : Of.Panel, x, mid, -0.555f, 0.455f, h, 0.02f);
                foreach (int e in new[] { -1, 1 }) Rod(Of.Steel, new(x + e * 0.205f, mid - 0.3f * h, -0.52f), new(x + e * 0.205f, mid + 0.3f * h, -0.52f), 0.006f);
                switch ((n + (s > 0 ? 1 : 0)) % 4)
                {
                    case 0: // slots for air
                        for (int i = 0; i < 9; i++) Box(Of.Rubber, x - 0.14f + 0.035f * i, mid, -0.543f, 0.012f, 0.6f * h, 0.004f);
                        break;
                    case 1: // lights in a row
                        for (int i = 0; i < 10; i++) Box((i * 7 + n) % 3 == 0 ? Of.Rubber : Of.Led, x - 0.15f + 0.033f * i, mid + 0.2f * h, -0.543f, 0.012f, 0.008f, 0.005f);
                        for (int i = 0; i < 5; i++) Rod(Of.Metal, new(x - 0.14f + 0.07f * i, mid - 0.2f * h, -0.545f), new(x - 0.14f + 0.07f * i, mid - 0.2f * h, -0.52f), 0.012f);
                        break;
                    case 2: // two dials
                        foreach (float d in new[] { -0.10f, 0.03f })
                        {
                            Rod(Of.Metal, new(x + d, mid, -0.545f), new(x + d, mid, -0.532f), 0.40f * h);
                            Rod(Of.Paper, new(x + d, mid, -0.533f), new(x + d, mid, -0.530f), 0.34f * h);
                            Rod(Of.Red, new(x + d, mid - 0.1f * h, -0.528f), new(x + d + 0.16f * h * (d < 0 ? 1 : -1), mid + 0.2f * h, -0.528f), 0.0018f);
                        }
                        Box(Of.Led, x + 0.13f, mid, -0.543f, 0.02f, 0.02f, 0.005f);
                        break;
                    default: // reels of a tape store
                        foreach (float d in new[] { -0.075f, 0.075f })
                        {
                            Rod(Of.Rubber, new(x + d, mid, -0.545f), new(x + d, mid, -0.535f), 0.42f * h);
                            Rod(Of.Steel, new(x + d, mid, -0.535f), new(x + d, mid, -0.531f), 0.15f * h);
                        }
                        break;
                }
                n++;
            }
            // leads from the racks up into the roof
            for (int i = 0; i < 4; i++)
                Pipe(i % 2 == 0 ? Of.Rubber : Of.Metal, 0.009f, new(s * (0.52f + 0.09f * i), 1.86f, -0.60f), new(s * (0.54f + 0.08f * i), 1.91f, -0.50f), new(s * (0.66f + 0.03f * i), 1.915f, -0.2f));
        }
        // on the walls: fire extinguisher, first aid, spare relays, a headset on its hook
        Rod(Of.Red, new(-0.90f, 0.98f, 0.36f), new(-0.90f, 1.34f, 0.36f), 0.062f);
        Rod(Of.Metal, new(-0.90f, 1.34f, 0.36f), new(-0.90f, 1.41f, 0.36f), 0.022f);
        Pipe(Of.Rubber, 0.009f, new(-0.90f, 1.40f, 0.36f), new(-0.84f, 1.36f, 0.42f), new(-0.83f, 1.10f, 0.42f));
        Box(Of.Paper, -0.94f, 1.60f, 0.36f, 0.08f, 0.20f, 0.26f);
        Box(Of.Red, -0.898f, 1.60f, 0.36f, 0.004f, 0.10f, 0.03f);
        Box(Of.Red, -0.898f, 1.60f, 0.36f, 0.004f, 0.03f, 0.10f);
        Box(Of.Metal, 0.89f, 1.40f, 0.34f, 0.18f, 0.015f, 0.42f);
        for (int i = 0; i < 4; i++)
        {
            Rod(Of.Panel, new(0.88f, 1.41f, 0.19f + 0.10f * i), new(0.88f, 1.455f, 0.19f + 0.10f * i), 0.04f);
            Rod(Of.Metal, new(0.88f, 1.455f, 0.19f + 0.10f * i), new(0.88f, 1.50f, 0.19f + 0.10f * i), 0.007f);
        }
        // the lamp under the roof, in its cage
        var lamp = new Vector3(-0.42f, 1.885f, -0.06f);
        Box(Of.Metal, lamp.X, 1.925f, lamp.Z, 0.24f, 0.025f, 0.12f);
        Box(Of.Lamp, lamp.X, lamp.Y + 0.012f, lamp.Z, 0.18f, 0.035f, 0.06f);
        for (int i = -2; i <= 2; i++) Box(Of.Metal, lamp.X + 0.045f * i, lamp.Y, lamp.Z, 0.007f, 0.055f, 0.09f);
        AddChild(new OmniLight3D { Name = "CabinLamp", Position = lamp - new Vector3(0, 0.08f, -0.06f), LightColor = new Color(1.0f, 0.62f, 0.33f), LightEnergy = 0.55f, OmniRange = 2.2f, OmniAttenuation = 1.3f, ShadowEnabled = true });
    }

    private void Station()
    {
        // the desk, a wing either side turned to the operator
        Box(Of.Panel, 0, 1.045f, -0.10f, 0.92f, 0.05f, 0.44f);
        Box(Of.Metal, 0, 1.045f, 0.125f, 0.92f, 0.055f, 0.012f);
        Box(Of.Inside, 0, 0.80f, -0.22f, 0.88f, 0.46f, 0.05f);
        foreach (int s in new[] { -1, 1 })
        {
            Box(Of.Panel, s * 0.63f, 1.044f, 0.0f, 0.46f, 0.048f, 0.46f, ry: -s * 0.45f);
            Box(Of.Metal, s * 0.60f, 0.80f, -0.05f, 0.05f, 0.46f, 0.40f, ry: -s * 0.45f);
        }
        // the tube the operator looks into: a deep case, a frame, a hood
        Box(Of.Panel, 0, 1.30f, -0.40f, 0.66f, 0.46f, 0.34f);
        Box(Of.Panel, 0, 1.488f, -0.195f, 0.66f, 0.055f, 0.09f);
        Box(Of.Panel, 0, 1.108f, -0.195f, 0.66f, 0.064f, 0.09f);
        foreach (int s in new[] { -1, 1 }) Box(Of.Panel, s * 0.292f, 1.30f, -0.195f, 0.075f, 0.44f, 0.09f);
        foreach (int s in new[] { -1, 1 }) { Box(Of.Metal, s * 0.2545f, 1.30f, -0.193f, 0.009f, 0.336f, 0.05f); Box(Of.Metal, 0, 1.30f + s * 0.1645f, -0.193f, 0.518f, 0.009f, 0.05f); }
        Box(Of.Metal, 0, 1.525f, -0.13f, 0.68f, 0.012f, 0.22f, rx: 0.10f);
        for (int i = 0; i < 6; i++) Rod(Of.Metal, new(0.06f + 0.032f * i, 1.105f, -0.155f), new(0.06f + 0.032f * i, 1.105f, -0.135f), 0.010f);
        Box(Of.Led, -0.25f, 1.105f, -0.149f, 0.014f, 0.010f, 0.004f);
        Box(Of.Red, 0.285f, 1.105f, -0.145f, 0.026f, 0.026f, 0.012f);
        for (int i = 0; i < 7; i++) Box(Of.Rubber, -0.20f + 0.024f * i, 1.105f, -0.150f, 0.010f, 0.030f, 0.004f); // loudspeaker
        // the two beside it
        foreach (int s in new[] { -1, 1 })
        {
            Basis turn = Basis.FromEuler(new Vector3(0, -s * Angle, 0));
            Vector3 At(float x, float y, float z) => Side(s) + turn * new Vector3(x, y, z);
            void Part(Of of, Vector3 at, float w, float h, float d) => Add(false, of, new Transform3D(turn * Basis.FromScale(new Vector3(w, h, d)), at));
            Part(Of.Panel, At(0, 0, -0.145f), 0.40f, 0.33f, 0.25f);
            foreach (int e in new[] { -1, 1 }) { Part(Of.Panel, At(e * 0.180f, 0, -0.002f), 0.040f, 0.33f, 0.05f); Part(Of.Panel, At(0, e * 0.1425f, -0.002f), 0.40f, 0.045f, 0.05f); }
            for (int i = 0; i < 4; i++) Rod(Of.Metal, At(0.02f + 0.03f * i, -0.1425f, 0.02f), At(0.02f + 0.03f * i, -0.1425f, 0.035f), 0.008f);
            Part(Of.Led, At(-0.15f, -0.1425f, 0.025f), 0.012f, 0.008f, 0.004f);
            Part(Of.Metal, At(0, -0.20f, -0.12f), 0.24f, 0.07f, 0.18f);
        }
        // the panel over it: switches with guards, dials, lamps
        var over = Basis.FromEuler(new Vector3(0.45f, 0, 0));
        Vector3 Over(float x, float y, float z) => new Vector3(0, 1.735f, -0.27f) + over * new Vector3(x, y, z);
        void Up(Of of, float x, float y, float z, float w, float h, float d) => Add(false, of, new Transform3D(over * Basis.FromScale(new Vector3(w, h, d)), Over(x, y, z)));
        Up(Of.Inside, 0, 0, -0.03f, 0.86f, 0.24f, 0.05f);
        Up(Of.Metal, 0, 0, -0.004f, 0.82f, 0.20f, 0.004f);
        for (int row = 0; row < 2; row++)
            for (int i = 0; i < 12; i++)
            {
                float x = -0.37f + 0.045f * i, y = -0.055f + 0.075f * row;
                Up(Of.Panel, x, y, 0, 0.030f, 0.045f, 0.006f);
                Rod(Of.Steel, Over(x, y, 0), Over(x, y + ((i * 5 + row) % 3 == 0 ? -0.012f : 0.012f), 0.026f), 0.0042f);
                Up((i * 5 + row) % 3 == 0 ? Of.Rubber : Of.Led, x, y + 0.033f, 0, 0.009f, 0.007f, 0.006f);
            }
        foreach (float x in new[] { 0.21f, 0.31f })
        {
            Rod(Of.Panel, Over(x, 0.01f, 0), Over(x, 0.01f, 0.012f), 0.045f);
            Rod(Of.Paper, Over(x, 0.01f, 0.012f), Over(x, 0.01f, 0.014f), 0.038f);
            Rod(Of.Red, Over(x, -0.005f, 0.016f), Over(x + (x > 0.25f ? 0.012f : -0.02f), 0.035f, 0.016f), 0.0016f);
        }
        Up(Of.Red, 0.385f, 0.05f, 0.01f, 0.030f, 0.05f, 0.022f);
        foreach (int s in new[] { -1, 1 }) Rod(Of.Metal, new(s * 0.38f, 1.80f, -0.32f), new(s * 0.38f, 1.95f, -0.34f), 0.012f);
        // keyboard: rows of worn keys, the ones for orders in ochre
        Box(Of.Metal, 0, 1.080f, 0.015f, 0.47f, 0.022f, 0.150f, rx: 0.10f);
        for (int row = 0; row < 4; row++)
            for (int i = 0; i < 15; i++)
            {
                if (row == 3 && i is > 3 and < 11) { if (i == 7) Box(Of.Key, 0.0f, 1.092f, 0.067f, 0.19f, 0.014f, 0.024f, rx: 0.10f); continue; }
                Box(i > 12 ? Of.Ochre : i == 0 ? Of.Panel : Of.Key, -0.203f + 0.029f * i, 1.104f - 0.003f * row, -0.030f + 0.032f * row, 0.024f, 0.014f, 0.025f, rx: 0.10f);
            }
        // two sticks
        foreach (int s in new[] { -1, 1 })
        {
            Box(Of.Metal, s * 0.335f, 1.082f, 0.04f, 0.11f, 0.026f, 0.13f);
            Rod(Of.Rubber, new(s * 0.335f, 1.09f, 0.04f), new(s * 0.335f, 1.105f, 0.04f), 0.032f);
            Rod(Of.Metal, new(s * 0.335f, 1.10f, 0.04f), new(s * 0.338f, 1.145f, 0.045f), 0.008f);
            Rod(Of.Rubber, new(s * 0.338f, 1.14f, 0.045f), new(s * 0.340f, 1.205f, 0.052f), 0.017f);
            Box(Of.Red, s * 0.340f, 1.209f, 0.052f, 0.014f, 0.008f, 0.014f);
        }
        // what lies about: a tape deck with tapes, a mug, a note, a headset
        Box(Of.Metal, 0.62f, 1.105f, 0.09f, 0.20f, 0.07f, 0.15f, ry: -0.45f);
        Box(Of.Glass, 0.612f, 1.143f, 0.105f, 0.13f, 0.006f, 0.08f, ry: -0.45f);
        foreach (float d in new[] { -0.03f, 0.03f }) Rod(Of.Key, new(0.612f + d, 1.145f, 0.105f - 0.48f * d * -1), new(0.612f + d, 1.149f, 0.105f - 0.48f * d * -1), 0.012f);
        for (int i = 0; i < 4; i++) Box(i == 2 ? Of.Ochre : i == 0 ? Of.Paper : Of.Rubber, 0.80f + 0.006f * (i % 2), 1.076f + 0.017f * i, 0.13f, 0.10f, 0.015f, 0.064f, ry: 0.25f + 0.12f * i);
        Rod(Of.Paint, new(-0.56f, 1.068f, 0.15f), new(-0.56f, 1.155f, 0.15f), 0.038f);
        Rod(Of.Rubber, new(-0.56f, 1.150f, 0.15f), new(-0.56f, 1.157f, 0.15f), 0.033f);
        Ring(Of.Paint, new(-0.606f, 1.112f, 0.15f), Vector3.Back, 0.024f, 0.005f, 10);
        Box(Of.Ochre, -0.72f, 1.072f, 0.10f, 0.17f, 0.006f, 0.24f, ry: 0.35f);
        Box(Of.Paper, -0.722f, 1.077f, 0.105f, 0.15f, 0.004f, 0.21f, ry: 0.32f);
        for (int i = 0; i < 6; i++) Box(Of.Metal, -0.722f + 0.008f * i, 1.0795f, 0.04f + 0.024f * i, 0.10f - 0.012f * (i % 3), 0.001f, 0.003f, ry: 0.32f);
        Pipe(Of.Rubber, 0.012f, new(0.47f, 1.60f, -0.13f), new(0.49f, 1.66f, -0.13f), new(0.55f, 1.685f, -0.13f), new(0.61f, 1.66f, -0.13f), new(0.63f, 1.60f, -0.13f));
        foreach (int s in new[] { -1, 1 }) Rod(Of.Rubber, new(0.55f + s * 0.055f, 1.575f, -0.13f), new(0.55f + s * 0.095f, 1.575f, -0.13f), 0.042f);
        Pipe(Of.Rubber, 0.005f, new(0.64f, 1.54f, -0.13f), new(0.68f, 1.40f, -0.06f), new(0.70f, 1.20f, 0.06f), new(0.66f, 1.12f, 0.08f));
        Pipe(Of.Metal, 0.008f, new(0.55f, 1.685f, -0.13f), new(0.55f, 1.72f, -0.13f), new(0.55f, 1.94f, -0.20f));
        // leads behind the tubes
        for (int i = 0; i < 5; i++) Pipe(i % 2 == 0 ? Of.Rubber : Of.Metal, 0.008f, new(-0.36f + 0.012f * i, 1.42f, -0.40f), new(-0.42f + 0.02f * i, 1.62f, -0.46f), new(-0.50f - 0.03f * i, 1.91f, -0.44f));
    }

    private const float Angle = 0.55f;
    /// <summary>The middle of the glass of the monitor on side <paramref name="s"/>.</summary>
    private static Vector3 Side(int s) => new(s * 0.535f, 1.315f, -0.075f);

    /// <summary>The two monitors beside the main one: what is heard on the radio, and the units with their batteries.</summary>
    private void Screens()
    {
        var shader = new Shader
        {
            Code = """
                shader_type spatial;
                render_mode unshaded;
                uniform int kind = 0;
                uniform int units = 1;
                float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
                void fragment() {
                    vec2 p = UV;
                    vec3 amber = vec3(1.0, 0.62, 0.10);
                    float v = 0.05;
                    if (kind == 0) {
                        float t = floor(TIME * 8.0);
                        if (p.y < 0.45) { // the spectrum, with one carrier in it
                            float x = floor(p.x * 48.0);
                            float h = 0.08 + 0.10 * hash(vec2(x, t)) + 0.75 * exp(-pow((x - 29.0) / 1.6, 2.0)) + 0.25 * exp(-pow((x - 11.0) / 1.2, 2.0));
                            v += step(1.0 - p.y / 0.45, h) * step(0.2, fract(p.x * 48.0)) * 0.75;
                        } else { // and what it was a moment ago, running down
                            float row = floor((p.y - 0.45) * 60.0), x = floor(p.x * 48.0);
                            float n = hash(vec2(x, t - row));
                            v += 0.35 * n * n + 0.7 * exp(-pow((x - 29.0) / 1.4, 2.0)) * (0.6 + 0.4 * n) + 0.25 * exp(-pow((x - 11.0) / 1.0, 2.0)) * n;
                        }
                    } else { // a bar for each unit's battery
                        float row = floor(p.y * 6.0) - 1.0, f = fract(p.y * 6.0);
                        if (row >= 0.0 && row < float(units) && p.x > 0.42 && p.x < 0.92 && f > 0.25 && f < 0.7) v += step(0.25, fract(p.x * 24.0)) * 0.6;
                        if (p.y < 0.12 && p.y > 0.10) v += 0.4;
                    }
                    v *= 0.82 + 0.18 * sin(p.y * 420.0);
                    vec2 q = p * 2.0 - 1.0;
                    v *= 1.0 - 0.45 * dot(q * q, q * q);
                    ALBEDO = amber * v;
                }
                """,
        };
        for (int s = -1; s <= 1; s += 2)
        {
            var glass = new ShaderMaterial { Shader = shader };
            glass.SetShaderParameter("kind", s < 0 ? 0 : 1);
            glass.SetShaderParameter("units", Math.Min(Codes.Count, 5));
            var screen = new MeshInstance3D { Name = s < 0 ? "RadioScreen" : "UnitScreen", Mesh = new QuadMesh { Size = new Vector2(0.325f, 0.245f) }, MaterialOverride = glass, Position = Side(s), Rotation = new Vector3(0, -s * Angle, 0) };
            AddChild(screen);
            screen.AddChild(new OmniLight3D { Name = "Glow", Position = new Vector3(0, 0, 0.12f), LightColor = new Color(1, 0.66f, 0.2f), LightEnergy = 0.16f, OmniRange = 0.8f });
            if (s < 0) continue;
            for (int i = 0; i < Math.Min(Codes.Count, 5); i++)
                screen.AddChild(new Label3D
                {
                    Text = Codes[i], Position = new Vector3(-0.145f, 0.245f * (0.5f - (i + 1.47f) / 6), 0.002f), HorizontalAlignment = HorizontalAlignment.Left, FontSize = 32, PixelSize = 0.0007f, OutlineSize = 0,
                    Font = TerminalStyle.Mono, Modulate = new Color(1, 0.68f, 0.14f), Shaded = false,
                });
        }
    }
}
