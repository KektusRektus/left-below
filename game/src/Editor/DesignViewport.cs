using System;
using System.Collections.Generic;
using Godot;
using LeftBelow.Game.Debug;
using LeftBelow.Game.Terminal;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;

namespace LeftBelow.Game.Editor;

/// <summary>
/// The editor's 3D workspace: the unit on a 50 mm grid, its bodies as solid geometry (cuts really cut), the middle of
/// mass and the selected step outlined. Drag: orbit (left or right), pan (middle); wheel: zoom; click: pick a step.
/// </summary>
public partial class DesignViewport : SubViewportContainer
{
    private readonly SubViewport _view = new() { OwnWorld3D = true, HandleInputLocally = false, Msaa3D = Viewport.Msaa.Msaa4X };
    private readonly Camera3D _camera = new() { Fov = 35, Near = 0.01f, Far = 20 };
    private Node3D _model = null!, _marks = null!;
    private MeshInstance3D _grid = null!;
    private Vector3 _target;
    private float _yaw = 38, _pitch = -24, _distance = 0.95f;
    private Vector2 _pressed;
    private float _moved;
    private BuiltRobot? _built;

    /// <summary>A step was clicked (null: nothing there).</summary>
    public event Action<int?>? Picked;

    public DesignViewport()
    {
        Stretch = true;
        MouseFilter = MouseFilterEnum.Stop;
        SizeFlagsHorizontal = SizeFlagsVertical = SizeFlags.ExpandFill;
    }

    public override void _Ready()
    {
        AddChild(_view);
        _view.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = TerminalStyle.View,
                AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.62f, 0.72f, 0.8f), AmbientLightEnergy = 0.45f,
            },
        });
        _view.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-55, 35, 0), LightEnergy = 1.1f, ShadowEnabled = true });
        _view.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-15, -130, 0), LightEnergy = 0.35f });
        _view.AddChild(_camera);
        _grid = new MeshInstance3D { Mesh = GridMesh() };
        _view.AddChild(_grid);
        _view.AddChild(_model = new Node3D());
        _view.AddChild(_marks = new Node3D());
        Place();
    }

    /// <summary>Looks from above, the front, the side, or from a corner.</summary>
    public void Look(SketchPlane? from)
    {
        (_yaw, _pitch) = from switch { SketchPlane.Top => (0f, -89.9f), SketchPlane.Front => (90f, 0f), SketchPlane.Side => (0f, 0f), _ => (38f, -24f) };
        _target = Vector3.Zero;
        Place();
    }

    /// <summary>Draws what the design comes to.</summary>
    public void Show(BuiltRobot b, int? selected)
    {
        _built = b;
        foreach (Node n in _model.GetChildren()) n.QueueFree();
        foreach (Node n in _marks.GetChildren()) n.QueueFree();
        float floor = b.Chassis is { } c ? -(float)c.RideHeight : -0.12f;
        _grid.Position = new Vector3(0, floor, 0);

        if (b.Chassis is { } chassis)
        {
            var body = new Node3D { Position = SimConvert.ToGodot(b.BodyOrigin) };
            _model.AddChild(body);
            bool on = IsUndercarriage(selected);
            var model = new ChassisModel(chassis);
            var nodes = new ModelNodes(body, model.Parts, model.Joints, _ => on ? Selected : null);
            model.Pose(Array.Empty<Vec3>(), default, nodes.At, nodes.Turn);
            nodes.Place(lit: true);
        }

        var csg = new CsgCombiner3D();
        foreach (Solid s in b.Solids)
        {
            CsgShape3D shape = Shape(s, s.From, s.To, 0);
            shape.Operation = s.Operation == BodyOperation.Join ? CsgShape3D.OperationEnum.Union : CsgShape3D.OperationEnum.Subtraction;
            if (s.Operation == BodyOperation.Join && s.Wall > 0 && s.To - s.From > 2.2 * s.Wall && Shape(s, s.From + s.Wall, s.To - s.Wall, s.Wall) is { } inner)
            {
                // a shell: its own little body with the hollow taken out
                var shell = new CsgCombiner3D();
                inner.Operation = CsgShape3D.OperationEnum.Subtraction;
                SetMaterial(shape, s, selected);
                SetMaterial(inner, s, selected);
                shell.AddChild(shape);
                shell.AddChild(inner);
                csg.AddChild(shell);
                continue;
            }
            SetMaterial(shape, s, selected);
            csg.AddChild(shape);
        }
        _model.AddChild(csg);
        // a selected cut is nothing to see: show what it takes away
        foreach (Solid s in b.Solids)
            if (s.Operation == BodyOperation.Cut && s.Feature == selected)
            {
                CsgShape3D ghost = Shape(s, s.From, s.To, 0);
                SetGhost(ghost);
                _marks.AddChild(ghost);
            }

        foreach (PlacedPart p in b.Parts) DrawPart(p, p.Feature == selected);

        if (b.Mass > 0)
        {
            Vector3 com = SimConvert.ToGodot(b.CentreOfMass);
            _marks.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.006f, Height = 0.012f }, MaterialOverride = ComMark, Position = com });
            _marks.AddChild(new MeshInstance3D { Mesh = Lines(com, new Vector3(com.X, floor, com.Z), com - new Vector3(0.03f, 0, 0), com + new Vector3(0.03f, 0, 0), com - new Vector3(0, 0, 0.03f), com + new Vector3(0, 0, 0.03f)), MaterialOverride = ComMark });
        }
        // which way is forward
        _marks.AddChild(new MeshInstance3D
        {
            Mesh = Lines(new Vector3(0.3f, floor, 0), new Vector3(0.4f, floor, 0), new Vector3(0.4f, floor, 0), new Vector3(0.375f, floor, 0.015f), new Vector3(0.4f, floor, 0), new Vector3(0.375f, floor, -0.015f)),
            MaterialOverride = Line(TerminalStyle.WsEdit),
        });
    }

    private bool IsUndercarriage(int? id) => id is { } i && _built?.Design.Find(i) is UndercarriageFeature;

    /// <summary>A drawing in the colour of what is selected.</summary>
    private static Node3D Painted(Node3D n, bool selected)
    {
        if (!selected) return n;
        if (n is MeshInstance3D m) m.MaterialOverride = Selected;
        foreach (Node c in n.GetChildren()) if (c is Node3D d) Painted(d, true);
        return n;
    }

    private void DrawPart(PlacedPart p, bool selected)
    {
        BodyPart shape = p.Part.Id is PartCatalogue.Lidar
            ? BodyPart.Rod(p.At - new Vec3(0, 0, p.Part.Size.Z / 2), p.At + new Vec3(0, 0, p.Part.Size.Z / 2), p.Part.Size.X / 2)
            : p.Part.Id is PartCatalogue.Shotgun ? BodyPart.Rod(p.At - new Vec3(p.Part.Size.X / 2, 0, 0), p.At + new Vec3(p.Part.Size.X / 2, 0, 0), p.Part.Size.Y / 2)
            : BodyPart.Box(p.At, p.Part.Size);
        var m = new MeshInstance3D { Mesh = UnitBodyView.PartMesh(shape), MaterialOverride = selected ? Selected : Group(p.Part.Group) };
        UnitBodyView.PlacePart(m, shape);
        _model.AddChild(m);
        if (PartModel.Of(p.Part.Id) is { } drawn)
        {
            m.Visible = false;
            Mat3 tilt = Mat3.FromQuat(Quat.FromAxisAngle(Vec3.UnitY, p.Tilt)) * PartModel.Turn();
            _model.AddChild(Painted(PartLook.Solid(drawn, p.At - tilt * (drawn.Foot + new Vec3(0, 0, drawn.Size.Z / 2)), tilt), selected));
        }
        else if (p.Part.Id is PartCatalogue.Lidar)
        {
            m.Visible = false;
            _model.AddChild(Painted(new LidarLook { Position = SimConvert.ToGodot(p.At - new Vec3(0, 0, p.Part.Size.Z / 2)) }, selected));
        }
        else if (p.Part.Id is PartCatalogue.Arm)
        {
            m.Visible = false;
            var arm = new ArmLook();
            arm.Pose(ArmModel.InBox(p.At), 0, Vec3.UnitX);
            _model.AddChild(Painted(arm, selected));
        }
        else if (p.Part.Id is PartCatalogue.Rig or PartCatalogue.Saw)
        {
            m.Visible = false;
            var rig = new RigLook();
            LeftBelow.Sim.Robots.Payloads.ArmParams big = LeftBelow.Sim.Robots.Payloads.ArmParams.Of(p.Part.Id)!;
            rig.Pose(RigModel.Pose(big, RigModel.InBox(big, p.At, p.Part.Size), 0, Vec3.UnitX, RigModel.State.Rest));
            _model.AddChild(Painted(rig, selected));
        }
        if (selected)
        {
            // shines through what it is built into
            var glow = new MeshInstance3D { Mesh = m.Mesh, MaterialOverride = Through, Transform = m.Transform };
            _marks.AddChild(glow);
        }
        if (p.Part.Id != PartCatalogue.Head) return;
        // what the dToF sees: a 45° square cone
        double tan = Math.Tan(22.5 * MathUtil.Deg), l = selected ? 0.35 : 0.12;
        Vec3 fwd = new(Math.Cos(p.Tilt), 0, -Math.Sin(p.Tilt)), up = new(Math.Sin(p.Tilt), 0, Math.Cos(p.Tilt)), eye = p.At + new Vec3(p.Part.Size.X / 2, 0, 0);
        var c = new Vector3[4];
        for (int i = 0; i < 4; i++)
            c[i] = SimConvert.ToGodot(eye + (fwd + new Vec3(0, i is 0 or 3 ? tan : -tan, 0) + up * (i < 2 ? tan : -tan)) * l);
        Vector3 e = SimConvert.ToGodot(eye);
        _marks.AddChild(new MeshInstance3D { Mesh = Lines(e, c[0], e, c[1], e, c[2], e, c[3], c[0], c[1], c[1], c[2], c[2], c[3], c[3], c[0]), MaterialOverride = Line(TerminalStyle.WsSel) });
    }

    // ---- solids

    /// <summary>The profile's outline on its plane, counter-clockwise, drawn in by <paramref name="inset"/>.</summary>
    public static Vector2[] Outline(Solid s, double inset)
    {
        var l = new List<Vector2>();
        double hx = s.Half.X - inset, hy = s.Half.Y - inset;
        switch (s.Profile)
        {
            case ProfileKind.Circle:
                for (int i = 0; i < 48; i++) l.Add(new Vector2((float)(hx * Math.Cos(i * Math.Tau / 48)), (float)(hx * Math.Sin(i * Math.Tau / 48))));
                break;
            case ProfileKind.Rectangle:
            {
                double r = MathUtil.Clamp(Math.Min(s.Corner, Math.Min(s.Half.X, s.Half.Y)) - inset, 0, Math.Min(hx, hy) * 0.999);
                for (int q = 0; q < 4; q++)
                {
                    double cx = (q is 0 or 3 ? 1 : -1) * (hx - r), cy = (q < 2 ? 1 : -1) * (hy - r);
                    int n = r > 1e-5 ? 6 : 0;
                    for (int k = 0; k <= n; k++)
                    {
                        double a = (q + (n == 0 ? 0.5 : (double)k / n)) * Math.PI / 2;
                        l.Add(new Vector2((float)(cx + r * Math.Cos(a)), (float)(cy + r * Math.Sin(a))));
                    }
                }
                break;
            }
            default:
                foreach (Vec2 p in s.Points) l.Add(new Vector2((float)p.X, (float)p.Y));
                if (Geometry2D.IsPolygonClockwise(l.ToArray())) l.Reverse();
                if (inset > 0)
                {
                    var o = Geometry2D.OffsetPolygon(l.ToArray(), -(float)inset, Geometry2D.PolyJoinType.Miter);
                    return o.Count == 0 ? Array.Empty<Vector2>() : o[0];
                }
                break;
        }
        return l.ToArray();
    }

    private static CsgShape3D Shape(Solid s, double from, double to, double inset)
    {
        // the polygon lies in the node's XY plane and grows along -Z
        Vector3 u = SimConvert.ToGodot(Solid.Place(s.Plane, 1, 0, 0)), v = SimConvert.ToGodot(Solid.Place(s.Plane, 0, 1, 0)), n = SimConvert.ToGodot(Solid.Place(s.Plane, 0, 0, 1)), z = u.Cross(v);
        double at = z.Dot(n) > 0 ? to : from;
        Vector2[] outline = Outline(s, inset);
        return new CsgPolygon3D
        {
            Polygon = outline.Length >= 3 ? outline : new[] { Vector2.Zero, new Vector2(1e-4f, 0), new Vector2(0, 1e-4f) },
            Mode = CsgPolygon3D.ModeEnum.Depth, Depth = (float)(to - from),
            Transform = new Transform3D(new Basis(u, v, z), SimConvert.ToGodot(Solid.Place(s.Plane, s.Centre.X, s.Centre.Y, at))),
        };
    }

    private static void SetMaterial(CsgShape3D shape, Solid s, int? selected)
    {
        if (shape is CsgPolygon3D p) p.Material = s.Feature == selected && s.Operation == BodyOperation.Join ? Selected : MaterialOf(s.Material);
    }

    private static void SetGhost(CsgShape3D shape)
    {
        if (shape is CsgPolygon3D p) p.Material = Ghost;
    }

    // ---- looks

    private static StandardMaterial3D Matt(Color c, float metal = 0.1f, float rough = 0.7f) => new() { AlbedoColor = c, Metallic = metal, Roughness = rough };
    private static StandardMaterial3D Line(Color c) => new() { AlbedoColor = c, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
    private static readonly StandardMaterial3D Frame = Matt(new Color("#66727e"), 0.35f, 0.55f), Selected = Matt(TerminalStyle.WsSel), ComMark = new()
    {
        AlbedoColor = TerminalStyle.WsEdit, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true, RenderPriority = 10,
    };
    private static readonly StandardMaterial3D Ghost = new()
    {
        AlbedoColor = TerminalStyle.Bad with { A = 0.35f }, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true,
    };
    private static readonly StandardMaterial3D Through = new()
    {
        AlbedoColor = TerminalStyle.WsSel with { A = 0.4f }, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true,
    };
    private static readonly StandardMaterial3D Plastic = Matt(new Color("#c9ced3"), 0, 0.85f), Carbon = Matt(new Color("#23272c"), 0.2f, 0.4f), Aluminium = Matt(new Color("#aab6c0"), 0.8f, 0.35f),
        Steel = Matt(new Color("#7f8890"), 0.9f, 0.45f), Foam = Matt(new Color("#8fa3b5"), 0, 1);
    private static readonly StandardMaterial3D Sensor = Matt(new Color("#2f7ea3")), Power = Matt(new Color("#4c8f4a")), Payload = Matt(new Color("#b98a2a")), Weapon = Matt(new Color("#9c4030"));

    private static StandardMaterial3D MaterialOf(StructureMaterial m) => m switch
    {
        StructureMaterial.PrintedPlastic => Plastic, StructureMaterial.Carbon => Carbon, StructureMaterial.Aluminium => Aluminium, StructureMaterial.Steel => Steel, _ => Foam,
    };

    private static StandardMaterial3D Group(string g) => g switch { "Sensors" => Sensor, "Power" => Power, "Weapons" => Weapon, _ => Payload };

    private static ArrayMesh Lines(params Vector3[] pts)
    {
        var a = new Godot.Collections.Array();
        a.Resize((int)Mesh.ArrayType.Max);
        a[(int)Mesh.ArrayType.Vertex] = pts;
        var m = new ArrayMesh();
        m.AddSurfaceFromArrays(Mesh.PrimitiveType.Lines, a);
        return m;
    }

    private static ArrayMesh GridMesh()
    {
        var fine = new List<Vector3>();
        var coarse = new List<Vector3>();
        for (int i = -10; i <= 10; i++)
        {
            float x = i * 0.05f;
            List<Vector3> l = i % 2 == 0 ? coarse : fine;
            l.Add(new Vector3(x, 0, -0.5f)); l.Add(new Vector3(x, 0, 0.5f));
            l.Add(new Vector3(-0.5f, 0, x)); l.Add(new Vector3(0.5f, 0, x));
        }
        ArrayMesh m = Lines(fine.ToArray());
        ArrayMesh c = Lines(coarse.ToArray());
        m.AddSurfaceFromArrays(Mesh.PrimitiveType.Lines, c.SurfaceGetArrays(0));
        m.SurfaceSetMaterial(0, Line(new Color("#1a232c")));
        m.SurfaceSetMaterial(1, Line(new Color("#2b3b49")));
        return m;
    }

    // ---- camera and picking

    private void Place()
    {
        Basis r = new Basis(Vector3.Up, Mathf.DegToRad(_yaw)) * new Basis(Vector3.Right, Mathf.DegToRad(_pitch));
        _camera.Transform = new Transform3D(r, _target + r * new Vector3(0, 0, _distance));
    }

    public override void _GuiInput(InputEvent e)
    {
        switch (e)
        {
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp }: _distance = Mathf.Max(0.12f, _distance * 0.9f); break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelDown }: _distance = Mathf.Min(4, _distance / 0.9f); break;
            case InputEventMouseButton { Pressed: true } b:
                _pressed = b.Position;
                _moved = 0;
                return;
            case InputEventMouseButton { Pressed: false, ButtonIndex: MouseButton.Left } b when _moved < 5: Pick(b.Position); return;
            case InputEventMouseMotion m when (m.ButtonMask & MouseButtonMask.Middle) != 0:
                _target += _camera.Basis * new Vector3(-m.Relative.X, m.Relative.Y, 0) * (_distance * 0.0009f);
                break;
            case InputEventMouseMotion m when (m.ButtonMask & (MouseButtonMask.Left | MouseButtonMask.Right)) != 0:
                _moved += m.Relative.Length();
                _yaw -= m.Relative.X * 0.35f;
                _pitch = Mathf.Clamp(_pitch - m.Relative.Y * 0.35f, -89.9f, 60);
                break;
            default: return;
        }
        Place();
        AcceptEvent();
    }

    /// <summary>The first thing on the ray through the pointer: a part, a body or the undercarriage.</summary>
    private void Pick(Vector2 at)
    {
        if (_built is not { } b) return;
        Vec3 o = SimConvert.ToSim(_camera.ProjectRayOrigin(at)), d = SimConvert.ToSim(_camera.ProjectRayNormal(at));
        for (double t = 0.05; t < 6; t += 0.001)
        {
            Vec3 p = o + d * t;
            foreach (PlacedPart c in b.Parts)
            {
                Vec3 q = p - c.At, h = c.Part.Size * 0.5;
                if (Math.Abs(q.X) < h.X && Math.Abs(q.Y) < h.Y && Math.Abs(q.Z) < h.Z) { Picked?.Invoke(c.Feature); return; }
            }
            int hit = 0;
            foreach (Solid s in b.Solids) if (s.Contains(p)) hit = s.Operation == BodyOperation.Join ? s.Feature : 0;
            if (hit != 0) { Picked?.Invoke(hit); return; }
            if (b.Chassis is not { } ch) continue;
            Vec3 a = ch.BodySize * 0.5;
            if (Math.Abs(p.X) < a.X && Math.Abs(p.Y) < a.Y && Math.Abs(p.Z) < a.Z)
                foreach (Feature f in b.Design.Timeline) if (f is UndercarriageFeature) { Picked?.Invoke(f.Id); return; }
        }
        Picked?.Invoke(null);
    }
}
