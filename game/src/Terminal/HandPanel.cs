using Godot;
using LeftBelow.Game.Debug;
using LeftBelow.Sim.Protocol;

namespace LeftBelow.Game.Terminal;

/// <summary>
/// The arm in the operator's hands: what its camera sends, over the middle of the map, and the mouse that leads it. The pictures
/// come as fast as the link carries them; without one the last stands still. The world goes on meanwhile.
/// </summary>
public partial class HandPanel : HudPlate
{
    /// <summary>How far the hand goes for a pixel of the mouse and a notch of the wheel [m].</summary>
    private const float PerPixel = 0.00045f, PerNotch = 0.012f, Fine = 0.3f;
    private const double Stale = 0.6;

    private readonly TextureRect _view;
    private readonly Label _title, _state, _lost;
    private readonly DashBar _reach, _load;
    private readonly ImageTexture _picture = new();
    private int _seen = -1;
    private HandPacket? _shown;
    private double _rate, _last;
    private Vector2 _moved;
    private float _pushed;
    private bool _grip, _fold, _on;
    private bool _stopped;

    public HandPanel() : base(5)
    {
        Visible = false;
        Tone = TerminalStyle.WsEdit;
        MouseFilter = MouseFilterEnum.Ignore;
        _title = TerminalStyle.Text("", TerminalStyle.Type.Legend, TerminalStyle.WsEdit);
        Content.AddChild(_title);
        var frame = new Control { SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        Content.AddChild(frame);
        var dark = new ColorRect { Color = TerminalStyle.View, MouseFilter = MouseFilterEnum.Ignore };
        dark.SetAnchorsPreset(LayoutPreset.FullRect);
        frame.AddChild(dark);
        _view = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TextureFilter = TextureFilterEnum.Nearest, MouseFilter = MouseFilterEnum.Ignore,
        };
        _view.SetAnchorsPreset(LayoutPreset.FullRect);
        frame.AddChild(_view);
        _lost = TerminalStyle.Text("NO SIGNAL", TerminalStyle.Type.Title, TerminalStyle.Bad);
        _lost.SetAnchorsPreset(LayoutPreset.Center);
        (_lost.GrowHorizontal, _lost.GrowVertical) = (GrowDirection.Both, GrowDirection.Both);
        frame.AddChild(_lost);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        Content.AddChild(row);
        DashBar Bar(string name)
        {
            row.AddChild(TerminalStyle.Text(name, TerminalStyle.Type.Micro, TerminalStyle.Muted));
            var b = new DashBar { SizeFlagsVertical = SizeFlags.ShrinkCenter, CustomMinimumSize = new Vector2(130, 12) };
            row.AddChild(b);
            return b;
        }
        _reach = Bar("REACH");
        _load = Bar("EFFORT");
        _state = TerminalStyle.Text("", TerminalStyle.Type.Button, TerminalStyle.Ink);
        (_state.SizeFlagsHorizontal, _state.HorizontalAlignment) = (SizeFlags.ExpandFill, HorizontalAlignment.Right);
        row.AddChild(_state);
        Label keys = TerminalStyle.Text("Mouse: move · Wheel: in and out · Hold left button: grip · SHIFT: fine · W S A D: creep · Right button: fold", TerminalStyle.Type.Control, TerminalStyle.Muted);
        keys.HorizontalAlignment = HorizontalAlignment.Center;
        Content.AddChild(keys);
    }

    /// <summary>The mouse leads the hand (false: it is the terminal's).</summary>
    public bool On => _on;

    /// <summary>For a start with a scripted hand: the mouse stays free.</summary>
    public bool Scripted { get; set; }

    /// <summary>Every picture, while nothing else works on the simulation.</summary>
    /// <param name="stopped">Paused, or something is open over it.</param>
    public void Update(HopperDebugView h, bool stopped, double delta)
    {
        bool on = h.HandOut;
        _stopped = stopped;
        if (on != _on)
        {
            _on = on;
            (_moved, _pushed, _grip, _fold, _seen, _rate, _shown) = (Vector2.Zero, 0, false, false, -1, 0, null);
            _view.Texture = null;
            if (on) Modulate = Colors.Transparent;
        }
        Visible = on;
        Capture(on && !stopped);
        if (!on || stopped) return;
        Modulate = Modulate with { A = Mathf.MoveToward(Modulate.A, 1, (float)delta * 4) };
        if (_fold) { _fold = false; h.TakeArm(); return; }
        if (!Scripted)
        {
            float fine = Input.IsKeyPressed(Key.Shift) ? Fine : 1;
            h.LeadHand(-_moved.X * PerPixel * fine, -_moved.Y * PerPixel * fine, _pushed * PerNotch * fine, _grip);
        }
        (_moved, _pushed) = (Vector2.Zero, 0);

        double now = h.World.Time;
        if (h.HandSeen is { } got && got.Packet.Sequence != _seen)
        {
            HandPacket p = got.Packet;
            _seen = p.Sequence;
            _shown = p;
            double gap = System.Math.Max(0.01, p.Time - _last);
            _rate = _rate == 0 || gap > 1 ? 1 / gap : _rate + 0.15 * (1 / gap - _rate);
            _last = p.Time;
            var img = Image.CreateFromData(p.Width, p.Height, false, Image.Format.Rgb8, p.Rgb);
            if (_picture.GetSize() == new Vector2(p.Width, p.Height)) _picture.Update(img); else _picture.SetImage(img);
            _view.Texture = _picture;
        }
        bool late = _shown is null ? false : now - _shown.Time > Stale;
        _lost.Visible = late;
        _view.Modulate = late ? new Color(0.35f, 0.35f, 0.38f) : Colors.White;
        _title.Text = _shown is null ? "MANIPULATOR · unfolding" : $"MANIPULATOR · {(late ? 0 : _rate):F0} FPS · {h.Link.Rssi:F0} DBM";
        if (_shown is not { } s) { _state.Text = ""; return; }
        _reach.Value = s.Stretch;
        _reach.Colour = s.Stretch > 0.97 ? TerminalStyle.Bad : TerminalStyle.Acc;
        _load.Value = s.Load;
        _load.Colour = s.Load > 0.95 ? TerminalStyle.Bad : TerminalStyle.Acc;
        _state.Text = s.Stretch > 0.985 && s.Load > 0.9 ? "END OF REACH. MOVE CLOSER" : s.Holding ? "GRIPPED" : s.Touching ? "TOUCHING" : s.Grip > 0.7 ? "GRIP CLOSED" : "GRIP OPEN";
        _state.AddThemeColorOverride("font_color", s.Holding ? TerminalStyle.WsEdit : TerminalStyle.Ink);
    }

    private void Capture(bool on)
    {
        if (Scripted) return;
        var mode = on ? Input.MouseModeEnum.Captured : Input.MouseModeEnum.Visible;
        if (_captured == on) return;
        _captured = on;
        Input.MouseMode = mode;
        if (!on) _grip = false;
    }
    private bool _captured;

    public override void _ExitTree() => Capture(false);

    public override void _Input(InputEvent e)
    {
        if (!_on || _stopped || Scripted) return;
        switch (e)
        {
            case InputEventMouseMotion m: _moved += m.Relative; break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } b: _grip = b.Pressed; break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right } b: if (b.Pressed) _fold = true; break;
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp } b: if (b.Pressed) _pushed += b.Factor > 0 ? b.Factor : 1; break;
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelDown } b: if (b.Pressed) _pushed -= b.Factor > 0 ? b.Factor : 1; break;
            case InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape or Key.R }: _fold = true; break;
            default: return;
        }
        GetViewport().SetInputAsHandled();
    }
}
