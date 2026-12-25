using System;
using System.Collections.Generic;
using LeftBelow.Sim.Protocol;

namespace LeftBelow.Base;

public enum AlertLevel { Caution, Warning, Critical }

/// <summary>Something the operator should know now.</summary>
/// <param name="Cue">The sound that goes with it.</param>
public sealed record Alert(string Id, AlertLevel Level, string Text, string Cue)
{
    public double Since { get; internal set; }
    /// <summary>The operator has heard it: it stays on the screen but keeps quiet until it gets worse.</summary>
    public bool Silenced { get; internal set; }
    internal double SoundedAt = double.NegativeInfinity;
}

/// <summary>What the terminal knows of the unit.</summary>
/// <param name="Loss">Share of packets lost.</param>
/// <param name="Battery">0 to 1.</param>
/// <param name="Integrity">1 whole, 0 destroyed.</param>
public readonly record struct UnitReadings(bool Linked, double Loss, int RelaysLeft, double Battery, double Integrity, bool Fallen, bool Trapped)
{
    /// <summary>Somebody asks on its channel who it is: seconds until they open fire (0: they do); null: nobody.</summary>
    public double? Challenged { get; init; }
}

/// <summary>
/// The alarms of the terminal: which are on, how bad each is, and which sounds next. They sound one at a time, the worst
/// first; a caution once, the others again and again until the operator silences them. Without a link nothing new is
/// known of the unit, so its alarms stay as they were.
/// </summary>
public sealed class AlertBoard
{
    /// <summary>A warning sounds again after this [s], a critical one after that; two sounds are at least this far apart.</summary>
    public const double WarningEvery = 12, CriticalEvery = 5, Apart = 1.6;

    private readonly List<Alert> _on = new();
    private UnitReadings _last;
    private double _heard = double.NegativeInfinity, _weakSince = double.NaN, _hitUntil, _movedAt = double.NegativeInfinity, _closeUntil;
    private double _whole = 1, _closest;
    private bool _everLinked;
    private object? _radarSeen;

    /// <summary>What is on now, the worst first.</summary>
    public IReadOnlyList<Alert> Active => _on;

    /// <summary>Another unit: start afresh. <paramref name="integrity"/> is what it already lost, which is no new hit.</summary>
    public void Reset(double integrity)
    {
        _on.Clear();
        _whole = integrity;
        _weakSince = double.NaN;
        _hitUntil = _closeUntil = 0;
        _movedAt = _heard = double.NegativeInfinity;
        _everLinked = false;
        _radarSeen = null;
    }

    /// <summary>The operator heard them all.</summary>
    public void Silence()
    {
        foreach (Alert a in _on) a.Silenced = true;
    }

    /// <returns>The sound to play now, or null.</returns>
    public string? Update(double now, UnitReadings r, InstrumentLog log)
    {
        var want = new List<Alert>();
        void On(string id, AlertLevel level, string text, string cue) => want.Add(new Alert(id, level, text, cue));
        bool Was(string id, AlertLevel atLeast = AlertLevel.Caution) => _on.Exists(a => a.Id == id && a.Level >= atLeast);

        _everLinked |= r.Linked;
        UnitReadings u = r.Linked || !_everLinked ? r : _last with { Linked = false, Integrity = r.Integrity <= 0 ? 0 : _last.Integrity };
        _last = u;
        if (u.Integrity <= 0) On("lost", AlertLevel.Critical, "UNIT LOST", "alarm_unit_lost");
        else if (_everLinked)
        {
            if (!r.Linked) On("link", AlertLevel.Warning, "LINK LOST", "alarm_link");
            else
            {
                if (u.Loss > (Was("link") ? 0.15 : 0.35)) { if (double.IsNaN(_weakSince)) _weakSince = now; }
                else _weakSince = double.NaN;
                if (now - _weakSince > 1.5) On("link", AlertLevel.Caution, u.RelaysLeft > 0 ? "LINK WEAK. DEPLOY RELAY (X)" : "LINK WEAK", "alarm_link");
            }

            // (a few hundredths of difference before one goes off again: a reading on the edge must not chatter)
            if (u.Battery < (Was("battery", AlertLevel.Critical) ? 0.12 : 0.10)) On("battery", AlertLevel.Critical, $"BATTERY {u.Battery * 100:F0} %", "alarm_battery_critical");
            else if (u.Battery < (Was("battery") ? 0.27 : 0.25)) On("battery", AlertLevel.Caution, $"BATTERY {u.Battery * 100:F0} %. RETURN", "alarm_battery");

            if (_whole - u.Integrity >= 0.03) { _whole = u.Integrity; _hitUntil = now + 4; }
            else if (u.Integrity > _whole) _whole = u.Integrity; // repaired
            double hurt = (1 - u.Integrity) * 100;
            if (u.Integrity < 0.35) On("damage", AlertLevel.Critical, $"DAMAGE {hurt:F0} %", "alarm_damage_critical");
            else if (now < _hitUntil) On("damage", AlertLevel.Warning, $"IMPACT. DAMAGE {hurt:F0} %", "alarm_damage");
            if (r.Linked && u.Challenged is double left)
                On("sentry", left > 0 ? AlertLevel.Warning : AlertLevel.Critical, left > 0 ? $"IFF CHALLENGE. FIRE IN {Math.Ceiling(left):F0} s" : "UNDER FIRE", left > 0 ? "alarm_sentry" : "alarm_damage_critical");
            if (u.Trapped) On("stance", AlertLevel.Critical, "UNIT SNAGGED", "alarm_trapped");
            else if (u.Fallen) On("stance", AlertLevel.Warning, "UNIT DOWN", "alarm_fallen");

            if (log.Gas > (Was("gas", AlertLevel.Critical) ? 70 : 80)) On("gas", AlertLevel.Critical, "GAS EXPLOSIVE. NO IGNITION", "alarm_gas_critical");
            else if (log.Gas > (Was("gas") ? 15 : 20)) On("gas", AlertLevel.Warning, $"GAS {log.Gas:F0} % LEL", "alarm_gas");
            if (log.Dose > (Was("dose", AlertLevel.Critical) ? 1700 : 2000)) On("dose", AlertLevel.Critical, "RADIATION CRITICAL", "alarm_radiation_critical");
            else if (log.Dose > (Was("dose") ? 40 : 50)) On("dose", AlertLevel.Warning, $"RADIATION {log.Dose:F0} µSv/h", "alarm_radiation");
            if (log.Magnetic > (Was("field") ? 80 : 90)) On("field", AlertLevel.Caution, "MAGNETIC. HEADING UNRELIABLE", "alarm_magnetic");
            Radar(now, log);
            if (now < _closeUntil) On("contact", _closest < 2.5 ? AlertLevel.Warning : AlertLevel.Caution, $"MOTION {_closest:F1} m", _closest < 2.5 ? "alarm_contact_close" : "alarm_contact");
        }

        foreach (Alert a in want)
        {
            Alert? before = _on.Find(b => b.Id == a.Id);
            a.Since = before?.Since ?? now;
            if (before is null || a.Level > before.Level) continue; // new, or worse: it may sound at once
            a.Silenced = before.Silenced;
            a.SoundedAt = before.SoundedAt;
        }
        _on.Clear();
        _on.AddRange(want);
        _on.Sort((a, b) => a.Level != b.Level ? b.Level.CompareTo(a.Level) : a.Since != b.Since ? a.Since.CompareTo(b.Since) : string.CompareOrdinal(a.Id, b.Id));

        if (now - _heard < Apart) return null;
        // what has not sounded yet goes before repeats
        Alert? next = _on.Find(a => !a.Silenced && double.IsNegativeInfinity(a.SoundedAt)) ?? _on.Find(a => !a.Silenced && a.Id != "lost" && now - a.SoundedAt >= Every(a.Level));
        if (next is null) return null;
        next.SoundedAt = _heard = now;
        return next.Cue;
    }

    private static double Every(AlertLevel l) => l switch { AlertLevel.Critical => CriticalEvery, AlertLevel.Warning => WarningEvery, _ => double.PositiveInfinity };

    /// <summary>The radar now and then sees what is not there: two looks within two seconds have to agree.</summary>
    private void Radar(double now, InstrumentLog log)
    {
        if (log.Radar is not { } seen || ReferenceEquals(seen, _radarSeen)) return;
        _radarSeen = seen;
        double near = double.PositiveInfinity;
        foreach (RadarTarget t in seen) if (t.Closing > 0.1) near = Math.Min(near, t.Range);
        if (double.IsInfinity(near)) return;
        if (now - _movedAt < 2) (_closest, _closeUntil) = (near, now + 4);
        _movedAt = now;
    }
}
