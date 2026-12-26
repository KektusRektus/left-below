using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

/// <summary>
/// Where the dead of a finished bunker are: at the way out that did not open, on chairs, in beds, behind locked doors, a
/// few in passages on their way. Each is put into a rough pose at its place and dropped (<see cref="Remains.Settle"/>), so
/// how it lies in the end nobody has drawn. Own random stream; every way stays open.
/// </summary>
public static class RemainsPlanner
{
    private enum How { Seat, Bed, Wall, Pile, Crawl }

    /// <param name="Yaw">Where a sitter looks, where the head of one that lies is.</param>
    /// <param name="Z">What it is on [m].</param>
    private readonly record struct Spot(How How, Vec2 At, double Z, double Yaw, RoomUse Use, bool AtDoor = false);

    /// <summary>No floor has more than this (they cost time and are worth less the more there are).</summary>
    public const int Most = 44;

    internal static List<Remains> Lay(Terrain ter, BunkerDresser ways, IReadOnlyList<Room> rooms, Room start, IReadOnlyList<RoomUse> uses, IReadOnlyList<bool> locked, Gate? gate, int floor, double amount, int seed)
    {
        var made = new List<Remains>();
        var rng = new Rng(unchecked(seed * 7919 + 97));
        double In(double a, double b) => a + (b - a) * rng.NextDouble();
        bool Chance(double p) => rng.NextDouble() < p;
        RoomUse UseAt(Vec2 p)
        {
            for (int i = 0; i < rooms.Count && i < uses.Count; i++)
                if (Math.Abs(p.X - rooms[i].Center.X) < rooms[i].Width / 2 + 0.1 && Math.Abs(p.Y - rooms[i].Center.Y) < rooms[i].Depth / 2 + 0.1) return uses[i];
            return RoomUse.Store;
        }

        var spots = new List<Spot>();
        int heap = 0;
        // the way out: those who got that far
        if (gate is not null)
        {
            // before the gate in a heap, and beside it and along the walls next to it with their backs to them
            double into = Math.Atan2(gate.In.Y, gate.In.X), wide = Math.Abs(gate.Right.X) > 0.5 ? start.Width : start.Depth, deep = Math.Abs(gate.In.X) > 0.5 ? start.Width : start.Depth;
            heap = (int)Math.Round(In(5, 8) * amount);
            // (more places than there are of them: not everybody fits everywhere)
            for (int i = 3 * heap; i > 0; i--)
            {
                double side = In(0.35, 1.15) * (i % 2 == 0 ? 1 : -1);
                spots.Add(new(How.Pile, gate.From(side, In(0.15, 0.55)), 0, into + Math.PI + In(-0.9, 0.9), RoomUse.Entrance, true));
            }
            foreach (int s in new[] { -1, 1 })
            {
                if (Chance(0.8 * amount)) spots.Add(new(How.Wall, gate.From(s * (wide / 2 - 0.25), 0.17), 0, into + In(-0.25, 0.25), RoomUse.Entrance, true));
                for (int i = 0; i < 2; i++)
                    if (Chance(0.75 * amount)) spots.Add(new(How.Wall, gate.From(s * (wide / 2 - 0.17), (i == 0 ? In(0.2, 0.4) : In(0.5, 0.75)) * deep), 0, into + s * Math.PI / 2 + In(-0.25, 0.25), RoomUse.Entrance, true));
            }
        }
        for (int i = 0; i < rooms.Count && i < uses.Count; i++)
        {
            Room rm = rooms[i];
            bool lock_ = i < locked.Count && locked[i], airlock = uses[i] == RoomUse.GasLock;
            if (ReferenceEquals(rm, start) || !lock_ && !airlock && !Chance(0.35 * amount)) continue;
            // behind a door that was shut, before one that would not open, and here and there against a wall
            for (int k = lock_ ? 1 + (int)(2 * rng.NextDouble()) : airlock ? 1 + (int)(2.5 * rng.NextDouble()) : 1; k > 0; k--)
            {
                int side = (int)(4 * rng.NextDouble());
                double along = In(-0.42, 0.42), a = side * Math.PI / 2;
                var at = side switch
                {
                    0 => new Vec2(rm.Center.X - rm.Width / 2 + 0.17, rm.Center.Y + along * rm.Depth),
                    1 => new Vec2(rm.Center.X + along * rm.Width, rm.Center.Y - rm.Depth / 2 + 0.17),
                    2 => new Vec2(rm.Center.X + rm.Width / 2 - 0.17, rm.Center.Y + along * rm.Depth),
                    _ => new Vec2(rm.Center.X + along * rm.Width, rm.Center.Y + rm.Depth / 2 - 0.17),
                };
                if (airlock && Chance(0.5)) spots.Add(new(How.Crawl, new Vec2(rm.Center.X + In(-0.3, 0.3) * rm.Width, at.Y), 0, Math.Atan2(start.Center.Y - rm.Center.Y, start.Center.X - rm.Center.X) + In(-0.5, 0.5), uses[i], true));
                else spots.Add(new(How.Wall, at, 0, a + In(-0.2, 0.2), uses[i]));
            }
        }
        // further down they waited for the lift
        if (floor > 0)
            for (int i = 0; i < 2; i++)
                if (Chance(0.6 * amount)) spots.Add(new(How.Crawl, new Vec2(start.Center.X + In(-0.4, 0.4) * start.Width, start.Center.Y + (i == 0 ? 0.38 : -0.38) * start.Depth), 0, In(-3.1, 3.1), RoomUse.Lift, true));

        // whoever sat and lay where people sit and lie; in what order they are asked is drawn too, so that no room gets all
        var furniture = new List<Spot>();
        foreach (Prim q in ter.Prims)
        {
            if (q.Kind is not ("chair" or "mattress" or "bench" or "cot") || q.Type is not (PrimType.Box or PrimType.Cylinder)) continue;
            Vec3 e = q.HalfExtents, up = q.Type == PrimType.Box ? q.Rotation * Vec3.UnitZ : q.Axis;
            if (Math.Abs(up.Z) < 0.95) continue;
            var c = new Vec2(q.Center.X, q.Center.Y);
            double top = q.Bounds.Z1;
            if (q.Type == PrimType.Cylinder)
            {
                if (q.Radius > 0.12 && top is > 0.35 and < 0.6) furniture.Add(new(How.Seat, c, top, In(-Math.PI, Math.PI), UseAt(c)));
                continue;
            }
            Vec3 ahead = q.Rotation * Vec3.UnitY, side = q.Rotation * Vec3.UnitX;
            double yaw = Math.Atan2(ahead.Y, ahead.X);
            if (q.Kind == "bench" && e.X > 0.4 && top is > 0.35 and < 0.6)
            {
                // towards the table
                Prim? table = null;
                double bd = 1.2;
                foreach (Prim t in ter.Prims) if (t.Kind == "table" && MathUtil.Hypot(t.Center.X - c.X, t.Center.Y - c.Y) is var d && d < bd) (table, bd) = (t, d);
                if (table is not null) yaw = Math.Atan2(table.Center.Y - c.Y, table.Center.X - c.X);
                double at = In(-0.6, 0.6) * e.X;
                furniture.Add(new(How.Seat, new Vec2(c.X + side.X * at, c.Y + side.Y * at), top, yaw, UseAt(c)));
            }
            else if (q.Kind == "mattress" && e.X > 0.7 || q.Kind == "cot" && e.X > 0.8 && top > 0.8)
                furniture.Add(new(How.Bed, c, top, Math.Atan2(side.Y, side.X) + (Chance(0.5) ? Math.PI : 0), UseAt(c)));
            else if (q.Kind is "chair" or "mattress" && e.X is > 0.18 and < 0.6 && e.Y is > 0.18 and < 0.4 && top is > 0.35 and < 0.62)
                furniture.Add(new(How.Seat, c, top, yaw, UseAt(c)));
        }
        for (int i = furniture.Count - 1; i > 0; i--)
        {
            int j = (int)(rng.NextDouble() * (i + 1));
            (furniture[i], furniture[j]) = (furniture[j], furniture[i]);
        }
        int asked = Math.Max(0, (int)Math.Round(Math.Min(13, 3 + 0.30 * furniture.Count) * amount));
        for (int i = 0; i < furniture.Count && i < asked; i++) spots.Add(furniture[i]);

        // those who did not get to any room, singly and two together; and against the walls of rooms that have nobody yet. (Their own
        // numbers, after all others: who lay on a floor before there were these lies there still.)
        var more = new Rng(unchecked(seed * 6151 + 211));
        double Of(double a, double b) => a + (b - a) * more.NextDouble();
        int halls = (int)Math.Round((5 + 0.3 * rooms.Count) * amount), placed = 0;
        for (int tries = 0; tries < 900 && placed < halls; tries++)
        {
            double o = ter.Origin, size = ter.Resolution * (ter.N - 1);
            var at = new Vec2(o + size * more.NextDouble(), o + size * more.NextDouble());
            bool room = false;
            foreach (Room rm in rooms) room |= Math.Abs(at.X - rm.Center.X) < rm.Width / 2 + 0.2 && Math.Abs(at.Y - rm.Center.Y) < rm.Depth / 2 + 0.2;
            if (room || !ways.Open(at) || ter.TopAt(at.X, at.Y) is < -0.03 or > 0.1) continue;
            placed++;
            double head = Of(-Math.PI, Math.PI);
            spots.Add(new(How.Crawl, at, 0, head, RoomUse.Store));
            if (more.NextDouble() < 0.3) spots.Add(new(How.Crawl, new Vec2(at.X + Of(-0.8, 0.8), at.Y + Of(-0.8, 0.8)), 0, head + Of(-0.6, 0.6), RoomUse.Store));
        }
        for (int i = 0; i < rooms.Count && i < uses.Count; i++)
        {
            Room rm = rooms[i];
            if (ReferenceEquals(rm, start) || spots.Exists(s => Math.Abs(s.At.X - rm.Center.X) < rm.Width / 2 && Math.Abs(s.At.Y - rm.Center.Y) < rm.Depth / 2) || more.NextDouble() > 0.6 * amount) continue;
            int side = (int)(4 * more.NextDouble());
            double along = Of(-0.42, 0.42);
            var at = side switch
            {
                0 => new Vec2(rm.Center.X - rm.Width / 2 + 0.17, rm.Center.Y + along * rm.Depth),
                1 => new Vec2(rm.Center.X + along * rm.Width, rm.Center.Y - rm.Depth / 2 + 0.17),
                2 => new Vec2(rm.Center.X + rm.Width / 2 - 0.17, rm.Center.Y + along * rm.Depth),
                _ => new Vec2(rm.Center.X + along * rm.Width, rm.Center.Y + rm.Depth / 2 - 0.17),
            };
            spots.Add(more.NextDouble() < 0.6 ? new(How.Wall, at, 0, side * Math.PI / 2 + Of(-0.2, 0.2), uses[i]) : new(How.Crawl, rm.Center + new Vec2(Of(-0.3, 0.3) * rm.Width, Of(-0.3, 0.3) * rm.Depth), 0, Of(-3.1, 3.1), uses[i]));
        }

        foreach (Spot s in spots)
        {
            if (made.Count >= Most) break;
            if (s.How == How.Pile && heap <= 0) continue;
            // (each its own numbers, whatever became of the one before)
            var own = new Rng(unchecked(seed * 131 + 7 * (made.Count + 1) + (int)(rng.NextDouble() * 1e6)));
            RemainsLook look = Dress(s, own);
            for (int tries = 0; tries < (s.How == How.Pile ? 8 : 4); tries++)
            {
                double stiff = s.How is How.Seat or How.Wall && own.NextDouble() < 0.6 ? 0.3 + 0.7 * own.NextDouble() : 0.1 * own.NextDouble();
                var r = new Remains(look, Drop(s, look.Scale, own, ter), stiff);
                if (!Fits(ter, r)) continue;
                r.Settle(ter, made);
                if (r.Middle.Z < -0.05 || Wedged(ter, r) || !ways.Leaves(r.Lines())) continue;
                made.Add(r);
                if (s.How == How.Pile) heap--;
                break;
            }
        }
        return made;
    }

    /// <summary>It does not begin inside a wall or a cupboard.</summary>
    private static bool Fits(Terrain ter, Remains r)
    {
        foreach (int i in new[] { Remains.Head, Remains.Neck, Remains.Waist, Remains.HipL, Remains.HipR, Remains.KneeL, Remains.KneeR, Remains.AnkleL, Remains.AnkleR })
            if (ter.SolidAt(r.Points[i])) return false;
        return true;
    }

    /// <summary>It came to rest in something.</summary>
    private static bool Wedged(Terrain ter, Remains r)
    {
        foreach (Vec3 p in r.Points) if (p.Z < -0.02 || ter.Contact(p) is { Depth: > 0.012 }) return true;
        return false;
    }

    private static RemainsLook Dress(in Spot s, Rng rng)
    {
        double a = rng.NextDouble(), b = rng.NextDouble();
        Attire wear = s.Use switch
        {
            RoomUse.Infirmary or RoomUse.Laboratory => a < 0.6 ? Attire.Coat : a < 0.8 ? Attire.Uniform : Attire.None,
            RoomUse.Plant or RoomUse.Kitchen or RoomUse.Larder or RoomUse.Store => a < 0.65 ? Attire.Coverall : a < 0.9 ? Attire.Uniform : Attire.None,
            RoomUse.Filter or RoomUse.GasLock => a < 0.5 ? Attire.Suit : a < 0.75 ? Attire.Coverall : a < 0.93 ? Attire.Uniform : Attire.None,
            RoomUse.Barracks => a < 0.6 ? Attire.Uniform : a < 0.75 ? Attire.Coverall : Attire.None,
            _ => a < 0.55 ? Attire.Uniform : a < 0.75 ? Attire.Coverall : a < 0.83 ? Attire.Coat : a < 0.90 ? Attire.Suit : Attire.None,
        };
        bool mask = b < (s.AtDoor ? 0.45 : wear == Attire.Suit ? 0.9 : s.How == How.Bed ? 0.08 : 0.2);
        bool helmet = wear == Attire.Uniform && !mask && s.How != How.Bed && rng.NextDouble() < 0.3;
        return new RemainsLook(rng.NextDouble() < 0.5, wear, mask, helmet, 0.92 + 0.14 * rng.NextDouble(), (int)(rng.NextDouble() * 1e6));
    }

    /// <summary>The pose it is dropped from.</summary>
    private static Vec3[] Drop(in Spot s, double size, Rng rng, Terrain ter)
    {
        double In(double a, double b) => a + (b - a) * rng.NextDouble();
        double floor = s.How is How.Seat or How.Bed ? s.Z : ter.Height(s.At.X, s.At.Y);
        Vec3 Leg(double up, double aside) => new(1, aside, up);
        switch (s.How)
        {
            case How.Seat or How.Wall:
            {
                bool chair = s.How == How.Seat;
                // back in the chair, over the table, or on the way to the floor
                double way = rng.NextDouble(), lean = way < 0.5 ? -In(0.05, 0.2) : way < 0.85 ? In(0.25, 0.6) : In(-0.1, 0.2), roll = way < 0.85 ? In(-0.2, 0.2) : (rng.NextDouble() < 0.5 ? 1 : -1) * In(0.35, 0.6);
                if (!chair) lean = -In(0.02, 0.12);
                Mat3 turn = Mat3.FromYawPitchRoll(s.Yaw, lean, roll);
                double knees = chair ? 0 : rng.NextDouble() < 0.35 ? In(0.8, 1.6) : In(0, 0.15);
                Vec3 shin = chair ? new(In(-0.2, 0.3), 0, -1) : new(1, 0, knees > 0.5 ? -In(1.4, 2) : 0);
                Vec3 arm = lean > 0.2 ? new(0.8, In(-0.1, 0.3), -0.6) : new(In(0, 0.4), In(0, 0.5), -1), fore = lean > 0.2 ? new(1, In(-0.8, 0.2), 0) : new(In(0.3, 1.2), In(-0.9, 0.2), In(-0.8, 0.1));
                double back = chair ? -0.04 : 0.02;
                var hips = new Vec3(s.At.X + back * Math.Cos(s.Yaw), s.At.Y + back * Math.Sin(s.Yaw), floor + 0.10);
                return Remains.Pose(size, hips, turn, Math.Max(0, lean) * 0.6 + In(0, 0.2), Leg(knees, In(0.05, 0.4)), Leg(knees * In(0.7, 1), -In(0.05, 0.4)), shin, shin, arm, arm with { Y = -arm.Y * In(0.3, 1.5) }, fore, fore with { Y = -fore.Y * In(0.3, 1.2) });
            }
            case How.Bed:
            {
                // on the back, on a side, on the face
                double how = rng.NextDouble(), roll = how < 0.6 ? In(-0.3, 0.3) : how < 0.88 ? (rng.NextDouble() < 0.5 ? 1 : -1) * In(1.1, 1.5) : Math.PI + In(-0.3, 0.3), curl = Math.Abs(roll) is > 1 and < 2 ? In(0.5, 1.6) : In(0, 0.35);
                Mat3 turn = Mat3.FromYawPitchRoll(s.Yaw, 0, 0) * Lying(roll);
                var hips = new Vec3(s.At.X - 0.05 * Math.Cos(s.Yaw), s.At.Y - 0.05 * Math.Sin(s.Yaw), floor + 0.14);
                return Remains.Pose(size, hips, turn, 0.3 * curl, new Vec3(curl, 0.1, -1), new Vec3(curl * In(0.5, 1), -0.1, -1), new Vec3(-0.7 * curl, 0, -1), new Vec3(-0.8 * curl, 0, -1),
                    new Vec3(0.15, In(0, 0.35), -1), new Vec3(0.15, -In(0, 0.35), -1), new Vec3(In(0.2, 0.8), -In(0.2, 1), -In(0.1, 1)), new Vec3(In(0.2, 0.8), In(0.2, 1), -In(0.1, 1)));
            }
            default:
            {
                // forwards onto the face, reaching out; in a pile from higher up and any way round
                bool pile = s.How == How.Pile;
                double roll = pile && rng.NextDouble() < 0.5 ? In(-1.6, 1.6) : Math.PI + In(-0.5, 0.5);
                Mat3 turn = Mat3.FromYawPitchRoll(s.Yaw, pile ? In(-0.5, 0.1) : -0.1, 0) * Lying(roll);
                var hips = new Vec3(s.At.X - (pile ? 0.55 : 0) * Math.Cos(s.Yaw), s.At.Y - (pile ? 0.55 : 0) * Math.Sin(s.Yaw), floor + (pile ? In(0.35, 0.75) : 0.18));
                return Remains.Pose(size, hips, turn, In(0, 0.25), new Vec3(In(0, 0.9), 0.15, -1), new Vec3(In(0, 0.5), -0.15, -1), new Vec3(-In(0, 0.9), 0, -1), new Vec3(-In(0, 0.6), 0, -1),
                    new Vec3(0.3, In(0.2, 0.8), In(0.2, 1)), new Vec3(0.3, -In(0.2, 1), In(-0.6, 1)), new Vec3(0.2, In(-0.5, 0.2), 1), new Vec3(0.2, In(-0.2, 0.5), 1));
            }
        }
    }

    /// <summary>On the back with the head along x; <paramref name="roll"/> turns it over.</summary>
    private static Mat3 Lying(double roll) => Mat3.FromYawPitchRoll(0, 0, roll) * new Mat3(0, 0, 1, 0, -1, 0, 1, 0, 0);
}
