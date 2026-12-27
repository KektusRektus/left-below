using Godot;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Game.Debug;

/// <summary>Patrik's drawings of what is mounted on a unit, in the colours the simulated cameras see too
/// (<see cref="Paints"/>).</summary>
public static class ModuleMesh
{
    private static readonly System.Collections.Generic.Dictionary<int, StandardMaterial3D> Made = new();

    public static StandardMaterial3D Paint(int paint)
    {
        if (Made.TryGetValue(paint, out var m)) return m;
        var (r, g, b) = Paints.Screen(paint);
        return Made[paint] = new StandardMaterial3D { AlbedoColor = new Color((float)r, (float)g, (float)b), Roughness = paint == Paints.TurretLens ? 0.1f : 0.5f, Metallic = 0.2f };
    }

    /// <summary>A model with its bodies painted by body and material name.</summary>
    public static Node3D? Load(string path, System.Func<string, string, int> paint)
    {
        if (GD.Load<PackedScene>(path)?.Instantiate() is not Node3D model) return null;
        foreach (Node n in model.GetChildren())
            if (n is MeshInstance3D m)
                for (int i = 0; i < m.Mesh.GetSurfaceCount(); i++)
                    m.SetSurfaceOverrideMaterial(i, Paint(paint(m.Name, m.Mesh.SurfaceGetMaterial(i)?.ResourceName ?? "")));
        return model;
    }

    /// <summary>A turn given in the simulation's axes.</summary>
    public static Basis Turn(Mat3 r) => SimConvert.ToGodot(r);
}

/// <summary>The lidar (assets-src/LIDAR.obj, origin under the tower): the tower turns about the vertical, the head sits on
/// its slanted face and turns about an axis of its own that the tower carries round.</summary>
public partial class LidarLook : Node3D
{
    private readonly Node3D? _tower, _head;
    private static readonly Vector3 Axis = SimConvert.ToGodot(LidarModel.Axis).Normalized();

    public LidarLook()
    {
        Name = "Lidar";
        if ((_tower = ModuleMesh.Load("res://assets/models/robots/lidar.glb", Paints.Lidar)) is null) return;
        AddChild(_tower);
        _head = _tower.FindChild("head", owned: false) as Node3D;
    }

    /// <summary>Turns both to where they are at <paramref name="time"/> [s].</summary>
    public void Turn(double time)
    {
        if (_tower is not null) _tower.Basis = new Basis(Vector3.Up, (float)LidarModel.Tower(time));
        if (_head is not null) _head.Basis = new Basis(Axis, (float)LidarModel.Head(time));
    }
}

/// <summary>The turret (assets-src/Turret_.obj): all of it turns, the head with the gun rises.</summary>
public partial class TurretLook : Node3D
{
    private readonly Node3D? _model, _head;

    public TurretLook()
    {
        Name = "Turret";
        if ((_model = ModuleMesh.Load("res://assets/models/robots/turret.glb", Paints.Turret)) is null) return;
        AddChild(_model);
        _head = _model.FindChild(TurretModel.HeadBody, owned: false) as Node3D;
        Point(0, 0);
    }

    public void Point(double bearing, double elevation)
    {
        if (_model is not null) _model.Basis = ModuleMesh.Turn(TurretModel.Turn(bearing));
        if (_head is not null) _head.Basis = ModuleMesh.Turn(TurretModel.Raise(elevation));
    }
}

/// <summary>Meshes from the drawings that have no file of the game's own (tools/models): the ones the simulated cameras see.</summary>
public static class LookMesh
{
    private static readonly System.Collections.Generic.Dictionary<(MeshLook, bool), ArrayMesh> Made = new();

    private static readonly System.Collections.Generic.Dictionary<int, StandardMaterial3D> Sheets = new();

    /// <summary>The drawings have plates whose corners go round the wrong way (hundreds in every arm): seen from one side only they would be
    /// see-through from the other. The simulated cameras take both sides too.</summary>
    private static StandardMaterial3D BothSides(int paint)
    {
        if (Sheets.TryGetValue(paint, out StandardMaterial3D? m)) return m;
        m = (StandardMaterial3D)ModuleMesh.Paint(paint).Duplicate();
        m.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
        return Sheets[paint] = m;
    }

    /// <param name="mirrored">Upside down (the second of a pair of jaws).</param>
    public static ArrayMesh Of(MeshLook look, bool mirrored = false)
    {
        if (Made.TryGetValue((look, mirrored), out ArrayMesh? mesh)) return mesh;
        var by = new System.Collections.Generic.Dictionary<int, (System.Collections.Generic.List<Vector3> At, System.Collections.Generic.List<Vector3> Normal)>();
        Vector3 To(Vec3 v) => SimConvert.ToGodot(mirrored ? v with { Z = -v.Z } : v);
        foreach (var (a, b, c, n, paint) in look.All())
        {
            if (!by.TryGetValue(paint, out var on)) by[paint] = on = (new(), new());
            // (Godot has the front where the corners go round clockwise)
            foreach (Vec3 v in mirrored ? new[] { a, b, c } : new[] { a, c, b }) on.At.Add(To(v));
            for (int k = 0; k < 3; k++) on.Normal.Add(To(n));
        }
        mesh = new ArrayMesh();
        foreach (var (paint, on) in by)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = on.At.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = on.Normal.ToArray();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, BothSides(paint));
        }
        return Made[(look, mirrored)] = mesh;
    }
}

/// <summary>One of the two strong arms, posed by <see cref="RigModel"/>.</summary>
public partial class RigLook : Node3D
{
    private MeshInstance3D[] _bodies = System.Array.Empty<MeshInstance3D>();

    public RigLook() => Name = "Rig";

    public void Pose(System.Collections.Generic.IReadOnlyList<Placed> bodies)
    {
        if (_bodies.Length != bodies.Count)
        {
            foreach (MeshInstance3D m in _bodies) m.QueueFree();
            _bodies = new MeshInstance3D[bodies.Count];
            for (int i = 0; i < _bodies.Length; i++) AddChild(_bodies[i] = new MeshInstance3D { Mesh = LookMesh.Of(bodies[i].Mesh, bodies[i].Mirrored) });
        }
        for (int i = 0; i < _bodies.Length; i++) _bodies[i].Transform = new Transform3D(ModuleMesh.Turn(bodies[i].Turn), SimConvert.ToGodot(bodies[i].At));
    }
}
