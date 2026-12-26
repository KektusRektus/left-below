using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Looks;

/// <summary>What tools/models/make_work.py draws: arms with their tools, what they work on and what comes out of it. A file is read
/// when something of it is first asked for.</summary>
public static class WorkModels
{
    private static readonly Dictionary<string, Dictionary<string, MeshLook>> Files = new();

    public static MeshLook Of(string file, string body)
    {
        lock (Files)
        {
            if (!Files.TryGetValue(file, out Dictionary<string, MeshLook>? bodies)) Files[file] = bodies = MeshLook.Load(file, Paints.Named);
            return bodies[body];
        }
    }

    /// <summary>A find by its name, standing on the middle of its underside.</summary>
    public static MeshLook Find(string name) => Of("finds", name);
    public static bool HasFind(string name)
    {
        lock (Files) if (Files.TryGetValue("finds", out var f)) return f.ContainsKey(name);
        _ = Of("finds", "motor");
        return HasFind(name);
    }
}

/// <summary>A body where it is.</summary>
public readonly record struct Placed(MeshLook Mesh, Vec3 At, Mat3 Turn, bool Mirrored = false)
{
    /// <summary>The nearer of this and what was found so far.</summary>
    internal bool Ray(Vec3 o, Vec3 d, ref double best, ref Vec3 normal, ref int paint)
    {
        Vec3 start = Turn.TransposeMultiply(o - At), way = Turn.TransposeMultiply(d);
        if (Mirrored) (start, way) = (start with { Z = -start.Z }, way with { Z = -way.Z });
        if (!Mesh.Ray(start, way, best, out double t, out Vec3 n, out int p)) return false;
        if (Mirrored) n = n with { Z = -n.Z };
        (best, normal, paint) = (t, Turn * n, p);
        return true;
    }
}
