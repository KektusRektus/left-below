using System;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

/// <summary>
/// What the traps are made of. The same trap was built by different hands from whatever there was: every one gets its own
/// look from a random stream of its own, and what it does stays the same. Some bad places give themselves away by a thing
/// standing in them, some do not.
/// </summary>
internal static class TrapLooks
{
    private const int Steel = Materials.PaintedSteel, Rust = Materials.RustySteel, Wood = Materials.Wood;

    /// <summary>The charge at <paramref name="mine"/> and the wire to <paramref name="far"/>.</summary>
    public static void Mine(Terrain ter, Rng rng, Vec3 mine, Vec3 far, Vec3 along, Vec3 wall)
    {
        double yaw = Math.Atan2(along.Y, along.X);
        switch ((int)(5 * rng.NextDouble()))
        {
            case 0: // a curved box on two pairs of legs
                ter.AddBox(mine, new Vec3(0.05, 0.13, 0.09), Materials.PaintedSteel, "mine", yaw + Math.PI / 2);
                foreach (int s in new[] { -1, 1 }) ter.AddCylinder(new Vec3(mine.X, mine.Y, mine.Z / 2) + along * (0.045 * s), Vec3.UnitZ, 0.004, mine.Z, Rust, "mine");
                break;
            case 1: // a grenade in a tin nailed to the wall
                ter.AddCylinder(mine, along, 0.035, 0.11, Rust, "mine");
                ter.AddCylinder(mine + along * 0.07, along, 0.026, 0.06, Materials.DarkRock, "mine");
                break;
            case 2: // a stake mine
                ter.AddCylinder(mine + new Vec3(0, 0, 0.02), Vec3.UnitZ, 0.032, 0.11, Materials.DarkRock, "mine");
                ter.AddCylinder(new Vec3(mine.X, mine.Y, mine.Z / 2 - 0.02), Vec3.UnitZ, 0.010, mine.Z, Wood, "mine");
                break;
            case 3: // a shell stood in the corner
                ter.AddCylinder(new Vec3(mine.X, mine.Y, 0.15), (Vec3.UnitZ + wall * 0.15).Normalized(), 0.042, 0.28, Rust, "mine");
                ter.AddCylinder(new Vec3(mine.X, mine.Y, 0.32) + wall * 0.02, Vec3.UnitZ, 0.02, 0.06, Rust, "mine");
                break;
            default: // sticks tied in a bundle
                for (int i = 0; i < 3; i++) ter.AddCylinder(mine + along * (0.03 * (i - 1)) + new Vec3(0, 0, i == 1 ? 0.026 : 0), wall, 0.015, 0.14, Materials.BlueHdpe, "mine");
                ter.AddBox(mine + new Vec3(0, 0, 0.055), new Vec3(0.06, 0.035, 0.03), Rust, "mine", yaw);
                break;
        }
        ter.AddThin(mine, far, 0.001 + 0.0015 * rng.NextDouble(), rng.NextDouble() < 0.7 ? Rust : Materials.Rubber, "wire");
        // what the other end is tied to
        if (rng.NextDouble() < 0.7) ter.AddCylinder(new Vec3(far.X, far.Y, (far.Z + 0.04) / 2) + wall * 0.015, Vec3.UnitZ, 0.007, far.Z + 0.04, rng.NextDouble() < 0.5 ? Wood : Rust, "peg");
        // rags or tins hung on it for the ones who set it
        if (rng.NextDouble() < 0.35)
        {
            Vec3 at = far + (mine - far) * (0.25 + 0.5 * rng.NextDouble());
            ter.AddThin(at, at - new Vec3(0, 0, 0.05), 0.012, Materials.Foliage, "rag");
        }
    }

    /// <summary>A heap of cable that has been smouldering for longer than it should be able to.</summary>
    public static void Smoulder(Terrain ter, Rng rng, Vec3 c)
    {
        double yaw = Math.Tau * rng.NextDouble();
        ter.AddCylinder(c + new Vec3(0, 0, 0.10), new Vec3(Math.Cos(yaw), Math.Sin(yaw), 0), 0.10, 0.22, Materials.DarkRock, "smoulder");
        for (int i = 0; i < 7; i++)
        {
            double a = Math.Tau * rng.NextDouble(), l = 0.12 + 0.25 * rng.NextDouble();
            Vec3 from = c + new Vec3(0.12 * Math.Cos(a + 1), 0.12 * Math.Sin(a + 1), 0.02 + 0.14 * rng.NextDouble());
            ter.AddThin(from, c + new Vec3((0.12 + l) * Math.Cos(a), (0.12 + l) * Math.Sin(a), 0.012), 0.006 + 0.004 * rng.NextDouble(), Materials.Rubber, "cable");
        }
        for (int i = 0; i < 4; i++) ter.AddBox(c + new Vec3((rng.NextDouble() - 0.5) * 0.4, (rng.NextDouble() - 0.5) * 0.4, 0.012), new Vec3(0.07, 0.05, 0.02), Materials.DarkRock, "smoulder", 6 * rng.NextDouble());
    }

    /// <summary>A cable that hangs from the ceiling into the water.</summary>
    public static void LiveEnd(Terrain ter, Rng rng, Vec3 c)
    {
        Vec3 last = new(c.X + 0.5 * (rng.NextDouble() - 0.5), c.Y + 0.5 * (rng.NextDouble() - 0.5), BunkerGenerator.WallHeight);
        for (int i = 1; i <= 4; i++)
        {
            double k = i / 4.0;
            Vec3 next = new(last.X + (c.X - last.X) * 0.5 + 0.12 * (rng.NextDouble() - 0.5), last.Y + (c.Y - last.Y) * 0.5 + 0.12 * (rng.NextDouble() - 0.5), BunkerGenerator.WallHeight * (1 - k) + 0.01);
            ter.AddThin(last, next, 0.007, Materials.Rubber, "cable");
            last = next;
        }
        ter.AddThin(last, last + new Vec3(0.04, 0.02, 0.012), 0.004, Rust, "cable");
    }

    /// <summary>A length of pipe on the wall with a split in it.</summary>
    public static void Cracked(Terrain ter, Rng rng, Vec3 at, Vec3 wall)
    {
        var side = new Vec3(-wall.Y, wall.X, 0);
        double l = 0.7 + 0.5 * rng.NextDouble();
        ter.AddCylinder(at - wall * 0.05, side, 0.035, l, Rust, "pipe");
        foreach (int s in new[] { -1, 1 })
        {
            ter.AddCylinder(at - wall * 0.05 + side * (s * l / 2), side, 0.05, 0.03, Rust, "pipe");
            ter.AddCylinder(at - wall * 0.02 + side * (s * l / 2), wall, 0.03, 0.08, Rust, "pipe");
        }
    }

    /// <summary>Everything in the doorway but the hole. <paramref name="slab"/> fills from..to across, z0..z1.</summary>
    public static void Barricade(Terrain ter, Rng rng, Action<double, double, double, double> slab, Vec3 mid, Vec3 side, Vec3 along, double half, double at, double gap, double roof)
    {
        double what = rng.NextDouble();
        if (what < 0.4) // two slabs and a third across
        {
            slab(-half, at - gap / 2, 0, 1.3);
            slab(at + gap / 2, half, 0, 1.3);
            slab(at - gap / 2, at + gap / 2, roof, 1.3);
        }
        else if (what < 0.75) // boards: ragged at the top
        {
            void Boards(double from, double to, double z0)
            {
                double w = 0.13 + 0.08 * rng.NextDouble();
                int n = Math.Max(1, (int)Math.Round((to - from) / w));
                for (int i = 0; i < n; i++) slab(from + (to - from) * i / n, from + (to - from) * (i + 1) / n, z0, 1.0 + 0.7 * rng.NextDouble());
            }
            Boards(-half, at - gap / 2, 0);
            Boards(at + gap / 2, half, 0);
            Boards(at - gap / 2, at + gap / 2, roof);
        }
        else // sandbags, with a board over the hole
        {
            void Bags(double from, double to, double z0)
            {
                if (to - from < 0.02) return;
                for (double z = z0; z < 1.15; z += 0.13)
                {
                    int n = Math.Max(1, (int)Math.Round((to - from) / 0.42));
                    for (int i = 0; i < n; i++) slab(from + (to - from) * i / n, from + (to - from) * (i + 1) / n, z, z + 0.128);
                }
            }
            Bags(-half, at - gap / 2, 0);
            Bags(at + gap / 2, half, 0);
            Bags(at - gap / 2, at + gap / 2, roof);
        }
        // things leaned against it from both sides, clear of the hole
        foreach (int s in new[] { -1, 1 })
            for (int i = (int)(3 * rng.NextDouble()); i > 0; i--)
            {
                double x = (2 * rng.NextDouble() - 1) * (half - 0.06);
                if (Math.Abs(x - at) < gap / 2 + 0.12) continue;
                Vec3 foot = mid + side * x + along * (s * (0.16 + 0.1 * rng.NextDouble())), top = mid + side * (x + 0.1 * (rng.NextDouble() - 0.5)) + along * (s * 0.07) + new Vec3(0, 0, 0.9 + 0.6 * rng.NextDouble());
                ter.AddCylinder((foot + top) * 0.5, top - foot, 0.018 + 0.015 * rng.NextDouble(), (top - foot).Length, rng.NextDouble() < 0.6 ? Wood : Rust, "prop");
            }
    }

    /// <summary>A source: a flask, a drum on its side, a cracked instrument, a pile of something.</summary>
    public static void Source(Terrain ter, Rng rng, Vec3 c)
    {
        double a = rng.NextDouble() * Math.Tau;
        switch ((int)(4 * rng.NextDouble()))
        {
            case 0:
                ter.AddCylinder(c + new Vec3(0, 0, 0.09), Vec3.UnitZ, 0.06, 0.18, Steel, "source");
                ter.AddCylinder(c + new Vec3(0, 0, 0.20), Vec3.UnitZ, 0.03, 0.05, Rust, "source");
                break;
            case 1:
                ter.AddCylinder(c + new Vec3(0, 0, 0.14), new Vec3(Math.Cos(a), Math.Sin(a), 0), 0.14, 0.36, Steel, "source");
                ter.AddChunk(c + new Vec3(0.24 * Math.Cos(a), 0.24 * Math.Sin(a), 0.03), Rubble.Lump(rng, new Vec3(0.12, 0.10, 0.07), Mat3.Identity), Materials.DarkRock, "source");
                break;
            case 2:
                ter.AddBox(c + new Vec3(0, 0, 0.09), new Vec3(0.26, 0.18, 0.18), Steel, "source", a, 0, 0.12);
                ter.AddCylinder(c + new Vec3(0, 0, 0.22), Vec3.UnitX, 0.012, 0.14, Rust, "source");
                break;
            default:
                for (int i = 0; i < 4; i++)
                    ter.AddChunk(c + new Vec3(0.07 * Math.Cos(a + i * 1.7), 0.07 * Math.Sin(a + i * 1.7), 0.04 + 0.03 * i), Rubble.Lump(rng, new Vec3(0.11, 0.08, 0.07), Mat3.FromYawPitchRoll(a + i, 0.3, 0)), Materials.DarkRock, "source");
                break;
        }
    }

    /// <summary>What the oil came from, at the edge of the slick.</summary>
    public static void Leaker(Terrain ter, Rng rng, Vec3 c, double rx, double ry)
    {
        double a = rng.NextDouble() * Math.Tau, kind = rng.NextDouble();
        var at = new Vec3(c.X + rx * Math.Cos(a), c.Y + ry * Math.Sin(a), 0);
        if (ter.TopAt(at.X, at.Y) > 0.05 || kind > 0.75) return;
        if (kind < 0.4) ter.AddBox(at + new Vec3(0, 0, 0.12), new Vec3(0.30, 0.14, 0.24), Rust, "canister", a, 0, rng.NextDouble() < 0.5 ? 0 : 0.1);
        else ter.AddCylinder(at + new Vec3(0, 0, 0.14), new Vec3(Math.Cos(a), Math.Sin(a), 0), 0.14, 0.34, Rust, "canister");
    }

    /// <summary>A transformer or a coil nobody switched off, in half of the magnetic places.</summary>
    public static void Coil(Terrain ter, Rng rng, Vec3 c)
    {
        if (rng.NextDouble() < 0.5 || ter.TopAt(c.X, c.Y) > 0.05) return;
        double a = rng.NextDouble() * Math.Tau;
        ter.AddBox(c + new Vec3(0, 0, 0.19), new Vec3(0.34, 0.12, 0.38), Rust, "coil", a);
        var x = new Vec3(Math.Cos(a), Math.Sin(a), 0);
        foreach (int s in new[] { -1, 1 }) ter.AddCylinder(c + x * (0.11 * s) + new Vec3(0, 0, 0.19), Vec3.UnitZ, 0.10, 0.24, Materials.Wood, "coil");
    }

    /// <summary>An old loudspeaker or a radio, in half of the places that speak.</summary>
    public static void Speaker(Terrain ter, Rng rng, Vec3 c)
    {
        if (rng.NextDouble() < 0.5 || ter.TopAt(c.X, c.Y) > 0.05) return;
        double a = rng.NextDouble() * Math.Tau;
        ter.AddBox(c + new Vec3(0, 0, 0.11), new Vec3(0.28, 0.12, 0.22), Wood, "radio", a);
        ter.AddCylinder(c + new Vec3(-0.065 * Math.Sin(a), 0.065 * Math.Cos(a), 0.11), new Vec3(-Math.Sin(a), Math.Cos(a), 0), 0.07, 0.015, Materials.DarkRock, "radio");
        ter.AddCylinder(c + new Vec3(0.12 * Math.Cos(a), 0.12 * Math.Sin(a), 0.36), (Vec3.UnitZ + new Vec3(0.2, 0, 0)).Normalized(), 0.003, 0.3, Rust, "radio");
    }
}
