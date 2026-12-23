using System;
using System.Collections.Generic;
using Saltopto.Sim.Numerics;

namespace Saltopto.Sim.Levels;

/// <summary>Where a piece of furniture stands: its own axes (x across, y out into the room, z up; origin on the floor in
/// the middle of its back edge) in the level.</summary>
public readonly record struct Stand(Terrain Ter, Rng Rng, Vec3 Origin, Mat3 Turn)
{
    public double Roll => Rng.NextDouble();
    /// <summary>Uniform between <paramref name="a"/> and <paramref name="b"/>.</summary>
    public double In(double a, double b) => a + (b - a) * Rng.NextDouble();
    public bool Chance(double p) => Rng.NextDouble() < p;

    public void Box(double x, double y, double z, double sx, double sy, double sz, int material, string kind, double yaw = 0, double pitch = 0, double roll = 0) =>
        Ter.AddBox(Origin + Turn * new Vec3(x, y, z), new Vec3(sx, sy, sz), Turn * Mat3.FromYawPitchRoll(yaw, pitch, roll), material, kind);

    public void Rod(Vec3 a, Vec3 b, double radius, int material, string kind)
    {
        Vec3 p = Origin + Turn * a, q = Origin + Turn * b;
        Ter.AddCylinder((p + q) * 0.5, q - p, radius, (q - p).Length, material, kind);
    }

    public void Ring(Vec3 at, Vec3 axis, double outer, double inner, double width, int material, string kind) =>
        Ter.AddRing(Origin + Turn * at, Turn * axis, outer, inner, width, material, kind);

    /// <summary>The same place knocked over: turned by <paramref name="by"/> about the point <paramref name="pivot"/>.</summary>
    public Stand Tipped(Vec3 pivot, Mat3 by) => this with { Origin = Origin + Turn * (pivot - by * pivot), Turn = Turn * by };
}

/// <summary>A kind of furniture: how much floor it takes and how it is put together. Everything that can vary (size,
/// number of doors, what is missing, what lies on it) is drawn anew for each piece.</summary>
/// <param name="Width">Along the wall [m].</param>
/// <param name="Depth">Out of the wall [m].</param>
/// <param name="Tall">A creature cannot step over it.</param>
/// <param name="AtWall">Stands with its back to a wall (false: anywhere).</param>
public sealed record FurnitureKind(string Name, double Width, double Depth, bool Tall, bool AtWall, Action<Stand> Build);

/// <summary>What the bunker's rooms were for.</summary>
public enum RoomUse { Barracks, Office, Plant, Store, Control, Wash }

/// <summary>The furniture of the bunker, by room.</summary>
public static class Furniture
{
    private const int Steel = Materials.PaintedSteel, Rust = Materials.RustySteel, Wood = Materials.Wood, Conc = Materials.Concrete, Rubber = Materials.Rubber;

    public static readonly FurnitureKind Table = new("table", 1.35, 0.75, false, true, s =>
    {
        double w = s.In(0.95, 1.3), d = s.In(0.55, 0.7), h = s.In(0.70, 0.78);
        bool metal = s.Chance(0.4);
        if (s.Chance(0.22)) s = s.Tipped(new Vec3(0, 0.3, 0), Mat3.FromYawPitchRoll(0, 0, -Math.PI / 2 * 0.98)); // on its side
        s.Box(0, 0.37, h, w, d, 0.03, metal ? Steel : Wood, "table");
        int missing = s.Chance(0.2) ? (int)(4 * s.Roll) : -1;
        for (int i = 0; i < 4; i++)
        {
            double x = (i % 2 * 2 - 1) * (w / 2 - 0.05), y = 0.37 + (i / 2 * 2 - 1) * (d / 2 - 0.05);
            if (i == missing) continue;
            if (metal) s.Rod(new Vec3(x, y, 0), new Vec3(x, y, h - 0.015), 0.014, Rust, "table");
            else s.Box(x, y, h / 2, 0.05, 0.05, h - 0.03, Wood, "table");
        }
        int things = (int)(4 * s.Roll);
        for (int i = 0; i < things; i++) Clutter(s, s.In(-0.4, 0.4) * w, 0.37 + s.In(-0.3, 0.3) * d, h + 0.015);
    });

    public static readonly FurnitureKind Chair = new("chair", 0.55, 0.55, false, false, s =>
    {
        double seat = s.In(0.42, 0.47), w = 0.42;
        bool stool = s.Chance(0.3), metal = s.Chance(0.5);
        if (s.Chance(0.45)) s = s.Tipped(new Vec3(0, 0.27, 0.02), Mat3.FromYawPitchRoll(0, 0, (s.Chance(0.5) ? 1 : -1) * Math.PI / 2 * 0.97));
        if (stool)
        {
            s.Rod(new Vec3(0, 0.27, seat), new Vec3(0, 0.27, seat + 0.035), 0.17, metal ? Steel : Wood, "chair");
            for (int i = 0; i < 3; i++)
            {
                double a = i * Math.Tau / 3;
                s.Rod(new Vec3(0.17 * Math.Cos(a), 0.27 + 0.17 * Math.Sin(a), 0), new Vec3(0.09 * Math.Cos(a), 0.27 + 0.09 * Math.Sin(a), seat), 0.013, metal ? Rust : Wood, "chair");
            }
            return;
        }
        s.Box(0, 0.27, seat, w, w, 0.025, Wood, "chair");
        double back = s.In(0.80, 0.95);
        foreach (int side in new[] { -1, 1 })
        {
            s.Rod(new Vec3(side * 0.18, 0.09, 0), new Vec3(side * 0.18, 0.05, back), 0.013, metal ? Rust : Wood, "chair");
            s.Rod(new Vec3(side * 0.18, 0.45, 0), new Vec3(side * 0.18, 0.45, seat), 0.013, metal ? Rust : Wood, "chair");
        }
        if (s.Chance(0.85)) s.Box(0, 0.055, back - 0.09, w, 0.02, 0.17, Wood, "chair");
    });

    public static readonly FurnitureKind Shelf = new("shelf", 1.2, 0.5, true, true, s =>
    {
        double w = s.In(0.8, 1.15), d = s.In(0.32, 0.42), h = s.In(1.55, 2.05);
        int boards = 3 + (int)(3 * s.Roll), fallen = s.Chance(0.4) ? (int)(boards * s.Roll) : -1;
        foreach (int sx in new[] { -1, 1 })
            foreach (double y in new[] { 0.04, 0.04 + d })
                s.Box(sx * w / 2, y, h / 2, 0.035, 0.035, h, Steel, "shelf");
        for (int i = 0; i < boards; i++)
        {
            double z = 0.12 + (h - 0.2) * i / (boards - 1);
            bool down = i == fallen;
            s.Box(0, 0.04 + d / 2, down ? z - 0.09 : z, w - 0.02, d, 0.018, Steel, "shelf", pitch: down ? 0.18 : 0);
            if (down) continue;
            for (int k = (int)(4 * s.Roll); k > 0; k--) Clutter(s, s.In(-0.42, 0.42) * w, 0.04 + d * s.In(0.3, 0.7), z + 0.009);
        }
    });

    public static readonly FurnitureKind Lockers = new("lockers", 1.3, 0.5, true, true, s =>
    {
        int n = 2 + (int)(3 * s.Roll);
        double w = 0.31, d = 0.42, h = s.In(1.7, 1.85), x0 = -(n - 1) * w / 2;
        for (int i = 0; i < n; i++)
        {
            double x = x0 + i * w;
            bool open = s.Chance(0.35), gone = !open && s.Chance(0.12);
            if (!open && !gone) { s.Box(x, d / 2 + 0.02, h / 2 + 0.05, w - 0.008, d, h - 0.05, Steel, "locker"); continue; }
            // an open one is a shell with a door hanging off it
            s.Box(x, 0.03, h / 2, w - 0.008, 0.015, h, Steel, "locker");
            foreach (int side in new[] { -1, 1 }) s.Box(x + side * (w / 2 - 0.008), d / 2, h / 2, 0.012, d, h, Steel, "locker");
            s.Box(x, d / 2, 0.06, w - 0.02, d, 0.02, Steel, "locker");
            s.Box(x, d / 2, h - 0.01, w - 0.02, d, 0.02, Steel, "locker");
            s.Box(x, d / 2, h - 0.35, w - 0.03, d - 0.03, 0.012, Steel, "locker");
            if (gone) continue;
            double a = s.In(0.4, 2.2), hx = x - w / 2 + 0.01;
            s.Box(hx + 0.5 * w * Math.Cos(a), d + 0.02 + 0.5 * w * Math.Sin(a), h / 2, w - 0.02, 0.014, h - 0.08, Steel, "locker", yaw: a);
        }
    });

    public static readonly FurnitureKind Files = new("files", 0.55, 0.95, true, true, s =>
    {
        double w = 0.46, d = 0.58, h = s.In(1.0, 1.35);
        int drawers = 3 + (int)(2 * s.Roll), pulled = s.Chance(0.6) ? (int)(drawers * s.Roll) : -1;
        s.Box(0, d / 2 + 0.02, h / 2, w, d, h, Steel, "files");
        for (int i = 0; i < drawers; i++)
        {
            double dh = (h - 0.06) / drawers, z = 0.03 + dh * (i + 0.5), o = i == pulled ? s.In(0.12, 0.34) : 0.0;
            if (o > 0) s.Box(0, d + 0.02 + o / 2, z - 0.02, w - 0.05, o, dh - 0.06, Steel, "files");
            s.Box(0, d + 0.028 + o, z, w - 0.02, 0.016, dh - 0.015, Steel, "files");
            s.Box(0, d + 0.045 + o, z + 0.05, 0.10, 0.02, 0.015, Rust, "files");
        }
    });

    public static readonly FurnitureKind Bunk = new("bunk", 2.05, 0.9, true, true, s =>
    {
        double l = 1.95, d = 0.78, h = s.In(1.5, 1.75);
        foreach (int sx in new[] { -1, 1 })
        {
            foreach (double y in new[] { 0.05, 0.05 + d }) s.Rod(new Vec3(sx * l / 2, y, 0), new Vec3(sx * l / 2, y, h), 0.021, Steel, "bunk");
            s.Rod(new Vec3(sx * l / 2, 0.05, h - 0.04), new Vec3(sx * l / 2, 0.05 + d, h - 0.04), 0.014, Steel, "bunk");
        }
        bool sagged = s.Chance(0.3);
        for (int i = 0; i < 2; i++)
        {
            double z = i == 0 ? 0.42 : 1.2, pitch = i == 1 && sagged ? s.In(0.12, 0.3) : 0;
            s.Box(0, 0.05 + d / 2, z - (pitch > 0 ? 0.25 : 0), l - 0.03, d - 0.02, 0.03, Steel, "bunk", pitch: pitch);
            if (pitch == 0 && s.Chance(0.6)) // a mattress, not always where it belongs
                s.Box(s.In(-0.12, 0.12), 0.05 + d / 2 + s.In(0, 0.12), z + 0.065, l - 0.25, d - 0.12, 0.10, Materials.Dirt, "mattress", yaw: s.In(-0.08, 0.08));
        }
        if (s.Chance(0.6)) for (int i = 0; i < 4; i++) s.Rod(new Vec3(l / 2 - 0.45, 0.07 + d, 0.3 + 0.27 * i), new Vec3(l / 2 - 0.05, 0.07 + d, 0.3 + 0.27 * i), 0.011, Steel, "bunk");
    });

    public static readonly FurnitureKind Console = new("console", 1.5, 0.75, true, true, s =>
    {
        double w = s.In(1.1, 1.45);
        int bays = 2 + (int)(2 * s.Roll);
        s.Box(0, 0.32, 0.36, w, 0.55, 0.72, Steel, "console");
        s.Box(0, 0.42, 0.78, w, 0.42, 0.04, Steel, "console", roll: -0.22);
        s.Box(0, 0.12, 1.08, w, 0.22, 0.62, Steel, "console");
        for (int i = 0; i < bays; i++)
        {
            double bw = w / bays, x = -w / 2 + bw * (i + 0.5);
            // a screen, a bank of dials, or a hole where one was
            double kind = s.Roll;
            if (kind < 0.45) s.Box(x, 0.24, 1.12, bw * 0.7, 0.03, 0.3, Materials.DarkRock, "console");
            else if (kind < 0.8)
                for (int k = 0; k < 4; k++) s.Rod(new Vec3(x + (k % 2 - 0.5) * 0.17, 0.23, 1.02 + k / 2 * 0.18), new Vec3(x + (k % 2 - 0.5) * 0.17, 0.26, 1.02 + k / 2 * 0.18), 0.06, Rust, "console");
            for (int k = 0; k < 5; k++) if (s.Chance(0.6)) s.Rod(new Vec3(x + (k - 2) * 0.06, 0.42, 0.80), new Vec3(x + (k - 2) * 0.06, 0.41, 0.85), 0.008, Rust, "console");
        }
    });

    public static readonly FurnitureKind Generator = new("generator", 1.5, 0.95, true, true, s =>
    {
        double w = s.In(1.15, 1.4);
        s.Box(0, 0.45, 0.07, w, 0.7, 0.08, Rust, "generator");
        s.Box(-0.18 * w, 0.45, 0.42, 0.5 * w, 0.5, 0.6, Steel, "generator"); // the engine
        s.Rod(new Vec3(0.08 * w, 0.45, 0.4), new Vec3(0.46 * w, 0.45, 0.4), 0.24, Rust, "generator"); // the alternator
        int pots = 3 + (int)(2 * s.Roll);
        for (int i = 0; i < pots; i++) s.Rod(new Vec3(-0.4 * w + 0.44 * w * i / (pots - 1), 0.45, 0.72), new Vec3(-0.4 * w + 0.44 * w * i / (pots - 1), 0.45, 0.86), 0.045, Rust, "generator");
        double top = s.In(1.7, 2.3);
        s.Rod(new Vec3(-0.4 * w, 0.2, 0.7), new Vec3(-0.4 * w, 0.2, top), 0.035, Rust, "generator"); // the exhaust, to the ceiling once
        s.Ring(new Vec3(-0.45 * w, 0.45, 0.42), Vec3.UnitX, 0.22, 0.16, 0.05, Rust, "generator"); // the flywheel
        if (s.Chance(0.6)) s.Box(0.3 * w, 0.2, 0.85, 0.35, 0.2, 0.4, Steel, "generator");
    });

    public static readonly FurnitureKind Drum = new("cable drum", 0.85, 0.85, false, false, s =>
    {
        double r = s.In(0.28, 0.42), w = s.In(0.3, 0.45);
        bool flat = s.Chance(0.5);
        Vec3 c = flat ? new Vec3(0, 0.42, w / 2 + 0.02) : new Vec3(0, 0.42, r), ax = flat ? Vec3.UnitZ : Vec3.UnitX;
        foreach (int side in new[] { -1, 1 }) s.Ring(c + ax * (side * w / 2), ax, r, 0.035, 0.03, Wood, "cable drum");
        s.Rod(c - ax * (w / 2), c + ax * (w / 2), 0.45 * r, Wood, "cable drum");
        if (s.Chance(0.6)) s.Ring(c, ax, r * s.In(0.6, 0.85), 0.45 * r, 0.8 * w, Rubber, "cable drum");
    });

    public static readonly FurnitureKind Bottles = new("gas bottles", 0.8, 0.4, true, true, s =>
    {
        int n = 1 + (int)(3 * s.Roll);
        for (int i = 0; i < n; i++)
        {
            double r = s.In(0.07, 0.115), h = s.In(0.9, 1.4), x = (i - (n - 1) / 2.0) * 0.26;
            int m = s.Chance(0.3) ? Materials.BlueHdpe : s.Chance(0.5) ? Steel : Rust;
            Stand b = s.Chance(0.2) ? s.Tipped(new Vec3(x, 0.17, 0), Mat3.FromYawPitchRoll(0, 0, -0.35 * Math.PI)) : s;
            b.Rod(new Vec3(x, 0.17, 0), new Vec3(x, 0.17, h), r, m, "gas bottle");
            b.Rod(new Vec3(x, 0.17, h), new Vec3(x, 0.17, h + 0.10), 0.6 * r, m, "gas bottle");
            b.Rod(new Vec3(x, 0.17, h + 0.1), new Vec3(x, 0.17, h + 0.17), 0.02, Rust, "gas bottle");
        }
    });

    public static readonly FurnitureKind Tyres = new("tyres", 0.75, 0.75, false, false, s =>
    {
        int n = 1 + (int)(4 * s.Roll);
        double r = s.In(0.28, 0.34), t = s.In(0.17, 0.21);
        for (int i = 0; i < n; i++) s.Ring(new Vec3(s.In(-0.04, 0.04), 0.37 + s.In(-0.04, 0.04), t * (i + 0.5)), Vec3.UnitZ, r, 0.58 * r, t, Rubber, "tyre");
    });

    public static readonly FurnitureKind Pallet = new("pallet", 1.25, 0.95, false, true, s =>
    {
        for (int i = 0; i < 3; i++) s.Box(0, 0.12 + 0.35 * i, 0.045, 1.15, 0.09, 0.09, Wood, "pallet");
        for (int i = 0; i < 6; i++) if (s.Chance(0.9)) s.Box(-0.5 + 0.2 * i, 0.47, 0.10, 0.12, 0.8, 0.02, Wood, "pallet");
        double what = s.Roll;
        if (what < 0.4) // sacks of cement set hard
        {
            int layers = 1 + (int)(3 * s.Roll);
            for (int k = 0; k < layers; k++)
                for (int i = 0; i < 4; i++)
                    if (s.Chance(0.85)) s.Box(-0.28 + 0.56 * (i % 2) + s.In(-0.03, 0.03), 0.27 + 0.4 * (i / 2), 0.17 + 0.12 * k, 0.5, 0.36, 0.11, Conc, "sack", yaw: s.In(-0.12, 0.12));
        }
        else if (what < 0.75) // boxes
        {
            int n = 1 + (int)(4 * s.Roll);
            for (int i = 0; i < n; i++)
            {
                double z = s.In(0.24, 0.42);
                s.Box(-0.28 + 0.56 * (i % 2), 0.27 + 0.42 * (i / 2 % 2), 0.11 + z / 2, s.In(0.3, 0.48), s.In(0.28, 0.38), z, Wood, "crate", yaw: s.In(-0.2, 0.2));
            }
        }
    });

    public static readonly FurnitureKind Bench = new("workbench", 1.45, 0.75, true, true, s =>
    {
        double w = s.In(1.1, 1.4), h = 0.86;
        s.Box(0, 0.35, h, w, 0.6, 0.06, Wood, "workbench");
        foreach (int sx in new[] { -1, 1 }) s.Box(sx * (w / 2 - 0.08), 0.35, h / 2 - 0.015, 0.08, 0.5, h - 0.03, Rust, "workbench");
        s.Box(0, 0.35, 0.2, w - 0.2, 0.45, 0.02, Wood, "workbench");
        if (s.Chance(0.7)) // a vice
        {
            double x = s.In(-0.35, 0.35) * w;
            s.Box(x, 0.6, h + 0.08, 0.12, 0.05, 0.10, Rust, "workbench");
            s.Box(x, 0.52, h + 0.08, 0.12, 0.05, 0.10, Rust, "workbench");
            s.Rod(new Vec3(x, 0.45, h + 0.06), new Vec3(x, 0.74, h + 0.06), 0.012, Rust, "workbench");
        }
        for (int i = (int)(5 * s.Roll); i > 0; i--) Clutter(s, s.In(-0.42, 0.42) * w, s.In(0.12, 0.5), h + 0.03);
    });

    public static readonly FurnitureKind Basins = new("basins", 1.35, 0.55, false, true, s =>
    {
        int n = 2 + (int)(2 * s.Roll);
        for (int i = 0; i < n; i++)
        {
            double x = (i - (n - 1) / 2.0) * 0.46;
            if (s.Chance(0.15)) { s.Rod(new Vec3(x, 0.03, 0.5), new Vec3(x, 0.12, 0.5), 0.02, Rust, "basin"); continue; } // torn off
            s.Box(x, 0.22, 0.72, 0.40, 0.38, 0.02, Conc, "basin");
            foreach (int side in new[] { -1, 1 }) s.Box(x + side * 0.19, 0.22, 0.79, 0.02, 0.38, 0.14, Conc, "basin");
            s.Box(x, 0.40, 0.79, 0.40, 0.02, 0.14, Conc, "basin");
            s.Rod(new Vec3(x, 0.14, 0.0), new Vec3(x, 0.14, 0.71), 0.022, Rust, "basin");
            s.Rod(new Vec3(x, 0.02, 0.98), new Vec3(x, 0.17, 0.98), 0.011, Rust, "basin");
        }
        s.Rod(new Vec3(-0.6, 0.03, 0.96), new Vec3(0.6, 0.03, 0.96), 0.014, Rust, "basin");
    });

    public static readonly FurnitureKind Boiler = new("tank", 0.95, 0.95, true, true, s =>
    {
        double r = s.In(0.26, 0.4), h = s.In(1.2, 1.8);
        for (int i = 0; i < 3; i++)
        {
            double a = 0.5 + i * Math.Tau / 3;
            s.Rod(new Vec3(0.75 * r * Math.Cos(a), 0.46 + 0.75 * r * Math.Sin(a), 0), new Vec3(0.75 * r * Math.Cos(a), 0.46 + 0.75 * r * Math.Sin(a), 0.2), 0.02, Rust, "tank");
        }
        s.Rod(new Vec3(0, 0.46, 0.18), new Vec3(0, 0.46, h), r, s.Chance(0.5) ? Rust : Steel, "tank");
        s.Rod(new Vec3(0, 0.46, h), new Vec3(0, 0.46, h + 0.08), 0.75 * r, Rust, "tank");
        s.Rod(new Vec3(0, 0.46, h + 0.05), new Vec3(0, 0.46, 2.4), 0.03, Rust, "tank");
        Valve(s, new Vec3(0, 0.46 + r, s.In(0.5, 0.9)), Vec3.UnitY);
    });

    /// <summary>A handwheel on a stub of pipe.</summary>
    public static void Valve(Stand s, Vec3 at, Vec3 outward)
    {
        s.Rod(at, at + outward * 0.09, 0.012, Rust, "valve");
        s.Ring(at + outward * 0.09, outward, 0.065, 0.05, 0.015, Rust, "valve");
        Vec3 side = Math.Abs(outward.Z) < 0.5 ? Vec3.UnitZ : Vec3.UnitX;
        s.Rod(at + outward * 0.09 - side * 0.055, at + outward * 0.09 + side * 0.055, 0.006, Rust, "valve");
    }

    /// <summary>Some small thing left standing or lying at a height: a tin, a mug, a book, a box, a lamp, a bottle.</summary>
    public static void Clutter(Stand s, double x, double y, double z)
    {
        switch ((int)(6 * s.Roll))
        {
            case 0: s.Rod(new Vec3(x, y, z), new Vec3(x, y, z + s.In(0.08, 0.16)), s.In(0.03, 0.06), Steel, "clutter"); break;
            case 1: s.Rod(new Vec3(x - 0.07, y, z + 0.04), new Vec3(x + 0.07, y, z + 0.04), 0.04, Rust, "clutter"); break;
            case 2: s.Box(x, y, z + 0.02, 0.15, 0.21, 0.04, Wood, "clutter", yaw: s.In(0, 3)); break;
            case 3: s.Box(x, y, z + 0.08, s.In(0.12, 0.24), s.In(0.10, 0.18), 0.16, s.Chance(0.5) ? Wood : Steel, "clutter", yaw: s.In(-0.5, 0.5)); break;
            case 4:
                s.Rod(new Vec3(x, y, z), new Vec3(x, y, z + 0.02), 0.06, Rust, "clutter");
                s.Rod(new Vec3(x, y, z), new Vec3(x, y, z + 0.28), 0.008, Rust, "clutter");
                s.Rod(new Vec3(x, y, z + 0.28), new Vec3(x + 0.05, y + 0.06, z + 0.22), 0.045, Rust, "clutter");
                break;
            default: s.Rod(new Vec3(x, y, z), new Vec3(x, y, z + 0.24), 0.033, Materials.BlueHdpe, "clutter"); break;
        }
    }

    /// <summary>What stands in a room of each kind, the most typical first.</summary>
    public static FurnitureKind[] Of(RoomUse use) => use switch
    {
        RoomUse.Barracks => new[] { Bunk, Lockers, Bunk, Chair, Table, Lockers },
        RoomUse.Office => new[] { Table, Files, Chair, Shelf, Files, Chair },
        RoomUse.Plant => new[] { Generator, Boiler, Drum, Bottles, Bench, Boiler },
        RoomUse.Store => new[] { Shelf, Pallet, Shelf, Drum, Tyres, Bottles, Pallet },
        RoomUse.Control => new[] { Console, Chair, Console, Files, Table, Chair },
        _ => new[] { Basins, Lockers, Basins, Boiler, Chair },
    };

    public static readonly IReadOnlyList<FurnitureKind> All = new[] { Table, Chair, Shelf, Lockers, Files, Bunk, Console, Generator, Drum, Bottles, Tyres, Pallet, Bench, Basins, Boiler };
}
