using System.Collections.Generic;
using Godot;

namespace Saltopto.Game.Debug;

/// <summary>A dropped relay: Patrik's model (assets-src/props/relay.obj), solid in the truth view, its edges on the map.
/// Drawn at 100 mm, scaled to the 30 mm the part has in the catalogue.
/// The origin is on the floor.</summary>
public static class RelayLook
{
    private const string Path = "res://assets/models/props/relay.glb";
    private static readonly Color MapColour = new("#9ad8ff");
    private static readonly StandardMaterial3D Housing = new() { AlbedoColor = new Color(0.5f, 0.51f, 0.5f), Metallic = 0.4f, Roughness = 0.5f };
    private static readonly StandardMaterial3D Line = new() { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = MapColour };
    private static Mesh? _solid, _edges;

    public static MeshInstance3D Solid() => new() { Name = "RelayBody", Mesh = _solid ??= Load(), MaterialOverride = Housing };

    public static MeshInstance3D OnMap() => new()
    {
        Name = "Relay", Mesh = _edges ??= Edges(_solid ??= Load()), MaterialOverride = Line, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
    };

    private static Mesh Load()
    {
        if (GD.Load<PackedScene>(Path)?.Instantiate() is { } scene)
        {
            Mesh? mesh = Find(scene)?.Mesh;
            scene.QueueFree();
            if (mesh is not null) return mesh;
        }
        return new BoxMesh { Size = new Vector3(0.03f, 0.027f, 0.03f) };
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
