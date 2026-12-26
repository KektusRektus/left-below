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

/// <summary>The arm (assets-src/Uarm.obj), posed by <see cref="ArmModel"/>.</summary>
public partial class ArmLook : Node3D
{
    private readonly Node3D?[] _bodies = new Node3D?[ArmModel.Names.Length];
    private readonly MeshInstance3D[] _fingers = new MeshInstance3D[2];

    public ArmLook()
    {
        Name = "Arm";
        for (int i = 0; i < 2; i++)
            AddChild(_fingers[i] = new MeshInstance3D
            {
                Visible = false, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.32f, 0.32f, 0.34f), Roughness = 0.8f },
                Mesh = new CylinderMesh { TopRadius = (float)ArmModel.FingerRadius, BottomRadius = (float)ArmModel.FingerRadius, Height = 1, RadialSegments = 6, Rings = 1 },
            });
        if (ModuleMesh.Load("res://assets/models/robots/arm.glb", Paints.Cad) is not { } model) return;
        AddChild(model);
        for (int i = 0; i < _bodies.Length; i++) _bodies[i] = model.FindChild(ArmModel.Names[i], owned: false) as Node3D;
    }

    /// <summary>In the parent's frame, as <see cref="ArmModel.Pose"/>.</summary>
    /// <param name="grip">It is led by hand, with the fingers closed this far (null: it is not).</param>
    public void Pose(Vec3 mount, double stretch, Vec3 goal, double? grip = null)
    {
        var pose = ArmModel.Pose(mount, stretch, goal, grip is not null);
        for (int i = 0; i < 2; i++)
        {
            _fingers[i].Visible = grip is not null;
            if (grip is null) continue;
            var (from, to) = ArmModel.Fingers(pose, grip.Value)[i];
            Vector3 a = SimConvert.ToGodot(from), b = SimConvert.ToGodot(to);
            _fingers[i].Transform = new Transform3D(new Basis(new Quaternion(Vector3.Up, (b - a).Normalized())).ScaledLocal(new Vector3(1, (b - a).Length(), 1)), (a + b) / 2);
        }
        for (int i = 0; i < pose.Length; i++)
            if (_bodies[i] is { } b) b.Transform = new Transform3D(ModuleMesh.Turn(pose[i].Turn), SimConvert.ToGodot(pose[i].At));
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
