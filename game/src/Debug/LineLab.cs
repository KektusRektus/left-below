using System;
using Godot;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Game.Debug;

/// <summary>
/// Developer lab for spools (scenes/LineLab.tscn, run it with F6): a tracked unit lays a power cable, a rover a fibre, round some blocks, and
/// both put their spools down at the end; then it starts again. Everything is drawn as in the bunker.
/// Keys: 1 cable, 2 fibre, 0 all of it, D dark, Space pause, R again. Mouse drag / wheel: orbit camera.
/// </summary>
public partial class LineLab : Node3D
{
    private static readonly Vec2[] CableWay = { new(-1.6, 1.2), new(0.4, 0.2), new(1.8, 1.4), new(3.4, 1.2) }, FibreWay = { new(-1.6, -1.2), new(0.2, -0.6), new(1.6, -1.7), new(3.4, -1.1) };

    private Node3D _all = new();
    private World _world = null!;
    private WalkerRobot[] _units = Array.Empty<WalkerRobot>();
    private UnitBodyView[] _bodies = Array.Empty<UnitBodyView>();
    private SightsView _sights = null!;
    private readonly int[] _to = new int[2];
    private double _left, _clock, _done, _shotAt = 6;
    private int _followed;
    private bool _paused, _dark;
    private string? _shotPath;
    private OrbitCamera _camera = null!;

    public override void _Ready()
    {
        foreach (string a in OS.GetCmdlineUserArgs())
        {
            if (a.StartsWith("--shot=")) _shotPath = a["--shot=".Length..];
            else if (a.StartsWith("--shot-at=")) _shotAt = double.Parse(a["--shot-at=".Length..], System.Globalization.CultureInfo.InvariantCulture);
            else if (a.StartsWith("--follow=")) _followed = int.Parse(a["--follow=".Length..]);
            else if (a == "--dark") _dark = true;
        }
        LabParts.Light(this);
        AddChild(LabParts.Floor(16, 10));
        AddChild(_camera = new OrbitCamera { Target = new Vector3(0, 0.1f, 0), Distance = _followed == 0 ? 4 : 0.9f, PitchDeg = -38 });
        var hud = new Label { Text = "LINES   1 cable   2 fibre   0 all   D dark   Space pause   R again", Position = new Vector2(12, 8) };
        AddChild(hud);
        Again();
        Dim();
    }

    private void Again()
    {
        _all.QueueFree();
        AddChild(_all = new Node3D());
        var t = new Terrain(12, 0.05);
        foreach (var (x, y) in new[] { (-0.6, 0.0), (0.9, 1.1), (0.9, -0.9), (2.5, 0.3) }) t.AddAabb(x - 0.2, y - 0.2, 0, x + 0.2, y + 0.2, 0.5, Materials.Concrete, "block");
        t.BuildGrid();
        foreach (Prim p in t.Prims) _all.AddChild(LabParts.Shown(p));
        _world = new World(t);
        WalkerRobot Unit(UnitKind kind, Loadout with, Vec2 at, int seed) => _world.AddWalker(kind.Design! with { Loadout = with }, new Rng(seed), at, 0);
        _units = new[]
        {
            Unit(UnitKind.Tracks, new Loadout { Cable = new CableParams() }, new Vec2(-3.4, 1.0), 3), Unit(UnitKind.Rover, new Loadout { Fibre = new FibreParams() }, new Vec2(-3.4, -1.0), 4),
        };
        World.FitLine(_units[0], LineKind.Power, 30);
        World.FitLine(_units[1], LineKind.Fibre, 60);
        _world.TieLine(_units[0], LineKind.Power, new Vec3(-3.9, 1.0, 0));
        _world.TieLine(_units[1], LineKind.Fibre, new Vec3(-3.9, -1.0, 0));
        _bodies = Array.ConvertAll(_units, u => new UnitBodyView(u) { Diagnostic = false });
        foreach (UnitBodyView b in _bodies) _all.AddChild(b);
        _all.AddChild(_sights = new SightsView());
        (_to[0], _to[1], _done) = (0, 0, 0);
    }

    private void Dim()
    {
        foreach (Node n in GetChildren())
        {
            if (n is DirectionalLight3D sun) sun.LightEnergy = _dark ? 0.03f : 1.1f;
            if (n is WorldEnvironment e) e.Environment.AmbientLightColor = _dark ? new Color(0.05f, 0.05f, 0.06f) : new Color(0.45f, 0.47f, 0.5f);
        }
    }

    public override void _Process(double delta)
    {
        if (!_paused)
        {
            _left += Math.Min(delta, 0.05);
            Steer();
            _world.Run(_left);
            _left = 0;
            _clock += delta;
        }
        foreach (UnitBodyView b in _bodies) b.Update(_world.Time);
        _sights.Show(_world.Sights());
        _camera.Follow = _followed == 0 ? null : _bodies[_followed - 1].Body;
        if (_shotPath is not null && _clock > _shotAt)
        {
            GetViewport().GetTexture().GetImage().SavePng(_shotPath);
            GetTree().Quit();
        }
    }

    private void Steer()
    {
        bool there = true;
        for (int i = 0; i < _units.Length; i++)
        {
            WalkerRobot u = _units[i];
            Vec2[] way = i == 0 ? CableWay : FibreWay;
            if (_to[i] >= way.Length)
            {
                u.Input.Velocity = default;
                u.Input.TurnRate = 0;
                foreach (LineOption o in _world.LineOptions(u)) if (o.Task == LineTask.Put) { _world.UseLine(u, o); break; }
                continue;
            }
            there = false;
            Vec2 to = way[_to[i]] - new Vec2(u.Position.X, u.Position.Y);
            if (to.Length < 0.15) { _to[i]++; continue; }
            double off = Math.IEEERemainder(Math.Atan2(to.Y, to.X) - u.Attitude.Yaw, Math.Tau);
            u.Input.Velocity = new Vec2(Math.Abs(off) < 0.5 ? 0.35 : 0.08, 0);
            u.Input.TurnRate = Math.Clamp(2.5 * off, -1.2, 1.2);
        }
        if (there && (_done += 0.016) > 5) Again();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } k) return;
        switch (k.Keycode)
        {
            case Key.Key0 or Key.Key1 or Key.Key2: _followed = (int)(k.Keycode - Key.Key0); (_camera.Distance, _camera.Target) = (_followed == 0 ? 4 : 0.9f, new Vector3(0, 0.1f, 0)); break;
            case Key.D: _dark = !_dark; Dim(); break;
            case Key.Space: _paused = !_paused; break;
            case Key.R: Again(); break;
        }
    }
}
