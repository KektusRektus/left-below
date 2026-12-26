using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;

namespace LeftBelow.Base;

public enum MarkKind { Radar, Sound, Dose, Gas, Magnetic, Salvage, Door, Unit, Beacon }

/// <summary>Something an instrument told about a place on the map.</summary>
/// <param name="Point">Radar (and Unit: the radar saw one of ours): where it moves; sound: where the unit heard it from; the rest: where it was measured.</param>
/// <param name="Direction">Sound: which way it came from (unit vector); otherwise zero.</param>
/// <param name="Value">Counts, percent, µT; radar: closing speed; salvage: worth; door: 0 shut, 1 rusted, 2 welded; beacon: dBm.</param>
public readonly record struct Mark(MarkKind Kind, Vec3 Point, Vec3 Direction, double Value, double Time)
{
    public string Name { get; init; } = "";
}

/// <summary>
/// The last reading of every small instrument, a minute of counts, and marks on the map: moving radar targets, sound
/// bearings, and the places where dose, gas or field were high. From packets only.
/// </summary>
public sealed partial class InstrumentLog
{
    public const int History = 60;
    private readonly List<Mark> _marks = new();
    private readonly List<double> _counts = new();

    public int Received { get; private set; }
    public double LastTime { get; private set; } = -99;
    public double? Sonar { get; private set; }
    public double? Rangefinder { get; private set; }
    public WallReading? Wall { get; private set; }
    /// <summary>How far up the instruments that look ahead were turned [rad].</summary>
    public double Tilt { get; private set; }
    public IReadOnlyList<RadarTarget>? Radar { get; private set; }
    /// <summary>Of the radar's last look: what moved where one of our own units is.</summary>
    public IReadOnlyList<RadarTarget> RadarUnits { get; private set; } = Array.Empty<RadarTarget>();
    public double? SoundLevel { get; private set; }
    /// <summary>Bearing of the last sound that stood out [rad, body frame, left +] and when.</summary>
    public (double Bearing, double Time)? Sound { get; private set; }
    public double? Counts { get; private set; }
    public IReadOnlyList<double> CountHistory => _counts;
    public double? Temperature { get; private set; }
    public double? Humidity { get; private set; }
    public double? Pressure { get; private set; }
    public double? Gas { get; private set; }
    public double? Magnetic { get; private set; }
    /// <summary>A transmitter that is not one of ours: how strong the unit hears it now [dBm] (null: not at all lately), whether
    /// it gets stronger (1) or weaker (-1), and the strongest it ever was.</summary>
    public double? Beacon { get; private set; }
    public int BeaconTrend { get; private set; }
    public double? Strongest
    {
        get
        {
            double? best = null;
            foreach (Mark m in _marks) if (m.Kind == MarkKind.Beacon && !(m.Value <= best)) best = m.Value;
            return best;
        }
    }
    private double _slow, _fast, _beaconAt = -99;
    public float[]? Thermal { get; private set; }
    public int ThermalWidth { get; private set; }
    public IReadOnlyList<Mark> Marks => _marks;

    /// <summary>Dose rate from the counts [µSv/h] (the tube's calibration, corrected for its dead time).</summary>
    public double? Dose => Counts is double c ? c / Math.Max(0.02, 1 - c * 190e-6) / 2.5 : null;

    /// <summary>Readings that call for a warning, worst first.</summary>
    public IEnumerable<string> Warnings()
    {
        if (Gas > 80) yield return "GAS: NO FLASH, NO FIRE";
        else if (Gas > 20) yield return $"GAS {Gas:F0} % LEL";
        if (Dose > 2000) yield return "RADIATION: LEAVE";
        else if (Dose > 50) yield return "RADIATION";
        if (Magnetic > 90) yield return "MAGNETIC: HEADING UNSURE";
        if (Sonar < 0.35) yield return "CLOSE AHEAD";
    }

    internal void Add(InstrumentPacket p, Vec3 at, Quat q, double time, Func<Vec3, bool>? ours = null)
    {
        Received++;
        LastTime = p.Time;
        double yaw = q.Yaw;
        Vec3 Way(double bearing) => new(Math.Cos(yaw + bearing), Math.Sin(yaw + bearing), 0);
        Tilt = p.Tilt;
        Sonar = p.Sonar ?? Sonar;
        Rangefinder = p.Rangefinder ?? Rangefinder;
        Wall = p.Wall ?? Wall;
        if (p.Radar is { } targets)
        {
            var strange = new List<RadarTarget>();
            var known = new List<RadarTarget>();
            foreach (RadarTarget t in targets)
            {
                Vec3 there = at + Way(t.Bearing) * t.Range;
                bool unit = ours?.Invoke(there) ?? false;
                (unit ? known : strange).Add(t);
                _marks.Add(new Mark(unit ? MarkKind.Unit : MarkKind.Radar, there, Vec3.Zero, t.Closing, p.Time));
            }
            (Radar, RadarUnits) = (strange, known);
        }
        SoundLevel = p.SoundLevel ?? SoundLevel;
        if (p.SoundBearing is double b)
        {
            Sound = (b, p.Time);
            _marks.Add(new Mark(MarkKind.Sound, at, Way(b), p.SoundLevel ?? 0, p.Time));
        }
        if (p.Counts is double c)
        {
            Counts = c;
            _counts.Add(c);
            if (_counts.Count > History) _counts.RemoveAt(0);
            if (Dose > 20) Place(MarkKind.Dose, at, Dose!.Value, p.Time);
        }
        Temperature = p.Temperature ?? Temperature;
        Humidity = p.Humidity ?? Humidity;
        Pressure = p.Pressure ?? Pressure;
        if (p.Gas is double g)
        {
            Gas = g;
            if (g > 10) Place(MarkKind.Gas, at, g, p.Time);
        }
        if (p.Magnetic is double m)
        {
            Magnetic = m;
            if (m > 75) Place(MarkKind.Magnetic, at, m, p.Time);
        }
        if (p.Beacon is double strong) Hear(strong, at, p.Time);
        else if (p.Time - _beaconAt > 3) (Beacon, BeaconTrend) = (null, 0);
        if (p.Thermal is { } th) { Thermal = th; ThermalWidth = p.ThermalWidth; }
        if (p.Finds is { } finds) Note(finds, at, q, p.Time);
        // radar and sound fade, bad places stay on the map
        _marks.RemoveAll(k => k.Kind is MarkKind.Radar or MarkKind.Unit ? p.Time - k.Time > 3 : k.Kind is MarkKind.Sound && p.Time - k.Time > 4);
    }

    private void Hear(double level, Vec3 at, double time)
    {
        // (a single reading jumps about by a few dB)
        if (time - _beaconAt > 3) _slow = _fast = level;
        double dt = Math.Clamp(time - _beaconAt, 0.05, 1);
        _beaconAt = time;
        _fast += (level - _fast) * (1 - Math.Exp(-dt / 0.8));
        _slow += (level - _slow) * (1 - Math.Exp(-dt / 4));
        Beacon = _fast;
        BeaconTrend = _fast > _slow + 1.2 ? 1 : _fast < _slow - 1.2 ? -1 : 0;
        Place(MarkKind.Beacon, at, _fast, time);
    }

    /// <summary>So many marks of a kind are on the map.</summary>
    public int CountOf(MarkKind kind)
    {
        int n = 0;
        foreach (Mark m in _marks) if (m.Kind == kind) n++;
        return n;
    }

    /// <summary>Takes the marks made after <paramref name="time"/> off the map.</summary>
    internal void Forget(double time)
    {
        _marks.RemoveAll(k => k.Time > time);
        Received++; // (the view draws them again)
    }

    /// <summary>What the arm's camera recognised goes on the map; what it no longer sees right in front of it comes off.</summary>
    private void Note(Find[] finds, Vec3 at, Quat q, double time)
    {
        Mat3 r = Mat3.FromQuat(q);
        foreach (Find f in finds)
        {
            Vec3 p = at + r * f.At;
            MarkKind kind = f.Kind == FindKind.Door ? MarkKind.Door : MarkKind.Salvage;
            int i = _marks.FindIndex(k => k.Kind == kind && MathUtil.Hypot(k.Point.X - p.X, k.Point.Y - p.Y) < (kind == MarkKind.Door ? 0.9 : 0.35));
            var mark = new Mark(kind, p, Vec3.Zero, f.Value, time) { Name = f.Name };
            if (i < 0) _marks.Add(mark); else _marks[i] = mark;
        }
        _marks.RemoveAll(k =>
        {
            if (k.Kind is not (MarkKind.Salvage or MarkKind.Door) || k.Time >= time - 1.2) return false;
            Vec3 l = r.TransposeMultiply(k.Point - at);
            double d = MathUtil.Hypot(l.X, l.Y);
            return d < 1.0 && l.X > 0.75 * d;
        });
    }

    /// <summary>One mark per half metre, the highest reading there.</summary>
    private void Place(MarkKind kind, Vec3 at, double value, double time)
    {
        for (int i = 0; i < _marks.Count; i++)
        {
            Mark k = _marks[i];
            if (k.Kind != kind || MathUtil.Hypot(k.Point.X - at.X, k.Point.Y - at.Y) > 0.5) continue;
            if (value > k.Value) _marks[i] = k with { Value = value, Time = time };
            return;
        }
        _marks.Add(new Mark(kind, at, Vec3.Zero, value, time));
    }
}
