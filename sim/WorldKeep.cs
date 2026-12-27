using System;
using System.Collections.Generic;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Radio;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim;

/// <summary>What of a floor lasts from one run to the next (<see cref="FloorState"/>), and what lies there from before.</summary>
public sealed partial class World
{
    private readonly List<Spot> _breached = new();
    /// <summary>The relays of earlier runs: one more radio on the network that belongs to nobody.</summary>
    public RadioLink? OldNetwork { get; private set; }
    /// <summary>Units left behind by earlier runs. Nothing on board answers: they can only be towed.</summary>
    public IReadOnlyCollection<IRobot> Derelicts => _derelicts;
    private readonly HashSet<IRobot> _derelicts = new(ReferenceEqualityComparer.Instance);

    /// <summary>Whether anybody is on this floor who can do anything.</summary>
    public bool Peopled => _units.Count > _derelicts.Count;

    /// <summary>The floor as it is now, for the next time.</summary>
    public FloorState Keep(int floor)
    {
        var doors = new List<int>();
        // (what is moving gets there)
        foreach (DoorState d in _doors) doors.Add(d.State == Door.Blown ? Door.Blown : d.Target);
        var taken = new List<int>();
        for (int i = 0; i < Math.Min(_taken.Length, _site?.Salvage.Count ?? 0); i++) if (_taken[i]) taken.Add(i);
        var spent = new List<int>();
        if (_hazards is { } h) for (int i = 0; i < Math.Min(h.Hazards.Count, _site?.Hazards.Count ?? h.Hazards.Count); i++) if (h.Spent(h.Hazards[i])) spent.Add(i);
        var relays = new List<Spot>();
        foreach (RadioLink l in _links) foreach (Vec3 r in l.Relays) relays.Add(new Spot(Math.Round(r.X, 3), Math.Round(r.Y, 3), Math.Round(r.Z, 3)));
        var shut = new List<int>();
        if (_site is { } level) for (int i = 0; i < level.Vents.Count; i++) if (level.Vents[i].Sealed) shut.Add(i);
        return new FloorState(floor) { Works = KeepWorks(), Vents = shut, Doors = doors, Taken = taken, Spent = spent, Relays = relays, Blasts = _breached.ToArray(), Dead = RemainsMoved(), Dropped = KeepDropped(false), Lines = KeepLines(false), Falls = _falls.ToArray(), Gone = RemainsGone(), Mains = Mains };
    }

    /// <summary>Makes a freshly generated floor the way it was left (before any unit is on it).</summary>
    public void Recall(FloorState s, LinkParams radio, Rng rng, BunkerLevel level)
    {
        Restore(s, level);
        _events.Clear(); // (none of that happens now)
        if (s.Relays.Count == 0) return;
        OldNetwork = new RadioLink(radio, Terrain, rng, level.Base) { BaseLoss = PlaySetup.ShaftLoss(s.Floor), Number = 255 };
        foreach (Spot r in s.Relays) OldNetwork.Relays.Add(new Vec3(r.X, r.Y, r.Z));
        _links.Add(OldNetwork);
    }

    private void Restore(FloorState s, BunkerLevel level)
    {
        // (first of all: a mine that is spent does not go off again with the charge that took it along)
        if (_hazards is { } h) foreach (int i in s.Spent) if (i >= 0 && i < h.Hazards.Count) h.Disarm(h.Hazards[i]);
        foreach (Spot b in s.Blasts) { Breach(new Vec3(b.X, b.Y, b.Z), ChargeSize); }
        if (s.Doors.Count == _doors.Count)
            for (int i = 0; i < _doors.Count; i++)
            {
                if (_doors[i].State == s.Doors[i]) continue;
                _doors[i].Target = s.Doors[i];
                Set(_doors[i], s.Doors[i]);
            }
        foreach (int i in s.Taken)
        {
            if (i < 0 || i >= _taken.Length || _taken[i]) continue;
            _taken[i] = true;
            _ground!.MovePrim(_salvage[i].Prim, _salvage[i].At with { Z = -12 });
        }
        foreach (int i in s.Vents) if (i >= 0 && i < level.Vents.Count) level.Vents[i].Sealed = true;
        RecallWorks(s.Works);
        Recall(s.Falls);
        RecallProps(s.Works); // (a duct that came down was cut where it lay)
        Recall(s.Dead);
        foreach (int i in s.Gone) if (i >= 0 && i < _remains.Length) _remains[i].Gone = true;
        Recall(s.Dropped);
        Recall(s.Lines);
    }

    /// <summary>A unit nobody drives any more lies at a place.</summary>
    internal IRobot LayDown(WalkerParams? p, Robots.HopperParams? hopper, Rng rng, Vec2 at, double yaw)
    {
        IRobot r = p is null ? AddHopper(hopper ?? new Robots.HopperParams(), rng, at, yaw) : AddWalker(p, rng, at, yaw);
        r.Battery.Set(0);
        r.Hurt(2 * (r is WalkerRobot w ? w.Params.Toughness : hopper?.Toughness ?? 1));
        Func<double, double, double> floor = FloorFor(r);
        Robots.Locomotion.LimpBody l = r.GoLimp(floor);
        // a unit starts on top of whatever is there; this one lies on the floor, also under a duct
        l.Place(l.Position - new Vec3(0, 0, Terrain.TopAt(at.X, at.Y) - floor(at.X, at.Y)), l.Attitude);
        r.FollowLimp();
        _derelicts.Add(r);
        return r;
    }
}
