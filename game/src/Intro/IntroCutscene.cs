using Godot;
using LeftBelow.Game.Audio;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Play;

namespace LeftBelow.Game.Intro;

/// <summary>
/// The opening cutscene (scenes/Intro.tscn): the operator looks out of the APC's hatch, watches the
/// chosen units (<see cref="IntroTeam"/>) through binoculars as they go in at the wrecked bunker door, drops back inside and the screen fills the view, which becomes the terminal.
/// Everything that moves is keyed in the AnimationPlayer's "intro" animation, so it can be retimed in the editor;
/// sounds are method-track keys that call <see cref="Cue"/>. Any key skips. See docs/TWEAKING.md.
/// </summary>
public partial class IntroCutscene : Node3D
{
    /// <summary>Volume of the outside ambience while the hatch is open / shut [dB].</summary>
    [Export] public float OutsideDb = -6, MuffledDb = -22;

    /// <summary>Made by Main; null when the scene is run on its own (F6 in the editor): then it is silent.</summary>
    public SoundBank? Sounds { get; set; }
    /// <summary>Who goes in (null when the scene is run on its own: a few units to look at).</summary>
    public PlaySetup? Setup { get; set; }

    /// <summary>What the bunker is called ("" when nobody told).</summary>
    public string Place { get; set; } = "";

    /// <summary>The binoculars: 0 down, 1 at the eyes; dark in between (keyed in the animation).</summary>
    [Export(PropertyHint.Range, "0,1,0.01")] public float Glasses { get; set; }
    /// <summary>Narrowest view through them [deg]; wider while the units are far apart.</summary>
    [Export] public float GlassesFov { get; set; } = 3;

    /// <summary>How long the grate takes to shut behind the last unit [s].</summary>
    [Export] public float GrateTime { get; set; } = 1.1f;

    /// <summary>The cutscene ended or was skipped.</summary>
    public event System.Action? Finished;

    private bool _done;

    public override void _Ready()
    {
        if (Engine.IsEditorHint()) return;
        var player = GetNode<AnimationPlayer>("AnimationPlayer");
        player.AnimationFinished += _ => End();
        _player = player;
        _camera = GetNode<Camera3D>("Camera");
        _lens = GetNode<Camera3D>("Binoculars");
        _mask = GetNode<ColorRect>("Overlay/BinocularMask");
        _blink = GetNode<ColorRect>("Overlay/Blink");
        _team = GetNode<IntroTeam>("Team");
        _team.Sounds = Sounds;
        PlaySetup setup = Setup ?? PlaySetup.Default().With(new[] { new Crew(UnitKind.Quadruped, Pack.Of("radar", "turret")), new Crew(UnitKind.Tracks, Pack.Of("arm", "charge:3", "siren")), new Crew(UnitKind.Hopper, Pack.Empty) });
        _team.Send(setup);
        Build(setup);
        var text = GetNode<Label3D>("APC/Screen/ScreenText");
        text.Text = ScreenText(setup);
        text.Font = Terminal.TerminalStyle.Mono;
        if (GetNodeOrNull<ApcFittings>("APC/Fittings") is { } fittings)
        {
            var codes = new System.Collections.Generic.List<string>();
            foreach (Crew c in setup.Team) codes.Add(c.Unit.Code);
            fittings.Codes = codes;
            fittings.Rebuild();
        }
        Sounds?.StartLoop("engine_idle_loop", -14);
        Sounds?.StartLoop("rain_loop", MuffledDb);
        foreach (var (at, db) in new[] { (2.5, -12f), (13.0, -8f), (24.0, -14f) })
            GetTree().CreateTimer(at).Timeout += () => { if (IsInstanceValid(this) && IsInsideTree()) Sounds?.Play("thunder", db); };
        Sounds?.StartLoop("wind_loop", MuffledDb);
        player.Play("intro");
    }

    /// <summary>The bunker they go into: its front, trees and weather all come from its seed, so it looks the same every time.</summary>
    private void Build(PlaySetup setup)
    {
        Entrance look = Entrance.Of(setup.Seed);
        _front = GetNode<BunkerFront>("Bunker");
        _front.Place = Place;
        _front.Seed = setup.Seed;
        _front.Shut = 0;
        var trees = GetNode<DeadTrees>("DeadTrees");
        trees.Count = 24 + Mathf.PosMod(setup.Seed * 13, 45);
        trees.Seed = setup.Seed;
        Color air = look.Air switch { 1 => new Color(0.90f, 1.0f, 1.12f), 2 => new Color(0.93f, 1.05f, 0.90f), 3 => new Color(1.13f, 0.98f, 0.84f), _ => Colors.White };
        var world = GetNode<WorldEnvironment>("WorldEnvironment");
        world.Environment = Tinted(world.Environment);
        _lens.Environment = Tinted(_lens.Environment);

        Godot.Environment Tinted(Godot.Environment of)
        {
            var e = (Godot.Environment)of.Duplicate();
            e.BackgroundColor *= air;
            e.FogLightColor *= air;
            e.AmbientLightColor *= air;
            e.FogDensity *= (float)look.Haze;
            return e;
        }
    }

    private BunkerFront _front = null!;
    private bool _shutting;
    private AnimationPlayer? _player;
    private Camera3D _camera = null!, _lens = null!;
    private ColorRect _mask = null!, _blink = null!;
    private IntroTeam _team = null!;
    private Vector3? _aim;
    private float _fov;

    private static string ScreenText(PlaySetup setup)
    {
        var codes = new System.Collections.Generic.List<string>();
        foreach (Crew c in setup.Team) codes.Add(c.Unit.Code);
        return $"LEFT BELOW FT-2 - {(codes.Count == 1 ? "UNIT" : "UNITS")}\n> {string.Join("  ", codes)}\n> LINK UP   -61 dBm\n> AWAITING FIRST FRAME_";
    }

    public override void _Process(double delta)
    {
        if (_player is null || _done) return;
        double t = _player.CurrentAnimationPosition;
        _team.Follow(t);
        // the crew pulls the grate shut behind them and locks it
        if (_shutting || _team.Past(-_front.Position.Z + 0.35))
        {
            if (!_shutting) Sounds?.Play("door_creak", -4, _front, _front.GlobalPosition);
            _shutting = true;
            float shut = Mathf.Min(1, _front.Shut + (float)delta / GrateTime);
            if (shut >= 1 && _front.Shut < 1) Sounds?.Play("dock_lock", 0, _front, _front.GlobalPosition);
            _front.Shut = shut;
        }
        bool up = Glasses > 0.5f;
        _mask.Visible = up;
        _blink.Color = new Color(0, 0, 0, Mathf.SmoothStep(0, 1, 1 - Mathf.Abs(2 * Glasses - 1)));
        // the look follows the units, unhurried and not quite steady
        var (at, spread) = _team.Focus();
        _lens.GlobalPosition = _camera.GlobalPosition;
        float k = _aim is null ? 1 : 1 - Mathf.Exp(-1.5f * (float)delta);
        _aim = _aim is { } was ? was.Lerp(at, k) : at;
        float fov = Mathf.Clamp(Mathf.RadToDeg(2 * Mathf.Atan(0.5f * spread * 1.6f / _aim.Value.DistanceTo(_lens.GlobalPosition))), GlassesFov, 24);
        _fov = Mathf.Lerp(_fov, fov, _fov == 0 ? 1 : k);
        _lens.Fov = _fov;
        var hand = new Vector3(Mathf.Sin((float)t * 1.1f) + 0.4f * Mathf.Sin((float)t * 2.7f), Mathf.Sin((float)t * 1.7f + 1), 0) * 0.03f;
        _lens.LookAt(_aim.Value + hand);
        if (up != _lens.Current) (up ? _lens : _camera).MakeCurrent();
    }

    /// <summary>Called from the animation's method track: plays a sound cue (see SoundBank.Cues).</summary>
    public void Cue(string cue) => Sounds?.Play(cue);

    /// <summary>Called from the method track when the hatch opens / closes: the rain gets loud / muffled.</summary>
    public void Outside(bool open)
    {
        Sounds?.FadeLoop("rain_loop", open ? OutsideDb : MuffledDb, 0.6);
        Sounds?.FadeLoop("wind_loop", open ? OutsideDb - 4 : MuffledDb, 0.6);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false } or InputEventMouseButton { Pressed: true }) End();
    }

    private void End()
    {
        if (_done) return;
        _done = true;
        Sounds?.StopAllLoops();
        Finished?.Invoke();
    }
}
