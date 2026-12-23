using System;
using System.Collections.Generic;
using Godot;
using Saltopto.Base;

namespace Saltopto.Game.Terminal;

/// <summary>
/// What is wrong now, at the top of the map, the worst first: a critical one is a solid plate that blinks, a warning a
/// frame in the warning tone, a caution a frame in the accent. Silenced ones stay, still and dimmed. While something
/// critical is on and not silenced, the map has a frame of dashes that blinks with it.
/// </summary>
public partial class AlertStrip : Control
{
    private const int Most = 4;
    private readonly HFlowContainer _row = new() { MouseFilter = MouseFilterEnum.Ignore, Alignment = FlowContainer.AlignmentMode.Center };
    private readonly (PanelContainer Plate, Label Text)[] _plates = new (PanelContainer, Label)[Most];
    private bool _frame;

    public AlertStrip()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _row.SetAnchorsPreset(LayoutPreset.TopWide);
        _row.OffsetTop = 30;
        _row.OffsetLeft = 12;
        _row.OffsetRight = -12;
        _row.AddThemeConstantOverride("h_separation", 6);
        _row.AddThemeConstantOverride("v_separation", 6);
        AddChild(_row);
        for (int i = 0; i < Most; i++)
        {
            var p = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
            Label t = TerminalStyle.Text("", TerminalStyle.Type.Button, TerminalStyle.Bad);
            p.AddChild(t);
            _row.AddChild(p);
            _plates[i] = (p, t);
        }
    }

    public void Show(IReadOnlyList<Alert> on, double clock)
    {
        bool lit = clock % 0.8 < 0.5, frame = false;
        for (int i = 0; i < Most; i++)
        {
            var (plate, text) = _plates[i];
            plate.Visible = i < on.Count;
            if (i >= on.Count) continue;
            Alert a = on[i];
            Color tone = a.Level == AlertLevel.Caution ? TerminalStyle.Acc : TerminalStyle.Bad;
            bool solid = a.Level == AlertLevel.Critical && !a.Silenced && lit;
            frame |= solid;
            text.Text = a.Silenced ? $"{a.Text} · SILENCED" : a.Text;
            text.AddThemeColorOverride("font_color", solid ? TerminalStyle.AccentInk : a.Silenced ? tone with { A = 0.6f } : tone);
            plate.AddThemeStyleboxOverride("panel", TerminalStyle.Box(solid ? tone : TerminalStyle.Panel with { A = 0.94f }, a.Silenced ? TerminalStyle.Line2 : tone, 1, 9, 4));
        }
        if (frame == _frame) return;
        _frame = frame;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (!_frame) return;
        const float thick = 3, dash = 14, step = 18; // the system's dashes, larger
        for (float x = 0; x < Size.X; x += step)
        {
            float w = Math.Min(dash, Size.X - x);
            DrawRect(new Rect2(x, 0, w, thick), TerminalStyle.Bad);
            DrawRect(new Rect2(x, Size.Y - thick, w, thick), TerminalStyle.Bad);
        }
        for (float y = 0; y < Size.Y; y += step)
        {
            float l = Math.Min(dash, Size.Y - y);
            DrawRect(new Rect2(0, y, thick, l), TerminalStyle.Bad);
            DrawRect(new Rect2(Size.X - thick, y, thick, l), TerminalStyle.Bad);
        }
    }
}
