using System;
using System.Collections.Generic;
using Godot;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Game.Debug;

/// <summary>The two lines by which the operator puts a piece of map right, and that piece as it would lie. Each line begins with a
/// square, as they have to run the same way.</summary>
public partial class AlignView : MeshInstance3D
{
    private static readonly Color Wrong = new("#ff5823"), Right = new("#7dff9b");
    /// <summary>So many points of the piece are drawn at most.</summary>
    private const int Most = 1500;

    private readonly ImmediateMesh _mesh = new();
    private readonly List<Vec3> _piece = new();
    private (Vec2 A, Vec2 B)? _first;
    private double _floor;

    public AlignView()
    {
        Name = "Align";
        Mesh = _mesh;
        CastShadow = ShadowCastingSetting.Off;
        MaterialOverride = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, NoDepthTest = true, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, RenderPriority = 2,
        };
    }

    public void Clear()
    {
        _first = null;
        _piece.Clear();
        _mesh.ClearSurfaces();
    }

    /// <param name="piece">What lies round it and would move (null: the line is still being drawn).</param>
    public void First(Vec2 a, Vec2 b, List<Vec3>? piece)
    {
        _first = (a, b);
        _piece.Clear();
        if (piece is not null)
        {
            _floor = 1e9;
            foreach (Vec3 p in piece) _floor = Math.Min(_floor, p.Z);
            for (int i = 0; i < piece.Count; i += 1 + piece.Count / Most) _piece.Add(piece[i]);
        }
        Draw(null, default);
    }

    public void Second(Vec2 a, Vec2 b, MapMove? move) => Draw((a, b), move);

    private void Draw((Vec2 A, Vec2 B)? second, MapMove? move)
    {
        _mesh.ClearSurfaces();
        if (_first is not { } first) return;
        _mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        Line(first, Wrong);
        if (second is { } s) Line(s, Right);
        foreach (Vec3 p in _piece) Dot(p, move is null ? Wrong : Wrong with { A = 0.35f }, 0.022);
        if (move is { } m) foreach (Vec3 p in _piece) Dot(m.Apply(p), Right, 0.026);
        _mesh.SurfaceEnd();
    }

    private void Put(double x, double y, Color c)
    {
        _mesh.SurfaceSetColor(c);
        _mesh.SurfaceAddVertex(SimConvert.ToGodot(new Vec3(x, y, _floor < 1e8 ? _floor : 0)));
    }

    private void Quad(Vec2 a, Vec2 b, Vec2 c, Vec2 d, Color k)
    {
        Put(a.X, a.Y, k); Put(b.X, b.Y, k); Put(c.X, c.Y, k);
        Put(a.X, a.Y, k); Put(c.X, c.Y, k); Put(d.X, d.Y, k);
    }

    private void Dot(Vec3 p, Color c, double r) => Quad(new(p.X - r, p.Y - r), new(p.X + r, p.Y - r), new(p.X + r, p.Y + r), new(p.X - r, p.Y + r), c);

    private void Line((Vec2 A, Vec2 B) l, Color c)
    {
        Vec2 d = l.B - l.A;
        double n = Math.Max(1e-6, d.Length);
        var side = new Vec2(-d.Y / n * 0.025, d.X / n * 0.025);
        Quad(l.A + side, l.B + side, l.B - side, l.A - side, c);
        Dot(new Vec3(l.A.X, l.A.Y, 0), c, 0.09);
    }
}
