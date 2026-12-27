using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace LeftBelow.Game.Debug;

/// <summary>A camera with a lamp in a real bunker while the terminal runs unseen behind it, for trailers and to look at what was built:
/// <c>godot -- --play --film=shots.txt --seed=7 --fate=Gas</c>, recorded with Godot's <c>--write-movie</c>. Lines of the file: <c>time x y z yaw pitch [field of view]</c>
/// in the coordinates of the simulation [s, m, deg]; with <c>u</c> before the time the place is ahead of, left of and over the driven unit and the camera looks at it
/// (yaw and pitch: how far beside it). <c>cut</c> starts another shot, <c>lamp energy</c> and <c>dark ambient</c> set the light, <c>carried</c> gives it the sway of a hand,
/// <c>headlamp energy</c> puts a lamp on the unit (<c>headlamps energy</c>: on all of them), <c>screen</c> leaves the terminal to be seen, <c>map raster dot cut</c> films the map in place of the
/// level [m, pixels, m over the floor], <c>end time</c> quits. The other lines are for the <see cref="FilmCast"/>.</summary>
public partial class Film : CanvasLayer
{
    private sealed record Key(double T, Vector3 At, float Yaw, float Pitch, float Fov, bool Unit);

    private readonly List<List<Key>> _shots = new() { new() };
    private readonly LevelDebugView _level;
    private readonly Camera3D _camera = new() { Near = 0.03f, CullMask = TrueLayer.Bit };
    private readonly SpotLight3D _lamp = new() { SpotRange = 14, SpotAngle = 38, SpotAngleAttenuation = 1.4f, LightEnergy = 5, ShadowEnabled = true, LightColor = new Color(1f, 0.95f, 0.86f) };
    private readonly SpotLight3D _head = new() { SpotRange = 9, SpotAngle = 42, SpotAngleAttenuation = 1.2f, LightEnergy = 0, ShadowEnabled = true, LightColor = new Color(0.86f, 0.94f, 1f) };
    private readonly List<MeshInstance3D> _dust = new();
    private readonly List<SpotLight3D> _heads = new();
    private readonly FilmCast _cast;
    private FilmFire? _fire;
    private float _headlamps;
    private bool _screen;
    private (double Raster, float Dot, float Cut)? _map;
    private float _ambient = 0.10f;
    private bool _carried;
    private double _time, _end = double.PositiveInfinity;

    public Film(string path, LevelDebugView level, Audio.SoundBank? sounds = null)
    {
        Layer = 100;
        _level = level;
        _cast = new FilmCast(level);
        foreach (string raw in System.IO.File.ReadAllLines(path))
        {
            string[] w = raw.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
            if (w.Length == 0 || w[0].StartsWith('#')) continue;
            float F(int i) => float.Parse(w[i], CultureInfo.InvariantCulture);
            switch (w[0])
            {
                case "cut": _shots.Add(new()); break;
                case "lamp": _lamp.LightEnergy = F(1); break;
                case "headlamp": _head.LightEnergy = F(1); break;
                case "dark": _ambient = F(1); break;
                case "carried": _carried = true; break;
                case "headlamps": _headlamps = F(1); break;
                case "screen": _screen = true; break;
                case "map": _map = (F(1), F(2), F(3)); break;
                case "end": _end = F(1); break;
                case "mute": for (int i = 1; i < w.Length; i++) sounds?.Muted.Add(w[i]); break;
                default:
                    if (_cast.Read(w)) break;
                    int u = w[0] == "u" ? 1 : 0;
                    _shots[^1].Add(new Key(F(u), new Vector3(F(u + 1), F(u + 2), F(u + 3)), F(u + 4), F(u + 5), w.Length > u + 6 ? F(u + 6) : 68, u == 1));
                    break;
            }
        }
    }

    public override void _Ready()
    {
        if (_screen) { _cast.Step(0); return; }
        var frame = new SubViewportContainer { Stretch = true, MouseFilter = Control.MouseFilterEnum.Ignore };
        frame.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(frame);
        var view = new SubViewport { World3D = _level.GetViewport().FindWorld3D(), Msaa3D = Viewport.Msaa.Msaa4X, HandleInputLocally = false };
        frame.AddChild(view);
        _level.Filming(_ambient, _map);
        if (_map is not null) { _camera.CullMask = TrueLayer.All & ~TrueLayer.Bit; _camera.Far = 200; }
        else _level.AddChild(_fire = new FilmFire(_level));
        view.AddChild(_camera);
        // (they light only what is in the same viewport)
        foreach (SpotLight3D l in new[] { _lamp, _head }) { l.Layers = TrueLayer.Bit; _level.AddChild(l); }
        // (what the saw and the hammer raise: soft balls that only a lamp makes visible)
        var soft = new GradientTexture2D { Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1, 0.5f), Width = 64, Height = 64,
            Gradient = new Gradient { Offsets = new[] { 0f, 0.45f, 1f }, Colors = new[] { Colors.White, new Color(1, 1, 1, 0.45f), new Color(1, 1, 1, 0) } } };
        for (int i = 0; i < 44; i++)
        {
            var puff = new MeshInstance3D
            {
                Mesh = new QuadMesh { Size = Vector2.One }, Layers = TrueLayer.Bit, Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D { AlbedoTexture = soft, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled, BillboardKeepScale = true, ProximityFadeEnabled = true, ProximityFadeDistance = 0.15f },
            };
            _level.AddChild(puff);
            _dust.Add(puff);
        }
        _camera.MakeCurrent();
        _Process(0);
    }

    public override void _Process(double delta)
    {
        _time += delta;
        if (_time > _end) { GetTree().Quit(); return; }
        _cast.Step(_time);
        if (_screen) return;
        Move();
        if (_map is not null) return;
        Dust();
        _fire?.Step((float)delta);
        Heads();
        _lamp.GlobalTransform = _camera.GlobalTransform.TranslatedLocal(new Vector3(0.12f, -0.10f, 0));
    }

    /// <summary>A lamp on the nose of every unit of the team.</summary>
    private void Heads()
    {
        if (_headlamps <= 0) return;
        int n = 0;
        foreach (var u in _level.Run.Team)
        {
            if (_level.Known(u) is not { } v) continue;
            if (n == _heads.Count)
            {
                var l = new SpotLight3D { SpotRange = 7, SpotAngle = 36, SpotAngleAttenuation = 1.2f, LightEnergy = _headlamps, ShadowEnabled = true, LightColor = new Color(0.86f, 0.94f, 1f), Layers = TrueLayer.Bit };
                _level.AddChild(l);
                _heads.Add(l);
            }
            Transform3D b = v.Body.GlobalTransform;
            Vector3 fore = b.Basis.X.Normalized();
            float nose = v.Walker is { } w ? (float)(w.Params.Chassis.BodySize.X / 2 + 0.03) : 0.12f;
            _heads[n++].GlobalTransform = new Transform3D(Basis.LookingAt(fore + Vector3.Down * 0.12f, Vector3.Up), b.Origin + fore * nose);
        }
    }

    private void Dust()
    {
        int n = 0;
        if (_level.Hopper is { } h)
        {
            _level.Runner.Settle();
            foreach (var (at, size, thick) in h.World.Airborne(h.World.Time))
            {
                if (n >= _dust.Count) break;
                MeshInstance3D puff = _dust[n++];
                puff.Visible = true;
                puff.Position = new Vector3((float)at.X, (float)at.Z, -(float)at.Y);
                puff.Scale = Vector3.One * (float)(2.6 * size);
                ((StandardMaterial3D)puff.MaterialOverride).AlbedoColor = new Color(0.62f, 0.60f, 0.56f, (float)(0.45 * thick));
            }
        }
        for (; n < _dust.Count; n++) _dust[n].Visible = false;
    }

    private void Move()
    {
        if (_level.Hopper is { } lit && _head.LightEnergy > 0)
        {
            Transform3D b0 = lit.Body.GlobalTransform;
            Vector3 fore = b0.Basis.X.Normalized();
            _head.GlobalTransform = new Transform3D(Basis.LookingAt(fore, Vector3.Up), b0.Origin + fore * 0.20f + Vector3.Up * 0.10f);
        }
        List<Key> shot = _shots[0];
        foreach (var s in _shots) if (s.Count > 0 && s[0].T <= _time) shot = s;
        if (shot.Count == 0) return;
        int i = 0;
        while (i + 1 < shot.Count && shot[i + 1].T <= _time) i++;
        Key a = shot[i], b = shot[System.Math.Min(i + 1, shot.Count - 1)];
        float k = ReferenceEquals(a, b) ? 0 : (float)Mathf.Clamp((_time - a.T) / (b.T - a.T), 0, 1);
        // through each key without stopping there
        Key before = shot[System.Math.Max(0, i - 1)], after = shot[System.Math.Min(i + 2, shot.Count - 1)];
        Vector3 p = a.At.CubicInterpolate(b.At, before.At, after.At, k);
        float yaw = Mathf.CubicInterpolate(a.Yaw, b.Yaw, before.Yaw, after.Yaw, k), pitch = Mathf.CubicInterpolate(a.Pitch, b.Pitch, before.Pitch, after.Pitch, k);
        _camera.Fov = Mathf.Lerp(a.Fov, b.Fov, k);
        if (_carried)
        {
            float t = (float)_time;
            p += new Vector3(0.012f * Mathf.Sin(1.7f * t), 0.012f * Mathf.Sin(2.3f * t + 1), 0.010f * Mathf.Sin(3.4f * t));
            (yaw, pitch) = (yaw + 0.5f * Mathf.Sin(1.1f * t) + 0.25f * Mathf.Sin(2.9f * t), pitch + 0.4f * Mathf.Sin(1.4f * t + 2));
        }
        if (a.Unit && _level.Hopper is { } unit)
        {
            Vector3 body = unit.Body.GlobalPosition, nose = unit.Body.GlobalBasis.X;
            nose = new Vector3(nose.X, 0, nose.Z).Normalized();
            Vector3 left = Vector3.Up.Cross(nose), eye = body + nose * p.X + left * p.Y + Vector3.Up * p.Z;
            _camera.GlobalTransform = new Transform3D(Basis.LookingAt(body - eye), eye).RotatedLocal(Vector3.Up, Mathf.DegToRad(yaw)).RotatedLocal(Vector3.Right, Mathf.DegToRad(pitch));
            return;
        }
        // (a camera of Godot looks along -z: north here)
        _camera.GlobalTransform = new Transform3D(new Basis(Vector3.Up, Mathf.DegToRad(yaw - 90)) * new Basis(Vector3.Right, Mathf.DegToRad(pitch)), new Vector3(p.X, p.Z, -p.Y));
    }
}
