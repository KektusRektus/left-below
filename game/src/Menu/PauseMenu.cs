using System;
using Godot;
using LeftBelow.Game.Terminal;

namespace LeftBelow.Game.Menu;

/// <summary>The pause overlay over the terminal (Esc): resume, abandon the run to the main menu, or quit.</summary>
public partial class PauseMenu : Control
{
    public event Action? Resume, Abandon, OpenSaves;
    /// <summary>Set when there is a note to read.</summary>
    public event Action? OpenNotes;
    /// <summary>Walking away settles the run: units still below are lost.</summary>
    public bool Career { get; init; }
    public LeftBelow.Game.Audio.AudioLevels? Levels { get; init; }
    public LeftBelow.Game.Audio.SoundBank? Sounds { get; init; }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        var shade = new ColorRect { Color = TerminalStyle.Bg with { A = 0.82f }, MouseFilter = MouseFilterEnum.Ignore };
        shade.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(shade);
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(center);
        var panel = new TerminalPanel("Paused · link held") { CustomMinimumSize = new Vector2(420, 0) };
        center.AddChild(panel);
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 12);
        panel.Content.AddChild(v);
        v.AddChild(TerminalStyle.Text("Unit holding position.", TerminalStyle.Type.Body, TerminalStyle.MutedStrong));
        var resume = new MainButton("Resume ▸");
        resume.Pressed += () => Resume?.Invoke();
        v.AddChild(resume);
        var saves = new RibbonKey("save · load");
        saves.Pressed += () => OpenSaves?.Invoke();
        v.AddChild(saves);
        if (OpenNotes is not null)
        {
            var notes = new RibbonKey("notes");
            notes.Pressed += () => OpenNotes?.Invoke();
            v.AddChild(notes);
        }
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        var abandon = new RibbonKey(Career ? "abandon · units below are written off" : "abandon · main menu");
        abandon.Pressed += () => Abandon?.Invoke();
        var quit = new RibbonKey("quit");
        quit.Pressed += () => GetTree().Quit();
        row.AddChild(abandon);
        row.AddChild(quit);
        v.AddChild(row);
        if (Levels is not null)
        {
            v.AddChild(TerminalStyle.Text("SOUND", TerminalStyle.Type.Micro, TerminalStyle.Muted));
            v.AddChild(new VolumePanel(Levels, Sounds));
        }
        v.AddChild(TerminalStyle.Text("> Esc resume", TerminalStyle.Type.Control, TerminalStyle.Muted));
    }
}
