using System;
using System.Collections.Generic;
using Godot;
using LeftBelow.Game.Terminal;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Play;

namespace LeftBelow.Game.Menu;

/// <summary>The depot's shelves: what there is of everything, what the team as it is chosen would take of it, and what one more costs.</summary>
public partial class StoreScreen : HBoxContainer
{
    /// <summary>So many more of it (fewer: sold).</summary>
    public event Action<Supply, int>? Asked;

    public StoreScreen() { }

    /// <param name="taken">What the team would take along, by what it is kept under.</param>
    public StoreScreen(Career c, IReadOnlyDictionary<string, int> taken)
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;
        AddThemeConstantOverride("separation", 12);
        Table(c, taken, "Modules", 1.15f, Supply.Modules);
        Table(c, taken, "Ammunition, batteries", 1, Supply.Batteries, Supply.Ammunition, Supply.Consumables);
    }

    private void Table(Career c, IReadOnlyDictionary<string, int> taken, string legend, float wide, params string[] groups)
    {
        var panel = new TerminalPanel(legend) { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsStretchRatio = wide };
        AddChild(panel);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        panel.Content.AddChild(scroll);
        var v = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        v.AddThemeConstantOverride("separation", 9);
        scroll.AddChild(v);
        int locked = 0;
        foreach (string group in groups)
        {
            GridContainer? grid = null;
            foreach (Supply s in Supply.All)
            {
                if (s.Group != group) continue;
                int have = c.Stock.Count(s);
                bool sold = s.Offered(c);
                if (!sold && have == 0) { locked++; continue; }
                if (grid is null)
                {
                    v.AddChild(TerminalStyle.Text(group.ToUpperInvariant(), TerminalStyle.Type.Micro, TerminalStyle.Muted));
                    grid = new GridContainer { Columns = 5 };
                    grid.AddThemeConstantOverride("h_separation", 14);
                    grid.AddThemeConstantOverride("v_separation", 4);
                    v.AddChild(grid);
                }
                int goes = taken.GetValueOrDefault(s.Id);
                bool lacks = goes > have;
                string about = s.Id.StartsWith("spare_") ? "" : Tip.Of(s.Name, s.Id);
                Cell(grid, s.Name, have > 0 ? TerminalStyle.Ink : TerminalStyle.MutedStrong, 190, about);
                Cell(grid, $"{have}×", have > 0 ? TerminalStyle.Acc : TerminalStyle.Muted, 46, "In stores");
                Cell(grid, goes > 0 ? $"team {goes}" : "", lacks ? TerminalStyle.Bad : TerminalStyle.MutedStrong, 74, "The team as chosen takes this many");
                var buy = new RibbonKey(s.Lot > 1 ? $"+{s.Lot} for {s.Lot * s.Price}" : $"+1 for {s.Price}") { CustomMinimumSize = new Vector2(104, 0), TooltipText = $"{s.Price} scrap a piece" };
                if (!sold || s.Lot * s.Price > c.Scrap) buy.Modulate = new Color(1, 1, 1, 0.4f);
                buy.Pressed += () => Asked?.Invoke(s, s.Lot);
                grid.AddChild(buy);
                int off = Math.Min(s.Lot, have);
                var sell = new RibbonKey(off > 0 ? $"sell {off}" : "sell") { TooltipText = $"Pays {Math.Floor(off * s.Back):0}" };
                if (off == 0) sell.Modulate = new Color(1, 1, 1, 0.4f);
                sell.Pressed += () => Asked?.Invoke(s, -Math.Max(1, off));
                grid.AddChild(sell);
            }
        }
        if (locked == 0) return;
        Label more = TerminalStyle.Text($"{locked} more in the tech tree", TerminalStyle.Type.Control, TerminalStyle.Muted);
        v.AddChild(more);
    }

    private static void Cell(GridContainer into, string text, Color colour, float wide, string tip)
    {
        Label l = TerminalStyle.Text(text, TerminalStyle.Type.Body, colour);
        l.CustomMinimumSize = new Vector2(wide, 0);
        l.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        l.TooltipText = tip;
        l.MouseFilter = MouseFilterEnum.Pass;
        into.AddChild(l);
    }
}
