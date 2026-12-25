using System;
using Godot;
using LeftBelow.Game.Debug;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Game.Terminal;

/// <summary>The picture of the small drone that follows the unit on the training ground: the unit as it really is, always in
/// the middle, seen from the side the map is seen from, so that the keys point the same way in both. It keeps out of walls:
/// where there is no room behind the unit it looks down more steeply, then comes round to another side.</summary>
public partial class EscortPlate : HudPlate
{
    /// <summary>A small sensor in the dark: grain, more of it where there is little light, and darker corners.</summary>
    private const string Grain = """
shader_type canvas_item;
float hash(vec2 p) { vec3 q = fract(vec3(p.xyx) * 0.1031); q += dot(q, q.yzx + 33.33); return fract((q.x + q.y) * q.z); }
void fragment() {
    vec3 c = texture(TEXTURE, UV).rgb;
    vec2 cell = floor(UV / TEXTURE_PIXEL_SIZE / 2.0);
    float beat = floor(TIME * 24.0);
    float n = hash(cell + vec2(mod(beat * 37.0, 911.0), mod(beat * 71.0, 733.0))) - 0.5;
    float light = dot(c, vec3(0.3, 0.6, 0.1));
    c = mix(vec3(light), c, 0.8);
    c += n * mix(0.17, 0.09, light);
    vec2 off = UV - 0.5;
    c *= 1.0 - 0.7 * dot(off, off);
    COLOR = vec4(c, 1.0);
}
""";

    private const double Away = 0.95, Clearance = 0.12, Lowest = 0.45, Steepest = 1.35;

    private readonly SubViewport _view = new() { HandleInputLocally = false, Msaa3D = Viewport.Msaa.Msaa2X, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
    private readonly Camera3D _lens = new() { Fov = 52, Near = 0.02f, Far = 40, CullMask = TrueLayer.Bit, Current = true };
    private readonly SubViewportContainer _frame = new() { Stretch = true, SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
    /// <summary>Its lamp. It hangs in the bunker, not in this picture: only there it lights anything.</summary>
    private SpotLight3D? _lamp;
    private double _pitch = Lowest, _off = Away;
    private double _side, _swung, _sideFor;
    private object? _of;
    private static readonly double[] Sides = { 0, 0.8, -0.8, 1.6, -1.6, 2.4, -2.4, Math.PI };

    public EscortPlate() : base(4)
    {
        Visible = false;
        Content.AddChild(TerminalStyle.Text("TRAINING DRONE · LIVE", TerminalStyle.Type.Micro, TerminalStyle.Acc));
        Content.AddChild(_frame);
        _frame.AddChild(_view);
        _frame.Material = new ShaderMaterial { Shader = new Shader { Code = Grain } };
        _view.AddChild(_lens);
        _lens.Environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.02f, 0.02f, 0.025f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.62f, 0.66f, 0.72f), AmbientLightEnergy = 0.3f,
        };
    }

    public void Follow(HopperDebugView? h, LevelDebugView level, double delta)
    {
        bool on = h is { Mission.Escorted: true, Present: true };
        if (on != Visible)
        {
            Visible = on;
            _view.RenderTargetUpdateMode = on ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        }
        if (_lamp is not null) _lamp.Visible = on;
        if (!on) return;
        if (_lamp is null)
            level.AddChild(_lamp = new SpotLight3D { SpotRange = 9, SpotAngle = 48, SpotAttenuation = 0.8f, LightEnergy = 1.6f, LightColor = new Color(1f, 0.95f, 0.86f), Layers = TrueLayer.Bit, LightCullMask = TrueLayer.Bit, ShadowEnabled = true });
        _view.World3D = level.GetViewport().FindWorld3D();
        Vec3 unit = h!.Unit.Position;
        double yaw = Mathf.DegToRad(level.MapYaw);
        Terrain t = h.Level.Terrain;
        // as low as there is room for, else steeper; where there is none on that side at all, from another side
        double pitch = Steepest, side = 0, room = 0;
        foreach (double a in Sides)
        {
            for (double p = Lowest; p <= Steepest + 1e-9; p += 0.15)
            {
                double free = Free(t, unit, Way(yaw + a, p));
                if (free > room + 0.05) (pitch, side, room) = (p, a, free);
                if (free >= Away * 0.75) break;
            }
            if (room >= Away * 0.75) break;
        }
        bool cut = !ReferenceEquals(_of, h);
        _of = h;
        // (a moment on the same side, or it would swing to and fro at every corner)
        _sideFor = side == _side ? 0 : _sideFor + delta;
        if (cut || _sideFor > 0.6) (_side, _sideFor) = (side, 0);
        double k = cut ? 1 : 1 - Math.Exp(-4 * delta);
        _pitch += (pitch - _pitch) * k;
        _swung += Math.IEEERemainder(_side - _swung, 2 * Math.PI) * k;
        Vec3 way = Way(yaw + _swung, _pitch);
        double off = Free(t, unit, way);
        // at once towards the unit, slowly away from it: it is never inside a wall
        _off = Math.Min(off, _off + (off - _off) * k);
        _lens.GlobalPosition = SimConvert.ToGodot(unit + way * _off);
        _lens.LookAt(SimConvert.ToGodot(unit), Vector3.Up);
        _lamp.GlobalTransform = _lens.GlobalTransform.TranslatedLocal(new Vector3(0.06f, 0.08f, 0));
    }

    /// <summary>From the unit towards the drone. (The map's camera stands at (sin yaw, cos yaw) in the engine's axes.)</summary>
    private static Vec3 Way(double yaw, double pitch) => new(Math.Sin(yaw) * Math.Cos(pitch), -Math.Cos(yaw) * Math.Cos(pitch), Math.Sin(pitch));

    /// <summary>How far it can go that way with some room round it.</summary>
    private static double Free(Terrain t, Vec3 from, Vec3 way)
    {
        var side = new Vec3(-way.Y, way.X, 0);
        side *= 1 / Math.Max(1e-6, side.Length);
        Vec3 up = Vec3.Cross(way, side);
        double free = Away;
        foreach (Vec3 o in new[] { default, side * 0.07, side * -0.07, up * 0.07, up * -0.07 })
        {
            Vec3 to = way * (Away + Clearance) + o;
            double d = to.Length;
            if (t.RayAll(from, to * (1 / d), d, null) is { } hit) free = Math.Min(free, hit.T - Clearance);
        }
        return Math.Max(0.12, free);
    }
}
