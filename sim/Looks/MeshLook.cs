using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Looks;

/// <summary>A body drawn in CAD, as triangles a ray can meet (metres, the CAD file's axes). Made from the .obj by
/// tools/models/obj_to_look.py and built into the simulation, so that the simulated camera sees the same part as the
/// player does. Only for looking: nothing collides with it.</summary>
public sealed class MeshLook
{
    private readonly record struct Tri(Vec3 A, Vec3 U, Vec3 V, Vec3 Normal, int Paint);
    private readonly record struct Node(Vec3 Low, Vec3 High, int From, int Count, int Right);

    private readonly Tri[] _tris;
    private readonly List<Node> _nodes = new();

    private MeshLook(List<Tri> tris)
    {
        _tris = tris.ToArray();
        Split(0, _tris.Length);
    }

    public int Triangles => _tris.Length;

    /// <summary>Every triangle: its corners, the way it faces and its colour (for the game to draw the same part).</summary>
    public IEnumerable<(Vec3 A, Vec3 B, Vec3 C, Vec3 Normal, int Paint)> All()
    {
        foreach (Tri t in _tris) yield return (t.A, t.A + t.U, t.A + t.V, t.Normal, t.Paint);
    }
    /// <summary>Corners of the box around it.</summary>
    public Vec3 Low => _nodes[0].Low;
    public Vec3 High => _nodes[0].High;

    /// <summary>The bodies of a built-in part by name.</summary>
    /// <param name="paint">Colour (<see cref="Paints"/>) of a body's material.</param>
    public static Dictionary<string, MeshLook> Load(string part, Func<string, string, int> paint)
    {
        using Stream s = typeof(MeshLook).Assembly.GetManifestResourceStream($"LeftBelow.Sim.Looks.{part}.look") ?? throw new FileNotFoundException(part);
        using var r = new StreamReader(s);
        var bodies = new Dictionary<string, List<Tri>>();
        List<Tri> to = new();
        string body = "", material = "";
        while (r.ReadLine() is { } line)
        {
            if (line.StartsWith("b ")) { body = line[2..]; if (!bodies.TryGetValue(body, out to!)) bodies[body] = to = new(); continue; }
            if (line.StartsWith("m ")) { material = line[2..]; continue; }
            string[] w = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (w.Length != 9) continue;
            Vec3 P(int i) => new Vec3(F(w[i]), F(w[i + 1]), F(w[i + 2])) * 0.001;
            Vec3 a = P(0), u = P(3) - a, v = P(6) - a, n = Vec3.Cross(u, v);
            if (n.Length > 1e-14) to.Add(new Tri(a, u, v, n.Normalized(), paint(body, material)));
        }
        var made = new Dictionary<string, MeshLook>();
        foreach (var (name, tris) in bodies) made[name] = new MeshLook(tris);
        return made;
    }

    private static double F(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>Halves the triangles along the longest side until few are left in a box.</summary>
    private int Split(int from, int count)
    {
        Vec3 low = new(1e9, 1e9, 1e9), high = new(-1e9, -1e9, -1e9);
        for (int i = from; i < from + count; i++)
            foreach (Vec3 p in new[] { _tris[i].A, _tris[i].A + _tris[i].U, _tris[i].A + _tris[i].V })
            {
                low = new(Math.Min(low.X, p.X), Math.Min(low.Y, p.Y), Math.Min(low.Z, p.Z));
                high = new(Math.Max(high.X, p.X), Math.Max(high.Y, p.Y), Math.Max(high.Z, p.Z));
            }
        int at = _nodes.Count;
        _nodes.Add(new Node(low, high, from, count, 0));
        if (count <= 6) return at;
        Vec3 size = high - low;
        Func<Tri, double> key = size.X >= size.Y && size.X >= size.Z ? t => 3 * t.A.X + t.U.X + t.V.X : size.Y >= size.Z ? t => 3 * t.A.Y + t.U.Y + t.V.Y : t => 3 * t.A.Z + t.U.Z + t.V.Z;
        var keys = new double[count];
        for (int i = 0; i < count; i++) keys[i] = key(_tris[from + i]);
        var part = new Tri[count];
        Array.Copy(_tris, from, part, 0, count);
        Array.Sort(keys, part);
        Array.Copy(part, 0, _tris, from, count);
        Split(from, count / 2);
        int right = Split(from + count / 2, count - count / 2);
        _nodes[at] = new Node(low, high, from, 0, right);
        return at;
    }

    /// <summary>The first triangle a ray meets before <paramref name="tMax"/>, from either side.</summary>
    public bool Ray(Vec3 o, Vec3 d, double tMax, out double t, out Vec3 normal, out int paint)
    {
        t = tMax;
        normal = default;
        paint = 0;
        bool hit = false;
        Span<int> stack = stackalloc int[48];
        int n = 0;
        stack[n++] = 0;
        var inv = new Vec3(1 / d.X, 1 / d.Y, 1 / d.Z);
        while (n > 0)
        {
            int k = stack[--n];
            Node b = _nodes[k];
            double t0 = 0, t1 = t;
            Slab(b.Low.X, b.High.X, o.X, inv.X, ref t0, ref t1);
            Slab(b.Low.Y, b.High.Y, o.Y, inv.Y, ref t0, ref t1);
            Slab(b.Low.Z, b.High.Z, o.Z, inv.Z, ref t0, ref t1);
            if (t0 > t1 + 1e-12) continue;
            if (b.Count == 0) { stack[n++] = b.Right; stack[n++] = k + 1; continue; }
            for (int i = b.From; i < b.From + b.Count; i++)
            {
                ref readonly Tri f = ref _tris[i];
                Vec3 p = Vec3.Cross(d, f.V);
                double det = Vec3.Dot(f.U, p);
                if (Math.Abs(det) < 1e-16) continue;
                Vec3 s = o - f.A;
                double u = Vec3.Dot(s, p) / det;
                if (u < -1e-9 || u > 1 + 1e-9) continue;
                Vec3 q = Vec3.Cross(s, f.U);
                double v = Vec3.Dot(d, q) / det;
                if (v < -1e-9 || u + v > 1 + 1e-9) continue;
                double at = Vec3.Dot(f.V, q) / det;
                if (at <= 1e-9 || at >= t) continue;
                (t, normal, paint, hit) = (at, Vec3.Dot(f.Normal, d) > 0 ? f.Normal * -1 : f.Normal, f.Paint, true);
            }
        }
        return hit;
    }

    private static void Slab(double low, double high, double o, double inv, ref double t0, ref double t1)
    {
        double a = (low - o) * inv, b = (high - o) * inv;
        if (double.IsNaN(a) || double.IsNaN(b)) return; // along the face
        if (a > b) (a, b) = (b, a);
        if (a > t0) t0 = a;
        if (b < t1) t1 = b;
    }
}
