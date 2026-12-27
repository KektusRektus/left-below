using System;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

/// <summary>What stands about only where the garrison ended in one way or another (<see cref="Fate"/>).</summary>
public static partial class Furniture
{
    /// <summary>Tins, licked clean, thrown on a heap.</summary>
    public static readonly FurnitureKind Tins = new("empty tins", 0.95, 0.6, false, true, s =>
    {
        for (int i = 12 + (int)(9 * s.Roll); i > 0; i--)
        {
            double x = s.In(-0.36, 0.36), y = s.In(0.12, 0.48), r = s.In(0.034, 0.048), h = s.In(0.06, 0.11);
            if (s.Chance(0.45)) s.Rod(new Vec3(x, y, 0), new Vec3(x, y, h), r, s.Chance(0.6) ? Steel : Rust, "tin");
            else { double a = s.In(0, 3); s.Rod(new Vec3(x, y, r), new Vec3(x + h * Math.Cos(a), y + h * Math.Sin(a), r), r, s.Chance(0.6) ? Steel : Rust, "tin"); }
        }
    });

    /// <summary>A box somebody was served on: a tin, opened, a bowl, and the spoon straight beside it.</summary>
    public static readonly FurnitureKind Supper = new("served tin", 0.5, 0.5, false, true, s =>
    {
        s.Box(0, 0.25, 0.20, 0.42, 0.36, 0.40, Wood, "crate");
        s.Rod(new Vec3(-0.10, 0.25, 0.40), new Vec3(-0.10, 0.25, 0.50), 0.042, Steel, "tin");
        s.Rod(new Vec3(0.06, 0.25, 0.40), new Vec3(0.06, 0.25, 0.435), 0.062, Steel, "tin");
        s.Box(0.155, 0.25, 0.404, 0.018, 0.17, 0.008, Steel, "tin");
    });

    /// <summary>Boots in pairs, toes to the wall, as if everybody had gone to bed.</summary>
    public static readonly FurnitureKind Boots = new("row of boots", 1.5, 0.38, false, true, s =>
    {
        for (int i = 0; i < 5; i++)
            foreach (double side in new[] { -0.055, 0.055 })
            {
                double x = -0.56 + 0.28 * i + side;
                s.Box(x, 0.17, 0.04, 0.085, 0.27, 0.08, Rubber, "boot");
                s.Box(x, 0.25, 0.16, 0.085, 0.11, 0.18, Rubber, "boot");
            }
    });

    /// <summary>Water nobody dared to drink, and a chair before it.</summary>
    public static readonly FurnitureKind Canisters = new("water canisters", 1.3, 0.45, false, true, s =>
    {
        for (int i = 0; i < 3 + (int)(2 * s.Roll); i++)
        {
            double x = -0.5 + 0.27 * i, a = s.In(-0.15, 0.15);
            s.Box(x, 0.2, 0.17, 0.17, 0.30, 0.34, Blue, "canister", yaw: a);
            s.Rod(new Vec3(x, 0.10, 0.34), new Vec3(x, 0.10, 0.37), 0.025, Rubber, "canister");
        }
    });

    /// <summary>Filters that were used up, round a box that is empty.</summary>
    public static readonly FurnitureKind Spent = new("used filters", 1.1, 0.7, false, true, s =>
    {
        s.Box(-0.22, 0.25, 0.14, 0.5, 0.35, 0.28, Wood, "crate", yaw: s.In(-0.2, 0.2));
        for (int i = 9 + (int)(6 * s.Roll); i > 0; i--)
        {
            double x = s.In(0.10, 0.48), y = s.In(0.1, 0.6);
            if (s.Chance(0.5)) s.Rod(new Vec3(x, y, 0), new Vec3(x, y, 0.07), 0.05, Materials.Foliage, "filter");
            else { double a = s.In(0, 3); s.Rod(new Vec3(x, y, 0.05), new Vec3(x + 0.07 * Math.Cos(a), y + 0.07 * Math.Sin(a), 0.05), 0.05, Materials.Foliage, "filter"); }
        }
    });

    /// <summary>Buckets in a row, for those who did not find the way any more.</summary>
    public static readonly FurnitureKind Buckets = new("buckets", 1.0, 0.4, false, true, s =>
    {
        for (int i = 0; i < 3; i++)
        {
            double x = -0.33 + 0.33 * i + s.In(-0.03, 0.03);
            s.Rod(new Vec3(x, 0.2, 0), new Vec3(x, 0.2, 0.27), 0.13, s.Chance(0.5) ? Steel : Rust, "bucket");
        }
    });

    /// <summary>What was carried in towards the end, the most typical first; empty where nothing changed.</summary>
    public static FurnitureKind[] Left(Fate fate, RoomUse use) => (fate, use) switch
    {
        (Fate.Fire, RoomUse.Larder or RoomUse.Kitchen or RoomUse.Mess) => new[] { Tins, Tins, Tins, Sandbags },
        (Fate.Fire, RoomUse.Entrance or RoomUse.Guard) => new[] { Sandbags, Sandbags, Luggage, Tins },
        (Fate.Fire, RoomUse.Barracks or RoomUse.Store or RoomUse.Signals) => new[] { Tins, Luggage, Boots },
        (Fate.Fire, _) => new[] { Tins },
        (Fate.Gas, RoomUse.Entrance or RoomUse.GasLock or RoomUse.Filter) => new[] { Spent, Masks, Spent },
        (Fate.Gas, RoomUse.Larder or RoomUse.Kitchen or RoomUse.Mess) => new[] { Canisters, Chair, Spent },
        (Fate.Gas, RoomUse.Barracks or RoomUse.Store) => new[] { Spent, Masks, Canisters },
        (Fate.Gas, _) => new[] { Spent, Canisters },
        (Fate.Fever, RoomUse.Barracks or RoomUse.Mess or RoomUse.Briefing) => new[] { Cot, Buckets, Cot, Screen, Cot },
        (Fate.Fever, RoomUse.Infirmary or RoomUse.Laboratory) => new[] { Cot, Screen, Buckets, Trolley },
        (Fate.Fever, RoomUse.Entrance) => Array.Empty<FurnitureKind>(),
        (Fate.Fever, _) => new[] { Buckets },
        (Fate.Machines, RoomUse.Barracks or RoomUse.Infirmary or RoomUse.Guard) => new[] { Boots, Supper, Supper },
        (Fate.Machines, RoomUse.Mess or RoomUse.Signals or RoomUse.Control or RoomUse.Office) => new[] { Supper, Supper },
        (Fate.Count, RoomUse.Barracks or RoomUse.Mess) => new[] { Boots, Chair, Boots },
        (Fate.Count, RoomUse.Entrance) => Array.Empty<FurnitureKind>(),
        (Fate.Count, _) => new[] { Chair },
        _ => Array.Empty<FurnitureKind>(),
    };
}
