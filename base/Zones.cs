using System;
using LeftBelow.Base.Exploration;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Base;

/// <summary>The places on this floor the operator has closed.</summary>
public sealed partial class SiteMap
{
    /// <summary>Never changed, only replaced: ways are looked for beside the pictures.</summary>
    public NoGoZone[] Zones { get; private set; } = Array.Empty<NoGoZone>();

    /// <summary>Closes the place between two corners; null when that is too small to mean anything.</summary>
    public NoGoZone? Forbid(Vec2 a, Vec2 b)
    {
        NoGoZone z = NoGoZone.Between(a, b);
        if (z.Size.X < NoGoZone.Least || z.Size.Y < NoGoZone.Least) return null;
        Zones = [.. Zones, z];
        return z;
    }

    /// <summary>Opens the zone at a place again, the last one drawn first. False: there is none.</summary>
    public bool Allow(Vec2 at)
    {
        int i = Array.FindLastIndex(Zones, z => z.Has(at));
        if (i < 0) return false;
        Zones = [.. Zones[..i], .. Zones[(i + 1)..]];
        return true;
    }

    /// <summary>The zones of a run that is taken up again.</summary>
    public void Recall(NoGoZone[] zones) => Zones = zones;
}
