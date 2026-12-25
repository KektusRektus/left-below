using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using LeftBelow.Game.Audio;
using LeftBelow.Game.Terminal;
using LeftBelow.Sim.Play;

namespace LeftBelow.Game.Menu;

/// <summary>The three files saves are kept in (docs/SAVES.md).</summary>
public static class SaveSlots
{
    public const int Count = 3;
    /// <summary>Changed with <c>--saves=folder</c> on the command line.</summary>
    public static string Folder { get; set; } = "user://saves";

    private static string PathOf(int slot) => ProjectSettings.GlobalizePath(Folder.PathJoin($"slot{slot}.save"));

    public static bool Used(int slot) => File.Exists(PathOf(slot));

    /// <summary>Null: empty, or nothing this version can read.</summary>
    public static SaveNote? Note(int slot)
    {
        try
        {
            using FileStream f = File.OpenRead(PathOf(slot));
            return SaveArchive.Peek(f);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public static (SaveNote Note, IReadOnlyDictionary<string, byte[]> Parts)? Read(int slot)
    {
        try { return SaveArchive.Read(File.ReadAllBytes(PathOf(slot))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Null when it worked, else why not. What was in the slot stays until the new save is whole.</summary>
    public static string? Write(int slot, SaveNote note, IReadOnlyDictionary<string, byte[]> parts)
    {
        try
        {
            Directory.CreateDirectory(ProjectSettings.GlobalizePath(Folder));
            string to = PathOf(slot), made = to + ".new";
            File.WriteAllBytes(made, SaveArchive.Write(note, parts));
            File.Move(made, to, overwrite: true);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return e.Message; }
    }
}

/// <summary>
/// The slots, over whatever screen they were opened from. A slot in use is written over, and what is being played given
/// up, only with a second press. Esc closes it; no key gets through to the screen behind.
/// </summary>
public partial class SlotsMenu : Control
{
    /// <summary>Saves into a slot; null when it worked, else why not. Not set: there is nothing to save here.</summary>
    public Func<int, string?>? Save { get; init; }
    /// <summary>Loads a slot; null when it worked (this screen is gone then), else why not.</summary>
    public required Func<int, string?> Load { get; init; }
    /// <summary>What is lost by loading this save; null: nothing.</summary>
    public Func<SaveNote, string?>? Costs { get; init; }
    /// <summary>Erases the career in a slot, or the one being played, and puts a new one there; null when it worked, else why not.</summary>
    public required Func<int, string?> Renew { get; init; }
    /// <summary>How far the career being played is (null: there is none, or a run of it is under way).</summary>
    public string? Current { get; init; }
    /// <summary>Stands for the career being played where a slot is asked for.</summary>
    public const int Playing = 0;
    public SoundBank? Sounds { get; init; }

    private enum Act { Save, Load, Renew }

    private VBoxContainer _rows = null!;
    private Label _said = null!;
    /// <summary>What a second press would do.</summary>
    private (int Slot, Act What)? _asked;
    private bool _working;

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
        var panel = new TerminalPanel(Save is null ? "Saves · load" : "Saves") { CustomMinimumSize = new Vector2(860, 0) };
        center.AddChild(panel);
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 12);
        panel.Content.AddChild(v);
        _rows = new VBoxContainer();
        _rows.AddThemeConstantOverride("separation", 8);
        v.AddChild(_rows);
        _said = TerminalStyle.Text("", TerminalStyle.Type.Body, TerminalStyle.MutedStrong);
        v.AddChild(_said);
        var back = new MainButton("Back ▸");
        back.Pressed += QueueFree;
        v.AddChild(back);
        v.AddChild(TerminalStyle.Text("> Esc back", TerminalStyle.Type.Control, TerminalStyle.Muted));
        List();
    }

    private void Say(string text, bool bad = false)
    {
        _said.Text = text.Length > 0 ? "> " + text : "";
        _said.AddThemeColorOverride("font_color", bad ? TerminalStyle.Bad : TerminalStyle.MutedStrong);
    }

    private void List()
    {
        foreach (Node n in _rows.GetChildren()) { _rows.RemoveChild(n); n.QueueFree(); }
        if (Current is not null)
        {
            HBoxContainer now = Row("▸", "CAREER IN PROGRESS", Current, TerminalStyle.Ink);
            Key(now, Playing, Act.Renew, "new career");
        }
        for (int i = 1; i <= SaveSlots.Count; i++)
        {
            int slot = i;
            SaveNote? note = SaveSlots.Note(slot);
            bool used = SaveSlots.Used(slot);
            HBoxContainer row = Row($"{slot}", note?.Title ?? (used ? "UNREADABLE" : "EMPTY"), note is null ? "-" : $"{note.When} · {note.Detail}", note is null ? TerminalStyle.Muted : TerminalStyle.Ink);
            if (note is { Career: true }) Key(row, slot, Act.Renew, "new career");
            if (Save is not null) Key(row, slot, Act.Save, used ? "overwrite" : "save");
            if (note is not null) Key(row, slot, Act.Load, "load save");
        }
    }

    private HBoxContainer Row(string mark, string title, string detail, Color ink)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        _rows.AddChild(row);
        row.AddChild(TerminalStyle.Text(mark, TerminalStyle.Type.Title, TerminalStyle.Acc));
        var what = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        what.AddThemeConstantOverride("separation", 2);
        row.AddChild(what);
        what.AddChild(TerminalStyle.Text(title, TerminalStyle.Type.Body, ink));
        what.AddChild(TerminalStyle.Text(detail, TerminalStyle.Type.Control, TerminalStyle.Muted));
        return row;
    }

    private void Key(Container into, int slot, Act act, string text)
    {
        bool asked = _asked == (slot, act);
        var k = new RibbonKey(asked ? "confirm" : text) { Shown = asked ? RibbonKey.State.Staged : RibbonKey.State.Off, CustomMinimumSize = new Vector2(96, 0), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        k.Pressed += () => Press(slot, act);
        into.AddChild(k);
    }

    private async void Press(int slot, Act act)
    {
        if (_working) return;
        SaveNote? note = SaveSlots.Note(slot);
        string? costs = act switch
        {
            Act.Save => SaveSlots.Used(slot) ? $"Slot {slot} will be overwritten" : null,
            Act.Renew => slot == Playing ? "Erases all progress of the career in progress" : $"Erases all progress in slot {slot}",
            _ => note is null ? null : Costs?.Invoke(note),
        };
        if (costs is not null && _asked != (slot, act))
        {
            _asked = (slot, act);
            Sounds?.Play("ui_move");
            Say($"{costs}. Press again to confirm", bad: true);
            List();
            return;
        }
        _asked = null;
        _working = true;
        Say(act == Act.Load ? "Loading" : "Saving");
        List();
        // (it takes a moment: the line above is to be seen first)
        for (int i = 0; i < 2; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        string? failed = act switch { Act.Save => Save!(slot), Act.Renew => Renew(slot), _ => Load(slot) };
        _working = false;
        Sounds?.Play(failed is null ? "ui_confirm" : "ui_deny");
        if (failed is null && (act == Act.Load || slot == Playing)) return; // (this screen is gone)
        Say(failed ?? (act == Act.Renew ? $"New career in slot {slot}. Load to play" : $"Saved to slot {slot}"), failed is not null);
        List();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey key) return;
        if (key is { Pressed: true, Echo: false, Keycode: Godot.Key.Escape } && !_working) QueueFree();
        GetViewport().SetInputAsHandled();
    }
}
