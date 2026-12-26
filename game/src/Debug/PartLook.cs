using System.Collections.Generic;
using Godot;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Game.Debug;

/// <summary>Patrik's drawings of single parts (<see cref="PartModel"/>): solid in the truth view, on units and in the editor,
/// and their edges on the map.</summary>
public static class PartLook
{
    private static readonly Dictionary<PartModel, Mesh> Lines = new();

    private static string Path(PartModel m) => $"res://assets/models/{(ResourceLoader.Exists($"res://assets/models/props/{m.File}.glb") ? "props" : "robots")}/{m.File}.glb";

    /// <summary>The part in its colours, its file's origin at <paramref name="at"/> of the parent.</summary>
    public static Node3D Solid(PartModel m, Vec3 at, Mat3 turn)
    {
        Node3D n = ResourceLoader.Exists(Path(m)) ? ModuleMesh.Load(Path(m), Paints.Cad) ?? new Node3D() : new MeshInstance3D { Mesh = LookMesh.Of(m.Mesh) };
        n.Name = m.File;
        n.Transform = new Transform3D(ModuleMesh.Turn(turn), SimConvert.ToGodot(at));
        return n;
    }

    /// <summary>The part on the floor at <paramref name="foot"/>, facing <paramref name="yaw"/>.</summary>
    public static Node3D Standing(string part, Vec3 foot, double yaw)
    {
        PartModel m = PartModel.Of(part)!;
        Mat3 turn = PartModel.Turn(yaw);
        return Solid(m, m.On(foot, turn), turn);
    }

    /// <summary>Its edges; the node's origin is where it stands.</summary>
    public static Node3D OnMap(string part, Color colour, double yaw)
    {
        PartModel m = PartModel.Of(part)!;
        Mat3 turn = PartModel.Turn(yaw);
        if (!Lines.TryGetValue(m, out Mesh? mesh)) Lines[m] = mesh = Edges(MeshOf(m));
        var n = new Node3D { Name = part };
        n.AddChild(new MeshInstance3D
        {
            Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = colour },
            Transform = new Transform3D(ModuleMesh.Turn(turn), SimConvert.ToGodot(m.On(Vec3.Zero, turn))),
        });
        return n;
    }

    private static Mesh MeshOf(PartModel m)
    {
        if (!ResourceLoader.Exists(Path(m))) return LookMesh.Of(m.Mesh);
        Node? scene = GD.Load<PackedScene>(Path(m))?.Instantiate();
        Mesh? mesh = scene is null ? null : Find(scene)?.Mesh;
        scene?.QueueFree();
        return mesh ?? new BoxMesh { Size = new Vector3((float)m.Size.Y, (float)m.Size.Z, (float)m.Size.X) };
    }

    private static MeshInstance3D? Find(Node n)
    {
        if (n is MeshInstance3D m) return m;
        foreach (Node c in n.GetChildren()) if (Find(c) is { } found) return found;
        return null;
    }

    /// <summary>The edges where two faces meet at more than 25 degrees.</summary>
    private static Mesh Edges(Mesh mesh)
    {
        Vector3[] f = mesh.GetFaces();
        var seen = new Dictionary<(Vector3I, Vector3I), (Vector3 A, Vector3 B, Vector3 Normal, bool Sharp)>();
        static Vector3I Key(Vector3 v) => (Vector3I)(v * 1e5f).Round();
        for (int t = 0; t + 2 < f.Length; t += 3)
        {
            Vector3 n = (f[t + 1] - f[t]).Cross(f[t + 2] - f[t]).Normalized();
            for (int k = 0; k < 3; k++)
            {
                Vector3 a = f[t + k], b = f[t + (k + 1) % 3];
                Vector3I ka = Key(a), kb = Key(b);
                var key = ka < kb ? (ka, kb) : (kb, ka);
                // an edge nobody shares is one too
                seen[key] = seen.TryGetValue(key, out var e) ? e with { Sharp = e.Normal.Dot(n) < 0.906f } : (a, b, n, true);
            }
        }
        var lines = new ImmediateMesh();
        lines.SurfaceBegin(Mesh.PrimitiveType.Lines);
        foreach (var e in seen.Values)
            if (e.Sharp) { lines.SurfaceAddVertex(e.A); lines.SurfaceAddVertex(e.B); }
        lines.SurfaceEnd();
        return lines;
    }
}
