using System;
using System.Collections.Generic;
using Godot;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;

namespace LeftBelow.Game.Debug;

/// <summary>Draws a machine described by <see cref="ModelPart"/>s: one mesh per joint with a surface per colour.</summary>
public sealed class ModelNodes
{
    private static readonly Dictionary<int, StandardMaterial3D> Painted = new();

    private readonly MeshInstance3D[] _joints;
    private readonly List<StandardMaterial3D> _lamps = new();

    /// <summary>To be filled with where the joints are, then <see cref="Place"/>.</summary>
    public Vec3[] At { get; }
    public Mat3[] Turn { get; }

    /// <param name="own">A material for a part instead of its paint (null: the paint).</param>
    public ModelNodes(Node3D parent, IReadOnlyList<ModelPart> parts, int joints, Func<ModelPart, Material?>? own = null)
    {
        At = new Vec3[joints];
        Turn = new Mat3[joints];
        _joints = new MeshInstance3D[joints];
        var lamps = new Dictionary<int, StandardMaterial3D>();
        var surfaces = new List<(Material Material, SurfaceTool Tool)>[joints];
        foreach (ModelPart p in parts)
        {
            Material? m = own?.Invoke(p);
            if (m is null && p.Lamp)
            {
                if (!lamps.TryGetValue(p.Paint, out StandardMaterial3D? lamp)) _lamps.Add(lamps[p.Paint] = lamp = Lamp(p.Paint));
                m = lamp;
            }
            m ??= Paint(p.Paint);
            var on = surfaces[p.Joint] ??= new();
            int k = on.FindIndex(s => s.Material == m);
            if (k < 0)
            {
                k = on.Count;
                var tool = new SurfaceTool();
                tool.Begin(Mesh.PrimitiveType.Triangles);
                on.Add((m, tool));
            }
            var (mesh, at) = Shape(p.Shape);
            on[k].Tool.AppendFrom(mesh, 0, at);
        }
        for (int i = 0; i < joints; i++)
        {
            parent.AddChild(_joints[i] = new MeshInstance3D());
            if (surfaces[i] is not { } on) continue;
            ArrayMesh? mesh = null;
            foreach (var (_, tool) in on) mesh = mesh is null ? tool.Commit() : tool.Commit(mesh);
            for (int k = 0; k < on.Count; k++) mesh!.SurfaceSetMaterial(k, on[k].Material);
            _joints[i].Mesh = mesh;
        }
    }

    private static (Mesh Mesh, Transform3D At) Shape(BodyPart s)
    {
        if (s.Shape == PartShape.Box) return (new BoxMesh { Size = SimConvert.ToGodot(s.Size).Abs() }, new Transform3D(Basis.Identity, SimConvert.ToGodot(s.A)));
        Vector3 a = SimConvert.ToGodot(s.A), b = SimConvert.ToGodot(s.B), d = b - a;
        float l = Mathf.Max(d.Length(), 1e-5f);
        Vector3 y = d / l, x = (Mathf.Abs(y.Y) < 0.9f ? Vector3.Up : Vector3.Right).Cross(y).Normalized();
        return (new CylinderMesh { TopRadius = (float)s.Radius, BottomRadius = (float)s.Radius, Height = l, RadialSegments = s.Radius > 0.025 ? 16 : s.Radius > 0.008 ? 10 : 6, Rings = 0 },
            new Transform3D(new Basis(x, y, x.Cross(y)), (a + b) / 2));
    }

    public static StandardMaterial3D Paint(int paint)
    {
        if (Painted.TryGetValue(paint, out var m)) return m;
        return Painted[paint] = new StandardMaterial3D { AlbedoColor = Colour(paint), Roughness = 0.6f, Metallic = 0.35f };
    }

    private static Color Colour(int paint)
    {
        var (r, g, b) = Paints.Screen(paint);
        return new Color((float)r, (float)g, (float)b);
    }

    private static StandardMaterial3D Lamp(int paint) => new() { AlbedoColor = Colour(paint) * 0.3f, Emission = Colour(paint), EmissionEnergyMultiplier = 3 };

    /// <summary>Puts the joints where <see cref="At"/> and <see cref="Turn"/> have them.</summary>
    public void Place(bool lit)
    {
        for (int i = 0; i < _joints.Length; i++) _joints[i].Transform = new Transform3D(SimConvert.ToGodot(Turn[i]), SimConvert.ToGodot(At[i]));
        foreach (StandardMaterial3D m in _lamps) m.EmissionEnabled = lit;
    }
}
