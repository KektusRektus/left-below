using System;
using System.Collections.Generic;
using Godot;
using Saltopto.Game.Debug;
using Saltopto.Sim.Robots;
using Saltopto.Sim.Robots.Payloads;
using Saltopto.Sim.Robots.Walkers;
using Saltopto.Sim.Sensors;

namespace Saltopto.Game.Terminal;

/// <summary>
/// The settings ribbon (ct-ribbon): one group per module the unit carries, on pages (sensors that map and see, small
/// instruments, payload) when there are more kinds than one, each with what its choice costs (power, radio). Settings belong to the module, not the robot: a solid key
/// is what runs on the module now; an outlined accent key is staged and goes to that module only with its SEND key (or
/// UPLOAD ALL), a command over the radio each, so without a link nothing changes, and a robot reset forgets it (staged
/// again). Display keys act at once. Reference: the settings panel (reference/index.html, wire()).
/// </summary>
public partial class ModuleBay : PanelContainer
{
    private enum Module { Hop, Tof, Camera, Led, Laser, Lidar, Sonar, Rangefinder, Radar, Microphone, Geiger, Environment, Thermal, Magnetometer, Turret, Siren, Sounder }
    private enum Page { Sensors, Instruments, Payload }

    private HopperDebugView? _session;
    private IRobot? _robot;
    private ModuleSettings _staged = new();
    private string _shape = "";
    private readonly List<(Module Module, Func<ModuleSettings, int> Get, RibbonKey[] Keys)> _rows = new();
    private readonly List<(RibbonKey[] Keys, Func<int> Get)> _localRows = new();
    private readonly List<(Module Module, RibbonKey Send)> _sends = new();
    private readonly List<(Module Module, Label Note)> _costs = new();
    private Label _power = null!, _air = null!, _state = null!;
    private MainButton _upload = null!;
    private StatusDot _stagedDot = null!;
    private HFlowContainer _groups = null!;
    /// <summary>The uplink column, kept at the right edge outside the flow (so it never wraps under the modules).</summary>
    private HBoxContainer _side = null!;
    /// <summary>The page keys, left of the groups (hidden with one page only).</summary>
    private VBoxContainer _tabs = null!;
    private readonly List<(Page Page, Control Panel)> _paged = new();
    private readonly List<(Page Page, RibbonKey Key)> _pageKeys = new();
    private Page _page, _building;
    private double _smoothPower = -1, _tilt;
    private string? _report;

    public override void _Ready()
    {
        AddThemeStyleboxOverride("panel", TerminalStyle.Box(TerminalStyle.Panel, TerminalStyle.Line2, 1));
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 0);
        AddChild(row);
        var side = new MarginContainer();
        foreach (string m in new[] { "margin_left", "margin_right", "margin_top" }) side.AddThemeConstantOverride(m, 6);
        _tabs = new VBoxContainer();
        _tabs.AddThemeConstantOverride("separation", 4);
        side.AddChild(_tabs);
        row.AddChild(side);
        _groups = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _groups.AddThemeConstantOverride("h_separation", 0);
        row.AddChild(_groups);
        _side = new HBoxContainer();
        row.AddChild(_side);
    }

    /// <summary>(Re)builds the groups for the modules in <paramref name="m"/>.</summary>
    private void Build(ModuleSettings m, bool hopper)
    {
        foreach (Node n in _groups.GetChildren()) n.QueueFree();
        foreach (Node n in _side.GetChildren()) n.QueueFree();
        _rows.Clear();
        _localRows.Clear();
        _sends.Clear();
        _costs.Clear();
        _paged.Clear();
        _building = Page.Sensors;

        if (m.Hop is not null)
        {
            VBoxContainer hop = ModuleGroup(Module.Hop, "Drive · hop");
            Row(hop, Module.Hop, "Gait", new[] { "Chain", "Stop" }, c => c.Hop!.Gait == Gait.Stop ? 1 : 0,
                (c, i) => c with { Hop = c.Hop! with { Gait = i == 1 ? Gait.Stop : Gait.Chain } },
                new[] { "Chain hops without a pause: fast", "Settle after every hop: slow, steady" });
            Row(hop, Module.Hop, "Spin/hop", new[] { "0°", "360°", "720°" }, c => c.Hop!.ScanSpin > 3 * Math.PI ? 2 : c.Hop!.ScanSpin > 0 ? 1 : 0,
                (c, i) => c with { Hop = c.Hop! with { ScanSpin = i * 2 * Math.PI } },
                new[] { "No spin in flight", "One turn per hop: the dToF sweeps the room, hops get rougher", "Two turns per hop: more sweep, much rougher" });
            Row(hop, Module.Hop, "Face tgt", new[] { "On", "Off" }, c => c.Hop!.AssistFacesTarget ? 0 : 1,
                (c, i) => c with { Hop = c.Hop! with { AssistFacesTarget = i == 0 } },
                new[] { "Go-to turns the unit towards the target: the sensor looks where it hops", "Go-to hops with the heading it has" });
            SendKey(hop, Module.Hop);
        }

        if (m.Tof is not null)
        {
            VBoxContainer tof = ModuleGroup(Module.Tof, "dToF");
            Row(tof, Module.Tof, "Grid", new[] { "8×8", "4×4" }, c => c.Tof!.Zones == 4 ? 1 : 0,
                (c, i) => c with { Tof = c.Tof! with { Zones = i == 1 ? 4 : 8 } },
                new[] { "64 zones at 15 Hz: detail", "16 zones at 60 Hz: speed, coarse" });
            Row(tof, Module.Tof, "Rate", new[] { "5 Hz", "10 Hz", "Max" }, c => c.Tof!.Rate is > 0 and < 7 ? 0 : c.Tof!.Rate is >= 7 and < 14 ? 1 : 2,
                (c, i) => c with { Tof = c.Tof! with { Rate = i == 0 ? 5 : i == 1 ? 10 : 0 } },
                new[] { "5 frames a second: little data, things that move are easily missed", "10 frames a second", "All the grid allows: 15 a second for 8×8, 60 for 4×4" });
            Row(tof, Module.Tof, "Emitter", new[] { "Std", "Strong" }, c => c.Tof!.Model == TofModel.L8 ? 1 : 0,
                (c, i) => c with { Tof = c.Tof! with { Model = i == 1 ? TofModel.L8 : TofModel.L5 } },
                new[] { "Standard emitter", "Stronger emitter: about 1.7x the range in ambient light, less noise" });
            Row(tof, Module.Tof, "Mode", new[] { "Auto", "Cont" }, c => c.Tof!.Mode == TofRangingMode.Continuous ? 1 : 0,
                (c, i) => c with { Tof = c.Tof! with { Mode = i == 1 ? TofRangingMode.Continuous : TofRangingMode.Autonomous } },
                new[] { "Integrates for the time set below", "Continuous: integrates the whole frame: more range, less noise, smears while turning" });
            Row(tof, Module.Tof, "Integr", new[] { "10 ms", "20 ms", "50 ms" }, c => c.Tof!.IntegrationTime < 0.015 ? 0 : c.Tof!.IntegrationTime < 0.035 ? 1 : 2,
                (c, i) => c with { Tof = c.Tof! with { IntegrationTime = i == 0 ? 0.01 : i == 1 ? 0.02 : 0.05 } },
                new[] { "Short: sharp on the move, shorter range", "Balanced", "Long: further and steadier, smears while turning (4×4 cannot take longer than its frame)" });
            SendKey(tof, Module.Tof);
        }

        if (m.Camera is not null)
        {
            VBoxContainer cam = ModuleGroup(Module.Camera, "CAM");
            Row(cam, Module.Camera, "Res", new[] { "160", "320" }, c => c.Camera!.Resolution == CameraResolution.Qvga ? 1 : 0,
                (c, i) => c with { Camera = c.Camera! with { Resolution = i == 1 ? CameraResolution.Qvga : CameraResolution.Qqvga } },
                new[] { "160×120: fast", "320×240: finer features, slower to process (the still sent is the same size)" });
            Row(cam, Module.Camera, "Every", new[] { "0.5 s", "1 s", "2 s" }, c => c.Camera!.Period < 0.75 ? 0 : c.Camera!.Period < 1.5 ? 1 : 2,
                (c, i) => c with { Camera = c.Camera! with { Period = i == 0 ? 0.5 : i == 1 ? 1 : 2 } },
                new[] { "Two stills a second: more radio and power", "One still a second", "One still every two seconds" });
            Row(cam, Module.Camera, "Max exp", new[] { "15 ms", "30 ms", "60 ms" }, c => c.Camera!.MaxExposure < 0.02 ? 0 : c.Camera!.MaxExposure < 0.045 ? 1 : 2,
                (c, i) => c with { Camera = c.Camera! with { MaxExposure = i == 0 ? 0.015 : i == 1 ? 0.03 : 0.06 } },
                new[] { "Short: sharp while moving, darker and noisier", "Balanced", "Long: brighter and cleaner in the dark, smears if anything moves" });
            Row(cam, Module.Camera, "Max gain", new[] { "4×", "16×", "32×" }, c => c.Camera!.MaxGain < 8 ? 0 : c.Camera!.MaxGain < 24 ? 1 : 2,
                (c, i) => c with { Camera = c.Camera! with { MaxGain = i == 0 ? 4 : i == 1 ? 16 : 32 } },
                new[] { "Low gain: clean but dark", "Balanced", "High gain: sees further into the dark, grainy" });
            Row(cam, Module.Camera, "Tilt", new[] { "−45°", "0°", "+30°", "+60°" }, c => c.Camera!.Tilt < -0.39 ? 0 : c.Camera!.Tilt < 0.26 ? 1 : c.Camera!.Tilt < 0.78 ? 2 : 3,
                (c, i) => c with { Camera = c.Camera! with { Tilt = (i == 0 ? -45 : i == 1 ? 0 : i == 2 ? 30 : 60) * Math.PI / 180 } },
                new[] { "Down at the floor right in front of the unit", "Where the dToF looks: 15° down", "Up: walls and what is on tables", "Far up: ceilings, pipes, openings above. PGUP and PGDN move it in steps of 15°" });
            if (hopper)
                Row(cam, Module.Camera, "Shoot", new[] { "Both", "Apex", "Stand" }, c => (int)c.Camera!.When,
                    (c, i) => c with { Camera = c.Camera! with { When = (CameraWhen)i } },
                    new[] { "Top of the hop while hopping, else standing", "Only at the top of a hop (about 1 m up, looking down)", "Only while standing" });
            SendKey(cam, Module.Camera);
        }

        if (m.Led is not null)
        {
            VBoxContainer led = ModuleGroup(Module.Led, "LED");
            Row(led, Module.Led, "Mode", new[] { "Auto", "On", "Off" }, c => (int)c.Led!.Mode,
                (c, i) => c with { Led = c.Led! with { Mode = (CameraLed)i } },
                new[] { "Lights for a still when it is dark", "Lights for every still", "Never: in the bunker the stills are black, and nothing sees it" });
            Row(led, Module.Led, "Bright", new[] { "Low", "Mid", "High" }, c => c.Led!.Brightness < 0.6 ? 0 : c.Led!.Brightness < 1.4 ? 1 : 2,
                (c, i) => c with { Led = c.Led! with { Brightness = i == 0 ? 0.4 : i == 1 ? LedParams.Default : 2.0 } },
                new[] { "Dim: less power, seen from less far, darker stills", "Standard", "Bright: further and cleaner stills, more power, seen from further away" });
            SendKey(led, Module.Led);
        }

        if (m.Laser is not null)
        {
            VBoxContainer laser = ModuleGroup(Module.Laser, "Line laser");
            Row(laser, Module.Laser, "Res", new[] { "CIF", "SVGA", "UXGA" }, c => (int)c.Laser!.Mode,
                (c, i) => c with { Laser = c.Laser! with { Mode = (LaserMode)i } },
                new[] { "400x300 at 12 fps: quick sweep, coarser line", "800x600 at 5 fps", "1600x1200 at 1.5 fps: slow, finest line" });
            Row(laser, Module.Laser, "Sweep", new[] { "90°", "180°", "360°" }, c => c.Laser!.Sector < 2 ? 0 : c.Laser!.Sector < 4 ? 1 : 2,
                (c, i) => c with { Laser = c.Laser! with { Sector = (i == 0 ? 90 : i == 1 ? 180 : 360) * Math.PI / 180 } },
                new[] { "A quarter turn centred on where it looks", "Half a turn", "All round" });
            SendKey(laser, Module.Laser);
        }

        if (m.Lidar is not null)
        {
            VBoxContainer lidar = ModuleGroup(Module.Lidar, "Lidar");
            Row(lidar, Module.Lidar, "Power", new[] { "On", "Off" }, c => c.Lidar!.On ? 0 : 1,
                (c, i) => c with { Lidar = c.Lidar! with { On = i == 0 } },
                new[] { "Spinning: 10 m all round", "Stopped: saves 4.5 W" });
            Row(lidar, Module.Lidar, "Send", new[] { "250", "500", "1k", "2k" },
                c => c.Lidar!.SendRate < 375 ? 0 : c.Lidar!.SendRate < 750 ? 1 : c.Lidar!.SendRate < 1500 ? 2 : 3,
                (c, i) => c with { Lidar = c.Lidar! with { SendRate = 250 << i } },
                new[] { "250 points a second over the radio: the map grows slowly", "500 points a second", "1000 points a second: a dense cloud, half of the channel",
                    "2000 points a second: nearly all of the channel" });
            Row(lidar, Module.Lidar, "Window", new[] { "Full", "Flat", "Up" }, c => c.Lidar!.FovDown > -0.1 ? 2 : c.Lidar!.FovUp < 0.5 ? 1 : 0,
                (c, i) => c with { Lidar = c.Lidar! with { FovUp = i == 1 ? 0.2618 : Math.PI / 4, FovDown = i == 0 ? -Math.PI / 4 : i == 1 ? -0.2618 : 0 } },
                new[] { "45° up and down: floor, walls and ceiling", "15° up and down: walls far away, all the points in a narrow band", "The horizon and up: pipes, ceilings, holes above" });
            SendKey(lidar, Module.Lidar);
        }

        _building = Page.Instruments;
        void Instrument(Module module, InstrumentKind kind, string title, string[] pace, string[]? ways, string[]? wayTips)
        {
            if (m.Of(kind) is null) return;
            VBoxContainer g = ModuleGroup(module, title);
            Row(g, module, "Rate", new[] { "Off", "Slow", "Norm", "Fast" }, c => !c.Of(kind)!.On ? 0 : c.Of(kind)!.Rate < 0.75 ? 1 : c.Of(kind)!.Rate < 1.5 ? 2 : 3,
                (c, i) => c.With(kind, c.Of(kind)! with { On = i > 0, Rate = i == 1 ? 0.33 : i == 3 ? 2 : 1 }), pace);
            if (ways is not null)
                Row(g, module, "Mode", ways, c => c.Of(kind)!.Alternative ? 1 : 0, (c, i) => c.With(kind, c.Of(kind)! with { Alternative = i == 1 }), wayTips!);
            SendKey(g, module);
        }
        string[] Pace(string slow, string norm, string fast) => new[] { "Switched off: no power, no radio", slow, norm, fast };
        Instrument(Module.Sonar, InstrumentKind.Sonar, "Ultrasonic", Pace("3 pings a second", "10 pings a second", "20 pings a second"),
            new[] { "Wide", "Narrow" }, new[] { "Everything within 13° of straight ahead, to 4 m", "6° only, to 6 m: wires and roots from further away, nothing at the sides" });
        Instrument(Module.Rangefinder, InstrumentKind.Rangefinder, "Rangefinder", Pace("3 readings a second", "10 readings a second", "20 readings a second"), null, null);
        Instrument(Module.Radar, InstrumentKind.Radar, "Radar", Pace("3 looks a second", "10 looks a second", "20 looks a second"),
            new[] { "Norm", "Sens" }, new[] { "To 8 m, few ghosts", "To 11 m, and it often sees what is not there" });
        Instrument(Module.Microphone, InstrumentKind.Microphone, "Microphones", Pace("Listens less than twice a second", "Listens 5 times a second", "Listens 10 times a second"),
            new[] { "Norm", "Sens" }, new[] { "Reports what is clearly louder than the unit", "Also what the unit nearly drowns out: the direction may be well off" });
        Instrument(Module.Geiger, InstrumentKind.Geiger, "Geiger counter", Pace("Counts 3 s: a steady reading", "Counts 1 s", "Counts half a second: quick, jumpy"), null, null);
        Instrument(Module.Environment, InstrumentKind.Environment, "Environment", Pace("Every 3 s", "Every second", "Twice a second"), null, null);
        Instrument(Module.Thermal, InstrumentKind.Thermal, "Thermal camera", Pace("Just over one picture a second", "4 pictures a second", "8 pictures a second"),
            new[] { "Coarse", "Fine" }, new[] { "16×12: little noise", "32×24: shapes, twice the noise, four times the radio" });
        Instrument(Module.Magnetometer, InstrumentKind.Magnetometer, "Magnetometer", Pace("Less than twice a second", "5 times a second", "10 times a second"), null, null);

        _building = Page.Payload;
        if (m.Turret is not null)
        {
            VBoxContainer g = ModuleGroup(Module.Turret, "Turret");
            Row(g, Module.Turret, "Range", new[] { "3 m", "6 m", "9 m" }, c => c.Turret!.Range < 4.5 ? 0 : c.Turret!.Range < 7.5 ? 1 : 2,
                (c, i) => c with { Turret = c.Turret! with { Range = 3 + 3 * i } },
                new[] { "Only what is nearly here: saves rounds", "Standard", "Opens fire early: many misses" });
            Row(g, Module.Turret, "Fire", new[] { "Aimed", "Norm", "Rapid" }, c => c.Turret!.Cycle > 0.5 ? 0 : c.Turret!.Cycle > 0.2 ? 1 : 2,
                (c, i) => c with { Turret = c.Turret! with { Cycle = i == 0 ? 0.8 : i == 1 ? 0.3 : 0.12, Scatter = i == 0 ? 0.015 : i == 1 ? 0.03 : 0.06 } },
                new[] { "Slow and accurate", "Standard", "Fast, half as accurate, soon empty" });
            SendKey(g, Module.Turret);
        }
        if (m.Siren is not null)
        {
            VBoxContainer g = ModuleGroup(Module.Siren, "Siren");
            Row(g, Module.Siren, "Volume", new[] { "Low", "High" }, c => c.Siren!.Range < 4 ? 0 : 1,
                (c, i) => c with { Siren = c.Siren! with { Range = i == 0 ? 3 : 5, Power = i == 0 ? 4 : 9, HeardRange = i == 0 ? 14 : 25 } },
                new[] { "Keeps them 3 m away, heard 14 m away, half the power", "Keeps them 5 m away, heard 25 m away" });
            SendKey(g, Module.Siren);
        }
        if (m.Sounder is not null)
        {
            VBoxContainer g = ModuleGroup(Module.Sounder, "Sounder");
            Row(g, Module.Sounder, "Volume", new[] { "Low", "High" }, c => c.Sounder!.Range < 10 ? 0 : 1,
                (c, i) => c with { Sounder = c.Sounder! with { Range = i == 0 ? 7 : 14, HeardRange = i == 0 ? 6 : 14 } },
                new[] { "Echoes to 7 m, heard 6 m away", "Echoes and heard to 14 m" });
            Row(g, Module.Sounder, "Detail", new[] { "Quick", "Norm", "Fine" }, c => c.Sounder!.Around < 100 ? 0 : c.Sounder!.Around < 200 ? 1 : 2,
                (c, i) => c with { Sounder = c.Sounder! with { Around = i == 0 ? 72 : i == 1 ? 144 : 288, Recharge = i == 0 ? 2 : i == 1 ? 4 : 8 } },
                new[] { "Half the points, ready again in 2 s", "Ready again in 4 s", "Twice the points, ready again in 8 s" });
            SendKey(g, Module.Sounder);
        }
        BuildPages();

        _building = (Page)(-1); // on every page
        VBoxContainer disp = Group("Display", out Label dispNote);
        dispNote.Text = "LOCAL";
        LocalRow(disp, "Map", new[] { "Pts", "Surf", "Both", "Off" },
            () => (int)(_session?.MapView?.Shown ?? BaseMapView.Mode.Points), i => _session?.MapView?.SetMode((BaseMapView.Mode)i));
        LocalRow(disp, "Pts max", new[] { "25k", "50k", "100k", "All" },
            () => System.Array.IndexOf(Budgets, _budget), i => _budget = Budgets[i]);
        LocalRow(disp, "Raster", new[] { "Off", "5", "10", "20", "40" },
            () => System.Array.IndexOf(Rasters, _raster), i => _raster = Rasters[i],
            new[] { "Dots where they were measured", "One dot per 5 cm", "One dot per 10 cm", "One dot per 20 cm", "One dot per 40 cm" });
        LocalRow(disp, "Dots", new[] { "1", "2", "3", "4", "6" },
            () => System.Array.IndexOf(DotSizes, _dot), i => _dot = DotSizes[i]);
        LocalRow(disp, "Near", new[] { "Fine", "Same" }, () => _fineNear ? 0 : 1, i => _fineNear = i == 0,
            new[] { "The nearer a dot, the smaller: what is close does not hide what is behind", "Every dot as big as set" });

        VBoxContainer up = Group("Uplink", out _state, last: true);
        var upPanel = (Control)up.GetParent();
        _groups.RemoveChild(upPanel);
        _side.AddChild(upPanel);
        upPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
        _power = TerminalStyle.Text("", TerminalStyle.Type.Control, TerminalStyle.Ink);
        _air = TerminalStyle.Text("", TerminalStyle.Type.Control, TerminalStyle.Ink);
        up.AddChild(_power);
        up.AddChild(_air);
        up.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        var action = new HBoxContainer();
        action.AddThemeConstantOverride("separation", 10);
        _upload = new MainButton("Upload all") { TooltipText = "Send every staged module's settings to the unit over the radio (a command each)" };
        _upload.Pressed += UploadAll;
        action.AddChild(_upload);
        _stagedDot = new StatusDot { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        action.AddChild(_stagedDot);
        up.AddChild(action);
    }

    /// <summary>One key per page that has something on it.</summary>
    private void BuildPages()
    {
        foreach (Node n in _tabs.GetChildren()) n.QueueFree();
        _pageKeys.Clear();
        var used = new List<Page>();
        foreach (var (p, _) in _paged) if (!used.Contains(p)) used.Add(p);
        // --page=instruments (screenshots)
        foreach (string a in OS.GetCmdlineUserArgs()) if (a.StartsWith("--page=") && Enum.TryParse(a[7..], true, out Page asked)) _page = asked;
        if (!used.Contains(_page)) _page = used.Count > 0 ? used[0] : Page.Sensors;
        ((Control)_tabs.GetParent()).Visible = used.Count > 1;
        foreach (Page p in used)
        {
            var key = new RibbonKey(p switch { Page.Sensors => "Sensors", Page.Instruments => "Instr", _ => "Payload" })
            {
                TooltipText = p switch { Page.Sensors => "What maps and sees", Page.Instruments => "The small instruments", _ => "What it can fire, drop or sound" },
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
            };
            key.Pressed += () => { _page = p; ShowPage(); };
            _tabs.AddChild(key);
            _pageKeys.Add((p, key));
        }
        ShowPage();
    }

    private void ShowPage()
    {
        foreach (var (p, panel) in _paged) panel.Visible = p == _page;
        foreach (var (p, key) in _pageKeys) key.Shown = p == _page ? RibbonKey.State.On : RibbonKey.State.Off;
    }

    /// <summary>A module's group; its cost note is filled in by <see cref="Refresh"/>.</summary>
    private VBoxContainer ModuleGroup(Module m, string title)
    {
        VBoxContainer v = Group(title, out Label note);
        _costs.Add((m, note));
        return v;
    }

    /// <summary>The module's own upload key, under its rows.</summary>
    private void SendKey(VBoxContainer group, Module m)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 3);
        row.AddChild(new Control { CustomMinimumSize = new Vector2(58, 0) });
        var send = new RibbonKey("Send") { TooltipText = "Send this module's staged settings over the radio" };
        send.Pressed += () => { Upload(m); Refresh(); };
        row.AddChild(send);
        group.AddChild(row);
        _sends.Add((m, send));
    }

    /// <summary>A ribbon group (ct-rg): micro label, a cost note, then the key rows; a quiet rule on the right.</summary>
    private VBoxContainer Group(string title, out Label note, bool last = false)
    {
        var p = new PanelContainer();
        StyleBoxFlat box = TerminalStyle.Box(Colors.Transparent, null, 0, 7, 6);
        if (!last) { box.BorderWidthRight = 1; box.BorderColor = TerminalStyle.Line; }
        p.AddThemeStyleboxOverride("panel", box);
        _groups.AddChild(p);
        if ((int)_building >= 0) _paged.Add((_building, p));
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 4);
        p.AddChild(v);
        // title over its cost note (side by side the notes made the ribbon too wide for one row)
        var head = new VBoxContainer();
        head.AddThemeConstantOverride("separation", 0);
        head.AddChild(TerminalStyle.Text(title.ToUpperInvariant(), TerminalStyle.Type.Micro, TerminalStyle.Muted));
        note = TerminalStyle.Text("", TerminalStyle.Type.Micro, TerminalStyle.MutedStrong);
        head.AddChild(note);
        v.AddChild(head);
        return v;
    }

    private void Row(VBoxContainer group, Module module, string label, string[] options, Func<ModuleSettings, int> get,
        Func<ModuleSettings, int, ModuleSettings> set, string[] tips)
    {
        RibbonKey[] keys = AddRow(group, label, options, tips);
        for (int i = 0; i < keys.Length; i++)
        {
            int k = i;
            keys[i].Pressed += () => { _staged = set(_staged, k); Refresh(); };
        }
        _rows.Add((module, get, keys));
    }

    private void LocalRow(VBoxContainer group, string label, string[] options, Func<int> get, Action<int> set, string[]? tips = null)
    {
        RibbonKey[] keys = AddRow(group, label, options, tips);
        for (int i = 0; i < keys.Length; i++)
        {
            int k = i;
            keys[i].Pressed += () => { set(k); Refresh(); };
        }
        _localRows.Add((keys, get));
    }

    private static RibbonKey[] AddRow(VBoxContainer group, string label, string[] options, string[]? tips)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 3);
        Label l = TerminalStyle.Text(label.ToUpperInvariant(), TerminalStyle.Type.Label, TerminalStyle.Muted);
        l.CustomMinimumSize = new Vector2(58, 0);
        l.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        row.AddChild(l);
        var keys = new RibbonKey[options.Length];
        for (int i = 0; i < options.Length; i++)
        {
            keys[i] = new RibbonKey(options[i]) { TooltipText = tips?[i] ?? "" };
            row.AddChild(keys[i]);
        }
        group.AddChild(row);
        return keys;
    }

    /// <summary>Most points of the map drawn (0 = all): far ones are thinned first. Kept across robot
    /// resets and levels.</summary>
    private static readonly int[] Budgets = { 25_000, 50_000, 100_000, 0 };
    private int _budget = 50_000;
    /// <summary>The map's dots: raster [m] (0 = none), width [pixels], near ones smaller. Kept as the budget is.</summary>
    private static readonly double[] Rasters = { 0, 0.05, 0.1, 0.2, 0.4 };
    private static readonly float[] DotSizes = { 1, 2, 3, 4, 6 };
    private double _raster = 0.1;
    private float _dot = 3;
    private bool _fineNear = true;

    /// <summary>The next raster of the map's dots; says which.</summary>
    public string NextRaster()
    {
        _raster = Rasters[(System.Array.IndexOf(Rasters, _raster) + 1) % Rasters.Length];
        return _raster > 0 ? $"Map raster {_raster * 100:F0} cm" : "Map raster off";
    }

    /// <summary>The next size of the map's dots; says which.</summary>
    public string NextDotSize()
    {
        _dot = DotSizes[(System.Array.IndexOf(DotSizes, _dot) + 1) % DotSizes.Length];
        return $"Map dots {_dot:F0} px";
    }

    /// <summary>Which modules a settings record has (the ribbon is rebuilt when it changes).</summary>
    private static string Shape(ModuleSettings m, bool hopper) =>
        $"{hopper}{m.Hop is null}{m.Tof is null}{m.Camera is null}{m.Led is null}{m.Laser is null}{m.Lidar is null}{m.Turret is null}{m.Siren is null}{m.Sounder is null}" +
        string.Concat(Array.ConvertAll(Enum.GetValues<InstrumentKind>(), k => m.Of(k) is null ? "0" : "1"));

    /// <summary>Follow the terminal's current session; a new unit starts with its own defaults, so whatever differs
    /// from the console is staged again.</summary>
    public void Attach(HopperDebugView session)
    {
        _session = session;
        if (session.MapView is { } mv) (mv.Cloud.Budget, mv.Cloud.Raster, mv.Cloud.Dot, mv.Cloud.FineNear) = (_budget, _raster, _dot, _fineNear);
        IRobot unit = session.Unit;
        if (ReferenceEquals(unit, _robot)) return;
        bool first = _robot is null;
        _robot = unit;
        ModuleSettings now = unit.Modules;
        string shape = Shape(now, session.Robot is not null);
        if (shape != _shape)
        {
            _shape = shape;
            Build(now, session.Robot is not null);
            _staged = now;
        }
        else if (first) _staged = now;
        else if (_staged != now) _report = "Unit restarted with its defaults: settings staged again";
        _smoothPower = -1;
        Refresh();
    }

    /// <summary>The latest report for the status bar, once.</summary>
    public string? TakeReport()
    {
        string? r = _report;
        _report = null;
        return r;
    }

    private static InstrumentKind KindOf(Module m) => Enum.Parse<InstrumentKind>(m.ToString());

    private static string Title(Module m) => m switch
    {
        Module.Hop => "Drive", Module.Tof => "dToF", Module.Camera => "CAM", Module.Led => "LED", Module.Laser => "Laser", Module.Lidar => "Lidar",
        Module.Sonar => "Ultrasonic", Module.Microphone => "Microphones", Module.Geiger => "Geiger counter", Module.Thermal => "Thermal camera", _ => m.ToString(),
    };

    /// <summary>One module's staged settings go up (a command over the radio); false if nothing was staged or no ack.</summary>
    private bool Upload(Module m)
    {
        if (_session is null || _robot is null) return false;
        ModuleSettings applied = _robot.Modules;
        int n = Changes(applied, m);
        if (n == 0) { _report = $"{Title(m)} in sync: nothing to send"; return false; }
        if (!_session.Link.SendCommand())
        {
            _report = _session.Link.Down ? $"{Title(m)} upload failed: the network is down" : $"{Title(m)} upload failed: no ack from the unit (link too weak). Retry";
            return false;
        }
        _robot.Configure(m switch
        {
            Module.Hop => applied with { Hop = _staged.Hop },
            Module.Tof => applied with { Tof = _staged.Tof },
            Module.Camera => applied with { Camera = _staged.Camera },
            Module.Led => applied with { Led = _staged.Led },
            Module.Laser => applied with { Laser = _staged.Laser },
            Module.Lidar => applied with { Lidar = _staged.Lidar },
            Module.Turret => applied with { Turret = _staged.Turret },
            Module.Siren => applied with { Siren = _staged.Siren },
            Module.Sounder => applied with { Sounder = _staged.Sounder },
            _ => applied.With(KindOf(m), _staged.Of(KindOf(m))),
        });
        _report = $"{Title(m)} settings uploaded: {n} change{(n == 1 ? "" : "s")} acknowledged";
        return true;
    }

    private void UploadAll()
    {
        if (_robot is null) return;
        int sent = 0, staged = 0;
        foreach (Module m in Enum.GetValues<Module>())
        {
            if (Changes(_robot.Modules, m) == 0) continue;
            staged++;
            if (Upload(m)) sent++;
        }
        if (staged == 0) _report = "Settings in sync: nothing to send";
        else if (sent < staged) _report = $"Uploaded {sent} of {staged} modules: no ack for the rest (link too weak). Retry";
        else _report = $"Settings uploaded to {sent} module{(sent == 1 ? "" : "s")}";
        Refresh();
    }

    private int Changes(ModuleSettings applied, Module? only = null)
    {
        int n = 0;
        foreach (var (m, get, _) in _rows)
            if ((only is null || m == only) && get(_staged) != get(applied)) n++;
        return n;
    }

    /// <summary>While it works nothing is read.</summary>
    public Debug.SimThread? Runner { get; set; }

    public override void _Process(double delta)
    {
        if (_robot is null || _session is null || Runner is { Busy: true }) return;
        _smoothPower = _smoothPower < 0 ? _robot.Power.Total : _smoothPower + (_robot.Power.Total - _smoothPower) * Math.Min(1, delta / 3);
        Refresh();
    }

    /// <summary>The unit's electronics (camera and LED power figures) and battery size.</summary>
    private (HopperParams Electronics, double CapacityAh) Hardware() => _session switch
    {
        { Robot: { } h } => (h.Params, h.Params.CapacityAh),
        { Walker: { } w } => (w.Params.Electronics, w.Params.CapacityAh),
        _ => (new HopperParams(), 0.3),
    };

    private void Refresh()
    {
        if (_robot is null || _session is null) return;
        ModuleSettings applied = _robot.Modules;
        // the camera also tilts with its own keys: the ribbon follows
        if (applied.Camera is { } now0 && now0.Tilt != _tilt)
        {
            _tilt = now0.Tilt;
            if (_staged.Camera is { } cam) _staged = _staged with { Camera = cam with { Tilt = _tilt } };
        }
        foreach (var (_, get, keys) in _rows)
        {
            int want = get(_staged), now = get(applied);
            for (int i = 0; i < keys.Length; i++)
                keys[i].Shown = i == now ? RibbonKey.State.On : i == want ? RibbonKey.State.Staged : RibbonKey.State.Off;
        }
        foreach (var (keys, get) in _localRows)
        {
            int sel = get();
            for (int i = 0; i < keys.Length; i++) keys[i].Shown = i == sel ? RibbonKey.State.On : RibbonKey.State.Off;
        }
        foreach (var (m, send) in _sends) send.Shown = Changes(applied, m) > 0 ? RibbonKey.State.Staged : RibbonKey.State.Off;
        int changes = Changes(applied);
        _stagedDot.Shown = changes > 0 ? StatusDot.State.Live : StatusDot.State.Off;
        _state.Text = changes == 0 ? "IN SYNC" : $"{changes} STAGED";

        // what the staged settings cost, and how that differs from what runs now
        var (hw, capacity) = Hardware();
        double delta = 0, air = 0;
        foreach (var (m, note) in _costs)
        {
            double w = 0, kbit = 0, w0 = 0;
            switch (m)
            {
                case Module.Tof when _staged.Tof is { } t:
                    w = TofOptics.Power(t);
                    w0 = TofOptics.Power(applied.Tof!);
                    kbit = TofKbit(t);
                    air += _session.Link.Air(TofBytes(t)) / TofOptics.From(t).Period;
                    break;
                case Module.Camera when _staged.Camera is { } c:
                    var led = _staged.Led ?? new LedParams();
                    (w, kbit) = CameraCost(c, led, hw);
                    w0 = CameraCost(applied.Camera!, applied.Led ?? led, hw).W;
                    air += _session.Link.Air(16 + 20 * 15 * 2 + 2500) / c.Period;
                    break;
                case Module.Led when _staged.Led is { } l:
                    note.Text = l.Mode == CameraLed.Off ? "DARK" : $"{l.Power(hw.PowerCameraLed):F2} W LIT · SEEN {l.SeenRange:F0} M";
                    continue;
                case Module.Lidar when _staged.Lidar is { } d:
                    w = d.On ? d.Power : 0;
                    w0 = applied.Lidar!.On ? applied.Lidar.Power : 0;
                    kbit = d.On ? (64 / d.PacketPeriod + 7 * d.SendRate) * 8 / 1000 : 0;
                    if (d.On) air += _session.Link.Air(64 + 7 * d.SendRate * d.PacketPeriod) / d.PacketPeriod;
                    break;
                case Module.Turret when _staged.Turret is { } tu:
                    note.Text = $"{tu.Power:F1} W WATCHING · KEY 5";
                    continue;
                case Module.Siren when _staged.Siren is { } si:
                    note.Text = $"{si.Power:F0} W SOUNDING · KEY 4";
                    continue;
                case Module.Sounder when _staged.Sounder is { } so:
                    note.Text = $"HEARD {so.HeardRange:F0} M · KEY 8";
                    continue;
                case >= Module.Sonar and <= Module.Magnetometer when _staged.Of(KindOf(m)) is { } set:
                    InstrumentParams part = InstrumentParams.Of(KindOf(m));
                    w = part.Power * set.Power;
                    delta += w - part.Power * applied.Of(part.Kind)!.Power;
                    note.Text = set.On ? $"{w:F2} W · {set.Rate / part.Period:0.#} HZ" : "OFF";
                    continue;
                case Module.Hop:
                    note.Text = _staged.Hop is { ScanSpin: > 0 } ? "MAP + · HOPS −" : "";
                    continue;
                default:
                    continue;
            }
            delta += w - w0;
            note.Text = $"{w:F2} W · {kbit:F0} KBIT/S";
        }
        double power = Math.Max(0.1, _smoothPower + delta);
        double whLeft = _robot.Battery.Soc * capacity * 3.7;
        _power.Text = $"POWER  {power:F2} W · {whLeft / power * 60:F0} min left";
        var link = _session.Link;
        air /= Math.Max(0.05, 1 - link.PacketErrorRate);
        _air.Text = link.Down ? $"NETWORK DOWN {link.DownUntil - _session.World.Time:F0} S" : $"AIR    up to {air * 100:F0} % of the channel{(air > 1 ? ": TOO MUCH" : "")}";
        _air.TooltipText = "Above 100 % the network falls within seconds and takes a while to come back. A weak link eats more, a fibre next to nothing";
        _air.AddThemeColorOverride("font_color", air > 0.85 || link.Down ? TerminalStyle.Bad : TerminalStyle.Ink);
    }

    /// <summary>dToF frame on the air: header, a status byte per zone, about 1.2 targets of 5 bytes per zone.</summary>
    private static double TofBytes(TofParams p) => 36 + p.Zones * p.Zones * 7;

    private static double TofKbit(TofParams p) => TofBytes(p) * 8 / TofOptics.From(p).Period / 1000;


    /// <summary>Average camera power (idle plus the busy time and LED of one still per period) and its radio rate.</summary>
    private static (double W, double Kbit) CameraCost(CameraParams c, LedParams l, HopperParams p)
    {
        bool led = l.Mode == CameraLed.On || (l.Mode == CameraLed.Auto && c.Ambient < 0.3);
        int w = c.Width, h = c.Height;
        double tGrab = (w > 200 ? 0.05 : 0.03) * (led ? 2 : 1.3) + 0.002;
        double tTot = tGrab + w * h * c.CyclesPerPixel / 240e6 + w * h * 2 / 40e6 + 0.003;
        double watt = p.PowerCameraIdle + (p.PowerCameraActive * tTot + (led ? l.Power(p.PowerCameraLed) * tGrab : 0)) / c.Period;
        int gy = (int)Math.Round(c.TilesX * 0.75);
        return (watt, (16 + c.TilesX * gy * 2 + 2500) * 8 / c.Period / 1000);
    }
}

/// <summary>A ribbon key (ct-rb): outline, ink text; hover: accent outline and a 16 % accent fill; on: solid accent
/// with accent-ink text; staged: accent outline and text, 16 % fill.</summary>
public partial class RibbonKey : Button
{
    public enum State { Off, On, Staged }

    private State _state = (State)(-1);

    public RibbonKey(string text)
    {
        Text = text.ToUpperInvariant();
        FocusMode = FocusModeEnum.None;
        CustomMinimumSize = new Vector2(46, 0);
        TerminalStyle.Typed(this, TerminalStyle.Type.Control, TerminalStyle.Ink);
        Shown = State.Off;
    }

    public RibbonKey() : this("") { }

    public State Shown
    {
        get => _state;
        set
        {
            if (value == _state) return;
            _state = value;
            Color acc = TerminalStyle.Acc, fill16 = acc with { A = 0.16f };
            (Color bg, Color border, Color text) = value switch
            {
                State.On => (acc, acc, TerminalStyle.AccentInk),
                State.Staged => (fill16, acc, acc),
                _ => (Colors.Transparent, TerminalStyle.Line2, TerminalStyle.Ink),
            };
            AddThemeStyleboxOverride("normal", TerminalStyle.Box(bg, border, 1, 7, 3));
            AddThemeStyleboxOverride("pressed", TerminalStyle.Box(bg, border, 1, 7, 3));
            AddThemeStyleboxOverride("hover", TerminalStyle.Box(value == State.On ? acc : fill16, acc, 1, 7, 3));
            AddThemeStyleboxOverride("hover_pressed", TerminalStyle.Box(value == State.On ? acc : fill16, acc, 1, 7, 3));
            foreach (string c in new[] { "font_color", "font_pressed_color", "font_hover_color", "font_hover_pressed_color" })
                AddThemeColorOverride(c, text);
        }
    }
}

/// <summary>The primary button (ct-main): accent outline and text, bold with wide tracking, a double frame (a gap in
/// the ground, then line2); on hover it fills with the accent and glows.</summary>
public partial class MainButton : Button
{
    public MainButton(string text)
    {
        Text = text.ToUpperInvariant();
        FocusMode = FocusModeEnum.None;
        TerminalStyle.Typed(this, TerminalStyle.Type.Button, TerminalStyle.Acc);
        StyleBoxFlat normal = TerminalStyle.Box(Colors.Transparent, TerminalStyle.Acc, 1, 14, 9);
        StyleBoxFlat hover = TerminalStyle.Box(TerminalStyle.Acc, TerminalStyle.Acc, 1, 14, 9);
        hover.ShadowColor = TerminalStyle.Glow;
        hover.ShadowSize = 6;
        AddThemeStyleboxOverride("normal", normal);
        AddThemeStyleboxOverride("hover", hover);
        AddThemeStyleboxOverride("pressed", hover);
        AddThemeStyleboxOverride("hover_pressed", hover);
        AddThemeColorOverride("font_hover_color", TerminalStyle.AccentInk);
        AddThemeColorOverride("font_pressed_color", TerminalStyle.AccentInk);
        AddThemeColorOverride("font_hover_pressed_color", TerminalStyle.AccentInk);
    }

    public MainButton() : this("") { }

    public override void _Draw()
    {
        if (IsHovered()) return;
        // inset frame: 2 px of ground, then a 1 px line2 rule inside the accent outline
        var r = new Rect2(Vector2.Zero, Size);
        DrawRect(r.Grow(-1.5f), TerminalStyle.Bg, false, 2);
        DrawRect(r.Grow(-3.5f), TerminalStyle.Line2, false, 1);
    }
}
