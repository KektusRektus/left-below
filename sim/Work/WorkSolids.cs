using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Work;

/// <summary>The boxes a <see cref="WorkPiece"/> is for bodies and for whatever measures distances.</summary>
public static class WorkSolids
{
    public const string Kind = "work";

    /// <summary>Puts them into the terrain.</summary>
    /// <returns>Those that stay, and those of each part.</returns>
    public static (int[] Fixed, int[][] Parts) Lay(Terrain t, WorkPiece w)
    {
        var l = new List<int>();
        foreach (var (at, size) in w.Solids) l.Add(t.AddDrawn(w.World(at), size, w.Turn, w.Stuff, Kind));
        var parts = new int[w.Parts.Count][];
        for (int i = 0; i < parts.Length; i++)
        {
            WorkPart p = w.Parts[i];
            parts[i] = new int[p.Solids.Length];
            for (int k = 0; k < parts[i].Length; k++) parts[i][k] = t.AddDrawn(Home(w, p, k), p.Solids[k].Size, w.Turn * p.Turned, w.Stuff, Kind);
        }
        return (l.ToArray(), parts);
    }

    /// <summary>The same for boxes that are in the terrain already, from <paramref name="first"/> on.</summary>
    internal static (int[] Fixed, int[][] Parts) From(WorkPiece w, int first)
    {
        int[] Next(int count)
        {
            var l = new int[count];
            for (int i = 0; i < count; i++) l[i] = first++;
            return l;
        }
        int[] stay = Next(w.Solids.Count);
        var parts = new int[w.Parts.Count][];
        for (int i = 0; i < parts.Length; i++) parts[i] = Next(w.Parts[i].Solids.Length);
        return (stay, parts);
    }

    internal static Vec3 Home(WorkPiece w, WorkPart p, int k) => w.World(p.Seat + p.Turned * p.Solids[k].At);

    internal static void Take(WorkPiece w, (int[] Fixed, int[][] Parts) prims)
    {
        w.Prims = prims.Fixed;
        for (int i = 0; i < w.Parts.Count; i++) w.Parts[i].Prims = prims.Parts[i];
    }

    /// <summary>What is not in its place any more is in nobody's way.</summary>
    internal static void Settle(Terrain t, WorkPiece w)
    {
        foreach (WorkPart p in w.Parts)
            for (int k = 0; k < p.Prims.Length; k++)
            {
                Vec3 home = Home(w, p, k), want = (p.Role == PartRole.Bystander && k == 1 ? p.State == PartState.Lying : p.State == PartState.Seated) ? home : home with { Z = DoorPlanner.Parked };
                if ((t.Prims[p.Prims[k]].Center - want).Length > 1e-9) t.MovePrim(p.Prims[k], want);
            }
    }
}
