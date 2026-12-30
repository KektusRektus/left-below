using System.Collections.Generic;
using Godot;
using LeftBelow.Base;
using LeftBelow.Sim.Protocol;

namespace LeftBelow.Game.Terminal;

/// <summary>
/// The camera monitor: the newest still the base station received, as it arrived (80x60, nearest-neighbour, no
/// smoothing: the PS1 look is the real resolution), a caption with how it was taken, and a strip of the last stills.
/// Click a still in the strip to hold it; click the big picture to go back to live.
/// </summary>
public partial class PhotoMonitor : VBoxContainer
{
    private const int StripLength = 6;

    private readonly TextureRect _big;
    private readonly SightBoxes _boxes;
    private readonly Label _caption;
    private readonly Label _wait;
    private readonly HBoxContainer _strip;
    private readonly List<TextureRect> _stripSlots = new();
    private readonly List<(Photo Photo, ImageTexture Texture)> _shown = new();
    private BaseStation? _station;
    private int _seen;
    private int? _held;
    private readonly ImageTexture _moving = new();
    private Photo? _live;
    private int _livePictures;
    private double _rate;

    /// <summary>Raised when a new still arrives (the terminal blinks its lamp).</summary>
    public event System.Action? NewPhoto;

    public PhotoMonitor()
    {
        AddThemeConstantOverride("separation", 6);
        var frame = new Control { SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 76) };
        AddChild(frame);
        _big = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Stop,
        };
        _big.SetAnchorsPreset(LayoutPreset.FullRect);
        _big.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true }) { _held = null; Refresh(); } };
        frame.AddChild(_big);
        _boxes = new SightBoxes { MouseFilter = MouseFilterEnum.Ignore };
        _boxes.SetAnchorsPreset(LayoutPreset.FullRect);
        frame.AddChild(_boxes);
        _wait = TerminalStyle.Text("NO IMAGE", TerminalStyle.Type.Label, TerminalStyle.WsMuted);
        _wait.SetAnchorsPreset(LayoutPreset.Center);
        _wait.GrowHorizontal = GrowDirection.Both;
        _wait.GrowVertical = GrowDirection.Both;
        frame.AddChild(_wait);
        _caption = TerminalStyle.Text("", TerminalStyle.Type.Control, TerminalStyle.Ink);
        AddChild(_caption);
        _strip = new HBoxContainer { CustomMinimumSize = new Vector2(0, 46) };
        _strip.AddThemeConstantOverride("separation", 4);
        AddChild(_strip);
        for (int i = 0; i < StripLength; i++)
        {
            int slot = i;
            var t = new TextureRect
            {
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                TextureFilter = TextureFilterEnum.Nearest,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                MouseFilter = MouseFilterEnum.Stop,
            };
            t.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true }) Hold(slot); };
            var frameBox = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            frameBox.AddThemeStyleboxOverride("panel", TerminalStyle.Box(TerminalStyle.View, TerminalStyle.Line2, 1, 1, 1));
            frameBox.AddChild(t);
            _strip.AddChild(frameBox);
            _stripSlots.Add(t);
        }
    }

    /// <summary>What is drawn over the picture for the weapons on the hull.</summary>
    public void Sights(IReadOnlyList<(LeftBelow.Sim.Robots.Payloads.Aim Aim, bool Ready)> aims) => _boxes.Sights(aims);

    /// <summary>The arm of the unit that took the pictures (null: none).</summary>
    public LeftBelow.Sim.Robots.Payloads.ArmParams? Arm { set => _boxes.Arm = value; }

    /// <summary>While it works nothing is read.</summary>
    public Debug.SimThread? Runner { get; set; }

    /// <summary>Follow a (new) base station.</summary>
    public void Attach(BaseStation station)
    {
        if (ReferenceEquals(station, _station)) return;
        _station = station;
        _seen = System.Math.Max(0, station.Photos.Count - StripLength); // (the older ones are not shown)
        _held = null;
        (_live, _livePictures, _rate) = (null, station.LivePictures, 0);
        _shown.Clear();
        Refresh();
    }

    public override void _Process(double delta)
    {
        if (_station is null || Runner is { Busy: true }) return;
        if (_station.LivePictures != _livePictures && _station.Live is { } live) ShowLive(live);
        if (_station.Photos.Count == _seen) return;
        for (; _seen < _station.Photos.Count; _seen++)
        {
            Photo p = _station.Photos[_seen];
            var img = Image.CreateFromData(p.Packet.ThumbWidth, p.Packet.ThumbHeight, false, Image.Format.Rgb8, p.Packet.Thumb);
            _shown.Add((p, ImageTexture.CreateFromImage(img)));
            if (_shown.Count <= StripLength) continue;
            _shown.RemoveAt(0);
            if (_held is int h) _held = h - 1 >= 0 ? h - 1 : null; // the held still moved down (or fell out)
        }
        NewPhoto?.Invoke();
        Refresh();
    }

    /// <summary>The next of the moving picture.</summary>
    private void ShowLive(Photo now)
    {
        CameraPacket p = now.Packet;
        if (_live is { } before)
        {
            double each = (p.Time - before.Packet.Time) / System.Math.Max(1, _station!.LivePictures - _livePictures);
            _rate = each <= 0 || each > 0.7 ? 0 : _rate == 0 ? 1 / each : _rate + 0.1 * (1 / each - _rate);
        }
        (_live, _livePictures) = (now, _station!.LivePictures);
        var img = Image.CreateFromData(p.ThumbWidth, p.ThumbHeight, false, Image.Format.Rgb8, p.Thumb);
        if (_moving.GetSize() == new Vector2(p.ThumbWidth, p.ThumbHeight)) _moving.Update(img); else _moving.SetImage(img);
        if (_held is null) Big();
    }

    private void Hold(int slot)
    {
        int i = _shown.Count - 1 - slot;
        if (i < 0) return;
        _held = i;
        Refresh();
    }

    private bool _fitted = true;
    /// <summary>The unit has a camera at all.</summary>
    public bool Fitted { get => _fitted; set { if (value == _fitted) return; _fitted = value; Refresh(); } }

    private void Refresh()
    {
        _wait.Visible = _shown.Count == 0;
        _wait.Text = Fitted ? "NO IMAGE" : "NO CAMERA";
        for (int s = 0; s < StripLength; s++)
        {
            int i = _shown.Count - 1 - s; // newest first
            _stripSlots[s].Texture = i >= 0 ? _shown[i].Texture : null;
            bool on = i >= 0 && (_held == i || (_held is null && s == 0));
            _stripSlots[s].Modulate = on ? Colors.White : new Color(0.55f, 0.55f, 0.55f);
            var box = (StyleBoxFlat)((PanelContainer)_stripSlots[s].GetParent()).GetThemeStylebox("panel");
            box.BorderColor = on ? TerminalStyle.Acc : TerminalStyle.Line2;
        }
        Big();
    }

    /// <summary>The big picture: the still that is held, else the newest of what came in.</summary>
    private void Big()
    {
        bool moves = _held is null && _live is { } l && (_shown.Count == 0 || l.Packet.Time >= _shown[^1].Photo.Packet.Time);
        if (moves)
        {
            _wait.Visible = false;
            _big.Texture = _moving;
            _boxes.Show(_live!.Packet);
            _caption.Text = $"> LIVE · {_rate:F0} FPS · GAIN {_live.Packet.Gain:F2}" + (_live.Packet.Led ? " · LED" : "") + $" · BLUR {_live.Packet.BlurPx:F1} PX";
            return;
        }
        if (_shown.Count == 0)
        {
            _big.Texture = null;
            _boxes.Show(null);
            _caption.Text = Fitted ? "> CAMERA idle" : "> CAMERA not fitted";
            return;
        }
        var (photo, tex) = _shown[_held ?? _shown.Count - 1];
        _big.Texture = tex;
        _boxes.Show(photo.Packet);
        var pk = photo.Packet;
        _caption.Text = pk.Sequence == 0 ? $"> IMG ---- · T+{pk.Time:F1} · SOURCE UNKNOWN" : $"> IMG {pk.Sequence:D4} · T+{pk.Time:F1} · {(pk.AtApex ? "APEX" : "STAND")} · GAIN {pk.Gain:F2}" +
                        (pk.Led ? " · LED" : "") + $" · BLUR {pk.BlurPx:F1} PX · " + (_held is null ? "LIVE" : "HOLD");
    }
}
