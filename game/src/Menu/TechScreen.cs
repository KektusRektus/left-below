using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using LeftBelow.Game.Audio;
using LeftBelow.Game.Terminal;
using LeftBelow.Sim.Play;

namespace LeftBelow.Game.Menu;

/// <summary>How a box of the tree stands with this career.</summary>
public enum TechState { Owned, Open, Dear, Locked, Hidden }

/// <summary>The tree itself: a box for everything the depot can have, by branch, joined to what it needs. A click chooses one,
/// a double click unlocks it.</summary>
public partial class TechMap : Control
{
    private readonly Career _career = new();
    private readonly string _chosen = "";
    private readonly Dictionary<string, Rect2> _boxes = new();
    private readonly List<(string Name, Vector2 At)> _titles = new();
    private string? _hover;

    public event Action<Tech>? Chosen, Wanted;

    public TechMap() { }

    public TechMap(Career career, string chosen)
    {
        (_career, _chosen) = (career, chosen);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;
        MouseDefaultCursorShape = CursorShape.PointingHand;
        MouseExited += () => { _hover = null; QueueRedraw(); };
        Resized += () => { Lay(); QueueRedraw(); };
    }

    public static TechState StateOf(Career c, Tech t) => c.Has(t.Id) ? TechState.Owned : !c.Found(t) ? TechState.Hidden : !c.Open(t) ? TechState.Locked : t.Price > c.Scrap ? TechState.Dear : TechState.Open;

    /// <summary>The branches as they stand on the screen, two to a row.</summary>
    private static readonly string[][] Rows = { new[] { TechTree.Chassis, TechTree.Sensors }, new[] { TechTree.Tools, TechTree.Defence }, new[] { TechTree.Machines, TechTree.Depot } };
    /// <summary>The one that stands under another, with a line for its title between them.</summary>
    private static readonly (string Upper, string Lower) Under = (TechTree.Depot, TechTree.Arms);
    private static int RowsOf(string branch) => TechTree.All.Where(t => t.Branch == branch).Max(t => t.Row) + 1;

    private void Lay()
    {
        _boxes.Clear();
        _titles.Clear();
        const float title = 20, gap = 14, across = 22, down = 8;
        int High(string[] row) => row.Max(b => RowsOf(b) + (b == Under.Upper ? 1 + RowsOf(Under.Lower) : 0));
        int Wide(string branch) => TechTree.All.Where(t => t.Branch == branch).Max(t => t.Column) + 1;
        int columns = Rows.Max(r => r.Sum(Wide)), rows = Rows.Sum(High);
        float w = (Size.X - across * columns - 20) / columns, h = Math.Clamp((Size.Y - Rows.Length * (title + gap) - down * rows) / rows, 26, 46);
        // (a branch begins at the same place in every row)
        int second = Rows.Max(r => Wide(r[0]));
        float y = 0;
        foreach (string[] row in Rows)
        {
            for (int b = 0; b < row.Length; b++)
            {
                float x = b == 0 ? 0 : second * (w + across) + 20;
                _titles.Add((row[b], new Vector2(x, y + 12)));
                if (row[b] == Under.Upper)
                {
                    float low = y + title + (RowsOf(Under.Upper) + 1) * (h + down);
                    _titles.Add((Under.Lower, new Vector2(x, low - 8)));
                    foreach (Tech t in TechTree.All) if (t.Branch == Under.Lower) _boxes[t.Id] = new Rect2(x + t.Column * (w + across), low + t.Row * (h + down), w, h);
                }
                foreach (Tech t in TechTree.All)
                    if (t.Branch == row[b]) _boxes[t.Id] = new Rect2(x + t.Column * (w + across), y + title + t.Row * (h + down), w, h);
            }
            y += title + gap + High(row) * (h + down);
        }
    }

    public override void _Notification(int what) { if (what == NotificationTranslationChanged) QueueRedraw(); }

    public override void _Draw()
    {
        if (_boxes.Count == 0) Lay();
        Font f = TerminalStyle.FontOf(TerminalStyle.Type.Control), small = TerminalStyle.FontOf(TerminalStyle.Type.Micro), legend = TerminalStyle.FontOf(TerminalStyle.Type.Legend);
        foreach (var (name, at) in _titles) DrawString(legend, at, "▌ " + Tr(name.ToUpperInvariant()), HorizontalAlignment.Left, -1, 11, TerminalStyle.Acc);
        // what the chosen one needs, all the way down
        var way = new HashSet<string>();
        void Mark(string id) { if (way.Add(id)) foreach (string n in TechTree.Find(id)?.Needs ?? Array.Empty<string>()) Mark(n); }
        if (_chosen.Length > 0) Mark(_chosen);
        foreach (bool lit in new[] { false, true })
            foreach (Tech t in TechTree.All)
                foreach (string n in t.Needs)
                {
                    if (TechTree.Find(n) is not { } from || from.Branch != t.Branch || (way.Contains(t.Id) && way.Contains(n)) != lit) continue;
                    Rect2 a = _boxes[n], b = _boxes[t.Id];
                    Color c = lit ? TerminalStyle.WsEdit : _career.Has(n) ? TerminalStyle.Muted : TerminalStyle.Line;
                    Vector2 p = new(a.End.X, a.GetCenter().Y), q = new(b.Position.X, b.GetCenter().Y);
                    if (q.X <= p.X)
                    {
                        // under or over it, in the same column
                        bool under = b.Position.Y > a.Position.Y;
                        DrawLine(new Vector2(a.Position.X + 14, under ? a.End.Y : a.Position.Y), new Vector2(a.Position.X + 14, under ? b.Position.Y : b.End.Y), c, 1);
                        continue;
                    }
                    float mid = q.X - 11;
                    DrawPolyline(new[] { p, new Vector2(mid, p.Y), new Vector2(mid, q.Y), q }, c, 1);
                }
        foreach (Tech t in TechTree.All)
        {
            Rect2 r = _boxes[t.Id];
            TechState s = StateOf(_career, t);
            bool on = t.Id == _chosen;
            Color line = s switch { TechState.Owned => TerminalStyle.Acc, TechState.Open => TerminalStyle.WsEdit, TechState.Dear => TerminalStyle.MutedStrong, _ => TerminalStyle.Line2 };
            Color ink = s switch { TechState.Owned => TerminalStyle.AccentInk, TechState.Open => TerminalStyle.Ink, TechState.Dear => TerminalStyle.MutedStrong, _ => TerminalStyle.Muted };
            DrawRect(r, TerminalStyle.Bg); // (lines pass behind it)
            DrawRect(r, s == TechState.Owned ? TerminalStyle.Acc with { A = 0.82f } : s == TechState.Open ? TerminalStyle.WsEdit with { A = 0.13f } : TerminalStyle.Bg);
            if (s == TechState.Hidden)
                foreach (var (a, b) in new[] { (r.Position, new Vector2(r.End.X, r.Position.Y)), (new Vector2(r.Position.X, r.End.Y), r.End), (r.Position, new Vector2(r.Position.X, r.End.Y)), (new Vector2(r.End.X, r.Position.Y), r.End) }) DrawDashedLine(a, b, line, 1, 4);
            else DrawRect(r, line, false, 1);
            if (on || t.Id == _hover) DrawRect(r.Grow(3), on ? TerminalStyle.Ink : TerminalStyle.Muted, false, on ? 2 : 1);
            bool two = r.Size.Y >= 36;
            string name = Cut(f, Tr(t.Name), r.Size.X - 14, 12), note = Tr(s switch
            {
                TechState.Owned => "UNLOCKED", TechState.Hidden => "PLANS MISSING", TechState.Locked when !_career.Practised(t) => $"{t.Price} · BY HAND {_career.Practised(t.Of)}/{Firmware.Find(t.Of)!.Times}", TechState.Locked => $"{t.Price} · LOCKED", _ => $"{t.Price} SCRAP",
            });
            DrawString(f, r.Position + new Vector2(8, two ? 17 : r.Size.Y / 2 + 4), name, HorizontalAlignment.Left, -1, 12, ink);
            if (two) DrawString(small, r.Position + new Vector2(8, r.Size.Y - 7), Cut(small, note, r.Size.X - 14, 10), HorizontalAlignment.Left, -1, 10, s == TechState.Owned ? ink : s == TechState.Open ? TerminalStyle.WsEdit : TerminalStyle.Muted);
        }
    }

    private static string Cut(Font f, string text, float wide, int size)
    {
        if (f.GetStringSize(text, HorizontalAlignment.Left, -1, size).X <= wide) return text;
        while (text.Length > 1 && f.GetStringSize(text + "…", HorizontalAlignment.Left, -1, size).X > wide) text = text[..^1];
        return text.TrimEnd() + "…";
    }

    public override string _GetTooltip(Vector2 at) => At(at) is { } id && TechTree.Find(id) is { } t ? Tip.Of(t.Name, Guide.Key(t), t.Kind is TechKind.Upgrade or TechKind.Tuning ? t.Note : "") : "";
    public override Control _MakeCustomTooltip(string text) => Tip.Make(text);

    private string? At(Vector2 p) { foreach (var (id, r) in _boxes) if (r.HasPoint(p)) return id; return null; }

    /// <summary>The next box in a direction.</summary>
    public Tech? Beside(string from, Vector2 way)
    {
        if (!_boxes.TryGetValue(from, out Rect2 a)) return null;
        string? best = null;
        float near = float.MaxValue;
        foreach (var (id, r) in _boxes)
        {
            Vector2 d = r.GetCenter() - a.GetCenter();
            float along = d.Dot(way), off = Math.Abs(d.Dot(way.Orthogonal()));
            if (along < 5) continue;
            float cost = along + 3 * off;
            if (cost < near) (near, best) = (cost, id);
        }
        return best is null ? null : TechTree.Find(best);
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseMotion m && At(m.Position) is var h && h != _hover) { _hover = h; QueueRedraw(); }
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } b && At(b.Position) is { } id && TechTree.Find(id) is { } t)
        {
            AcceptEvent();
            if (b.DoubleClick) Wanted?.Invoke(t); else Chosen?.Invoke(t);
        }
    }
}

/// <summary>What there is to say about one box of the tree: what it does, how it is worked, what it opens and what it needs.</summary>
public static class TechText
{
    /// <summary>Everything, as a column of labels.</summary>
    /// <param name="fresh">It has just been unlocked: what to do with it now.</param>
    public static VBoxContainer About(Career c, Tech t, bool fresh)
    {
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 9);
        void Say(string text, TerminalStyle.Type type, Color colour)
        {
            Label l = TerminalStyle.Text(text, type, colour);
            l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            v.AddChild(l);
        }
        void Head(string text) => v.AddChild(TerminalStyle.Text(text, TerminalStyle.Type.Micro, TerminalStyle.Muted));
        Guide g = Guide.Of(t);
        Say(t.Name.ToUpperInvariant(), TerminalStyle.Type.Title, TerminalStyle.Acc);
        Say(g.What, TerminalStyle.Type.Body, TerminalStyle.Ink);
        if (t.Kind is TechKind.Upgrade or TechKind.Tuning) Say(t.Note, TerminalStyle.Type.Body, TerminalStyle.MutedStrong);
        if (Primer.Of(t) is { } plain)
        {
            Head("IN PLAIN WORDS");
            Say(plain.What, TerminalStyle.Type.Body, TerminalStyle.Ink);
            Say("+ " + plain.Good, TerminalStyle.Type.Body, Tip.Plus);
            Say("− " + plain.Bad, TerminalStyle.Type.Body, TerminalStyle.Bad);
        }
        if (g.How.Length > 0)
        {
            Head("HOW TO USE IT");
            Say(g.How, TerminalStyle.Type.Body, TerminalStyle.Ink);
        }
        if (t.Kind == TechKind.Item && PackItem.Find(t.Of) is { } item)
        {
            Head("WEIGHT AND CARRIERS");
            var who = new List<string>();
            foreach (UnitKind u in UnitKind.All)
                if (u.RackOf(true) is var r && item.Fits(r) && item.MassOn(r) <= r.Payload + 1e-9) who.Add(u.Name);
            Say($"{(item.Spare?.Mass ?? item.Part.Mass) * 1000:F0} g", TerminalStyle.Type.Body, TerminalStyle.MutedStrong);
            Say(string.Join(", ", who), TerminalStyle.Type.Body, TerminalStyle.MutedStrong);
        }
        if (Guide.Opens(t) is { Count: > 0 } jobs)
        {
            Head("NEW CONTRACTS");
            foreach (string j in jobs) Say(char.ToUpperInvariant(j[0]) + j[1..], TerminalStyle.Type.Body, TerminalStyle.WsEdit);
        }
        if (fresh)
        {
            Head("NEXT");
            Say(t.Kind switch
            {
                TechKind.Unit => "One is in the depot already. Choose it under UNIT.",
                TechKind.Item => "One is in the stores already. Add it under LOADOUT. More of them: STORES, by the piece.",
                TechKind.Upgrade => "In effect for all units.",
                TechKind.Firmware => "In every arm that has the tools for it. In the bunker: R.",
                TechKind.Tuning => "Fit it to a machine under TUNING. It is paid for each machine.",
                _ => "Add a machine under TEAM.",
            }, TerminalStyle.Type.Body, TerminalStyle.WsEdit);
            return v;
        }
        if (c.Has(t.Id)) return v;
        if (t.Needs.Count > 0)
        {
            Head("NEEDS");
            foreach (string id in t.Needs) if (TechTree.Find(id) is { } n) Say((c.Has(id) ? "[x] " : "[ ] ") + n.Name, TerminalStyle.Type.Body, c.Has(id) ? TerminalStyle.Muted : TerminalStyle.Bad);
        }
        if (t.Kind == TechKind.Firmware && Firmware.Find(t.Of) is { } f)
        {
            Head("PRACTICE");
            Say($"{(c.Practised(t) ? "[x]" : "[ ]")} Done by hand {Math.Min(f.Times, c.Practised(f.Kind))}/{f.Times}", TerminalStyle.Type.Body, c.Practised(t) ? TerminalStyle.Muted : TerminalStyle.Bad);
        }
        if (t.Plans)
        {
            Head("PLANS");
            string? where = null;
            foreach (int id in c.Known) if (TechTree.ArchiveAt(c.Seed, id)?.Id == t.Id) where = Region.Of(c.Seed)[id].Name;
            Say(c.Found(t) ? "[x] recovered" : where is not null ? $"[ ] In an archive cabinet at {where}. Scan it." : "[ ] Not for sale. In an archive cabinet at a site not located yet. Documents lead there.",
                TerminalStyle.Type.Body, c.Found(t) ? TerminalStyle.Muted : TerminalStyle.Bad);
        }
        return v;
    }
}

/// <summary>What was just unlocked and how it is used, over the depot. Any of Enter, Esc or the button closes it.</summary>
public partial class UnlockCard : Control
{
    public UnlockCard() { }

    public UnlockCard(Career c, Tech t)
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        var shade = new ColorRect { Color = TerminalStyle.Bg with { A = 0.78f } };
        shade.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(shade);
        var center = new CenterContainer();
        center.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(center);
        var panel = new TerminalPanel("Unlocked") { CustomMinimumSize = new Vector2(620, 0) };
        center.AddChild(panel);
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 16);
        panel.Content.AddChild(v);
        v.AddChild(TechText.About(c, t, fresh: true));
        var ok = new MainButton("Understood ▸") { SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        ok.Pressed += QueueFree;
        v.AddChild(ok);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey key) return;
        if (key is { Pressed: true, Echo: false, Keycode: Key.Enter or Key.KpEnter or Key.Escape or Key.Space }) QueueFree();
        GetViewport().SetInputAsHandled(); // (nothing under it moves)
    }
}
