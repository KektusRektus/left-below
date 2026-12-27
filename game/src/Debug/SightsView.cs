using System.Collections.Generic;
using Godot;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Game.Debug;

/// <summary>What there is to work on in the true view: breakers, cables, slits of a saw, finds, sparks. The same shapes that the cameras of the units see
/// (<see cref="Sight"/>); each is built again only when something on it changed.</summary>
public sealed partial class SightsView : Node3D
{
    private static readonly StandardMaterial3D Dull = new() { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.8f, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
    private static readonly StandardMaterial3D Lit = new() { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled };

    private readonly Dictionary<Sight, MeshInstance3D> _drawn = new();
    private readonly HashSet<Sight> _there = new();
    private readonly List<Sight> _gone = new();

    public void Show(IReadOnlyList<Sight> sights)
    {
        _there.Clear();
        foreach (Sight s in sights)
        {
            _there.Add(s);
            if (_drawn.ContainsKey(s)) continue;
            MeshInstance3D node = _drawn[s] = TrueLayer.Put(new MeshInstance3D { Mesh = Build(s) });
            AddChild(node);
        }
        _gone.Clear();
        foreach (Sight s in _drawn.Keys) if (!_there.Contains(s)) _gone.Add(s);
        foreach (Sight s in _gone) { _drawn[s].QueueFree(); _drawn.Remove(s); }
    }

    private static ArrayMesh Build(Sight s)
    {
        var dull = new SurfaceTool();
        var lit = new SurfaceTool();
        dull.Begin(Mesh.PrimitiveType.Triangles);
        lit.Begin(Mesh.PrimitiveType.Triangles);
        int dulls = 0, lits = 0;
        foreach (var (a, b, c, normal, paint) in s.All())
        {
            bool glows = Paints.Glows(paint);
            SurfaceTool t = glows ? lit : dull;
            if (glows) lits++; else dulls++;
            var (r, g, bl) = Paints.Screen(paint);
            t.SetColor(new Color((float)r, (float)g, (float)bl));
            t.SetNormal(SimConvert.ToGodot(normal));
            // (Godot has the front where the corners go round clockwise; the wrong way round a lamp would light the inside of it)
            bool round = Vec3.Dot(Vec3.Cross(b - a, c - a), normal) > 0;
            t.AddVertex(SimConvert.ToGodot(a));
            t.AddVertex(SimConvert.ToGodot(round ? c : b));
            t.AddVertex(SimConvert.ToGodot(round ? b : c));
        }
        var mesh = new ArrayMesh();
        if (dulls > 0) { dull.Commit(mesh); mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, Dull); }
        if (lits > 0) { lit.Commit(mesh); mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, Lit); }
        return mesh;
    }
}
