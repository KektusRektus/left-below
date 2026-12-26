using System.Collections.Generic;
using Godot;
using LeftBelow.Game.Debug;
using LeftBelow.Sim.Missions;

namespace LeftBelow.Game.Terminal;

/// <summary>The mission's objectives: a checkbox, the text, a dashed progress bar and its note.</summary>
public partial class MissionPanel : VBoxContainer
{
    private readonly List<(Control Row, Control BarRow)> _lines = new();
    private readonly List<(Label Box, Label Text, DashBar Bar, Label Note)> _rows = new();
    private Label _state = null!;

    private readonly Label _salvage;

    public MissionPanel()
    {
        AddThemeConstantOverride("separation", 4);
        _state = TerminalStyle.Text("", TerminalStyle.Type.Micro, TerminalStyle.MutedStrong);
        AddChild(_state);
        AddChild(_salvage = TerminalStyle.Text("", TerminalStyle.Type.Control, TerminalStyle.Ink));
        for (int i = 0; i < 20; i++)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            Label box = TerminalStyle.Text("[ ]", TerminalStyle.Type.Body, TerminalStyle.Acc);
            box.SizeFlagsVertical = SizeFlags.ShrinkBegin;
            Label text = TerminalStyle.Text("", TerminalStyle.Type.Control, TerminalStyle.Ink);
            text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(box);
            row.AddChild(text);
            AddChild(row);
            var bar = new HBoxContainer();
            bar.AddThemeConstantOverride("separation", 8);
            bar.AddChild(new Control { CustomMinimumSize = new Vector2(26, 0) });
            var dash = new DashBar { SizeFlagsVertical = SizeFlags.ShrinkCenter, CustomMinimumSize = new Vector2(110, 10) };
            bar.AddChild(dash);
            Label note = TerminalStyle.Text("", TerminalStyle.Type.Micro, TerminalStyle.Muted);
            bar.AddChild(note);
            AddChild(bar);
            _rows.Add((box, text, dash, note));
            _lines.Add((row, bar));
        }
    }

    public void Show(Mission m, LeftBelow.Sim.Play.Expedition run, int floor)
    {
        int planned = run.Setup.TargetFloor + 1;
        string where = floor >= planned ? $"LEVEL {floor + 1}, UNCHARTED · " : run.Floors > 1 ? $"LEVEL {floor + 1}/{planned} · " : "";
        _state.Text = where + m.Result switch
        {
            MissionResult.Complete => "COMPLETE",
            MissionResult.Failed => "FAILED · " + m.FailReason?.ToUpperInvariant(),
            _ => $"ACTIVE · MAX {Mission.MaxContacts} HITS",
        };
        _state.AddThemeColorOverride("font_color", m.Result == MissionResult.Failed ? TerminalStyle.Bad : TerminalStyle.MutedStrong);
        // (what the run is worth so far: the part in the baskets still has to come out)
        var (items, value) = run.Loaded;
        _salvage.Visible = items > 0 || run.Hauled.Count > 0;
        _salvage.Text = items > 0 && run.Hauled.Count > 0 ? $"SALVAGE {value:F0} · DELIVERED {run.HauledValue:F0}" : items > 0 ? $"SALVAGE {value:F0}" : $"DELIVERED {run.HauledValue:F0}";
        // (the test lab has a long list: a line for each is enough)
        bool many = m.Objectives.Count > 8;
        for (int i = 0; i < _rows.Count; i++)
        {
            var (box, text, bar, note) = _rows[i];
            bool used = i < System.Math.Max(1, m.Objectives.Count);
            (_lines[i].Row.Visible, _lines[i].BarRow.Visible) = (used, used && !many);
            if (i >= m.Objectives.Count) { text.Text = "…"; continue; }
            Objective o = m.Objectives[i];
            box.Text = o.Done ? "[x]" : "[ ]";
            text.Text = many && o.Done ? $"{o.Text} · {o.Note}" : o.Text;
            text.AddThemeColorOverride("font_color", o.Done ? TerminalStyle.Muted : TerminalStyle.Ink);
            bar.Value = o.Progress;
            note.Text = o.Note.ToUpperInvariant();
        }
    }
}

/// <summary>On the training ground: what the instructor says, over the tool bar. It goes on when it was read, or when what it asks
/// for is done.</summary>
public partial class LessonPlate : HudPlate
{
    public const float Wide = 660;
    /// <summary>Letters a second.</summary>
    private const double Pace = 90;

    private readonly Label _title, _say, _keys;
    private readonly RibbonKey _next;
    private Mission.Lesson? _shown;
    private double _said;

    /// <summary>The key or the button for the next one.</summary>
    public event System.Action? Next;

    public LessonPlate() : base(7)
    {
        Visible = false;
        Tone = TerminalStyle.WsEdit;
        CustomMinimumSize = new Vector2(Wide, 0);
        _title = TerminalStyle.Text("", TerminalStyle.Type.Legend, TerminalStyle.WsEdit);
        _say = TerminalStyle.Text("", TerminalStyle.Type.Body, TerminalStyle.Ink);
        _say.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        // (the plate has its size from the first letter on)
        _say.VisibleCharactersBehavior = TextServer.VisibleCharactersBehavior.CharsAfterShaping;
        _keys = TerminalStyle.Text("", TerminalStyle.Type.Control, TerminalStyle.Acc);
        _keys.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _next = new RibbonKey("ENTER continue") { SizeFlagsHorizontal = SizeFlags.ShrinkEnd };
        _next.Pressed += () => Next?.Invoke();
        foreach (Control c in new Control[] { _title, _say, _keys, _next }) Content.AddChild(c);
    }

    public void Show(Mission m, double delta)
    {
        Visible = m.Now is not null && m.Result == MissionResult.Running;
        if (m.Now is not { } now) return;
        if (!ReferenceEquals(now, _shown))
        {
            _shown = now;
            _said = 0;
            _title.Text = $"TRAINING {m.Step.At}/{m.Step.Of}";
            _say.Text = now.Say;
            _keys.Text = now.Keys ?? "";
            _keys.Visible = now.Keys is not null;
        }
        _said += delta * Pace;
        int all = _say.GetTotalCharacterCount();
        _say.VisibleCharacters = _said >= all ? -1 : (int)_said;
        _next.Visible = m.Waits;
    }
}

/// <summary>After the mission: the result and what the unit did, over the map. Enter: next bunker, T: again.</summary>
public partial class ReviewPanel : PanelContainer
{
    private readonly Label _title, _body;
    private Mission? _shownFor;

    public ReviewPanel() : this(false) { }

    public ReviewPanel(bool career)
    {
        Visible = false;
        AddThemeStyleboxOverride("panel", TerminalStyle.Box(TerminalStyle.Panel with { A = 0.97f }, TerminalStyle.Acc, 1, 18, 14));
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 8);
        AddChild(v);
        _title = TerminalStyle.Text("", TerminalStyle.Type.Title, TerminalStyle.Acc, glow: true);
        v.AddChild(_title);
        _body = TerminalStyle.Text("", TerminalStyle.Type.Body, TerminalStyle.Ink);
        v.AddChild(_body);
        var keys = new HBoxContainer();
        keys.AddThemeConstantOverride("separation", 6);
        keys.AddChild(TerminalStyle.Kbd("ENTER"));
        keys.AddChild(TerminalStyle.Text(career ? "DEPOT" : "NEXT SITE  ", TerminalStyle.Type.Micro, TerminalStyle.Muted));
        if (!career)
        {
            keys.AddChild(TerminalStyle.Kbd("T"));
            keys.AddChild(TerminalStyle.Text("RETRY", TerminalStyle.Type.Micro, TerminalStyle.Muted));
        }
        v.AddChild(keys);
    }

    public void Show(HopperDebugView h, LeftBelow.Sim.Play.Expedition run)
    {
        Mission m = h.Mission;
        if (run.Result == MissionResult.Running) { Visible = false; _shownFor = null; return; }
        Visible = true;
        if (ReferenceEquals(_shownFor, m)) return; // written once
        _shownFor = m;
        bool ok = run.Result == MissionResult.Complete;
        _title.Text = ok ? "▌ CONTRACT FULFILLED" : "▌ CONTRACT FAILED";
        _title.AddThemeColorOverride("font_color", ok ? TerminalStyle.Acc : TerminalStyle.Bad);
        AddThemeStyleboxOverride("panel", TerminalStyle.Box(TerminalStyle.Panel with { A = 0.97f }, ok ? TerminalStyle.Acc : TerminalStyle.Bad, 1, 18, 14));
        var r = h.Unit;
        var s = h.Station;
        int contacts = System.Linq.Enumerable.Sum(h.Things, t => t.Breed.Contact ? t.Attacks : 0), sightings = System.Linq.Enumerable.Sum(h.Things, t => t.SeenCount);
        var lines = new List<string>();
        if (!ok) lines.Add("> " + run.FailReason);
        foreach (Objective o in m.Objectives) lines.Add($"{(o.Done ? "[x]" : "[ ]")} {o.Text}{(o.Note.Length > 0 && o.Note != "done" ? $"  ({o.Note})" : "")}");
        lines.Add("");
        lines.Add($"Time            T+{m.EndTime ?? h.World.Time:F0} s");
        lines.Add(h.Walker is { } wk ? $"Steps           {wk.Drive.Steps}" : $"Hops            {h.Robot?.Hops ?? 0}");
        lines.Add($"Battery used    {r.Battery.UsedMah:F0} mAh ({(1 - r.Battery.Soc) * 100:F0} %)");
        lines.Add($"Map             {s.Map.Count} cells, {s.Map.FloorArea():F0} m²");
        if (s.Laser.Count > 0) lines.Add($"Laser           {s.LaserFramesReceived} lines, {s.Laser.Count} points");
        if (s.Photos.Count > 0) lines.Add($"Stills          {s.Photos.Count}");
        lines.Add($"Relays deployed {h.Link.Relays.Count}");
        if (r.StrobeRange > 0) lines.Add($"Strobe flashes  {r.StrobeFlashes}");
        if (h.Walker?.Gun is { } gun) lines.Add($"Shots fired     {gun.Fired}");
        if (run.Setup.Return) lines.Add($"Salvage         {run.Hauled.Count}, value {run.HauledValue:F0}");
        if (run.Floors > 1) lines.Add($"Deepest level   {run.Deepest + 1} of {run.Floors}");
        lines.Add($"Unexplained     {sightings} returns, {contacts} contacts");
        _body.Text = string.Join("\n", lines);
    }
}
