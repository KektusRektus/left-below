using System;
using System.Collections.Generic;

namespace Saltopto.Sim.Creatures;

/// <summary>How a creature goes about it.</summary>
public enum Mind
{
    /// <summary>Hides, peeks, waits, strikes.</summary>
    Stalk,
    /// <summary>Walks straight at what it found and does not stop.</summary>
    Press,
    /// <summary>Goes with its pack; bites; light scatters it.</summary>
    Swarm,
    /// <summary>Hangs under the ceiling and drops on what passes.</summary>
    Ambush,
}

/// <summary>What kind of creature: its body, how much it takes and what it does to a unit. Data; the behaviour is
/// chosen by <see cref="Mind"/>.</summary>
public sealed record Breed(string Name, Mind Mind, double Radius, double Height)
{
    /// <summary>Hits that would kill a stalker it takes before it goes down; small rounds for one such hit.</summary>
    public int Lives { get; init; } = 1;
    public int Rounds { get; init; } = 3;
    /// <summary>What a hit takes from the unit, how hard it shoves [m/s] and how long the radio is deaf after it [s].</summary>
    public double Damage { get; init; }
    public double Shove { get; init; } = 1.5;
    public double Jam { get; init; } = Thing.JamTime;
    /// <summary>It counts as a contact in the mission's rules (bites of small things do not).</summary>
    public bool Contact { get; init; } = true;
    /// <summary>How readily it breaks a fibre it walks on (1 = as a stalker).</summary>
    public double Chew { get; init; } = 1;
    /// <summary>How many come together.</summary>
    public int Pack { get; init; } = 1;
    /// <summary>The kind of its solid in the terrain.</summary>
    public string Solid => Mind == Mind.Stalk ? "thing" : "thing_" + Name.ToLowerInvariant();

    public static readonly Breed Stalker = new("Stalker", Mind.Stalk, Thing.Radius, Thing.Height);
    /// <summary>Bodies and dead units grown into one. Slow. It does not hide, it does not tire, and it takes a lot.</summary>
    public static readonly Breed Husk = new("Husk", Mind.Press, 0.30, 1.15) { Lives = 3, Rounds = 4, Damage = 0.34, Shove = 2.4, Jam = 1.5 };
    /// <summary>A carpet of small things: one is nothing. They keep out of light and like cables.</summary>
    public static readonly Breed Swarm = new("Swarm", Mind.Swarm, 0.06, 0.09) { Rounds = 1, Damage = 0.004, Shove = 0.05, Jam = 0, Contact = false, Chew = 6, Pack = 9 };
    /// <summary>Hangs over a doorway or a corridor, quite still.</summary>
    public static readonly Breed Spider = new("Spider", Mind.Ambush, 0.24, 0.22) { Rounds = 2, Damage = 0.12, Shove = 1.3, Jam = 1 };
    public static readonly Breed[] All = { Stalker, Husk, Swarm, Spider };
}

/// <summary>What the members of a swarm have in common: where they are going.</summary>
public sealed class Pack
{
    internal readonly List<Thing> Members = new();
    internal Numerics.Vec2? Goal;
    internal double Until;
    internal bool Hunting;
    /// <summary>The first one still alive leads.</summary>
    internal Thing? Leader => Members.Find(m => !m.Dead);
}
