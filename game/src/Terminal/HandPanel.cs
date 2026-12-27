using Godot;
using LeftBelow.Game.Debug;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Work;

namespace LeftBelow.Game.Terminal;

/// <summary>
/// The arm in the operator's hands: what its camera sends, over the middle of the map, and the mouse that leads it. The pictures
/// come as fast as the link carries them; without one the last stands still. The world goes on meanwhile.
/// </summary>
public partial class HandPanel : HudPlate
{
    /// <summary>How far the hand goes for a pixel of the mouse and a notch of the wheel [m].</summary>
    private const float PerPixel = 0.00045f, PerNotch = 0.012f, Fine = 0.3f;
    /// <summary>The blade turns by so much for a notch [rad].</summary>
    private const double PerTilt = System.Math.PI / 12;
    private const double Stale = 0.6;

    private readonly TextureRect _view;
    private readonly Label _title, _state, _lost, _step, _keysLine;
    private readonly DashBar _reach, _load, _heat;
    private readonly Label _heatName;
    private readonly HBoxContainer _tools;
    private readonly System.Collections.Generic.List<(HandTool Tool, RibbonKey Key)> _toolKeys = new();
    private readonly Marks _marks;
    private readonly ImageTexture _picture = new();
    private int _seen = -1;
    private HandPacket? _shown;
    private double _rate, _last;
    private Vector2 _moved;
    private float _pushed;
    /// <summary>Notches the blade is to be turned by, and whether it is to go from upright to level or back.</summary>
    private float _tilted;
    private bool _over;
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
        _marks = new Marks { MouseFilter = MouseFilterEnum.Ignore };
        _marks.SetAnchorsPreset(LayoutPreset.FullRect);
        frame.AddChild(_marks);
        _lost = TerminalStyle.Text("NO SIGNAL", TerminalStyle.Type.Title, TerminalStyle.Bad);
        _lost.SetAnchorsPreset(LayoutPreset.Center);
        (_lost.GrowHorizontal, _lost.GrowVertical) = (GrowDirection.Both, GrowDirection.Both);
        frame.AddChild(_lost);
        _step = TerminalStyle.Text("", TerminalStyle.Type.Button, TerminalStyle.WsEdit);
        _step.HorizontalAlignment = HorizontalAlignment.Center;
        Content.AddChild(_step);
        _tools = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
        _tools.AddThemeConstantOverride("separation", 6);
        Content.AddChild(_tools);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        Content.AddChild(row);
        Label named = null!;
        DashBar Bar(string name)
        {
            row.AddChild(named = TerminalStyle.Text(name, TerminalStyle.Type.Micro, TerminalStyle.Muted));
            var b = new DashBar { SizeFlagsVertical = SizeFlags.ShrinkCenter, CustomMinimumSize = new Vector2(96, 12) };
            row.AddChild(b);
            return b;
        }
        _reach = Bar("REACH");
        _load = Bar("EFFORT");
        _heat = Bar("HEAT");
        _heatName = named;
        _state = TerminalStyle.Text("", TerminalStyle.Type.Button, TerminalStyle.Ink);
        (_state.SizeFlagsHorizontal, _state.HorizontalAlignment) = (SizeFlags.ExpandFill, HorizontalAlignment.Right);
        row.AddChild(_state);
        _keysLine = TerminalStyle.Text("", TerminalStyle.Type.Control, TerminalStyle.Muted);
        _keysLine.HorizontalAlignment = HorizontalAlignment.Center;
        _keysLine.AutowrapMode = TextServer.AutowrapMode.WordSmart; // (no wider than the picture: beside it are the instruments)
        _keysLine.CustomMinimumSize = new Vector2(0, 34);
        Content.AddChild(_keysLine);
    }

    public static string NameOf(HandTool t) => t switch
    {
        HandTool.Gripper => "GRIPPER", HandTool.Driver => "DRIVER", HandTool.Grinder => "GRINDER", HandTool.Cutters => "CUTTERS", HandTool.Saw => "SAW", HandTool.Hammer => "HAMMER", _ => "SHEARS",
    };

    /// <summary>What the held left button does with each.</summary>
    private static string Does(HandTool t) => t switch
    {
        HandTool.Gripper => "grip", HandTool.Driver => "unscrew", HandTool.Grinder => "blade on", HandTool.Saw => "chain on", HandTool.Hammer => "hammer", _ => "cut",
    };

    private void LayOut(HopperDebugView h)
    {
        foreach (var (_, key) in _toolKeys) key.QueueFree();
        _toolKeys.Clear();
        int n = 0;
        foreach (HandTool t in h.HandTools)
        {
            var key = new RibbonKey($"{++n} {NameOf(t)}") { MouseFilter = MouseFilterEnum.Ignore };
            _tools.AddChild(key);
            _toolKeys.Add((t, key));
        }
        _tools.Visible = n > 1;
        bool hot = false;
        foreach (HandTool t in h.HandTools) hot |= t is HandTool.Grinder or HandTool.Saw;
        _heat.Visible = _heatName.Visible = hot;
        _told = null;
    }
    private HandTool? _told;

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
            _marks.Set(null, default);
            if (on) { Modulate = Colors.Transparent; LayOut(h); }
        }
        Visible = on;
        Capture(on && !stopped);
        if (!on || stopped) return;
        Modulate = Modulate with { A = Mathf.MoveToward(Modulate.A, 1, (float)delta * 4) };
        if (_fold) { _fold = false; h.TakeArm(); return; }
        if (!Scripted)
        {
            float fine = Input.IsKeyPressed(Key.Shift) ? Fine : 1;
            if (h.HandTool == HandTool.Saw)
            {
                if (_over) h.TurnBlade(null);
                if (_tilted != 0) h.TurnBlade(System.Math.Round(_tilted) * PerTilt);
            }
            h.LeadHand(-_moved.X * PerPixel * fine, -_moved.Y * PerPixel * fine, _pushed * PerNotch * fine, _grip);
        }
        (_moved, _pushed, _tilted, _over) = (Vector2.Zero, 0, 0, false);
        if (_pick != 0 && _toolKeys.Count > 1)
        {
            int at = _toolKeys.FindIndex(k => k.Tool == h.HandTool);
            h.PickTool(_toolKeys[_pick > 0 ? Mathf.Min(_pick, _toolKeys.Count) - 1 : (at + 1) % _toolKeys.Count].Tool);
        }
        _pick = 0;
        if (_told != h.HandTool)
        {
            _told = h.HandTool;
            _keysLine.Text = _toolKeys.Count > 1
                ? $"Mouse: move · Wheel: in and out · Hold left button: {Does(h.HandTool)} · {(h.HandTool == HandTool.Saw ? "Middle button: saw upright or level · CTRL + wheel: tilt saw · " : "")}1 to {_toolKeys.Count}: tool · SHIFT: fine · W S A D: creep · Right button: fold"
                : "Mouse: move · Wheel: in and out · Hold left button: grip · SHIFT: fine · W S A D: creep · Right button: fold";
        }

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
        foreach (var (t, key) in _toolKeys) key.Shown = t == h.HandTool ? RibbonKey.State.On : RibbonKey.State.Off;
        if (_shown is not { } s) { _state.Text = _step.Text = ""; return; }
        _marks.Set(late ? null : s, Shown(s));
        _step.Text = Step(s, h);
        _step.AddThemeColorOverride("font_color", s.Range != 0 || Wrong(s, h) ? TerminalStyle.Bad : TerminalStyle.WsEdit);
        _heat.Value = s.Heat;
        _heat.Colour = s.Tripped || s.Heat > 0.8 ? TerminalStyle.Bad : TerminalStyle.Acc;
        _reach.Value = s.Stretch;
        _reach.Colour = s.Stretch > 0.97 ? TerminalStyle.Bad : TerminalStyle.Acc;
        _load.Value = s.Load;
        _load.Colour = s.Load > 0.95 ? TerminalStyle.Bad : TerminalStyle.Acc;
        var now_ = (HandTool)s.Tool;
        _state.Text = s.Tripped ? "MOTOR HOT. WAIT" : s.Jammed ? "CHAIN CAUGHT ON REBAR. RELEASE" : s.Stalled ? "BLADE STUCK. PULL BACK" : s.Askew && s.Ahead < 0.05 ? "NOT SQUARE. TURN TO THE WALL" : s.Stretch > 0.985 && s.Load > 0.9 ? "END OF REACH. MOVE CLOSER" : s.Holding ? "GRIPPED"
            : now_ is HandTool.Driver or HandTool.Grinder or HandTool.Saw or HandTool.Hammer && s.Spin > 0.1 ? s.Load > 0.8 ? "TOO MUCH PRESSURE" : "RUNNING"
            : s.Touching ? "TOUCHING" : now_ == HandTool.Gripper ? s.Grip > 0.7 ? "GRIP CLOSED" : "GRIP OPEN" : "READY";
        _state.AddThemeColorOverride("font_color", s.Tripped || s.Stalled || s.Askew && s.Ahead < 0.05 ? TerminalStyle.Bad : s.Holding ? TerminalStyle.WsEdit : TerminalStyle.Ink);
    }

    /// <summary>What it is at, how far that is, and what comes next.</summary>
    private string Step(HandPacket s, HopperDebugView h)
    {
        if (s.Work == "") return " ";
        string head = $"{s.Work.ToUpperInvariant()} {s.Done}/{s.Of}";
        if (s.Next == "") return s.Of > 0 && s.Done >= s.Of ? head + " · DONE" : head;
        if (s.Range > 0) return $"{head} · {s.Next} · TOO FAR. MOVE CLOSER";
        if (s.Range < 0) return $"{head} · {s.Next} · TOO CLOSE. BACK OFF";
        if (Wrong(s, h) && Tool(s) is { } t) return $"{head} · {s.Next} · TAKE {_toolKeys.FindIndex(k => k.Tool == t) + 1} {NameOf(t)}";
        return s.Ahead is double d && !s.Holding ? $"{head} · {s.Next} · {(d > 0.008 ? $"{d * 100:F0} cm ahead" : d < -0.008 && (HandTool)s.Tool is HandTool.Gripper or HandTool.Cutters ? $"{-d * 100:F0} cm back" : "at the tip")}" : $"{head} · {s.Next}";
    }

    /// <summary>None of the places in the picture is for the tool in front, and it holds nothing.</summary>
    private bool Wrong(HandPacket s, HopperDebugView h) => !s.Holding && s.Range == 0 && Tool(s) is { } t && t != h.HandTool && _toolKeys.Exists(k => k.Tool == t);

    /// <summary>The tool the next step takes, when the one in front has nothing to do.</summary>
    private static HandTool? Tool(HandPacket s)
    {
        HandTool? t = null;
        foreach (HandMark m in s.Marks) { if (m.Now) return null; t ??= (HandTool)m.Tool; }
        return t;
    }

    /// <summary>Where the picture is on the panel.</summary>
    private Rect2 Shown(HandPacket s)
    {
        float k = Mathf.Min(_view.Size.X / s.Width, _view.Size.Y / s.Height);
        Vector2 size = new Vector2(s.Width, s.Height) * k;
        return new Rect2((_view.Size - size) / 2, size);
    }

    /// <summary>Brackets round what there is to do: bright for the tool in front, dim with the tool's number for the others.</summary>
    private sealed partial class Marks : Control
    {
        private HandPacket? _of;
        private Rect2 _in;

        public void Set(HandPacket? of, Rect2 at)
        {
            if (ReferenceEquals(of, _of) && at == _in) return;
            (_of, _in) = (of, at);
            QueueRedraw();
        }

        public override void _Draw()
        {
            if (_of is not { } s) return;
            Font f = TerminalStyle.FontOf(TerminalStyle.Type.Micro);
            foreach (HandMark m in s.Marks)
            {
                Vector2 at = _in.Position + _in.Size * new Vector2((float)m.X, (float)m.Y);
                Color c = m.Now ? TerminalStyle.WsEdit : TerminalStyle.Ink with { A = 0.45f };
                float r = m.Now ? 13 : 8, l = r * 0.55f, w = m.Now ? 2 : 1;
                foreach (int x in new[] { -1, 1 })
                    foreach (int y in new[] { -1, 1 })
                    {
                        Vector2 p = at + new Vector2(x * r, y * r);
                        DrawLine(p, p - new Vector2(x * l, 0), c, w);
                        DrawLine(p, p - new Vector2(0, y * l), c, w);
                    }
                if (!m.Now) DrawString(f, at + new Vector2(r + 3, 4), Tr(NameOf((HandTool)m.Tool)), HorizontalAlignment.Left, -1, 10, c);
            }
        }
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
    /// <summary>The tool asked for: from 1, or -1 for the next one round.</summary>
    private int _pick;

    public override void _ExitTree() => Capture(false);

    public override void _Input(InputEvent e)
    {
        if (!_on || _stopped || Scripted) return;
        switch (e)
        {
            case InputEventMouseMotion m: _moved += m.Relative; break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } b: _grip = b.Pressed; break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right } b: if (b.Pressed) _fold = true; break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Middle } b: _over |= b.Pressed; break;
            case InputEventKey { Pressed: true, Echo: false, Keycode: Key.F }: _over = true; break;
            case InputEventMouseButton { CtrlPressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } b: if (b.Pressed) _tilted += b.ButtonIndex == MouseButton.WheelUp ? 1 : -1; break;
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp } b: if (b.Pressed) _pushed += b.Factor > 0 ? b.Factor : 1; break;
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelDown } b: if (b.Pressed) _pushed -= b.Factor > 0 ? b.Factor : 1; break;
            case InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape or Key.R }: _fold = true; break;
            case InputEventKey { Pressed: true, Echo: false, Keycode: >= Key.Key1 and <= Key.Key4 } k when _toolKeys.Count > 1: _pick = (int)(k.Keycode - Key.Key0); break;
            case InputEventKey { Pressed: true, Echo: false, Keycode: Key.Tab } when _toolKeys.Count > 1: _pick = -1; break;
            default: return;
        }
        GetViewport().SetInputAsHandled();
    }
}
