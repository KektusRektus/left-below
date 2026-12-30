using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using LeftBelow.Sim.Learning;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Game.Debug;

/// <summary>
/// Developer lab for learning (scenes/LearnLab.tscn, run it with F6): the walkers' school (<see cref="GaitSchool"/>). The
/// newest class runs its exam side by side, everyone the way it was made; the best one is amber, whoever fell is red. The
/// curves above: the mark of the best and of the middle of every class so far, the bars: how many fell.
/// It learns here, or shows a log somebody else writes: `-- --watch=file` (tools/LearnGait). `--heavy` for the heavy one.
/// Keys: F the camera goes with the best, T from above, S slow motion, Space pause, N the next go of the exam now.
/// </summary>
public partial class LearnLab : Node3D
{
    private const double Lane = 0.62;

    private sealed class Runner
    {
        public GaitSchool.Go Go = null!;
        public ChassisModel Model = null!;
        public ModelNodes Nodes = null!;
        public Node3D Node = null!;
        public StandardMaterial3D Shell = null!;
        public readonly StandardMaterial3D[] Legs = new StandardMaterial3D[4];
        public double Side;
        public Vec3[] Feet = new Vec3[4];
    }

    private readonly List<SchoolClass> _classes = new();
    private readonly List<Runner> _runners = new();
    private GaitSchool _school = null!;
    private Task<SchoolClass>? _teaching;
    private Terrain[] _floors = null!;
    private Node3D _chips = null!;
    private Node3D _middle = null!;
    private OrbitCamera _camera = null!;
    private Label _hud = null!;
    private Control _curves = null!;
    private string? _watch, _shotPath;
    private int _read, _go, _shown;
    private double _rate = 1, _left, _pause, _look, _shotAt = 8, _clock;
    private bool _paused;

    public override void _Ready()
    {
        bool heavy = false;
        double top = 3.4;
        foreach (string a in OS.GetCmdlineUserArgs())
        {
            if (a.StartsWith("--shot=")) _shotPath = a["--shot=".Length..];
            else if (a.StartsWith("--shot-at=")) _shotAt = double.Parse(a["--shot-at=".Length..], CultureInfo.InvariantCulture);
            else if (a.StartsWith("--watch=")) _watch = a["--watch=".Length..];
            else if (a == "--heavy") heavy = true;
        }
        if (_watch is not null && Lines(_watch) is { Length: > 0 } lines)
        {
            string[] head = lines[0].Split(';');
            (heavy, top) = (head[0] == "heavy", double.Parse(head[1], CultureInfo.InvariantCulture));
            _read = 1;
        }
        _school = new GaitSchool(heavy, top);
        _floors = new[] { GaitSchool.Floor(0), GaitSchool.Floor(1), GaitSchool.Floor(2), GaitSchool.Floor(3) };
        AddChild(new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(60, 40) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.27f, 0.27f, 0.26f), Roughness = 0.95f },
        });
        var paint = new StandardMaterial3D { AlbedoColor = new Color(0.42f, 0.42f, 0.38f), Roughness = 0.9f };
        for (int m = -20; m <= 24; m++)
            AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(m % 5 == 0 ? 0.05f : 0.015f, 0.002f, 40) }, MaterialOverride = paint, Position = new Vector3(m, 0, 0) });
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-55, 35, 0), LightEnergy = 1.1f, ShadowEnabled = true });
        AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.08f, 0.09f, 0.1f),
                AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.45f, 0.47f, 0.5f),
            },
        });
        AddChild(_middle = new Node3D());
        _camera = new OrbitCamera { Distance = 7.5f, PitchDeg = -30f, YawDeg = 40f, Follow = _middle };
        AddChild(_camera);
        _camera.MakeCurrent();
        var layer = new CanvasLayer();
        AddChild(layer);
        _hud = new Label { Position = new Vector2(12, 10) };
        _hud.AddThemeColorOverride("font_color", new Color(1f, 0.75f, 0.3f));
        layer.AddChild(_hud);
        _curves = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        _curves.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _curves.Draw += Curves;
        layer.AddChild(_curves);
        // before the first class: how it runs now
        double[] now = GaitSchool.Of(_school.First);
        Enter(new SchoolClass(0, 0, new[] { (now, default(Marks)) }));
    }

    /// <summary>The log as far as it is written (another program writes it).</summary>
    private static string[] Lines(string path)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            string all = new StreamReader(f).ReadToEnd();
            return all[..(all.LastIndexOf('\n') + 1)].Split('\n', StringSplitOptions.RemoveEmptyEntries);
        }
        catch (IOException) { return Array.Empty<string>(); }
    }

    private void Learn()
    {
        if (_watch is not null)
        {
            if (_clock < _look) return;
            _look = _clock + 1;
            string[] lines = Lines(_watch);
            for (_read = Math.Max(1, _read); _read < lines.Length; _read++) _classes.Add(SchoolClass.Read(lines[_read]));
            return;
        }
        if (_teaching is { IsCompleted: false }) return;
        if (_teaching is { IsCompletedSuccessfully: true }) _classes.Add(_teaching.Result);
        _teaching = _school.Spread > 0.004 ? Task.Run(() => _school.Teach(Math.Max(1, System.Environment.ProcessorCount / 2))) : null;
    }

    /// <summary>A class lines up for the next go of the exam.</summary>
    private void Enter(SchoolClass c)
    {
        foreach (Runner r in _runners) r.Node.QueueFree();
        _runners.Clear();
        _shown = c.Number;
        int n = c.Pupils.Count;
        for (int k = 0; k < n; k++)
        {
            // the best one in the middle, the others beside it in the order of their marks
            var r = new Runner { Side = Lane * (_school.Heavy ? 1.6 : 1) * ((k + 1) / 2) * (k % 2 == 0 ? 1 : -1), Go = new GaitSchool.Go(_school.Made(c.Pupils[k].Pupil), _school.Heavy, _floors[_go % 4], _go) };
            r.Model = new ChassisModel(r.Go.Body.Chassis);
            AddChild(r.Node = new Node3D());
            for (int i = 0; i < 4; i++) r.Legs[i] = (StandardMaterial3D)ModelNodes.Paint(Paints.WalkerLeg).Duplicate();
            r.Shell = (StandardMaterial3D)ModelNodes.Paint(Paints.Shell).Duplicate();
            if (k == 0) r.Shell.AlbedoColor = new Color(0.95f, 0.6f, 0.12f);
            r.Nodes = new ModelNodes(r.Node, r.Model.Parts, r.Model.Joints, p => p.Of is > 0 and <= 4 ? r.Legs[p.Of - 1] : p.Paint == Paints.Shell ? r.Shell : null);
            _runners.Add(r);
        }
        _chips?.QueueFree();
        AddChild(_chips = new Node3D());
        if (_go % 2 == 0) return;
        // (everybody runs on its own floor, all of them alike: the chips are shown where the best one has them)
        var grey = new StandardMaterial3D { AlbedoColor = new Color(0.55f, 0.54f, 0.5f), Roughness = 0.9f };
        foreach (Prim p in _floors[_go % 4].Prims)
            _chips.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3((float)p.HalfExtents.X, (float)p.HalfExtents.Z, (float)p.HalfExtents.Y) * 2 }, MaterialOverride = grey, Position = SimConvert.ToGodot(p.Center) });
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } k) return;
        if (k.Keycode == Key.S) _rate = _rate < 1 ? 1 : 0.2;
        else if (k.Keycode == Key.Space) _paused = !_paused;
        else if (k.Keycode == Key.T) (_camera.TopDown, _camera.Span) = (!_camera.TopDown, 14);
        else if (k.Keycode == Key.F) _camera.Distance = _camera.Distance > 3 ? 1.6f : 7.5f;
        else if (k.Keycode == Key.N) _pause = 9;
    }

    public override void _Process(double delta)
    {
        _clock += delta;
        Learn();
        if (!_paused) _left += Math.Min(delta, 0.05) * _rate;
        int steps = (int)(_left / Quadruped.Dt);
        _left -= steps * Quadruped.Dt;
        Parallel.ForEach(_runners, new ParallelOptions { MaxDegreeOfParallelism = 6 }, r =>
        {
            for (int i = 0; i < steps && !r.Go.Over; i++) r.Go.Step();
        });
        foreach (Runner r in _runners) Draw(r);
        Vec3 best = _runners[0].Go.Body.Position;
        _middle.Position = new Vector3((float)best.X, 0.1f, -(float)best.Y);
        if (_runners.All(r => r.Go.Over)) _pause += delta;
        if (_pause > 1.2 && !_paused)
        {
            _pause = 0;
            _go = (_go + 1) % GaitSchool.Goes;
            SchoolClass? next = _classes.Count > 0 ? _classes[^1] : null;
            Enter(next ?? new SchoolClass(0, 0, new[] { (GaitSchool.Of(_school.First), default(Marks)) }));
        }
        GaitSchool.Go first = _runners[0].Go;
        double fast = MathUtil.Hypot(first.Body.Velocity.X, first.Body.Velocity.Y);
        _hud.Text = $"LEARN LAB   {(_paused ? "PAUSED" : _rate < 1 ? "slow motion 1:5" : "real time")}   class {_shown} of {(_classes.Count > 0 ? _classes[^1].Number : 0)}   go {_go + 1}/{GaitSchool.Goes}{((_go % 4) switch { 1 => ", chips on the floor", 3 => ", lumps on the floor", _ => "" })}\n" +
                    "F close to the best   T from above   S slow   Space pause   N next go\n" +
                    $"the best one: {(first.Fell ? "DOWN" : first.Legs.Galloping ? "GALLOP" : first.Legs.Gait.ToString())} {fast:F1} m/s   down in this go: {_runners.Count(r => r.Go.Fell)} of {_runners.Count}";
        _curves.QueueRedraw();
        if (_shotPath is null || _clock < _shotAt) return;
        GetViewport().GetTexture().GetImage().SavePng(_shotPath);
        _shotPath = null;
        GetTree().Quit();
    }

    private static void Draw(Runner r)
    {
        ILocomotion b = r.Go.Body;
        Mat3 turn = Mat3.FromQuat(b.Attitude);
        r.Node.Transform = new Transform3D(SimConvert.ToGodot(turn), SimConvert.ToGodot(b.Position + new Vec3(0, r.Side, 0)));
        for (int i = 0; i < 4; i++) r.Feet[i] = turn.TransposeMultiply(b.Feet[i].World - b.Position);
        r.Model.Pose(r.Feet, new ChassisMotion { Spine = b.Spine }, r.Nodes.At, r.Nodes.Turn);
        r.Nodes.Place(true);
        for (int i = 0; i < 4; i++) r.Legs[i].AlbedoColor = r.Go.Fell ? new Color(0.9f, 0.2f, 0.15f) : b.Feet[i].Stands ? new Color(0.9f, 0.92f, 0.95f) : new Color(1f, 0.7f, 0.2f);
        if (r.Go.Fell) r.Shell.AlbedoColor = new Color(0.65f, 0.12f, 0.1f);
    }

    /// <summary>The marks of every class so far.</summary>
    private void Curves()
    {
        Vector2 all = _curves.Size;
        var box = new Rect2(all.X - 432, 14, 418, 170);
        Font font = ThemeDB.FallbackFont;
        _curves.DrawRect(box, new Color(0, 0, 0, 0.55f));
        var amber = new Color(1f, 0.75f, 0.3f);
        var dim = new Color(0.6f, 0.62f, 0.65f);
        if (_classes.Count == 0)
        {
            _curves.DrawString(font, box.Position + new Vector2(12, 24), "the first class is sitting its exam", fontSize: 14, modulate: dim);
            return;
        }
        double low = double.MaxValue, high = double.MinValue;
        var middle = new double[_classes.Count];
        for (int i = 0; i < _classes.Count; i++)
        {
            middle[i] = _classes[i].Pupils[_classes[i].Pupils.Count / 2].Marks.Score;
            (low, high) = (Math.Min(low, middle[i]), Math.Max(high, _classes[i].Pupils[0].Marks.Score));
        }
        high = Math.Max(high, low + 0.1);
        float w = (box.Size.X - 24) / Math.Max(1, _classes.Count), h = box.Size.Y - 58;
        Vector2 At(int i, double mark) => box.Position + new Vector2(12 + w * (i + 0.5f), 32 + h * (float)((high - mark) / (high - low)));
        for (int i = 0; i < _classes.Count; i++)
        {
            float share = _classes[i].Pupils.Sum(p => p.Marks.Falls) / (float)(_classes[i].Pupils.Count * GaitSchool.Goes);
            _curves.DrawRect(new Rect2(box.Position + new Vector2(12 + w * i + 0.5f, box.Size.Y - 22 - h * share), new Vector2(Math.Max(1, w - 1), h * share)), new Color(0.8f, 0.2f, 0.15f, 0.5f));
            if (i == 0) { _curves.DrawCircle(At(0, middle[0]), 2, dim); _curves.DrawCircle(At(0, high), 2, amber); continue; }
            _curves.DrawLine(At(i - 1, middle[i - 1]), At(i, middle[i]), dim, 1.5f, true);
            _curves.DrawLine(At(i - 1, _classes[i - 1].Pupils[0].Marks.Score), At(i, _classes[i].Pupils[0].Marks.Score), amber, 2, true);
        }
        SchoolClass last = _classes[^1];
        _curves.DrawString(font, box.Position + new Vector2(12, 18), $"mark: best {last.Pupils[0].Marks.Score:F2}", fontSize: 13, modulate: amber);
        _curves.DrawString(font, box.Position + new Vector2(130, 18), $"middle {middle[^1]:F2}", fontSize: 13, modulate: dim);
        _curves.DrawString(font, box.Position + new Vector2(225, 18), $"falls {last.Pupils.Sum(p => p.Marks.Falls)} of {last.Pupils.Count * GaitSchool.Goes}", fontSize: 13, modulate: new Color(0.95f, 0.35f, 0.3f));
        _curves.DrawString(font, box.Position + new Vector2(12, box.Size.Y - 6), $"class 1 to {last.Number}", fontSize: 12, modulate: dim);
    }
}
