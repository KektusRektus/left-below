using System;
using System.Collections.Generic;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Radio;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim;

/// <summary>A fibre lying behind a unit, from the way in to its spool. It is never wound back.</summary>
public sealed class Fibre
{
    private readonly List<Vec3> _path = new();
    /// <summary>Where it lies, from the base station on.</summary>
    public IReadOnlyList<Vec3> Path => _path;
    /// <summary>Still on the spool [m].</summary>
    public double Left { get; internal set; }
    public bool Whole { get; internal set; } = true;
    /// <summary>What broke it.</summary>
    public string? Cut { get; internal set; }

    /// <summary>From a save.</summary>
    internal static Fibre Of(Play.FibreState s)
    {
        var f = new Fibre { Left = s.Left, Whole = s.Whole, Cut = s.Cut };
        f._path.AddRange(s.Path);
        return f;
    }

    internal void Lay(Vec3 p)
    {
        if (_path.Count > 0)
        {
            double l = (p - _path[^1]).Length;
            if (l < 0.12) return;
            Left -= l;
        }
        _path.Add(p);
    }

    /// <summary>It lies within <paramref name="r"/> of <paramref name="at"/> (its last metre, just off the spool, does not count).</summary>
    public bool Near(Vec3 at, double r)
    {
        for (int i = 0; i < _path.Count - 8; i++) if (MathUtil.Hypot(_path[i].X - at.X, _path[i].Y - at.Y) < r && Math.Abs(_path[i].Z - at.Z) < 0.6) return true;
        return false;
    }
}

/// <summary>Fibres: laid as the unit goes, broken by blasts, shutting doors and creatures that step on them.</summary>
public sealed partial class World
{
    private readonly Rng _fibreRng = new(6277);
    /// <summary>Chance a second that a creature standing on a fibre breaks it.</summary>
    public const double TreadBreak = 0.05;

    public void TieFibre(WalkerRobot w, Vec3 at)
    {
        if (w.Params.Loadout.Fibre is not { } p) return;
        w.Fibre = new Fibre { Left = p.Length };
        w.Fibre.Lay(OnFloor(at) + new Vec3(0, 0, 0.01));
        if (w.Radio is { } r) r.Wired = true;
    }

    /// <summary>The operator lets the fibre go: the unit is free of it, on the radio.</summary>
    public bool ReleaseFibre(WalkerRobot w)
    {
        if (w.Fibre is not { Whole: true }) return false;
        Snap(w, "released");
        return true;
    }

    private void Snap(WalkerRobot w, string why)
    {
        if (w.Fibre is not { Whole: true } f) return;
        f.Whole = false;
        f.Cut = why;
        f.Left = 0;
        if (w.Radio is { } r) r.Wired = false;
        Report(new WorldEvent(Time, "fibre", w.Position));
    }

    /// <summary>Every radio that was ever on this floor (a relay stays when its unit is gone).</summary>
    private readonly List<RadioLink> _links = new();

    private void StepFibres(double dt)
    {
        foreach (WalkerRobot w in _walkers)
        {
            if (w.Fibre is not { Whole: true } f) continue;
            if (w.Radio is { Wired: false } r) r.Wired = true;
            f.Lay(OnFloor(w.Position) + new Vec3(0, 0, 0.01));
            if (f.Left <= 0) { Snap(w, "spool ran out"); continue; }
            foreach (Thing th in _things)
                if (!th.Dead && th.Moving && f.Near(th.Position with { Z = 0 }, 0.12) && _fibreRng.NextDouble() < TreadBreak * th.Breed.Chew * dt) { Snap(w, "trampled"); break; }
            foreach (DoorState d in _doors)
                if (d.State == Door.Shut && Time - d.MovedAt < 0.1 && d.MovedAt > 0 && f.Near(d.Door.At, 0.3)) { Snap(w, "door closed on it"); break; }
        }
        // a unit on a fibre is a base station for the others
        foreach (IRobot r in _units)
        {
            if (r.Radio is not { } link) continue;
            Vec3? node = null;
            foreach (WalkerRobot w in _walkers)
                if (!ReferenceEquals(w, r) && w.Armed && w.Fibre is { Whole: true }) { node = w.Position + new Vec3(0, 0, 0.12); break; }
            link.SetWiredNode(node);
        }
        StepMesh();
        // and every relay carries every unit
        if (_links.Count < 2) return;
        foreach (RadioLink l in _links)
        {
            var others = new List<Vec3>();
            foreach (RadioLink o in _links) if (!ReferenceEquals(o, l)) others.AddRange(o.Relays);
            l.SetShared(others);
        }
    }

    /// <summary>One network: every unit whose radio works passes on what the others send. One that is destroyed, has no
    /// power or is jammed does not.</summary>
    private void StepMesh()
    {
        if (_units.Count < 2 && _links.Count < 2) return;
        foreach (IRobot r in _units)
        {
            if (r.Radio is not { } link) continue;
            var mates = new List<RadioMate>();
            foreach (IRobot o in _units)
                if (!ReferenceEquals(o, r) && o.Radio is { } on && o.Integrity > 0 && o.Battery.Soc > 0.001 && Time >= on.JamUntil && !on.Down)
                    mates.Add(new RadioMate(on, o.Position + new Vec3(0, 0, 0.08), on.ExtraLoss));
            link.SetMates(mates);
        }
    }
}
