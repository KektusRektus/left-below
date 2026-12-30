using System;
using System.Collections.Generic;
using Godot;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Game.Debug;

/// <summary>
/// Developer lab for running (scenes/RunLab.tscn, run it with F6): the test lab's round course (<see cref="RunCourse"/>) with
/// the legged units on it, driven by somebody who holds full speed. Orange leg = in the air, blue line = what the ground
/// pushes on the foot (1 cm per newton). Who lies there for long starts again.
/// X: the small one stands and shows how its back bends, one axis after the other, then all of them.
/// Keys: 1, 2, 3 the unit the camera follows, C the camera turns with it, T the whole course from above, S slow motion, Space
/// pause, + and - full speed or less, B daring (as with Shift held) or careful, R from the start, N another fallen ceiling. Mouse drag / wheel: orbit camera.
/// </summary>
public partial class RunLab : Node3D
{
    private sealed class Runner
    {
        public required string Name;
        public required ChassisParams Chassis;
        public ILocomotion Body = null!;
        public RunCourse.Driver Driver = null!;
        public readonly Node3D Box = new();
        public ChassisModel Model = null!;
        public ModelNodes Nodes = null!;
        public readonly StandardMaterial3D[] Legs = new StandardMaterial3D[4];
        public int Falls;
        public double Top, Down, Time, Best;
        public int Laps;
        public bool WasDown;
    }

    private readonly Runner[] _runners =
    {
        new() { Name = "WALKER", Chassis = new QuadrupedParams() },
        new() { Name = "HEAVY", Chassis = HeavyParams.Standard },
        new() { Name = "BIPED", Chassis = StepperParams.Biped },
    };
    private Terrain _terrain = null!;
    private Node3D _course = null!;
    private ImmediateMesh _forces = null!;
    private OrbitCamera _camera = null!;
    private Label _hud = null!;
    private double _rate = 1, _eager = 1, _left;
    private bool _paused, _bold = true, _back;
    private double _backT;
    private int _followed, _seed = 5;
    private string? _shotPath;
    private double _shotAt = 6, _clock;

    public override void _Ready()
    {
        foreach (string a in OS.GetCmdlineUserArgs())
        {
            if (a.StartsWith("--shot=")) _shotPath = a["--shot=".Length..];
            else if (a.StartsWith("--shot-at=")) _shotAt = double.Parse(a["--shot-at=".Length..], System.Globalization.CultureInfo.InvariantCulture);
            else if (a == "--back") _back = true;
            else if (a.StartsWith("--follow=")) _followed = int.Parse(a["--follow=".Length..]) - 1;
        }
        foreach (Runner r in _runners)
        {
            AddChild(r.Box);
            r.Model = new ChassisModel(r.Chassis);
            for (int i = 0; i < 4; i++) r.Legs[i] = (StandardMaterial3D)ModelNodes.Paint(Paints.WalkerLeg).Duplicate();
            r.Nodes = new ModelNodes(r.Box, r.Model.Parts, r.Model.Joints, p => p.Of is > 0 and <= 4 ? r.Legs[p.Of - 1] : null);
            r.Box.AddChild(new Label3D { Text = r.Name, Position = new Vector3(0, 0.22f, 0), PixelSize = 0.0014f, FontSize = 48, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled });
        }
        Course();
        _forces = new ImmediateMesh();
        AddChild(new MeshInstance3D
        {
            Mesh = _forces,
            MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
        });
        LabParts.Light(this);
        _camera = new OrbitCamera { Distance = 2.6f, PitchDeg = -24f, YawDeg = 0f, Follow = _runners[_followed].Box, Turns = true };
        AddChild(_camera);
        _camera.MakeCurrent();
        if (_back) Show(true);
        var layer = new CanvasLayer();
        AddChild(layer);
        _hud = new Label { Position = new Vector2(12, 10) };
        _hud.AddThemeColorOverride("font_color", new Color(1f, 0.75f, 0.3f));
        layer.AddChild(_hud);
    }

    private void Show(bool on)
    {
        (_back, _backT) = (on, 0);
        if (on)
        {
            Begin(_runners[0]);
            _camera.Follow = _runners[_followed = 0].Box;
        }
        else if (_runners[0].Body is Quadruped q) q.Input.Spine = null;
        (_camera.Turns, _camera.Distance, _camera.YawDeg, _camera.PitchDeg) = (!on, on ? 0.85f : 2.6f, on ? 35f : 0, on ? -22f : -24f);
    }

    private static readonly string[] Axes = { "TUCK AND STRETCH (gallop)", "TO THE SIDES (bends)", "TWIST round the long axis (rubble)", "ALL THREE" };

    /// <summary>Its back through all axes, four seconds each.</summary>
    private void Bend(Quadruped q)
    {
        _backT += Quadruped.Dt;
        int axis = (int)(_backT / 4) % 4;
        double w = 0.42 * Math.Sin(2 * Math.PI * _backT / 2), u = 0.42 * Math.Cos(2 * Math.PI * _backT / 2);
        (q.Input.Velocity, q.Input.TurnRate) = (new Vec2(0, 0), 0);
        q.Input.Spine = axis switch { 0 => new SpineBend(w, 0), 1 => new SpineBend(0, w), 2 => new SpineBend(0, 0, 0.8 * w), _ => new SpineBend(0.8 * w, 0.8 * u, 0.6 * w) };
    }

    private void Course()
    {
        _course?.QueueFree();
        AddChild(_course = new Node3D());
        _terrain = RunCourse.Build(_seed);
        _course.AddChild(new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(32, 14) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.27f, 0.27f, 0.26f), Roughness = 0.95f },
        });
        // a mark across the way every metre: how fast it goes is easier to see
        var paint = new StandardMaterial3D { AlbedoColor = new Color(0.4f, 0.4f, 0.37f), Roughness = 0.9f };
        for (int m = (int)-RunCourse.HalfX; m <= RunCourse.HalfX; m++)
            foreach (double y in new[] { -RunCourse.HalfY, RunCourse.HalfY })
                _course.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.02f, 0.002f, 2) }, MaterialOverride = paint, Position = new Vector3(m, 0, -(float)y) });
        foreach (Prim p in _terrain.Prims) _course.AddChild(LabParts.Shown(p));
        foreach (Runner r in _runners) Begin(r);
    }

    private void Begin(Runner r)
    {
        int k = Array.IndexOf(_runners, r);
        r.Body = r.Chassis.Create(_terrain, RunCourse.Start + new Vec2(-0.65 * k, 0), 0);
        r.Driver = new RunCourse.Driver(r.Body, _seed + k);
        (r.Down, r.Time, r.Laps, r.WasDown) = (0, 0, 0, false);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } k) return;
        if (k.Keycode >= Key.Key1 && k.Keycode < Key.Key1 + _runners.Length) _camera.Follow = _runners[_followed = (int)(k.Keycode - Key.Key1)].Box;
        else if (k.Keycode == Key.C) _camera.Turns = !_camera.Turns;
        else if (k.Keycode == Key.T) (_camera.TopDown, _camera.Span) = (!_camera.TopDown, 12);
        else if (k.Keycode == Key.S) _rate = _rate < 1 ? 1 : 0.2;
        else if (k.Keycode == Key.Space) _paused = !_paused;
        else if (k.Keycode is Key.Plus or Key.KpAdd or Key.Equal) _eager = Math.Min(1, _eager + 0.1);
        else if (k.Keycode is Key.Minus or Key.KpSubtract) _eager = Math.Max(0.2, _eager - 0.1);
        else if (k.Keycode == Key.B) _bold = !_bold;
        else if (k.Keycode == Key.X) Show(!_back);
        else if (k.Keycode == Key.R) foreach (Runner r in _runners) Begin(r);
        else if (k.Keycode == Key.N) { _seed++; Course(); }
    }

    public override void _Process(double delta)
    {
        const double tick = 0.02;
        if (!_paused) _left += Math.Min(delta, 0.05) * _rate;
        // (the units step at 1 kHz; in slow motion a frame is less than one turn of the sticks)
        int steps = (int)(_left / Quadruped.Dt);
        _left -= steps * Quadruped.Dt;
        _forces.ClearSurfaces();
        _forces.SurfaceBegin(Mesh.PrimitiveType.Lines);
        string text = $"RUN LAB   {(_paused ? "PAUSED" : _rate < 1 ? "slow motion 1:5" : "real time")}   full speed x{_eager:F1} (+/-)   {(_bold ? "DARING" : "careful")} (B)\n" +
                      "1-3 unit   C camera turns   T from above   S slow   Space pause   R restart   N other rubble   X show the back\n";
        if (_back) text += $"BACK: {Axes[(int)(_backT / 4) % 4]}\n";
        foreach (Runner r in _runners)
        {
            (r.Driver.Eager, r.Driver.Bold) = (_eager, _bold);
            for (int i = 0; i < steps; i++)
            {
                if (_back && r.Body is Quadruped s) Bend(s);
                else if ((int)(r.Time / tick) != (int)((r.Time + Quadruped.Dt) / tick)) r.Driver.Steer(tick);
                r.Body.Step();
                r.Time += Quadruped.Dt;
                r.Top = Math.Max(r.Top, MathUtil.Hypot(r.Body.Velocity.X, r.Body.Velocity.Y));
                if (r.Body.Fallen && !r.WasDown) r.Falls++;
                r.WasDown = r.Body.Fallen;
                r.Down = r.Body.Fallen ? r.Down + Quadruped.Dt : 0;
            }
            if (r.Driver.Legs / 4 > r.Laps)
            {
                double lap = r.Time / ++r.Laps;
                if (r.Best == 0 || lap < r.Best) r.Best = lap;
            }
            if (r.Down > 15) Begin(r);
            Draw(r);
            Quadruped? q = r.Body as Quadruped ?? (r.Body as HeavyWalker)?.Model;
            string gait = q is null ? r.Body.Fallen ? "DOWN" : r.Body is Stepper { Running: true } ? "SPRINT" : "Walk" : q.Fallen ? "DOWN" : q.Gait != WalkerGait.Gallop ? q.Gait.ToString() : q.Galloping ? "GALLOP" : "Running trot";
            text += $"{r.Name}: {gait}, {MathUtil.Hypot(r.Body.Velocity.X, r.Body.Velocity.Y):F1} m/s (top {r.Top:F1})   laps {r.Laps}{(r.Best > 0 ? $", {r.Best:F0} s each" : "")}   falls {r.Falls}\n";
        }
        _forces.SurfaceAddVertex(Vector3.Zero); // (an empty surface is an error)
        _forces.SurfaceAddVertex(Vector3.Zero);
        _forces.SurfaceEnd();
        _hud.Text = text;
        _clock += delta;
        if (_shotPath is null || _clock < _shotAt) return;
        GetViewport().GetTexture().GetImage().SavePng(_shotPath);
        _shotPath = null;
        GetTree().Quit();
    }

    private void Draw(Runner r)
    {
        Mat3 turn = Mat3.FromQuat(r.Body.Attitude);
        r.Box.GlobalTransform = new Transform3D(SimConvert.ToGodot(turn), SimConvert.ToGodot(r.Body.Position));
        var feet = new List<Vec3>();
        foreach (FootState f in r.Body.Feet) feet.Add(turn.TransposeMultiply(f.World - r.Body.Position));
        r.Model.Pose(feet, new ChassisMotion { Spine = r.Body.Spine }, r.Nodes.At, r.Nodes.Turn);
        r.Nodes.Place(true);
        for (int i = 0; i < feet.Count; i++) r.Legs[i].AlbedoColor = r.Body.Feet[i].Stands ? new Color(0.9f, 0.92f, 0.95f) : new Color(1f, 0.7f, 0.2f);
        if (r.Body is not Quadruped q) return;
        foreach (QuadrupedLeg l in q.Legs)
        {
            if (l.Phase != LegPhase.Stance) continue;
            var c = new Color(0.3f, 0.8f, 1f);
            Vector3 foot = SimConvert.ToGodot(l.Foot);
            _forces.SurfaceSetColor(c);
            _forces.SurfaceAddVertex(foot);
            _forces.SurfaceSetColor(c);
            _forces.SurfaceAddVertex(foot + SimConvert.ToGodot(l.Force) * 0.01f);
        }
    }
}
