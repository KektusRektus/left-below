using System;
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
        // (a piece of the building is a wall like the others: upright boxes)
        int Add(Vec3 at, Vec3 size, Mat3 turn) => w.Plain
            ? t.AddBox(at, new Vec3(Math.Abs(turn.M00) * size.X + Math.Abs(turn.M01) * size.Y, Math.Abs(turn.M10) * size.X + Math.Abs(turn.M11) * size.Y, size.Z), w.Stuff, "wall")
            : t.AddDrawn(at, size, turn, w.Stuff, Kind);
        foreach (var (at, size) in w.Solids) l.Add(Add(w.World(at), size, w.Turn));
        var parts = new int[w.Parts.Count][];
        for (int i = 0; i < parts.Length; i++)
        {
            WorkPart p = w.Parts[i];
            parts[i] = new int[p.Solids.Length];
            for (int k = 0; k < parts[i].Length; k++) parts[i][k] = Add(Home(w, p, k), p.Solids[k].Size, w.Turn * p.Turned);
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

    /// <summary>A mesh stands in the opening from when the concrete is out until it is cut: bars, and between them nobody gets through.</summary>
    private static void Mesh(Terrain t, WorkPiece w, WorkPart p)
    {
        bool stands = w.Fell && p.State == PartState.Seated;
        if (stands && p.Prims.Length == 0)
        {
            const double high = 0.58;
            var l = new List<int> { t.AddPane(w.World(p.Seat + new Vec3(0, 0, high / 2)), new Vec3(WorkKinds.BlockWide, 0.02, high), w.Turn, "mesh") };
            foreach (double z in WorkKinds.MeshZ) l.Add(t.AddDrawn(w.World(p.Seat with { Z = z }), new Vec3(WorkKinds.BlockWide, 0.012, 0.012), w.Turn, Materials.RustySteel, "rebar"));
            foreach (int s in new[] { -1, 1 }) l.Add(t.AddDrawn(w.World(p.Seat + new Vec3(s * WorkKinds.MeshX, 0, high / 2)), new Vec3(0.012, 0.012, high), w.Turn, Materials.RustySteel, "rebar"));
            p.Prims = l.ToArray();
        }
        if (stands || p.Prims.Length == 0) return;
        foreach (int i in p.Prims) t.MovePrim(i, t.Prims[i].Center with { Z = DoorPlanner.Parked });
        p.Prims = Array.Empty<int>();
    }

    /// <summary>What is not in its place any more is in nobody's way.</summary>
    internal static void Settle(Terrain t, WorkPiece w)
    {
        foreach (WorkPart p in w.Parts)
            if (p.Role == PartRole.Mesh) Mesh(t, w, p);
            else for (int k = 0; k < p.Prims.Length; k++)
            {
                Vec3 home = Home(w, p, k), want = (p.Role == PartRole.Bystander && k == 1 ? p.State == PartState.Lying : p.State == PartState.Seated || w.Plain && p.State == PartState.Falling) ? home : home with { Z = DoorPlanner.Parked };
                if ((t.Prims[p.Prims[k]].Center - want).Length > 1e-9) t.MovePrim(p.Prims[k], want);
            }
    }
}
