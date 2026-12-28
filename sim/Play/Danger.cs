using System.Collections.Generic;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Payloads;

namespace LeftBelow.Sim.Play;

/// <summary>How bad it is, as far as the music is concerned. The later one wins.</summary>
public enum Threat
{
    None,
    /// <summary>Something follows a unit.</summary>
    Stalked,
    /// <summary>Something goes for a unit that is alone.</summary>
    Attacked,
    /// <summary>It may cost more than one unit: the fibre is in danger, or something goes for a unit that has another one near.</summary>
    Closing,
    /// <summary>It may be the end of the run: ticks, or two units attacked within <see cref="Danger.TwoWithin"/> s.</summary>
    Storm,
}

/// <summary>
/// Watches the floors with units on them and says how bad it is. It goes by what is really there, not by what the operator's
/// station knows: like the music, it is for the player only. Nothing in the simulation asks it.
/// </summary>
public sealed class Danger
{
    /// <summary>Attacks on two units so close together are one big one [s]; another unit is near within this distance [m].</summary>
    public const double TwoWithin = 20, Near = 12;
    /// <summary>Whatever walks about so close to a fibre is a danger to it [m].</summary>
    public const double LineReach = 1.2;
    /// <summary>How long each lasts after its last reason is gone [s].</summary>
    public const double HoldStalked = 8, HoldAttacked = 15, HoldBig = 12;
    /// <summary>After a big one a walk along the fibre alone does not start the next so soon [s]. A cut one does.</summary>
    public const double LineRest = 90;

    private readonly double[] _until = new double[5];
    private readonly List<(IRobot Unit, double At)> _struck = new();
    private readonly HashSet<Line> _whole = new(); // (looked up only)
    private double _clock, _lineFrom;

    public Threat Now { get; private set; }

    /// <param name="dt">Time that went by [s].</param>
    /// <param name="floors">Those with units on them.</param>
    public Threat Step(double dt, IReadOnlyList<World> floors)
    {
        _clock += dt;
        bool stalked = false, attacked = false, together = false, ticks = false, line = false, cut = false, hushed = false;
        foreach (World w in floors)
        {
            hushed |= w.Hushed;
            foreach (Thing th in w.Things)
            {
                if (th.Dead) continue;
                if (th.Prey is { } u && Runs(u) && Contains(w.Units, u))
                {
                    if (th.StrikeAt is not null || th.State == ThingState.Attack)
                    {
                        attacked = true;
                        ticks |= th.Breed.Mind == Mind.Swarm;
                        together |= HasCompany(w, u);
                        Strike(u);
                    }
                    else stalked |= th.State == ThingState.Stalk;
                }
                line |= Treads(w, th);
            }
            foreach (Line l in w.Lines)
            {
                if (l.Kind != LineKind.Fibre) continue;
                if (l.Live) _whole.Add(l);
                else if (!l.Whole && _whole.Remove(l)) cut = true;
            }
        }
        // (after a letter there is nothing to be afraid of, and nothing goes on from before)
        if (hushed && !attacked && !cut) { System.Array.Clear(_until); _struck.Clear(); return Set(Threat.None); }
        _struck.RemoveAll(s => _clock - s.At > TwoWithin);

        bool storm = ticks || _struck.Count > 1, closing = together || cut || line && _clock >= _lineFrom;
        if (storm) Hold(Threat.Storm, HoldBig);
        if (closing) Hold(Threat.Closing, HoldBig);
        // a big one goes on as long as anything goes on
        if (Now >= Threat.Closing && (attacked || line)) Hold(Now, HoldBig);
        if (attacked) Hold(Threat.Attacked, HoldAttacked);
        if (stalked) Hold(Threat.Stalked, HoldStalked);

        Threat next = Threat.None;
        for (Threat t = Threat.Storm; t > Threat.None && next == Threat.None; t--) if (_clock < _until[(int)t]) next = t;
        if (Now >= Threat.Closing && next < Threat.Closing)
        {
            // it is over: what is left of the smaller ones is not played after it
            _lineFrom = _clock + LineRest;
            System.Array.Clear(_until);
            next = Threat.None;
        }
        return Set(next);
    }

    private Threat Set(Threat t) => Now = t;
    private void Hold(Threat t, double seconds) => _until[(int)t] = _clock + seconds;

    private void Strike(IRobot u)
    {
        for (int i = 0; i < _struck.Count; i++) if (ReferenceEquals(_struck[i].Unit, u)) { _struck[i] = (u, _clock); return; }
        _struck.Add((u, _clock));
    }

    private static bool Runs(IRobot u) => u.Armed && !u.Trapped && u.Integrity > 0;

    private static bool Contains(IReadOnlyList<IRobot> units, IRobot u)
    {
        foreach (IRobot o in units) if (ReferenceEquals(o, u)) return true;
        return false;
    }

    private static bool HasCompany(World w, IRobot u)
    {
        foreach (IRobot o in w.Units) if (!ReferenceEquals(o, u) && Runs(o) && (o.Position - u.Position).Length < Near) return true;
        return false;
    }

    /// <summary>It is about to step on a fibre that works.</summary>
    private static bool Treads(World w, Thing th)
    {
        if (th.Asleep || !th.Moving || th.Breed.Chew <= 0) return false;
        Vec3 at = th.Position with { Z = 0 };
        foreach (Line l in w.Lines) if (l.Kind == LineKind.Fibre && l.Live && l.Near(at, LineReach) >= 0) return true;
        return false;
    }
}
