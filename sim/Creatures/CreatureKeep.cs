using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;

// What a creature and the unrest of a floor write into a save and take back from it (docs/SAVES.md).
namespace LeftBelow.Sim.Creatures;

public sealed partial class Thing
{
    /// <summary>One that is in a duct comes out of it: where it was going, or where it went in if that was shut.</summary>
    internal CreatureState Save()
    {
        bool duct = State == ThingState.Duct;
        Vec2 feet = !duct ? _feet : _ductTo!.Sealed && !_ductFrom!.Sealed ? _ductFrom.At : _ductTo.At;
        double z = duct ? Tall / 2 : _z;
        return new CreatureState(Breed.Name)
        {
            At = duct ? new Vec3(feet.X, feet.Y, z) : Position, Z = z, Feet = feet, State = duct ? ThingState.Roam : State, Health = Health, Asleep = Asleep, Goal = _goal, LastSeenAt = _lastSeenRobot,
            Ahead = _ahead, StunUntil = _stunUntil, FleeUntil = _fleeUntil, CooldownUntil = _cooldownUntil, PhaseUntil = _phaseUntil, LuredUntil = _luredUntil, StalkSince = _stalkSince,
            LastSight = _lastSightTime, Seen = SeenTime, HitAt = _hitAt, StrikeAt = StrikeAt, AttackAfter = AttackAfter, Peeking = _peeking, Attacks = Attacks, SeenCount = SeenCount, Perch = _perch, Walked = Walked,
            Aim = Aim, FireAt = FireAt, Shots = Shots, BurstSince = _burstSince,
            PackGoal = _pack?.Goal, PackUntil = _pack?.Until ?? 0, PackHunting = _pack is { Hunting: true },
        };
    }

    internal void Load(CreatureState s)
    {
        (_z, _feet, State, Health, Asleep, _goal, _lastSeenRobot, _ahead) = (s.Z, s.Feet, s.State, s.Health, s.Asleep, s.Goal, s.LastSeenAt, s.Ahead);
        (_stunUntil, _fleeUntil, _cooldownUntil, _phaseUntil, _luredUntil, _stalkSince) = (s.StunUntil, s.FleeUntil, s.CooldownUntil, s.PhaseUntil, s.LuredUntil, s.StalkSince);
        (_lastSightTime, SeenTime, _hitAt, StrikeAt, AttackAfter, _peeking) = (s.LastSight, s.Seen, s.HitAt, s.StrikeAt, s.AttackAfter, s.Peeking);
        (Attacks, SeenCount, _perch, Walked, Aim, FireAt, Shots, _burstSince) = (s.Attacks, s.SeenCount, s.Perch, s.Walked, s.Aim, s.FireAt, s.Shots, s.BurstSince);
        (_field, _faceOf, _face, _through, DuctAt) = (null, -1, null, null, null);
        _fieldGoal = new Vec2(double.NaN, double.NaN);
        (_was, _tracked) = (s.At, true);
        _terrain.MovePrim(_prim, s.At);
        if (_pack is not { } k) return;
        (k.Goal, k.Until, k.Hunting, k.Duct, k.Chosen) = (s.PackGoal, s.PackUntil, s.PackHunting, null, null);
    }
}

public sealed partial class Unrest
{
    internal UnrestState Save() => new() { Level = Level, Mood = Mood, Heard = Heard, HeardAt = HeardAt, HuntSince = HuntSince, Hunts = Hunts, Loud = _loud };

    internal void Load(UnrestState s) => (Level, Mood, Heard, HeardAt, HuntSince, Hunts, _loud) = (s.Level, s.Mood, s.Heard, s.HeardAt, s.HuntSince, s.Hunts, s.Loud);
}
