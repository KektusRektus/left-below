using System;
using Godot;
using Saltopto.Game.Audio;
using Saltopto.Sim.Creatures;
using Saltopto.Sim.Numerics;

namespace Saltopto.Game.Debug;

/// <summary>Stand-ins for the other breeds in the true view, put together from simple shapes: a husk of limbs and
/// machine parts, a beetle of the swarm, a spider with eight moving legs.</summary>
public sealed partial class CreatureView : Node3D
{
    private static readonly StandardMaterial3D Flesh = new() { AlbedoColor = new Color(0.16f, 0.07f, 0.06f), Roughness = 0.45f };
    private static readonly StandardMaterial3D Pale = new() { AlbedoColor = new Color(0.34f, 0.27f, 0.23f), Roughness = 0.6f };
    private static readonly StandardMaterial3D Metal = new() { AlbedoColor = new Color(0.22f, 0.21f, 0.20f), Roughness = 0.5f, Metallic = 0.6f };
    private static readonly StandardMaterial3D Chitin = new() { AlbedoColor = new Color(0.03f, 0.03f, 0.035f), Roughness = 0.25f };
    private static readonly StandardMaterial3D Ember = new() { AlbedoColor = new Color(0.5f, 0.05f, 0.02f), EmissionEnabled = true, Emission = new Color(0.6f, 0.05f, 0.02f) };

    private readonly Node3D[] _limbs = new Node3D[8];
    private Vec3 _last;
    private float _walk, _turn;

    public static CreatureView Build(Breed b, int seed)
    {
        var v = new CreatureView { Name = b.Name + seed };
        var rng = new Rng(seed * 131 + 7);
        switch (b.Mind)
        {
            case Mind.Press: v.Husk(b, rng); break;
            case Mind.Swarm: v.Beetle(b); break;
            default: v.Spider(b); break;
        }
        return v;
    }

    private MeshInstance3D Add(Node3D to, Mesh mesh, Material m, Vector3 at, Vector3 turn = default)
    {
        var n = new MeshInstance3D { Mesh = mesh, MaterialOverride = m, Position = at, Rotation = turn };
        to.AddChild(n);
        return n;
    }

    private static Mesh Ball(float r, float h) => new SphereMesh { Radius = r, Height = h, RadialSegments = 12, Rings = 6 };
    private static Mesh Rod(float r, float l) => new CylinderMesh { TopRadius = 0.6f * r, BottomRadius = r, Height = l, RadialSegments = 7, Rings = 1 };

    /// <summary>The middle of the body is the origin, as in the simulation.</summary>
    private void Husk(Breed b, Rng rng)
    {
        float R(double lo, double hi) => (float)(lo + (hi - lo) * rng.NextDouble());
        float h = (float)b.Height;
        for (int i = 0; i < 9; i++)
        {
            float r = R(0.10, 0.19);
            Add(this, Ball(r, 2 * r * R(0.8, 1.4)), i % 3 == 0 ? Pale : Flesh, new Vector3(R(-0.14, 0.14), R(-0.25, 0.42) * h, R(-0.14, 0.14)), new Vector3(R(-1, 1), R(-3, 3), R(-1, 1)));
        }
        // arms that lead nowhere, and what is left of units: a wheel, a leg, a lamp that still glows
        for (int i = 0; i < 7; i++)
        {
            float l = R(0.25, 0.5), a = R(-3.14, 3.14);
            Add(this, Rod(0.035f, l), i % 2 == 0 ? Pale : Flesh, new Vector3(0.2f * Mathf.Cos(a), R(-0.1, 0.4) * h, 0.2f * Mathf.Sin(a)), new Vector3(R(-1.2, 1.2), a, R(0.5, 2.2)));
        }
        Add(this, new CylinderMesh { TopRadius = 0.06f, BottomRadius = 0.06f, Height = 0.035f, RadialSegments = 14 }, Metal, new Vector3(0.19f, 0.10f, 0.08f), new Vector3(1.4f, 0.3f, 0));
        Add(this, new BoxMesh { Size = new Vector3(0.18f, 0.07f, 0.12f) }, Metal, new Vector3(-0.12f, 0.22f, -0.16f), new Vector3(0.4f, 0.9f, 0.5f));
        Add(this, Ball(0.014f, 0.028f), Ember, new Vector3(-0.05f, 0.27f, -0.25f));
        for (int i = 0; i < 4; i++)
        {
            float a = i * Mathf.Tau / 4 + 0.5f;
            _limbs[i] = new Node3D { Position = new Vector3(0.13f * Mathf.Cos(a), -0.12f, 0.13f * Mathf.Sin(a)) };
            AddChild(_limbs[i]);
            Add(_limbs[i], Rod(0.055f, 0.5f * h), i == 2 ? Metal : Flesh, new Vector3(0, -0.2f, 0), new Vector3(R(-0.2, 0.2), 0, R(-0.25, 0.25)));
        }
    }

    private void Beetle(Breed b)
    {
        float r = (float)b.Radius;
        Add(this, Ball(0.75f * r, 1.0f * r), Chitin, Vector3.Zero).Scale = new Vector3(0.8f, 1, 1.35f);
        for (int i = 0; i < 6; i++)
        {
            float side = i < 3 ? 1 : -1;
            _limbs[i] = new Node3D { Position = new Vector3(side * 0.4f * r, 0, (i % 3 - 1) * 0.5f * r) };
            AddChild(_limbs[i]);
            Add(_limbs[i], Rod(0.004f, 1.1f * r), Chitin, new Vector3(side * 0.45f * r, -0.25f * r, 0), new Vector3(0, 0, side * 1.0f));
        }
    }

    private void Spider(Breed b)
    {
        float r = (float)b.Radius;
        Add(this, Ball(0.40f * r, 0.75f * r), Chitin, new Vector3(0, 0, 0.35f * r)).Scale = new Vector3(1, 1, 1.4f);
        Add(this, Ball(0.27f * r, 0.45f * r), Flesh, new Vector3(0, 0, -0.30f * r));
        for (int i = 0; i < 4; i++) Add(this, Ball(0.008f, 0.016f), Ember, new Vector3((i - 1.5f) * 0.02f, 0.03f, -0.55f * r));
        for (int i = 0; i < 8; i++)
        {
            float side = i < 4 ? 1 : -1, a = (i % 4 - 1.5f) * 0.55f;
            _limbs[i] = new Node3D { Position = new Vector3(side * 0.2f * r, 0, -0.1f * r), Rotation = new Vector3(0, side * a, 0) };
            AddChild(_limbs[i]);
            Add(_limbs[i], Rod(0.012f, 0.95f * r), Chitin, new Vector3(side * 0.42f * r, 0.18f * r, 0), new Vector3(0, 0, -side * 1.15f));
            Add(_limbs[i], Rod(0.008f, 1.0f * r), Chitin, new Vector3(side * 1.0f * r, -0.05f * r, 0), new Vector3(0, 0, side * 0.5f));
        }
    }

    public void Show(Thing t, double time, Vec3 unit)
    {
        Vec3 p = t.Position, d = p - _last;
        double moved = Math.Sqrt(d.X * d.X + d.Y * d.Y);
        if (moved > 1e-4) { _turn = Mathf.LerpAngle(_turn, Mathf.Atan2((float)-d.X, (float)d.Y), 0.25f); _walk += (float)moved; }
        else if (t.Breed.Mind == Mind.Press && !t.Dead) _turn = Mathf.LerpAngle(_turn, Mathf.Atan2((float)-(unit.X - p.X), (float)(unit.Y - p.Y)), 0.03f);
        _last = p;
        Position = SimConvert.ToGodot(p);
        // under the ceiling it hangs upside down
        bool hangs = t.Breed.Mind == Mind.Ambush && !t.Dead && p.Z > 1.2;
        Rotation = new Vector3(0, _turn, hangs || t.Dead && t.Breed.Mind != Mind.Press ? Mathf.Pi : 0);
        if (t.Dead) return;
        float stride = (float)t.Breed.Radius * 1.2f;
        for (int i = 0; i < 8; i++)
        {
            if (_limbs[i] is not { } l) continue;
            float s = Mathf.Sin(_walk / stride * Mathf.Tau + (i % 2) * Mathf.Pi + i);
            if (t.Breed.Mind == Mind.Press) l.Rotation = new Vector3(0.45f * s, 0, 0);
            else l.Rotation = l.Rotation with { X = 0.35f * s * (i % 2 == 0 ? 1 : -1) };
        }
        if (t.Breed.Mind == Mind.Press) Scale = Vector3.One * (1 + 0.02f * (float)Math.Sin(2.1 * time)); // it breathes
    }
}
