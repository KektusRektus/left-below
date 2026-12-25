using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Looks;

/// <summary>How the gate was got open, or was not.</summary>
public enum GateKind
{
    /// <summary>Two steel leaves, shut to this day; a hole was cut through them at the bottom.</summary>
    Cut,
    /// <summary>One thick slab on a rail outside that stuck before it was shut.</summary>
    Slab,
    /// <summary>A roller shutter, bent up from below.</summary>
    Shutter,
    /// <summary>Two leaves, one torn off, one hanging.</summary>
    Torn,
    /// <summary>A grille with the bars sawn through.</summary>
    Grille,
}

/// <summary>What stands round the gate.</summary>
public enum FrontKind { Block, Portal, Pillbox, Works }

/// <summary>
/// A bunker's way in, all from its seed: the gate as it is seen from the first room and from outside, and the building and
/// what stands about it for the intro. The same bunker always looks the same. Frame: the origin on the ground under the
/// gate, y goes in, x to the right for who goes in, z up.
/// </summary>
public sealed partial record Entrance(int Seed, GateKind Gate, FrontKind Front)
{
    /// <summary>The opening in the concrete [m].</summary>
    public const double Width = 2.2, Height = 2.2;
    /// <summary>Whatever the gate: so far to both sides and so high there is a way for the units [m].</summary>
    public const double HoleHalf = 0.8, HoleHeight = 1.25;
    /// <summary>The outer face of the building, and where the dark begins [m].</summary>
    public const double Face = -0.3, Dark = 1.8;

    /// <summary>How thick the air is outside: 1 as a rule.</summary>
    public double Haze { get; init; } = 1;
    /// <summary>The colour of the sky and the ground (0 brown, 1 grey, 2 green, 3 cold).</summary>
    public int Air { get; init; }
    /// <summary>What is painted on the building.</summary>
    public string Number { get; init; } = "";

    public static Entrance Of(int seed)
    {
        var rng = new Rng(unchecked(seed * 7919 + 101));
        int Pick(int n) => (int)(rng.NextDouble() * n);
        string number = $"{"KRSTB"[Pick(5)]}-{10 + Pick(89)}";
        return new Entrance(seed, (GateKind)Pick(5), (FrontKind)Pick(4)) { Number = number, Haze = 0.75 + 0.6 * rng.NextDouble(), Air = Pick(4) };
    }

    // ---------------------------------------------------------------- the gate

    /// <summary>The gate itself.</summary>
    /// <param name="inside">As seen from the first room: only what is in the doorway.</param>
    public Pieces GateParts(bool inside)
    {
        var g = new Pieces();
        var rng = new Rng(unchecked(Seed * 131 + 7));
        double In(double a, double b) => a + (b - a) * rng.NextDouble();
        const double half = Width / 2;
        // the frame
        foreach (int s in new[] { -1, 1 }) g.Box(s * (half - 0.03), 0, Height / 2, 0.06, 0.3, Height, Stuff.Rust);
        g.Box(0, 0, Height - 0.03, Width - 0.12, 0.3, 0.06, Stuff.Rust);
        switch (Gate)
        {
            case GateKind.Cut:
                foreach (int s in new[] { -1, 1 })
                {
                    g.Box(s * 0.515, 0, (HoleHeight + Height - 0.07) / 2, 1.02, 0.10, Height - 0.07 - HoleHeight, Stuff.Steel);
                    g.Box(s * (HoleHalf + 0.115), 0, HoleHeight / 2 + 0.01, 0.23, 0.10, HoleHeight - 0.02, Stuff.Steel);
                    // ribs, hinges, and where the torch went
                    foreach (double z in new[] { 1.45, 2.02 })
                        foreach (int f in new[] { -1, 1 }) g.Box(s * 0.515, f * 0.065, z, 0.98, 0.04, 0.07, Stuff.Rust);
                    foreach (double z in new[] { 0.35, 1.05, 1.85 }) g.Rod(new Vec3(s * 1.03, 0.075, z - 0.09), new Vec3(s * 1.03, 0.075, z + 0.09), 0.035, Stuff.Rust);
                    g.Box(s * (HoleHalf + 0.02), 0, HoleHeight / 2, 0.05, 0.106, HoleHeight, Stuff.Black);
                }
                g.Box(0, 0, HoleHeight + 0.02, 2 * HoleHalf + 0.08, 0.106, 0.05, Stuff.Black);
                foreach (int f in new[] { -1, 1 }) Wheel(g, new Vec3(f * 0.42, f * 0.13, 1.72), 0.16);
                if (!inside)
                {
                    // the two plates that came out
                    g.Box(-2.0, Face - 0.24, 0.62, 0.8, 0.10, 1.25, Stuff.Steel, yaw: In(-0.08, 0.08), roll: -0.26);
                    g.Box(2.15, Face - 1.2, 0.06, 0.8, 1.25, 0.10, Stuff.Steel, yaw: In(-0.6, 0.6));
                }
                break;
            case GateKind.Slab:
                if (inside)
                {
                    g.Block(HoleHalf, half - 0.06, -0.28, -0.05, 0.02, Height - 0.07, Stuff.Steel);
                    g.Block(HoleHalf, HoleHalf + 0.05, -0.30, -0.03, 0.02, Height - 0.07, Stuff.Rust);
                }
                else
                {
                    const double y = Face - 0.18, w = 2.4;
                    g.Box(HoleHalf + w / 2, y, 1.17, w, 0.24, 2.3, Stuff.Steel);
                    foreach (double z in new[] { 0.25, 1.17, 2.1 }) g.Box(HoleHalf + w / 2, y - 0.14, z, w - 0.1, 0.05, 0.12, Stuff.Rust);
                    foreach (double x in new[] { 0.06, w - 0.06 }) g.Box(HoleHalf + x, y - 0.14, 1.17, 0.12, 0.05, 2.2, Stuff.Rust);
                    g.Box(1.1, Face - 0.12, 2.55, 5.4, 0.12, 0.14, Stuff.Rust);
                    foreach (double x in new[] { 0.35, w - 0.35 })
                    {
                        g.Rod(new Vec3(HoleHalf + x, Face - 0.24, 2.55), new Vec3(HoleHalf + x, Face - 0.17, 2.55), 0.12, Stuff.Steel);
                        g.Box(HoleHalf + x, Face - 0.26, 2.4, 0.08, 0.04, 0.34, Stuff.Rust);
                    }
                    Wheel(g, new Vec3(HoleHalf + 0.9, y - 0.22, 1.2), 0.22);
                }
                break;
            case GateKind.Shutter:
                const double slat = 0.105;
                for (int i = 0; HoleHeight + 0.09 + (i + 1) * slat < Height - 0.04; i++)
                {
                    double bent = Math.Max(0, 1 - i / 4.0);
                    g.Box(0, -0.14 * bent + 0.012 * (i % 2), HoleHeight + 0.09 + (i + 0.5) * slat, Width - 0.16, 0.025, slat - 0.012, i % 4 == 3 ? Stuff.Rust : Stuff.Steel, roll: -0.7 * bent + In(-0.05, 0.05), pitch: In(-0.012, 0.012) * (1 + 2 * bent));
                }
                var low = new Vec3(In(-0.3, 0.3), -0.24, HoleHeight + 0.12);
                g.Rod(new Vec3(-half + 0.08, -0.05, HoleHeight + 0.04), low, 0.028, Stuff.Rust);
                g.Rod(low, new Vec3(half - 0.08, -0.05, HoleHeight + 0.05), 0.028, Stuff.Rust);
                foreach (int s in new[] { -1, 1 })
                {
                    g.Box(s * (half - 0.075), 0.05, Height / 2, 0.03, 0.05, Height - 0.06, Stuff.Steel);
                    g.Box(s * (half - 0.075), -0.06, Height / 2, 0.03, 0.05, Height - 0.06, Stuff.Steel);
                }
                if (!inside)
                {
                    g.Box(0, Face - 0.2, Height + 0.26, Width + 0.5, 0.42, 0.46, Stuff.Steel);
                    foreach (int s in new[] { -1, 1 }) g.Box(s * (half + 0.26), Face - 0.2, Height + 0.26, 0.05, 0.46, 0.5, Stuff.Rust);
                }
                break;
            case GateKind.Torn:
                foreach (int s in new[] { -1, 1 })
                    foreach (double z in new[] { 0.35, 1.05, 1.85 }) g.Rod(new Vec3(s * 1.02, -0.13, z - 0.10), new Vec3(s * 1.02, -0.13, z + 0.10), 0.04, Stuff.Rust);
                if (inside) g.Box(-1.0, -0.29, 1.08, 0.10, 0.26, 2.1, Stuff.Steel, yaw: -0.08);
                else
                {
                    // one hangs from its upper hinge, the other lies where it was thrown
                    Leaf(g, new Vec3(-1.45, -0.62, 1.10), -2.25, 0.05);
                    g.Box(2.6, Face - 1.6, 0.12, 1.0, 2.1, 0.11, Stuff.Steel, yaw: In(-0.7, -0.2), pitch: 0.06);
                    g.Box(2.6, Face - 1.6, 0.20, 0.8, 0.08, 0.05, Stuff.Rust, yaw: -0.4);
                }
                // what held it is bent
                g.Rod(new Vec3(-0.98, 0.02, 1.98), new Vec3(-0.15, -0.16, 1.80), 0.022, Stuff.Rust);
                g.Rod(new Vec3(-0.15, -0.16, 1.80), new Vec3(0.98, 0.0, 2.02), 0.022, Stuff.Rust);
                break;
            case GateKind.Grille:
                for (int i = 0; i < 15; i++)
                {
                    double x = -0.98 + i * 0.14;
                    if (Math.Abs(x) > HoleHalf + 0.03) { g.Rod(new Vec3(x, 0, 0.02), new Vec3(x, 0, Height - 0.06), 0.013, Stuff.Rust); continue; }
                    double end = HoleHeight + In(0.05, 0.2);
                    g.Rod(new Vec3(x, 0, 1.55), new Vec3(x, 0, Height - 0.06), 0.013, Stuff.Rust);
                    g.Rod(new Vec3(x + In(-0.03, 0.03), In(-0.12, 0.05), end), new Vec3(x, 0, 1.55), 0.013, Stuff.Rust);
                }
                foreach (double z in new[] { 1.55, 1.92 }) g.Box(0, 0.02, z, Width - 0.12, 0.012, 0.05, Stuff.Rust);
                foreach (int s in new[] { -1, 1 }) foreach (double z in new[] { 0.3, 0.95 }) g.Box(s * 0.94, 0.02, z, 0.2, 0.012, 0.05, Stuff.Rust);
                if (!inside) for (int i = 0; i < 5; i++) g.Rod(new Vec3(-1.9 + 0.09 * i, Face - 0.9 + In(-0.1, 0.1), 0.015), new Vec3(-1.6 + 0.12 * i, Face - 0.05 - In(0, 0.3), 0.015), 0.013, Stuff.Rust);
                break;
        }
        return g;

        static void Leaf(Pieces g, Vec3 at, double yaw, double lean)
        {
            var l = new Pieces();
            l.Box(0, 0, 0, 1.02, 0.10, 2.1, Stuff.Steel, pitch: lean);
            foreach (double z in new[] { -0.8, 0, 0.8 }) l.Box(0, -0.065, z, 0.96, 0.04, 0.07, Stuff.Rust, pitch: lean);
            g.Add(l, at, yaw);
        }
    }

    // ---------------------------------------------------------------- the crew's grate

    /// <summary>Where it runs: right behind the gate for who comes from inside [m].</summary>
    public const double GrateAt = -0.37;
    /// <summary>The narrowest unit does not fit between its bars: so many of them stand across the opening.</summary>
    private const int Bars = 13;

    /// <summary>The folding grate the crew shuts behind the units: nothing gets out but through them.</summary>
    /// <param name="shut">0 folded up at the side, 1 right across the opening.</param>
    public static Pieces Grate(double shut)
    {
        var g = new Pieces();
        const double x0 = -Width / 2 - 0.02, high = Height - 0.05;
        double step = (0.03 + (Width / (Bars - 1) + 0.002 - 0.03) * Math.Clamp(shut, 0, 1));
        double X(int i) => x0 + step * i;
        for (int i = 0; i < Bars; i++) g.Rod(new Vec3(X(i), GrateAt, 0.02), new Vec3(X(i), GrateAt, high), 0.013, Stuff.Steel);
        const int rows = 3;
        for (int i = 0; i + 1 < Bars; i++)
            for (int r = 0; r < rows; r++)
            {
                double z0 = 0.06 + r * (high - 0.1) / rows, z1 = 0.06 + (r + 1) * (high - 0.1) / rows;
                g.Rod(new Vec3(X(i), GrateAt - 0.018, z0), new Vec3(X(i + 1), GrateAt - 0.018, z1), 0.006, Stuff.Rust);
                g.Rod(new Vec3(X(i), GrateAt + 0.018, z1), new Vec3(X(i + 1), GrateAt + 0.018, z0), 0.006, Stuff.Rust);
            }
        // the crew's sign, and the lock
        double sign = X(4), end = X(Bars - 1);
        g.Box(sign, GrateAt, 0.92, 0.42, 0.012, 0.30, Stuff.Sign);
        foreach (int f in new[] { -1, 1 })
        {
            g.Box(sign, GrateAt + f * 0.008, 1.03, 0.36, 0.006, 0.035, Stuff.Black);
            g.Box(sign, GrateAt + f * 0.008, 0.90, 0.30, 0.006, 0.045, Stuff.Black, pitch: 0.6);
            g.Box(sign, GrateAt + f * 0.008, 0.90, 0.30, 0.006, 0.045, Stuff.Black, pitch: -0.6);
        }
        g.Box(end - 0.05, GrateAt, 1.0, 0.09, 0.05, 0.13, Stuff.Rust);
        return g;
    }

    /// <summary>What is seen of the outside from the first room: ground, bare trees, the operator's vehicle with its light on
    /// the gate, all small and near like a stage set (<paramref name="deep"/>: how far there is room for it) [m].</summary>
    public Pieces Beyond(double deep)
    {
        var o = new Pieces();
        var rng = new Rng(unchecked(Seed * 131 + 11));
        double In(double a, double b) => a + (b - a) * rng.NextDouble();
        const double half = Width / 2;
        o.Box(0, -deep + 0.02, Height / 2, Width, 0.04, Height, Stuff.Sky);
        o.Box(0, (GrateAt - deep) / 2, 0.004, Width, deep + GrateAt, 0.012, Stuff.Mud);
        for (int i = 0; i < 5; i++) o.Box(-half + 0.25 + i * 0.43, -deep + 0.06 + 0.012 * (i % 2), 0.08 + In(0, 0.05), 0.62, 0.02, 0.26, Stuff.Mud, pitch: In(-0.09, 0.09));
        for (int i = (int)In(5, 9); i > 0; i--)
        {
            double x = In(-half + 0.05, half - 0.05), h = In(0.12, 0.5), lean = In(-0.12, 0.12);
            if (Math.Abs(x - 0.06) < 0.16) continue;
            var foot = new Vec3(x, -deep + 0.05, 0.15);
            Vec3 top = foot + new Vec3(lean * h, 0, h);
            o.Rod(foot, top, In(0.005, 0.010), Stuff.Mud);
            for (int k = (int)In(0, 4); k > 0; k--)
            {
                Vec3 from = foot + (top - foot) * In(0.45, 0.95);
                o.Rod(from, from + new Vec3(In(-0.09, 0.09), 0, In(0.03, 0.1)), 0.0025, Stuff.Mud);
            }
        }
        // the vehicle
        o.Box(0.06, -deep + 0.09, 0.265, 0.17, 0.02, 0.085, Stuff.Mud);
        o.Box(0.06, -deep + 0.09, 0.315, 0.05, 0.02, 0.025, Stuff.Mud);
        foreach (int s in new[] { -1, 1 }) o.Box(0.06 + s * 0.065, -deep + 0.09, 0.215, 0.03, 0.02, 0.04, Stuff.Black);
        o.Box(0.115, -deep + 0.105, 0.312, 0.018, 0.012, 0.018, Stuff.Lamp);
        foreach (int s in new[] { -1, 1 }) o.Box(0.06 + s * 0.06, -deep + 0.105, 0.255, 0.008, 0.012, 0.008, Stuff.Lamp);
        return o;
    }

    /// <summary>A hand wheel that faces along y.</summary>
    private static void Wheel(Pieces g, Vec3 at, double radius)
    {
        const int n = 8;
        Vec3 On(int i) => at + new Vec3(Math.Cos(2 * Math.PI * i / n), 0, Math.Sin(2 * Math.PI * i / n)) * radius;
        for (int i = 0; i < n; i++) g.Rod(On(i), On(i + 1), 0.012, Stuff.Rust);
        for (int i = 0; i < 2; i++) g.Rod(On(2 * i), On(2 * i + 4), 0.010, Stuff.Rust);
        g.Rod(at + new Vec3(0, -0.05, 0), at + new Vec3(0, 0.05, 0), 0.025, Stuff.Rust);
    }
}
