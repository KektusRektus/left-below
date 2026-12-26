using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

public enum DoorLock
{
    /// <summary>Shut, turns with a hand on the wheel.</summary>
    Shut,
    /// <summary>Rusted in: a manipulator gets it open, slowly and with a noise.</summary>
    Rusted,
    /// <summary>Welded from the other side: only a charge opens it.</summary>
    Welded,
    /// <summary>Held by a magnet that has no current: its circuit beside it has to be put right, or a charge.</summary>
    Powered,
}

/// <summary>A steel door across a corridor. All its positions are in the terrain from the start; those it is not in are
/// parked far under the floor.</summary>
/// <param name="At">Middle of the doorway on the floor.</param>
/// <param name="AlongX">The corridor runs along x.</param>
/// <param name="Width">Of the corridor [m].</param>
/// <param name="Leaves">The solids of each position: shut, ajar, open, and last blown off its hinges.</param>
/// <param name="Cells">Open-space cells it closes while shut.</param>
public sealed record Door(Vec3 At, bool AlongX, double Width, DoorLock Lock, IReadOnlyList<IReadOnlyList<(int Prim, Vec3 Home)>> Leaves, IReadOnlyList<int> Cells)
{
    public const int Shut = 0, Ajar = 1, Open = 2, Blown = 3;
}

/// <summary>Hangs doors in corridors of a finished bunker, from their own random stream. Most have a way round; a few
/// close off a room or two, which are then worth opening (<see cref="BunkerLevel.Sealed"/>).</summary>
public static class DoorPlanner
{
    /// <summary>Where shapes wait that are not there now [m].</summary>
    internal const double Parked = -12;
    private const double Height = 2.0;

    public static (List<Door> Doors, bool[] Sealed) Place(Terrain ter, bool[] open, bool[]? lanes, int n, double g, IReadOnlyList<Room> rooms, Room start,
        IReadOnlyList<Hazard> hazards, int count, int seed, Room? keep = null)
    {
        var made = new List<Door>();
        var shut = new bool[rooms.Count];
        if (count <= 0) return (made, shut);
        var rng = new Rng(unchecked(seed * 7919 + 53));
        List<HazardPlanner.Slice> slices = HazardPlanner.Slices(open, n, g, ter.Origin, rooms, start);
        bool[] free = (bool[])(lanes ?? open).Clone();
        int m = (int)Math.Round(Math.Sqrt(free.Length)), per = m / n;
        bool[] all = HazardPlanner.Rooms(free, n, g, ter.Origin, rooms, start);
        var real = (bool[])free.Clone();
        // a barricade is no way round
        foreach (Hazard h in hazards)
            if (h.Kind == HazardKind.Barricade)
                for (int k = 0; k < free.Length; k++)
                    if (MathUtil.Hypot(ter.Origin + (k % m + 0.5) * g / per - h.At.X, ter.Origin + (k / m + 0.5) * g / per - h.At.Y) < 0.9) free[k] = false;
        int closing = 0, sealedNow = 0, kept = -1;
        for (int i = 0; i < rooms.Count; i++) if (keep is not null && ReferenceEquals(rooms[i], keep)) kept = i;
        bool[] coarse = HazardPlanner.Rooms(open, n, g, ter.Origin, rooms, start), cells = (bool[])open.Clone();
        bool[] now = HazardPlanner.Rooms(free, n, g, ter.Origin, rooms, start);
        for (int i = 0; i < now.Length; i++) if (all[i] && !now[i]) closing++;
        int most = closing + Math.Max(1, rooms.Count / 5);
        for (int tries = 0; made.Count < count && tries < 60 * count && slices.Count > 0; tries++)
        {
            HazardPlanner.Slice s = slices[(int)(rng.NextDouble() * slices.Count)];
            bool near = MathUtil.Hypot(s.Center.X - start.Center.X, s.Center.Y - start.Center.Y) < 3;
            foreach (Hazard h in hazards) near |= h.Kind is HazardKind.Tripwire or HazardKind.Lianas or HazardKind.Barricade or HazardKind.Rebar && MathUtil.Hypot(h.At.X - s.Center.X, h.At.Y - s.Center.Y) < 1.5;
            foreach (Door d in made) near |= MathUtil.Hypot(d.At.X - s.Center.X, d.At.Y - s.Center.Y) < 2.5;
            if (near || Cluttered(ter, s)) continue;
            void Close(bool[] at)
            {
                for (int k = 0; k < s.Cells * per; k++)
                    for (int q = 0; q < per; q++) at[s.AlongX ? (s.J * per + k) * m + s.I * per + q : (s.J * per + q) * m + s.I * per + k] = false;
            }
            var after = (bool[])free.Clone();
            Close(after);
            bool[] left = HazardPlanner.Rooms(after, n, g, ter.Origin, rooms, start);
            int behind = 0;
            for (int i = 0; i < left.Length; i++) if (all[i] && !left[i]) behind++;
            var trial = (bool[])real.Clone();
            Close(trial);
            bool[] open2 = HazardPlanner.Rooms(trial, n, g, ter.Origin, rooms, start);
            int sealing = 0;
            for (int i = 0; i < open2.Length; i++) if (all[i] && !open2[i]) sealing++;
            // creatures go by the coarse cells
            var walk = (bool[])cells.Clone();
            for (int k = 0; k < s.Cells; k++) walk[s.AlongX ? (s.J + k) * n + s.I : s.J * n + s.I + k] = false;
            bool[] theirs = HazardPlanner.Rooms(walk, n, g, ter.Origin, rooms, start);
            int lost = 0;
            for (int i = 0; i < theirs.Length; i++) if (coarse[i] && !theirs[i]) lost++;
            sealing = Math.Max(sealing, lost);
            if (kept >= 0 && !(open2[kept] && theirs[kept])) continue; // the way down stays open
            bool closes = behind > closing || sealing > sealedNow;
            // no more than a fifth of the bunker behind doors
            if (closes && (behind > most || sealing > Math.Max(1, rooms.Count / 5) || rng.NextDouble() < 0.4)) continue;
            closing = behind;
            real = trial;
            cells = walk;
            sealedNow = sealing;
            free = after;
            double u = rng.NextDouble();
            made.Add(Hang(ter, rng, s, n, u < 0.45 ? DoorLock.Shut : u < 0.75 ? DoorLock.Rusted : DoorLock.Welded));
        }
        // shut off by doors alone: a barricade has a hole to crawl through
        bool[] through = HazardPlanner.Rooms(real, n, g, ter.Origin, rooms, start);
        for (int i = 0; i < through.Length; i++) shut[i] = all[i] && !through[i];
        // a room the creatures lose counts as closed too
        foreach (Door d in made) foreach (int c in d.Cells) open[c] = false;
        bool[] rest = HazardPlanner.Rooms(open, n, g, ter.Origin, rooms, start);
        for (int i = 0; i < rest.Length; i++) shut[i] |= coarse[i] && !rest[i];
        return (made, shut);
    }

    private static bool Cluttered(Terrain ter, HazardPlanner.Slice s)
    {
        for (double a = -0.3; a <= 0.31; a += 0.1)
            for (double b = -s.Width / 2 + 0.05; b < s.Width / 2; b += 0.1)
            {
                double x = s.Center.X + (s.AlongX ? a : b), y = s.Center.Y + (s.AlongX ? b : a);
                if (Math.Abs(ter.Height(x, y)) > 0.03) return true;
                foreach (double z in new[] { 0.06, 0.2, 0.5, 1.0, 1.6 }) if (ter.SolidAt(new Vec3(x, y, z))) return true;
            }
        return false;
    }

    private static Door Hang(Terrain ter, Rng rng, HazardPlanner.Slice s, int n, DoorLock how)
    {
        // the door's own frame: x along the corridor, y across
        double yaw = s.AlongX ? 0 : Math.PI / 2;
        var mid = new Vec3(s.Center.X, s.Center.Y, 0);
        Mat3 turn = Mat3.FromYawPitchRoll(yaw, 0, 0);
        double half = s.Width / 2, w = s.Width - 0.12, hinge = rng.NextDouble() < 0.5 ? 1 : -1;
        const int steel = Materials.PaintedSteel, rust = Materials.RustySteel;
        int skin = how == DoorLock.Shut ? steel : rust;
        foreach (int side in new[] { -1, 1 }) ter.AddBox(mid + turn * new Vec3(0, side * (half - 0.03), 1.2), new Vec3(0.14, 0.06, 2.4), turn, rust, "door frame");
        ter.AddBox(mid + turn * new Vec3(0, 0, (Height + 2.4) / 2 + 0.01), new Vec3(0.14, w, 2.38 - Height), turn, Materials.Concrete, "door frame");

        // which way it swings: where there is more room
        double Room(double dir)
        {
            double free = 0;
            for (double a = 0.1; a < w; a += 0.1)
                foreach (double z in new[] { 0.1, 0.6, 1.2 }) if (!ter.SolidAt(mid + turn * new Vec3(dir * a, hinge * (half - 0.10), z))) free++;
            return free;
        }
        double way = Room(1) >= Room(-1) ? 1 : -1;
        var leaves = new List<IReadOnlyList<(int, Vec3)>>();
        for (int state = 0; state <= Door.Open; state++)
        {
            double a = state switch { Door.Shut => 0, Door.Ajar => 0.75, _ => 1.5 } * way * hinge; // from across to along
            Mat3 leaf = turn * Mat3.FromYawPitchRoll(a, 0, 0);
            Vec3 pin = mid + turn * new Vec3(0, hinge * (w / 2), 0);
            var parts = new List<(int, Vec3)>();
            void Part(Vec3 at, Vec3 size, int material)
            {
                Vec3 c = pin + leaf * new Vec3(at.X, hinge * (at.Y - w / 2), at.Z);
                parts.Add((ter.AddBox(c with { Z = Parked }, size, leaf, material, "door"), c));
            }
            void Wheel(double x)
            {
                Vec3 c = pin + leaf * new Vec3(x, hinge * (-0.3 * w - w / 2), 0.62);
                parts.Add((ter.AddRing(c with { Z = Parked }, leaf * Vec3.UnitX, 0.13, 0.105, 0.025, rust, "door"), c));
                foreach (int k in new[] { 0, 1 })
                    parts.Add((ter.AddCylinder(c with { Z = Parked }, leaf * (k == 0 ? Vec3.UnitY : Vec3.UnitZ), 0.008, 0.22, rust, "door"), c));
            }
            Part(new Vec3(0, 0, Height / 2 + 0.01), new Vec3(0.05, w - 0.01, Height - 0.02), skin);
            foreach (double z in new[] { 0.35, 1.0, 1.65 }) Part(new Vec3(-way * 0.035, 0, z), new Vec3(0.03, w - 0.10, 0.05), rust);
            if (state == Door.Shut && how == DoorLock.Welded)
                foreach (double z in new[] { 0.5, 1.3 }) Part(new Vec3(way * 0.045, 0, z), new Vec3(0.02, w + 0.04, 0.09), rust);
            else { Wheel(0.075); Wheel(-0.09); }
            leaves.Add(parts);
        }
        // blown: flat on the floor beyond the doorway, buckled
        {
            double dir = -way, a = yaw + (rng.NextDouble() - 0.5) * 0.7;
            Vec3 c = mid + turn * new Vec3(dir * (0.35 + 0.25 * rng.NextDouble()), 0, 0.045);
            Mat3 rot = Mat3.FromYawPitchRoll(a, 0.03, 0.03);
            var size = new Vec3(Math.Min(1.9, 1.6), w - 0.1, 0.05);
            leaves.Add(new[] { (ter.AddBox(c with { Z = Parked }, size, rot, rust, "door"), c) });
        }
        var cells = new List<int>();
        for (int k = 0; k < s.Cells; k++) cells.Add(s.AlongX ? (s.J + k) * n + s.I : s.J * n + s.I + k);
        var door = new Door(mid, s.AlongX, s.Width, how, leaves, cells);
        Set(ter, door, Door.Shut);
        return door;
    }

    /// <summary>Puts the door in one of its positions.</summary>
    public static void Set(Terrain ter, Door d, int state)
    {
        for (int i = 0; i < d.Leaves.Count; i++)
            foreach (var (prim, home) in d.Leaves[i])
            {
                Vec3 want = i == state ? home : home with { Z = Parked };
                if (ter.Prims[prim].Center != want) ter.MovePrim(prim, want);
            }
    }
}
