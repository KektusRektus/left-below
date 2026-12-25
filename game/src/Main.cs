using Godot;
using Saltopto.Game.Audio;
using Saltopto.Game.Editor;
using Saltopto.Game.Intro;
using Saltopto.Game.Menu;
using Saltopto.Game.Terminal;
using Saltopto.Sim.Design;
using Saltopto.Sim.Play;

namespace Saltopto.Game;

/// <summary>
/// The game's flow: main menu → intro cutscene → field terminal (Esc goes back to the menu). Owns the sound bank and
/// hands it and the chosen <see cref="PlaySetup"/> to each screen explicitly; one screen exists at a time.
/// Command line (after <c>--</c>): <c>--play</c> skips straight to the terminal, <c>--intro</c> starts at the
/// cutscene, <c>--shot=path.png [--shot-at=6]</c> saves a screenshot and quits (implies --play unless --intro or
/// --menu is given), <c>--editor [--design=file.json or a template's name] [--edit=step or page]</c> opens the robot
/// editor, <c>--designs=folder</c> keeps its designs elsewhere, <c>--debug</c> / <c>--laser</c> are read by the terminal.
/// </summary>
public partial class Main : Node
{
    private const string IntroScene = "res://scenes/Intro.tscn";

    private SoundBank _sounds = null!;
    private MusicDirector _music = null!;
    private AudioLevels _levels = null!;
    private PlaySetup _setup = PlaySetup.Default(7);
    private Node? _screen;
    private string? _shotPath;
    private double _shotAt = 6, _clock;

    public override void _Ready()
    {
        GD.Print($"Saltopto boot OK (sim: {typeof(Saltopto.Sim.Numerics.Rng).Assembly.GetName().Name}, " +
                 $"base: {typeof(Saltopto.Base.AssemblyMarker).Assembly.GetName().Name})");
        _sounds = new SoundBank { Name = "Sounds" };
        AddChild(_sounds);
        _music = new MusicDirector { Name = "Music" };
        AddChild(_music);

        string start = "menu", edit = "";
        bool explicitStart = false;
        foreach (string a in OS.GetCmdlineUserArgs())
        {
            if (a is "--play" or "--intro" or "--menu" or "--editor" or "--depot" or "--career-run") { start = a[2..]; explicitStart = true; }
            else if (a.StartsWith("--shot=")) _shotPath = a["--shot=".Length..];
            else if (a.StartsWith("--press=")) // presses keys at these seconds, as in --press=K@6,K@6.3,Key9@8 (smoke runs)
                At(a["--press=".Length..], k =>
                {
                    Key key = System.Enum.Parse<Key>(k);
                    foreach (bool down in new[] { true, false }) Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down });
                });
            else if (a.StartsWith("--click=")) // clicks at window pixels, as in --click=700:400@3
                At(a["--click=".Length..], p =>
                {
                    var at = new Vector2(p.Split(':')[0].ToFloat(), p.Split(':')[1].ToFloat());
                    foreach (bool down in new[] { true, false }) Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = at, GlobalPosition = at, Pressed = down });
                });
            else if (a.StartsWith("--settings=")) AudioLevels.Path = a["--settings=".Length..];
            else if (a.StartsWith("--career=")) CareerFile.Path = a["--career=".Length..];
            else if (a.StartsWith("--designs=")) DesignStore.Folder = a["--designs=".Length..];
            else if (a.StartsWith("--edit=")) edit = a["--edit=".Length..];
            else if (a.StartsWith("--design=")) LoadDesign(a["--design=".Length..]);
            else if (a == "--walker") _setup = _setup with { Unit = UnitKind.Quadruped }; // straight in with the walker
            else if (a.StartsWith("--unit=")) // --unit=tracks
                foreach (UnitKind u in UnitKind.All) { if (u.Name.Equals(a["--unit=".Length..], System.StringComparison.OrdinalIgnoreCase)) _setup = _setup with { Unit = u }; }
            else if (a.StartsWith("--pack=")) _setup = _setup with { Pack = Pack.Of(a["--pack=".Length..].Split(',')) }; // --pack=arm,charge:3
            else if (a.StartsWith("--mates=")) // --mates=walker,tracks+arm+charge:2
            {
                var mates = new System.Collections.Generic.List<Crew>();
                foreach (string m in a["--mates=".Length..].Split(','))
                {
                    string[] w = m.Split('+');
                    if (System.Array.Find(UnitKind.All, u => u.Name.Equals(w[0], System.StringComparison.OrdinalIgnoreCase)) is { } unit) mates.Add(new Crew(unit, Pack.Of(w[1..])));
                }
                _setup = _setup with { Mates = mates };
            }
            else if (a.StartsWith("--seed=")) _setup = _setup with { Seed = int.Parse(a["--seed=".Length..]) }; // which bunker
            else if (a.StartsWith("--levels=")) _setup = _setup with { Floors = int.Parse(a["--levels=".Length..]), Return = true };
            else if (a.StartsWith("--job=")) _setup = _setup with { Kind = System.Enum.Parse<Saltopto.Sim.Missions.JobKind>(a["--job=".Length..], true), Return = true }; // --job=power
            else if (a.StartsWith("--perf=")) { Debug.Perf.File = a["--perf=".Length..]; System.IO.File.Delete(Debug.Perf.File); }
            else if (a.StartsWith("--shot-at=")) _shotAt = double.Parse(a["--shot-at=".Length..], System.Globalization.CultureInfo.InvariantCulture);
        }
        if (_shotPath != null && !explicitStart) start = "play";
        // the clean-up of memory works beside the game instead of stopping it, where it can
        System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
        _levels = new AudioLevels();
        switch (start)
        {
            case "play": ShowTerminal(); break;
            case "intro": ShowIntro(); break;
            case "editor": ShowEditor(edit); break;
            case "depot": OpenDepot(); break;
            case "career-run": OpenDepot(); (_screen as Depot)?.DeployNow(); break; // smoke runs
            default: ShowMenu(); break;
        }
    }

    /// <summary>"what@seconds,what@seconds": does each at its time.</summary>
    private void At(string list, System.Action<string> act)
    {
        foreach (string item in list.Split(','))
        {
            string[] w = item.Split('@');
            GetTree().CreateTimer(double.Parse(w[1], System.Globalization.CultureInfo.InvariantCulture)).Timeout += () => act(w[0]);
        }
    }

    private void Show(Node screen)
    {
        if (_screen is not null)
        {
            RemoveChild(_screen);
            _screen.QueueFree();
        }
        _screen = screen;
        AddChild(screen);
    }

    private void ShowMenu()
    {
        _music.Play(MusicDirector.Menu);
        var menu = new MainMenu(_setup, _sounds, _levels);
        menu.Deploy += s =>
        {
            _setup = s;
            CallDeferred(MethodName.ShowIntro);
        };
        menu.OpenDepot += () => CallDeferred(MethodName.OpenDepot);
        menu.OpenEditor += () => CallDeferred(MethodName.OpenEditor);
        Show(menu);
    }

    private Job? _job;
    private Settlement? _bill;

    /// <summary>The career's depot; the last run's bill is shown once.</summary>
    private void OpenDepot()
    {
        _music.Play(MusicDirector.Menu);
        Career career = CareerFile.Load() ?? new Career { Seed = (int)(GD.Randi() % 100000) }.Christened();
        CareerFile.Save(career);
        var depot = new Depot(career, _sounds, _bill);
        _bill = null;
        depot.Leave += () => CallDeferred(MethodName.ShowMenu);
        depot.Deploy += job =>
        {
            _job = job;
            CallDeferred(career.Runs == 0 ? MethodName.ShowIntro : MethodName.ShowTerminal);
        };
        Show(depot);
    }

    /// <summary>A career run is over, or the operator walked away from it.</summary>
    private void Settle(TerminalView terminal)
    {
        if (_job is not { } job || CareerFile.Load() is not { } career) return;
        terminal.KeepSurveys(f => CareerFile.Survey(career.Seed, job.Contract.Place.Id, f));
        (Career next, _bill) = career.Settle(job.Contract, terminal.Run, job.Used, terminal.Mapped);
        CareerFile.Save(next);
        _job = null;
        _music.FadeOut(0.8);
        CallDeferred(MethodName.OpenDepot);
    }

    private RobotDesign _design = DesignTemplates.Rover;

    /// <summary>A template's name or a file; with --play that unit goes straight in.</summary>
    private void LoadDesign(string what)
    {
        RobotDesign? d = null;
        foreach (RobotDesign t in DesignTemplates.All) if (t.Name.Equals(what, System.StringComparison.OrdinalIgnoreCase)) d = t;
        d ??= DesignFile.Read(FileAccess.GetFileAsString(what), out _);
        if (d is null) { GD.PushError($"no design: {what}"); return; }
        _design = d;
        if (DesignBuilder.Build(d).Kind is { } unit) _setup = _setup with { Unit = unit };
    }

    private void OpenEditor() => ShowEditor("");

    private void ShowEditor(string demo)
    {
        _music.Play(MusicDirector.Editor);
        var editor = new RobotEditor(_design, _sounds);
        editor.Left += unit =>
        {
            if (unit is not null) _setup = _setup with { Unit = unit };
            CallDeferred(MethodName.ShowMenu);
        };
        Show(editor);
        if (demo.Length > 0) editor.Demo(demo);
    }

    private void ShowIntro()
    {
        if (GD.Load<PackedScene>(IntroScene)?.Instantiate() is not IntroCutscene intro)
        {
            ShowTerminal();
            return;
        }
        intro.Sounds = _sounds;
        intro.Setup = _job?.Setup ?? _setup;
        intro.Place = _job?.Contract.Site ?? "";
        _music.Play(MusicDirector.Intro, loop: false, fade: 0.8);
        intro.Finished += () => CallDeferred(MethodName.ShowTerminal);
        Show(intro);
    }

    private void ShowTerminal()
    {
        // the ambience starts as the terminal fills the window (the intro track fades out under it)
        _music.StartAmbience();
        bool career = _job is not null;
        System.Func<int, string>? survey = _job is { } j && CareerFile.Load() is { } c ? f => CareerFile.Survey(c.Seed, j.Contract.Place.Id, f) : null;
        var terminal = new TerminalView { Setup = _job?.Setup ?? _setup, Survey = survey, Career = career, Music = _music, Sounds = _sounds, Levels = _levels };
        terminal.QuitToMenu += () =>
        {
            if (career) { Settle(terminal); return; }
            _music.FadeOut(0.8);
            CallDeferred(MethodName.ShowMenu);
        };
        Show(terminal);
    }

    public override void _Process(double delta)
    {
        _clock += delta;
        Debug.Perf.Frame(_clock);
        if (_shotPath is null || _clock < _shotAt) return;
        GetViewport().GetTexture().GetImage().SavePng(_shotPath);
        GD.Print("screenshot saved: " + _shotPath);
        _shotPath = null;
        GetTree().Quit();
    }
}
