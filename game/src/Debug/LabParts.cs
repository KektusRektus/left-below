using System.Collections.Generic;
using Godot;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;

namespace LeftBelow.Game.Debug;

/// <summary>What the labs for walking have in common: light, the things in the way, and a unit as it really looks.</summary>
internal static class LabParts
{
    private static readonly Dictionary<int, StandardMaterial3D> Paint = new();

    public static void Light(Node3D to)
    {
        to.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-55, 35, 0), LightEnergy = 1.1f, ShadowEnabled = true });
        to.AddChild(new WorldEnvironment
        {
            Environment = new Environment
            {
                BackgroundMode = Environment.BGMode.Color, BackgroundColor = new Color(0.08f, 0.09f, 0.1f),
                AmbientLightSource = Environment.AmbientSource.Color, AmbientLightColor = new Color(0.45f, 0.47f, 0.5f),
            },
        });
    }

    public static MeshInstance3D Floor(float x, float z) => new()
    {
        Mesh = new PlaneMesh { Size = new Vector2(x, z) },
        MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.27f, 0.27f, 0.26f), Roughness = 0.95f },
    };

    public static MeshInstance3D Shown(Prim p)
    {
        if (!Paint.TryGetValue(p.Material, out var mat))
            Paint[p.Material] = mat = new StandardMaterial3D { AlbedoColor = SimConvert.ToColor(Materials.All[p.Material].Color), Roughness = 0.9f };
        (Mesh mesh, Basis basis) = p.Type switch
        {
            PrimType.Box => ((Mesh)new BoxMesh { Size = new Vector3((float)p.HalfExtents.X, (float)p.HalfExtents.Z, (float)p.HalfExtents.Y) * 2 }, SimConvert.ToGodot(p.Rotation)),
            PrimType.Chunk => (LevelDebugView.ChunkMesh(p), SimConvert.ToGodot(p.Rotation)),
            _ => (new CylinderMesh { TopRadius = (float)p.Radius, BottomRadius = (float)p.Radius, Height = (float)p.HalfLength * 2, RadialSegments = 8, Rings = 1 },
                new Basis(new Quaternion(Vector3.Up, SimConvert.ToGodot(p.Axis).Normalized()))),
        };
        return new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Transform = new Transform3D(basis, SimConvert.ToGodot(p.Center)) };
    }
}

/// <summary>A unit in a lab, as it really looks; a leg that is in the air is orange.</summary>
internal sealed class LabUnit
{
    private readonly ChassisModel _model;
    private readonly ModelNodes _nodes;
    private readonly StandardMaterial3D[] _legs;

    public Node3D Box { get; } = new();

    public LabUnit(Node3D parent, ChassisParams chassis, string name)
    {
        parent.AddChild(Box);
        _model = new ChassisModel(chassis);
        _legs = new StandardMaterial3D[8];
        for (int i = 0; i < _legs.Length; i++) _legs[i] = (StandardMaterial3D)ModelNodes.Paint(Paints.WalkerLeg).Duplicate();
        _nodes = new ModelNodes(Box, _model.Parts, _model.Joints, p => p.Of is > 0 and <= 8 ? _legs[p.Of - 1] : null);
        Box.AddChild(new Label3D { Text = name, Position = new Vector3(0, 0.25f, 0), PixelSize = 0.0014f, FontSize = 48, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled });
    }

    public void Show(ILocomotion d)
    {
        Mat3 turn = Mat3.FromQuat(d.Attitude);
        Box.GlobalTransform = new Transform3D(SimConvert.ToGodot(turn), SimConvert.ToGodot(d.Position));
        var feet = new List<Vec3>();
        foreach (FootState f in d.Feet) feet.Add(turn.TransposeMultiply(f.World - d.Position));
        _model.Pose(feet, new ChassisMotion { Spine = d.Spine }, _nodes.At, _nodes.Turn);
        _nodes.Place(true);
        for (int i = 0; i < feet.Count; i++) _legs[i].AlbedoColor = d.Feet[i].Stands ? new Color(0.9f, 0.92f, 0.95f) : new Color(1f, 0.7f, 0.2f);
    }
}
