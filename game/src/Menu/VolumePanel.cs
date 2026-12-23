using System;
using Godot;
using Saltopto.Game.Audio;
using Saltopto.Game.Terminal;

namespace Saltopto.Game.Menu;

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
        var panel = new TerminalPanel("Settings · sound") { CustomMinimumSize = new Vector2(460, 0) };
        center.AddChild(panel);
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 14);
        panel.Content.AddChild(v);
        v.AddChild(new VolumePanel(_levels, _sounds));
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
