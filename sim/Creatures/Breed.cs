using System;
using System.Collections.Generic;

namespace LeftBelow.Sim.Creatures;

/// <summary>How one of them goes about it.</summary>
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
    /// <summary>Stands where it is bolted down, looks about, warns, and shoots.</summary>
    Guard,
}

/// <summary>What kind of machine: everything that goes for a unit is one. Its body, how much it takes and what it does to a unit. Data; the behaviour is
/// chosen by <see cref="Mind"/>.</summary>
public sealed record Breed(string Name, Mind Mind, double Radius, double Height)
{
    /// <summary>How much it takes before it goes down: a turret's round is worth about 16, a shotgun shell from close by 200.</summary>
    public double Health { get; init; } = 160;
    /// <summary>What a hit takes from the unit, how hard it shoves [m/s] and how long the radio is deaf after it [s].</summary>
    public double Damage { get; init; }
    public double Shove { get; init; } = 1.5;
    public double Jam { get; init; } = Thing.JamTime;
    /// <summary>It counts as a contact in the mission's rules (bites of small things do not).</summary>
    public bool Contact { get; init; } = true;
    /// <summary>How readily it breaks a fibre it walks on (1 = as a stalker).</summary>
    public double Chew { get; init; } = 1;
    /// <summary>How many come together, at least and at most.</summary>
    public int Fewest { get; init; } = 1;
    public int Pack { get; init; } = 1;
    /// <summary>The kind of its solid in the terrain.</summary>
    public string Solid => Mind == Mind.Stalk ? "thing" : "thing_" + Name.ToLowerInvariant();

    /// <summary>A tall patrol machine. It was built to follow people without being noticed, and still does it.</summary>
    public static readonly Breed Stalker = new("Stalker", Mind.Stalk, Thing.Radius, Thing.Height);
    /// <summary>A walking stacker that mends itself with parts of whatever it finds. Slow. It does not hide and it takes a lot.</summary>
    public static readonly Breed Loader = new("Loader", Mind.Press, 0.30, 1.15) { Health = 420, Damage = 0.34, Shove = 2.4, Jam = 1.5 };
    /// <summary>Duct cleaners the size of a hand: one is nothing. Always together, along the walls and up them, through the
    /// ventilation where it is shorter. They keep out of light and strip cables.</summary>
    public static readonly Breed Tick = new("Tick", Mind.Swarm, 0.06, 0.09) { Health = 6, Damage = 0.003, Shove = 0.05, Jam = 0, Contact = false, Chew = 6, Fewest = 6, Pack = 16 };
    /// <summary>A pipe fitter for ceilings. Hangs over a doorway or a corridor, quite still.</summary>
    public static readonly Breed Rigger = new("Rigger", Mind.Ambush, 0.24, 0.22) { Health = 70, Damage = 0.12, Shove = 1.3, Jam = 1 };
    /// <summary>A gun on a pan and tilt head, bolted to the floor or the ceiling. It asks once who is there.</summary>
    public static readonly Breed Sentry = new("Sentry", Mind.Guard, 0.14, 0.5) { Health = 130, Damage = 0.035, Shove = 0.12, Jam = 0, Contact = false, Chew = 0 };
    public static readonly Breed[] All = { Stalker, Loader, Tick, Rigger, Sentry };
}

/// <summary>What the members of a swarm have in common: where they are going.</summary>
public sealed class Pack
{
    internal readonly List<Thing> Members = new();
    internal Numerics.Vec2? Goal;
    internal double Until;
    internal bool Hunting;
    /// <summary>The first one still running leads.</summary>
    internal Thing? Leader => Members.Find(m => !m.Dead);
    /// <summary>Through the ventilation: in at one grille, out at another (null: they walk).</summary>
    internal (Levels.Vent In, Levels.Vent Out)? Duct;
    /// <summary>The goal the way was last chosen for.</summary>
    internal Numerics.Vec2? Chosen;
    /// <summary>Ways worked out lately: the whole pack goes by the same ones.</summary>
    private readonly List<(Numerics.Vec2 To, double At, int[]? Field)> _ways = new();
    internal int[]? Way(Thing by, Numerics.Vec2 to, double time)
    {
        _ways.RemoveAll(w => time - w.At > 1);
        foreach (var w in _ways) if ((w.To - to).Length <= 0.25) return w.Field;
        int[]? field = by.Flow(to);
        _ways.Add((to, time, field));
        return field;
    }
}
