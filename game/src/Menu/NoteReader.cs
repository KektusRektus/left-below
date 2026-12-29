using System;
using System.Collections.Generic;
using Godot;
using LeftBelow.Game.Audio;
using LeftBelow.Game.Lang;
using LeftBelow.Game.Terminal;
using LeftBelow.Sim.Play;

namespace LeftBelow.Game.Menu;

/// <summary>What was read of what the dead wrote: the list on the left, one of them on the right. Opened by itself when a unit has
/// scanned a new one, and from the pause menu and the depot for the older ones. The depot's handbook is read in it too (<see cref="Book"/>).</summary>
public partial class NoteReader : Control
{
    /// <summary>The operator closed it.</summary>
    public event Action? Left;
    /// <summary>In the order they were read (<see cref="Note.Id"/>); the last is shown first.</summary>
    public IReadOnlyList<string> Read { get; init; } = Array.Empty<string>();
    /// <summary>Whose figures the last page of all asks for.</summary>
    public Career? Career { get; init; }
    /// <summary>The handbook's chapters, instead of notes.</summary>
    public IReadOnlyList<Chapter>? Book { get; init; }
    public SoundBank? Sounds { get; init; }

    /// <summary>What is on one page; the handbook's title is in the player's language already.</summary>
    private sealed record Sheet(string Title, string By, string Text);
    private readonly List<Sheet> _notes = new();
    private readonly List<RibbonKey> _keys = new();
    private int _at;
    private Label _form = null!, _by = null!, _text = null!;
    private ScrollContainer _list = null!, _page = null!;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        bool czech = Language.Now == Language.Czech;
        foreach (string id in Read) if (NoteBook.Find(id) is { } n) _notes.Add(new(n.Form, n.By, n.Text(czech, Career)));
        // (the last one is on top of the list: a book is put in from its end)
        if (Book is { } book) for (int i = book.Count - 1; i >= 0; i--) _notes.Add(new(book[i].Title(czech), "", book[i].Text(czech).Replace("\n- ", "\n\n— ")));
        var shade = new ColorRect { Color = TerminalStyle.Bg with { A = 0.86f }, MouseFilter = MouseFilterEnum.Ignore };
        shade.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(shade);
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(center);
        var panel = new TerminalPanel(Book is null ? "Notes" : "Handbook") { CustomMinimumSize = new Vector2(Book is null ? 940 : 1080, 0) };
        center.AddChild(panel);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 12);
        panel.Content.AddChild(column);
        var two = new HBoxContainer { CustomMinimumSize = new Vector2(0, Book is null ? 420 : 610) };
        two.AddThemeConstantOverride("separation", 22);
        column.AddChild(two);

        _list = new ScrollContainer { CustomMinimumSize = new Vector2(290, 0), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        two.AddChild(_list);
        var rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rows.AddThemeConstantOverride("separation", 4);
        _list.AddChild(rows);
        for (int i = _notes.Count - 1; i >= 0; i--)
        {
            int k = i;
            var key = new RibbonKey(_notes[i].Title) { AutoTranslateMode = Book is null ? AutoTranslateModeEnum.Inherit : AutoTranslateModeEnum.Disabled, Alignment = HorizontalAlignment.Left, ClipText = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            key.Pressed += () => Show(k);
            rows.AddChild(key);
            _keys.Insert(0, key);
        }

        _page = new ScrollContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        two.AddChild(_page);
        var sheet = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        sheet.AddThemeConstantOverride("separation", 10);
        _page.AddChild(sheet);
        sheet.AddChild(_form = TerminalStyle.Text("", TerminalStyle.Type.Title, TerminalStyle.Acc));
        sheet.AddChild(_by = TerminalStyle.Text("", TerminalStyle.Type.Control, TerminalStyle.Muted));
        _text = TerminalStyle.Text("", TerminalStyle.Type.Body, TerminalStyle.Ink);
        _text.AddThemeFontSizeOverride("font_size", 16);
        _text.AddThemeConstantOverride("line_spacing", 6);
        _form.AutowrapMode = _text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        if (Book is not null) (_form.AutoTranslateMode, _by.Visible) = (AutoTranslateModeEnum.Disabled, false);
        _text.AutoTranslateMode = AutoTranslateModeEnum.Disabled; // (it has both languages itself)
        sheet.AddChild(_text);

        var close = new MainButton("Close ▸");
        close.Pressed += Close;
        column.AddChild(close);
        column.AddChild(TerminalStyle.Text(Book is not null ? "> ESC close · ARROWS chapter" : _notes.Count > 1 ? "> ESC close · ARROWS older, newer" : "> ESC close", TerminalStyle.Type.Control, TerminalStyle.Muted));
        if (_notes.Count > 0) Show(_notes.Count - 1);
    }

    private void Show(int i)
    {
        _at = Math.Clamp(i, 0, _notes.Count - 1);
        Sheet n = _notes[_at];
        _form.Text = n.Title;
        _by.Text = n.By;
        _text.Text = n.Text;
        _page.ScrollVertical = 0;
        for (int k = 0; k < _keys.Count; k++) _keys[k].Shown = k == _at ? RibbonKey.State.On : RibbonKey.State.Off;
        CallDeferred(MethodName.Follow);
    }

    private void Follow() { if (_at < _keys.Count) _list.EnsureControlVisible(_keys[_at]); }

    private void Close()
    {
        Left?.Invoke();
        QueueFree();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey key) return;
        GetViewport().SetInputAsHandled();
        if (!key.Pressed) return;
        switch (key.Keycode)
        {
            case Key.Escape or Key.Enter or Key.KpEnter when !key.Echo: Close(); break;
            case Key.Up when _notes.Count > 0: Sounds?.Play("ui_move"); Show(_at + 1); break;
            case Key.Down when _notes.Count > 0: Sounds?.Play("ui_move"); Show(_at - 1); break;
        }
    }
}
