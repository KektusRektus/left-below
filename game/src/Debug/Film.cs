using System.Collections.Generic;
using System.Globalization;
using Godot;
using LeftBelow.Sim.Play;

namespace LeftBelow.Game.Debug;

/// <summary>A camera with a lamp in a real bunker, for trailers and to look at what was built: <c>godot -- --film=shots.txt --seed=7 --fate=Gas</c>, recorded
/// with Godot's <c>--write-movie</c>. Lines of the file: <c>time x y z yaw pitch [field of view]</c> in the coordinates of the simulation [s, m, deg]; with
/// <c>u</c> before the time the place is ahead of, left of and over the driven unit and the camera looks at it (yaw and pitch: how far beside it).
/// <c>cut</c> starts another shot, <c>lamp energy</c> and <c>dark ambient</c> set the light, <c>carried</c> gives it the sway of a hand, <c>end time</c> quits.</summary>
public partial class Film : Node3D
{
    private sealed record Key(double T, Vector3 At, float Yaw, float Pitch, float Fov, bool Unit);

    private readonly List<List<Key>> _shots = new() { new() };
    private readonly LevelDebugView _level;
    private readonly Camera3D _camera = new() { Near = 0.03f, CullMask = TrueLayer.All };
    private readonly SpotLight3D _lamp = new() { SpotRange = 14, SpotAngle = 38, SpotAngleAttenuation = 1.4f, LightEnergy = 5, ShadowEnabled = true, LightColor = new Color(1f, 0.95f, 0.86f), Position = new Vector3(0.12f, -0.10f, 0) };
    private float _ambient = 0.10f;
    private bool _carried;
    private double _time, _end = double.PositiveInfinity;

    public Film(string path, PlaySetup setup)
    {
        foreach (string raw in System.IO.File.ReadAllLines(path))
        {
            string[] w = raw.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
            if (w.Length == 0 || w[0].StartsWith('#')) continue;
            float F(int i) => float.Parse(w[i], CultureInfo.InvariantCulture);
            switch (w[0])
            {
                case "cut": _shots.Add(new()); break;
                case "lamp": _lamp.LightEnergy = F(1); break;
                case "dark": _ambient = F(1); break;
                case "carried": _carried = true; break;
                case "end": _end = F(1); break;
                default:
                    int u = w[0] == "u" ? 1 : 0;
                    _shots[^1].Add(new Key(F(u), new Vector3(F(u + 1), F(u + 2), F(u + 3)), F(u + 4), F(u + 5), w.Length > u + 6 ? F(u + 6) : 68, u == 1));
                    break;
            }
        }
        _level = new LevelDebugView { Seed = setup.Seed, Setup = setup };
    }

    public override void _Ready()
    {
        AddChild(_level);
        _level.Filming(_ambient);
        AddChild(_camera);
        _camera.AddChild(_lamp);
        _camera.MakeCurrent();
        _Process(0);
    }

    public override void _Process(double delta)
    {
        _time += delta;
        if (_time > _end) { GetTree().Quit(); return; }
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
