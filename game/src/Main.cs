using System.Linq;
using Godot;
using LeftBelow.Game.Audio;
using LeftBelow.Game.Editor;
using LeftBelow.Game.Intro;
using LeftBelow.Game.Lang;
using LeftBelow.Game.Menu;
using LeftBelow.Game.Terminal;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Play;

namespace LeftBelow.Game;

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
    private string? _lang, _untranslated, _film;
    private PlaySetup _setup = PlaySetup.Default(7) with { Pack = MainMenu.Usual };
    private Node? _screen;
    private string? _shotPath;
    private double _shotAt = 6, _clock;

    public override void _Ready()
    {
        GD.Print($"Left Below boot OK (sim: {typeof(LeftBelow.Sim.Numerics.Rng).Assembly.GetName().Name}, " +
                 $"base: {typeof(LeftBelow.Base.AssemblyMarker).Assembly.GetName().Name})");
        _sounds = new SoundBank { Name = "Sounds" };
        AddChild(_sounds);
        _music = new MusicDirector { Name = "Music" };
        AddChild(_music);

        string start = "menu", edit = "";
        bool explicitStart = false;
        int load = 0;
        bool talks = false;
        foreach (string a in OS.GetCmdlineUserArgs())
        {
            if (a is "--play" or "--intro" or "--menu" or "--editor" or "--depot" or "--career-run" or "--modules") { start = a[2..]; explicitStart = true; }
            else if (a.StartsWith("--shot=")) _shotPath = a["--shot=".Length..];
            else if (a.StartsWith("--press=")) // presses keys at these seconds, as in --press=K@6,K@6.3,Key9@8 (smoke runs)
                At(a["--press=".Length..], k =>
                {
                    Key key = System.Enum.Parse<Key>(k);
                    foreach (bool down in new[] { true, false }) Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down });
                });
            else if (a.StartsWith("--hold=")) // holds keys down from then on, as in --hold=W@9
                At(a["--hold=".Length..], k =>
                {
                    Key key = System.Enum.Parse<Key>(k);
                    Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
                });
            else if (a.StartsWith("--click=")) // clicks at window pixels, as in --click=700:400@3 (700:400:R@3 with the right button)
                At(a["--click=".Length..], p =>
                {
                    var at = new Vector2(p.Split(':')[0].ToFloat(), p.Split(':')[1].ToFloat());
                    foreach (bool down in new[] { true, false }) Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = p.EndsWith(":R") ? MouseButton.Right : MouseButton.Left, Position = at, GlobalPosition = at, Pressed = down });
                });
            else if (a.StartsWith("--drag=")) // the view turned and zoomed by hand, as in --drag=300:-40@3 (smoke runs)
                At(a["--drag=".Length..], p =>
                {
                    Vector2 at = GetViewport().GetVisibleRect().Size / 2, by = new(p.Split(':')[0].ToFloat(), p.Split(':')[1].ToFloat());
                    void Button(MouseButton b, bool down) => Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = b, Position = at, GlobalPosition = at, Pressed = down });
                    Button(MouseButton.Left, true);
                    Input.ParseInputEvent(new InputEventMouseMotion { Position = at + by, GlobalPosition = at + by, Relative = by });
                    Button(MouseButton.Left, false);
                    for (int i = 0; i < 6; i++) { Button(i < 3 ? MouseButton.WheelUp : MouseButton.WheelDown, true); Button(i < 3 ? MouseButton.WheelUp : MouseButton.WheelDown, false); }
                });
            else if (a.StartsWith("--zone=")) // Shift and drag on the plan, as in --zone=500:300:700:420@9 (after --press=F11@8)
                At(a["--zone=".Length..], p =>
                {
                    string[] v = p.Split(':');
                    Vector2 from = new(v[0].ToFloat(), v[1].ToFloat()), to = new(v[2].ToFloat(), v[3].ToFloat());
                    Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = from, GlobalPosition = from, Pressed = true, ShiftPressed = true });
                    Input.ParseInputEvent(new InputEventMouseMotion { Position = to, GlobalPosition = to, Relative = to - from, ShiftPressed = true });
                    Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = to, GlobalPosition = to, Pressed = false, ShiftPressed = true });
                });
            else if (a.StartsWith("--twist=")) At("x@" + a["--twist=".Length..], _ => (_screen as Terminal.TerminalView)?.Twist()); // the driven unit is misled at that second (smoke runs)
            else if (a.StartsWith("--line=")) // Ctrl and drag on the plan, as in --line=500:300:700:420@9; with ~ the button stays down
                At(a["--line=".Length..], p =>
                {
                    string[] v = p.TrimEnd('~').Split(':');
                    Vector2 from = new(v[0].ToFloat(), v[1].ToFloat()), to = new(v[2].ToFloat(), v[3].ToFloat());
                    Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = from, GlobalPosition = from, Pressed = true, CtrlPressed = true });
                    Input.ParseInputEvent(new InputEventMouseMotion { Position = to, GlobalPosition = to, Relative = to - from, CtrlPressed = true });
                    if (!p.EndsWith('~')) Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = to, GlobalPosition = to, Pressed = false, CtrlPressed = true });
                });
            else if (a.StartsWith("--hover=")) // the mouse rests at window pixels, as in --hover=700:400@3
                At(a["--hover=".Length..], p =>
                {
                    var at = new Vector2(p.Split(':')[0].ToFloat(), p.Split(':')[1].ToFloat());
                    Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at, Relative = new Vector2(1, 0) });
                });
            else if (a.StartsWith("--settings=")) AudioLevels.Path = a["--settings=".Length..];
            else if (a.StartsWith("--lang=")) _lang = a["--lang=".Length..];
            else if (a.StartsWith("--untranslated=")) _untranslated = a["--untranslated=".Length..]; // file: what was shown in English although another language is on
            else if (a.StartsWith("--career=")) CareerFile.Path = a["--career=".Length..];
            else if (a.StartsWith("--saves=")) SaveSlots.Folder = a["--saves=".Length..];
            else if (a.StartsWith("--load=")) { load = int.Parse(a["--load=".Length..]); start = "load"; explicitStart = true; } // straight into a save
            else if (a.StartsWith("--save=")) At(a["--save=".Length..], n => { ulong t = Time.GetTicksMsec(); GD.Print($"saved: {SaveInto(int.Parse(n)) ?? "ok"}, {Time.GetTicksMsec() - t} ms"); }); // --save=2@8: into slot 2 after 8 s (smoke runs)
            else if (a.StartsWith("--designs=")) DesignStore.Folder = a["--designs=".Length..];
            else if (a.StartsWith("--edit=")) edit = a["--edit=".Length..];
            else if (a.StartsWith("--design=")) LoadDesign(a["--design=".Length..]);
            else if (a == "--lab") { start = "lab"; explicitStart = true; } // the test lab
            else if (a == "--walker") _setup = _setup with { Unit = UnitKind.Quadruped }; // straight in with the walker
            else if (a.StartsWith("--unit=")) // --unit=tracks
                foreach (UnitKind u in UnitKind.All) { if (u.Name.Equals(a["--unit=".Length..], System.StringComparison.OrdinalIgnoreCase)) _setup = _setup with { Unit = u }; }
            else if (a.StartsWith("--pack=")) _setup = _setup with { Pack = Pack.Of(a["--pack=".Length..].Split(',')) }; // --pack=arm,charge:3
            else if (a.StartsWith("--mates=")) // --mates=walker,tracks+arm+charge:2,scout@0 (on the back of the first)
            {
                var mates = new System.Collections.Generic.List<Crew>();
                foreach (string m in a["--mates=".Length..].Split(','))
                {
                    string[] ride = m.Split('@'), w = ride[0].Split('+');
                    if (System.Array.Find(UnitKind.All, u => u.Name.Equals(w[0], System.StringComparison.OrdinalIgnoreCase)) is { } unit) mates.Add(new Crew(unit, Pack.Of(w[1..])) { On = ride.Length > 1 ? int.Parse(ride[1]) : null });
                }
                _setup = _setup with { Mates = mates };
            }
            else if (a.StartsWith("--film=")) _film = a["--film=".Length..]; // see Debug.Film
            else if (a.StartsWith("--fate=")) _setup = _setup with { Fate = System.Enum.Parse<LeftBelow.Sim.Levels.Fate>(a["--fate=".Length..], true) }; // how its garrison ended
            else if (a.StartsWith("--seed=")) _setup = _setup with { Seed = int.Parse(a["--seed=".Length..]) }; // which bunker
            else if (a == "--demo-stores") _demoStores = true; // the depot opens with its shelves
            else if (a == "--demo-mail") _demoMail = true; // the depot opens with the newest note, as after a run that brought mail
            else if (a.StartsWith("--notes=")) _setup = _setup with { Notes = a["--notes=".Length..].Split(',') }; // --notes=war-1-1,ai-2-1: these lie there
            else if (a.StartsWith("--levels=")) _setup = _setup with { Floors = int.Parse(a["--levels=".Length..]), Return = true };
            else if (a.StartsWith("--job=")) _setup = _setup with { Kind = System.Enum.Parse<LeftBelow.Sim.Missions.JobKind>(a["--job=".Length..], true), Return = true }; // --job=power
            else if (a.StartsWith("--threat=")) { talks = true; At(a["--threat=".Length..], t => _music.Pretended = System.Enum.Parse<Threat>(t)); } // the music of danger, as in --threat=Storm@20,None@45 (smoke runs)
            else if (a == "--say-music") talks = true;
            else if (a.StartsWith("--perf=")) { Debug.Perf.File = a["--perf=".Length..]; System.IO.File.Delete(Debug.Perf.File); }
            else if (a.StartsWith("--shot-at=")) _shotAt = double.Parse(a["--shot-at=".Length..], System.Globalization.CultureInfo.InvariantCulture);
        }
        if (_shotPath != null && !explicitStart) start = "play";
        // the clean-up of memory works beside the game instead of stopping it, where it can
        System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
        BringOldFiles();
        _levels = new AudioLevels();
        Language.Start(_lang, _untranslated is not null);
        _music.Talks = talks;
        switch (start)
        {
            case "play": ShowTerminal(); break;
            case "lab": ShowLab(); break;
            case "intro": ShowIntro(); break;
            case "editor": ShowEditor(edit); break;
            case "depot": OpenDepot(); break;
            case "load": if (LoadFrom(load) is { } failed) { GD.PushError($"not loaded: {failed}"); ShowMenu(); } break;
            case "career-run": OpenDepot(); (_screen as Depot)?.DeployNow(); break; // smoke runs
            case "modules": ShowModules(); break;
            default: ShowMenu(); break;
        }
    }

    /// <summary>Every help window's drawing at once (screenshots).</summary>
    private void ShowModules()
    {
        var all = new GridContainer { Columns = 5, Scale = new Vector2(0.72f, 0.72f) };
        foreach (string id in Terminal.ModuleDemo.All)
            if (Terminal.ModuleDemo.Of(id) is { } d && !id.StartsWith("spare") && id is not ("relays" or "spool" or "hands" or "cells" or "pack_s" or "pack_m" or "pack_l"))
            {
                var v = new VBoxContainer();
                v.AddChild(Terminal.TerminalStyle.Text(id, Terminal.TerminalStyle.Type.Control, Terminal.TerminalStyle.Ink));
                v.AddChild(d);
                all.AddChild(v);
            }
        Show(all);
    }

    /// <summary>Saves, career and settings from when the game had another name (not when a run brings its own files).</summary>
    private static void BringOldFiles()
    {
        if (CareerFile.Path != "user://career.json" || SaveSlots.Folder != "user://saves" || AudioLevels.Path != "user://settings.cfg" || DesignStore.Folder != "user://designs") return;
        string to = OS.GetUserDataDir();
        int n = OldFolder.Bring(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(to.TrimEnd('/', '\\'))!, OldFolder.Name), to, out string? why);
        if (n > 0) GD.Print($"{n} files copied from {OldFolder.Name}");
        if (why is not null) GD.PushWarning($"old files not copied: {why}");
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

    /// <summary>The test lab is a run of its own: the settings of the menu stay as they are.</summary>
    private PlaySetup? _lab;
    private void ShowLab()
    {
        (_job, _resumed, _lab) = (null, null, Lab.Ground);
        ShowTerminal();
        _lab = null;
    }

    private void ShowMenu()
    {
        _music.Play(Soundtrack.Menu);
        var menu = new MainMenu(_setup, _sounds, _levels);
        menu.Deploy += s =>
        {
            _setup = s;
            CallDeferred(MethodName.ShowIntro);
        };
        menu.OpenDepot += () => CallDeferred(MethodName.OpenDepot);
        menu.OpenEditor += () => CallDeferred(MethodName.OpenEditor);
        menu.OpenSaves += OpenSaves;
        menu.OpenLab += () => CallDeferred(MethodName.ShowLab);
        Show(menu);
    }

    private Job? _job;
    private bool _demoMail, _demoStores;
    private Settlement? _bill;
    private bool _allBack;

    /// <summary>The career's depot; the last run's bill is shown once.</summary>
    private void OpenDepot()
    {
        // (everybody is back and the job is done: that is worth another music, once)
        _music.Play(_allBack ? Soundtrack.Daylight : Soundtrack.Menu, then: _allBack ? Soundtrack.Menu : null);
        _allBack = false;
        Career career = CareerFile.Load() ?? CareerFile.Fresh();
        CareerFile.Save(career);
        var depot = new Depot(career, _sounds, _bill);
        _bill = null;
        if (_demoMail) depot.CallDeferred(Depot.MethodName.Read);
        if (_demoStores) depot.CallDeferred(Depot.MethodName.Shelves);
        depot.Leave += () => CallDeferred(MethodName.ShowMenu);
        depot.OpenSaves += OpenSaves;
        depot.Deploy += job =>
        {
            _job = job;
            // (a new operator sees it, whether the course comes first or a real job; no more once the course is done or somebody was below)
            bool first = career.Runs == 0 && (!career.Trained || job.Contract.Kind != Sim.Missions.JobKind.Training);
            CallDeferred(first ? MethodName.ShowIntro : MethodName.ShowTerminal);
        };
        Show(depot);
    }

    /// <summary>A career run is over, or the operator walked away from it.</summary>
    private void Settle(TerminalView terminal)
    {
        if (_job is not { } job || CareerFile.Load() is not { } career) return;
        if (job.Contract.Place.Id >= 0) terminal.KeepSurveys(f => CareerFile.Survey(career.Seed, job.Contract.Place.Id, f));
        (Career next, _bill) = career.Settle(job.Contract, terminal.Run, job.Used, terminal.Mapped);
        CareerFile.Save(next);
        _job = null;
        _allBack = terminal.Run.GoalMet && terminal.Run.Team.All(u => u.Out);
        _music.FadeOut(0.8);
        CallDeferred(MethodName.OpenDepot);
    }

    // ---------------------------------------------------------------- saves (docs/SAVES.md)

    private Debug.ResumedRun? _resumed;
    private const string JobPart = "job.json";
    /// <summary>Which contract of the career's offers the run is for, and which of its units went.</summary>
    private sealed record JobNote(int Place, int[] Used);

    /// <summary>The slots over the screen there is.</summary>
    private void OpenSaves()
    {
        if (_screen is null) return;
        _sounds.Play("ui_move");
        _screen.AddChild(new SlotsMenu
        {
            Name = "Slots", Sounds = _sounds, Save = _screen is MainMenu ? null : SaveInto, Load = LoadFrom,
            Costs = note => _screen is TerminalView { Run.Result: Sim.Missions.MissionResult.Running } ? "Ends the current run without saving"
                : note.Career && FileAccess.FileExists(CareerFile.Path) ? "Replaces the current career" : null,
            // (not in the middle of a run that belongs to it)
            Current = _screen is not TerminalView && CareerFile.Load() is { } c ? CareerLine(c) : null, Renew = StartOver,
        });
    }

    private static string CareerLine(Career c) => $"runs {c.Runs} · scrap {c.Scrap:F0}";
    private static string Now => System.DateTime.Now.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A new career in place of the one in a slot, or of the one being played (<see cref="SlotsMenu.Playing"/>), which then opens.
    /// Null when it worked, else why not.</summary>
    private string? StartOver(int slot)
    {
        if (slot != SlotsMenu.Playing)
        {
            Career fresh = CareerFile.Fresh();
            var parts = new System.Collections.Generic.Dictionary<string, byte[]>();
            CareerFile.Collect(fresh, parts);
            return SaveSlots.Write(slot, new SaveNote(Now, "DEPOT", CareerLine(fresh), Run: false, Career: true), parts);
        }
        CareerFile.StartOver();
        (_job, _resumed, _bill) = (null, null, null);
        CallDeferred(MethodName.OpenDepot);
        return null;
    }

    /// <summary>What is on the screen goes into a slot. Null when it worked, else why not.</summary>
    private string? SaveInto(int slot)
    {
        var parts = new System.Collections.Generic.Dictionary<string, byte[]>();
        string when = Now;
        if (_screen is Depot depot)
        {
            CareerFile.Collect(depot.Career, parts);
            return SaveSlots.Write(slot, new SaveNote(when, "DEPOT", CareerLine(depot.Career), Run: false, Career: true), parts);
        }
        if (_screen is not TerminalView terminal) return "Nothing to save";
        if (terminal.Run.Result != Sim.Missions.MissionResult.Running) return "Run is over";
        terminal.Save(parts);
        if (_job is { } job)
        {
            if (CareerFile.Load() is not { } career) return "Career file missing";
            CareerFile.Collect(career, parts);
            parts[JobPart] = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new JobNote(job.Contract.Place.Id, job.Used));
        }
        Expedition run = terminal.Run;
        int deep = 0, up = 0;
        double t = run.At(0).World.Time;
        foreach (TeamUnit u in run.Team) if (!u.Out && !u.Lost) { up++; deep = System.Math.Max(deep, u.Site.Floor); }
        string detail = $"{(run.Floors > 1 ? $"level {deep + 1} · " : "")}{up} of {run.Team.Count} unit{(run.Team.Count > 1 ? "s" : "")} up · {(int)t / 60:00}:{(int)t % 60:00}";
        return SaveSlots.Write(slot, new SaveNote(when, _job?.Contract.Site.ToUpperInvariant() ?? $"QUICK RUN · SEED {run.Setup.Seed}", detail, Run: true, Career: _job is not null), parts);
    }

    /// <summary>Goes on from a slot. Everything is read before anything that is there now is touched. Null when it worked, else why not.</summary>
    private string? LoadFrom(int slot)
    {
        if (SaveSlots.Read(slot) is not { } save) return "Save unreadable";
        var parts = save.Parts;
        Career? career = CareerFile.In(parts);
        if (career is null && save.Note.Career) return "Career data damaged";
        Debug.ResumedRun? run = null;
        Job? job = null;
        if (Debug.LevelDebugView.HasRun(parts))
        {
            run = Debug.LevelDebugView.Read(parts, DesignStore.Kinds(), out string? why);
            if (run is null) return $"Run not restored: {why}";
            if (parts.TryGetValue(JobPart, out byte[]? text))
            {
                JobNote? note = null;
                try { note = System.Text.Json.JsonSerializer.Deserialize<JobNote>(text); } catch (System.Text.Json.JsonException) { }
                if (note is not null && career is not null)
                    foreach (Contract c in new System.Collections.Generic.List<Contract>(career.Offers()) { career.Course() }) if (c.Place.Id == note.Place) job = new Job(c, run.Run.Setup, note.Used);
                if (job is null) return "Run not restored: contract not found";
            }
        }
        else if (career is null) return "Save is empty";
        if (career is not null) CareerFile.Restore(career, parts);
        (_job, _resumed, _bill) = (job, run, null);
        if (run is null) { CallDeferred(MethodName.OpenDepot); return null; }
        if (job is null) _setup = run.Run.Setup;
        CallDeferred(MethodName.ShowTerminal);
        return null;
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
        _music.Play(Soundtrack.Hands);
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
            GD.PushError("no opening scene");
            ShowTerminal();
            return;
        }
        intro.Sounds = _sounds;
        intro.Setup = _job?.Setup ?? _setup;
        intro.Place = _job?.Contract.Site ?? "";
        _music.BeginRun(first: true); // (the first piece of the run is under it already)
        intro.Finished += () => CallDeferred(MethodName.ShowTerminal);
        Show(intro);
        ulong from = Time.GetTicksMsec();
        // (the release is tried without a picture: this line tells that the scene is in it and runs)
        GetTree().CreateTimer(3).Timeout += () => { if (ReferenceEquals(_screen, intro)) GD.Print($"opening scene runs, {(Time.GetTicksMsec() - from) / 1000.0:F1} s"); };
    }

    private void ShowTerminal()
    {
        if (_screen is TerminalView) _music.FadeOut(); // (a save was loaded in the middle of a run: that one is over)
        _music.BeginRun();
        bool career = _job is not null;
        System.Func<int, string>? survey = _job is { Contract.Place.Id: >= 0 } j && CareerFile.Load() is { } c ? f => CareerFile.Survey(c.Seed, j.Contract.Place.Id, f) : null;
        var terminal = new TerminalView { Resumed = _resumed, Setup = _lab ?? _job?.Setup ?? _setup, Survey = survey, Career = career, Book = career ? CareerFile.Load() : null, Music = _music, Sounds = _sounds, Levels = _levels };
        _resumed = null;
        terminal.OpenSaves += OpenSaves;
        terminal.QuitToMenu += () =>
        {
            if (career) { Settle(terminal); return; }
            _music.FadeOut(0.8);
            CallDeferred(MethodName.ShowMenu);
        };
        Show(terminal);
        if (_film is not null) AddChild(new Debug.Film(_film, terminal.Level, _sounds));
    }

    public override void _Process(double delta)
    {
        _clock += delta;
        Debug.Perf.Frame(_clock);
        if (_shotPath is null || _clock < _shotAt) return;
        GetViewport().GetTexture().GetImage().SavePng(_shotPath);
        GD.Print("screenshot saved: " + _shotPath);
        _shotPath = null;
        if (_untranslated is not null) System.IO.File.WriteAllLines(_untranslated, Language.Unknown());
        GetTree().Quit();
    }
}
