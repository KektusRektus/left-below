using Godot;
using Saltopto.Sim.Numerics;

namespace Saltopto.Game.Debug;

/// <summary>The lidar: Patrik's model (assets-src/LIDAR.obj, origin under the tower). The tower turns about the vertical;
/// the head sits on its slanted face and turns about an axis of its own that the tower carries round.</summary>
public partial class LidarLook : Node3D
{
    private const string Path = "res://assets/models/robots/lidar.glb";
    /// <summary>Where the head's axis goes through the tower's, over the bottom [m], and its angle to the floor.</summary>
    public const double AxisHeight = 0.036, AxisAngle = 53.5 * MathUtil.Deg;
    /// <summary>Turns a second to look at. The real ones (11 and 180) would only flicker on a screen.</summary>
    private const double TowerTurns = 1.1, HeadTurns = 3.7;

    private static readonly Vector3 Axis = SimConvert.ToGodot(new Vec3(0, -System.Math.Cos(AxisAngle), System.Math.Sin(AxisAngle))).Normalized();
    private static readonly StandardMaterial3D Housing = new() { AlbedoColor = new Color(0.12f, 0.12f, 0.14f), Roughness = 0.35f, Metallic = 0.3f };
    private static readonly StandardMaterial3D HeadMaterial = new() { AlbedoColor = new Color(0.32f, 0.33f, 0.35f), Roughness = 0.4f, Metallic = 0.4f };
    private Node3D? _tower, _head;

    public LidarLook()
    {
        Name = "Lidar";
        if (GD.Load<PackedScene>(Path)?.Instantiate() is not Node3D model) return;
        AddChild(_tower = model);
        _head = model.FindChild("head", owned: false) as Node3D;
        if (model.FindChild("tower", owned: false) is MeshInstance3D t) t.MaterialOverride = Housing;
        if (_head is MeshInstance3D m) m.MaterialOverride = HeadMaterial;
    }

    /// <summary>Turns both to where they are at <paramref name="time"/> [s].</summary>
    public void Turn(double time)
    {
        if (_tower is not null) _tower.Basis = new Basis(Vector3.Up, (float)(time * TowerTurns % 1 * System.Math.Tau));
        if (_head is not null) _head.Basis = new Basis(Axis, (float)(time * HeadTurns % 1 * System.Math.Tau));
    }
}
