using System;
using System.Collections.Generic;
using Godot;
using LeftBelow.Sim;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Game.Debug;

/// <summary>What burns, for a <see cref="Film"/>: muzzle flashes with sparks, blasts, strobes and the jet of a flamethrower, as soft balls of light and smoke with lamps to them.</summary>
public partial class FilmFire : Node3D
{
    private sealed class Puff
    {
        public Vector3 At, Way;
        public float Age, Life, Small, Large, Spin, Seed, Drag, Rise;
        public Color From, To;
        public bool Smoke;
        public float Stretch;
    }

    private const int Most = 900;
    private readonly LevelDebugView _level;
    private readonly List<Puff> _puffs = new();
    private readonly MultiMeshInstance3D _light, _smoke;
    private readonly List<OmniLight3D> _lamps = new();
    private readonly RandomNumberGenerator _rng = new() { Seed = 77 };
    private readonly HashSet<(Vec3, double)> _seen = new();
    private readonly Dictionary<WalkerRobot, float> _owed = new();
    private readonly Dictionary<LeftBelow.Sim.Robots.IRobot, int> _flashes = new();
    private readonly List<(Vector3 At, Color Colour, float Energy, float Age, float Life, float Range)> _shines = new();
    private readonly List<MeshInstance3D> _shells = new();

    public FilmFire(LevelDebugView level)
    {
        _level = level;
        Name = "FilmFire";
        AddChild(_light = Sheet("blend_add"));
        AddChild(_smoke = Sheet("blend_mix"));
        for (int i = 0; i < 6; i++) { var l = new OmniLight3D { Visible = false, ShadowEnabled = i < 3, Layers = TrueLayer.Bit, OmniAttenuation = 1.3f }; AddChild(l); _lamps.Add(l); }
        for (int i = 0; i < 4; i++)
        {
            var s = new MeshInstance3D { Mesh = new CapsuleMesh { Radius = 0.02f, Height = 0.07f }, Layers = TrueLayer.Bit, Visible = false, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.45f, 0.47f, 0.3f), Roughness = 0.5f, Metallic = 0.4f } };
            AddChild(s);
            _shells.Add(s);
        }
    }

    public FilmFire() : this(null!) { }

    private static ImageTexture? _cloud;

    private static MultiMeshInstance3D Sheet(string blend)
    {
        _cloud ??= ImageTexture.CreateFromImage(new FastNoiseLite { Seed = 3, NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth, Frequency = 0.012f, FractalOctaves = 4 }.GetSeamlessImage(256, 256));
        var material = new ShaderMaterial
        {
            Shader = new Shader
            {
                Code = "shader_type spatial;\nrender_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, skip_vertex_transform, " + blend + """
                ;
                uniform sampler2D cloud : repeat_enable, filter_linear;
                uniform sampler2D deep : hint_depth_texture, filter_nearest;
                varying vec4 c;
                varying vec3 way;
                varying float z;
                void vertex() {
                    vec3 at = (VIEW_MATRIX * vec4(MODEL_MATRIX[3].xyz, 1.0)).xyz;
                    float size = length(MODEL_MATRIX[0].xyz);
                    vec2 q;
                    if (INSTANCE_CUSTOM.z > 1.0) {
                        // a spark: long the way it flies
                        vec3 d = (VIEW_MATRIX * vec4(MODEL_MATRIX[1].xyz, 0.0)).xyz;
                        vec2 a = length(d.xy) > 1e-5 ? normalize(d.xy) : vec2(1.0, 0.0);
                        q = a * VERTEX.x * INSTANCE_CUSTOM.z + vec2(-a.y, a.x) * VERTEX.y;
                    } else {
                        float s = sin(INSTANCE_CUSTOM.x), k = cos(INSTANCE_CUSTOM.x);
                        q = mat2(vec2(k, s), vec2(-s, k)) * VERTEX.xy;
                    }
                    at.xy += q * size;
                    VERTEX = at;
                    z = at.z;
                    NORMAL = vec3(0.0, 0.0, 1.0);
                    c = COLOR;
                    way = INSTANCE_CUSTOM.xyz;
                }
                void fragment() {
                    float r = length(UV - 0.5) * 2.0;
                    float n = texture(cloud, UV * 0.45 + way.y).r;
                    float a = way.z > 1.0 ? 1.0 - smoothstep(0.0, 1.0, r) : smoothstep(0.0, 0.55, (1.0 - r) * (0.45 + 1.1 * n) - 0.12 * (1.0 - n));
                    float d = texture(deep, SCREEN_UV).x;
                    vec4 v = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, d, 1.0);
                    a *= clamp((z - v.z / v.w) / 0.12, 0.0, 1.0);
                    ALBEDO = c.rgb;
                    ALPHA = clamp(a * c.a, 0.0, 1.0);
                }
                """,
            },
        };
        material.SetShaderParameter("cloud", _cloud);
        return new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true, Mesh = new QuadMesh { Size = Vector2.One * 2 }, InstanceCount = Most, VisibleInstanceCount = 0 },
            MaterialOverride = material, Layers = TrueLayer.Bit, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = new Aabb(new Vector3(-60, -10, -60), new Vector3(120, 30, 120)),
        };
    }

    private Vector3 Wild(float by) => new Vector3(_rng.Randfn(), _rng.Randfn(), _rng.Randfn()) * by;

    private void Add(Vector3 at, Vector3 way, float life, float small, float large, Color from, Color to, bool smoke = false, float drag = 2, float rise = 0, float stretch = 0)
    {
        if (_puffs.Count < Most) _puffs.Add(new Puff { At = at, Way = way, Life = life, Small = small, Large = large, From = from, To = to, Smoke = smoke, Drag = drag, Rise = rise, Stretch = stretch, Spin = _rng.Randf() * Mathf.Tau, Seed = _rng.Randf() });
    }

    private void Sparks(Vector3 at, Vector3 way, int n, float speed, float wide, float life)
    {
        for (int i = 0; i < n; i++) Add(at, (way + Wild(wide)) * speed * (0.4f + 0.8f * _rng.Randf()), life * (0.4f + _rng.Randf()), 0.006f, 0.003f, new Color(9, 5, 1.6f, 1), new Color(4, 1, 0.1f, 0), drag: 1.5f, rise: -5, stretch: 7);
    }

    /// <summary>Once a picture, while the simulation rests.</summary>
    public void Step(float dt)
    {
        if (_level.Hopper is not { } h) return;
        World world = h.World;
        foreach (Glow g in world.Glows)
        {
            if (!_seen.Add((g.At, g.Start)) || world.Time > g.Ends + 0.1) continue;
            Vector3 at = SimConvert.ToGodot(g.At);
            if (g.Kind == GlowKind.Muzzle) Shot(world, g, at);
            else if (g.Kind == GlowKind.Flash)
            {
                _shines.Add((at, new Color(0.9f, 0.95f, 1), 60, 0, 0.35f, 12));
                for (int i = 0; i < 5; i++) Add(at, Wild(0.4f), 0.16f, 0.3f, 0.9f, new Color(8, 8, 9, 1), new Color(3, 3, 4, 0));
                for (int i = 0; i < 16; i++) Add(at, Wild(0.5f), 1.6f, 0.1f, 0.5f, new Color(0.35f, 0.35f, 0.36f, 0.35f), new Color(0.2f, 0.2f, 0.2f, 0), true, rise: 0.2f);
                Sparks(at, Vector3.Up, 26, 3, 0.8f, 0.4f);
            }
            else
            {
                float s = (float)Math.Sqrt(g.Size);
                _shines.Add((at + Vector3.Up * 0.2f, new Color(1, 0.62f, 0.28f), 34 * s, 0, 0.7f, 10));
                for (int i = 0; i < 34; i++) Add(at + Wild(0.08f * s), (Wild(1) + Vector3.Up * 0.8f) * 1.7f * s, 0.35f + 0.4f * _rng.Randf(), 0.10f * s, 0.45f * s, new Color(5, 2.6f, 0.7f, 0.9f), new Color(1.2f, 0.12f, 0.01f, 0), drag: 3.5f, rise: 0.6f);
                for (int i = 0; i < 46; i++) Add(at + Wild(0.12f * s), (Wild(1) + Vector3.Up * 0.5f) * 1.5f * s, 2 + 2 * _rng.Randf(), 0.16f * s, 0.85f * s, new Color(0.16f, 0.14f, 0.12f, 0.6f), new Color(0.10f, 0.10f, 0.10f, 0), true, drag: 2.6f, rise: 0.25f);
                Sparks(at, Vector3.Up * 0.5f, 70, 6, 0.8f, 0.6f);
            }
        }
        foreach (var r in world.Units)
        {
            if (r.StrobeFlashes == _flashes.GetValueOrDefault(r)) continue;
            _flashes[r] = r.StrobeFlashes;
            Vector3 at = SimConvert.ToGodot(r.Position + new Vec3(0, 0, 0.08));
            _shines.Add((at, new Color(0.85f, 0.93f, 1), 45, 0, 0.16f, 12));
            Add(at, Vector3.Zero, 0.12f, 0.25f, 0.12f, new Color(8, 9, 10, 1), new Color(2, 2, 3, 0));
        }
        int lamp = 0;
        foreach (WalkerRobot w in world.Walkers) if (world.Time < w.FlameUntil && w.Params.Loadout.Flamer is { } gun) Jet(world, w, gun, dt, ref lamp);
        for (int i = 0; i < _shines.Count; i++)
        {
            var s = _shines[i];
            float k = s.Age / s.Life;
            if (k >= 1) { _shines.RemoveAt(i--); continue; }
            if (lamp < _lamps.Count) Lamp(lamp++, s.At, s.Colour, s.Energy * (1 - k) * (1 - k), s.Range);
            _shines[i] = s with { Age = s.Age + dt };
        }
        for (; lamp < _lamps.Count; lamp++) _lamps[lamp].Visible = false;
        for (int i = 0; i < _shells.Count; i++)
        {
            _shells[i].Visible = i < world.Thrown.Count;
            if (i >= world.Thrown.Count) continue;
            Vector3 v = SimConvert.ToGodot(world.Thrown[i].Velocity);
            _shells[i].Position = SimConvert.ToGodot(world.Thrown[i].At);
            if (v.Length() > 0.3f) _shells[i].Basis = new Basis(new Quaternion(Vector3.Up, v.Normalized()));
        }
        Draw(dt);
    }

    private void Lamp(int i, Vector3 at, Color colour, float energy, float range)
    {
        OmniLight3D l = _lamps[i];
        (l.Visible, l.Position, l.LightColor, l.LightEnergy, l.OmniRange) = (true, at, colour, energy, range);
    }

    private void Shot(World world, Glow g, Vector3 at)
    {
        // which way it went: from the unit that stands nearest
        Vector3 way = Vector3.Right;
        double near = 9;
        bool turret = false, launcher = g.Size < 0.042;
        foreach (WalkerRobot w in world.Walkers)
        {
            if ((w.Position - g.At).Length is var d && d > near) continue;
            near = d;
            turret = Math.Abs(g.Size - 0.045) < 1e-6 && w.Turret is not null;
            Vec3 aim = Mat3.FromQuat(w.Attitude) * (turret ? LeftBelow.Sim.Looks.TurretModel.Aim(w.Turret!.Bearing, w.Turret.Elevation) : LeftBelow.Sim.Robots.Payloads.Gimbal.Turn(w.Tilt) * Vec3.UnitX);
            way = SimConvert.ToGodot(aim).Normalized();
        }
        float s = turret ? 0.6f : launcher ? 0.5f : 1.25f;
        _shines.Add((at + way * 0.15f, new Color(1, 0.80f, 0.55f), 6.5f * s, 0, 0.11f, 7));
        for (int i = 0; i < (launcher ? 3 : 9); i++) Add(at + way * (0.05f * i * s), way * 2 + Wild(0.3f), 0.07f + 0.04f * _rng.Randf(), 0.09f * s * (1.15f - 0.1f * i), 0.12f * s, new Color(2.6f, 1.6f, 0.6f, 0.9f), new Color(1.6f, 0.5f, 0.05f, 0));
        for (int i = 0; i < (turret ? 2 : 5); i++) Add(at + way * 0.1f, way * (1.5f + 2 * _rng.Randf()) * s + Wild(0.25f), 1.1f + _rng.Randf(), 0.05f * s, 0.34f * s, new Color(0.42f, 0.40f, 0.38f, 0.22f), new Color(0.3f, 0.3f, 0.3f, 0), true, drag: 4, rise: 0.15f);
        if (!launcher) Sparks(at, way, turret ? 7 : 34, 9, 0.16f, 0.22f);
        // the round itself, or the shot
        if (!launcher) for (int i = 0; i < (turret ? 1 : 8); i++) Add(at + way * 0.3f, (way + Wild(turret ? 0.004f : 0.045f)) * 42, 0.10f, 0.012f, 0.010f, new Color(9, 6, 2, 1), new Color(9, 5, 1.5f, 0.7f), drag: 0, stretch: turret ? 40 : 22);
    }

    private void Jet(World world, WalkerRobot w, LeftBelow.Sim.Robots.Payloads.FlamerParams gun, float dt, ref int lamp)
    {
        Mat3 r = Mat3.FromQuat(w.Attitude), aim = r * LeftBelow.Sim.Robots.Payloads.Gimbal.Turn(w.Tilt);
        Vector3 way = SimConvert.ToGodot(aim * Vec3.UnitX), from = SimConvert.ToGodot(w.Position + r * w.Params.Tof.Position + aim * new Vec3(0.05, -0.06, 0.02));
        float reach = (float)(world.Terrain.RayAll(SimConvert.ToSim(from), aim * Vec3.UnitX, gun.Range + 1, null)?.T ?? gun.Range + 1);
        float owed = _owed.GetValueOrDefault(w) + dt * 210;
        for (; owed > 1; owed--)
        {
            float life = 0.38f + 0.3f * _rng.Randf(), speed = Mathf.Min(reach, (float)gun.Range + 0.4f) / 0.36f;
            Vector3 v = (way + Wild(0.055f)) * speed * (0.75f + 0.4f * _rng.Randf());
            Add(from + v * dt * _rng.Randf(), v, life, 0.035f, 0.40f, new Color(0.95f, 0.46f, 0.12f, 0.55f), new Color(0.55f, 0.06f, 0.005f, 0), drag: 1.9f, rise: 1.6f);
            if (_rng.Randf() < 0.22f) Add(from + way * reach * (0.5f + 0.4f * _rng.Randf()) + Wild(0.08f), way * 0.6f + Wild(0.3f), 1.4f + _rng.Randf(), 0.2f, 0.75f, new Color(0.07f, 0.06f, 0.055f, 0.42f), new Color(0.05f, 0.05f, 0.05f, 0), true, rise: 0.9f);
            if (_rng.Randf() < 0.18f) Sparks(from + way * reach * 0.5f, way * 0.6f + Vector3.Up * 0.3f, 1, 3, 0.5f, 0.6f);
        }
        _owed[w] = owed;
        float flicker = 0.8f + 0.4f * _rng.Randf();
        for (int i = 0; i < 2 && lamp < _lamps.Count; i++) Lamp(lamp++, from + way * Mathf.Min(reach - 0.15f, (float)gun.Range * (0.25f + 0.55f * i)) + Vector3.Up * 0.08f, new Color(1, 0.5f, 0.16f), (i == 0 ? 2.2f : 4.2f) * flicker, 7);
    }

    private void Draw(float dt)
    {
        int light = 0, smoke = 0;
        for (int i = 0; i < _puffs.Count; i++)
        {
            Puff p = _puffs[i];
            p.Age += dt;
            if (p.Age >= p.Life) { _puffs[i--] = _puffs[^1]; _puffs.RemoveAt(_puffs.Count - 1); continue; }
            p.Way += (Vector3.Up * p.Rise - p.Way * p.Drag) * dt;
            p.At += p.Way * dt;
            float k = p.Age / p.Life, size = Mathf.Lerp(p.Small, p.Large, Mathf.Sqrt(k));
            Color c = p.From.Lerp(p.To, k);
            if (p.Smoke) c.A *= Mathf.Min(1, 6 * k);
            Vector3 way = p.Way.LengthSquared() > 1e-6f ? p.Way.Normalized() : Vector3.Up;
            MultiMesh to = p.Smoke ? _smoke.Multimesh : _light.Multimesh;
            int n = p.Smoke ? smoke++ : light++;
            to.SetInstanceTransform(n, new Transform3D(new Vector3(size, 0, 0), p.Stretch > 0 ? way : Vector3.Up, Vector3.Back, p.At));
            to.SetInstanceColor(n, c);
            to.SetInstanceCustomData(n, new Color(p.Spin + 0.7f * k, p.Seed, p.Stretch, 0));
        }
        _light.Multimesh.VisibleInstanceCount = light;
        _smoke.Multimesh.VisibleInstanceCount = smoke;
    }
}
