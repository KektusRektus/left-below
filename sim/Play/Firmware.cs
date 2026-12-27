using System;
using System.Collections.Generic;
using LeftBelow.Sim.Design;

namespace LeftBelow.Sim.Play;

/// <summary>What an arm can learn to do by itself. Its operator has to have done the same by hand a few times first: then the depot
/// writes it down as an update for its firmware, for scrap. Data only; how often somebody did it is in their <see cref="Career"/>.</summary>
/// <param name="Kind">What it is done to (<see cref="Work.WorkPiece.Kind"/>).</param>
/// <param name="Name">As the operator reads it.</param>
/// <param name="Times">So many times by hand.</param>
/// <param name="Needs">The arm it is for: a box of the tree.</param>
public sealed record Firmware(string Kind, string Name, int Times, int Price, string Needs)
{
    public static readonly IReadOnlyList<Firmware> All = new Firmware[]
    {
        new("pump", "pump set", 3, 50, PartCatalogue.Rig), new("rack", "equipment rack", 3, 50, PartCatalogue.Rig),
        new("loader", "power unit", 3, 70, PartCatalogue.Rig), new("rigger", "cable drum", 3, 70, PartCatalogue.Rig),
        new("stalker", "sensor head", 3, 70, PartCatalogue.Rig), new("sentry", "gun post", 3, 90, PartCatalogue.Rig),
        new(Work.ServiceKinds.Battery, "battery change", 3, 40, PartCatalogue.Arm), new(Work.ServiceKinds.Reload, "weapon loading", 3, 40, PartCatalogue.Arm), new(Work.ServiceKinds.Repair, "hull repair", 3, 60, PartCatalogue.Arm),
        new("wall", "wall cutting", 5, 120, PartCatalogue.Saw), new("circuit", "door circuit", 3, 40, PartCatalogue.Arm),
        new(Work.TrapKinds.Bars, "rebar trap", 3, 60, PartCatalogue.Saw), new(Work.TrapKinds.Vines, "vines", 3, 40, PartCatalogue.Rig),
        new("furniture", "furniture cutting", 3, 60, PartCatalogue.Saw),
    };

    /// <summary>Its box in the tree.</summary>
    public string Id => "fw-" + Kind;
    public static Firmware? Find(string kind) { foreach (Firmware f in All) if (f.Kind == kind) return f; return null; }

    /// <summary>Counts what was done by hand once more.</summary>
    internal static SortedDictionary<string, int> Add(IReadOnlyDictionary<string, int> had, IReadOnlyDictionary<string, int> more)
    {
        var d = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (k, n) in had) d[k] = n;
        foreach (var (k, n) in more) d[k] = (d.TryGetValue(k, out int was) ? was : 0) + n;
        return d;
    }
}
