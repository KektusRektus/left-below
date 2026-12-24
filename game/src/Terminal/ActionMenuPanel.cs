using System;
using Godot;
using Saltopto.Game.Debug;
using Saltopto.Sim;

namespace Saltopto.Game.Terminal;

/// <summary>Something a unit can do here and now.</summary>
/// <param name="Id">The same as long as it is the same thing.</param>
public sealed record UnitAction(string Id, string What, string Where, Action Do);

/// <summary>What the unit could do here, with its arm and by itself, laid out as the six keys over the arrows lie on the keyboard: Insert, Home, Page Up
/// and under them Delete, End, Page Down. A key or a click chooses; R or Esc closes it.</summary>
public partial class ActionMenuPanel : PanelContainer
{
    private readonly RibbonKey[] _cells = new RibbonKey[HopperDebugView.MenuKeys.Length];

    /// <param name="choose">Called with the place that was clicked.</param>
    public ActionMenuPanel(Action<int> choose)
    {
        Name = "ActionMenu";
        Visible = false;
        AddThemeStyleboxOverride("panel", TerminalStyle.Box(TerminalStyle.Panel with { A = 0.96f }, TerminalStyle.Acc, 1, 12, 8));
        SetAnchorsPreset(LayoutPreset.CenterBottom);
        GrowHorizontal = GrowDirection.Both;
        GrowVertical = GrowDirection.Begin;
        OffsetTop = OffsetBottom = -14;
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 6);
        AddChild(v);
        v.AddChild(TerminalStyle.Text("▌ WHAT TO DO", TerminalStyle.Type.Legend, TerminalStyle.Acc));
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
        v.AddChild(TerminalStyle.Text("PRESS ITS KEY OR CLICK · R OR ESC CLOSES", TerminalStyle.Type.Micro, TerminalStyle.Muted));
    }

    public ActionMenuPanel() : this(_ => { }) { }

    public void Show(HopperDebugView h)
    {
        Visible = h.Menu is not null;
        if (h.Menu is not { } menu) return;
        for (int i = 0; i < _cells.Length; i++)
        {
            string key = HopperDebugView.MenuKeys[i].Name;
            _cells[i].Disabled = menu[i] is null;
            _cells[i].Modulate = new Color(1, 1, 1, menu[i] is null ? 0.35f : 1);
            _cells[i].Text = menu[i] is { } o ? $"{key,-5}{o.What.ToUpperInvariant()}\n     {o.Where}" : key;
        }
    }

    internal static string What(ArmOption o) => (o.Task switch
    {
        ArmTask.OpenDoor => "open the door", ArmTask.CloseDoor => "shut the door", ArmTask.CutWire => "cut the wire", ArmTask.Tow => $"{o.What}: tow", ArmTask.Upright => $"{o.What}: set upright",
        ArmTask.Repair => o.Away <= 0 ? "this unit: repair" : $"{o.What}: repair", _ => $"take {o.What}",
    });

    internal static string Where(ArmOption o)
    {
        if (o.Index < 0 && o.Away <= 0) return "with the utility pack";
        double b = Mathf.RadToDeg((float)o.Bearing);
        return $"{o.Away * 100:F0} cm {(b > 20 ? "to the left" : b < -20 ? "to the right" : "ahead")}";
    }
}
