using System.Collections.Generic;
using Godot;
using Aabb = LeftBelow.Sim.Levels.Aabb;
using Decal = LeftBelow.Sim.Levels.Decal;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Game.Debug;

/// <summary>The paint of a floor for the 3D view: the shaders do what <see cref="Decor.On"/> does for the cameras of the units, and what is
/// stencilled and pasted hangs before the wall as thin pictures.</summary>
public sealed class WallPaint
{
    /// <summary>Paint is drawn this much darker than the cameras have it, as the bare concrete of the view is.</summary>
    private const float Shade = 0.62f;
    private const int Most = 8;

    private const string Common = """
        shader_type spatial;
        uniform sampler2D surface : source_color, filter_nearest_mipmap, repeat_enable;
        uniform sampler2D finishes : filter_nearest, repeat_disable;
        uniform float cell;
        uniform float origin;
        uniform int cells;
        uniform vec3 upper[8];
        uniform vec3 dado[8];
        uniform vec3 line[8];
        uniform vec4 par[8]; // height, thickness of the line, wear, marks
        uniform vec3 floor_a[8];
        uniform vec3 floor_b[8];
        varying vec3 at;
        varying vec3 facing;

        float hash(int a, int b) {
            uint h = uint(a) * 374761393u + uint(b) * 668265263u;
            h = (h ^ (h >> 13u)) * 1274126177u;
            return float((h ^ (h >> 16u)) & 0xFFFFu) / 65535.0;
        }
        float smoothly(vec2 p) {
            vec2 i = floor(p), f = p - i;
            f = f * f * (3.0 - 2.0 * f);
            int a = int(i.x), b = int(i.y);
            return mix(mix(hash(a, b), hash(a + 1, b), f.x), mix(hash(a, b + 1), hash(a + 1, b + 1), f.x), f.y);
        }
        // which finish is at a place of the plan (255: wall)
        int finish_at(vec2 p) {
            ivec2 c = ivec2(floor((p - vec2(origin)) / cell));
            if (c.x < 0 || c.y < 0 || c.x >= cells || c.y >= cells) return 255;
            return int(texelFetch(finishes, c, 0).r * 255.0 + 0.5);
        }

        """;

    private const string WallCode = Common + """
        uniform vec3 bare;
        void vertex() {
            at = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
            facing = normalize(MODEL_NORMAL_MATRIX * NORMAL);
        }
        void fragment() {
            vec3 n = normalize(facing), size = abs(n);
            vec2 on = size.y > size.x && size.y > size.z ? at.xz : size.x > size.z ? at.zy : at.xy;
            vec3 grain = texture(surface, on / 3.2).rgb;
            vec3 c = bare;
            float rough = 0.9;
            // (plan coordinates: x east, y north; the height is z)
            vec2 p = vec2(at.x, -at.z), out_ = vec2(n.x, -n.z);
            float z = at.y;
            if (size.y < 0.3) {
                int k = finish_at(p + 0.12 * out_);
                if (k < 8 && finish_at(p - 0.08 * out_) == 255) {
                    float along = size.x > size.z ? p.y : p.x;
                    float high = par[k].x, thick = par[k].y, wear = par[k].z;
                    int marks = int(par[k].w + 0.5);
                    float chips = 0.6 * smoothly(vec2(along, z) * 5.0) + 0.4 * smoothly(vec2(along * 19.0 + 7.0, z * 19.0));
                    float least = 0.93 - wear * (0.22 + 0.30 * exp(-z / 0.25));
                    if ((marks & 4) != 0) {
                        float off = (z - HANDS - 0.05 * (smoothly(vec2(along * 0.9, 3.5)) - 0.5)) / 0.085;
                        least -= 0.85 * exp(-off * off);
                    }
                    if (chips <= least) {
                        rough = 0.75;
                        if (high > 0.0 && z < high) {
                            c = dado[k];
                            rough = 0.42; // (oil paint)
                            if ((marks & 1) != 0) {
                                rough = 0.22;
                                if (fract(along / TILE) < 0.06 || fract(z / TILE) < 0.06) { c *= 0.45; rough = 0.9; }
                            }
                        }
                        else if (high > 0.0 && z < high + thick) c = (marks & 2) != 0 ? (fract((along + z) / 0.24) < 0.5 ? vec3(0.66, 0.46, 0.05) : vec3(0.03)) * SHADE : line[k];
                        else c = upper[k];
                        if ((marks & 8) != 0 && z < 0.10 + 0.22 * smoothly(vec2(along * 2.3, 11.5))) { c = c * 0.45 + vec3(0.46, 0.44, 0.24) * 0.55 * SHADE; rough = 0.95; }
                        float run = smoothly(vec2(along * 7.0, 0.5)) - 0.62;
                        if (run > 0.0) c *= 1.0 - 0.9 * run * smoothly(vec2(along * 1.3, z * 0.8));
                    }
                }
            }
            ALBEDO = c * grain;
            ROUGHNESS = rough;
        }
        """;

    private const string FloorCode = Common + """
        render_mode cull_disabled;
        void vertex() {
            at = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
            facing = NORMAL;
        }
        void fragment() {
            vec3 c = COLOR.rgb;
            float rough = 0.95;
            vec2 p = vec2(at.x, -at.z);
            if (facing.y > 0.9 && at.y > -0.03) {
                int k = finish_at(p);
                if (k < 8 && floor_a[k].x >= 0.0) {
                    ivec2 s = ivec2(floor(p / SQUARE));
                    if (0.6 * smoothly(p * 1.7) + 0.4 * smoothly(p * 9.0) < 0.70) { c = ((s.x + s.y) & 1) != 0 ? floor_a[k] : floor_b[k]; rough = 0.5; }
                }
            }
            ALBEDO = c * texture(surface, at.xz / 3.2).rgb;
            ROUGHNESS = rough;
        }
        """;

    private static Shader? _wallShader, _floorShader;
    private static string Filled(string code)
    {
        string N(double v) => v.ToString("0.0###", System.Globalization.CultureInfo.InvariantCulture);
        code = code.Replace("SHADE", N(Shade)).Replace("HANDS", N(Decor.Hands)).Replace("TILE", N(Decor.Tile)).Replace("SQUARE", N(Decor.Square));
        // (render_mode has to come right after the type)
        const string cull = "render_mode cull_disabled;";
        return code.Contains(cull) ? code.Replace(cull, "").Replace("shader_type spatial;", "shader_type spatial;\n" + cull) : code;
    }

    private readonly Terrain _terrain;
    private readonly Decor _decor;
    private readonly List<(Decal Decal, MeshInstance3D Node)> _decals = new();

    public ShaderMaterial Wall { get; }
    public ShaderMaterial Floor { get; }
    /// <summary>The pictures on the walls and the floor, to be put into the scene.</summary>
    public IEnumerable<MeshInstance3D> Pictures { get { foreach (var (_, node) in _decals) yield return node; } }

    public WallPaint(Terrain terrain, Decor decor)
    {
        (_terrain, _decor) = (terrain, decor);
        Wall = Material(_wallShader ??= new Shader { Code = Filled(WallCode) }, Surfaces.Wall);
        Floor = Material(_floorShader ??= new Shader { Code = Filled(FloorCode) }, Surfaces.Floor);
        Color concrete = SimConvert.ToColor(Materials.All[Materials.Concrete].Color).SrgbToLinear();
        Wall.SetShaderParameter("bare", new Vector3(concrete.R, concrete.G, concrete.B));
        foreach (Decal d in decor.Decals) _decals.Add((d, Picture(d)));
    }

    private ShaderMaterial Material(Shader shader, Texture2D surface)
    {
        int n = _decor.N;
        var map = new byte[n * n];
        for (int k = 0; k < map.Length; k++) map[k] = _decor.FinishOf(k);
        var m = new ShaderMaterial { Shader = shader };
        m.SetShaderParameter("surface", surface);
        m.SetShaderParameter("finishes", ImageTexture.CreateFromImage(Image.CreateFromData(n, n, false, Image.Format.R8, map)));
        m.SetShaderParameter("cell", (float)_decor.Cell);
        m.SetShaderParameter("origin", (float)_decor.Origin);
        m.SetShaderParameter("cells", n);
        Vector3[] upper = new Vector3[Most], dado = new Vector3[Most], line = new Vector3[Most], a = new Vector3[Most], b = new Vector3[Most];
        var par = new Vector4[Most];
        static Vector3 C(Vec3 v) => new Vector3((float)v.X, (float)v.Y, (float)v.Z) * Shade;
        for (int i = 0; i < Most; i++)
        {
            a[i] = b[i] = -Vector3.One;
            if (i >= _decor.Finishes.Count) continue;
            Finish f = _decor.Finishes[i];
            (upper[i], dado[i], line[i]) = (C(f.Upper), C(f.Dado), C(f.Line));
            par[i] = new Vector4((float)f.High, (float)f.Thick, (float)f.Wear, (f.Tiles ? 1 : 0) + (f.Warning ? 2 : 0) + (f.Rubbed ? 4 : 0) + (f.Residue ? 8 : 0));
            if (f.Floor is var (one, other)) (a[i], b[i]) = (C(one), C(other));
        }
        m.SetShaderParameter("upper", upper);
        m.SetShaderParameter("dado", dado);
        m.SetShaderParameter("line", line);
        m.SetShaderParameter("par", par);
        m.SetShaderParameter("floor_a", a);
        m.SetShaderParameter("floor_b", b);
        return m;
    }

    private static MeshInstance3D Picture(Decal d) => new()
    {
        Name = "decal",
        Mesh = new QuadMesh { Size = new Vector2((float)d.Width, (float)d.Height) },
        MaterialOverride = new StandardMaterial3D
        {
            AlbedoTexture = Texture(d, null), TextureFilter = BaseMaterial3D.TextureFilterEnum.NearestWithMipmaps, Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor, AlphaScissorThreshold = 0.5f, Roughness = 0.9f,
        },
        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        Transform = new Transform3D(new Basis(SimConvert.ToGodot(d.Right), SimConvert.ToGodot(d.Up), SimConvert.ToGodot(d.Normal)), SimConvert.ToGodot(d.At + d.Normal * 0.004)),
    };

    /// <param name="behind">What it is on: where that is gone, it is gone too (null: all of it is there).</param>
    private static ImageTexture Texture(Decal d, Terrain? behind)
    {
        Print p = d.Print;
        Image image = Image.CreateEmpty(p.W, p.H, false, Image.Format.Rgba8);
        for (int y = 0; y < p.H; y++)
            for (int x = 0; x < p.W; x++)
            {
                if (p.At(x, y) is not (> 0 and var dot)) continue;
                Vec3 at = d.At + d.Right * (((x + 0.5) / p.W - 0.5) * d.Width) + d.Up * ((0.5 - (y + 0.5) / p.H) * d.Height) - d.Normal * 0.02;
                if (behind is not null && !behind.SolidAt(at)) continue;
                Vec3 c = p.Colours[dot - 1] * Shade;
                image.SetPixel(x, y, new Color((float)c.X, (float)c.Y, (float)c.Z).LinearToSrgb());
            }
        return ImageTexture.CreateFromImage(image);
    }

    /// <summary>Something was cut out of this piece of the walls: what was written there goes with it.</summary>
    public void Cut(Prim was)
    {
        foreach (var (d, node) in _decals)
        {
            double r = 0.5 * (d.Width + d.Height) + 0.05;
            Aabb b = was.Bounds;
            if (d.Normal.Z > 0.5 || d.At.X < b.X0 - r || d.At.X > b.X1 + r || d.At.Y < b.Y0 - r || d.At.Y > b.Y1 + r || d.At.Z < b.Z0 - r || d.At.Z > b.Z1 + r) continue;
            ((StandardMaterial3D)node.MaterialOverride).AlbedoTexture = Texture(d, _terrain);
        }
    }
}
