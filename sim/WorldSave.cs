using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Payloads;

namespace LeftBelow.Sim;

/// <summary>A floor in the middle of a run, for a save (docs/SAVES.md). What lasts from run to run is in <see cref="Keep"/>.</summary>
public sealed partial class World
{
    /// <summary>The floor without its units.</summary>
    internal SiteState Save(int floor)
    {
        var taken = new List<int>();
        for (int i = 0; i < _taken.Length; i++) if (_taken[i]) taken.Add(i); // (the job's own things too)
        var things = new List<CreatureState>();
        foreach (Creatures.Thing th in _things) things.Add(th.Save());
        var mines = new List<LaidState>();
        foreach (Claymore c in _claymores) mines.Add(new LaidState(c.At, Math.Atan2(c.Facing.Y, c.Facing.X), c.LiveAt, c.Spent));
        var charges = new List<LaidState>();
        foreach (Charge c in _charges) charges.Add(new LaidState(c.At, c.Yaw, c.FiresAt, c.Spent));
        var decoys = new List<LaidState>();
        foreach (Decoy d in _decoys) decoys.Add(new LaidState(d.At, 0, d.Until, false));
        var blows = new List<int>();
        foreach (DoorState d in _doors) blows.Add(d.Blows);
        return new SiteState(Keep(floor) with { Taken = taken, Relays = Array.Empty<Spot>(), Dropped = KeepDropped(true), Lines = KeepLines(true) })
        {
            Time = Time, Steps = Steps, Things = things, Mines = mines, Charges = charges, Decoys = decoys, Blows = blows,
            Unrest = Unrest?.Save() is { } u ? u with { DoorDue = _doorDue, SendDue = _sendDue, KnockDue = _knockDue } : null,
            Shake = _shake, Hush = HushUntil,
            Haunt = _hauntRng is null ? null : new HauntState(_nextStray, _nextStill, _strayed, _pictured) { NextLeave = _nextLeave, NextFigure = double.IsPositiveInfinity(_nextFigure) ? 0 : _nextFigure, Figures = _figures, Passed = RemainsPassed() },
        };
    }

    /// <summary>Makes a freshly generated floor the way it was in the middle of the run, before any unit is on it. Its clock goes on
    /// from there.</summary>
    /// <param name="before">So many of the blasts were there when the run began.</param>
    internal void Resume(SiteState s, BunkerLevel level, int before)
    {
        (Time, Steps) = (s.Time, s.Steps);
        _payloadClock = _hazardClock = _thingClock = _moodClock = _sirenClock = _creakClock = _remainsClock = _hauntDue = _fallClock = _figureClock = _workClock = _coreClock = Time;
        _hazards?.Resume(Time);
        var blasts = new List<Spot>();
        for (int i = before; i < s.Floor.Blasts.Count; i++) blasts.Add(s.Floor.Blasts[i]);
        // (what lay here when the run began is in the save as well, if nobody took it)
        foreach (Dropped d in _put) ((Terrain)Terrain).MovePrim(d.Prim, d.At with { Z = -12 });
        _put.Clear();
        _putLooks.Clear();
        Restore(s.Floor with { Blasts = blasts }, level);
        if (s.Floor.Mains is bool on) Mains = on;
        for (int i = 0; i < _doors.Count && i < s.Blows.Count; i++) _doors[i].Blows = s.Blows[i];
        for (int i = 0; i < _things.Count && i < s.Things.Count; i++) if (_things[i].Breed.Name == s.Things[i].Breed) _things[i].Load(s.Things[i]);
        foreach (Creatures.Thing th in _things) if (th.Dead) _cored.Add(th); // (what broke off lies there already)
        foreach (LaidState l in s.Mines) _claymores.Add(new Claymore { At = l.At, Facing = new Vec3(Math.Cos(l.Yaw), Math.Sin(l.Yaw), 0), LiveAt = l.Until, Spent = l.Spent });
        foreach (LaidState l in s.Charges) _charges.Add(new Charge { At = l.At, Yaw = l.Yaw, FiresAt = l.Until, Spent = l.Spent });
        foreach (LaidState l in s.Decoys) _decoys.Add(new Decoy { At = l.At, Until = l.Until, Next = Time + 1.5 });
        if (s.Unrest is { } u && Unrest is { } mine)
        {
            mine.Load(u);
            (_doorDue, _sendDue, _knockDue) = (u.DoorDue, u.SendDue, u.KnockDue);
        }
        _shake = s.Shake;
        ResumeHush(s.Hush);
        if (s.Haunt is { } h && _hauntRng is not null) (_nextStray, _nextStill, _strayed, _pictured) = (h.NextStray, h.NextStill, h.Strayed, h.Pictured);
        if (s.Haunt is { } g && _figureRng is not null)
        {
            (_nextLeave, _nextFigure, _figures) = (g.NextLeave, g.NextFigure > 0 ? g.NextFigure : double.PositiveInfinity, g.Figures);
            foreach (int i in g.Passed) _passed[i] = Time;
        }
        _events.Clear();
    }

    /// <summary>A unit as it was in the run: standing where it stood, or lying as it lay.</summary>
    internal void Resume(Robots.IRobot r, BodyState s)
    {
        if (s.Limp)
        {
            Robots.Locomotion.LimpBody l = r.Limp ?? r.GoLimp(FloorFor(r));
            l.Place(s.At, s.Attitude);
            r.FollowLimp();
        }
        else r.PutDown(new Vec2(s.At.X, s.At.Y), s.Attitude.Yaw, s.Believed, s.BelievedYaw, s.At.Z);
        r.Load(s);
        if (r is Robots.Walkers.WalkerRobot w)
        {
            w.Hold(LineKind.Fibre, null);
            w.Hold(LineKind.Power, null);
            foreach (SpoolState e in s.Spools)
            {
                if (e.Line == 0) { FitLine(w, e.Kind, e.Left); continue; }
                if (_lines.Find(l => l.Id == e.Line) is not { By: null } mine) continue;
                mine.By = w;
                w.Hold(e.Kind, mine);
                Lift(mine);
            }
            if (s.Fibre is { Whole: true, Path.Count: > 0 } old)
            {
                int id = 1000 * Storey;
                foreach (Line l in _lines) id = Math.Max(id, l.Id);
                var line = Line.Of(new LineState(id + 1, LineKind.Fibre, old.Path, old.Left, null, 0, false, false));
                (line.By, line.WasLive) = (w, true);
                _lines.Add(line);
                w.Hold(line.Kind, line);
            }
        }
        if (s.Radio is { } q) r.Radio?.Restore(q, Time);
    }
}
