using System;
using System.Collections.Generic;
using Godot;

namespace LeftBelow.Game.Terminal;

/// <summary>A plate that floats over the map: a dark, slightly transparent ground, corner brackets instead of a frame.</summary>
public partial class HudPlate : MarginContainer
{
    /// <summary>Where the plate's content goes.</summary>
    public VBoxContainer Content { get; }
    public Color Tone = TerminalStyle.Acc;

    public HudPlate(int gap = 3)
    {
        foreach (string s in new[] { "margin_left", "margin_right" }) AddThemeConstantOverride(s, 11);
        foreach (string s in new[] { "margin_top", "margin_bottom" }) AddThemeConstantOverride(s, 8);
        MouseFilter = MouseFilterEnum.Pass;
        Content = new VBoxContainer();
        Content.AddThemeConstantOverride("separation", gap);
        AddChild(Content);
    }

    public HudPlate() : this(3) { }

    public override void _Draw() => Frame(this, Tone);

    public static void Frame(Control c, Color tone)
    {
        var r = new Rect2(Vector2.Zero, c.Size);
        c.DrawRect(r, TerminalStyle.Panel with { A = 0.84f });
        const float l = 9;
        foreach (int sx in new[] { 0, 1 })
            foreach (int sy in new[] { 0, 1 })
            {
                var p = new Vector2(sx * (r.Size.X - 2), sy * (r.Size.Y - 2));
                c.DrawRect(new Rect2(p.X - sx * (l - 2), p.Y, l, 2), tone);
                c.DrawRect(new Rect2(p.X, p.Y - sy * (l - 2), 2, l), tone);
            }
    }
}

/// <summary>The driven unit at a glance: hull, battery and how long it lasts, link, network load, and what it is doing.</summary>
public partial class UnitPlate : HudPlate
{
    private readonly Label _name, _level, _state;
    private readonly (DashBar Bar, Label Value)[] _rows = new (DashBar, Label)[4];
    private static readonly string[] Names = { "HULL", "BATT", "LINK", "NET" };

    public UnitPlate() : base(4)
    {
        CustomMinimumSize = new Vector2(286, 0);
        var head = new HBoxContainer();
        _name = TerminalStyle.Text("", TerminalStyle.Type.Button, TerminalStyle.Acc, glow: true);
        _name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _name.ClipText = true;
        head.AddChild(_name);
        head.AddChild(_level = TerminalStyle.Text("", TerminalStyle.Type.Legend, TerminalStyle.MutedStrong));
        Content.AddChild(head);
        for (int i = 0; i < 4; i++)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            Label l = TerminalStyle.Text(Names[i], TerminalStyle.Type.Micro, TerminalStyle.Muted);
            l.CustomMinimumSize = new Vector2(34, 0);
            l.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(l);
            var bar = new DashBar { CustomMinimumSize = new Vector2(112, 11), SizeFlagsVertical = SizeFlags.ShrinkCenter };
            row.AddChild(bar);
            Label v = TerminalStyle.Text("", TerminalStyle.Type.Control, TerminalStyle.Ink);
            v.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            v.ClipText = true;
            row.AddChild(v);
            Content.AddChild(row);
            _rows[i] = (bar, v);
        }
        Content.AddChild(_state = TerminalStyle.Text("", TerminalStyle.Type.Control, TerminalStyle.MutedStrong));
        _state.ClipText = true;
    }

    public void Head(string name, string level) => (_name.Text, _level.Text) = (name, level);

    /// <param name="row">0 hull, 1 battery, 2 link, 3 network.</param>
    public void Show(int row, double value, string text, bool bad)
    {
        var (bar, label) = _rows[row];
        bar.Value = value;
        bar.Colour = bad ? TerminalStyle.Bad : TerminalStyle.Acc;
        label.Text = text;
        label.AddThemeColorOverride("font_color", bad ? TerminalStyle.Bad : TerminalStyle.Ink);
    }

    public void State(string text, bool bad)
    {
        _state.Text = text.ToUpperInvariant();
        _state.AddThemeColorOverride("font_color", bad ? TerminalStyle.Bad : TerminalStyle.MutedStrong);
        if ((Tone == TerminalStyle.Bad) == bad) return;
        Tone = bad ? TerminalStyle.Bad : TerminalStyle.Acc;
        QueueRedraw();
    }
}

/// <summary>One of the team in the list under the unit's plate. A click takes it over.</summary>
public readonly record struct Mate(string Name, double Hull, double Battery, string State, bool Bad, bool Active);

public partial class TeamList : Control
{
    private readonly List<Mate> _mates = new();
    public event Action<int>? Chosen;
    /// <summary>Right click: that one comes after the driven unit, or stops.</summary>
    public event Action<int>? Called;
    private const float Line = 19;

    public TeamList() => MouseFilter = MouseFilterEnum.Stop;

    public void Show(IReadOnlyList<Mate> mates)
    {
        bool same = mates.Count == _mates.Count;
        for (int i = 0; i < mates.Count && same; i++) same = mates[i] == _mates[i];
        if (same) return;
        _mates.Clear();
        _mates.AddRange(mates);
        Visible = mates.Count > 1;
        CustomMinimumSize = new Vector2(286, Line * mates.Count + 8);
        QueueRedraw();
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } b) return;
        int i = (int)((b.Position.Y - 4) / Line);
        if (i >= 0 && i < _mates.Count) (b.ButtonIndex == MouseButton.Left ? Chosen : Called)?.Invoke(i);
        AcceptEvent();
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), TerminalStyle.Panel with { A = 0.84f });
        Font f = TerminalStyle.FontOf(TerminalStyle.Type.Control);
        int s = TerminalStyle.SizeOf(TerminalStyle.Type.Control);
        for (int i = 0; i < _mates.Count; i++)
        {
            Mate m = _mates[i];
            float y = 4 + i * Line;
            if (m.Active) DrawRect(new Rect2(0, y, Size.X, Line - 1), TerminalStyle.Acc with { A = 0.16f });
            if (m.Active) DrawRect(new Rect2(0, y, 2, Line - 1), TerminalStyle.Acc);
            Color c = m.Bad ? TerminalStyle.Bad : m.Active ? TerminalStyle.Ink : TerminalStyle.MutedStrong;
            DrawString(f, new Vector2(11, y + 13.5f), $"{i + 1} {Tr(m.Name)}", HorizontalAlignment.Left, 128, s, c);
            DrawRect(new Rect2(146, y + 5, 42 * (float)Math.Clamp(m.Hull, 0, 1), 3), c);
            DrawRect(new Rect2(146, y + 10, 42 * (float)Math.Clamp(m.Battery, 0, 1), 3), c with { A = 0.6f });
            DrawString(f, new Vector2(198, y + 13.5f), Tr(m.State), HorizontalAlignment.Left, 84, s, c);
        }
    }
}

/// <summary>A tool on the bar.</summary>
/// <param name="Wait">How much of its recharge is still to come, 0..1.</param>
public readonly record struct ToolSlot(string Key, string Name, string Count, bool On = false, bool Empty = false, float Wait = 0);

/// <summary>What the unit can use now, one square each: key, sign, what is left. A running one is filled, one that recharges
/// is covered as far as it still has to go, a spent one is dim. A click is the key.</summary>
public partial class HotBar : Control
{
    private const float Side = 58, Gap = 5;
    private readonly List<ToolSlot> _slots = new();
    public event Action<string>? Used;

    public HotBar() => MouseFilter = MouseFilterEnum.Stop;

    /// <summary>What a tool on the bar is, for whoever has never heard of it.</summary>
    private static string Explain(string tool) => tool switch
    {
        "RELAY" or "STROBE" or "LASER" or "DECOY" or "MINE" or "FLAMER" or "SIREN" or "TURRET" or "CHARGE" or "FIBRE" or "CABLE" => Tip.Of(tool, tool.ToLowerInvariant()),
        "GUN" => Tip.Of("Shotgun", "shotgun"), "SONAR" => Tip.Of("Sounder", "sounder"), "FLASH" => Tip.Of("Flashbang", "flashbang"), "GRENADE" => Tip.Of("Grenade launcher", "launcher"),
        "REPAIR" => Tip.Of("Utility pack", "utility"),
        "ACTION" => Tip.Plain("Actions", "Everything that can be done where the unit stands: doors, breakers, documents."),
        "BASKET" => Tip.Plain("Basket", "What the arm carries, in kilograms: batteries and ammunition to use, finds to sell."),
        "SPIN" => Tip.Plain("Spin", "Turns once around. Fills in the map and finds the position again."),
        "RETURN" => Tip.Plain("Return", "Goes back to the entry by itself, along its own track."),
        "EXPLORE" => Tip.Plain("Explore", "Flies through unknown places by itself and comes back."),
        "FOLLOW" => Tip.Plain("Follow", "The other units on this level come after this one by themselves. Again: they stay where they are."),
        "CARRY" => Tip.Plain("Carry", "A small unit gets on a large one, or off it."),
        "ENTRY" => Tip.Plain("Entry", "Hands over what was found and swaps the battery, restocks what was used. Again: the unit leaves."),
        "LIFT" => Tip.Plain("Lift", "Freight lift to another level."),
        _ => "",
    };

    public override string _GetTooltip(Vector2 at) => (int)(at.X / (Side + Gap)) is var i && i >= 0 && i < _slots.Count ? Explain(_slots[i].Name) : "";
    public override Control _MakeCustomTooltip(string text) => Tip.Make(text);

    public void Show(IReadOnlyList<ToolSlot> slots)
    {
        bool same = slots.Count == _slots.Count;
        for (int i = 0; i < slots.Count && same; i++) same = slots[i] == _slots[i];
        if (same) return;
        _slots.Clear();
        _slots.AddRange(slots);
        CustomMinimumSize = new Vector2(slots.Count * (Side + Gap) - Gap, Side);
        QueueRedraw();
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } b) return;
        int i = (int)(b.Position.X / (Side + Gap));
        if (i >= 0 && i < _slots.Count) Used?.Invoke(_slots[i].Key);
        AcceptEvent();
    }

    public override void _Notification(int what) { if (what == NotificationTranslationChanged) QueueRedraw(); }

    public override void _Draw()
    {
        Font f = TerminalStyle.FontOf(TerminalStyle.Type.Micro), bold = TerminalStyle.FontOf(TerminalStyle.Type.Button);
        int small = TerminalStyle.SizeOf(TerminalStyle.Type.Micro), big = TerminalStyle.SizeOf(TerminalStyle.Type.Control);
        for (int i = 0; i < _slots.Count; i++)
        {
            ToolSlot t = _slots[i];
            var r = new Rect2(i * (Side + Gap), 0, Side, Side);
            Color ink = t.On ? TerminalStyle.AccentInk : t.Empty ? TerminalStyle.Muted with { A = 0.55f } : TerminalStyle.Ink;
            DrawRect(r, t.On ? TerminalStyle.Acc : TerminalStyle.Panel with { A = 0.88f });
            if (t.Wait > 0)
            {
                float h = (Side - 2) * Math.Clamp(t.Wait, 0, 1);
                DrawRect(new Rect2(r.Position.X + 1, Side - 1 - h, Side - 2, h), TerminalStyle.Line2 with { A = 0.55f });
            }
            DrawRect(r, t.On ? TerminalStyle.Acc : t.Empty ? TerminalStyle.Line : TerminalStyle.Line2, false, 1);
            DrawString(bold, r.Position + new Vector2(5, 13), t.Key, HorizontalAlignment.Left, -1, big, t.On ? ink : t.Empty ? ink : TerminalStyle.Acc);
            DrawString(bold, r.Position + new Vector2(0, 13), t.Count, HorizontalAlignment.Right, Side - 5, big, ink);
            foreach (Vector2[] line in Signs.Of(t.Name))
            {
                var on = new Vector2[line.Length];
                for (int k = 0; k < line.Length; k++) on[k] = r.Position + new Vector2(Side / 2 - 13, 16) + line[k] * 26;
                DrawPolyline(on, ink, 1.6f);
            }
            string name = Tr(t.Name);
            DrawString(f, r.Position + new Vector2(0, Side - 5), name, HorizontalAlignment.Center, Side, small - (name.Length > 6 ? 1 : 0), ink);
        }
    }
}

/// <summary>Signs for the tools: lines in a square of one by one, y down.</summary>
public static class Signs
{
    private static readonly Dictionary<string, Vector2[][]> All = new()
    {
        ["RELAY"] = L("5 9 5 3;3 9 7 9;3.5 1 5 3 6.5 1;2 4 1 2.5 2 1;8 4 9 2.5 8 1"),
        ["STROBE"] = L("6 0 3 5 5.5 5 4 10 8 4 5.5 4 6 0"),
        ["SPIN"] = L("8.5 5 7.5 7.5 5 8.5 2.5 7.5 1.5 5 2.5 2.5 5 1.5 7.5 2.5;5.5 3 7.5 2.5 7.5 .5"),
        ["BASKET"] = L("1 4 2.2 9 7.8 9 9 4 1 4;3 4 5 1.2 7 4;3.8 5.5 4.1 7.5;6.2 5.5 5.9 7.5"),
        ["GUN"] = L("0 4 9 4 9 5.5 5 5.5 4.5 7 3 7 3 5.5 0 7 0 4"),
        ["LASER"] = L("5 1 1 9;5 1 9 9;5 1 5 9;0 9 10 9"),
        ["DECOY"] = L("3 9 3 5 7 5 7 9 3 9;5 5 5 2;2.5 3 1.5 1.5;7.5 3 8.5 1.5"),
        ["MINE"] = L("1 4 5 2.5 9 4 9 7 5 5.5 1 7 1 4;2.5 6.5 1.5 9;7.5 6.5 8.5 9"),
        ["FLAMER"] = L("5 0 7.5 4 7.5 7 5 9.5 2.5 7 2.5 5 4 5.5 5 0"),
        ["SIREN"] = L("2 8 2.5 4 5 2 7.5 4 8 8 1 8 9 8;5 0 5 1;0 3 1 3.5;10 3 9 3.5"),
        ["TURRET"] = L("3 9 5 6 7 9;3 3 7 3 7 6 3 6 3 3;7 4.5 10 4.5"),
        ["CHARGE"] = L("2 3 8 3 8 8 2 8 2 3;4 3 4 8;6 3 6 8;5 3 5 1 7 0"),
        ["CABLE"] = L("5 1.5 8 3 9 5.5 8 8 5 9 2 8 1 5.5 2 3 5 1.5;5.6 3 3.8 5.8 6.2 5.2 4.4 8"),
        ["FIBRE"] = L("5 2 7.5 3 8.5 5 7.5 7 5 8 2.5 7 1.5 5 2.5 3 5 2;5 4 6 5 5 6 4 5 5 4;8.5 5 10 9"),
        ["SONAR"] = L("1 5 2 5;3.5 3 4.5 5 3.5 7;5.5 2 7 5 5.5 8;7.5 1 9.5 5 7.5 9"),
        ["FLASH"] = L("4 3 6 3 6 9 4 9 4 3;5 3 5 1;2 2 1 1;8 2 9 1;2 5 .5 5;8 5 9.5 5"),
        ["GRENADE"] = L("5 3 7.5 4.5 7.5 7.5 5 9 2.5 7.5 2.5 4.5 5 3;4 3 4 1.5 7.5 1.5 8.5 3.5"),
        ["REPAIR"] = L("1 9 6 4;6 4 5.5 2 7.5 .5 7 2.5 8 3.5 9.5 3 8 4.8 6 4"),
        ["ACTION"] = L("3 9 2 5 3 4.5 4 6 4 1 5 1 5 4.5 6 4 6 4.7 7 4.5 7.5 9 3 9"),
        ["CARRY"] = L("1 6 9 6 9 8.5 1 8.5 1 6;3.5 5.5 3.5 2.5 6.5 2.5 6.5 5.5"),
        ["FOLLOW"] = L("5 0 6.5 1.5 5 3 3.5 1.5 5 0;5 4 5 6;2 6 3.5 7.5 2 9 .5 7.5 2 6;8 6 9.5 7.5 8 9 6.5 7.5 8 6"),
        ["LIFT"] = L("2 1 8 1 8 9 2 9 2 1;3.5 4.5 5 2.5 6.5 4.5;3.5 5.8 5 7.8 6.5 5.8"),
        ["ENTRY"] = L("6 1 9 1 9 9 6 9;0 5 6 5;4 3 6 5 4 7"),
        ["RETURN"] = L("3 1 1 3.5 3.5 5.5;1 3.5 6 3.5 8.5 5 8.5 7.5 6 9 2 9"),
        ["EXPLORE"] = L("5 1 6 4 9 5 6 6 5 9 4 6 1 5 4 4 5 1"),
    };

    public static Vector2[][] Of(string name) => All.TryGetValue(name, out Vector2[][]? s) ? s : Array.Empty<Vector2[]>();

    /// <summary>Lines apart by a semicolon, numbers in tenths.</summary>
    private static Vector2[][] L(string text)
    {
        var lines = new List<Vector2[]>();
        foreach (string line in text.Split(';'))
        {
            string[] n = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var p = new Vector2[n.Length / 2];
            for (int i = 0; i < p.Length; i++) p[i] = new Vector2(N(n[2 * i]), N(n[2 * i + 1])) / 10;
            lines.Add(p);
        }
        return lines.ToArray();
    }

    private static float N(string s) => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>The last reports with their time, the newest at the bottom; older ones fade.</summary>
public partial class LogFeed : Control
{
    private const int Most = 6;
    private const float Line = 17;
    private readonly List<(string Stamp, string Text, bool Bad, double At)> _lines = new();
    private double _now;

    public LogFeed()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(660, Most * Line);
    }

    public void Add(string stamp, string text, bool bad)
    {
        if (_lines.Count > 0 && _lines[^1].Text == text && _now - _lines[^1].At < 3) return; // (said already)
        _lines.Add((stamp, text, bad, _now));
        if (_lines.Count > Most) _lines.RemoveAt(0);
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        _now += delta;
        if (_lines.Count > 0 && _now - _lines[^1].At < 14) QueueRedraw();
    }

    public override void _Draw()
    {
        Font f = TerminalStyle.FontOf(TerminalStyle.Type.Body);
        int s = TerminalStyle.SizeOf(TerminalStyle.Type.Body) - 1;
        for (int i = 0; i < _lines.Count; i++)
        {
            var (stamp, english, bad, at) = _lines[i];
            string text = Tr(english);
            float y = Size.Y - (_lines.Count - i) * Line + 12, age = (float)(_now - at);
            bool last = i == _lines.Count - 1;
            float a = Math.Clamp(1 - (age - 6) / 6, last ? 0.75f : 0.22f, 1);
            float x = 58, wide = f.GetStringSize(text, HorizontalAlignment.Left, -1, s).X;
            DrawRect(new Rect2(0, y - 12.5f, Math.Min(Size.X, x + wide + 8), Line - 1), TerminalStyle.Bg with { A = 0.62f * a });
            DrawString(f, new Vector2(4, y), stamp, HorizontalAlignment.Left, -1, s, TerminalStyle.Muted with { A = a });
            DrawString(f, new Vector2(x, y), text, HorizontalAlignment.Left, Size.X - x, s, (bad ? TerminalStyle.Bad : TerminalStyle.Ink) with { A = a });
        }
    }
}

/// <summary>Heading scale at the top of the map: degrees run past a fixed mark; the way back to the entry is on it.</summary>
public partial class HeadingTape : Control
{
    private double _heading;
    private (double Bearing, double Away)? _home;
    private readonly System.Collections.Generic.List<(string Name, double Bearing, double Away, double Spread)> _targets = new();
    private const float PerDegree = 2.6f;

    public HeadingTape()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(400, 34);
    }

    /// <summary>What the job is about on this floor (bearing in compass degrees). Spread: it is only presumed, up to this far to either
    /// side (180: somewhere round here; 0: it has been seen).</summary>
    public void Targets(System.Collections.Generic.IReadOnlyList<(string Name, double Bearing, double Away, double Spread)> now)
    {
        bool same = now.Count == _targets.Count;
        for (int i = 0; same && i < now.Count; i++) same = now[i].Name == _targets[i].Name && Math.Abs(now[i].Spread - _targets[i].Spread) < 0.4 && Math.Abs(Wrap(now[i].Bearing - _targets[i].Bearing)) < 0.4 && Math.Abs(now[i].Away - _targets[i].Away) < 0.5;
        if (same) return;
        _targets.Clear();
        _targets.AddRange(now);
        QueueRedraw();
    }

    /// <param name="heading">Compass degrees, 0 = north, clockwise.</param>
    public void Show(double heading, (double Bearing, double Away)? home)
    {
        if (Math.Abs(heading - _heading) < 0.2 && home == _home) return;
        (_heading, _home) = (heading, home);
        QueueRedraw();
    }

    private static double Wrap(double d) => d - 360 * Math.Floor((d + 180) / 360);

    public override void _Draw()
    {
        float w = Size.X, mid = w / 2;
        DrawRect(new Rect2(0, 0, w, 22), TerminalStyle.Panel with { A = 0.7f });
        Font f = TerminalStyle.FontOf(TerminalStyle.Type.Control);
        int s = TerminalStyle.SizeOf(TerminalStyle.Type.Control);
        for (int d = 0; d < 360; d += 15)
        {
            float x = mid + (float)Wrap(d - _heading) * PerDegree;
            if (x < 6 || x > w - 6) continue;
            float a = 1 - Math.Abs(x - mid) / mid * 0.75f;
            bool main = d % 90 == 0;
            DrawRect(new Rect2(x - 0.5f, main ? 15 : 17, main ? 2 : 1, main ? 7 : 5), TerminalStyle.Acc with { A = a });
            if (d % 45 != 0) continue;
            string t = d switch { 0 => "N", 45 => "NE", 90 => "E", 135 => "SE", 180 => "S", 225 => "SW", 270 => "W", _ => "NW" };
            string way = $"compass {t}"; // (a bare W is also watts, and a bare N a key)
            if (Tr(way) is var own && own != way) t = own;
            DrawString(f, new Vector2(x - 20, 12), t, HorizontalAlignment.Center, 40, s, (main ? TerminalStyle.Ink : TerminalStyle.MutedStrong) with { A = a });
        }
        var used = new System.Collections.Generic.List<float>();
        if (_home is { } b) used.Add(Math.Clamp(mid + (float)Wrap(b.Bearing - _heading) * PerDegree, 10, w - 10));
        foreach (var (name, bearing, away, spread) in _targets)
        {
            if (spread > 0)
            {
                // a haze over the bearings it may be at, no distance; past the edge the words stay on the side to turn to
                float to = mid + (float)Wrap(bearing - _heading) * PerDegree, half = (float)spread * PerDegree;
                float from = spread >= 180 ? 0 : Math.Clamp(to - half, 0, w - 6), until = spread >= 180 ? w : Math.Clamp(to + half, 6, w);
                DrawRect(new Rect2(from, 17, until - from, 5), TerminalStyle.Acc with { A = 0.22f });
                float middle = spread >= 180 ? mid : Math.Clamp(to, 70, w - 70);
                if (used.Exists(u => Math.Abs(u - middle) < 150)) continue;
                used.Add(middle);
                DrawString(f, new Vector2(middle - 120, 33), Tr(spread >= 180 ? $"{name}: SEARCH THIS AREA" : $"{name} ROUGHLY THIS WAY"), HorizontalAlignment.Center, 240, s - 2, TerminalStyle.MutedStrong);
                continue;
            }
            // a frame like the one on the map; at the edge it says which way to turn
            float x = Math.Clamp(mid + (float)Wrap(bearing - _heading) * PerDegree, 8, w - 8);
            DrawRect(new Rect2(x - 4, 14, 8, 8), TerminalStyle.Acc, false, 1.5f);
            if (used.Exists(u => Math.Abs(u - x) < 84)) continue;
            used.Add(x);
            DrawString(f, new Vector2(x - 80, 33), $"{Tr(name)} {away:F0} M", HorizontalAlignment.Center, 160, s - 1, TerminalStyle.Acc);
        }
        if (_home is { } h)
        {
            float x = Math.Clamp(mid + (float)Wrap(h.Bearing - _heading) * PerDegree, 10, w - 10);
            DrawColoredPolygon(new[] { new Vector2(x - 5, 23), new Vector2(x + 5, 23), new Vector2(x, 17) }, TerminalStyle.WsSel);
            DrawString(f, new Vector2(x - 45, 33), $"{Tr("ENTRY")} {h.Away:F0} M", HorizontalAlignment.Center, 90, s - 1, TerminalStyle.WsSel);
        }
        DrawColoredPolygon(new[] { new Vector2(mid - 5, 0), new Vector2(mid + 5, 0), new Vector2(mid, 6) }, TerminalStyle.Bad);
    }
}

/// <summary>What the picture of the map does when the data on it cannot be right: rows slip, blocks go missing, colours part.</summary>
public static class Glitch
{
    private const string Code = @"
shader_type canvas_item;
uniform float amount = 0.0;
uniform float clock = 0.0;
float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
void fragment() {
    vec2 uv = UV;
    float t = floor(clock * 14.0);
    float band = floor(uv.y * 46.0);
    float slip = step(1.0 - 0.34 * amount, hash(vec2(band, t))) * (hash(vec2(band, t + 3.0)) - 0.5) * 0.16 * amount;
    vec2 cell = floor(uv * vec2(26.0, 18.0));
    float block = step(1.0 - 0.07 * amount, hash(cell + t * 1.7));
    uv.x += slip + block * (hash(cell + t) - 0.5) * 0.22 * amount;
    float part = 0.006 * amount * (0.4 + hash(vec2(t, 1.0)));
    vec3 c = vec3(texture(TEXTURE, uv + vec2(part, 0.0)).r, texture(TEXTURE, uv).g, texture(TEXTURE, uv - vec2(part, 0.0)).b);
    float grain = hash(floor(UV * vec2(420.0, 240.0)) + t);
    c += amount * 0.22 * step(0.985 - 0.05 * amount, grain);
    c = mix(c, c.brg, block * 0.8 * amount);
    c *= 1.0 - 0.35 * amount * step(0.9, fract(UV.y * 3.0 - clock * 0.8));
    COLOR = vec4(c, 1.0);
}";

    public static ShaderMaterial Make() => new() { Shader = new Shader { Code = Code } };

    private static readonly char[] Junk = "#%&/<>[]=+*?0123456789ABCDEF".ToCharArray();

    /// <summary>Some of the letters are wrong at any moment.</summary>
    public static string Scramble(string text, double clock, double share)
    {
        var c = text.ToCharArray();
        int t = (int)(clock * 9);
        for (int i = 0; i < c.Length; i++)
        {
            int h = unchecked((i * 7349 + t * 9151) * 2654435 ^ (t * 31 + i)) & 0x7fffffff;
            if (c[i] is not (' ' or '\n') && h % 1000 < share * 1000) c[i] = Junk[h / 1000 % Junk.Length];
        }
        return new string(c);
    }
}
