using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

/// <summary>Something worth carrying out.</summary>
/// <param name="Value">What it fetches [scrap].</param>
/// <param name="Mass">[kg].</param>
/// <param name="Rarity">How often it turns up, against the others.</param>
/// <param name="Deep">First floor it is found on (0 = the top one).</param>
public sealed record SalvageKind(string Name, double Value, double Mass, Vec3 Size, int Material, double Rarity, int Deep = 0)
{
    public static readonly SalvageKind[] All =
    {
        new("copper wire", 14, 0.45, new(0.11, 0.11, 0.05), Materials.RustySteel, 10),
        new("motor", 26, 0.80, new(0.12, 0.07, 0.07), Materials.PaintedSteel, 7),
        new("circuit boards", 30, 0.20, new(0.13, 0.09, 0.03), Materials.BlueHdpe, 6),
        new("battery pack", 24, 0.55, new(0.10, 0.07, 0.05), Materials.BlueHdpe, 6),
        new("valve set", 18, 0.50, new(0.10, 0.08, 0.06), Materials.RustySteel, 6),
        new("lens block", 52, 0.25, new(0.08, 0.06, 0.05), Materials.PaintedSteel, 3),
        new("gyroscope", 75, 0.60, new(0.09, 0.09, 0.08), Materials.PaintedSteel, 2, 1),
        new("platinum contacts", 95, 0.15, new(0.07, 0.05, 0.03), Materials.PaintedSteel, 1.2, 1),
        new("data core", 140, 0.35, new(0.10, 0.10, 0.07), Materials.DarkRock, 0.8, 1),
        new("black sample", 260, 0.70, new(0.08, 0.08, 0.10), Materials.Unknown, 0.5, 2),
    };

    /// <summary>Paper, worth something only as an original. Not found lying about.</summary>
    public static readonly SalvageKind Letter = new("letter", 12, 0.02, new(0.112, 0.078, 0.004), Materials.Wood, 0), Files = new("original files", 45, 0.35, new(0.232, 0.166, 0.015), Materials.Wood, 0);

    /// <summary>By its name, as a save has it (null: there is none).</summary>
    public static SalvageKind? Named(string name) => name == Play.Site.Recorder.Name ? Play.Site.Recorder : name == Letter.Name ? Letter : name == Files.Name ? Files : Array.Find(All, k => k.Name == name);
}

/// <summary>One find, lying on the floor.</summary>
public sealed record SalvageItem(SalvageKind Kind, Vec3 At, int Prim, bool Sealed);

/// <summary>Leaves things worth carrying out about a finished bunker (own random stream): along walls and among the
/// furniture where a unit can get to them, more and better ones behind closed doors and on deeper floors.</summary>
public static class SalvagePlanner
{
    public static List<SalvageItem> Place(Terrain ter, bool[] lanes, IReadOnlyList<Room> rooms, bool[] locked, Room start, int count, int floor, int seed)
    {
        var made = new List<SalvageItem>();
        if (count <= 0) return made;
        var rng = new Rng(unchecked(seed * 7919 + 67));
        int m = (int)Math.Round(Math.Sqrt(lanes.Length));
        double q = ter.Size / m;
        void In(int r, bool behind)
        {
            Room rm = rooms[r];
            for (int tries = 0; tries < 40; tries++)
            {
                double x = rm.Center.X + (rng.NextDouble() - 0.5) * (rm.Width - 0.3), y = rm.Center.Y + (rng.NextDouble() - 0.5) * (rm.Depth - 0.3);
                int i = (int)((x - ter.Origin) / q), j = (int)((y - ter.Origin) / q);
                // a unit can stand within arm's length of it
                bool near = false;
                for (int b = -2; b <= 2; b++)
                    for (int a = -2; a <= 2; a++) near |= i + a >= 0 && j + b >= 0 && i + a < m && j + b < m && lanes[(j + b) * m + i + a];
                double z = ter.Height(x, y);
                if (!near || Math.Abs(z) > 0.06 || ter.SolidAt(new Vec3(x, y, z + 0.05)) || ter.SolidAt(new Vec3(x, y, z + 0.18))) continue;
                bool close = false;
                foreach (SalvageItem o in made) close |= MathUtil.Hypot(o.At.X - x, o.At.Y - y) < 0.5;
                if (close) continue;
                SalvageKind kind = Draw(rng, floor, behind);
                var c = new Vec3(x, y, z + kind.Size.Z / 2);
                int prim = ter.AddDrawn(c, kind.Size, Mat3.FromYawPitchRoll(rng.NextDouble() * Math.PI, 0, 0), kind.Material, "salvage", ghost: true);
                made.Add(new SalvageItem(kind, c, prim, behind));
                return;
            }
        }
        for (int r = 0; r < rooms.Count; r++)
            if (locked[r]) for (int k = rooms[r].Big ? 3 : 1; k > 0; k--) In(r, true);
        for (int k = 0; k < count; k++)
        {
            int r = (int)(rng.NextDouble() * rooms.Count);
            if (!ReferenceEquals(rooms[r], start) && !locked[r]) In(r, false);
        }
        return made;
    }

    internal static SalvageKind Draw(Rng rng, int floor, bool good)
    {
        // the good ones come up more often behind a door and further down
        double Weight(SalvageKind k) => k.Deep > floor + (good ? 1 : 0) ? 0 : k.Value < 40 ? k.Rarity : k.Rarity * (1 + 0.8 * floor) * (good ? 4 : 1);
        double sum = 0;
        foreach (SalvageKind k in SalvageKind.All) sum += Weight(k);
        double u = rng.NextDouble() * sum;
        foreach (SalvageKind k in SalvageKind.All) if ((u -= Weight(k)) < 0) return k;
        return SalvageKind.All[0];
    }
}
