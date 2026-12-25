using System;
using System.Collections.Generic;

namespace LeftBelow.Sim.Play;

/// <summary>A spot on a floor [m].</summary>
public readonly record struct Spot(double X, double Y, double Z);

/// <summary>One of the dead that was moved: which one, and its points one after another [m].</summary>
public sealed record Lying(int Index, IReadOnlyList<double> At);

/// <summary>What was changed on a floor and stays so. The places in the lists are those of the generated level.</summary>
public sealed record FloorState(int Floor)
{
    /// <summary>How each door stands (<see cref="Levels.Door"/>).</summary>
    public IReadOnlyList<int> Doors { get; init; } = Array.Empty<int>();
    /// <summary>Finds that are gone, traps that went off or were cut.</summary>
    public IReadOnlyList<int> Taken { get; init; } = Array.Empty<int>();
    public IReadOnlyList<int> Spent { get; init; } = Array.Empty<int>();
    /// <summary>Grilles that were sealed.</summary>
    public IReadOnlyList<int> Vents { get; init; } = Array.Empty<int>();
    /// <summary>Relays that stand there and still work.</summary>
    public IReadOnlyList<Spot> Relays { get; init; } = Array.Empty<Spot>();
    /// <summary>What an arm put down.</summary>
    public IReadOnlyList<DroppedState> Dropped { get; init; } = Array.Empty<DroppedState>();
    /// <summary>The dead that do not lie where they lay.</summary>
    public IReadOnlyList<Lying> Dead { get; init; } = Array.Empty<Lying>();
    /// <summary>Where barricades and doors were blown up.</summary>
    public IReadOnlyList<Spot> Blasts { get; init; } = Array.Empty<Spot>();
    /// <summary>The mains were on (null: nobody has been here to tell).</summary>
    public bool? Mains { get; init; }
    /// <summary>The papers were read.</summary>
    public bool Read { get; init; }
    /// <summary>Floor on the plan so far, paid for [m²].</summary>
    public double Mapped { get; init; }
}

/// <summary>A find or a spare on the floor.</summary>
/// <param name="What">A find's name or a spare's id.</param>
/// <param name="Left">What is left in a spare.</param>
public sealed record DroppedState(string What, double Left, Numerics.Vec3 At, double Yaw);

/// <summary>A unit that was left behind.</summary>
/// <param name="Foreign">It is somebody else's.</param>
public sealed record Wreck(Owned Unit, int Floor, double X, double Y, double Yaw, bool Foreign = false)
{
    /// <summary>The same unit in the same place, also when one of the two has been through a file.</summary>
    public bool Is(Wreck o) => Floor == o.Floor && X == o.X && Y == o.Y && Foreign == o.Foreign && Unit.Unit == o.Unit.Unit && Unit.Name == o.Unit.Name;
}

/// <summary>Everything that is different in a bunker since somebody first went in.</summary>
public sealed record PlaceState(int Id)
{
    public int Runs { get; init; }
    /// <summary>Floors somebody has stood on.</summary>
    public int Reached { get; init; }
    /// <summary>Contracts done there.</summary>
    public int Done { get; init; }
    public IReadOnlyList<FloorState> Floors { get; init; } = Array.Empty<FloorState>();
    public IReadOnlyList<Wreck> Wrecks { get; init; } = Array.Empty<Wreck>();

    public FloorState? On(int floor)
    {
        foreach (FloorState f in Floors) if (f.Floor == floor) return f;
        return null;
    }
}
