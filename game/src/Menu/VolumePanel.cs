using System;
using Godot;
using LeftBelow.Game.Audio;
using LeftBelow.Game.Lang;
using LeftBelow.Game.Terminal;

namespace LeftBelow.Game.Menu;

/// <summary>The three volumes: a bar each to drag, click or turn the wheel over. Heard at once, saved when let go.</summary>
public partial class VolumePanel : VBoxContainer
{
    public VolumePanel() : this(null, null) { }

    public VolumePanel(AudioLevels? levels, SoundBank? sounds)
    {
        AddThemeConstantOverride("separation", 8);
        if (levels is null) return;
        foreach (AudioLevels.Group g in Enum.GetValues<AudioLevels.Group>())
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 10);
            Label name = TerminalStyle.Text(g.ToString().ToUpperInvariant(), TerminalStyle.Type.Label, TerminalStyle.Muted);
            name.CustomMinimumSize = new Vector2(64, 0);
            Label value = TerminalStyle.Text("", TerminalStyle.Type.Control, TerminalStyle.Ink);
            value.CustomMinimumSize = new Vector2(48, 0);
            value.HorizontalAlignment = HorizontalAlignment.Right;
            var bar = new LevelBar { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter };
            void Read()
            {
                bar.Value = levels[g];
                value.Text = levels[g] <= 0 ? "off" : $"{levels[g] * 100:F0} %";
            }
            bar.Moved += v => { levels[g] = v; Read(); };
            bar.Released += () =>
            {
                levels.Save();
                if (g != AudioLevels.Group.Music) sounds?.Play("ui_confirm"); // the music plays anyway
            };
            Read();
            row.AddChild(name);
            row.AddChild(bar);
            row.AddChild(value);
            AddChild(row);
        }
    }
}

/// <summary>A <see cref="DashBar"/> that can be set with the mouse, in steps of 5 %.</summary>
public partial class LevelBar : DashBar
{
    public event Action<double>? Moved;
    public event Action? Released;
    private bool _held;

    public LevelBar()
    {
        CustomMinimumSize = new Vector2(220, 18);
        MouseDefaultCursorShape = CursorShape.PointingHand;
    }

    public override void _GuiInput(InputEvent e)
    {
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } b:
                if (b.Pressed) To(b.Position.X);
                else if (_held) Released?.Invoke();
                _held = b.Pressed;
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } w:
                Moved?.Invoke(Math.Clamp(Value + (w.ButtonIndex == MouseButton.WheelUp ? 0.05 : -0.05), 0, 1));
                Released?.Invoke();
                break;
            case InputEventMouseMotion m when _held:
                To(m.Position.X);
                break;
            default:
                return;
        }
        AcceptEvent();
    }

    private void To(float x) => Moved?.Invoke(Math.Round(Math.Clamp((x - 2) / Math.Max(1, Size.X - 4), 0, 1) * 20) / 20);
}

/// <summary>The keys that change the language. Each says its own name in its own language, whichever is on.</summary>
public static class LanguageKeys
{
    private static readonly (string Id, string Name)[] All = { (Language.English, "English"), (Language.Czech, "Čeština") };

    private static RibbonKey Key(string id, string name, Action after)
    {
        var k = new RibbonKey(name) { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        k.Pressed += () => { Language.Set(id); Language.Save(); after(); };
        return k;
    }

    /// <summary>One key: the language that is not on.</summary>
    public static Control Other()
    {
        var box = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        var keys = new RibbonKey[All.Length];
        for (int i = 0; i < All.Length; i++) box.AddChild(keys[i] = Key(All[i].Id, All[i].Name, () => { }));
        void Show() { for (int i = 0; i < All.Length; i++) keys[i].Visible = All[i].Id != Language.Now; }
        Follow(box, Show);
        return box;
    }

    /// <summary>For the settings: all of them, the one that is on lit.</summary>
    public static Control Row()
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        Label name = TerminalStyle.Text("LANGUAGE", TerminalStyle.Type.Label, TerminalStyle.Muted);
        name.CustomMinimumSize = new Vector2(64, 0);
        row.AddChild(name);
        var keys = new RibbonKey[All.Length];
        for (int i = 0; i < All.Length; i++) row.AddChild(keys[i] = Key(All[i].Id, All[i].Name, () => { }));
        void Show() { for (int i = 0; i < All.Length; i++) keys[i].Shown = All[i].Id == Language.Now ? RibbonKey.State.On : RibbonKey.State.Off; }
        Follow(row, Show);
        return row;
    }

    /// <summary>Now, and whenever the language changes, from here or from elsewhere.</summary>
    private static void Follow(Control c, Action show)
    {
        show();
        c.TreeEntered += () => Language.Changed += show;
        c.TreeExited += () => Language.Changed -= show;
    }
}

/// <summary>The settings over the main menu. Esc or S closes them; no key gets through to the menu behind.</summary>
public partial class SettingsMenu : Control
{
    private readonly AudioLevels? _levels;
    private readonly SoundBank? _sounds;

    public SettingsMenu() : this(null, null) { }

    public SettingsMenu(AudioLevels? levels, SoundBank? sounds) => (_levels, _sounds) = (levels, sounds);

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
        var panel = new TerminalPanel("Settings") { CustomMinimumSize = new Vector2(460, 0) };
        center.AddChild(panel);
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 14);
        panel.Content.AddChild(v);
        v.AddChild(new VolumePanel(_levels, _sounds));
        v.AddChild(LanguageKeys.Row());
        var back = new MainButton("Back ▸");
        back.Pressed += QueueFree;
        v.AddChild(back);
        v.AddChild(TerminalStyle.Text("> Drag or wheel · Esc back", TerminalStyle.Type.Control, TerminalStyle.Muted));
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey key) return;
        if (key is { Pressed: true, Echo: false, Keycode: Key.Escape or Key.S }) QueueFree();
        GetViewport().SetInputAsHandled();
    }
}
