using System;
using System.Collections.Generic;
using Godot;
using LeftBelow.Game.Terminal;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;

namespace LeftBelow.Game.Menu;

/// <summary>The country round the depot on the operator's screen: contour lines and the bunkers that are known. Those
/// nobody knows of are not on it. A click chooses one.</summary>
public partial class RegionMap : Control
{
    private readonly Career _career = new();
    private readonly IReadOnlyList<Contract> _offers = Array.Empty<Contract>();
    private readonly int _chosen;
    private readonly List<(Vector2 A, Vector2 B)> _lines = new();
    private int _hover = -1;

    /// <summary>The place in the list of offers that was clicked.</summary>
    public event Action<int>? Chosen;

    public RegionMap() { }

    public RegionMap(Career career, IReadOnlyList<Contract> offers, int chosen)
    {
        (_career, _offers, _chosen) = (career, offers, chosen);
        ClipContents = true;
        MouseDefaultCursorShape = CursorShape.Cross;
        Contours(career.Seed);
        MouseExited += () => { _hover = -1; QueueRedraw(); };
        Resized += QueueRedraw;
    }

    /// <summary>Lines of equal height over smooth noise, in map units.</summary>
    private void Contours(int seed)
    {
        // (well over the edge: the picture may be taller or wider than the country)
        const int nx = 120, ny = 116;
        const double x0 = -4, y0 = -8, step = 0.25;
        var rng = new Rng(unchecked(seed * 131 + 7));
        var waves = new (double X, double Y, double Phase, double High)[9];
        for (int i = 0; i < waves.Length; i++)
        {
            double a = rng.NextDouble() * Math.Tau, k = 0.18 + 0.13 * i;
            waves[i] = (k * Math.Cos(a), k * Math.Sin(a), rng.NextDouble() * Math.Tau, 1 / (1 + 0.6 * i));
        }
        double H(double x, double y) { double h = 0; foreach (var w in waves) h += w.High * Math.Sin(w.X * x + w.Y * y + w.Phase); return h; }
        const double dx = step, dy = step;
        var at = new double[nx + 1, ny + 1];
        for (int i = 0; i <= nx; i++) for (int j = 0; j <= ny; j++) at[i, j] = H(x0 + i * dx, y0 + j * dy);
        foreach (double level in new[] { -1.6, -1.0, -0.4, 0.2, 0.8, 1.4, 2.0 })
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                {
                    var cut = new List<Vector2>();
                    void Edge(double a, double b, double ax, double ay, double bx, double by)
                    {
                        if (a > level == b > level) return;
                        double u = (level - a) / (b - a);
                        cut.Add(new Vector2((float)(ax + u * (bx - ax)), (float)(ay + u * (by - ay))));
                    }
                    double x = x0 + i * dx, y = y0 + j * dy;
                    Edge(at[i, j], at[i + 1, j], x, y, x + dx, y);
                    Edge(at[i + 1, j], at[i + 1, j + 1], x + dx, y, x + dx, y + dy);
                    Edge(at[i, j + 1], at[i + 1, j + 1], x, y + dy, x + dx, y + dy);
                    Edge(at[i, j], at[i, j + 1], x, y, x, y + dy);
                    for (int k = 0; k + 1 < cut.Count; k += 2) _lines.Add((cut[k], cut[k + 1]));
                }
    }

    private float Scale_ => Math.Min(Size.X / (float)Region.Width, Size.Y / (float)Region.Height);
    /// <summary>From the map to the screen; north is up.</summary>
    private Vector2 On(float x, float y)
    {
        float s = Scale_;
        return new Vector2((Size.X - s * (float)Region.Width) / 2 + s * x, (Size.Y + s * (float)Region.Height) / 2 - s * y);
    }
    private Vector2 On(Vec2 p) => On((float)p.X, (float)p.Y);

    public override void _Notification(int what) { if (what == NotificationTranslationChanged) QueueRedraw(); }

    public override void _Draw()
    {
        for (int x = -4; x <= 26; x += 2) DrawLine(On(x, -8), On(x, 21), TerminalStyle.WsAxis with { A = 0.16f });
        for (int y = -8; y <= 21; y += 2) DrawLine(On(-4, y), On(26, y), TerminalStyle.WsAxis with { A = 0.16f });
        foreach (var (a, b) in _lines) DrawLine(On(a.X, a.Y), On(b.X, b.Y), TerminalStyle.WsAxis with { A = 0.5f });
        Font f = TerminalStyle.Mono;
        void Say(Vector2 at, string text, Color c, int size = 12, bool left = false)
        {
            text = Tr(text);
            float w = f.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
            if (left || at.X + w > Size.X - 4) at.X -= w + 26;
            DrawRect(new Rect2(at + new Vector2(-2, -size), new Vector2(w + 4, size + 3)), TerminalStyle.View with { A = 0.75f });
            DrawString(f, at, text, HorizontalAlignment.Left, -1, size, c);
        }
        Vector2 d = On(Region.Depot);
        DrawRect(new Rect2(d - new Vector2(6, 6), new Vector2(12, 12)), TerminalStyle.WsSel);
        Say(d + new Vector2(13, 4), "DEPOT", TerminalStyle.WsSel);
        for (int i = 0; i < _offers.Count; i++)
        {
            Contract o = _offers[i];
            PlaceState was = _career.StateOf(o.Place.Id);
            Vector2 p = On(o.Place.At);
            bool on = i == _chosen, own = o.Kind == JobKind.Own;
            bool course = o.Kind == JobKind.Training;
            Color c = on ? TerminalStyle.WsEdit : own || course && _career.Trained ? TerminalStyle.WsMuted : TerminalStyle.Ink;
            if (on) DrawDashedLine(d, p, TerminalStyle.WsEdit with { A = 0.5f }, 1, 5);
            // a bunker: a square on its corner; filled once somebody has been in, a ring round it where there is work
            float r = 5 + o.Place.Planned;
            var corner = new[] { p + new Vector2(0, -r), p + new Vector2(r, 0), p + new Vector2(0, r), p + new Vector2(-r, 0) };
            if (was.Runs > 0) DrawColoredPolygon(corner, c);
            else DrawColoredPolygon(corner, TerminalStyle.View);
            DrawPolyline(new[] { corner[0], corner[1], corner[2], corner[3], corner[0] }, c, 1.5f);
            if (!own && o.Pay > 0) DrawArc(p, r + 5, 0, Mathf.Tau, 24, c with { A = 0.8f }, 1);
            if (i == _hover) DrawArc(p, r + 9, 0, Mathf.Tau, 24, TerminalStyle.WsHover, 1);
            Vector2 t = p + new Vector2(r + 8, 1);
            Say(t, o.Site.ToUpperInvariant(), c, 13);
            string note = own || o.Pay == 0 ? "" : $"pays {o.Pay}";
            int left = 0;
            foreach (Wreck w in was.Wrecks) if (!w.Foreign) left++;
            if (left > 0) note += $"{(note.Length > 0 ? ", " : "")}{left} left below";
            if (note.Length > 0) Say(t + new Vector2(0, 14), note, left > 0 ? TerminalStyle.Bad : TerminalStyle.MutedStrong, 11);
        }
    }

    private int At(Vector2 mouse)
    {
        int best = -1;
        float near = 22;
        for (int i = 0; i < _offers.Count; i++)
            if (On(_offers[i].Place.At).DistanceTo(mouse) is var d && d < near) (best, near) = (i, d);
        return best;
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseMotion m && At(m.Position) != _hover) { _hover = At(m.Position); QueueRedraw(); }
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } b && At(b.Position) is >= 0 and var i) { AcceptEvent(); Chosen?.Invoke(i); }
    }
}
