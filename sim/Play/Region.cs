using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Play;

/// <summary>A bunker on the map. It is always the same one: what changes in it is in its <see cref="PlaceState"/>.</summary>
/// <param name="At">On the map, from its south-west corner [km].</param>
/// <param name="Where">Its floors, size and what lives there. The last floor is on no plan.</param>
public sealed record Place(int Id, string Name, Vec2 At, PlaySetup Where)
{
    /// <summary>Floors the old plans show.</summary>
    public int Planned => Where.Floors - 1;
}

/// <summary>The country round the depot and its bunkers, all from one seed: small and quiet ones near by, big and bad ones
/// far off. The operator knows of a few at first; papers found below tell of the others.</summary>
public static class Region
{
    /// <summary>The map [km].</summary>
    public const double Width = 22, Height = 13;
    public const int Count = 14;
    public static readonly Vec2 Depot = new(2.2, 6.2);

    private static readonly string[] Names =
    {
        "Kestrel", "Orlik", "Vrba", "Anvil", "Marl", "Tarn", "Hollow", "Sorrel", "Drift", "Cinder", "Lantern", "Quarry", "Bramble", "Osier", "Flint", "Wren", "Heron", "Sedge", "Holm", "Rook",
    };

    /// <summary>Every bunker there is, the nearest to the depot first.</summary>
    public static IReadOnlyList<Place> Of(int seed)
    {
        var rng = new Rng(unchecked(seed * 7919 + 13));
        var at = new List<Vec2>();
        for (double apart = 3; at.Count < Count; apart *= 0.97)
            for (int k = 0; k < 40 && at.Count < Count; k++)
            {
                var p = new Vec2(1.2 + rng.NextDouble() * (Width - 2.4), 1.2 + rng.NextDouble() * (Height - 2.4));
                if ((p - Depot).Length > 0.8 * apart && at.TrueForAll(o => (o - p).Length > apart)) at.Add(p);
            }
        at.Sort((a, b) => (a - Depot).Length.CompareTo((b - Depot).Length));
        var names = new List<string>(Names);
        Fate[] ends = Ends(seed);
        var l = new List<Place>();
        for (int i = 0; i < Count; i++)
        {
            double far = i / (Count - 1.0);
            int planned = i < 2 ? 1 : i < 6 ? 2 : i < 11 ? 3 : 4;
            int hard = i < 2 ? 0 : Math.Clamp((int)(3.2 * far + 0.8 * rng.NextDouble()), 0, Difficulty.All.Length - 1);
            int traps = Math.Clamp(1 + (int)(1.9 * far + 0.5 * rng.NextDouble()), 1, HazardLevel.All.Length - 1);
            BunkerSize size = BunkerSize.All[i < 1 ? 0 : i < 7 ? 1 : 2];
            string name = names[(int)(rng.NextDouble() * names.Count)];
            names.Remove(name);
            var where = new PlaySetup((int)(rng.NextDouble() * 1000000), Difficulty.All[hard], DebrisLevel.All[(int)(rng.NextDouble() * 3)], size)
            {
                Floors = planned + 1, Target = planned - 1, Return = true, Salvage = 5 + planned, Hazards = HazardLevel.All[traps], Pits = PitLevel.All[(int)(rng.NextDouble() * 3)], Fate = ends[i],
            };
            l.Add(new Place(i, $"{name} {(char)('A' + (int)(rng.NextDouble() * 6))}{1 + (int)(rng.NextDouble() * 9)}", at[i], where));
        }
        return l;
    }

    /// <summary>So many small observation posts lie round the depot besides the bunkers. No papers tell of them: the operator always knows of
    /// the next <see cref="PostsAhead"/> nobody has been in.</summary>
    public const int Posts = 10, PostsAhead = 2;

    /// <summary>The bunkers and after them the posts: one planned floor, few rooms, near by, so that there is always somewhere new to go
    /// without any line laid. They have numbers of their own after the last bunker's.</summary>
    public static IReadOnlyList<Place> All(int seed)
    {
        var l = new List<Place>(Of(seed));
        var rng = new Rng(unchecked(seed * 6833 + 29));
        Fate truth = Plot.FateOf(Plot.CauseOf(seed));
        var fates = new[] { Fate.Fire, Fate.Gas, Fate.Fever, Fate.Machines };
        int number = 2 + (int)(4 * rng.NextDouble());
        for (int i = 0; i < Posts; i++)
        {
            Vec2 at = Depot;
            for (double apart = 1.3; apart > 0; apart *= 0.97)
            {
                double a = 2 * Math.PI * rng.NextDouble(), r = 1.2 + (2 + 0.25 * i) * rng.NextDouble();
                at = Depot + new Vec2(r * Math.Cos(a), r * Math.Sin(a));
                if (at.X > 0.6 && at.Y > 0.6 && at.Y < Height - 0.6 && l.TrueForAll(o => (o.At - at).Length > apart)) break;
            }
            // each is a little different from the one before it: what lies about, holes, traps, who is there
            var where = new PlaySetup((int)(rng.NextDouble() * 1000000), Difficulty.All[i < 3 ? 0 : (int)(2 * rng.NextDouble())], DebrisLevel.All[(i + (int)(2 * rng.NextDouble())) % 3], BunkerSize.All[i % 3 == 2 ? 1 : 0])
            {
                Floors = 2, Target = 0, Return = true, Salvage = 5 + (int)(3 * rng.NextDouble()), Hazards = HazardLevel.All[1 + (i > 5 ? (int)(2 * rng.NextDouble()) : 0)],
                Pits = PitLevel.All[(int)(3 * rng.NextDouble())], Fate = rng.NextDouble() < (truth == Fate.Count ? 0.25 : 0.5) ? truth : fates[(int)(4 * rng.NextDouble())],
            };
            l.Add(new Place(Count + i, $"OP {number:00}", at, where));
            number += 1 + (int)(5 * rng.NextDouble());
        }
        return l;
    }

    /// <summary>What each bunker looks like inside. Most of them tell of what really happened in this career (<see cref="Plot.CauseOf"/>), the others of
    /// something else; the first three of three different things, so that nothing is given away. Where the count never came out right all four
    /// stories are told, as if somebody were trying out which one holds.</summary>
    private static Fate[] Ends(int seed)
    {
        var rng = new Rng(unchecked(seed * 5023 + 61));
        Fate truth = Plot.FateOf(Plot.CauseOf(seed));
        var other = new List<Fate> { Fate.Fire, Fate.Gas, Fate.Fever, Fate.Machines };
        other.Remove(truth);
        for (int i = other.Count - 1; i > 0; i--) { int j = (int)(rng.NextDouble() * (i + 1)); (other[i], other[j]) = (other[j], other[i]); }
        var l = new Fate[Count];
        int own = (int)(3 * rng.NextDouble());
        for (int i = 0; i < Count; i++)
            l[i] = i < 3 ? i == own ? truth : other[i < own ? i : i - 1] : rng.NextDouble() < (truth == Fate.Count ? 0.35 : 0.6) ? truth : other[(int)(rng.NextDouble() * other.Count)];
        return l;
    }

    /// <summary>What papers found in a bunker tell of: the nearest one nobody knows of yet (null: they are all known).</summary>
    public static Place? Next(IReadOnlyList<Place> all, Place from, IReadOnlyList<int> known)
    {
        Place? best = null;
        foreach (Place p in all)
        {
            bool has = p.Id == from.Id;
            foreach (int k in known) has |= k == p.Id;
            if (!has && (best is null || (p.At - from.At).Length < (best.At - from.At).Length)) best = p;
        }
        return best;
    }
}
