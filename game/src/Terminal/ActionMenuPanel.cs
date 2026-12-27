using System;
using Godot;
using LeftBelow.Game.Debug;
using LeftBelow.Sim;

namespace LeftBelow.Game.Terminal;

/// <summary>Something a unit can do here and now.</summary>
/// <param name="Id">The same as long as it is the same thing.</param>
public sealed record UnitAction(string Id, string What, string Where, Action Do);

/// <summary>What the unit could do here, with its arm and by itself, laid out as the six keys over the arrows lie on the keyboard: Insert, Home, Page Up
/// and under them Delete, End, Page Down. A key or a click chooses; R or Esc closes it.</summary>
public partial class ActionMenuPanel : PanelContainer
{
    private readonly RibbonKey[] _cells = new RibbonKey[HopperDebugView.MenuKeys.Length];

    private readonly Label _title;

    /// <param name="choose">Called with the place that was clicked.</param>
    public ActionMenuPanel(Action<int> choose)
    {
        Name = "ActionMenu";
        Visible = false;
        AddThemeStyleboxOverride("panel", TerminalStyle.Box(TerminalStyle.Panel with { A = 0.96f }, TerminalStyle.Acc, 1, 12, 8));
        SetAnchorsPreset(LayoutPreset.CenterBottom);
        GrowHorizontal = GrowDirection.Both;
        GrowVertical = GrowDirection.Begin;
        OffsetTop = OffsetBottom = -116; // (over the tool bar)
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 6);
        AddChild(v);
        _title = TerminalStyle.Text("▌ ACTIONS", TerminalStyle.Type.Legend, TerminalStyle.Acc);
        v.AddChild(_title);
        var grid = new GridContainer { Columns = 3 };
        foreach (string s in new[] { "h_separation", "v_separation" }) grid.AddThemeConstantOverride(s, 5);
        v.AddChild(grid);
        for (int i = 0; i < _cells.Length; i++)
        {
            int slot = i;
            var key = new RibbonKey("") { CustomMinimumSize = new Vector2(210, 48), Alignment = HorizontalAlignment.Left };
            key.Pressed += () => choose(slot);
            grid.AddChild(_cells[i] = key);
        }
        v.AddChild(TerminalStyle.Text("R / B / ESC CLOSE", TerminalStyle.Type.Micro, TerminalStyle.Muted));
    }

    public ActionMenuPanel() : this(_ => { }) { }

    public void Show(HopperDebugView h)
    {
        Visible = h.Menu is not null;
        if (h.Menu is not { } menu) return;
        _title.Text = $"▌ {Tr(h.MenuTitle).ToUpperInvariant()}";
        for (int i = 0; i < _cells.Length; i++)
        {
            string key = HopperDebugView.MenuKeys[i].Name;
            _cells[i].Disabled = menu[i] is null;
            _cells[i].Modulate = new Color(1, 1, 1, menu[i] is null ? 0.35f : 1);
            _cells[i].Text = menu[i] is { } o ? $"{key,-5}{Tr(o.What).ToUpperInvariant()}\n     {Tr(o.Where)}" : key;
        }
    }

    internal static string What(ArmOption o) => (o.Task switch
    {
        ArmTask.OpenDoor => "open door", ArmTask.CloseDoor => "close door", ArmTask.CutWire => "cut wire", ArmTask.Clear => $"cut {o.What}", ArmTask.SealVent => "seal vent", ArmTask.Dismantle => $"dismantle {o.What}", ArmTask.Demolish => $"saw open {o.What}", ArmTask.Rewire => $"repair {o.What}", ArmTask.Tow => $"tow {o.What}", ArmTask.Upright => $"right {o.What}",
        ArmTask.Swap => o.Away <= 0 ? "change own battery" : $"change battery, {o.What}", ArmTask.Load => o.Away <= 0 ? "load self" : $"load {o.What}",
        ArmTask.Repair => o.Away <= 0 ? "repair self" : $"repair {o.What}", _ => $"take {o.What}",
    });

    internal static string Where(ArmOption o)
    {
        if (o.Index < 0 && o.Away <= 0) return "utility pack";
        return Way(o.Away, o.Bearing);
    }

    /// <summary>How far off and on which side.</summary>
    internal static string Way(double away, double bearing)
    {
        double b = Mathf.RadToDeg((float)bearing);
        return $"{away * 100:F0} cm {(b > 20 ? "left" : b < -20 ? "right" : "ahead")}";
    }
}
