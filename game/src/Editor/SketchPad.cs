using System;
using System.Collections.Generic;
using Godot;
using LeftBelow.Game.Terminal;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Game.Editor;

/// <summary>
/// Drawing a profile on a plane: a millimetre grid with the unit's outline behind it. Rectangle and circle by dragging,
/// a polygon corner by corner (click the first corner or press Enter to close it). Points snap to the grid.
/// </summary>
public partial class SketchPad : Control
{
    private SketchPlane _plane;
    private BuiltRobot? _built;
    private float _scale = 2.4f; // pixels per millimetre
    private Vector2 _middle;     // what lies in the middle of the pad [mm]
    private Vector2? _from;
    private Vector2 _at;
    private bool _panning, _fit;
    private readonly List<Vector2> _corners = new();

    public ProfileKind Tool { get; private set; }
    /// <summary>Grid the points snap to [mm].</summary>
    public float Snap { get; set; } = 5;
    /// <summary>What is drawn so far [mm]: middle, both sides (a circle's diameter first), corners about the middle.</summary>
    public (ProfileKind Kind, Vector2 Middle, Vector2 Size, Vector2[] Corners)? Drawn { get; private set; }
    public event Action? Changed;

    public SketchPad()
    {
        ClipContents = true;
        SizeFlagsHorizontal = SizeFlagsVertical = SizeFlags.ExpandFill;
        MouseDefaultCursorShape = CursorShape.Cross;
    }

    public void Begin(SketchPlane plane, BuiltRobot b)
    {
        _plane = plane;
        _built = b;
        _middle = Vector2.Zero;
        _fit = true;
        Drawn = null;
        _corners.Clear();
        _from = null;
        QueueRedraw();
    }

    /// <summary>Starts from an existing profile.</summary>
    public void Load(ProfileKind kind, Vector2 middle, Vector2 size, Vector2[] corners)
    {
        Tool = kind;
        Drawn = (kind, middle, size, corners);
        QueueRedraw();
    }

    public void Use(ProfileKind tool)
    {
        Tool = tool;
        _corners.Clear();
        _from = null;
        QueueRedraw();
    }

    private Vector2 ToPad(Vector2 mm) => Size / 2 + new Vector2(mm.X - _middle.X, -(mm.Y - _middle.Y)) * _scale;
    private Vector2 ToMm(Vector2 px)
    {
        Vector2 d = (px - Size / 2) / _scale;
        return new Vector2(d.X, -d.Y) + _middle;
    }
    private Vector2 Snapped(Vector2 px) => (ToMm(px) / Snap).Round() * Snap;

    public override void _GuiInput(InputEvent e)
    {
        switch (e)
        {
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp }: _scale = Mathf.Min(12, _scale * 1.15f); break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelDown }: _scale = Mathf.Max(0.8f, _scale / 1.15f); break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Middle or MouseButton.Right } b: _panning = b.Pressed; break;
            case InputEventMouseMotion m:
                _at = Snapped(m.Position);
                if (_panning) _middle -= new Vector2(m.Relative.X, -m.Relative.Y) / _scale;
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } b:
                _at = Snapped(b.Position);
                if (Tool != ProfileKind.Polygon) { _from = _at; break; }
                if (_corners.Count >= 3 && (_at - _corners[0]).Length() < Snap * 0.6f) { Close(); break; }
                if (_corners.Count == 0 || _corners[^1] != _at) _corners.Add(_at);
                break;
            case InputEventMouseButton { Pressed: false, ButtonIndex: MouseButton.Left } when _from is { } f:
                _from = null;
                if (Shape(f, _at) is { } s) { Drawn = s; Changed?.Invoke(); }
                break;
            default: return;
        }
        AcceptEvent();
        QueueRedraw();
    }

    private (ProfileKind, Vector2, Vector2, Vector2[])? Shape(Vector2 a, Vector2 b)
    {
        if (Tool == ProfileKind.Circle)
        {
            float d = 2 * (b - a).Length();
            return d < 1 ? null : (ProfileKind.Circle, a, new Vector2(d, d), Array.Empty<Vector2>());
        }
        Vector2 size = (b - a).Abs();
        return size.X < 1 || size.Y < 1 ? null : (ProfileKind.Rectangle, (a + b) / 2, size, Array.Empty<Vector2>());
    }

    /// <summary>Closes the polygon being drawn. False when there is none.</summary>
    public bool Close()
    {
        if (_corners.Count < 3) return false;
        Vector2 lo = _corners[0], hi = lo;
        foreach (Vector2 c in _corners) (lo, hi) = (lo.Min(c), hi.Max(c));
        Vector2 mid = (lo + hi) / 2;
        Drawn = (ProfileKind.Polygon, mid, hi - lo, _corners.ConvertAll(c => c - mid).ToArray());
        _corners.Clear();
        Changed?.Invoke();
        QueueRedraw();
        return true;
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), TerminalStyle.View);
        if (_fit && Size.X > 10)
        {
            // the whole undercarriage with some room around it
            _fit = false;
            double l = _built?.Chassis is { } c ? c.BodySize.X * 1000 : 200;
            _scale = Mathf.Clamp(Mathf.Min(Size.X, Size.Y) / (float)(1.5 * l), 0.8f, 6);
        }
        Vector2 a = ToMm(Vector2.Zero), b = ToMm(Size);
        float step = _scale > 5 ? 5 : 10;
        Vector2 lo = a.Min(b), hi = a.Max(b);
        for (float x = Mathf.Ceil(lo.X / step) * step; x < hi.X; x += step)
            DrawLine(ToPad(new Vector2(x, lo.Y)), ToPad(new Vector2(x, hi.Y)), Mathf.Abs(x) < 0.1f ? TerminalStyle.WsAxis : Mathf.PosMod(x, 50) < 0.1f ? new Color("#22303b") : new Color("#141b22"));
        for (float y = Mathf.Ceil(lo.Y / step) * step; y < hi.Y; y += step)
            DrawLine(ToPad(new Vector2(lo.X, y)), ToPad(new Vector2(hi.X, y)), Mathf.Abs(y) < 0.1f ? TerminalStyle.WsAxis : Mathf.PosMod(y, 50) < 0.1f ? new Color("#22303b") : new Color("#141b22"));
        DrawUnit();

        var fill = TerminalStyle.WsSel with { A = 0.18f };
        if (Drawn is { } d) Outline(Points(d.Kind, d.Middle, d.Size, d.Corners), TerminalStyle.WsSel, fill);
        if (_from is { } f && Shape(f, _at) is { } s) Outline(Points(s.Item1, s.Item2, s.Item3, s.Item4), TerminalStyle.WsEdit, fill);
        for (int i = 0; i < _corners.Count; i++)
        {
            DrawLine(ToPad(_corners[i]), ToPad(i + 1 < _corners.Count ? _corners[i + 1] : _at), TerminalStyle.WsEdit, 1.5f);
            DrawCircle(ToPad(_corners[i]), i == 0 ? 5 : 3, TerminalStyle.WsEdit);
        }
        Vector2 p = ToPad(_at);
        DrawLine(p - new Vector2(6, 0), p + new Vector2(6, 0), TerminalStyle.WsHover);
        DrawLine(p - new Vector2(0, 6), p + new Vector2(0, 6), TerminalStyle.WsHover);
        string size = _from is { } g && Shape(g, _at) is { } t ? t.Item1 == ProfileKind.Circle ? $"⌀ {t.Item3.X:0.#}" : $"{t.Item3.X:0.#} × {t.Item3.Y:0.#}" : $"{_at.X:0.#}, {_at.Y:0.#}";
        DrawString(TerminalStyle.FontOf(TerminalStyle.Type.Label), p + new Vector2(10, -8), size + " mm", HorizontalAlignment.Left, -1, 12, TerminalStyle.WsInk);
        string axes = _plane switch { SketchPlane.Top => "from above   → forward   ↑ left", SketchPlane.Front => "from the front   → its left   ↑ up", _ => "from the side   → forward   ↑ up" };
        DrawString(TerminalStyle.FontOf(TerminalStyle.Type.Label), new Vector2(12, Size.Y - 12), axes, HorizontalAlignment.Left, -1, 12, TerminalStyle.WsMuted);
    }

    /// <summary>The unit behind the sketch: undercarriage, bodies and parts as outlines.</summary>
    private void DrawUnit()
    {
        if (_built is not { } b) return;
        Color frame = TerminalStyle.WsMuted with { A = 0.7f }, part = TerminalStyle.WsDim with { A = 0.55f };
        if (b.Chassis is { } c)
        {
            foreach (var p in (c with { Fittings = Array.Empty<Sim.Robots.Locomotion.BodyPart>() }).Parts(Array.Empty<Vec3>()))
            {
                if (p.Shape == Sim.Robots.Locomotion.PartShape.Box) Box(p.A + b.BodyOrigin, p.Size, frame);
                else
                {
                    Vec3 d = p.B - p.A, r = new(p.Radius, p.Radius, p.Radius);
                    if (d.Length < 2 * p.Radius) Box((p.A + p.B) * 0.5 + b.BodyOrigin, new Vec3(Math.Max(2 * p.Radius, Math.Abs(d.X)), Math.Max(Math.Abs(d.Y), 0.002), 2 * p.Radius), frame);
                    else DrawLine(Of(p.A + b.BodyOrigin), Of(p.B + b.BodyOrigin), frame, 2);
                }
            }
        }
        foreach (PlacedPart p in b.Parts) Box(p.At, p.Part.Size, part);
        foreach (Solid s in b.Solids)
        {
            if (s.Plane == _plane)
            {
                Vector2[] o = DesignViewport.Outline(s, 0);
                for (int i = 0; i < o.Length; i++) o[i] = ToPad((o[i] + new Vector2((float)s.Centre.X, (float)s.Centre.Y)) * 1000);
                Closed(o, s.Operation == BodyOperation.Cut ? TerminalStyle.Bad with { A = 0.6f } : TerminalStyle.WsInk with { A = 0.6f });
            }
            else
            {
                var (lo, hi) = s.Bounds();
                Box((lo + hi) * 0.5, hi - lo, TerminalStyle.WsInk with { A = 0.35f });
            }
        }
    }

    private Vector2 Of(Vec3 x)
    {
        var (u, v, _) = Solid.Local(_plane, x);
        return ToPad(new Vector2((float)u, (float)v) * 1000);
    }

    private void Box(Vec3 c, Vec3 size, Color colour)
    {
        Vector2 a = Of(c - size * 0.5), b = Of(c + size * 0.5);
        DrawRect(new Rect2(a.Min(b), (b - a).Abs()), colour, false, 1);
    }

    private static Vector2[] Points(ProfileKind kind, Vector2 mid, Vector2 size, Vector2[] corners)
    {
        var l = new List<Vector2>();
        if (kind == ProfileKind.Circle) for (int i = 0; i < 48; i++) l.Add(mid + Vector2.FromAngle(i * Mathf.Tau / 48) * size.X / 2);
        else if (kind == ProfileKind.Rectangle) foreach (var s in new[] { new Vector2(1, 1), new Vector2(-1, 1), new Vector2(-1, -1), new Vector2(1, -1) }) l.Add(mid + s * size / 2);
        else foreach (Vector2 c in corners) l.Add(mid + c);
        return l.ToArray();
    }

    private void Outline(Vector2[] mm, Color line, Color fill)
    {
        for (int i = 0; i < mm.Length; i++) mm[i] = ToPad(mm[i]);
        if (Geometry2D.TriangulatePolygon(mm).Length > 0) DrawColoredPolygon(mm, fill);
        Closed(mm, line);
    }

    private void Closed(Vector2[] p, Color c)
    {
        for (int i = 0; i < p.Length; i++) DrawLine(p[i], p[(i + 1) % p.Length], c, 1.5f, true);
    }
}
