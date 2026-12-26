using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Work;

namespace LeftBelow.Sim.Levels;

/// <summary>Puts what an arm works on into a finished bunker, last of all and from its own random stream, so that everything else stays
/// where it was: machines along the walls, bricked-up doorways, and doors whose current failed.</summary>
public static class WorkPlanner
{
    /// <summary>How deep a closed-up chamber is and how wide, in open cells, and how thick a wall one can cut through at most.</summary>
    private const int Deep = 8, Wide = 8, Thick = 4;
    /// <summary>A brick front stands back this far in its opening [m].</summary>
    private const double Recess = 0.04;

    /// <param name="doors">Some of them become doors without current.</param>
    /// <param name="salvage">What lies in the closed-up chambers is added.</param>
    public static List<WorkSpec> Place(Terrain ter, bool[] open, int n, double g, IReadOnlyList<Room> rooms, Room start, List<Door> doors, List<SalvageItem> salvage,
        IReadOnlyList<(Vec2 At, double Radius)> free, BunkerOptions options, int seed)
    {
        var made = new List<WorkSpec>();
        if (options.Machines + options.Walls + options.Circuits <= 0) return made;
        var rng = new Rng(unchecked(seed * 7919 + 101));
        ter.BuildGrid();
        Circuits(ter, open, n, g, start, doors, options.Circuits, rng, made);
        Walls(ter, open, n, g, start, salvage, options, rng, made);
        ter.BuildGrid();
        Machines(ter, open, n, g, rooms, start, free, options, rng, seed, made);
        return made;
    }

    private static void Add(Terrain ter, List<WorkSpec> made, WorkSpec s)
    {
        int first = ter.Prims.Count;
        s = s with { Key = $"{s.Kind}{made.Count}", First = first };
        WorkPiece w = s.Make();
        WorkSolids.Take(w, WorkSolids.Lay(ter, w));
        WorkSolids.Settle(ter, w);
        made.Add(s);
    }

    // ---------------------------------------------------------------- machines

    private static void Machines(Terrain ter, bool[] open, int n, double g, IReadOnlyList<Room> rooms, Room start, IReadOnlyList<(Vec2 At, double Radius)> free, BunkerOptions options, Rng rng, int seed, List<WorkSpec> made)
    {
        if (options.Machines <= 0) return;
        var keep = new List<(Vec2, double)>(free);
        foreach (WorkSpec s in made) keep.Add((new Vec2(s.At.X, s.At.Y), s.Kind == "wall" ? 1.0 : 0.6));
        BunkerDresser look = BunkerDresser.Look(ter, open, n, g, rooms, start, keep, seed);
        string[] kinds = { "pump", "rack", "pump", "rack", "loader", "rigger" }; // (now and then what is left of a machine that walked)
        int there = 0;
        for (int tries = 0; there < options.Machines && tries < 40 * options.Machines; tries++)
        {
            Room rm = rooms[(int)(rng.NextDouble() * rooms.Count)];
            if (!rm.Big || ReferenceEquals(rm, start) && rng.NextDouble() < 0.8) continue;
            string kind = kinds[(int)(rng.NextDouble() * kinds.Length)];
            var (width, depth, front, height) = WorkKinds.Footprint(kind);
            // (a pump's motor stands beside it)
            double aside = kind == "pump" ? 0.02 : 0;
            if (look.Spot(rm, width + 0.04, depth, 0.75, height, rng) is not { } spot) continue;
            var (back, yaw) = spot;
            Mat3 turn = Mat3.FromYawPitchRoll(yaw, 0, 0);
            Vec3 at = new Vec3(back.X, back.Y, 0) + turn * new Vec3(-aside, depth - front + 0.02, 0);
            Add(ter, made, new WorkSpec("", kind, at, yaw, unchecked(seed * 13 + there), options.Floor, 0, Array.Empty<int>()));
            there++;
        }
    }

    // ---------------------------------------------------------------- bricked-up doorways

    private readonly record struct Band(int I, int J, int Di, int Dj, int Long);

    private static void Walls(Terrain ter, bool[] open, int n, double g, Room start, List<SalvageItem> salvage, BunkerOptions options, Rng rng, List<WorkSpec> made)
    {
        if (options.Walls <= 0) return;
        double o = ter.Origin;
        bool In(int i, int j) => i >= 1 && j >= 1 && i < n - 1 && j < n - 1;
        bool Open(int i, int j) => In(i, j) && open[j * n + i];
        Vec2 Mid(int i, int j) => new(o + (i + 0.5) * g, o + (j + 0.5) * g);
        bool[] reached = Reached(open, n, g, o, start);
        // from an open place straight into a wall, four cells wide: what is behind it?
        var through = new List<Band>();
        var hidden = new List<Band>();
        for (int j = 1; j < n - 1; j++)
            for (int i = 1; i < n - 1; i++)
                for (int d = 0; d < 4; d++)
                {
                    var (di, dj) = d switch { 0 => (1, 0), 1 => (0, 1), 2 => (-1, 0), _ => (0, -1) };
                    var (si, sj) = (-dj, di);
                    // two free cells before it
                    bool good = reached[j * n + i];
                    for (int k = 0; k < 4 && good; k++) for (int b = 0; b < 3; b++) good &= Open(i + k * si - b * di, j + k * sj - b * dj);
                    if (!good || Blocked(ter, Mid(i, j) + new Vec2(1.5 * si * g, 1.5 * sj * g), new Vec2(di, dj), g)) continue;
                    int far = 0;
                    bool All(int a, bool want)
                    {
                        for (int k = 0; k < 4; k++) if (!In(i + k * si + a * di, j + k * sj + a * dj) || Open(i + k * si + a * di, j + k * sj + a * dj) != want) return false;
                        return true;
                    }
                    while (far <= Thick && All(far + 1, false)) far++;
                    if (far == 0) continue;
                    if (far <= Thick)
                    {
                        // (each once, from the side one comes from, and only where it is a short cut)
                        if (All(far + 1, true) && All(far + 2, true) && All(far + 3, true) && Way(open, n, (j + si) * 0 + (j + sj) * n + i + si, (j + sj + (far + 1) * dj) * n + i + si + (far + 1) * di) > 6.0 / g
                            && !Blocked(ter, Mid(i, j) + new Vec2(1.5 * si * g + (far + 1) * di * g, 1.5 * sj * g + (far + 1) * dj * g), new Vec2(-di, -dj), g)) through.Add(new Band(i, j, di, dj, far));
                        continue;
                    }
                    bool rock = true;
                    for (int a = 1; a <= 1 + Deep + 1 && rock; a++) for (int k = -(Wide - 4) / 2 - 1; k < 4 + (Wide - 4) / 2 + 1; k++) rock &= In(i + k * si + a * di, j + k * sj + a * dj) && !Open(i + k * si + a * di, j + k * sj + a * dj);
                    if (rock) hidden.Add(new Band(i, j, di, dj, 1));
                }
        int there = 0;
        for (int tries = 0; there < options.Walls && tries < 60 && through.Count + hidden.Count > 0; tries++)
        {
            bool chamber = hidden.Count > 0 && (through.Count == 0 || rng.NextDouble() < 0.6);
            List<Band> from = chamber ? hidden : through;
            Band b = from[(int)(rng.NextDouble() * from.Count)];
            from.Remove(b);
            Vec2 way = new(b.Di, b.Dj), side = new(-b.Dj, b.Di), face = Mid(b.I, b.J) + way * (g / 2) + side * (1.5 * g);
            bool near = false;
            foreach (WorkSpec s in made) near |= MathUtil.Hypot(s.At.X - face.X, s.At.Y - face.Y) < (s.Kind == "wall" ? 5 : 1.2);
            if (near) continue;
            Dig(ter, n, g, b, chamber, face, way, side, salvage, options, rng, made);
            there++;
        }
    }

    /// <summary>Something stands in the way of who wants to work there: the first half metre from the wall.</summary>
    private static bool Blocked(Terrain ter, Vec2 cell, Vec2 into, double g)
    {
        var side = new Vec2(-into.Y, into.X);
        for (double u = -0.45; u <= 0.46; u += 0.15)
            for (double v = 0.03; v < 0.72; v += 0.11)
            {
                Vec2 p = cell + into * (g / 2 - v) + side * u;
                if (Math.Abs(ter.Height(p.X, p.Y)) > 0.03) return true;
                foreach (double z in new[] { 0.05, 0.25, 0.5, 0.9, 1.5 }) if (ter.SolidAt(new Vec3(p.X, p.Y, z))) return true;
            }
        return false;
    }

    private static bool[] Reached(bool[] open, int n, double g, double o, Room start)
    {
        var seen = new bool[open.Length];
        int at = (int)((start.Center.Y - o) / g) * n + (int)((start.Center.X - o) / g);
        var q = new Queue<int>();
        q.Enqueue(at);
        seen[at] = true;
        while (q.Count > 0)
        {
            int k = q.Dequeue();
            foreach (int m in new[] { k - 1, k + 1, k - n, k + n }) if (m >= 0 && m < seen.Length && open[m] && !seen[m]) { seen[m] = true; q.Enqueue(m); }
        }
        return seen;
    }

    /// <summary>How many cells it is from one to the other on foot.</summary>
    private static double Way(bool[] open, int n, int from, int to)
    {
        var far = new Dictionary<int, int> { [from] = 0 };
        var q = new Queue<int>();
        q.Enqueue(from);
        while (q.Count > 0)
        {
            int k = q.Dequeue(), d = far[k];
            if (k == to) return d;
            if (d > 60) break;
            foreach (int m in new[] { k - 1, k + 1, k - n, k + n }) if (m >= 0 && m < open.Length && open[m] && far.TryAdd(m, d + 1)) q.Enqueue(m);
        }
        return double.PositiveInfinity;
    }

    private static void Dig(Terrain ter, int n, double g, Band b, bool chamber, Vec2 face, Vec2 way, Vec2 side, List<SalvageItem> salvage, BunkerOptions options, Rng rng, List<WorkSpec> made)
    {
        const double half = WorkKinds.WallWide / 2, high = WorkKinds.WallHigh;
        double deep = b.Long * g, top = BunkerGenerator.WallHeight;
        void Box(double u0, double u1, double v0, double v1, double z0, double z1, bool cut = false)
        {
            Vec2 p = face + side * u0 + way * v0, q = face + side * u1 + way * v1;
            double x0 = Math.Min(p.X, q.X), x1 = Math.Max(p.X, q.X), y0 = Math.Min(p.Y, q.Y), y1 = Math.Max(p.Y, q.Y);
            if (cut) ter.Cut(new Aabb(x0, y0, z0, x1, y1, z1), "wall");
            else ter.AddAabb(x0, y0, z0, x1, y1, z1, Materials.Concrete, "wall");
        }
        Box(-half, half, -0.001, deep + 0.001, -1, high, cut: true);
        // (rock that nothing touched had no walls yet)
        if (b.Long > 2)
        {
            Box(-half - g, -half, g, deep - g, 0, top);
            Box(half, half + g, g, deep - g, 0, top);
            Box(-half, half, g, deep - g, high, top);
        }
        var cells = new List<int>();
        int Cell(int k, int a) => (b.J + k * b.Di + a * b.Dj) * n + b.I - k * b.Dj + a * b.Di;
        for (int a = 1; a <= b.Long; a++) for (int k = 1; k <= 2; k++) cells.Add(Cell(k, a));
        int locker = 0;
        if (chamber)
        {
            double w = Wide * g / 2, end = deep + (Deep - 1) * g;
            Box(-w - g, -half, 0, deep, 0, top);
            Box(half, w + g, 0, deep, 0, top);
            Box(-w - g, -w, deep, end + g, 0, top);
            Box(w, w + g, deep, end + g, 0, top);
            Box(-w, w, end, end + g, 0, top);
            for (int a = b.Long + 1; a < b.Long + Deep; a++) for (int k = -(Wide - 4) / 2; k < 4 + (Wide - 4) / 2; k++) cells.Add(Cell(k, a));
            if (rng.NextDouble() < 0.5) locker = rng.NextDouble() < 0.5 ? -1 : 1;
            // what somebody walled up was worth it
            int finds = 2 + (int)(2 * rng.NextDouble());
            for (int i = 0; i < finds; i++)
            {
                SalvageKind kind = SalvagePlanner.Draw(rng, options.Floor + 1, true);
                double u = (i + 0.5) / finds * 2 * (w - 0.25) - (w - 0.25) + 0.15 * (rng.NextDouble() - 0.5), v = deep + 1.25 + 0.3 * rng.NextDouble(); // (past where a locker falls)
                Vec2 p = face + side * u + way * v;
                var c = new Vec3(p.X, p.Y, ter.Height(p.X, p.Y) + kind.Size.Z / 2);
                salvage.Add(new SalvageItem(kind, c, ter.AddDrawn(c, kind.Size, Mat3.FromYawPitchRoll(rng.NextDouble() * Math.PI, 0, 0), kind.Material, "salvage", ghost: true), true));
            }
        }
        // its front towards who comes
        Vec2 at = face + way * (Recess + WorkKinds.WallThick / 2);
        Add(ter, made, new WorkSpec("", "wall", new Vec3(at.X, at.Y, 0), Math.Atan2(way.X, -way.Y), 0, options.Floor, locker, cells.ToArray()));
    }

    // ---------------------------------------------------------------- doors without current

    private static void Circuits(Terrain ter, bool[] open, int n, double g, Room start, List<Door> doors, int count, Rng rng, List<WorkSpec> made)
    {
        bool[] reached = Reached(open, n, g, ter.Origin, start); // (shut doors are no way)
        for (int i = 0; i < doors.Count && count > 0; i++)
        {
            Door d = doors[i];
            if (d.Lock == DoorLock.Welded) continue;
            Vec2 along = d.AlongX ? new(1, 0) : new(0, 1), across = new(-along.Y, along.X), mid = new(d.At.X, d.At.Y);
            (Vec2 At, double Yaw)? best = null;
            int least = int.MaxValue;
            foreach (int near in new[] { -1, 1 })
            {
                // from where one comes first
                Vec2 p = mid + along * (near * 0.4);
                int k = (int)((p.Y - ter.Origin) / g) * n + (int)((p.X - ter.Origin) / g);
                if (!reached[k]) continue;
                foreach (double off in new[] { 0.50, 0.62, 0.75 })
                    foreach (int wall in new[] { 1, -1 })
                    {
                        Vec2 at = mid + along * (near * off) + across * (wall * (d.Width / 2 - 0.055));
                        // (rather where the open door does not stand before it, and where it does not swing at whoever works there)
                        int bad = Leaf(d, at, across * -wall);
                        if (bad < least && Fits(at, across * -wall)) (least, best) = (bad, (at, Math.Atan2(across.X * wall, -across.Y * wall)));
                    }
            }
            if (best is not { } b) continue;
            doors[i] = d with { Lock = DoorLock.Powered };
            Add(ter, made, new WorkSpec("", "circuit", new Vec3(b.At.X, b.At.Y, 0.05), b.Yaw, 0, 0, i, Array.Empty<int>()));
            count--;
        }

        // 2: the leaf hides it once it is open; 1: it comes to rest on this side of the doorway; 0: neither
        int Leaf(Door d, Vec2 at, Vec2 out_)
        {
            var (prim, home) = d.Leaves[Door.Open][0];
            Prim leaf = ter.Prims[prim];
            var s = new Vec2(-out_.Y, out_.X);
            for (double u = -0.12; u <= 0.13; u += 0.04)
                for (double v = -0.05; v < 0.40; v += 0.02)
                {
                    Vec2 p = at + s * u + out_ * v;
                    Vec3 l = leaf.Rotation.TransposeMultiply(new Vec3(p.X - home.X, p.Y - home.Y, 0));
                    if (Math.Abs(l.X) < leaf.HalfExtents.X + 0.10 && Math.Abs(l.Y) < leaf.HalfExtents.Y) return 2; // (with its wheels)
                }
            Vec2 along = d.AlongX ? new(1, 0) : new(0, 1);
            return ((home.X - d.At.X) * along.X + (home.Y - d.At.Y) * along.Y) * ((at.X - d.At.X) * along.X + (at.Y - d.At.Y) * along.Y) > 0 ? 1 : 0;
        }

        bool Fits(Vec2 at, Vec2 out_)
        {
            var s = new Vec2(-out_.Y, out_.X);
            for (double u = -0.13; u <= 0.14; u += 0.065)
            {
                // on a wall, and nothing before it
                foreach (double z in new[] { 0.1, 0.25, 0.37 })
                {
                    Vec2 w = at + s * u - out_ * 0.075;
                    if (!ter.SolidAt(new Vec3(w.X, w.Y, z))) return false;
                    for (double v = -0.035; v < 0.62; v += 0.08)
                    {
                        Vec2 f = at + s * u + out_ * v;
                        if (ter.SolidAt(new Vec3(f.X, f.Y, z))) return false;
                    }
                }
                if (Math.Abs(ter.Height((at + out_ * 0.4).X, (at + out_ * 0.4).Y)) > 0.03) return false;
            }
            return true;
        }
    }
}
