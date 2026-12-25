using System.Collections.Generic;
using Godot;
using Saltopto.Game.Debug;
using Saltopto.Sim.Missions;

namespace Saltopto.Game.Terminal;

/// <summary>The mission's objectives: a checkbox, the text, a dashed progress bar and its note.</summary>
public partial class MissionPanel : VBoxContainer
{
    private readonly List<(Control Row, Control BarRow)> _lines = new();
    private readonly List<(Label Box, Label Text, DashBar Bar, Label Note)> _rows = new();
    private Label _state = null!;

    public MissionPanel()
    {
        AddThemeConstantOverride("separation", 4);
        _state = TerminalStyle.Text("", TerminalStyle.Type.Micro, TerminalStyle.MutedStrong);
        AddChild(_state);
        for (int i = 0; i < 8; i++)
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

    public void Show(Mission m, Saltopto.Sim.Play.Expedition run, int floor)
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
        for (int i = 0; i < _rows.Count; i++)
        {
            var (box, text, bar, note) = _rows[i];
            bool used = i < System.Math.Max(1, m.Objectives.Count);
            _lines[i].Row.Visible = _lines[i].BarRow.Visible = used;
            if (i >= m.Objectives.Count) { text.Text = "…"; continue; }
            Objective o = m.Objectives[i];
            box.Text = o.Done ? "[x]" : "[ ]";
            text.Text = o.Text;
            text.AddThemeColorOverride("font_color", o.Done ? TerminalStyle.Muted : TerminalStyle.Ink);
            bar.Value = o.Progress;
            note.Text = o.Note.ToUpperInvariant();
        }
    }
}

/// <summary>On the training ground: what is to be tried now, and how.</summary>
public partial class LessonPlate : HudPlate
{
    private readonly Label _title, _how;

    public LessonPlate() : base(6)
    {
        Visible = false;
        _title = TerminalStyle.Text("", TerminalStyle.Type.Legend, TerminalStyle.WsEdit);
        _how = TerminalStyle.Text("", TerminalStyle.Type.Body, TerminalStyle.Ink);
        _how.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        Content.AddChild(_title);
        Content.AddChild(_how);
        Tone = TerminalStyle.WsEdit;
    }

    public void Show(Mission m)
    {
        Visible = m.Kind == JobKind.Training && m.Now is not null && m.Result == MissionResult.Running;
        if (m.Now is not { } now) return;
        _title.Text = $"TRAINING {m.Step.At}/{m.Step.Of}";
        _how.Text = now.How;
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

    public void Show(HopperDebugView h, Saltopto.Sim.Play.Expedition run)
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
        foreach (Objective o in m.Objectives) lines.Add($"{(o.Done ? "[x]" : "[ ]")} {o.Text}{(o.Note.Length > 0 ? $"  ({o.Note})" : "")}");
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
