using System.Collections.Generic;
using Godot;
using Saltopto.Sim.Creatures;
using Saltopto.Sim.Looks;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Robots.Locomotion;

namespace Saltopto.Game.Debug;

/// <summary>A hostile machine in the true view: the shapes and joints of <see cref="MachineModel"/>, the same that the
/// units' cameras see.</summary>
public sealed partial class CreatureView : Node3D
{
    private static readonly Dictionary<int, StandardMaterial3D> Painted = new();

    private MachineModel _model = null!;
    private Node3D[] _joints = null!;
    private Vec3[] _at = null!;
    private Mat3[] _turn = null!;
    private readonly List<StandardMaterial3D> _lamps = new();

    public static CreatureView Build(Breed b, int seed)
    {
        var v = new CreatureView { Name = b.Name + seed, _model = new MachineModel(b, seed) };
        v._joints = new Node3D[v._model.Joints];
        v._at = new Vec3[v._model.Joints];
        v._turn = new Mat3[v._model.Joints];
        for (int i = 0; i < v._joints.Length; i++) v.AddChild(v._joints[i] = new Node3D());
        foreach (MachineModel.Part p in v._model.Parts) v._joints[p.Joint].AddChild(v.Shape(p));
        return v;
    }

    private MeshInstance3D Shape(MachineModel.Part p)
    {
        BodyPart s = p.Shape;
        var n = new MeshInstance3D { MaterialOverride = p.Lamp ? Lamp(p.Paint) : Paint(p.Paint) };
        if (s.Shape == PartShape.Box)
        {
            n.Mesh = new BoxMesh { Size = new Vector3((float)s.Size.X, (float)s.Size.Z, (float)s.Size.Y) };
            n.Position = SimConvert.ToGodot(s.A);
            return n;
        }
        Vector3 a = SimConvert.ToGodot(s.A), b = SimConvert.ToGodot(s.B), d = b - a;
        n.Mesh = new CylinderMesh { TopRadius = (float)s.Radius, BottomRadius = (float)s.Radius, Height = d.Length(), RadialSegments = s.Radius > 0.03 ? 12 : 6, Rings = 1 };
        n.Position = (a + b) / 2;
        Vector3 y = d.Normalized(), x = (Mathf.Abs(y.Y) < 0.9f ? Vector3.Up : Vector3.Right).Cross(y).Normalized();
        n.Basis = new Basis(x, y, x.Cross(y));
        return n;
    }

    private static StandardMaterial3D Paint(int paint)
    {
        if (Painted.TryGetValue(paint, out var m)) return m;
        var (r, g, b) = Paints.Screen(paint);
        return Painted[paint] = new StandardMaterial3D { AlbedoColor = new Color((float)r, (float)g, (float)b), Roughness = 0.6f, Metallic = 0.35f };
    }

    private StandardMaterial3D Lamp(int paint)
    {
        var (r, g, b) = Paints.Screen(paint);
        var c = new Color((float)r, (float)g, (float)b);
        var m = new StandardMaterial3D { AlbedoColor = c * 0.3f, Emission = c, EmissionEnergyMultiplier = 3 };
        _lamps.Add(m);
        return m;
    }

    public void Show(Thing t, double time)
    {
        Visible &= t.State != ThingState.Duct;
        _model.Pose(t, time, _at, _turn);
        for (int i = 0; i < _joints.Length; i++) _joints[i].Transform = new Transform3D(SimConvert.ToGodot(_turn[i]), SimConvert.ToGodot(_at[i]));
        bool lit = MachineModel.Lit(t, time);
        foreach (StandardMaterial3D m in _lamps) m.EmissionEnabled = lit;
    }
}
