using System;
using Godot;
using LeftBelow.Base;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots.Payloads;

namespace LeftBelow.Game.Terminal;

/// <summary>
/// The small instruments of the unit on one panel: a scope (what the radar, the sonar and the microphones say about
/// what is around the unit, nose up), the thermal picture, and a line of numbers. Only what the base station received.
/// </summary>
public partial class InstrumentPanel : VBoxContainer
{
    private readonly Scope _scope = new();
    private readonly HBoxContainer _pictures;
    private readonly TextureRect _heat;
    private readonly Label _text;
    private readonly Label _warn;
    private readonly Label _signal;
    private readonly DashBar _strength;
    private readonly HBoxContainer _finder;
    private float[]? _heatSeen;

    public InstrumentPanel()
    {
        AddThemeConstantOverride("separation", 8);
        _pictures = new HBoxContainer { CustomMinimumSize = new Vector2(0, 190) };
        _pictures.AddThemeConstantOverride("separation", 10);
        AddChild(_pictures);
        _pictures.AddChild(_scope);
        _heat = new TextureRect
        {
            CustomMinimumSize = new Vector2(200, 150), SizeFlagsHorizontal = SizeFlags.ExpandFill, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TextureFilter = TextureFilterEnum.Nearest,
        };
        _pictures.AddChild(_heat);
        _finder = new HBoxContainer { Visible = false };
        _finder.AddThemeConstantOverride("separation", 10);
        _strength = new DashBar { CustomMinimumSize = new Vector2(170, 12), SizeFlagsVertical = SizeFlags.ShrinkCenter, Colour = LeftBelow.Game.Debug.InstrumentMarksView.ColourOf(MarkKind.Beacon) };
        _signal = TerminalStyle.Text("", TerminalStyle.Type.Kpi, TerminalStyle.Ink);
        _finder.AddChild(_strength);
        _finder.AddChild(_signal);
        AddChild(_finder);
        var v = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        v.AddThemeConstantOverride("separation", 2);
        _text = TerminalStyle.Text("", TerminalStyle.Type.Kpi, TerminalStyle.Ink);
        _warn = TerminalStyle.Text("", TerminalStyle.Type.Button, TerminalStyle.Bad);
        v.AddChild(_text);
        v.AddChild(_warn);
        AddChild(v);
    }

    /// <summary>The first warning now (null: none), for the status line.</summary>
    public string? Warning { get; private set; }

    /// <param name="l">What the unit has on it.</param>
    /// <param name="finder">Somebody looks for a transmitter: how strong it is here.</param>
    public void Show(InstrumentLog log, Loadout l, double now, bool finder)
    {
        _finder.Visible = finder;
        if (finder)
        {
            _strength.Value = log.Beacon is double dbm ? (dbm + 104) / 70 : 0;
            _signal.Text = log.Beacon is double s0 ? $"SIGNAL {s0:F0} dBm {(log.BeaconTrend > 0 ? "▲ closer" : log.BeaconTrend < 0 ? "▼ further" : "■")}" : "SIGNAL none here";
        }
        _scope.Set(log, l, now);
        _scope.Visible = l.Has(InstrumentKind.Sonar) || l.Has(InstrumentKind.Radar) || l.Has(InstrumentKind.Microphone);
        _heat.Visible = l.Has(InstrumentKind.Thermal);
        _pictures.Visible = _scope.Visible || _heat.Visible;
        if (log.Thermal is { } t && !ReferenceEquals(t, _heatSeen))
        {
            _heatSeen = t;
            _heat.Texture = ImageTexture.CreateFromImage(Heat(t, log.ThermalWidth));
        }
        var s = new System.Text.StringBuilder();
        static string Metres(double? d) => d is not double x ? "--" : double.IsInfinity(x) ? "none" : $"{x:F2} m";
        if (l.Has(InstrumentKind.Sonar)) s.Append($"SONAR {Metres(log.Sonar)}  ");
        if (l.Has(InstrumentKind.Rangefinder)) s.Append($"RANGE {Metres(log.Rangefinder)}");
        s.Append('\n');
        if (l.Has(InstrumentKind.WallRadar))
            s.Append(log.Wall is not { } wall ? "WALL --" : double.IsInfinity(wall.Distance) ? "WALL none in reach"
                : $"WALL {(wall.Thick is double thick ? $"{thick * 100:F0} cm" : "· ROCK BEHIND")}{(wall.Bars >= 0 ? " · WEAK" : wall.Hollow ? " · ROOM BEHIND" : "")}{(wall.Bars > 0 || wall.Behind ? "\n" : "")}{(wall.Bars > 0 ? $"BARS {wall.Bars}" : "")}{(wall.Bars > 0 && wall.Behind ? " · " : "")}{(wall.Behind ? "OBJECT BEHIND" : "")}");
        s.Append('\n');
        if (l.Has(InstrumentKind.Microphone)) s.Append($"SOUND {log.SoundLevel ?? 0:F0} dB{(log.Sound is { } b && now - b.Time < 2 ? $" from {Mathf.RadToDeg(-b.Bearing):+0;-0}°" : "")}  ");
        if (l.Has(InstrumentKind.Radar)) s.Append($"RADAR {log.Radar?.Count ?? 0}{(log.RadarUnits.Count > 0 ? $" +{log.RadarUnits.Count} OURS" : "")}");
        s.Append('\n');
        if (l.Has(InstrumentKind.Geiger)) s.Append($"DOSE {log.Dose ?? 0:F1} µSv/h  ");
        if (l.Has(InstrumentKind.Magnetometer)) s.Append($"FIELD {log.Magnetic ?? 0:F0} µT");
        s.Append('\n');
        if (l.Has(InstrumentKind.Environment)) s.Append($"AIR {log.Temperature ?? 0:F1} °C  {log.Humidity ?? 0:F0} %  GAS {log.Gas ?? 0:F0} %");
        _text.Text = System.Text.RegularExpressions.Regex.Replace(s.ToString(), "\n+", "\n").Trim('\n');
        Warning = null;
        foreach (string w in log.Warnings()) { Warning = w; break; }
        _warn.Text = Warning ?? "";
    }

    /// <summary>Cold dark blue through grey to amber, 2 to 12 °C.</summary>
    private static Image Heat(float[] t, int w)
    {
        int h = t.Length / w;
        var img = Image.CreateEmpty(w, h, false, Image.Format.Rgb8);
        var cold = new Color("#1f6fff");
        var mid = new Color("#161a20");
        for (int i = 0; i < t.Length; i++)
        {
            float k = (t[i] - 8.6f) / 3.5f;
            img.SetPixel(i % w, i / w, k < 0 ? mid.Lerp(cold, Mathf.Clamp(-k * 1.6f, 0, 1)) : mid.Lerp(TerminalStyle.Acc, Mathf.Clamp(k, 0, 1)));
        }
        return img;
    }

    /// <summary>Half a circle in front of the unit and a bit behind, 8 m out.</summary>
    private sealed partial class Scope : Control
    {
        private const float Metres = 8;
        private InstrumentLog? _log;
        private Loadout? _load;
        private double _now;

        public Scope()
        {
            CustomMinimumSize = new Vector2(190, 190);
            SizeFlagsHorizontal = SizeFlags.ExpandFill;
        }

        public void Set(InstrumentLog log, Loadout load, double now)
        {
            _log = log;
            _load = load;
            _now = now;
            QueueRedraw();
        }

        public override void _Draw()
        {
            Vector2 c = Size / 2;
            float r = Math.Min(c.X, c.Y) - 2;
            foreach (float k in new[] { 0.5f, 1f }) DrawArc(c, r * k, 0, Mathf.Tau, 40, TerminalStyle.Line2, 1);
            DrawLine(c, c + new Vector2(0, -r), TerminalStyle.Line2, 1);
            if (_log is null || _load is null) return;
            // body bearing (left +), nose up on the scope
            Vector2 At(double bearing, float d) => c + new Vector2(-(float)Math.Sin(bearing), -(float)Math.Cos(bearing)) * d;
            if (_load.Has(InstrumentKind.Sonar) && _log.Sonar is double s && !double.IsInfinity(s))
            {
                float d = r * (float)Math.Min(1, s * Math.Cos(_log.Tilt) / Metres), a = Mathf.DegToRad(13);
                DrawArc(c, d, -Mathf.Pi / 2 - a, -Mathf.Pi / 2 + a, 8, TerminalStyle.Acc, 2);
            }
            if (_log.Sound is { } snd && _now - snd.Time < 2)
            {
                Color k = TerminalStyle.WsSel with { A = (float)(1 - (_now - snd.Time) / 2) };
                DrawArc(c, r - 3, -(float)snd.Bearing - Mathf.Pi / 2 - 0.2f, -(float)snd.Bearing - Mathf.Pi / 2 + 0.2f, 8, k, 5);
            }
            if (_log.Radar is { } radar)
                foreach (RadarTarget t in radar)
                    DrawRect(new Rect2(At(t.Bearing, r * (float)Math.Min(1, t.Range / Metres)) - new Vector2(3, 3), new Vector2(6, 6)), TerminalStyle.Bad);
            foreach (RadarTarget t in _log.RadarUnits)
                DrawRect(new Rect2(At(t.Bearing, r * (float)Math.Min(1, t.Range / Metres)) - new Vector2(3, 3), new Vector2(6, 6)), LeftBelow.Game.Debug.HopperDebugView.UnitColour);
            DrawColoredPolygon(new[] { c + new Vector2(0, -5), c + new Vector2(4, 4), c + new Vector2(-4, 4) }, TerminalStyle.Ink);
        }
    }
}
