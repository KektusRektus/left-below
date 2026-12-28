using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots;

namespace LeftBelow.Sim.Creatures;

/// <summary>What it does while the units are to be left alone (<see cref="World.Hush"/>).</summary>
public sealed partial class Thing
{
    /// <summary>In that time it keeps this far from a unit [m].</summary>
    public const double QuietAway = 8;

    /// <summary>It attacks nobody before then [s].</summary>
    public double QuietUntil { get; internal set; }

    /// <summary>It lets go of whatever it was after.</summary>
    internal void Quiet(double until)
    {
        if (Dead) return;
        QuietUntil = until;
        StrikeAt = FireAt = null;
        if (_pack is { } k) (k.Hunting, k.Goal, k.Chosen) = (false, null, null);
        if (State is not (ThingState.Hunt or ThingState.Stalk or ThingState.Attack or ThingState.Challenge)) return;
        switch (Params.Breed.Mind)
        {
            case Mind.Ambush: if (State == ThingState.Attack) Retreat(_now, 0); break; // back up to the ceiling
            case Mind.Guard: State = ThingState.Lurk; break;
            default: State = ThingState.Roam; _goal = null; break;
        }
    }

    /// <summary>Somebody hurt it: that is over, for its whole pack.</summary>
    private void Provoke()
    {
        if (_pack is not { } k) { QuietUntil = 0; return; }
        foreach (Thing m in k.Members) m.QuietUntil = 0;
    }

    /// <summary>Walks off without haste till it is far enough, then stands.</summary>
    private void KeepAway(double dt, double time, IRobot r, double d)
    {
        State = ThingState.Roam;
        StrikeAt = null;
        if (!Asleep && d < QuietAway) Walk(dt, RoamSpeed, new Vec2(r.Position.X, r.Position.Y), away: true, time);
        if (_pack is not null) Cling(dt, time);
    }
}
