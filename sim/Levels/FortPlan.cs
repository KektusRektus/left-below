using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

/// <summary>What a floor of a fort is mostly for. Real ones keep the fighting and the machines near the way in, the
/// quarters under it and the command where it is safest.</summary>
public enum FortTheme { Whole, Entrance, Quarters, Command, Works }

/// <summary>A rectangle of open cells: from (X0, Y0) up to, not including, (X1, Y1).</summary>
public readonly record struct CellRect(int X0, int Y0, int X1, int Y1)
{
    public int W => X1 - X0;
    public int H => Y1 - Y0;
    public int Area => W * H;
}

/// <summary>
/// The floor plan of a fort, on a grid of 0.25 m cells, laid out as such places were built: an entrance hall watched from a
/// guard room, a passage with a bend, a gas lock with a wash next to it, then one long gallery with cross passages, and
/// rooms between them that open on the gallery or on each other. What a room is for follows from its size, how far in it
/// lies and what is next to it: the kitchen by the mess, the larder by the kitchen, signals by the operations room.
/// </summary>
public sealed class FortPlan
{
    /// <summary>Thickness of every wall between two spaces, in cells (0.75 m: a doorway is a short passage).</summary>
    public const int Wall = 3;
    private const int DoorWay = 4, Least = 9;

    public sealed class Space
    {
        public CellRect Area;
        public RoomUse Use;
        /// <summary>A passage, not a room.</summary>
        public bool Passage;
        /// <summary>The use was given by the layout, not by the programme.</summary>
        public bool Fixed;
        /// <summary>Before the gas lock: nothing else opens on it.</summary>
        public bool Outside;
        /// <summary>What it opens on.</summary>
        public readonly List<Space> Next = new();
        /// <summary>Doorways to go through from the way in.</summary>
        public int Steps = -1;
    }

    private readonly Rng _rng;
    private readonly int _side;
    private readonly List<Space> _spaces = new();
    private readonly List<CellRect> _ways = new();

    public IReadOnlyList<Space> Spaces => _spaces;
    /// <summary>Doorways and other openings through walls.</summary>
    public IReadOnlyList<CellRect> Ways => _ways;
    public Space Start { get; private set; } = null!;
    /// <summary>The freight lift's hall on a floor that has one below it (null: none).</summary>
    public Space? LiftHall { get; private set; }

    /// <summary>A point in the gallery just behind the gas lock (a floor without one: where the gallery begins) [cells].</summary>
    public Vec2 Inside { get; private set; }

    private FortPlan(Rng rng, int side) => (_rng, _side) = (rng, side);

    private int In(int a, int b) => a + (int)((b - a + 1) * _rng.NextDouble());

    /// <param name="side">Cells per side of the whole level.</param>
    /// <param name="entrance">The floor with the way in (false: one comes down with the lift).</param>
    /// <param name="lift">A floor lies below.</param>
    public static FortPlan Make(Rng rng, int side, FortTheme theme, bool entrance, bool lift)
    {
        var p = new FortPlan(rng, side - 8); // 1 m of rock all round
        p.Lay(entrance);
        p.Connect();
        p.Assign(theme, lift);
        p.Trim();
        p.Turn(side);
        return p;
    }

    private Space Add(CellRect r, bool passage = false, RoomUse use = RoomUse.Store, bool set = false)
    {
        var s = new Space { Area = r, Passage = passage, Use = use, Fixed = set };
        _spaces.Add(s);
        return s;
    }

    // ---------------------------------------------------------------- the layout

    private void Lay(bool entrance)
    {
        int S = _side, gw = In(6, 7), gy = In((int)(0.38 * S), (int)(0.55 * S));
        int from; // the gallery begins here
        var blocks = new List<CellRect>();
        if (entrance)
        {
            int up = _rng.NextDouble() < 0.5 ? 1 : -1; // the hall lies to this side of the gallery's line
            int hy = up > 0 ? gy + gw + 1 : gy - 13;
            Start = Add(new CellRect(0, hy, 12, hy + 12), use: RoomUse.Entrance, set: true);
            // a passage with a bend: nobody shoots or blows straight in
            int bend = 12 + Wall;
            Space passage = Add(new CellRect(bend, Math.Min(hy, gy), bend + 5, Math.Max(hy + 12, gy + gw)), true);
            int guardY = up > 0 ? gy - Wall - 2 : gy + gw + Wall + 2 - 12;
            // the guard room beside the hall looks into it through a slot
            guardY = up > 0 ? hy - Wall - 11 : hy + 12 + Wall;
            Space guard = Add(new CellRect(0, guardY, 12, guardY + 11), use: RoomUse.Guard, set: true);
            int lx = bend + 5 + Wall;
            Space gas = Add(new CellRect(lx, gy - 1, lx + 9, gy + gw + 1), use: RoomUse.GasLock, set: true);
            from = lx + 9 + Wall;
            Space wash = Add(up > 0 ? new CellRect(lx, gy - 1 - Wall - 9, lx + 9, gy - 1 - Wall) : new CellRect(lx, gy + gw + 1 + Wall, lx + 9, gy + gw + 1 + Wall + 9), use: RoomUse.Wash, set: true);
            Start.Outside = passage.Outside = guard.Outside = gas.Outside = true;
            Join(Start, passage);
            Join(passage, gas);
            Join(gas, wash);
            if (!Join(guard, passage)) Join(guard, Start);
            // what is left above and below the way in
            int low = Math.Min(Math.Min(guard.Area.Y0, hy), wash.Area.Y0) - Wall, high = Math.Max(Math.Max(guard.Area.Y1, hy + 12), wash.Area.Y1) + Wall;
            if (low >= Least + 2) blocks.Add(new CellRect(0, 0, from - Wall, low));
            if (S - high >= Least + 2) blocks.Add(new CellRect(0, high, from - Wall, S));
        }
        else
        {
            Start = Add(new CellRect(0, gy + gw / 2 - 6, 12, gy + gw / 2 + 6), use: RoomUse.Entrance, set: true);
            from = 12 + Wall;
            if (Start.Area.Y0 - Wall >= Least + 2) blocks.Add(new CellRect(0, 0, 12, Start.Area.Y0 - Wall));
            if (S - Start.Area.Y1 - Wall >= Least + 2) blocks.Add(new CellRect(0, Start.Area.Y1 + Wall, 12, S));
        }
        Space gallery = Add(new CellRect(from, gy, S, gy + gw), true);
        Inside = new Vec2(from + 1, gy + gw / 2.0);
        Join(_spaces.Find(s => s.Use == RoomUse.GasLock) ?? Start, gallery);

        // cross passages every 7 to 11 m, the first one often where the gallery begins
        var cross = new List<Space>();
        int x = from, last = from - Wall;
        if (_rng.NextDouble() < 0.5) x += 0; else x += In(20, 30);
        while (x + 5 + Least < S)
        {
            int w = In(5, 6);
            bool north = _rng.NextDouble() < 0.8, south = _rng.NextDouble() < 0.8 || !north;
            var c = new CellRect(x, north ? 0 : gy, x + w, south ? S : gy + gw);
            // over the gallery they are one space: two passages that cross
            Space s = Add(c, true);
            Meet(s, gallery);
            cross.Add(s);
            if (x - Wall - last >= Least) { Between(blocks, last + Wall, x - Wall, gy, gw, S); }
            last = x + w;
            x += w + 2 * Wall + In(26, 40);
        }
        if (S - last - Wall >= Least) Between(blocks, last + Wall, S, gy, gw, S);

        // big floors: a second gallery between two cross passages, so there is a way round
        for (int side = 0; side < 2; side++)
        {
            var reach = cross.FindAll(c => side == 0 ? c.Area.Y0 == 0 : c.Area.Y1 == S);
            if (reach.Count < 2 || (side == 0 ? gy : S - gy - gw) < 30) continue;
            int y = side == 0 ? In(12, gy - Wall - 5 - 12) : In(gy + gw + Wall + 12, S - 12 - 5);
            var g2 = new CellRect(reach[0].Area.X0, y, reach[^1].Area.X1, y + 5);
            Space s = Add(g2, true);
            foreach (Space c in cross) if (c.Area.Y0 <= y && c.Area.Y1 >= y + 5) Meet(s, c);
            var cut = new List<CellRect>();
            foreach (CellRect b in blocks)
            {
                if (b.X1 <= g2.X0 || b.X0 >= g2.X1 || b.Y0 >= g2.Y1 || b.Y1 <= g2.Y0) { cut.Add(b); continue; }
                cut.Add(b with { Y1 = g2.Y0 - Wall });
                cut.Add(b with { Y0 = g2.Y1 + Wall });
            }
            blocks = cut;
        }
        foreach (CellRect b in blocks) Split(b, 0);
    }

    private static void Between(List<CellRect> blocks, int x0, int x1, int gy, int gw, int S)
    {
        blocks.Add(new CellRect(x0, 0, x1, gy - Wall));
        blocks.Add(new CellRect(x0, gy + gw + Wall, x1, S));
    }

    /// <summary>Halves a block until its pieces are rooms.</summary>
    private void Split(CellRect b, int depth)
    {
        if (b.W < Least || b.H < Least) return;
        // most rooms are 2.5 to 5.5 m; now and then a hall, more of them on a big floor
        int most = _rng.NextDouble() < (_side > 140 ? 0.24 : 0.12) ? 32 : In(15, 23);
        bool wide = b.W > most, high = b.H > most;
        if (!wide && !high || b.W < 2 * Least + Wall && b.H < 2 * Least + Wall) { Add(b); return; }
        bool alongX = b.W >= 2 * Least + Wall && (b.W >= b.H || b.H < 2 * Least + Wall);
        int len = alongX ? b.W : b.H, at = Math.Clamp((int)(len * (0.35 + 0.3 * _rng.NextDouble())), Least, len - Least - Wall);
        if (alongX) { Split(b with { X1 = b.X0 + at }, depth + 1); Split(b with { X0 = b.X0 + at + Wall }, depth + 1); }
        else { Split(b with { Y1 = b.Y0 + at }, depth + 1); Split(b with { Y0 = b.Y0 + at + Wall }, depth + 1); }
    }

    // ---------------------------------------------------------------- doorways

    /// <summary>Two passages that run into each other.</summary>
    private static void Meet(Space a, Space b) { a.Next.Add(b); b.Next.Add(a); }

    /// <summary>The wall two spaces share: from, to along it (none: to &lt; from).</summary>
    private static (bool AlongX, int At, int From, int To) Shared(CellRect a, CellRect b)
    {
        if (a.X1 + Wall == b.X0 || b.X1 + Wall == a.X0) return (true, Math.Min(a.X1, b.X1), Math.Max(a.Y0, b.Y0), Math.Min(a.Y1, b.Y1));
        if (a.Y1 + Wall == b.Y0 || b.Y1 + Wall == a.Y0) return (false, Math.Min(a.Y1, b.Y1), Math.Max(a.X0, b.X0), Math.Min(a.X1, b.X1));
        return (false, 0, 0, -1);
    }

    private static bool Touch(Space a, Space b)
    {
        var (_, _, f, t) = Shared(a.Area, b.Area);
        return t - f >= DoorWay + 1;
    }

    private bool Join(Space a, Space b)
    {
        if (a.Next.Contains(b)) return true;
        var (alongX, at, f, t) = Shared(a.Area, b.Area);
        if (t - f < DoorWay) return false;
        int w = a.Passage && b.Passage || t - f > 8 && _rng.NextDouble() < 0.2 ? 5 : DoorWay;
        w = Math.Min(w, t - f);
        int k = In(f, t - w);
        _ways.Add(alongX ? new CellRect(at, k, at + Wall, k + w) : new CellRect(k, at, k + w, at + Wall));
        Meet(a, b);
        return true;
    }

    /// <summary>Rooms open on a passage if they lie on one, otherwise on a room that has a way out; then a few more
    /// doorways, for ways round. What cannot be reached is not built.</summary>
    private void Connect()
    {
        var done = new HashSet<Space>();
        foreach (Space s in _spaces) if (s.Passage || s.Fixed) done.Add(s);
        bool more = true;
        while (more)
        {
            more = false;
            foreach (bool passage in new[] { true, false })
                foreach (Space s in _spaces)
                {
                    if (done.Contains(s)) continue;
                    var to = _spaces.FindAll(o => done.Contains(o) && o.Passage == passage && !o.Outside && Touch(s, o));
                    if (to.Count == 0 || !Join(s, to[(int)(to.Count * _rng.NextDouble())])) continue;
                    done.Add(s);
                    more = true;
                }
        }
        _spaces.RemoveAll(s => !done.Contains(s));
        for (int i = 0; i < _spaces.Count; i++)
            for (int j = i + 1; j < _spaces.Count; j++)
            {
                Space a = _spaces[i], b = _spaces[j];
                if (a.Fixed || b.Fixed || a.Outside || b.Outside || a.Passage && b.Passage || a.Next.Contains(b) || !Touch(a, b)) continue;
                if (_rng.NextDouble() < (a.Next.Count + b.Next.Count > 3 && !a.Passage ? 0.08 : 0.16)) Join(a, b);
            }
        Start.Steps = 0;
        var q = new Queue<Space>();
        q.Enqueue(Start);
        while (q.Count > 0)
        {
            Space s = q.Dequeue();
            foreach (Space o in s.Next) if (o.Steps < 0) { o.Steps = s.Steps + 1; q.Enqueue(o); }
        }
    }

    // ---------------------------------------------------------------- what each room is for

    /// <summary>A room a floor should have.</summary>
    /// <param name="Size">Floor area it wants [m²].</param>
    /// <param name="Depth">0 = by the way in, 1 = as far in as there is, below 0 = anywhere.</param>
    /// <param name="By">What it belongs next to.</param>
    private readonly record struct Want(RoomUse Use, double Size, double Depth = -1, RoomUse? By = null);

    private static Want[] Programme(FortTheme t) => t switch
    {
        FortTheme.Entrance => new Want[]
        {
            new(RoomUse.Filter, 9, 0), new(RoomUse.Armoury, 12, 0.3), new(RoomUse.Plant, 20, 0.5), new(RoomUse.Barracks, 16, 0.2, RoomUse.Guard), new(RoomUse.Observation, 6, 1),
            new(RoomUse.Wash, 8, -1, RoomUse.Barracks), new(RoomUse.Store, 14, 0.6, RoomUse.Plant), new(RoomUse.Signals, 8, 0.4), new(RoomUse.Armoury, 9, 0.8), new(RoomUse.Barracks, 14), new(RoomUse.Store, 10),
        },
        FortTheme.Quarters => new Want[]
        {
            new(RoomUse.Mess, 26, 0.4), new(RoomUse.Kitchen, 12, -1, RoomUse.Mess), new(RoomUse.Larder, 7, -1, RoomUse.Kitchen), new(RoomUse.Barracks, 20, 0.5), new(RoomUse.Wash, 9, -1, RoomUse.Barracks),
            new(RoomUse.Barracks, 18), new(RoomUse.Infirmary, 14, 0.2), new(RoomUse.Barracks, 16), new(RoomUse.Filter, 8, 0), new(RoomUse.Office, 9, 0.8), new(RoomUse.Barracks, 14, 1), new(RoomUse.Store, 9), new(RoomUse.Wash, 7),
        },
        FortTheme.Command => new Want[]
        {
            new(RoomUse.Control, 28, 0.9), new(RoomUse.Signals, 12, -1, RoomUse.Control), new(RoomUse.Briefing, 18, -1, RoomUse.Control), new(RoomUse.Archive, 10, 0.8), new(RoomUse.Office, 10, 0.6), new(RoomUse.Guard, 7, 0),
            new(RoomUse.Office, 9, 0.5), new(RoomUse.Barracks, 12, 0.3), new(RoomUse.Wash, 7, -1, RoomUse.Barracks), new(RoomUse.Filter, 8, 0.2), new(RoomUse.Mess, 14, 0.3), new(RoomUse.Kitchen, 8, -1, RoomUse.Mess), new(RoomUse.Archive, 9), new(RoomUse.Office, 9),
        },
        FortTheme.Works => new Want[]
        {
            new(RoomUse.Plant, 30, 0.5), new(RoomUse.Plant, 18, -1, RoomUse.Plant), new(RoomUse.Laboratory, 18, 1), new(RoomUse.Armoury, 16, 0.4), new(RoomUse.Laboratory, 12, -1, RoomUse.Laboratory), new(RoomUse.Filter, 12, 0.2),
            new(RoomUse.Store, 16), new(RoomUse.Infirmary, 12, 0.9), new(RoomUse.Archive, 8, 1), new(RoomUse.Armoury, 12), new(RoomUse.Store, 12), new(RoomUse.Wash, 7),
        },
        _ => new Want[]
        {
            new(RoomUse.Control, 22, 0.9), new(RoomUse.Mess, 20, 0.5), new(RoomUse.Kitchen, 10, -1, RoomUse.Mess), new(RoomUse.Larder, 7, -1, RoomUse.Kitchen), new(RoomUse.Barracks, 18, 0.4), new(RoomUse.Signals, 9, -1, RoomUse.Control),
            new(RoomUse.Plant, 18, 0.5), new(RoomUse.Filter, 8, 0), new(RoomUse.Briefing, 14, -1, RoomUse.Control), new(RoomUse.Armoury, 10, 0.2), new(RoomUse.Wash, 7, -1, RoomUse.Barracks), new(RoomUse.Infirmary, 11), new(RoomUse.Barracks, 14),
            new(RoomUse.Office, 9, 0.7), new(RoomUse.Observation, 6, 1), new(RoomUse.Store, 12), new(RoomUse.Archive, 8, 0.9),
        },
    };

    /// <summary>What fills a floor that has more rooms than its programme.</summary>
    private static RoomUse[] Rest(FortTheme t) => t switch
    {
        FortTheme.Quarters => new[] { RoomUse.Barracks, RoomUse.Store, RoomUse.Barracks, RoomUse.Wash },
        FortTheme.Command => new[] { RoomUse.Office, RoomUse.Archive, RoomUse.Signals, RoomUse.Barracks },
        FortTheme.Works => new[] { RoomUse.Store, RoomUse.Laboratory, RoomUse.Plant, RoomUse.Armoury },
        _ => new[] { RoomUse.Store, RoomUse.Barracks, RoomUse.Office, RoomUse.Armoury },
    };

    private void Assign(FortTheme theme, bool lift)
    {
        var free = _spaces.FindAll(s => !s.Passage && !s.Fixed);
        int deep = 1;
        foreach (Space s in _spaces) deep = Math.Max(deep, s.Steps);
        double Far(Space s) => MathUtil.Hypot(s.Area.X0 + s.Area.W / 2.0 - Start.Area.X0 - 6, s.Area.Y0 + s.Area.H / 2.0 - Start.Area.Y0 - 6) / (1.1 * _side);
        void Give(Space s, RoomUse use) { s.Use = use; free.Remove(s); }
        if (lift)
        {
            Space? hall = null;
            double best = 1e9;
            foreach (Space s in free)
            {
                // off a passage, far in, room for the pad and to turn
                double cost = Math.Abs(s.Area.Area / 16.0 - 12) / 12 + 2.5 * Math.Abs(Far(s) - 0.8) + (s.Next.Exists(o => o.Passage) ? 0 : 2) + (Math.Min(s.Area.W, s.Area.H) < 11 ? 3 : 0) + 0.4 * _rng.NextDouble();
                if (cost < best) (best, hall) = (cost, s);
            }
            if (hall is not null) { Give(hall, RoomUse.Lift); LiftHall = hall; }
        }
        foreach (Want w in Programme(theme))
        {
            Space? got = null;
            double best = 1e9;
            foreach (Space s in free)
            {
                double size = s.Area.Area / 16.0, cost = 1.3 * Math.Abs(Math.Log(size / w.Size)) + 0.3 * _rng.NextDouble();
                if (w.Depth >= 0) cost += 1.6 * Math.Abs(Far(s) - w.Depth);
                if (w.By is { } by)
                    cost += s.Next.Exists(o => !o.Passage && o.Use == by && !free.Contains(o)) ? 0
                        : _spaces.Exists(o => !o.Passage && o.Use == by && !free.Contains(o) && o != s && Touch(s, o)) ? 0.5 : 2;
                if (cost < best) (best, got) = (cost, s);
            }
            if (got is null) break;
            Give(got, w.Use);
            // what belongs together gets a doorway between
            if (w.By is { } next)
                foreach (Space o in _spaces)
                    if (o != got && !o.Passage && !o.Outside && o.Use == next && !free.Contains(o) && !got.Next.Contains(o) && Touch(got, o)) { Join(got, o); break; }
        }
        // of what is left over most was never dug: rock between the parts
        for (int i = free.Count - 1; i >= 0; i--)
        {
            Space s = free[i];
            if (_rng.NextDouble() < 0.3 || !Spare(s)) continue;
            _ways.RemoveAll(w => On(w, s.Area));
            foreach (Space o in s.Next) o.Next.Remove(s);
            _spaces.Remove(s);
            free.RemoveAt(i);
        }
        RoomUse[] rest = Rest(theme);
        for (int i = 0; free.Count > 0; i++) Give(free[0], rest[i % rest.Length]);
    }

    /// <summary>Everything else can still be reached without it.</summary>
    private bool Spare(Space without)
    {
        var seen = new HashSet<Space> { Start, without };
        var q = new Queue<Space>();
        q.Enqueue(Start);
        while (q.Count > 0) foreach (Space o in q.Dequeue().Next) if (seen.Add(o)) q.Enqueue(o);
        return seen.Count == _spaces.Count;
    }

    /// <summary>The doorway <paramref name="w"/> opens on <paramref name="a"/>.</summary>
    private static bool On(CellRect w, CellRect a) =>
        (w.X1 == a.X0 || w.X0 == a.X1) && w.Y0 >= a.Y0 && w.Y1 <= a.Y1 || (w.Y1 == a.Y0 || w.Y0 == a.Y1) && w.X0 >= a.X0 && w.X1 <= a.X1;

    /// <summary>Passages end a little after the last thing they lead to.</summary>
    private void Trim()
    {
        foreach (Space s in _spaces)
        {
            if (!s.Passage || s.Outside) continue;
            CellRect a = s.Area;
            bool alongX = a.W >= a.H;
            int lo = int.MaxValue, hi = int.MinValue;
            void Keep(CellRect r) { lo = Math.Min(lo, alongX ? r.X0 : r.Y0); hi = Math.Max(hi, alongX ? r.X1 : r.Y1); }
            foreach (CellRect w in _ways) if (On(w, a)) Keep(w);
            foreach (Space o in s.Next) if (o.Passage && o.Area.X0 < a.X1 && o.Area.X1 > a.X0 && o.Area.Y0 < a.Y1 && o.Area.Y1 > a.Y0) Keep(o.Area);
            lo -= In(1, 5);
            hi += In(1, 5);
            s.Area = alongX ? a with { X0 = Math.Max(a.X0, lo), X1 = Math.Min(a.X1, hi) } : a with { Y0 = Math.Max(a.Y0, lo), Y1 = Math.Min(a.Y1, hi) };
        }
    }

    /// <summary>Turns and mirrors the whole plan, so the way in is on any side, and moves it off the edge.</summary>
    private void Turn(int side)
    {
        int how = (int)(8 * _rng.NextDouble());
        CellRect T(CellRect r)
        {
            if ((how & 1) != 0) r = new CellRect(_side - r.X1, r.Y0, _side - r.X0, r.Y1);
            if ((how & 2) != 0) r = new CellRect(r.X0, _side - r.Y1, r.X1, _side - r.Y0);
            if ((how & 4) != 0) r = new CellRect(r.Y0, r.X0, r.Y1, r.X1);
            int o = (side - _side) / 2;
            return new CellRect(r.X0 + o, r.Y0 + o, r.X1 + o, r.Y1 + o);
        }
        Vec2 at = Inside;
        if ((how & 1) != 0) at = new Vec2(_side - at.X, at.Y);
        if ((how & 2) != 0) at = new Vec2(at.X, _side - at.Y);
        if ((how & 4) != 0) at = new Vec2(at.Y, at.X);
        Inside = at + new Vec2((side - _side) / 2, (side - _side) / 2);
        foreach (Space s in _spaces) s.Area = T(s.Area);
        for (int i = 0; i < _ways.Count; i++) _ways[i] = T(_ways[i]);
    }

    /// <summary>The plan drawn in letters, for a look at it.</summary>
    public string Draw(int side)
    {
        var map = new char[side, side];
        for (int y = 0; y < side; y++) for (int x = 0; x < side; x++) map[y, x] = ' ';
        void Fill(CellRect r, char c) { for (int y = r.Y0; y < r.Y1; y++) for (int x = r.X0; x < r.X1; x++) map[y, x] = c; }
        foreach (Space s in _spaces) Fill(s.Area, '.');
        foreach (CellRect w in _ways) Fill(w, '+');
        foreach (Space s in _spaces)
        {
            if (s.Passage) continue;
            string name = s.Use.ToString();
            for (int i = 0; i < name.Length && i < s.Area.W; i++) map[(s.Area.Y0 + s.Area.Y1) / 2, s.Area.X0 + i] = name[i];
        }
        var t = new System.Text.StringBuilder();
        for (int y = side - 1; y >= 0; y -= 2) { for (int x = 0; x < side; x++) t.Append(map[y, x] is ' ' or '.' or '+' && map[y - 1 < 0 ? 0 : y - 1, x] is not (' ' or '.' or '+') ? map[y - 1, x] : map[y, x]); t.Append('\n'); }
        return t.ToString();
    }
}
