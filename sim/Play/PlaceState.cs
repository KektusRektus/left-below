using System;
using System.Collections.Generic;

namespace LeftBelow.Sim.Play;

/// <summary>A spot on a floor [m].</summary>
public readonly record struct Spot(double X, double Y, double Z);

/// <summary>One of the dead that was moved: which one, and its points one after another [m].</summary>
public sealed record Lying(int Index, IReadOnlyList<double> At);

/// <summary>One thing an arm worked on: which (<see cref="Work.WorkPiece.Key"/>) and how far it is (<see cref="Work.WorkPiece.Keep"/>).</summary>
public sealed record WorkState(string Key, IReadOnlyList<double> Did);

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
    /// <summary>Fibres and power cables that were laid.</summary>
    public IReadOnlyList<LineState> Lines { get; init; } = Array.Empty<LineState>();
    /// <summary>The dead that do not lie where they lay.</summary>
    public IReadOnlyList<Lying> Dead { get; init; } = Array.Empty<Lying>();
    /// <summary>Where barricades and doors were blown up.</summary>
    public IReadOnlyList<Spot> Blasts { get; init; } = Array.Empty<Spot>();
    /// <summary>The dead that are not there any more.</summary>
    public IReadOnlyList<int> Gone { get; init; } = Array.Empty<int>();
    /// <summary>What came down from the ceiling.</summary>
    public IReadOnlyList<Fall> Falls { get; init; } = Array.Empty<Fall>();
    /// <summary>What was done to things an arm works on.</summary>
    public IReadOnlyList<WorkState> Works { get; init; } = Array.Empty<WorkState>();
    /// <summary>The mains were on (null: nobody has been here to tell).</summary>
    public bool? Mains { get; init; }
    /// <summary>The papers were read.</summary>
    public bool Read { get; init; }
    /// <summary>Floor on the plan so far, paid for [m²].</summary>
    public double Mapped { get; init; }
}

/// <summary>A piece of the ceiling, or a length of duct, that came down.</summary>
/// <param name="Duct">Which solid of the level it is (-1: a heap of concrete, always the same one from its seed).</param>
public sealed record Fall(double X, double Y, int Duct, int Seed)
{
    /// <summary>Who stood there: nothing lies on them (x, y, and how much round them).</summary>
    public IReadOnlyList<Numerics.Vec3> Spared { get; init; } = Array.Empty<Numerics.Vec3>();
}

/// <summary>A find or a spare on the floor.</summary>
/// <param name="What">A find's name or a spare's id.</param>
/// <param name="Left">What is left in a spare.</param>
public sealed record DroppedState(string What, double Left, Numerics.Vec3 At, double Yaw);

/// <summary>A fibre or a power cable on a floor.</summary>
/// <param name="Feed">The one it hangs on (0: the entry).</param>
/// <param name="Down">It goes on down the lift shaft.</param>
/// <param name="Dead">It is broken somewhere before it begins.</param>
public sealed record LineState(int Id, Robots.Payloads.LineKind Kind, IReadOnlyList<Numerics.Vec3> Path, double Left, string? Cut, int Feed, bool Down, bool Dead)
{
    /// <summary>Where the units of this run believe it lies (null: as it lies).</summary>
    public IReadOnlyList<Numerics.Vec3>? Told { get; init; }
}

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
    /// <summary>How its garrison ended (null: somebody was there before the rooms told of it, and they stay as they were).</summary>
    public Levels.Fate? Fate { get; init; }
    /// <summary>Contracts done there.</summary>
    public int Done { get; init; }
    /// <summary>What was written there and laid out so far, read or not, in that order (<see cref="Note.Id"/>); of the operator's own story and of
    /// the last pages only what was read there. Null: from a save of before this was kept.</summary>
    public IReadOnlyList<string>? Letters { get; init; }
    public IReadOnlyList<FloorState> Floors { get; init; } = Array.Empty<FloorState>();
    public IReadOnlyList<Wreck> Wrecks { get; init; } = Array.Empty<Wreck>();

    public FloorState? On(int floor)
    {
        foreach (FloorState f in Floors) if (f.Floor == floor) return f;
        return null;
    }
}
