using System;
using Godot;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Game.Debug;

/// <summary>
/// Developer lab for getting up on things (scenes/ClimbLab.tscn, run it with F6): six lanes side by side. The two walkers climb up
/// on a block (Space and W held: they sit back, put the front feet on the edge, heave themselves up and bring the hind feet after) and leap up on
/// a higher one (Shift too); all of it with the forces of their legs. The hexapod clambers over one, and another one with feet for
/// walls goes up a wall, along it, down, up again, and then a blow tears it off. Keys: 1 to 6 the unit the camera follows, 0 all of them,
/// S slow motion, Space pause, R from the start. Mouse drag / wheel: orbit camera.
/// </summary>
public partial class ClimbLab : Node3D
{
    private sealed class Lane
    {
        public required string Name;
        public required ChassisParams Chassis;
        public required double High, Deep, Y;
        public bool Leap;
        public ILocomotion Body = null!;
        public LabUnit Shown = null!;
        public int Act, Overs, Falls;
        public double ActT;
        public bool WasDown;
        public string Doing = "";
    }

    private readonly Lane[] _lanes =
    {
        new() { Name = "WALKER climbs", Chassis = new QuadrupedParams(), High = 0.30, Deep = 1.3, Y = -3.5 },
        new() { Name = "WALKER leaps", Chassis = new QuadrupedParams(), High = 0.40, Deep = 1.3, Y = -2.1, Leap = true },
        new() { Name = "HEAVY climbs", Chassis = HeavyParams.Standard, High = 0.48, Deep = 1.3, Y = -0.7 },
        new() { Name = "HEAVY leaps", Chassis = HeavyParams.Standard, High = 0.64, Deep = 1.3, Y = 0.7, Leap = true },
        new() { Name = "HEXAPOD", Chassis = StepperParams.Hexapod, High = 0.30, Deep = 0.9, Y = 2.1 },
        new() { Name = "WALL FEET", Chassis = StepperParams.Hexapod with { WallFeet = true }, High = 2.4, Deep = 0.3, Y = 3.5 },
    };
    private Terrain _terrain = null!;
    private OrbitCamera _camera = null!;
    private Node3D _middle = null!;
    private Label _hud = null!;
    private double _left, _rate = 1;
    private bool _paused, _slowLeaps;
    private int _follow;
    private string? _shotPath;
    private double _shotAt = 6, _clock;

    public override void _Ready()
    {
        int follow = 0;
        foreach (string a in OS.GetCmdlineUserArgs())
        {
            if (a.StartsWith("--shot=")) _shotPath = a["--shot=".Length..];
            else if (a.StartsWith("--shot-at=")) _shotAt = double.Parse(a["--shot-at=".Length..], System.Globalization.CultureInfo.InvariantCulture);
            else if (a == "--slow-leaps") _slowLeaps = true;
            else if (a.StartsWith("--follow=")) follow = int.Parse(a["--follow=".Length..]);
        }
        _terrain = new Terrain(20, 0.05);
        foreach (Lane l in _lanes) _terrain.AddAabb(0, l.Y - 0.6, 0, l.Deep, l.Y + 0.6, l.High, Materials.Concrete, "block");
        _terrain.BuildGrid();
        AddChild(LabParts.Floor(20, 20));
        foreach (Prim p in _terrain.Prims) AddChild(LabParts.Shown(p));
        LabParts.Light(this);
        foreach (Lane l in _lanes) { l.Shown = new LabUnit(this, l.Chassis, l.Name); Begin(l); }
        AddChild(_middle = new Node3D { Position = new Vector3(0.1f, 0.5f, 0.1f) });
        AddChild(_camera = new OrbitCamera { Distance = 5.4f, PitchDeg = -20f, YawDeg = -18f, Follow = _middle });
        _camera.MakeCurrent();
        Follow(follow);
        var layer = new CanvasLayer();
        AddChild(layer);
        layer.AddChild(_hud = new Label { Position = new Vector2(12, 10) });
        _hud.AddThemeColorOverride("font_color", new Color(1f, 0.75f, 0.3f));
    }

    private void Follow(int k) => (_follow, _camera.Follow, _camera.Distance) = k is > 0 and <= 6 ? (k, _lanes[k - 1].Shown.Box, 1.5f) : (0, _middle, 5.4f);

    private void Begin(Lane l)
    {
        l.Body = l.Chassis.Create(_terrain, new Vec2(-1.1, l.Y), 0);
        (l.Act, l.ActT, l.WasDown) = (0, 0, false);
    }

    /// <summary>What its operator does now.</summary>
    private void Drive(Lane l)
    {
        WalkerInput i = l.Body.Input;
        double v = l.Chassis.TopSpeed;
        void Do(string what, double x, double y, double turn, bool climb, bool done)
        {
            (i.Velocity, i.TurnRate, i.RearUp, l.Doing) = (new Vec2(x, y), turn, climb, what);
            if (done) { l.Act++; l.ActT = 0; }
        }
        Vec3 p = l.Body.Position, ahead = Mat3.FromQuat(l.Body.Attitude) * Vec3.UnitX;
        if (!l.Chassis.Name.StartsWith("Hexapod") || !((StepperParams)l.Chassis).WallFeet)
        {
            bool walker = l.Chassis is QuadrupedParams or HeavyParams;
            i.Bold = l.Leap;
            // (on top the walkers stop for a moment; at the far edge they leap down)
            if (walker && l.Act == 0) Do(l.Leap ? "SHIFT + SPACE + W" : "SPACE + W", v, 0, 0, true, p.X > 0.35 && p.Z > l.High);
            else if (walker && l.Act == 1) Do("up", 0, 0, 0, false, l.ActT > 0.8);
            else Do("SPACE + W", v, 0, 0, true, false);
            if (p.X > l.Deep + 0.9 || l.ActT > 25) { l.Overs++; Begin(l); }
            return;
        }
        switch (l.Act)
        {
            case 0: Do("SPACE + W: up", v, 0, 0, true, p.Z > 1.6); break;
            case 1: Do("keys let go: it holds on", 0, 0, 0, false, l.ActT > 2); break;
            case 2: Do("A: along the wall", 0, 0.2, 0, false, l.ActT > 2.5); break;
            case 3: Do("Q: turns round", 0, 0, 0.8, false, ahead.Z < -0.985); break;
            case 4: Do("W: head first down", v, 0, 0, false, p.X < -0.9); break;
            case 5: Do("Q: turns round", 0, 0, 0.8, false, ahead.X > 0.985); break;
            case 6: Do("SPACE + W: up", v, 0, 0, true, p.Z > 1.5); break;
            case 7:
                if (l.ActT == 0) l.Body.Shove(new Vec3(-3.5, 0, 0), new Vec3(0, 3, 0));
                Do("a blow tears it off", 0, 0, 0, false, l.ActT > 9);
                break;
            default: l.Overs++; Begin(l); break;
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } k) return;
        if (k.Keycode is >= Key.Key0 and <= Key.Key6) Follow((int)(k.Keycode - Key.Key0));
        else if (k.Keycode == Key.S) _rate = _rate < 1 ? 1 : 0.2;
        else if (k.Keycode == Key.Space) _paused = !_paused;
        else if (k.Keycode == Key.R) foreach (Lane l in _lanes) Begin(l);
    }

    public override void _Process(double delta)
    {
        // (a leap is over in half a second: the one that is watched can be shown slowly)
        bool slowly = _slowLeaps && _follow > 0 && _lanes[_follow - 1].Body.Status is ("leaping" or "climbing up");
        if (!_paused) _left += Math.Min(delta, 0.05) * (slowly ? 0.2 : _rate);
        int steps = (int)(_left / Quadruped.Dt);
        _left -= steps * Quadruped.Dt;
        string text = $"CLIMB LAB   {(_paused ? "PAUSED" : _rate < 1 || slowly ? "slow motion 1:5" : "real time")}\n1-6 unit   0 all   S slow   Space pause   R restart\n";
        foreach (Lane l in _lanes)
        {
            for (int i = 0; i < steps; i++)
            {
                if (i == 0 || l.ActT == 0) Drive(l);
                l.Body.Step();
                l.ActT += Quadruped.Dt;
                if (l.Body.Fallen && !l.WasDown) l.Falls++;
                l.WasDown = l.Body.Fallen;
            }
            l.Shown.Show(l.Body);
            text += $"{l.Name} ({l.High * 100:F0} cm): {l.Doing}   {(l.Body.Fallen ? "DOWN" : l.Body.Status)}   {l.Body.Position.Z * 100:F0} cm up   power x{l.Body.Strain:F1}   done {l.Overs}   falls {l.Falls}\n";
        }
        _hud.Text = text;
        _clock += delta;
        if (_shotPath is null || _clock < _shotAt) return;
        GetViewport().GetTexture().GetImage().SavePng(_shotPath);
        _shotPath = null;
        GetTree().Quit();
    }
}
