using System;
using Godot;
using LeftBelow.Sim;
using LeftBelow.Sim.Firmware;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Game.Debug;

/// <summary>
/// Developer lab for what the legs do by themselves (scenes/ReflexLab.tscn, run it with F6): six lanes, a small walker in each with
/// its real firmware. Three of them have no depth sensor, so they meet everything with their feet: low steps, holes and rubble.
/// The fourth sees well, but no sensor sees that oil is slippery. The last two run at full speed over low lumps and brake only
/// for a wall and for a hole they have seen. The ball at a foot shows its reflex: red = ran into
/// something and is pulled up, blue = found no ground and reaches down, yellow = slides. The small plates are the
/// ground as the unit knows it: grey = seen, green = felt by a foot.
/// Keys: 1 to 6 the unit the camera follows, 0 all of them, S slow motion, Space pause, R from the start, N other rubble, G the
/// plates on and off. Mouse drag / wheel: orbit camera.
/// </summary>
public partial class ReflexLab : Node3D
{
    private sealed class Lane
    {
        public required string Name;
        public required float Y;
        public bool Sees, Runs;
        public World World = null!;
        public WalkerRobot Unit = null!;
        public Quadruped Body = null!;
        public LabUnit Shown = null!;
        public Node3D Place = null!, Things = null!;
        public readonly MeshInstance3D[] Balls = new MeshInstance3D[4];
        public readonly double[] Lit = new double[4], For = new double[4];
        public readonly LegReflex[] Was = new LegReflex[4];
        public MultiMesh Plates = null!;
        public int Overs, Falls, Trips, Gropes, Slides;
        public double Down, Still, Top;
        public bool WasDown;
    }

    private const double Half = 0.6, Start = -3.4, End = 3.4;
    private const int Across = 17;
    private readonly Lane[] _lanes =
    {
        new() { Name = "BLIND: steps", Y = -2.1f },
        new() { Name = "BLIND: holes", Y = -0.7f },
        new() { Name = "SEES: oil", Y = 0.7f, Sees = true },
        new() { Name = "BLIND: rubble", Y = 2.1f },
        new() { Name = "RUNS: wall", Y = 3.5f, Sees = true, Runs = true },
        new() { Name = "RUNS: hole", Y = 4.9f, Sees = true, Runs = true },
    };
    private static readonly Color[] Lights = { new(0.3f, 0.3f, 0.3f), new(1f, 0.15f, 0.1f), new(0.2f, 0.5f, 1f), new(1f, 0.85f, 0.1f) };
    private OrbitCamera _camera = null!;
    private Node3D _middle = null!;
    private Label _hud = null!;
    private double _left, _rate = 1, _clock, _shotAt = 6;
    private bool _paused, _plates = true;
    private int _follow, _seed = 3;
    private string? _shotPath;

    public override void _Ready()
    {
        int follow = 0;
        foreach (string a in OS.GetCmdlineUserArgs())
        {
            if (a.StartsWith("--shot=")) _shotPath = a["--shot=".Length..];
            else if (a.StartsWith("--shot-at=")) _shotAt = double.Parse(a["--shot-at=".Length..], System.Globalization.CultureInfo.InvariantCulture);
            else if (a.StartsWith("--follow=")) follow = int.Parse(a["--follow=".Length..]);
        }
        LabParts.Light(this);
        foreach (Lane l in _lanes)
        {
            AddChild(l.Place = new Node3D { Position = new Vector3(0, 0, -l.Y) });
            l.Shown = new LabUnit(l.Place, new QuadrupedParams(), l.Name);
            for (int i = 0; i < 4; i++)
                l.Place.AddChild(l.Balls[i] = new MeshInstance3D
                {
                    Mesh = new SphereMesh { Radius = 0.017f, Height = 0.034f, RadialSegments = 12, Rings = 6 },
                    MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
                });
            l.Plates = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = Across * Across,
                Mesh = new BoxMesh { Size = new Vector3(0.05f, 0.003f, 0.05f) },
            };
            l.Place.AddChild(new MultiMeshInstance3D
            {
                Multimesh = l.Plates,
                MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
            });
            Build(l);
            Begin(l);
        }
        AddChild(_middle = new Node3D { Position = new Vector3(0, 0, -1f) });
        AddChild(_camera = new OrbitCamera { Distance = 5.2f, PitchDeg = -32f, YawDeg = -12f, Follow = _middle });
        _camera.MakeCurrent();
        Follow(follow);
        var layer = new CanvasLayer();
        AddChild(layer);
        layer.AddChild(_hud = new Label { Position = new Vector2(12, 10) });
        _hud.AddThemeColorOverride("font_color", new Color(1f, 0.75f, 0.3f));
    }

    private void Follow(int k) => (_follow, _camera.Follow, _camera.Distance) = k is > 0 and <= 6 ? (k, _lanes[k - 1].Shown.Box, 1.5f) : (0, _middle, 6.5f);

    /// <summary>What lies in the lane.</summary>
    private void Build(Lane l)
    {
        l.Things?.QueueFree();
        l.Place.AddChild(l.Things = new Node3D());
        var t = new Terrain(12, 0.05);
        var r = new Rng(_seed * 17 + Array.IndexOf(_lanes, l));

        switch (Array.IndexOf(_lanes, l))
        {
            case 0:
                for (int k = 0; k < 6; k++)
                {
                    double x = -2.4 + 0.95 * k + 0.2 * r.NextDouble(), high = 0.03 + 0.009 * k;
                    t.AddAabb(x, -Half, 0, x + 0.12 + 0.35 * r.NextDouble(), Half, high, Materials.Concrete, "step");
                }
                break;
            case 1:
                // plates with gaps; the floor is 7 cm lower
                const double top = 0.07;
                double from = -5;
                for (int k = 0; k < 6; k++)
                {
                    double x = -2.3 + 0.9 * k + 0.2 * r.NextDouble(), gap = 0.15 + 0.12 * r.NextDouble();
                    t.AddAabb(from, -Half, 0, x, Half, top, Materials.Concrete, "plate");
                    from = x + gap;
                }
                t.AddAabb(from, -Half, 0, 5, Half, top, Materials.Concrete, "plate");
                break;
            case 2:
                for (int k = 0; k < 7; k++)
                {
                    double x = -2.3 + 0.75 * k, y = -0.2 + 0.4 * r.NextDouble(), size = 0.22 + 0.2 * r.NextDouble();
                    for (double a = -size; a <= size; a += t.Resolution)
                        for (double b = -size; b <= size; b += t.Resolution)
                            if (a * a + b * b < size * size)
                                t.Materials[t.Index((int)Math.Round((x + a - t.Origin) / t.Resolution), (int)Math.Round((y + b - t.Origin) / t.Resolution))] = Materials.Oil;
                    l.Things.AddChild(new MeshInstance3D
                    {
                        Mesh = new CylinderMesh { TopRadius = (float)size, BottomRadius = (float)size, Height = 0.002f },
                        MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.03f, 0.025f, 0.02f), Roughness = 0.08f, Metallic = 0.4f },
                        Position = new Vector3((float)x, 0.001f, -(float)y),
                    });
                }
                break;
            case 4:
            case 5:
                bool hole = l.Name.EndsWith("hole");
                double deck = hole ? 0.3 : 0;
                if (hole) t.AddAabb(-6, -Half, 0, 2.6, Half, deck, Materials.Concrete, "plate");
                else t.AddAabb(3, -Half, 0, 3.2, Half, 0.6, Materials.Concrete, "wall");
                for (int k = 0; k < 14; k++)
                {
                    double x = -2.6 + 4.2 * r.NextDouble(), y = -0.4 + 0.8 * r.NextDouble(), size = 0.05 + 0.05 * r.NextDouble();
                    t.AddBox(new Vec3(x, y, deck + 0.012), new Vec3(size, size, 0.024), Materials.Concrete, "lump", r.NextDouble() * 3);
                }
                break;
            default:
                for (int k = 0; k < 5; k++)
                    Rubble.Heap(t, new Rng((int)(r.NextDouble() * 1e6)), new Vec2(-2.2 + 1.05 * k, -0.15 + 0.3 * r.NextDouble()), 0.38, 0, 9, 0.3, Rubble.Stuff.Concrete, (x, y, q) => t.TopAt(x, y) < 0.1);
                break;
        }
        t.BuildGrid();
        l.Things.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(9, 0.02f, (float)(2 * Half)) }, Position = new Vector3(0, -0.01f, 0),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.27f, 0.27f, 0.26f), Roughness = 0.95f },
        });
        foreach (Prim p in t.Prims) l.Things.AddChild(LabParts.Shown(p));
        l.World = new World(t);
    }

    private void Begin(Lane l)
    {
        l.World = new World(l.World.Terrain);
        l.Unit = l.World.AddWalker(new WalkerParams { CapacityAh = 50 }, new Rng(4), new Vec2(Start, 0), 0, l.Sees ? new Rng(5) : null);
        l.Unit.Input.Gait = WalkerGait.Auto;
        l.Body = (Quadruped)l.Unit.Drive;
        (l.Down, l.Still, l.Top, l.WasDown) = (0, 0, 0, false);
        Array.Clear(l.Lit);
        Array.Clear(l.Was);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } k) return;
        if (k.Keycode is >= Key.Key0 and <= Key.Key6) Follow((int)(k.Keycode - Key.Key0));
        else if (k.Keycode == Key.S) _rate = _rate < 1 ? 1 : 0.2;
        else if (k.Keycode == Key.Space) _paused = !_paused;
        else if (k.Keycode == Key.G) _plates = !_plates;
        else if (k.Keycode == Key.R) foreach (Lane l in _lanes) Begin(l);
        else if (k.Keycode == Key.N)
        {
            _seed++;
            foreach (Lane l in _lanes) { Build(l); Begin(l); }
        }
    }

    public override void _Process(double delta)
    {
        const double tick = 0.005;
        if (!_paused) _left += Math.Min(delta, 0.05) * _rate;
        int steps = (int)(_left / tick);
        _left -= steps * tick;
        string text = $"REFLEX LAB   {(_paused ? "PAUSED" : _rate < 1 ? "slow motion 1:5" : "real time")}\n" +
                      "0-6 unit   S slow   Space pause   R restart   N other rubble   G ground as it knows it\n" +
                      "red = ran into something   blue = no ground, reaches down   yellow = slides\n" +
                      "plates: grey = seen, green = felt\n\n";
        foreach (Lane l in _lanes)
        {
            for (int i = 0; i < steps; i++) Step(l, tick);
            if (l.Body.Position.X > End || l.Still > 2.5) { l.Overs++; Begin(l); }
            else if (l.Down > 8) Begin(l);
            Draw(l);
            text += $"{l.Name}: {(l.Body.Fallen ? "DOWN" : l.Body.Gait.ToString())}, {MathUtil.Hypot(l.Body.Velocity.X, l.Body.Velocity.Y):F2} m/s   ran into {l.Trips}   no ground {l.Gropes}   slid {l.Slides}   " +
                    $"grip {l.Body.Grip:F2}   {(l.Runs ? $"top {l.Top:F1} m/s   stopped in time" : "got across")} {l.Overs}   falls {l.Falls}\n";
        }
        _hud.Text = text;
        _clock += delta;
        if (_shotPath is null || _clock < _shotAt) return;
        GetViewport().GetTexture().GetImage().SavePng(_shotPath);
        _shotPath = null;
        GetTree().Quit();
    }

    private static void Step(Lane l, double dt)
    {
        double off = MathUtil.Clamp(-1.2 * l.Body.Position.Y, -0.5, 0.5) - l.Body.Attitude.Yaw;
        (l.Unit.Input.Velocity, l.Unit.Input.TurnRate) = (new Vec2(l.Runs ? l.Unit.Params.Chassis.RunSpeed : l.Unit.Params.Chassis.TopSpeed, 0), MathUtil.Clamp(2.5 * off, -0.8, 0.8));
        l.Unit.Input.Bold = l.Runs;
        l.World.Run(dt);
        l.Top = Math.Max(l.Top, l.Body.Velocity.X);
        l.Still = l.Runs && l.World.Time > 2 && !l.Body.Fallen && l.Body.Velocity.Length < 0.1 ? l.Still + dt : 0;
        for (int i = 0; i < 4; i++)
        {
            LegReflex now = l.Body.Legs[i].Reflex;
            l.Lit[i] = Math.Max(0, l.Lit[i] - dt);
            l.For[i] = now == LegReflex.None ? 0 : l.For[i] + dt;
            if (now == LegReflex.None) { if (l.Lit[i] <= 0) l.Was[i] = now; continue; }
            // (a hair too high, as on most steps, is not worth a light)
            if (now == LegReflex.Gropes && l.For[i] < 0.012) continue;
            if (now != l.Was[i])
            {
                if (now == LegReflex.Trips) l.Trips++;
                else if (now == LegReflex.Gropes) l.Gropes++;
                else l.Slides++;
            }
            (l.Was[i], l.Lit[i]) = (now, 0.3);
        }
        if (l.Body.Fallen && !l.WasDown) l.Falls++;
        l.WasDown = l.Body.Fallen;
        l.Down = l.Body.Fallen ? l.Down + dt : 0;
    }

    private void Draw(Lane l)
    {
        l.Shown.Show(l.Body);
        for (int i = 0; i < 4; i++)
        {
            l.Balls[i].Position = SimConvert.ToGodot(l.Body.Legs[i].Foot);
            l.Balls[i].Scale = Vector3.One * (l.Lit[i] > 0 ? 1.7f : 0.8f);
            ((StandardMaterial3D)l.Balls[i].MaterialOverride).AlbedoColor = Lights[l.Lit[i] > 0 ? (int)l.Was[i] : 0];
        }
        // its memory is in its own idea of where it is: drawn round where it truly is
        GroundMemory known = l.Unit.Ground;
        Vec3 me = l.Unit.Estimator!.Position, off = l.Body.Position - me;
        for (int k = 0; k < Across * Across; k++)
        {
            double x = (Math.Floor(me.X / GroundMemory.Cell) + k % Across - Across / 2 + 0.5) * GroundMemory.Cell;
            double y = (Math.Floor(me.Y / GroundMemory.Cell) + k / Across - Across / 2 + 0.5) * GroundMemory.Cell;
            double? felt = known.Touch(x, y, l.World.Time), z = felt ?? known.Height(x, y, l.World.Time);
            bool shown = _plates && z is not null && Math.Abs(y + off.Y) < Half;
            l.Plates.SetInstanceTransform(k, new Transform3D(shown ? Basis.Identity : Basis.FromScale(Vector3.One * 0.0001f), shown ? SimConvert.ToGodot(new Vec3(x, y, z!.Value) + off) + new Vector3(0, 0.004f, 0) : Vector3.Zero));
            l.Plates.SetInstanceColor(k, felt is not null ? new Color(0.2f, 0.75f, 0.3f) : new Color(0.5f, 0.52f, 0.55f));
        }
    }
}
