using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using LeftBelow.Game.Audio;
using LeftBelow.Game.Terminal;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Play;

namespace LeftBelow.Game.Editor;

/// <summary>
/// The robot editor, laid out like Fusion 360 in the Cassette Terminal look: what the design is made of on the left, the
/// workspace in the middle, the chosen step's dimensions on the right over what the unit comes to, the timeline along
/// the bottom. Every change goes through <see cref="DesignHistory"/> and the whole timeline is worked out again by
/// <see cref="DesignBuilder"/>; this class only shows it and edits the steps.
/// Keys: S sketch, C component, Ctrl+Z / Ctrl+Y, Ctrl+S, Del, 1-4 views, arrows nudge a component, Esc back.
/// </summary>
public partial class RobotEditor : Control
{
    private enum Page { Step, Parameters, Components, Plane, Templates, Saved }

    private readonly SoundBank? _sounds;
    private DesignHistory _history;
    private RobotDesign? _saved;
    private BuiltRobot _built;
    private BuiltRobot _shown; // up to the timeline's marker
    private int _marker;
    private int? _selected;
    private Page _page = Page.Step;
    private bool _sketching;
    private SketchPlane _plane;
    private int? _editing; // the extrusion whose profile is being drawn again
    private bool _leaveAsked;
    private Task<DesignTrial>? _trial;
    private RobotDesign? _trialOf;
    private DesignTrial? _trialResult;

    private readonly DesignViewport _view = new();
    private readonly SketchPad _pad = new() { Visible = false };
    private LineEdit _name = null!;
    private VBoxContainer _browser = null!, _side = null!, _totals = null!;
    private HBoxContainer _timeline = null!, _sketchBar = null!, _viewBar = null!;
    private Label _message = null!, _sideTitle = null!;
    private RibbonKey _undo = null!, _redo = null!, _save = null!, _test = null!;
    private MainButton _use = null!;
    private readonly List<(RibbonKey Key, ProfileKind Tool)> _tools = new();
    private readonly List<(RibbonKey Key, float Snap)> _snaps = new();

    /// <summary>Back to the menu; with the unit to take along, if one was chosen.</summary>
    public event Action<UnitKind?>? Left;

    public RobotEditor() : this(DesignTemplates.Rover, null) { }

    public RobotEditor(RobotDesign start, SoundBank? sounds)
    {
        _sounds = sounds;
        _history = new DesignHistory(start);
        _marker = start.Timeline.Count;
        _built = _shown = DesignBuilder.Build(start);
    }

    private RobotDesign Design => _history.Current;

    // ---- layout

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        var ground = new Panel { MouseFilter = MouseFilterEnum.Ignore };
        ground.SetAnchorsPreset(LayoutPreset.FullRect);
        ground.AddThemeStyleboxOverride("panel", TerminalStyle.Box(TerminalStyle.Bg));
        AddChild(ground);
        var margin = new MarginContainer();
        margin.SetAnchorsPreset(LayoutPreset.FullRect);
        foreach (string s in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) margin.AddThemeConstantOverride(s, 10);
        AddChild(margin);
        VBoxContainer column = V(8);
        margin.AddChild(column);
        column.AddChild(TopBar());

        HBoxContainer middle = H(8);
        middle.SizeFlagsVertical = SizeFlags.ExpandFill;
        column.AddChild(middle);
        var browser = new TerminalPanel("Browser") { CustomMinimumSize = new Vector2(250, 0) };
        browser.Content.AddChild(Scroll(_browser = V(1)));
        middle.AddChild(browser);

        var work = new TerminalPanel("Workspace", workspace: true, scanlines: false) { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        middle.AddChild(work);
        VBoxContainer stack = V(0);
        work.Content.AddChild(stack);
        stack.AddChild(_viewBar = ViewBar());
        stack.AddChild(_sketchBar = SketchBar());
        stack.AddChild(_view);
        stack.AddChild(_pad);
        _view.Picked += id => { if (id is { } i) Select(i); };

        VBoxContainer right = V(8);
        right.CustomMinimumSize = new Vector2(400, 0);
        right.SizeFlagsHorizontal = SizeFlags.Fill;
        middle.AddChild(right);
        var side = new TerminalPanel("Properties") { SizeFlagsVertical = SizeFlags.ExpandFill };
        right.AddChild(side);
        VBoxContainer sideColumn = V(6);
        side.Content.AddChild(sideColumn);
        sideColumn.AddChild(_sideTitle = TerminalStyle.Text("", TerminalStyle.Type.Kpi, TerminalStyle.Ink));
        sideColumn.AddChild(Scroll(_side = V(6)));
        var totals = new TerminalPanel("Unit");
        right.AddChild(totals);
        totals.Content.AddChild(_totals = V(4));

        var line = new TerminalPanel("Timeline", scanlines: false);
        column.AddChild(line);
        var strip = new ScrollContainer { CustomMinimumSize = new Vector2(0, 52), VerticalScrollMode = ScrollContainer.ScrollMode.Disabled };
        line.Content.AddChild(strip);
        strip.AddChild(_timeline = H(3));

        HBoxContainer status = H(12);
        column.AddChild(status);
        _message = TerminalStyle.Text("> Ready", TerminalStyle.Type.Control, TerminalStyle.MutedStrong);
        _message.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _message.ClipText = true;
        status.AddChild(_message);
        foreach (var (k, t) in new[] { ("S", "sketch"), ("C", "component"), ("1-4", "views"), ("DEL", "delete"), ("↑↓←→", "nudge"), ("CTRL Z Y S", "undo, redo, save"), ("ESC", "menu") })
        {
            status.AddChild(TerminalStyle.Kbd(k));
            status.AddChild(TerminalStyle.Text(t, TerminalStyle.Type.Label, TerminalStyle.Muted));
        }
        Refresh();
    }

    private Control TopBar()
    {
        HBoxContainer bar = H(4);
        bar.AddChild(TerminalStyle.Text("LEFT BELOW ", TerminalStyle.Type.Title, TerminalStyle.Ink, glow: true));
        bar.AddChild(TerminalStyle.Text("WORKSHOP  ", TerminalStyle.Type.Title, TerminalStyle.Acc, glow: true));
        _name = Field(Design.Name, 170);
        _name.TextSubmitted += _ => Rename();
        _name.FocusExited += Rename;
        bar.AddChild(_name);
        Key(bar, "new", "Start from a ready unit", () => Open(Page.Templates));
        Key(bar, "open…", "Units built before", () => Open(Page.Saved));
        _save = Key(bar, "save", "Ctrl+S", Save);
        _undo = Key(bar, "undo", "Ctrl+Z", () => Step(-1));
        _redo = Key(bar, "redo", "Ctrl+Y", () => Step(1));
        bar.AddChild(TerminalStyle.Text("  CREATE ", TerminalStyle.Type.Micro, TerminalStyle.Muted));
        Key(bar, "undercarriage", "What it moves on (one per unit)", AddUndercarriage);
        Key(bar, "sketch", "Draw a profile and push it out: a body or a cut", () => Open(Page.Plane));
        Key(bar, "component", "Batteries, sensors, payloads, weapons", () => Open(Page.Components));
        Key(bar, "mirror", "The chosen step again on the other side", AddMirror);
        Key(bar, "pattern", "The chosen step again in a row", AddPattern);
        Key(bar, "parameters", "Named dimensions to use in expressions", () => Open(Page.Parameters));
        bar.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _test = Key(bar, "test track", "Drives the unit in the simulation: speed, turn, the highest step and the steepest ramp", Trial);
        _use = new MainButton("Take it ▸") { TooltipText = "Save it and take it along: the menu has it chosen" };
        _use.Pressed += Use;
        bar.AddChild(_use);
        return bar;
    }

    private HBoxContainer ViewBar()
    {
        HBoxContainer bar = H(3);
        Key(bar, "corner", "1", () => _view.Look(null));
        Key(bar, "top", "2", () => _view.Look(SketchPlane.Top));
        Key(bar, "front", "3", () => _view.Look(SketchPlane.Front));
        Key(bar, "side", "4", () => _view.Look(SketchPlane.Side));
        bar.AddChild(TerminalStyle.Text("  drag orbits, middle button pans, wheel zooms, click picks", TerminalStyle.Type.Label, TerminalStyle.WsMuted));
        return bar;
    }

    private HBoxContainer SketchBar()
    {
        HBoxContainer bar = H(3);
        bar.Visible = false;
        foreach (var (name, tool) in new[] { ("rectangle", ProfileKind.Rectangle), ("circle", ProfileKind.Circle), ("polygon", ProfileKind.Polygon) })
            _tools.Add((Key(bar, name, "", () => { _pad.Use(tool); SketchKeys(); }), tool));
        bar.AddChild(TerminalStyle.Text("  SNAP ", TerminalStyle.Type.Micro, TerminalStyle.WsMuted));
        foreach (float s in new[] { 1f, 5f, 10f })
            _snaps.Add((Key(bar, $"{s:0} mm", "", () => { _pad.Snap = s; SketchKeys(); }), s));
        bar.AddChild(new Control { CustomMinimumSize = new Vector2(20, 0) });
        Key(bar, "extrude ▸", "Enter: push the profile out into a body", () => FinishSketch(BodyOperation.Join)).Shown = RibbonKey.State.Staged;
        Key(bar, "cut ▸", "Take the profile out of the bodies made before it", () => FinishSketch(BodyOperation.Cut)).Shown = RibbonKey.State.Staged;
        Key(bar, "cancel", "Esc", EndSketch);
        _pad.Changed += () => Say("Profile drawn: EXTRUDE makes a body, CUT takes it away. Draw again to replace it");
        return bar;
    }

    private static VBoxContainer V(int gap)
    {
        var v = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        v.AddThemeConstantOverride("separation", gap);
        return v;
    }

    private static HBoxContainer H(int gap)
    {
        var h = new HBoxContainer();
        h.AddThemeConstantOverride("separation", gap);
        return h;
    }

    private static ScrollContainer Scroll(Control c)
    {
        var s = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        s.AddChild(c);
        return s;
    }

    private static RibbonKey Key(Container into, string text, string tip, Action press)
    {
        var k = new RibbonKey(text) { TooltipText = tip, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        k.Pressed += press;
        into.AddChild(k);
        return k;
    }

    private static LineEdit Field(string text, float width)
    {
        var f = new LineEdit { Text = text, CustomMinimumSize = new Vector2(width, 0), SizeFlagsVertical = SizeFlags.ShrinkCenter, SelectAllOnFocus = true, ContextMenuEnabled = false };
        TerminalStyle.Typed(f, TerminalStyle.Type.Input, TerminalStyle.Ink);
        f.AddThemeStyleboxOverride("normal", TerminalStyle.Box(TerminalStyle.Field, TerminalStyle.Line2, 1, 6, 3));
        f.AddThemeStyleboxOverride("focus", TerminalStyle.Box(Colors.Transparent, TerminalStyle.Acc, 1, 6, 3));
        f.AddThemeColorOverride("caret_color", TerminalStyle.Acc);
        f.AddThemeColorOverride("selection_color", TerminalStyle.Acc with { A = 0.35f });
        return f;
    }

    private static Label Text(string s, Color c, TerminalStyle.Type t = TerminalStyle.Type.Control, bool wrap = false)
    {
        Label l = TerminalStyle.Text(s, t, c);
        if (!wrap) return l;
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.CustomMinimumSize = new Vector2(100, 0);
        l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        return l;
    }

    private void Say(string s) => _message.Text = "> " + s;

    // ---- changing the design

    private void Do(RobotDesign next)
    {
        if (ReferenceEquals(next, Design)) return;
        bool atEnd = _marker == Design.Timeline.Count;
        int grown = next.Timeline.Count - Design.Timeline.Count;
        _history.Do(next);
        _marker = atEnd ? next.Timeline.Count : Math.Clamp(_marker + grown, 0, next.Timeline.Count);
        Changed();
    }

    private void Step(int way)
    {
        if (_sketching) return;
        bool atEnd = _marker == Design.Timeline.Count;
        if (way < 0) _history.Undo();
        else _history.Redo();
        _marker = atEnd ? Design.Timeline.Count : Math.Min(_marker, Design.Timeline.Count);
        Changed();
        Say(way < 0 ? "Undone" : "Done again");
    }

    private void Changed()
    {
        _leaveAsked = false;
        _name.Text = Design.Name;
        if (_selected is { } i && Design.Find(i) is null) _selected = null;
        Refresh();
    }

    private void Load(RobotDesign d, bool saved)
    {
        _history = new DesignHistory(d);
        _saved = saved ? d : null;
        _marker = d.Timeline.Count;
        _selected = null;
        _page = Page.Step;
        _trialResult = null;
        Changed();
        Say($"{d.Name} loaded");
    }

    private void Rename()
    {
        string n = _name.Text.Trim();
        if (n.Length == 0) { _name.Text = Design.Name; return; }
        if (n != Design.Name) Do(Design with { Name = n });
    }

    /// <summary>A new step goes in at the marker and gets chosen.</summary>
    private void Add(Feature f)
    {
        int id = Design.NextId;
        _selected = id;
        _page = Page.Step;
        Do(Design.Insert(f with { Id = id }, _marker));
        _sounds?.Play("ui_confirm");
        Say($"{f.Name} added");
    }

    private void AddUndercarriage()
    {
        foreach (Feature f in Design.Timeline)
            if (f is UndercarriageFeature) { Select(f.Id); Say("The unit has an undercarriage: change its kind and size here"); return; }
        _marker = 0;
        Add(Standard(UndercarriageKind.Wheels, new UndercarriageFeature { Name = "Undercarriage" }));
        _marker = Design.Timeline.Count;
        Refresh();
    }

    private static UndercarriageFeature Standard(UndercarriageKind k, UndercarriageFeature f)
    {
        UndercarriageType t = UndercarriageType.Of(k);
        static string Mm(SizeRange r) => Expressions.Text(r.Standard * 1000);
        return f with { Kind = k, Length = Mm(t.Length), Width = Mm(t.Width), Height = Mm(t.Height), Size = Mm(t.Size) };
    }

    /// <summary>The chosen step, if it is one that can be mirrored and repeated.</summary>
    private Feature? Source()
    {
        if (_selected is { } i && Design.Find(i) is { } f and (ExtrudeFeature or ComponentFeature or MirrorFeature or PatternFeature)) return f;
        Say("Choose a body or a component first (click it, or its step in the timeline)");
        _sounds?.Play("ui_deny");
        return null;
    }

    private void AddMirror() { if (Source() is { } f) Add(new MirrorFeature { Name = $"Mirror {f.Name}", Of = f.Id }); }
    private void AddPattern() { if (Source() is { } f) Add(new PatternFeature { Name = $"Row of {f.Name}", Of = f.Id, StepX = "-30" }); }

    private void AddPart(CataloguePart p)
    {
        // on the deck by default, the sensor head in the front face
        double top = _built.Chassis is { } c ? c.BodySize.Z * 500 : 0, nose = _built.Chassis is { } d ? d.BodySize.X * 500 : 0;
        bool head = p.Id == PartCatalogue.Head;
        Add(new ComponentFeature
        {
            Name = p.Name, Part = p.Id,
            X = head ? Expressions.Text(nose + p.Size.X * 500) : "0",
            Z = p.Group == "Power" ? "0" : head ? "10" : Expressions.Text(top + p.Size.Z * 500),
        });
        Say($"{p.Name} on the deck: set where it goes, or nudge it with the arrows (Shift: 1 mm, PgUp and PgDn: height)");
    }

    private void Delete()
    {
        if (_selected is not { } i) return;
        string name = Design.Find(i)?.Name ?? "";
        Do(Design.Remove(i));
        Say($"{name} deleted; Ctrl+Z brings it back");
    }

    /// <summary>Moves the chosen component by so many millimetres; an expression gets the shift added at its end.</summary>
    private void Nudge(double x, double y, double z)
    {
        if (_selected is not { } i || Design.Find(i) is not ComponentFeature c) return;
        static string Moved(string s, double d)
        {
            if (d == 0) return s;
            var plain = new Expressions(Array.Empty<DesignParameter>());
            if (plain.TryEvaluate(s, out double v, out _)) return Expressions.Text(v + d);
            // "width / 2 + 5" and 5 more: take the number at the end along
            int at = Math.Max(s.LastIndexOf(" + ", StringComparison.Ordinal), s.LastIndexOf(" - ", StringComparison.Ordinal));
            if (at > 0 && plain.TryEvaluate(s[(at + 3)..], out double tail, out _) && !s[(at + 3)..].Contains('*') && !s[(at + 3)..].Contains('/'))
            {
                d += s[at + 1] == '-' ? -tail : tail;
                s = s[..at];
            }
            return Math.Abs(d) < 0.005 ? s : $"{s} {(d < 0 ? '-' : '+')} {Expressions.Text(Math.Abs(d))}";
        }
        Do(Design.Replace(c with { X = Moved(c.X, x), Y = Moved(c.Y, y), Z = Moved(c.Z, z) }));
    }

    private void Save()
    {
        Rename();
        if (DesignStore.Save(Design) is { } error) { Say($"Not saved: {error}"); _sounds?.Play("ui_deny"); return; }
        _saved = Design;
        _sounds?.Play("ui_confirm");
        Refresh();
        Say($"{Design.Name} saved");
    }

    private void Use()
    {
        Rename();
        if (_built.Kind is not { } unit)
        {
            Say("It cannot go in yet: see what blocks it on the right");
            _sounds?.Play("ui_deny");
            return;
        }
        Save();
        if (ReferenceEquals(_saved, Design)) Left?.Invoke(unit);
    }

    private void Trial()
    {
        if (_trial is not null) return;
        if (!_built.Ready) { Say("The test track needs a unit without blocking problems"); _sounds?.Play("ui_deny"); return; }
        var unit = _built.Unit!;
        _trialOf = Design;
        _trial = Task.Run(() => DesignTrial.Run(unit));
        Say("On the test track…");
        Totals();
    }

    public override void _Process(double delta)
    {
        if (_trial is not { IsCompleted: true } t) return;
        _trial = null;
        if (t.IsFaulted)
        {
            GD.PushError(t.Exception!.ToString());
            Say("The test track run failed");
            return;
        }
        _trialResult = t.Result;
        Totals();
        Say(ReferenceEquals(_trialOf, Design) ? "Test track done" : "Test track done, for the unit as it was when it started");
    }

    // ---- choosing

    private void Open(Page p)
    {
        if (_sketching) EndSketch();
        _page = p;
        Side();
    }

    private void Select(int id)
    {
        if (_sketching) return;
        _selected = id;
        _page = Page.Step;
        _sounds?.Play("ui_move");
        Refresh();
    }

    private void Marker(int at)
    {
        _marker = Math.Clamp(at, 0, Design.Timeline.Count);
        Refresh();
        Say(_marker == Design.Timeline.Count ? "The whole timeline" : $"Rolled back to step {_marker} of {Design.Timeline.Count}: new steps go in here");
    }

    // ---- sketching

    private void StartSketch(SketchPlane plane, ExtrudeFeature? again)
    {
        _plane = plane;
        _editing = again?.Id;
        _sketching = true;
        _view.Visible = _viewBar.Visible = false;
        _pad.Visible = _sketchBar.Visible = true;
        _pad.Begin(plane, _shown);
        if (again is not null)
        {
            var ex = new Expressions(Design.Parameters);
            float N(string s) => ex.TryEvaluate(s, out double v, out _) ? (float)v : 0;
            var corners = new Vector2[again.Points.Count / 2];
            Vector2 lo = Vector2.Zero, hi = Vector2.Zero;
            for (int i = 0; i < corners.Length; i++)
            {
                corners[i] = new Vector2((float)again.Points[2 * i], (float)again.Points[2 * i + 1]);
                (lo, hi) = (lo.Min(corners[i]), hi.Max(corners[i]));
            }
            _pad.Load(again.Profile, new Vector2(N(again.U), N(again.V)), again.Profile == ProfileKind.Polygon ? hi - lo : new Vector2(N(again.Width), N(again.Height)), corners);
        }
        SketchKeys();
        Say("Drag a rectangle or a circle; a polygon corner by corner, closed on its first corner or with Enter");
    }

    private void SketchKeys()
    {
        foreach (var (k, t) in _tools) k.Shown = _pad.Tool == t ? RibbonKey.State.On : RibbonKey.State.Off;
        foreach (var (k, s) in _snaps) k.Shown = Mathf.IsEqualApprox(_pad.Snap, s) ? RibbonKey.State.On : RibbonKey.State.Off;
    }

    private void EndSketch()
    {
        _sketching = false;
        _editing = null;
        _view.Visible = _viewBar.Visible = true;
        _pad.Visible = _sketchBar.Visible = false;
        Refresh();
    }

    private void FinishSketch(BodyOperation op)
    {
        _pad.Close();
        if (_pad.Drawn is not { } d) { Say("Nothing drawn yet"); _sounds?.Play("ui_deny"); return; }
        static string T(float v) => Expressions.Text(v);
        var points = new double[d.Corners.Length * 2];
        for (int i = 0; i < d.Corners.Length; i++) (points[2 * i], points[2 * i + 1]) = (d.Corners[i].X, d.Corners[i].Y);
        ExtrudeFeature Shape(ExtrudeFeature f) => f with
        {
            Plane = _plane, Profile = d.Kind, U = T(d.Middle.X), V = T(d.Middle.Y), Points = points, Operation = op,
            Width = d.Kind == ProfileKind.Polygon ? f.Width : T(d.Size.X), Height = d.Kind == ProfileKind.Rectangle ? T(d.Size.Y) : f.Height,
        };
        ExtrudeFeature? old = _editing is { } id ? Design.Find(id) as ExtrudeFeature : null;
        // a body from above stands on the deck; a cut goes through everything
        double deck = _built.Chassis is { } c ? c.BodySize.Z * 500 : 0;
        EndSketch();
        if (old is not null) { Do(Design.Replace(Shape(old))); Say($"{old.Name} redrawn"); return; }
        int n = 1;
        foreach (Feature f in Design.Timeline) if (f is ExtrudeFeature) n++;
        Add(Shape(new ExtrudeFeature
        {
            Name = op == BodyOperation.Cut ? $"Cut {n}" : $"Body {n}",
            Offset = op == BodyOperation.Cut ? "-250" : _plane == SketchPlane.Top ? T((float)deck) : "-5",
            Distance = op == BodyOperation.Cut ? "500" : "10",
        }));
    }

    // ---- keys

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: true }) { GetViewport().GuiReleaseFocus(); return; }
        if (e is not InputEventKey { Pressed: true } k) return;
        bool typing = GetViewport().GuiGetFocusOwner() is LineEdit;
        double by = k.ShiftPressed ? 1 : 5;
        switch (k.Keycode)
        {
            case Godot.Key.Escape when typing: GetViewport().GuiReleaseFocus(); break;
            case Godot.Key.Escape when _sketching: EndSketch(); break;
            case Godot.Key.Escape when _page != Page.Step: Open(Page.Step); break;
            case Godot.Key.Escape: Leave(); break;
            case Godot.Key.S when k.CtrlPressed: Save(); break;
            case Godot.Key.Z when k.CtrlPressed && !typing: Step(-1); break;
            case Godot.Key.Y when k.CtrlPressed && !typing: Step(1); break;
            case Godot.Key.Enter or Godot.Key.KpEnter when _sketching: if (!_pad.Close()) FinishSketch(BodyOperation.Join); break;
            case var _ when typing || _sketching: return;
            case Godot.Key.S: Open(Page.Plane); break;
            case Godot.Key.C: Open(Page.Components); break;
            case Godot.Key.Delete: Delete(); break;
            case Godot.Key.Key1: _view.Look(null); break;
            case Godot.Key.Key2: _view.Look(SketchPlane.Top); break;
            case Godot.Key.Key3: _view.Look(SketchPlane.Front); break;
            case Godot.Key.Key4: _view.Look(SketchPlane.Side); break;
            case Godot.Key.Up: Nudge(by, 0, 0); break;
            case Godot.Key.Down: Nudge(-by, 0, 0); break;
            case Godot.Key.Left: Nudge(0, by, 0); break;
            case Godot.Key.Right: Nudge(0, -by, 0); break;
            case Godot.Key.Pageup: Nudge(0, 0, by); break;
            case Godot.Key.Pagedown: Nudge(0, 0, -by); break;
            default: return;
        }
        GetViewport().SetInputAsHandled();
    }

    private void Leave()
    {
        bool changed = _history.CanUndo && !ReferenceEquals(_saved, Design);
        if (changed && !_leaveAsked)
        {
            _leaveAsked = true;
            Say("Not saved. Ctrl+S saves it, Esc again leaves without saving");
            _sounds?.Play("ui_deny");
            return;
        }
        Left?.Invoke(null);
    }

    // ---- showing

    private void Refresh()
    {
        _built = DesignBuilder.Build(Design);
        _shown = _marker == Design.Timeline.Count ? _built : DesignBuilder.Build(Design, _marker);
        _view.Show(_shown, _selected);
        _undo.Disabled = !_history.CanUndo;
        _redo.Disabled = !_history.CanRedo;
        _save.Shown = _history.CanUndo && !ReferenceEquals(_saved, Design) ? RibbonKey.State.Staged : RibbonKey.State.Off;
        Browser();
        Timeline();
        Side();
        Totals();
    }

    private static void Clear(Container c)
    {
        foreach (Node n in c.GetChildren())
        {
            c.RemoveChild(n);
            n.QueueFree();
        }
    }

    private Button Row(string text, bool on, Color colour, Action press)
    {
        var b = new Button { Text = text, FocusMode = FocusModeEnum.None, Alignment = HorizontalAlignment.Left, ClipText = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        TerminalStyle.Typed(b, TerminalStyle.Type.Control, on ? TerminalStyle.AccentInk : colour);
        foreach (string s in new[] { "font_hover_color", "font_pressed_color", "font_hover_pressed_color" }) b.AddThemeColorOverride(s, on ? TerminalStyle.AccentInk : TerminalStyle.Acc);
        foreach (string s in new[] { "normal", "pressed", "hover", "hover_pressed" })
            b.AddThemeStyleboxOverride(s, TerminalStyle.Box(on ? TerminalStyle.Acc : s == "normal" ? Colors.Transparent : TerminalStyle.Acc with { A = 0.16f }, null, 0, 6, 2));
        b.Pressed += press;
        return b;
    }

    private bool HasProblem(int feature)
    {
        foreach (DesignProblem p in _built.Problems) if (p.Feature == feature) return true;
        return false;
    }

    private void Browser()
    {
        Clear(_browser);
        _browser.AddChild(Row($"Parameters ({Design.Parameters.Count})", _page == Page.Parameters, TerminalStyle.Ink, () => Open(Page.Parameters)));
        void Branch(string title, Func<Feature, bool> which)
        {
            var l = new List<Feature>();
            foreach (Feature f in Design.Timeline) if (which(f)) l.Add(f);
            _browser.AddChild(Text($"{title.ToUpperInvariant()} {l.Count}", TerminalStyle.Muted, TerminalStyle.Type.Micro));
            foreach (Feature f in l)
            {
                HBoxContainer h = H(2);
                Feature g = f;
                bool ahead = IndexOf(f.Id) >= _marker;
                h.AddChild(Row("  " + (HasProblem(f.Id) ? "! " : "") + f.Name, f.Id == _selected, HasProblem(f.Id) ? TerminalStyle.Bad : f.Suppressed || ahead ? TerminalStyle.Muted : TerminalStyle.Ink, () => Select(g.Id)));
                h.AddChild(Eye(g));
                _browser.AddChild(h);
            }
        }
        Branch("Undercarriage", f => f is UndercarriageFeature);
        Branch("Bodies and cuts", f => f is ExtrudeFeature);
        Branch("Components", f => f is ComponentFeature);
        Branch("Mirrors and rows", f => f is MirrorFeature or PatternFeature);
    }

    private Button Eye(Feature f)
    {
        Button b = Row(f.Suppressed ? "○" : "●", false, f.Suppressed ? TerminalStyle.Muted : TerminalStyle.MutedStrong, () => Do(Design.Replace(f with { Suppressed = !f.Suppressed })));
        b.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        b.ClipText = false;
        b.TooltipText = f.Suppressed ? "Left out; click to put it back" : "Click to leave it out";
        return b;
    }

    private int IndexOf(int id)
    {
        for (int i = 0; i < Design.Timeline.Count; i++) if (Design.Timeline[i].Id == id) return i;
        return -1;
    }

    private static string Sign(Feature f) => f switch
    {
        UndercarriageFeature => "◎", ExtrudeFeature { Operation: BodyOperation.Cut } => "▢", ExtrudeFeature => "■", ComponentFeature => "◆", MirrorFeature => "◧", _ => "⋯",
    };

    private void Timeline()
    {
        Clear(_timeline);
        foreach (var (t, tip, to) in new (string, string, Func<int>)[] { ("|◀", "Before everything", () => 0), ("◀", "One step back", () => _marker - 1), ("▶", "One step on", () => _marker + 1), ("▶|", "To the end", () => Design.Timeline.Count) })
        {
            RibbonKey k = Key(_timeline, t, tip, () => Marker(to()));
            k.CustomMinimumSize = new Vector2(34, 0);
        }
        _timeline.AddChild(new Control { CustomMinimumSize = new Vector2(8, 0) });
        for (int i = 0; i <= Design.Timeline.Count; i++)
        {
            if (i == _marker) _timeline.AddChild(new ColorRect { Color = TerminalStyle.Acc, CustomMinimumSize = new Vector2(3, 40), SizeFlagsVertical = SizeFlags.ShrinkCenter, TooltipText = "New steps go in here" });
            if (i == Design.Timeline.Count) break;
            Feature f = Design.Timeline[i];
            var b = new RibbonKey($"{Sign(f)}\n{f.Name}") { CustomMinimumSize = new Vector2(62, 42), TooltipText = $"{f.Name}\nRight click: leave it out or put it back", ClipText = false };
            b.AddThemeFontSizeOverride("font_size", 10);
            b.Shown = f.Id == _selected ? RibbonKey.State.On : RibbonKey.State.Off;
            if (HasProblem(f.Id) && f.Id != _selected) b.AddThemeColorOverride("font_color", TerminalStyle.Bad);
            if (f.Suppressed || i >= _marker) b.Modulate = new Color(1, 1, 1, 0.4f);
            b.Pressed += () => Select(f.Id);
            b.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right }) Callable.From(() => Do(Design.Replace(f with { Suppressed = !f.Suppressed }))).CallDeferred(); };
            _timeline.AddChild(b);
        }
    }

    // ---- the page on the right

    private void Side()
    {
        Clear(_side);
        switch (_page)
        {
            case Page.Parameters: ParametersPage(); break;
            case Page.Components: ComponentsPage(); break;
            case Page.Plane: PlanePage(); break;
            case Page.Templates: DesignsPage("Start from", DesignTemplates.All, false); break;
            case Page.Saved: DesignsPage("Open", DesignStore.All(), true); break;
            default: StepPage(); break;
        }
    }

    private void Note(string s, Color? c = null) => _side.AddChild(Text(s, c ?? TerminalStyle.Muted, TerminalStyle.Type.Control, wrap: true));

    /// <summary>A dimension: its expression, and what it comes to when that is not the same.</summary>
    private void Dimension(string label, string unit, string value, Func<string, Feature> change, string hint = "")
    {
        HBoxContainer h = H(6);
        Label l = Text(label, TerminalStyle.MutedStrong);
        l.CustomMinimumSize = new Vector2(112, 0);
        h.AddChild(l);
        LineEdit f = Field(value, 128);
        f.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        f.TooltipText = hint;
        h.AddChild(f);
        Label r = Text("", TerminalStyle.Muted);
        r.CustomMinimumSize = new Vector2(76, 0);
        h.AddChild(r);
        void Shown(string s)
        {
            bool ok = new Expressions(Design.Parameters).TryEvaluate(s, out double v, out string error);
            r.Text = ok ? $"{v:0.##} {unit}" : "?";
            r.TooltipText = error;
            r.AddThemeColorOverride("font_color", ok ? TerminalStyle.Muted : TerminalStyle.Bad);
        }
        Shown(value);
        bool done = false;
        void Commit()
        {
            if (done || f.Text == value) return;
            done = true;
            string s = f.Text;
            // (not from inside the field's own signal: the page is built again)
            Callable.From(() => Do(Design.Replace(change(s)))).CallDeferred();
        }
        f.TextChanged += s => Shown(s);
        f.TextSubmitted += _ => Commit();
        f.FocusExited += Commit;
        _side.AddChild(h);
    }

    private void Choices<T>(string label, IEnumerable<(string Name, T Value)> options, T now, Func<T, Feature> change)
    {
        _side.AddChild(Text(label.ToUpperInvariant(), TerminalStyle.Muted, TerminalStyle.Type.Micro));
        var flow = new HFlowContainer();
        flow.AddThemeConstantOverride("h_separation", 3);
        flow.AddThemeConstantOverride("v_separation", 3);
        foreach (var (name, value) in options)
        {
            T v = value;
            RibbonKey k = Key(flow, name, "", () => Do(Design.Replace(change(v))));
            k.Shown = EqualityComparer<T>.Default.Equals(v, now) ? RibbonKey.State.On : RibbonKey.State.Off;
        }
        _side.AddChild(flow);
    }

    private void StepPage()
    {
        if (_selected is not { } id || Design.Find(id) is not { } f)
        {
            _sideTitle.Text = "Nothing chosen";
            Note("Click a part of the unit, a name in the browser or a step in the timeline to change it.\n\nDimensions are in millimetres and may be expressions: width / 2 - 8, 3 cm + 2, or the names of parameters.");
            return;
        }
        _sideTitle.Text = f.Name;
        foreach (DesignProblem p in _built.Problems) if (p.Feature == id) Note("! " + p.Text, TerminalStyle.Bad);
        switch (f)
        {
            case UndercarriageFeature u:
            {
                UndercarriageType t = UndercarriageType.Of(u.Kind);
                var kinds = new List<(string, UndercarriageKind)>();
                foreach (UndercarriageType k in UndercarriageType.All) kinds.Add((k.Name, k.Kind));
                Choices("Kind", kinds, u.Kind, k => k == u.Kind ? u : Standard(k, u));
                Note(t.Note);
                static string R(SizeRange r) => $"{r.Low * 1000:0} to {r.High * 1000:0} mm";
                Dimension("Length", "mm", u.Length, s => u with { Length = s }, R(t.Length));
                Dimension("Width", "mm", u.Width, s => u with { Width = s }, R(t.Width));
                Dimension("Height", "mm", u.Height, s => u with { Height = s }, R(t.Height));
                Dimension(t.SizeName, "mm", u.Size, s => u with { Size = s }, R(t.Size));
                Note($"Length {R(t.Length)}, width {R(t.Width)}, height {R(t.Height)}, {t.SizeName.ToLowerInvariant()} {R(t.Size)}");
                break;
            }
            case ExtrudeFeature x:
            {
                Choices("Operation", new[] { ("Join", BodyOperation.Join), ("Cut", BodyOperation.Cut) }, x.Operation, o => x with { Operation = o });
                var (un, vn, nn) = x.Plane switch { SketchPlane.Top => ("Forward", "Left", "up"), SketchPlane.Front => ("Left", "Up", "forward"), _ => ("Forward", "Up", "left") };
                Dimension("Distance", "mm", x.Distance, s => x with { Distance = s }, "Negative goes the other way");
                Dimension($"Plane, {nn}", "mm", x.Offset, s => x with { Offset = s }, "Where the sketch lies");
                Dimension(un, "mm", x.U, s => x with { U = s });
                Dimension(vn, "mm", x.V, s => x with { V = s });
                if (x.Profile == ProfileKind.Circle) Dimension("Diameter", "mm", x.Width, s => x with { Width = s });
                if (x.Profile == ProfileKind.Rectangle)
                {
                    Dimension("Width", "mm", x.Width, s => x with { Width = s });
                    Dimension("Height", "mm", x.Height, s => x with { Height = s });
                    Dimension("Corner radius", "mm", x.Corner, s => x with { Corner = s });
                }
                if (x.Operation == BodyOperation.Join)
                {
                    Dimension("Wall", "mm", x.Wall, s => x with { Wall = s }, "0: solid; else hollow with walls this thick");
                    var mats = new List<(string, StructureMaterial)>();
                    foreach (StructureMaterial m in Enum.GetValues<StructureMaterial>()) mats.Add((PartCatalogue.NameOf(m), m));
                    Choices("Material", mats, x.Material, m => x with { Material = m });
                }
                HBoxContainer h = H(4);
                Key(h, "edit sketch", "Draw the profile again", () => StartSketch(x.Plane, x));
                _side.AddChild(h);
                break;
            }
            case ComponentFeature c:
            {
                CataloguePart? p = PartCatalogue.Find(c.Part);
                if (p is not null) Note($"{p.Mass * 1000:0.#} g{(p.Power > 0 ? $", {p.Power:0.##} W" : "")}{(p.CapacityAh > 0 ? $", {p.CapacityAh:0.#} Ah" : "")}, {p.Size.X * 1000:0} × {p.Size.Y * 1000:0} × {p.Size.Z * 1000:0} mm\n{p.Note}");
                Dimension("Forward", "mm", c.X, s => c with { X = s }, "↑ ↓");
                Dimension("Left", "mm", c.Y, s => c with { Y = s }, "← →");
                Dimension("Up", "mm", c.Z, s => c with { Z = s }, "PgUp PgDn");
                if (c.Part == PartCatalogue.Head) Dimension("Looks down", "°", c.Tilt, s => c with { Tilt = s });
                break;
            }
            case MirrorFeature m:
                Note($"Of {Design.Find(m.Of)?.Name}");
                Choices("Across", new[] { ("Left to right", MirrorAxis.LeftRight), ("Front to back", MirrorAxis.FrontBack) }, m.Axis, a => m with { Axis = a });
                break;
            case PatternFeature r:
                Note($"Of {Design.Find(r.Of)?.Name}");
                Dimension("How many", "", r.Count, s => r with { Count = s });
                Dimension("Step forward", "mm", r.StepX, s => r with { StepX = s });
                Dimension("Step left", "mm", r.StepY, s => r with { StepY = s });
                Dimension("Step up", "mm", r.StepZ, s => r with { StepZ = s });
                break;
        }
        HBoxContainer name = H(6);
        Label nl = Text("Name", TerminalStyle.MutedStrong);
        nl.CustomMinimumSize = new Vector2(112, 0);
        name.AddChild(nl);
        LineEdit nf = Field(f.Name, 128);
        nf.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        nf.TextSubmitted += s => { if (s.Trim().Length > 0) Callable.From(() => Do(Design.Replace(f with { Name = s.Trim() }))).CallDeferred(); };
        name.AddChild(nf);
        _side.AddChild(name);
        HBoxContainer row = H(4);
        int at = IndexOf(id);
        Key(row, "◀ earlier", "Move the step one place back", () => Do(Design.Move(id, at - 1)));
        Key(row, "later ▶", "Move the step one place on", () => Do(Design.Move(id, at + 1)));
        Key(row, f.Suppressed ? "put back" : "leave out", "Kept in the timeline either way", () => Do(Design.Replace(f with { Suppressed = !f.Suppressed })));
        Key(row, "delete", "Del", Delete);
        _side.AddChild(row);
    }

    private void ParametersPage()
    {
        _sideTitle.Text = "Parameters";
        Note("Names to use in any dimension. Change one and everything built on it follows.");
        for (int i = 0; i < Design.Parameters.Count; i++)
        {
            int k = i;
            DesignParameter p = Design.Parameters[i];
            HBoxContainer h = H(6);
            Label l = Text(p.Name, TerminalStyle.Ink);
            l.CustomMinimumSize = new Vector2(100, 0);
            l.TooltipText = p.Note;
            l.MouseFilter = MouseFilterEnum.Stop;
            h.AddChild(l);
            LineEdit f = Field(p.Expression, 110);
            f.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            bool done = false;
            void Commit()
            {
                if (done || f.Text == p.Expression) return;
                done = true;
                string s = f.Text;
                Callable.From(() => SetParameters(l => l[k] = p with { Expression = s })).CallDeferred();
            }
            f.TextSubmitted += _ => Commit();
            f.FocusExited += Commit;
            h.AddChild(f);
            bool ok = new Expressions(Design.Parameters).TryEvaluate(p.Expression, out double v, out string error);
            Label r = Text(ok ? $"{v:0.##} mm" : "?", ok ? TerminalStyle.Muted : TerminalStyle.Bad);
            r.TooltipText = error;
            r.CustomMinimumSize = new Vector2(66, 0);
            h.AddChild(r);
            Key(h, "×", "Delete", () => SetParameters(l => l.RemoveAt(k))).CustomMinimumSize = new Vector2(24, 0);
            _side.AddChild(h);
        }
        HBoxContainer add = H(6);
        LineEdit name = Field("", 100), value = Field("", 110);
        name.PlaceholderText = "name";
        value.PlaceholderText = "value";
        value.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        add.AddChild(name);
        add.AddChild(value);
        void New()
        {
            string n = name.Text.Trim();
            if (!Expressions.ValidName(n)) { Say("A name is letters, digits and _, starts with a letter and is not a unit"); _sounds?.Play("ui_deny"); return; }
            foreach (DesignParameter p in Design.Parameters) if (p.Name == n) { Say($"{n} is there already"); _sounds?.Play("ui_deny"); return; }
            string v = value.Text.Trim().Length == 0 ? "0" : value.Text.Trim();
            Callable.From(() => SetParameters(l => l.Add(new DesignParameter(n, v)))).CallDeferred();
        }
        value.TextSubmitted += _ => New();
        Key(add, "add", "", New);
        _side.AddChild(add);
    }

    private void SetParameters(Action<List<DesignParameter>> change)
    {
        var l = new List<DesignParameter>(Design.Parameters);
        change(l);
        Do(Design with { Parameters = l });
    }

    private void ComponentsPage()
    {
        _sideTitle.Text = "Components";
        string group = "";
        foreach (CataloguePart p in PartCatalogue.All)
        {
            if (p.Group != group) _side.AddChild(Text((group = p.Group).ToUpperInvariant(), TerminalStyle.Muted, TerminalStyle.Type.Micro));
            int on = 0;
            foreach (PlacedPart q in _built.Parts) if (q.Part == p) on++;
            CataloguePart part = p;
            Button b = Row($"{p.Name}{(on > 0 ? $"  × {on}" : "")}", false, on >= p.Most ? TerminalStyle.Muted : TerminalStyle.Ink, () => AddPart(part));
            b.TooltipText = p.Note;
            HBoxContainer h = H(6);
            h.AddChild(b);
            h.AddChild(Text(p.CapacityAh > 0 ? $"{p.Mass * 1000:0} g" : $"{p.Mass * 1000:0} g{(p.Power > 0 ? $"  {p.Power:0.0} W" : "")}", TerminalStyle.Muted));
            _side.AddChild(h);
        }
    }

    private void PlanePage()
    {
        _sideTitle.Text = "Sketch on";
        foreach (var (name, plane, note) in new[]
        {
            ("From above", SketchPlane.Top, "decks, masts, bumpers; grows upwards"), ("From the front", SketchPlane.Front, "shields and ploughs; grows forward"),
            ("From the side", SketchPlane.Side, "brackets, skids, tails; grows to the left"),
        })
        {
            SketchPlane p = plane;
            _side.AddChild(Row(name, false, TerminalStyle.Ink, () => StartSketch(p, null)));
            Note("  " + note);
        }
    }

    private void DesignsPage(string title, IReadOnlyList<RobotDesign> designs, bool saved)
    {
        _sideTitle.Text = title;
        if (designs.Count == 0) Note("Nothing saved yet");
        foreach (RobotDesign d in designs)
        {
            BuiltRobot b = DesignBuilder.Build(d);
            RobotDesign e = d;
            _side.AddChild(Row(d.Name, false, TerminalStyle.Ink, () => Load(e, saved)));
            Note($"  {b.Type?.Name ?? "no undercarriage"}, {b.Mass:0.00} kg{(b.Ready ? "" : ", not ready")}");
        }
        if (_history.CanUndo && !ReferenceEquals(_saved, Design)) Note("The unit on the bench is not saved: opening another drops it", TerminalStyle.Bad);
    }

    // ---- what it comes to

    private void Totals()
    {
        Clear(_totals);
        BuiltRobot b = _built;
        void Line(string label, string value, Color? c = null)
        {
            HBoxContainer h = H(6);
            Label l = Text(label, TerminalStyle.Muted);
            l.CustomMinimumSize = new Vector2(112, 0);
            h.AddChild(l);
            h.AddChild(Text(value, c ?? TerminalStyle.Ink));
            _totals.AddChild(h);
        }
        Line("Weight", $"{b.Mass:0.000} kg   bodies {b.StructureMass * 1000:0} g, parts {b.PartsMass * 1000:0} g");
        if (b.Chassis is not null)
        {
            double share = b.Payload > 0 ? b.Load / b.Payload : 0;
            HBoxContainer h = H(6);
            Label l = Text("Load", TerminalStyle.Muted);
            l.CustomMinimumSize = new Vector2(112, 0);
            h.AddChild(l);
            h.AddChild(new DashBar { Value = share, Colour = share > 1 ? TerminalStyle.Bad : TerminalStyle.Acc, SizeFlagsVertical = SizeFlags.ShrinkCenter });
            h.AddChild(Text($"{Math.Max(0, b.Load) * 1000:0} of {b.Payload * 1000:0} g", share > 1 ? TerminalStyle.Bad : TerminalStyle.Ink));
            _totals.AddChild(h);
            Line("Middle of mass", $"{b.CentreOfMass.X * 1000:0.0} fwd, {b.CentreOfMass.Y * 1000:0.0} left, {b.CentreOfMass.Z * 1000:0.0} up");
            if (b.Type!.Kind != UndercarriageKind.Rotors) Line("Tips over at", $"{Mathf.RadToDeg(b.TipSide):0}° sideways, {Mathf.RadToDeg(b.TipForward):0}° forward");
            Line("Power", $"{b.PowerIdle:0.0} W standing, {b.PowerMoving:0.0} W moving");
            Line("Endurance", b.CapacityAh > 0 ? $"{b.Endurance:0} min   {b.CapacityAh:0.#} Ah" : "no battery");
        }
        if (_trial is not null) Line("Test track", "running…", TerminalStyle.MutedStrong);
        else if (_trialResult is { } r)
        {
            bool old = !ReferenceEquals(_trialOf, Design);
            Color c = old ? TerminalStyle.Muted : r.Fell ? TerminalStyle.Bad : TerminalStyle.Ink;
            Line("Test track", $"{r.Speed:0.00} m/s, turns {Mathf.RadToDeg(r.Turn):0}°/s{(r.Fell ? ", fell over" : "")}{(old ? "  (before the change)" : "")}", c);
            if (r.Step is { } s) Line("", $"step {s * 1000:0} mm, ramp {r.Ramp:0}°", c);
        }
        int shown = 0;
        foreach (DesignProblem p in b.Problems)
        {
            if (++shown > 5) { _totals.AddChild(Text($"and {b.Problems.Count - 5} more", TerminalStyle.Muted)); break; }
            _totals.AddChild(Text((p.Blocking ? "! " : "· ") + p.Text, p.Blocking ? TerminalStyle.Bad : TerminalStyle.MutedStrong, TerminalStyle.Type.Control, wrap: true));
        }
        if (b.Problems.Count == 0) _totals.AddChild(Text("Ready to go in", TerminalStyle.Acc));
        _use.Modulate = b.Ready ? Colors.White : new Color(1, 1, 1, 0.45f);
    }

    /// <summary>For screenshots: picks a step by name, or opens a page or a sketch.</summary>
    public void Demo(string what)
    {
        if (what == "sketch") { _pad.Use(ProfileKind.Rectangle); StartSketch(SketchPlane.Top, null); _pad.Load(ProfileKind.Rectangle, new Vector2(-40, 0), new Vector2(120, 90), Array.Empty<Vector2>()); }
        else if (Enum.TryParse(what, true, out Page p)) Open(p);
        else if (what == "trial") Trial();
        else if (what == "take") Use();
        else foreach (Feature f in Design.Timeline) if (f.Name.Equals(what, StringComparison.OrdinalIgnoreCase)) Select(f.Id);
    }
}
