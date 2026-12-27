using LeftBelow.Sim.Robots.Walkers;
using System;
using System.Collections.Generic;
using Godot;
using LeftBelow.Game.Terminal;
using LeftBelow.Sim.Play;

namespace LeftBelow.Game.Menu;

/// <summary>What a unit takes along, item by item, and how much of its load that is. A click takes one more, a right click
/// (or the − beside it) puts one back; what it could not carry any more is dim. Used in the main menu and the depot.</summary>
public partial class PackPanel : VBoxContainer
{
    private readonly Label _load, _none;
    private readonly DashBar _bar;
    private readonly HBoxContainer _head;
    private readonly List<(PackItem Item, HBoxContainer Cell, RibbonKey Key, RibbonKey Less)> _items = new();
    private readonly List<Control> _grids = new();
    private UnitKind? _unit;
    private Pack _pack = Pack.Empty;

    /// <summary>The operator changed it.</summary>
    public event Action<Pack>? Changed;
    /// <summary>One more did not fit.</summary>
    public event Action? Refused;

    private readonly bool _bare;
    private readonly Func<PackItem, int?>? _free;
    private readonly double? _basket;
    private Rack RackOf(UnitKind u) => _basket is { } kg ? u.RackOf(_bare) with { Basket = kg } : u.RackOf(_bare);

    /// <param name="has">Which items there are to choose from.</param>
    /// <param name="bare">Units are as the depot has them, with nothing on (false: as in a quick run).</param>
    /// <param name="basket">What an arm's basket holds (null: as it comes).</param>
    /// <param name="free">How many of it are on the shelves for this unit (null: nobody counts).</param>
    public PackPanel(Func<PackItem, bool> has, bool bare = false, double? basket = null, Func<PackItem, int?>? free = null)
    {
        _free = free;
        _basket = basket;
        _bare = bare;
        AddThemeConstantOverride("separation", 5);
        _head = new HBoxContainer();
        _head.AddThemeConstantOverride("separation", 10);
        AddChild(_head);
        _load = TerminalStyle.Text("", TerminalStyle.Type.Control, TerminalStyle.Ink);
        _bar = new DashBar { CustomMinimumSize = new Vector2(150, 10), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        _head.AddChild(_bar);
        _head.AddChild(_load);
        _head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var clear = new RibbonKey("clear") { TooltipText = "Remove all" };
        clear.Pressed += () => { if (_unit is { } u) Set(Pack.Bare(RackOf(u))); };
        _head.AddChild(clear);
        _none = TerminalStyle.Text("", TerminalStyle.Type.Control, TerminalStyle.Muted);
        AddChild(_none);

        string group = "";
        GridContainer? grid = null;
        foreach (PackItem i in PackItem.All)
        {
            if (!has(i)) continue;
            if (i.Group != group || grid is null)
            {
                group = i.Group;
                Label title = TerminalStyle.Text(group.ToUpperInvariant(), TerminalStyle.Type.Micro, TerminalStyle.Muted);
                AddChild(title);
                grid = new GridContainer { Columns = 3 };
                foreach (string s in new[] { "h_separation", "v_separation" }) grid.AddThemeConstantOverride(s, 4);
                AddChild(grid);
                _grids.Add(title);
                _grids.Add(grid);
            }
            PackItem item = i;
            var cell = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            cell.AddThemeConstantOverride("separation", 2);
            var key = new RibbonKey("") { SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true, Alignment = HorizontalAlignment.Left, TooltipText = Tip.Of(i.Name, i.Id, (i.Most > 1 ? $"Up to {i.Most}. Right click: one less" : "") + (bare && Supply.Of(i) is var (of, each) ? $"{(i.Most > 1 ? "\n" : "")}{each * of.Price} scrap a piece{(of.Spent ? "\nUsed up below" : "")}" : "")) };
            key.Pressed += () => More(item);
            key.GuiInput += e =>
            {
                if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right }) Less(item);
            };
            var less = new RibbonKey("−") { CustomMinimumSize = new Vector2(22, 0), TooltipText = "Remove one" };
            less.Pressed += () => Less(item);
            cell.AddChild(key);
            cell.AddChild(less);
            grid.AddChild(cell);
            _items.Add((i, cell, key, less));
        }
    }

    public PackPanel() : this(_ => true) { }

    public void Show(UnitKind? unit, Pack pack)
    {
        (_unit, _pack) = (unit, pack);
        bool mounts = unit is { AsBuilt: false };
        _head.Visible = mounts;
        foreach (Control g in _grids) g.Visible = mounts;
        _none.Visible = !mounts;
        _none.Text = unit is null ? "-" : unit.AsBuilt ? "Fixed loadout" : "No mounts";
        if (!mounts) return;
        Rack d = RackOf(unit!);
        double kg = pack.MassOn(d), most = d.Payload;
        _load.Text = most < 0.5 ? $"{kg * 1000:F0} OF {most * 1000:F0} G" : $"{kg:F2} OF {most:F2} KG";
        if (kg > 0 && !d.Small) _load.Text += $" · SPEED {WalkerRobot.PaceWith(kg / most) * 100:F0} %";
        if (pack.InBasket() is > 0 and var inside) _load.Text += $" · BASKET {inside:F2} OF {pack.BasketOn(d):F1} KG";
        _bar.Value = most > 0 ? Math.Min(1, kg / most) : 0;
        foreach (var (i, cell, key, less) in _items)
        {
            bool fitted = i.Fitted(d), on = pack.Wears(d, i);
            int n = fitted ? on ? 1 : 0 : pack.Count(i);
            bool more = fitted ? pack.Meets(d, i) : pack.CanAdd(d, i);
            double g = fitted ? 0 : (i.Spare?.Mass ?? i.MassOn(d)) * 1000; // (its own: part of what the unit weighs)
            key.Text = (n > 1 || n > 0 && i.Most > 1 ? $"{n}× " : "") + $"{i.Short} {g:F0} g".ToUpperInvariant();
            // (more than there are: they have to be bought before it goes)
            bool lacks = !fitted && n > 0 && _free?.Invoke(i) is { } there && n > there;
            if (!fitted && _free?.Invoke(i) is { } stock) key.Text += lacks ? " · BUY" : $" · {stock}×";
            key.SelfModulate = lacks ? TerminalStyle.Bad : Colors.White;
            key.Shown = n > 0 ? RibbonKey.State.On : RibbonKey.State.Off;
            cell.Visible = (fitted || i.Fits(d)) && (i.Spare is null || pack.Meets(d, i));
            cell.Modulate = new Color(1, 1, 1, n > 0 || more ? 1 : 0.4f);
            less.Visible = n > 0 && i.Most > 1;
        }
        // (a title over nothing goes with it: spares without an arm)
        for (int k = 0; k + 1 < _grids.Count; k += 2)
        {
            bool any = false;
            foreach (Node c in _grids[k + 1].GetChildren()) any |= c is Control { Visible: true };
            _grids[k].Visible = _grids[k + 1].Visible = any;
        }
    }

    private void More(PackItem i)
    {
        if (_unit is null) return;
        Rack d = RackOf(_unit);
        if (i.Most == 1 && _pack.Wears(d, i)) Set(_pack.Remove(d, i));
        else if (i.Fitted(d) ? _pack.Meets(d, i) : _pack.CanAdd(d, i)) Set(_pack.Add(d, i));
        else Refused?.Invoke();
    }

    private void Less(PackItem i)
    {
        if (_unit is { } u && RackOf(u) is var d && _pack.Wears(d, i)) Set(_pack.Remove(d, i));
    }

    private void Set(Pack p)
    {
        if (_unit is null) return;
        Show(_unit, p);
        Changed?.Invoke(p);
    }

    /// <summary>One line about it: what is on, and the load.</summary>
    public static string Line(UnitKind unit, Pack pack)
    {
        if (unit.AsBuilt) return "as built";
        Rack d = unit.RackOf(false);
        var s = new List<string>();
        foreach (PackItem i in PackItem.All)
            if (pack.Count(i) is > 0 and var n && i.Fits(d)) s.Add((n > 1 ? $"{n}× " : "") + i.Name.ToLowerInvariant());
        foreach (PackItem i in PackItem.All) if (i.Fitted(d) && pack.Out.Contains(i.Id)) s.Add($"no {i.Name.ToLowerInvariant()}");
        return s.Count == 0 ? "empty" : string.Join(", ", s);
    }
}
