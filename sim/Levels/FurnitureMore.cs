using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

/// <summary>What people brought in, wore out and left: the second helping of furniture, and what hangs on the walls.</summary>
public static partial class Furniture
{
    private const int Dark = Materials.DarkRock, Cloth = Materials.Dirt, Blue = Materials.BlueHdpe;

    /// <summary>A desk with drawers, a lamp, a typewriter or a telephone, and the chair somebody pushed back.</summary>
    public static readonly FurnitureKind Desk = new("desk", 1.45, 1.35, false, true, s =>
    {
        double w = s.In(1.15, 1.4), h = 0.76;
        bool metal = s.Chance(0.4);
        int stuff = metal ? Steel : Wood, left = s.Chance(0.5) ? 1 : -1;
        s.Box(0, 0.36, h, w, 0.66, 0.035, stuff, "table");
        s.Box(left * (w / 2 - 0.22), 0.36, h / 2 - 0.01, 0.4, 0.58, h - 0.06, stuff, "desk");
        for (int i = 0; i < 3; i++) s.Box(left * (w / 2 - 0.22), 0.66 + (s.Chance(0.2) ? 0.12 : 0), 0.18 + 0.21 * i, 0.36, 0.02, 0.18, stuff, "desk");
        s.Box(-left * (w / 2 - 0.03), 0.36, h / 2 - 0.01, 0.03, 0.58, h - 0.03, stuff, "desk");
        double what = s.Roll;
        if (what < 0.35) // a typewriter
        {
            s.Box(-left * 0.12, 0.38, h + 0.07, 0.34, 0.30, 0.10, Dark, "typewriter");
            s.Rod(new Vec3(-left * 0.12 - 0.2, 0.28, h + 0.15), new Vec3(-left * 0.12 + 0.2, 0.28, h + 0.15), 0.022, Rubber, "typewriter");
            if (s.Chance(0.6)) s.Box(-left * 0.12, 0.27, h + 0.24, 0.20, 0.004, 0.16, Conc, "paper", roll: 0.2);
        }
        else if (what < 0.6) Telephone(s, -left * 0.2, 0.32, h + 0.018);
        else for (int i = (int)(3 * s.Roll); i >= 0; i--) s.Box(s.In(-0.3, 0.3) * w, 0.36 + s.In(-0.12, 0.12), h + 0.02 + 0.012 * i, 0.21, 0.29, 0.012, Conc, "paper", yaw: s.In(-0.6, 0.6));
        if (s.Chance(0.6)) Clutter(s, left * 0.35 * w, 0.2, h + 0.018);
        double x = -left * 0.12 + s.In(-0.12, 0.12), y = s.In(0.92, 1.05), yaw = Math.PI + s.In(-0.5, 0.5);
        if (s.Chance(0.75)) ChairAt(s, x, y, yaw, s.Chance(0.15));
    });

    /// <summary>A chair with its middle at x, y that faces <paramref name="yaw"/> (0: out into the room).</summary>
    private static void ChairAt(Stand s, double x, double y, double yaw, bool over)
    {
        Stand c = s with { Origin = s.Origin + s.Turn * new Vec3(x, y, 0), Turn = s.Turn * Mat3.FromYawPitchRoll(yaw, 0, 0) };
        if (over) c = c.Tipped(new Vec3(0, 0, 0.02), Mat3.FromYawPitchRoll(0, 0, (s.Chance(0.5) ? 1 : -1) * Math.PI / 2 * 0.97));
        double seat = 0.45;
        c.Box(0, 0, seat, 0.42, 0.42, 0.025, Wood, "chair");
        foreach (int side in new[] { -1, 1 })
        {
            c.Rod(new Vec3(side * 0.18, -0.18, 0), new Vec3(side * 0.18, -0.22, 0.88), 0.013, Rust, "chair");
            c.Rod(new Vec3(side * 0.18, 0.18, 0), new Vec3(side * 0.18, 0.18, seat), 0.013, Rust, "chair");
        }
        c.Box(0, -0.215, 0.78, 0.42, 0.02, 0.18, Wood, "chair");
    }

    private static void Telephone(Stand s, double x, double y, double z)
    {
        s.Box(x, y, z + 0.05, 0.17, 0.16, 0.10, Dark, "telephone", yaw: s.In(-0.4, 0.4));
        bool off = s.Chance(0.5);
        Vec3 a = off ? new Vec3(x + 0.18, y + 0.02, z + 0.02) : new Vec3(x - 0.10, y, z + 0.12), b = off ? new Vec3(x + 0.22, y + 0.21, z + 0.02) : new Vec3(x + 0.10, y, z + 0.12);
        s.Rod(a, b, 0.018, Dark, "telephone");
        if (off) s.Rod(new Vec3(x + 0.08, y, z + 0.03), a, 0.003, Rubber, "telephone");
    }

    /// <summary>A small table with a chair on two, three or four sides.</summary>
    public static readonly FurnitureKind Dining = new("table and chairs", 1.75, 1.75, false, false, s =>
    {
        bool round = s.Chance(0.35);
        if (round)
        {
            s.Rod(new Vec3(0, 0.87, 0.73), new Vec3(0, 0.87, 0.76), 0.42, Wood, "table");
            s.Rod(new Vec3(0, 0.87, 0.02), new Vec3(0, 0.87, 0.73), 0.045, Rust, "table");
            s.Rod(new Vec3(0, 0.87, 0), new Vec3(0, 0.87, 0.03), 0.22, Rust, "table");
        }
        else
        {
            s.Box(0, 0.87, 0.745, 0.8, 0.8, 0.03, Wood, "table");
            for (int i = 0; i < 4; i++) s.Box((i % 2 * 2 - 1) * 0.35, 0.87 + (i / 2 * 2 - 1) * 0.35, 0.365, 0.045, 0.045, 0.73, Wood, "table");
        }
        for (int i = 0; i < 4; i++)
        {
            if (s.Chance(0.25)) continue;
            double a = i * Math.PI / 2, r = s.In(0.56, 0.68);
            ChairAt(s, r * Math.Sin(a), 0.87 - r * Math.Cos(a), a + s.In(-0.25, 0.25), s.Chance(0.12));
        }
        for (int i = (int)(5 * s.Roll); i > 0; i--)
        {
            double x = s.In(-0.25, 0.25), y = 0.87 + s.In(-0.25, 0.25);
            if (s.Chance(0.5)) s.Rod(new Vec3(x, y, 0.76), new Vec3(x, y, 0.785), 0.09, Steel, "plate");
            else Clutter(s, x, y, 0.76);
        }
    });

    public static readonly FurnitureKind Armchair = new("armchair", 0.85, 0.85, false, false, s =>
    {
        s.Box(0, 0.44, 0.22, 0.62, 0.62, 0.24, Cloth, "armchair");
        s.Box(0, 0.46, 0.39, 0.50, 0.52, 0.10, Cloth, "chair");
        s.Box(0, 0.12, 0.62, 0.62, 0.14, 0.62, Cloth, "armchair", roll: 0.12);
        foreach (int side in new[] { -1, 1 }) s.Box(side * 0.35, 0.44, 0.36, 0.11, 0.62, 0.50, s.Chance(0.5) ? Wood : Cloth, "armchair");
    });

    public static readonly FurnitureKind Sofa = new("sofa", 1.9, 0.85, false, true, s =>
    {
        double w = s.In(1.5, 1.8);
        s.Box(0, 0.42, 0.21, w, 0.66, 0.24, Cloth, "sofa");
        s.Box(0, 0.12, 0.56, w, 0.16, 0.56, Cloth, "sofa", roll: 0.12);
        int n = 2 + (int)(1.5 * s.Roll);
        for (int i = 0; i < n; i++)
        {
            bool thrown = s.Chance(0.15);
            s.Box(-w / 2 + w * (i + 0.5) / n, thrown ? 0.62 : 0.46, thrown ? 0.42 : 0.385, w / n - 0.03, 0.54, 0.11, Cloth, "mattress", yaw: thrown ? 0.4 : 0);
        }
        foreach (int side in new[] { -1, 1 }) s.Box(side * (w / 2 + 0.05), 0.42, 0.34, 0.10, 0.68, 0.46, Wood, "sofa");
    });

    public static readonly FurnitureKind Wardrobe = new("wardrobe", 1.15, 0.65, true, true, s =>
    {
        double w = s.In(0.85, 1.05), h = s.In(1.75, 2.0), d = 0.52;
        s.Box(0, 0.02, h / 2, w, 0.02, h, Wood, "wardrobe");
        foreach (int side in new[] { -1, 1 }) s.Box(side * (w / 2 - 0.012), d / 2, h / 2, 0.025, d, h, Wood, "wardrobe");
        s.Box(0, d / 2, h - 0.012, w, d, 0.025, Wood, "wardrobe");
        s.Box(0, d / 2, 0.08, w, d, 0.025, Wood, "wardrobe");
        s.Rod(new Vec3(-w / 2 + 0.03, d / 2, h - 0.2), new Vec3(w / 2 - 0.03, d / 2, h - 0.2), 0.012, Steel, "wardrobe");
        for (int i = (int)(4 * s.Roll); i > 0; i--) Coat(s, s.In(-0.35, 0.35) * w, d / 2, h - 0.22);
        foreach (int side in new[] { -1, 1 })
        {
            double a = s.Chance(0.4) ? s.In(0.5, 1.9) : 0, hx = side * (w / 2 - 0.01), lw = w / 2 - 0.01;
            if (s.Chance(0.1)) continue;
            s.Box(hx - side * 0.5 * lw * Math.Cos(a), d + 0.012 + 0.5 * lw * Math.Sin(a), h / 2, lw, 0.02, h - 0.06, Wood, "wardrobe", yaw: -side * a);
        }
    });

    /// <summary>A coat on a hook whose top is at x, y, z.</summary>
    private static void Coat(Stand s, double x, double y, double z)
    {
        double l = s.In(0.7, 1.05);
        int stuff = s.Chance(0.4) ? Materials.Foliage : s.Chance(0.5) ? Cloth : Dark;
        s.Box(x, y, z - 0.10, 0.07, 0.36, 0.16, stuff, "coat", yaw: s.In(-0.3, 0.3));
        s.Box(x, y, z - 0.12 - l / 2, 0.09, 0.30, l - 0.1, stuff, "coat", yaw: s.In(-0.3, 0.3));
    }

    /// <summary>A board of hooks with coats, a helmet or two, and boots under it.</summary>
    public static readonly FurnitureKind Hooks = new("coat hooks", 1.4, 0.35, false, true, s =>
    {
        s.Box(0, 0.015, 1.65, 1.3, 0.025, 0.10, Wood, "coat hooks");
        for (int i = 0; i < 5; i++)
        {
            double x = -0.52 + 0.26 * i;
            s.Rod(new Vec3(x, 0.02, 1.65), new Vec3(x, 0.09, 1.66), 0.007, Rust, "coat hooks");
            double what = s.Roll;
            Stand t = s with { Turn = s.Turn * Mat3.FromYawPitchRoll(Math.PI / 2, 0, 0) };
            if (what < 0.35) Coat(t, 0.10, -x, 1.64);
            else if (what < 0.55) s.Rod(new Vec3(x, 0.13, 1.54), new Vec3(x, 0.13, 1.64), 0.13, Materials.Foliage, "helmet");
            else if (what < 0.65) Mask(s, new Vec3(x, 0.09, 1.52));
            if (!s.Chance(0.3)) continue;
            foreach (int side in new[] { -1, 1 })
            {
                s.Box(x + 0.055 * side, 0.17, 0.05, 0.09, 0.27, 0.09, Rubber, "boot", yaw: s.In(-0.15, 0.15));
                s.Rod(new Vec3(x + 0.055 * side, 0.09, 0.08), new Vec3(x + 0.055 * side, 0.09, 0.32), 0.05, Rubber, "boot");
            }
        }
    });

    /// <summary>A gas mask that hangs with its filter down.</summary>
    private static void Mask(Stand s, Vec3 at)
    {
        s.Box(at.X, at.Y, at.Z, 0.15, 0.09, 0.20, Rubber, "mask");
        foreach (int side in new[] { -1, 1 }) s.Rod(at + new Vec3(0.035 * side, 0.04, 0.03), at + new Vec3(0.04 * side, 0.055, 0.03), 0.028, Steel, "mask");
        s.Rod(at + new Vec3(0, 0.05, -0.06), at + new Vec3(0, 0.11, -0.09), 0.045, Rust, "mask");
    }

    /// <summary>A row of masks in open boxes: who needed one took it.</summary>
    public static readonly FurnitureKind Masks = new("mask shelf", 1.35, 0.4, false, true, s =>
    {
        foreach (double z in new[] { 0.95, 1.35 })
        {
            s.Box(0, 0.16, z, 1.25, 0.28, 0.02, Steel, "mask shelf");
            for (int i = 0; i < 5; i++)
            {
                double x = -0.48 + 0.24 * i;
                s.Box(x + 0.12, 0.16, z + 0.12, 0.01, 0.26, 0.22, Steel, "mask shelf");
                if (s.Chance(0.35)) Mask(s, new Vec3(x, 0.17, z + 0.12));
            }
        }
        foreach (int side in new[] { -1, 1 }) s.Box(side * 0.62, 0.14, 0.8, 0.02, 0.24, 1.2, Steel, "mask shelf");
    });

    public static readonly FurnitureKind Bookcase = new("bookcase", 1.1, 0.5, true, true, s =>
    {
        double w = s.In(0.8, 1.0), h = s.In(1.6, 2.0);
        if (s.Chance(0.12)) s = s.Tipped(new Vec3(0, 0.3, 0), Mat3.FromYawPitchRoll(0, 0, -0.18)); // it leans out
        foreach (int side in new[] { -1, 1 }) s.Box(side * w / 2, 0.17, h / 2, 0.025, 0.30, h, Wood, "bookcase");
        int n = 5;
        for (int i = 0; i <= n; i++)
        {
            double z = 0.05 + (h - 0.07) * i / n;
            s.Box(0, 0.17, z, w, 0.30, 0.02, Wood, "bookcase");
            if (i == n) break;
            // books: runs of the same edition, gaps, one that fell over
            double x = -w / 2 + 0.03;
            while (x < w / 2 - 0.1)
            {
                double run = s.In(0.08, 0.3), bh = s.In(0.17, 0.25);
                if (x + run > w / 2 - 0.02) break;
                if (s.Chance(0.7)) s.Box(x + run / 2, 0.15, z + 0.01 + bh / 2, run, 0.19, bh, s.Chance(0.4) ? Rust : s.Chance(0.5) ? Wood : Blue, "books", pitch: run < 0.1 ? 0.25 : 0);
                x += run + 0.012;
            }
        }
    });

    public static readonly FurnitureKind Blackboard = new("blackboard", 1.6, 0.6, false, true, s =>
    {
        bool stand = s.Chance(0.5);
        s.Box(0, stand ? 0.28 : 0.03, 1.35, 1.45, 0.03, 0.85, Dark, "blackboard", roll: stand ? 0.10 : 0);
        s.Box(0, stand ? 0.32 : 0.06, 0.92, 1.45, 0.07, 0.02, Wood, "blackboard");
        if (stand) foreach (int side in new[] { -1, 1 })
        {
            s.Rod(new Vec3(side * 0.6, 0.42, 0), new Vec3(side * 0.55, 0.27, 1.8), 0.018, Wood, "blackboard");
            s.Rod(new Vec3(side * 0.6, 0.05, 0), new Vec3(side * 0.55, 0.25, 1.6), 0.016, Wood, "blackboard");
        }
        for (int i = (int)(7 * s.Roll); i > 0; i--) s.Rod(new Vec3(s.In(-0.6, 0.6), stand ? 0.25 + 0.05 : 0.048, s.In(1.05, 1.7)), new Vec3(s.In(-0.6, 0.6), stand ? 0.25 + 0.05 : 0.048, s.In(1.05, 1.7)), 0.004, Conc, "chalk");
    });

    /// <summary>What hangs on a wall: a board with papers, a clock that stopped, an extinguisher, a telephone, a first aid
    /// box, a loudspeaker.</summary>
    public static readonly FurnitureKind OnWall = new("on the wall", 0.9, 0.25, false, true, s =>
    {
        switch ((int)(6 * s.Roll))
        {
            case 0:
                s.Box(0, 0.012, 1.5, 0.8, 0.02, 0.6, Wood, "notice board");
                for (int i = 0; i < 7; i++) if (s.Chance(0.7)) s.Box(-0.28 + 0.19 * (i % 4), 0.025, 1.38 + 0.25 * (i / 4), 0.14, 0.004, 0.2, Conc, "paper", pitch: s.In(-0.2, 0.2));
                break;
            case 1:
                s.Rod(new Vec3(0, 0.0, 1.85), new Vec3(0, 0.05, 1.85), 0.16, Dark, "clock");
                s.Rod(new Vec3(0, 0.05, 1.85), new Vec3(0, 0.055, 1.85), 0.145, Conc, "clock");
                double a = s.In(0, 6.28), b = s.In(0, 6.28);
                s.Rod(new Vec3(0, 0.058, 1.85), new Vec3(0.08 * Math.Cos(a), 0.058, 1.85 + 0.08 * Math.Sin(a)), 0.005, Dark, "clock");
                s.Rod(new Vec3(0, 0.058, 1.85), new Vec3(0.12 * Math.Cos(b), 0.058, 1.85 + 0.12 * Math.Sin(b)), 0.003, Dark, "clock");
                break;
            case 2:
                s.Rod(new Vec3(0, 0.09, 0.75), new Vec3(0, 0.09, 1.22), 0.07, Rust, "extinguisher");
                s.Rod(new Vec3(0, 0.09, 1.22), new Vec3(0, 0.09, 1.30), 0.025, Dark, "extinguisher");
                s.Rod(new Vec3(0.02, 0.10, 1.28), new Vec3(0.12, 0.13, 0.95), 0.010, Rubber, "extinguisher");
                break;
            case 3:
                s.Box(0, 0.05, 1.45, 0.20, 0.09, 0.28, Dark, "telephone");
                s.Rod(new Vec3(-0.12, 0.10, 1.36), new Vec3(-0.12, 0.10, 1.56), 0.02, Dark, "telephone");
                s.Rod(new Vec3(-0.05, 0.10, 1.32), new Vec3(-0.10, 0.12, s.In(0.6, 1.2)), 0.004, Rubber, "telephone");
                break;
            case 4:
                s.Box(0, 0.07, 1.5, 0.36, 0.13, 0.36, Conc, "first aid");
                s.Box(0, 0.138, 1.5, 0.20, 0.004, 0.06, Rust, "first aid");
                s.Box(0, 0.138, 1.5, 0.06, 0.004, 0.20, Rust, "first aid");
                break;
            default:
                s.Box(0, 0.06, 2.05, 0.30, 0.11, 0.22, Steel, "loudspeaker", roll: 0.2);
                s.Rod(new Vec3(0, 0.11, 2.05), new Vec3(0, 0.125, 2.05), 0.08, Dark, "loudspeaker");
                s.Rod(new Vec3(0.12, 0.02, 2.1), new Vec3(0.12, 0.02, 2.4), 0.005, Rubber, "loudspeaker");
                break;
        }
    });

    public static readonly FurnitureKind Toilets = new("cubicles", 1.95, 1.2, true, true, s =>
    {
        int n = 2;
        for (int i = 0; i <= n; i++) s.Box(-0.9 + 0.9 * i, 0.55, 1.05, 0.03, 1.05, 1.7, Wood, "cubicle");
        for (int i = 0; i < n; i++)
        {
            double x = -0.45 + 0.9 * i;
            s.Rod(new Vec3(x, 0.40, 0), new Vec3(x, 0.40, 0.38), 0.14, Conc, "toilet");
            s.Rod(new Vec3(x, 0.40, 0.38), new Vec3(x, 0.40, 0.41), 0.19, Wood, "toilet");
            s.Box(x, 0.12, s.Chance(0.5) ? 0.62 : 1.75, 0.38, 0.17, 0.30, Conc, "toilet");
            if (s.Chance(0.3)) continue;
            double a = s.In(0.2, 1.8), hx = x - 0.42;
            s.Box(hx + 0.40 * Math.Cos(a), 1.09 + 0.40 * Math.Sin(a), 1.05, 0.78, 0.02, 1.5, Wood, "cubicle", yaw: a);
        }
    });

    public static readonly FurnitureKind Barrels = new("barrels", 1.9, 0.75, true, true, s =>
    {
        int n = 1 + (int)(2.4 * s.Roll);
        for (int i = 0; i < n; i++)
        {
            double x = (i - (n - 1) / 2.0) * 0.62 + s.In(-0.02, 0.02), y = 0.33 + s.In(0, 0.04), r = 0.285, h = 0.86;
            int m = s.Chance(0.35) ? Blue : s.Chance(0.6) ? Rust : Steel;
            for (int k = 0; k < (n == 1 || !s.Chance(0.25) ? 1 : 2); k++)
            {
                s.Rod(new Vec3(x, y, 0.89 * k), new Vec3(x, y, 0.89 * k + h), r, m, "barrel");
                foreach (double z in new[] { 0.01, 0.3, 0.57, h - 0.01 }) s.Ring(new Vec3(x, y, 0.89 * k + z), Vec3.UnitZ, r + 0.012, r - 0.02, 0.022, m, "barrel");
            }
        }
    });

    public static readonly FurnitureKind Crates = new("crates", 1.4, 0.9, true, true, s =>
    {
        double h0 = 0;
        for (int i = 0; i < 2; i++)
        {
            double z = s.In(0.45, 0.7), w = s.In(0.5, 0.66);
            double x = -0.33 + 0.66 * i;
            Crate(s, x, 0.42, 0, w, s.In(0.5, 0.7), z, s.In(-0.1, 0.1));
            if (i == 0) h0 = z;
        }
        if (s.Chance(0.6)) Crate(s, s.In(-0.35, -0.2), 0.40, h0, 0.44, 0.42, 0.36, s.In(-0.4, 0.4));
    });

    private static void Crate(Stand s, double x, double y, double z, double w, double d, double h, double yaw)
    {
        Stand c = s with { Origin = s.Origin + s.Turn * new Vec3(x, y, z), Turn = s.Turn * Mat3.FromYawPitchRoll(yaw, 0, 0) };
        c.Box(0, 0, h / 2, w - 0.03, d - 0.03, h - 0.01, Wood, "crate");
        foreach (int a in new[] { -1, 1 })
            foreach (int b in new[] { -1, 1 }) c.Box(a * (w / 2 - 0.03), b * (d / 2 - 0.006), h / 2, 0.06, 0.018, h, Wood, "crate");
    }

    /// <summary>A trolley: for food, for instruments or for shells.</summary>
    public static readonly FurnitureKind Trolley = new("trolley", 0.95, 0.65, false, false, s =>
    {
        if (s.Chance(0.2)) s = s.Tipped(new Vec3(0, 0.55, 0), Mat3.FromYawPitchRoll(0, 0, -Math.PI / 2 * 0.96));
        foreach (double z in new[] { 0.22, 0.80 }) s.Box(0, 0.32, z, 0.78, 0.45, 0.02, Steel, "trolley");
        foreach (int a in new[] { -1, 1 })
            foreach (int b in new[] { -1, 1 })
            {
                s.Rod(new Vec3(a * 0.37, 0.32 + b * 0.2, 0.09), new Vec3(a * 0.37, 0.32 + b * 0.2, 0.86), 0.011, Steel, "trolley");
                s.Rod(new Vec3(a * 0.37, 0.32 + b * 0.2 - 0.012, 0.045), new Vec3(a * 0.37, 0.32 + b * 0.2 + 0.012, 0.045), 0.045, Rubber, "trolley");
            }
        for (int i = (int)(4 * s.Roll); i > 0; i--) Clutter(s, s.In(-0.3, 0.3), 0.32 + s.In(-0.15, 0.15), 0.81);
    });

    /// <summary>A folding screen round a bed.</summary>
    public static readonly FurnitureKind Screen = new("screen", 1.6, 0.55, false, false, s =>
    {
        for (int i = 0; i < 3; i++)
        {
            double a = i % 2 == 0 ? 0.45 : -0.45, x = -0.5 + 0.5 * i;
            s.Box(x, 0.27, 0.95, 0.52, 0.012, 1.3, Cloth, "screen", yaw: a);
            foreach (int side in new[] { -1, 1 })
                s.Rod(new Vec3(x + side * 0.26 * Math.Cos(a), 0.27 + side * 0.26 * Math.Sin(a), 0), new Vec3(x + side * 0.26 * Math.Cos(a), 0.27 + side * 0.26 * Math.Sin(a), 1.65), 0.012, Steel, "screen");
        }
    });

    public static readonly FurnitureKind Wheelchair = new("wheelchair", 0.75, 0.9, false, false, s =>
    {
        if (s.Chance(0.35)) s = s.Tipped(new Vec3(0.3, 0.45, 0), Mat3.FromYawPitchRoll(0, 1.45, 0));
        s.Box(0, 0.45, 0.48, 0.42, 0.42, 0.03, Cloth, "chair");
        s.Box(0, 0.22, 0.75, 0.42, 0.03, 0.42, Cloth, "wheelchair");
        foreach (int side in new[] { -1, 1 })
        {
            s.Ring(new Vec3(side * 0.27, 0.36, 0.30), Vec3.UnitX, 0.30, 0.27, 0.03, Rubber, "wheelchair");
            s.Rod(new Vec3(side * 0.25, 0.36, 0.30), new Vec3(side * 0.29, 0.36, 0.30), 0.03, Steel, "wheelchair");
            s.Rod(new Vec3(side * 0.20, 0.72, 0.07), new Vec3(side * 0.22, 0.72, 0.07), 0.07, Rubber, "wheelchair");
            s.Rod(new Vec3(side * 0.22, 0.70, 0.08), new Vec3(side * 0.22, 0.66, 0.68), 0.011, Steel, "wheelchair");
            s.Rod(new Vec3(side * 0.22, 0.66, 0.68), new Vec3(side * 0.22, 0.20, 0.68), 0.011, Steel, "wheelchair");
            s.Rod(new Vec3(side * 0.22, 0.20, 0.3), new Vec3(side * 0.22, 0.16, 1.0), 0.011, Steel, "wheelchair");
        }
    });

    /// <summary>An operating table under a lamp on an arm.</summary>
    public static readonly FurnitureKind Operating = new("operating table", 2.0, 1.2, true, false, s =>
    {
        s.Box(0, 0.6, 0.86, 1.75, 0.52, 0.06, Steel, "cot");
        s.Box(0, 0.6, 0.43, 0.32, 0.28, 0.80, Steel, "operating table");
        s.Box(0, 0.6, 0.04, 0.7, 0.45, 0.07, Steel, "operating table");
        s.Rod(new Vec3(0.3, 0.6, 2.4), new Vec3(0.15, 0.62, 1.95), 0.02, Steel, "operating table");
        s.Rod(new Vec3(0.15, 0.62, 1.95), new Vec3(0.12, 0.62, 1.88), 0.26, Steel, "operating table");
        foreach (int side in new[] { -1, 1 }) if (s.Chance(0.8)) s.Box(side * 0.35, 0.6, 0.9, 0.05, 0.54, 0.012, Dark, "strap");
    });

    /// <summary>A cabinet of switches with the door open.</summary>
    public static readonly FurnitureKind Switchgear = new("switchgear", 1.35, 0.7, true, true, s =>
    {
        int n = 2;
        for (int i = 0; i < n; i++)
        {
            double x = -0.32 + 0.64 * i, h = 1.95;
            s.Box(x, 0.22, h / 2, 0.62, 0.40, h, Steel, "switchgear");
            for (int k = 0; k < 6; k++)
            {
                if (s.Chance(0.2)) continue;
                double z = 0.6 + 0.2 * k;
                s.Box(x, 0.425, z, 0.42, 0.02, 0.13, Dark, "switchgear");
                s.Rod(new Vec3(x + 0.1, 0.43, z), new Vec3(x + 0.1, 0.50, z + (s.Chance(0.5) ? 0.05 : -0.05)), 0.010, Rust, "switchgear");
            }
        }
        for (int i = 0; i < 3; i++) s.Rod(new Vec3(-0.4 + 0.3 * i, 0.22, 1.95), new Vec3(-0.4 + 0.3 * i, 0.22, 2.4), 0.022, Rubber, "cable");
    });

    /// <summary>Accumulators in glass on a rack, some of them burst.</summary>
    public static readonly FurnitureKind Accumulators = new("accumulators", 1.6, 0.6, true, true, s =>
    {
        foreach (double z in new[] { 0.25, 0.85 })
        {
            s.Box(0, 0.27, z, 1.5, 0.42, 0.05, Wood, "accumulator");
            for (int i = 0; i < 7; i++)
            {
                if (s.Chance(0.15)) continue;
                double x = -0.63 + 0.21 * i;
                s.Box(x, 0.27, z + 0.20, 0.17, 0.34, 0.33, s.Chance(0.5) ? Blue : Dark, "accumulator");
                foreach (int side in new[] { -1, 1 }) s.Rod(new Vec3(x, 0.27 + side * 0.1, z + 0.36), new Vec3(x, 0.27 + side * 0.1, z + 0.41), 0.014, Rust, "accumulator");
            }
        }
        foreach (int side in new[] { -1, 1 }) s.Box(side * 0.74, 0.27, 0.45, 0.05, 0.42, 0.9, Wood, "accumulator");
    });

    public static readonly FurnitureKind Pump = new("water pump", 1.25, 0.75, true, true, s =>
    {
        s.Box(0, 0.36, 0.05, 1.1, 0.5, 0.08, Conc, "pump");
        s.Rod(new Vec3(-0.45, 0.36, 0.32), new Vec3(0.05, 0.36, 0.32), 0.17, Rust, "pump");
        s.Rod(new Vec3(0.05, 0.36, 0.32), new Vec3(0.18, 0.36, 0.32), 0.05, Steel, "pump");
        s.Rod(new Vec3(0.18, 0.36, 0.32), new Vec3(0.36, 0.36, 0.32), 0.23, Steel, "pump");
        s.Rod(new Vec3(0.27, 0.36, 0.5), new Vec3(0.27, 0.36, 1.35), 0.055, Rust, "pump");
        s.Rod(new Vec3(0.27, 0.36, 1.35), new Vec3(0.27, 0.0, 1.35), 0.055, Rust, "pump");
        s.Rod(new Vec3(0.36, 0.36, 0.32), new Vec3(0.6, 0.36, 0.32), 0.05, Rust, "pump");
        Valve(s, new Vec3(0.27, 0.42, 0.95), Vec3.UnitY);
    });

    /// <summary>A lathe with its chuck and a heap of swarf.</summary>
    public static readonly FurnitureKind Lathe = new("lathe", 1.7, 0.8, true, true, s =>
    {
        foreach (int side in new[] { -1, 1 }) s.Box(side * 0.55, 0.38, 0.36, 0.32, 0.42, 0.72, Steel, "lathe");
        s.Box(0, 0.38, 0.77, 1.5, 0.36, 0.12, Steel, "lathe");
        s.Box(-0.55, 0.38, 0.99, 0.38, 0.36, 0.34, Steel, "lathe");
        s.Rod(new Vec3(-0.36, 0.38, 1.02), new Vec3(-0.27, 0.38, 1.02), 0.11, Rust, "lathe");
        if (s.Chance(0.6)) s.Rod(new Vec3(-0.27, 0.38, 1.02), new Vec3(0.3, 0.38, 1.02), 0.025, Steel, "lathe");
        s.Box(0.5, 0.38, 0.95, 0.2, 0.22, 0.24, Steel, "lathe");
        s.Box(s.In(-0.05, 0.25), 0.42, 0.88, 0.2, 0.42, 0.10, Rust, "lathe");
    });

    /// <summary>Rifles in a rack, or what is left of the row.</summary>
    public static readonly FurnitureKind Rifles = new("rifle rack", 1.35, 0.45, true, true, s =>
    {
        s.Box(0, 0.18, 0.10, 1.25, 0.32, 0.16, Wood, "rifle rack");
        s.Box(0, 0.08, 0.95, 1.25, 0.10, 0.06, Wood, "rifle rack");
        for (int i = 0; i < 7; i++)
        {
            if (s.Chance(0.55)) continue;
            double x = -0.54 + 0.18 * i;
            s.Rod(new Vec3(x, 0.17, 0.62), new Vec3(x, 0.10, 1.28), 0.010, Dark, "rifle");
            s.Box(x, 0.185, 0.45, 0.035, 0.05, 0.42, Wood, "rifle", roll: 0.10);
            s.Box(x, 0.22, 0.22, 0.035, 0.11, 0.16, Wood, "rifle");
        }
    });

    /// <summary>A sewing machine, a radio, a gramophone: something to pass the time with.</summary>
    public static readonly FurnitureKind Radio = new("radio", 0.95, 0.6, false, true, s =>
    {
        s.Box(0, 0.30, 0.68, 0.8, 0.45, 0.03, Wood, "table");
        foreach (int a in new[] { -1, 1 }) foreach (int b in new[] { -1, 1 }) s.Box(a * 0.35, 0.30 + b * 0.18, 0.33, 0.04, 0.04, 0.66, Wood, "table");
        if (s.Chance(0.55))
        {
            s.Box(-0.08, 0.27, 0.86, 0.46, 0.24, 0.33, Wood, "radio");
            s.Rod(new Vec3(-0.17, 0.39, 0.89), new Vec3(-0.17, 0.40, 0.89), 0.10, Dark, "radio");
            foreach (double x in new[] { 0.0, 0.08 }) s.Rod(new Vec3(x, 0.39, 0.78), new Vec3(x, 0.415, 0.78), 0.018, Rust, "radio");
            return;
        }
        s.Box(0, 0.28, 0.77, 0.36, 0.34, 0.15, Wood, "gramophone");
        s.Rod(new Vec3(0, 0.30, 0.85), new Vec3(0, 0.30, 0.865), 0.13, Dark, "gramophone");
        s.Rod(new Vec3(-0.13, 0.16, 0.86), new Vec3(-0.10, 0.12, 1.15), 0.014, Rust, "gramophone");
        for (int i = 0; i < 3; i++) s.Rod(new Vec3(-0.10 + 0.05 * i, 0.12 + 0.05 * i, 1.12 + 0.04 * i), new Vec3(-0.05 + 0.05 * i, 0.17 + 0.05 * i, 1.16 + 0.04 * i), 0.05 + 0.045 * i, Rust, "gramophone");
    });

    /// <summary>Sandbags in two or three courses, for somebody to kneel behind.</summary>
    public static readonly FurnitureKind Sandbags = new("sandbags", 1.6, 0.7, false, false, s =>
    {
        int courses = 2 + (int)(2.5 * s.Roll);
        for (int k = 0; k < courses; k++)
            for (int i = 0; i < 3; i++)
                if (k == 0 || s.Chance(0.85)) s.Box(-0.5 + 0.5 * i + (k % 2 == 0 ? 0 : 0.12) + s.In(-0.02, 0.02), 0.34 + s.In(-0.03, 0.03), 0.075 + 0.135 * k, 0.46, 0.28, 0.135, Cloth, "sandbag", yaw: s.In(-0.1, 0.1));
    });

    /// <summary>A heap of kit bags and suitcases that never got any further.</summary>
    public static readonly FurnitureKind Luggage = new("luggage", 1.3, 0.8, false, true, s =>
    {
        for (int i = 2 + (int)(4 * s.Roll); i > 0; i--)
        {
            double x = s.In(-0.45, 0.45), y = s.In(0.2, 0.55);
            if (s.Chance(0.55)) s.Box(x, y, 0.21, s.In(0.45, 0.6), 0.17, 0.38, s.Chance(0.6) ? Wood : Cloth, "suitcase", yaw: s.In(-0.7, 0.7));
            else s.Rod(new Vec3(x - 0.22, y, 0.14), new Vec3(x + 0.22, y + s.In(-0.15, 0.15), 0.14), 0.14, Materials.Foliage, "kit bag");
        }
    });

    /// <summary>The second helping for a room of each kind.</summary>
    public static FurnitureKind[] MoreOf(RoomUse use) => use switch
    {
        RoomUse.Barracks => new[] { Hooks, Bunk, Dining, OnWall, Wardrobe, Luggage, Radio, Lockers, OnWall },
        RoomUse.Office => new[] { Desk, Bookcase, OnWall, Desk, Hooks, Armchair, OnWall },
        RoomUse.Plant => new[] { Pump, Switchgear, OnWall, Lathe, Accumulators, Barrels, Trolley },
        RoomUse.Store => new[] { Crates, Barrels, Crates, OnWall, Trolley, Barrels, Shelf },
        RoomUse.Control => new[] { Desk, Switchgear, OnWall, Rack, Blackboard, Desk, OnWall },
        RoomUse.Entrance => new[] { Sandbags, Luggage, Hooks, OnWall },
        RoomUse.GasLock => new[] { Masks, Hooks, OnWall, Masks },
        RoomUse.Lift => new[] { OnWall, Trolley, Crates },
        RoomUse.Guard => new[] { Rifles, Desk, OnWall, Sandbags, Hooks, Radio },
        RoomUse.Filter => new[] { Masks, Pump, OnWall, Barrels },
        RoomUse.Armoury => new[] { Rifles, Crates, Rifles, Trolley, OnWall, Barrels },
        RoomUse.Observation => new[] { Desk, OnWall, Sandbags, Radio },
        RoomUse.Mess => new[] { Dining, Dining, OnWall, Radio, Dining, Sofa, Blackboard, Hooks },
        RoomUse.Kitchen => new[] { Trolley, Barrels, OnWall, Crates, Dining, Shelf },
        RoomUse.Larder => new[] { Barrels, Crates, Shelf, Barrels },
        RoomUse.Infirmary => new[] { Operating, Screen, Wheelchair, Trolley, Cot, OnWall, Screen, Desk },
        RoomUse.Briefing => new[] { Blackboard, Desk, OnWall, Bookcase, Dining, Hooks },
        RoomUse.Signals => new[] { Desk, Accumulators, Radio, OnWall, Switchgear, Desk },
        RoomUse.Archive => new[] { Bookcase, Bookcase, Desk, Files, Bookcase, OnWall },
        RoomUse.Laboratory => new[] { Desk, Trolley, Blackboard, Masks, OnWall, Barrels, Wheelchair },
        _ => new[] { Toilets, Hooks, OnWall, Trolley, Toilets },
    };

    public static readonly IReadOnlyList<FurnitureKind> Second = new[] { Desk, Dining, Armchair, Sofa, Wardrobe, Hooks, Masks, Bookcase, Blackboard, OnWall, Toilets, Barrels, Crates, Trolley, Screen, Wheelchair, Operating, Switchgear, Accumulators, Pump, Lathe, Rifles, Radio, Sandbags, Luggage };
}
