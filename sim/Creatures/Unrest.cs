using System;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Creatures;

/// <summary>What a bunker is like now.</summary>
public enum Mood
{
    /// <summary>Whatever lives there keeps still. Somebody has to come close to wake it.</summary>
    Asleep,
    /// <summary>It is up and about. Doors open that nobody touched.</summary>
    Restless,
    /// <summary>It goes to look where the noise came from.</summary>
    Searching,
    /// <summary>It knows that somebody is there, and comes.</summary>
    Hunting,
}

/// <summary>
/// How much a floor has noticed of the units, 0 to 100. It rises with every noise and a little with time, falls when it
/// is quiet, and when it has come to a hunt that is over it falls back. The operator never sees the number, only what
/// comes of it: knocking pipes, a noisy radio, doors.
/// </summary>
public sealed partial class Unrest
{
    /// <summary>What it rises by for being there [1/s], and falls by when it has been quiet for <see cref="QuietAfter"/> [1/s].</summary>
    public const double Rise = 1 / 60.0, Fall = 3 / 60.0, QuietAfter = 20;
    public const double RestlessFrom = 30, SearchingFrom = 60, HuntingFrom = 85;
    /// <summary>A hunt lasts this long [s]; then it falls to <see cref="Spent"/> and everything keeps away for <see cref="Rest"/> [s].</summary>
    public const double HuntTime = 90, Spent = 40, Rest = 35;
    /// <summary>The target is done: from now on it is at least this.</summary>
    public const double AfterGoal = 60;

    public Unrest(double level) => Level = level;

    public double Level { get; private set; }
    public Mood Mood { get; private set; }
    /// <summary>Where the last noise worth a walk came from, and when.</summary>
    public Vec3? Heard { get; private set; }
    public double HeardAt { get; private set; } = -99;
    /// <summary>When the hunt began (null: there is none).</summary>
    public double? HuntSince { get; private set; }
    /// <summary>Hunts so far.</summary>
    public int Hunts { get; private set; }

    /// <summary>How much of a noise it takes for a noise that carries <paramref name="reach"/> metres: a footfall next to
    /// nothing, a shot 8, a blast 20.</summary>
    public static double Of(double reach) => reach <= 5 ? 0.12 : Math.Min(20, 8 * Math.Pow(reach / 25, 1.95));

    public void Noise(Vec3 at, double reach, double time, double share = 1)
    {
        Level = Math.Min(100, Level + share * Of(reach));
        if (reach > 5.5 || Heard is null || time - HeardAt > 15) Heard = at;
        if (reach > 5.5 || Mood >= Mood.Searching) HeardAt = time;
        _loud = reach > 5.5 ? time : _loud;
    }

    private double _loud = -99;

    /// <summary>At least this from now on.</summary>
    public void Wake(double level) => Level = Math.Max(Level, level);

    /// <returns>True when a hunt has just ended.</returns>
    public bool Step(double dt, double time)
    {
        Level = Math.Clamp(Level + dt * (time - _loud > QuietAfter ? Rise - Fall : Rise), 0, 100);
        if (HuntSince is double since)
        {
            if (time - since < HuntTime) { Mood = Mood.Hunting; return false; }
            HuntSince = null;
            Level = Spent;
            Mood = Mood.Restless;
            return true;
        }
        // (a little lower down than up, so that it does not flicker)
        double at = Level + (Mood switch { Mood.Restless when Level < RestlessFrom => 3, Mood.Searching when Level < SearchingFrom => 3, _ => 0 });
        Mood = at >= HuntingFrom ? Mood.Hunting : at >= SearchingFrom ? Mood.Searching : at >= RestlessFrom ? Mood.Restless : Mood.Asleep;
        if (Mood == Mood.Hunting) { HuntSince = time; Hunts++; }
        return false;
    }
}
