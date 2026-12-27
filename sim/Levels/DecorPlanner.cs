using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

/// <summary>Paints a finished level and writes on its walls. Own random stream, and nothing of it takes any room: a level is the same
/// with it and without it.</summary>
public static class DecorPlanner
{
    // (dark green to the height of the eyes is what every garrison had in store)
    private static readonly Vec3 Green = new(0.050, 0.115, 0.070), Sea = new(0.070, 0.165, 0.165), Slate = new(0.11, 0.15, 0.18), Brown = new(0.17, 0.085, 0.05), Ochre = new(0.55, 0.45, 0.27), Cream = new(0.60, 0.56, 0.44),
        Mint = new(0.47, 0.57, 0.47), Lime = new(0.66, 0.66, 0.62), Pale = new(0.58, 0.60, 0.59), Faded = new(0.40, 0.42, 0.36), Ink = new(0.03, 0.03, 0.03), Oxide = new(0.33, 0.07, 0.03), Orange = new(0.62, 0.20, 0.03);

    private const byte Hall = 0, Quarters = 1, Staff = 2, Clean = 3, Works = 4, Stores = 5, Lock = 6;

    /// <summary>What a room of this use is painted like.</summary>
    private static byte Kind(RoomUse use) => use switch
    {
        RoomUse.Barracks or RoomUse.Mess or RoomUse.Guard => Quarters,
        RoomUse.Office or RoomUse.Briefing or RoomUse.Archive or RoomUse.Signals or RoomUse.Control => Staff,
        RoomUse.Infirmary or RoomUse.Laboratory or RoomUse.Kitchen or RoomUse.Wash => Clean,
        RoomUse.Plant => Works,
        RoomUse.Store or RoomUse.Larder or RoomUse.Armoury => Stores,
        RoomUse.Filter or RoomUse.GasLock => Lock,
        _ => Hall,
    };

    private static Finish[] Finishes(Fate fate, Rng rng)
    {
        double wear = fate switch { Fate.Machines => 0.12, Fate.Count => 0.75, Fate.Fire => 0.65, _ => 0.5 } + 0.2 * rng.NextDouble(), high = 1.38 + 0.12 * rng.NextDouble();
        // (the green of each batch is a little different)
        Vec3 dado = (fate == Fate.Fever ? Sea : Green) * (0.85 + 0.4 * rng.NextDouble());
        Vec3 upper = fate switch { Fate.Fire => Ochre, Fate.Gas => Mint, Fate.Fever => Lime, Fate.Machines => Pale, Fate.Count => Faded, _ => rng.NextDouble() < 0.5 ? Cream : Pale };
        Vec3 line = fate switch { Fate.Machines => Orange, Fate.Fire => Oxide, Fate.Gas => new(0.60, 0.45, 0.06), _ => Ink };
        bool rubbed = fate == Fate.Fever, dust = fate == Fate.Gas;
        (Vec3, Vec3)? tiles = (new(0.42, 0.41, 0.37), new(0.13, 0.12, 0.11)), lino = fate == Fate.Machines ? (new(0.30, 0.31, 0.29), new(0.26, 0.27, 0.25)) : (new(0.24, 0.13, 0.08), new(0.20, 0.11, 0.07));
        return new Finish[]
        {
            new(upper, dado, high, line, 0.05, wear) { Rubbed = rubbed, Residue = dust },
            new(upper, dado * 1.15, high, line, 0.05, wear) { Rubbed = rubbed },
            new(Cream, Brown, high - 0.25, Ink, 0.04, 0.7 * wear) { Rubbed = rubbed, Floor = lino },
            new(Lime, new Vec3(0.60, 0.62, 0.60), 1.65, dado, 0.06, 0.6 * wear) { Tiles = true, Rubbed = rubbed, Floor = tiles },
            new(Pale * 0.9, Slate, 1.2, line, 0.10, wear) { Warning = true },
            new(Cream * 0.95, Green * 1.6, 0.9, Ink, 0, Math.Min(1, wear + 0.2)),
            new(Pale, Slate, 1.5, line, 0.16, wear) { Warning = true, Residue = dust },
        };
    }

    internal static Decor Paint(Terrain ter, bool[] open, int n, double g, IReadOnlyList<Room> rooms, Room start, IReadOnlyList<RoomUse> uses, Gate? gate, Vec2? lift, IReadOnlyList<Door> doors, IReadOnlyList<Remains> dead,
        Fate fate, int floor, int seed)
    {
        var rng = new Rng(unchecked(seed * 6271 + 401));
        double In(double a, double b) => a + (b - a) * rng.NextDouble();
        T Any<T>(IReadOnlyList<T> of) => of[(int)(rng.NextDouble() * of.Count)];
        double o = ter.Origin;
        bool Open(Vec2 p)
        {
            int i = (int)Math.Floor((p.X - o) / g), j = (int)Math.Floor((p.Y - o) / g);
            return i >= 0 && j >= 0 && i < n && j < n && open[j * n + i];
        }
        Vec2 Mid(int k) => new(o + (k % n + 0.5) * g, o + (k / n + 0.5) * g);

        var map = new byte[n * n];
        var room = new int[n * n];
        for (int k = 0; k < map.Length; k++)
        {
            Vec2 p = Mid(k);
            room[k] = -1;
            for (int i = 0; i < rooms.Count; i++)
                if (Math.Abs(p.X - rooms[i].Center.X) < rooms[i].Width / 2 + 0.01 && Math.Abs(p.Y - rooms[i].Center.Y) < rooms[i].Depth / 2 + 0.01) { room[k] = i; break; }
            if (room[k] >= 0 && room[k] < uses.Count) map[k] = Kind(uses[room[k]]);
        }

        var decals = new List<Decal>();
        // a flat piece of wall, seen from p along -out, with nothing before it
        Vec3? Face(Vec2 p, Vec2 out_, double z, double wide, double high)
        {
            double t = 0;
            while (t < 1.6 && !ter.SolidAt(new Vec3(p.X - out_.X * t, p.Y - out_.Y * t, z))) t += 0.01;
            if (t is 0 or >= 1.6) return null;
            var at = new Vec2(p.X - out_.X * t, p.Y - out_.Y * t);
            var right = new Vec2(-out_.Y, out_.X);
            for (int i = -4; i <= 4; i++)
                for (int j = -1; j <= 1; j++)
                {
                    double u = i * 0.125 * wide, h = z + j * 0.5 * high;
                    Vec2 q = at + right * u;
                    if (Open(q - out_ * 0.1) || !Open(q + out_ * 0.12) || !ter.SolidAt(new Vec3(q.X - out_.X * 0.03, q.Y - out_.Y * 0.03, h))) return null;
                    for (double f = 0.02; f < 0.5; f += 0.03) if (ter.SolidAt(new Vec3(q.X + out_.X * f, q.Y + out_.Y * f, h))) return null;
                }
            return new Vec3(at.X, at.Y, z);
        }
        bool Put(Print print, Vec2 from, Vec2 out_, double z, double high, string says)
        {
            double wide = high * print.W / print.H;
            if (Face(from, out_, z, wide, high) is not { } at) return false;
            foreach (Decal d in decals)
                if (Math.Abs(d.At.Z - z) < 0.5 * (d.Height + high) + 0.04 && MathUtil.Hypot(d.At.X - at.X, d.At.Y - at.Y) < 0.5 * (d.Width + wide) + 0.08) return false;
            decals.Add(new Decal(print, at, new Vec3(out_.X, out_.Y, 0), new Vec3(-out_.Y, out_.X, 0), wide, high, says));
            return true;
        }
        void Lay(Print print, Vec2 at, double yaw, double wide, double deep, string says)
        {
            if (!Open(at) || Math.Abs(ter.Height(at.X, at.Y)) > 0.03) return;
            var right = new Vec3(Math.Cos(yaw), Math.Sin(yaw), 0);
            decals.Add(new Decal(print, new Vec3(at.X, at.Y, ter.Height(at.X, at.Y)), Vec3.UnitZ, right, wide, deep, says));
        }
        Vec2[] ways = { new(1, 0), new(0, 1), new(-1, 0), new(0, -1) };
        var halls = new List<int>();
        for (int k = 0; k < open.Length; k++) if (open[k] && room[k] < 0) halls.Add(k);
        // tries it somewhere on a wall
        bool Somewhere(Print print, double z, double high, string says, Func<int, bool> where, int tries = 60)
        {
            for (int t = 0; t < tries; t++)
            {
                int k = (int)(rng.NextDouble() * open.Length);
                if (open[k] && where(k) && Put(print, Mid(k), Any(ways), z, high, says)) return true;
            }
            return false;
        }

        // ---- stencils: beside each door what is behind it, at the corners which way is out
        var numbers = new SortedDictionary<int, int>();
        for (int i = 0; i < rooms.Count && i < uses.Count; i++)
        {
            Room rm = rooms[i];
            if (!rm.Big || ReferenceEquals(rm, start) || uses[i] == RoomUse.Lift) continue;
            int which = numbers[(int)uses[i]] = numbers.GetValueOrDefault((int)uses[i]) + 1;
            string name = $"{NameOf(uses[i])} {which}";
            Print print = Prints.Stencil(name, Prints.Black, rng, fate == Fate.Machines ? 0.02 : 0.10);
            foreach (Vec2 d in ways)
            {
                bool along = d.X != 0;
                double half = along ? rm.Width / 2 : rm.Depth / 2, side = along ? rm.Depth / 2 : rm.Width / 2;
                Vec2 At(double u, double v) => new(rm.Center.X + d.X * (half + v) - d.Y * u, rm.Center.Y + d.Y * (half + v) + d.X * u);
                double from = double.NaN;
                for (double u = -side; u <= side + 0.01; u += 0.05)
                {
                    bool gap = u < side && Open(At(u, 0.06));
                    if (gap && double.IsNaN(from)) from = u;
                    if (gap || double.IsNaN(from)) continue;
                    double wide = 0.13 * print.W / print.H;
                    foreach (double s in rng.NextDouble() < 0.5 ? new[] { -1.0, 1 } : new[] { 1.0, -1 })
                    {
                        double u0 = s > 0 ? u + 0.14 + wide / 2 : from - 0.14 - wide / 2;
                        // out of the wall into the passage
                        double v = 0.1;
                        while (v < 1.3 && !Open(At(u0, v))) v += 0.05;
                        if (v < 1.3 && Put(print, At(u0, v + 0.2), d, 1.72, 0.13, name)) break;
                    }
                    from = double.NaN;
                }
            }
        }
        var steps = new int[open.Length];
        Array.Fill(steps, -1);
        Vec2 way = gate?.From(0, 0.3) ?? lift ?? new Vec2(start.Center.X, start.Center.Y);
        var queue = new Queue<int>();
        for (int k = 0; k < open.Length; k++) if (open[k] && (Mid(k) - way).Length < 0.5) { steps[k] = 0; queue.Enqueue(k); }
        while (queue.Count > 0)
        {
            int k = queue.Dequeue();
            foreach (int by in new[] { 1, -1, n, -n }) if (k + by is >= 0 and var q && q < open.Length && open[q] && steps[q] < 0) { steps[q] = steps[k] + 1; queue.Enqueue(q); }
        }
        if (halls.Count > 0)
            for (int i = 0, made = 0, most = 2 + rooms.Count / 2; i < 260 && made < most; i++)
            {
                int k = Any(halls);
                Vec2 out_ = Any(ways);
                int right = -(int)out_.Y + n * (int)out_.X, a = k + 3 * right, b = k - 3 * right;
                if (steps[k] < 8 || a < 0 || b < 0 || a >= steps.Length || b >= steps.Length || steps[a] < 0 || steps[b] < 0 || Math.Abs(steps[a] - steps[b]) < 5) continue;
                bool there = steps[a] < steps[b];
                // (where the count was never right the arrows are not either)
                if (fate == Fate.Count && rng.NextDouble() < 0.45) there = !there;
                string says = there ? "WAY OUT >" : "< WAY OUT";
                bool far = true;
                foreach (Decal d in decals) far &= !d.Says.Contains("WAY OUT") || MathUtil.Hypot(d.At.X - Mid(k).X, d.At.Y - Mid(k).Y) > 3.5;
                if (far && Put(Prints.Stencil(says, Prints.Red, rng), Mid(k), out_, In(1.75, 1.9), 0.14, says)) made++;
            }
        Somewhere(Prints.Stencil($"LEVEL {floor + 1}", Prints.Black, rng), 1.78, 0.30, $"LEVEL {floor + 1}", k => room[k] >= 0 && ReferenceEquals(rooms[room[k]], start));
        if (lift is Vec2 pad) Somewhere(Prints.Stencil($"LEVEL {floor + 1}", Prints.Black, rng), 1.78, 0.26, $"LEVEL {floor + 1}", k => (Mid(k) - pad).Length < 3, 200);

        // ---- pasted and written by those who were there
        for (int i = 1 + rooms.Count / 3; i > 0; i--)
        {
            var (drawing, text, second) = Any(Posters(fate));
            Somewhere(Prints.Poster(drawing, text, Cream * In(0.75, 1.05), Ink, second, new(0.45, 0.42, 0.33), rng), In(1.5, 1.62), 0.72, text.Replace('\n', ' '), k => room[k] < 0 || Kind(uses.Count > room[k] ? uses[room[k]] : RoomUse.Store) is Hall or Quarters or Staff);
        }
        foreach (string text in Written(fate, rng))
        {
            bool stencil = fate == Fate.Machines;
            Print p = stencil ? Prints.Stencil(text, Prints.Black, rng, 0.01) : Prints.Scrawl(text, fate switch { Fate.Fever => Prints.Red, Fate.Count => Prints.Coal, Fate.Gas => Prints.Chalk, _ => Any(new[] { Prints.Chalk, Prints.Coal }) }, rng);
            int lines = text.Split('\n').Length;
            Somewhere(p, stencil ? In(1.5, 1.7) : In(1.25, 1.6), (stencil ? 0.10 : 0.15) * lines + 0.03 * (lines - 1), text.Replace('\n', ' '), _ => true, 120);
        }
        // days, or heads, in fives
        int tallies = fate switch { Fate.Fire => 3, Fate.Count => 4, Fate.Machines => 0, Fate.None => 1, _ => 2 };
        for (int i = 0; i < tallies; i++)
        {
            int count = fate == Fate.Count ? (rng.NextDouble() < 0.7 ? 58 : 57) : fate == Fate.Fire ? 25 * (1 + (int)(5 * rng.NextDouble())) + (int)(9 * rng.NextDouble()) : 6 + (int)(35 * rng.NextDouble());
            int row = count > 60 ? 8 : 4;
            Print p = Prints.Tally(count, row, Prints.Scratch, rng);
            Somewhere(p, In(0.95, 1.2), 0.0085 * p.H, $"{count} strokes", k => room[k] >= 0 && Kind(uses.Count > room[k] ? uses[room[k]] : RoomUse.Store) is Quarters or Staff or Stores or Hall, 160);
        }

        // ---- on the floor
        if (fate is Fate.Fire or Fate.None or Fate.Gas or Fate.Fever)
            foreach (Remains r in dead)
                if (rng.NextDouble() < 0.25 && r.Middle.Z < 0.3)
                    Lay(Prints.Blot(34, 26, Prints.Dried, rng), new Vec2(r.Middle.X + In(-0.15, 0.15), r.Middle.Y + In(-0.15, 0.15)), In(0, 6.2), In(0.5, 1.1), In(0.4, 0.8), "stain");
        if (fate == Fate.Gas) // chloride of lime before every door
            foreach (Door d in doors) Lay(Prints.Blot(60, 34, Prints.Powder, rng, 0.85), new Vec2(d.At.X, d.At.Y), In(0, 6.2), 1.5, 1.1, "lime");
        if (fate == Fate.Fever) foreach (Vec3 dash in Middle(open, n, steps, halls)) Lay(Prints.Stencil("-", Prints.Yellow, rng, 0.12), new Vec2(o + (dash.X + 0.5) * g, o + (dash.Y + 0.5) * g), dash.Z, 0.42, 0.45, "middle");
        return new Decor(fate, open, map, n, g, o, Finishes(fate, new Rng(unchecked(seed * 31 + 9))), decals);
    }

    /// <summary>Dashes along the middle of the passages, from the ends towards the way out: cell and direction.</summary>
    private static List<Vec3> Middle(bool[] open, int n, int[] steps, List<int> halls)
    {
        var l = new List<Vec3>();
        int Room(int k, int by) { int c = 0; for (int q = k + by; q >= 0 && q < open.Length && open[q] && c < 12; q += by) c++; return c; }
        foreach (int k in halls)
        {
            if (steps[k] < 0) continue;
            int e = Room(k, 1), w = Room(k, -1), s = Room(k, n), t = Room(k, -n), across = e + w, up = s + t;
            // a passage runs the longer way; this cell is in the middle of the shorter one
            if (up > across + 3 && e - w is 0 or 1 && up > 5 && across < 11 && k / n % 4 == 0) { if (up > across + 3) l.Add(new Vec3(k % n + (e > w ? 0.5 : 0), k / n, Math.PI / 2)); }
            else if (across > up + 3 && s - t is 0 or 1 && up < 11 && k % n % 4 == 0 && across > up + 3) l.Add(new Vec3(k % n, k / n + (s > t ? 0.5 : 0), 0));
        }
        return l;
    }

    private static string NameOf(RoomUse u) => u switch { RoomUse.GasLock => "GAS LOCK", RoomUse.Filter => "FILTER ROOM", RoomUse.Wash => "WASHROOM", RoomUse.Observation => "LOOKOUT", RoomUse.Store => "STORES", _ => u.ToString().ToUpperInvariant() };

    /// <summary>What was written on the walls towards the end: a few of them, never the same ones.</summary>
    private static List<string> Written(Fate fate, Rng rng)
    {
        string[] all = fate switch
        {
            Fate.Fire => new[] { "ORDER 5 ?", "NOTHING LEFT\nIN THE LARDER", "88 S", "THEY KNOCKED\nUNTIL 07:20", "EVERY FULL HOUR", "41", "LIGHT WIND\nFROM THE EAST", "BIRCH", "DAY 131" },
            Fate.Gas => new[] { "DO NOT SIT DOWN", "BREATHE SLOWLY", "MASKS ON", "GARLIC !", "22 FILTERS\n57 MEN", "NOT THIS WELL", "OTHER SIDE\nIS WORSE", "DO NOT KNEEL", "SEALS\nSINCE SPRING" },
            Fate.Fever => new[] { "WALK IN\nTHE MIDDLE", "GLOVES ON !", "ONE TAP: FOOD\nTWO: SIT DOWN\nTHREE: IT IS ME", "NOT THE WALL", "DO NOT SHAKE\nHANDS", "THEY CANNOT\nHEAR YOU", "41 / 57" },
            Fate.Machines => new[] { "BED 14 / 57", "LAMP 118 / 212", "DOOR 6 OILED 02:10", "SWEPT 06:00", "BED 31 / 57", "LAMP 9 / 212", "PIPE 2 REPAIRED", "PERSONS: 1", "NOT YET", "KEEP" },
            Fate.Count => new[] { "58", "WE COUNT\nALOUD", "SAY YOUR\nOWN NUMBER", "NOT ROUND\nTHE CORNER", "57 57 57 58", "WHO WASHED IT ?", "SIT DOWN\nKEEP QUIET" },
            _ => new[] { "T. B. WAS HERE", "KRALL SELLS\nSYRUP", "31 DAYS", "LENTILS" },
        };
        var l = new List<string>(all);
        int keep = fate switch { Fate.None => 1, Fate.Machines => 7, _ => 4 };
        while (l.Count > keep) l.RemoveAt((int)(rng.NextDouble() * l.Count));
        return l;
    }

    private static readonly string[] Mask =
    {
        "....######....", "..##########..", ".############.", ".###oo##oo###.", "##oooo##oooo##", "##oooo##oooo##", ".##oo####oo##.", ".############.", "..####xx####..", "...##xxxx##...", "....#xxxx#....", ".....xxxx.....", ".....xxxx.....",
    }, Hand =
    {
        "....#.#.......", "..#.#.#.#.....", "..#.#.#.#.....", "..#.#.#.#.....", "..#.#.#.#..#..", "..#######.##..", "..##########..", "..#########...", "..########....", "...######.....", "...oooooo.....", "...oooooo.....", "...oooooo.....",
    }, Eye =
    {
        "......##......", "...########...", ".###..oo..###.", "##...oooo...##", "#...oo##oo...#", "#...oo##oo...#", "##...oooo...##", ".###..oo..###.", "...########...", "......##......",
    }, Ear =
    {
        "...######.....", "..##....##....", ".##..oo..##...", ".#..o..o..#...", ".#..o..o..#...", ".#...o....#...", "..#...o..##...", "...#..o.##....", "...#.o.##.....", "...#..##......", "...####.......",
    }, Bolt =
    {
        ".......###....", "......###.....", ".....###......", "....###.......", "...#######....", "......###.....", ".....###......", "....###.......", "...##.........", "..#...........",
    }, Tin =
    {
        "..##########..", ".############.", ".#oooooooooo#.", ".#o##o##o##o#.", ".#oooooooooo#.", ".#oxxxxxxxxo#.", ".#oxxxxxxxxo#.", ".#oooooooooo#.", ".############.", "..##########..",
    };

    private static (string[], string, Vec3)[] Posters(Fate fate)
    {
        Vec3 red = new(0.42, 0.05, 0.03), blue = new(0.08, 0.16, 0.30), green = new(0.10, 0.25, 0.12);
        var always = new[] { (Mask, "CHECK\nIT NOW", green), (Ear, "THEY\nLISTEN", red), (Tin, "WASTE\nNOTHING", red) };
        return fate switch
        {
            Fate.Fire => new[] { always[1], always[2], (Bolt, "GATE:\n90 S", red), (Eye, "WATCH\nTHE SKY", blue) },
            Fate.Gas => new[] { (Mask, "NO DRILL\nFRIDAY", red), always[0], (Hand, "TOUCH\nNOTHING", green) },
            Fate.Fever => new[] { (Hand, "GLOVES\nON", red), (Eye, "SEE THE\nDOCTOR", blue), (Hand, "WASH\nTHEM", blue) },
            Fate.Machines => new[] { (Bolt, "LEAVE IT\nTO THEM", new(0.62, 0.20, 0.03)), always[1], (Eye, "UNIT 7\nSEES", blue) },
            Fate.Count => new[] { (Eye, "COUNT\nALOUD", red), always[1], (Tin, "57 BOWLS", blue) },
            _ => always,
        };
    }

    /// <summary>Everything that may be written anywhere (for the tests: the letters have to exist).</summary>
    public static IEnumerable<string> Texts()
    {
        foreach (Fate f in Enum.GetValues<Fate>())
        {
            foreach (string s in Written(f, new Rng(1))) yield return s;
            foreach (var (_, s, _) in Posters(f)) yield return s;
        }
        foreach (RoomUse u in Enum.GetValues<RoomUse>()) yield return NameOf(u) + " 0123456789";
        yield return "WAY OUT > < LEVEL";
    }
}
