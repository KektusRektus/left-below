using System;
using Godot;
using LeftBelow.Sim;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Payloads;

namespace LeftBelow.Game.Debug;

/// <summary>The fibres and power cables of a floor on the operator's map, where the units that laid them believe they lie, with a
/// mark at each end that does something: a ring as wide as the field where units charge, a mast for a fibre.</summary>
public partial class LinesView : MeshInstance3D
{
    public static readonly Color FibreColour = new("#9ad8ff"), CableColour = new("#ff9b2f"), DeadColour = new("#5a4632"), LampColour = new("#ffc070");
    private readonly ImmediateMesh _mesh = new();
    private readonly World _world;
    private int _seen = -1;

    public LinesView(World world)
    {
        _world = world;
        Name = "Lines";
        Mesh = _mesh;
        CastShadow = ShadowCastingSetting.Off;
        MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, NoDepthTest = true };
    }

    /// <summary>While it works nothing is read.</summary>
    public SimThread? Runner { get; set; }

    public override void _Process(double delta)
    {
        if (Runner is { Busy: true }) return;
        int now = 17;
        foreach (Line l in _world.Lines) now = HashCode.Combine(now, l.Id, l.Told.Count, l.Live, l.Fed, l.By is null, l.Next is null);
        if (now == _seen) return;
        _seen = now;
        _mesh.ClearSurfaces();
        if (_world.Lines.Count == 0) return;
        _mesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        void Stroke(Vec2 a, Vec2 b, Color c, double z = 0.02)
        {
            _mesh.SurfaceSetColor(c);
            _mesh.SurfaceAddVertex(SimConvert.ToGodot(a, z));
            _mesh.SurfaceSetColor(c);
            _mesh.SurfaceAddVertex(SimConvert.ToGodot(b, z));
        }
        void Ring(Vec2 at, double r, Color c, int n)
        {
            for (int i = 0; i < n; i += 2) Stroke(On(i), On(i + 1), c);
            Vec2 On(int i) => new(at.X + r * Math.Cos(i * Math.Tau / n), at.Y + r * Math.Sin(i * Math.Tau / n));
        }
        void Bead(Vec2 at, Color c)
        {
            for (double r = 0.015; r <= 0.031; r += 0.005)
                for (int i = 0; i < 4; i++)
                    Stroke(new(at.X + r * Math.Cos(i * Math.PI / 2), at.Y + r * Math.Sin(i * Math.PI / 2)), new(at.X + r * Math.Cos((i + 1) * Math.PI / 2), at.Y + r * Math.Sin((i + 1) * Math.PI / 2)), c, 0.025);
        }
        bool any = false;
        foreach (Line l in _world.Lines)
        {
            Color c = !l.Fed ? DeadColour : l.Kind == LineKind.Fibre ? FibreColour : CableColour;
            double off = l.Kind == LineKind.Power ? 0.035 : 0; // (one unit may pull both)
            for (int i = 1; i < l.Told.Count; i++) { Stroke(new(l.Told[i - 1].X + off, l.Told[i - 1].Y + off), new(l.Told[i].X + off, l.Told[i].Y + off), c); any = true; }
            if (l.Told.Count == 0) continue;
            // the lights in a cable, one every metre
            if (l.Kind == LineKind.Power)
            {
                double along = 0, next = 1;
                for (int i = 1; i < l.Told.Count; i++)
                {
                    Vec3 a = l.Told[i - 1], b = l.Told[i];
                    double d = (b - a).Length;
                    for (; next <= along + d && d > 0; next += 1) Bead(new Vec2(a.X + (b.X - a.X) * (next - along) / d + off, a.Y + (b.Y - a.Y) * (next - along) / d + off), l.Live ? LampColour : DeadColour);
                    along += d;
                }
            }
            var end = new Vec2(l.Told[^1].X, l.Told[^1].Y);
            // broken off: a cross
            if (!l.Whole)
            {
                foreach (int s in new[] { -1, 1 }) Stroke(new(end.X - 0.12, end.Y - 0.12 * s), new(end.X + 0.12, end.Y + 0.12 * s), HopperDebugView.MovingColour);
                any = true;
                continue;
            }
            if (l.Kind == LineKind.Power && (l.Serves || l.Live && l.By is not null)) { Ring(end, World.FieldRadius, c, 48); any = true; }
            if (!l.Serves) continue;
            Ring(end, 0.09, c, 16);
            if (l.Kind == LineKind.Fibre) { _mesh.SurfaceSetColor(c); _mesh.SurfaceAddVertex(SimConvert.ToGodot(end, 0.02)); _mesh.SurfaceSetColor(c); _mesh.SurfaceAddVertex(SimConvert.ToGodot(end, 0.35)); }
            any = true;
        }
        if (any) _mesh.SurfaceEnd();
        else { Stroke(default, default, DeadColour); _mesh.SurfaceEnd(); }
    }
}
