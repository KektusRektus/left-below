using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Work;

/// <summary>Something long and thin that is in the way and can be cut off: a reinforcing bar out of a wall, a root from the ceiling. What it
/// is made of stands in the terrain from the start; from its first cut on its pieces do. In the frame of the world [m].</summary>
public sealed class Rod
{
    /// <summary>Where it is held, and its free end.</summary>
    public required Vec3 From { get; init; }
    public required Vec3 To { get; init; }
    public double Radius { get; init; } = 0.006;
    public int Stuff { get; init; } = Materials.RustySteel;
    public string Kind { get; init; } = "rebar";
    /// <summary>It folds up where it falls, and nobody runs into it.</summary>
    public bool Soft { get; init; }
    /// <summary>Its prims: itself first, then what hangs on it.</summary>
    public required int[] Prims { get; init; }
    /// <summary>Its cuts from the free end inwards: which joint, and at which share of its length.</summary>
    public required (int Joint, double At)[] Cuts { get; init; }

    internal List<Piece>? Pieces;

    /// <summary>One piece of it, as it was and as it lies in the end.</summary>
    internal sealed class Piece
    {
        public int Prim;
        /// <summary>It comes down with this joint (-1: it stays).</summary>
        public int Joint = -1;
        public Vec3 Home, Axis, Rest, Flat;
        /// <summary>It was there from the start, and only goes down.</summary>
        public bool Lump;
        public double Since = double.NaN;
        public bool Lies;
    }
}

/// <summary>The rods of a <see cref="WorkPiece"/> in the terrain: whole, falling, on the floor.</summary>
public static class Rods
{
    private const double G = 9.81, Folds = 0.42;

    /// <summary>Puts every piece to where it is at <paramref name="now"/> (infinity: where it ends up).</summary>
    /// <param name="taken">Somebody stands there: nothing heavy comes to lie in them.</param>
    /// <param name="landed">Told where a piece has come down.</param>
    /// <returns>Something is still falling.</returns>
    internal static bool Settle(Terrain t, WorkPiece w, double now, Func<Vec3, bool>? taken = null, Action<Vec3>? landed = null)
    {
        bool moving = false;
        foreach (Rod r in w.Rods)
        {
            bool cut = false;
            foreach (var (j, _) in r.Cuts) cut |= w.Joints[j].Done;
            if (!cut)
            {
                if (r.Pieces is null) continue;
                Park(t, r.Prims[0], false);
                foreach (Rod.Piece p in r.Pieces)
                {
                    (p.Since, p.Lies) = (double.NaN, false);
                    if (p.Lump) t.MovePrim(p.Prim, p.Home); else Park(t, p.Prim, true);
                }
                continue;
            }
            bool fresh = r.Pieces is null;
            r.Pieces ??= Lay(t, r);
            Park(t, r.Prims[0], true);
            for (int i = 1; i < r.Prims.Length; i++) if (t.Prims[r.Prims[i]].Type == PrimType.Cylinder) Park(t, r.Prims[i], true);
            foreach (Rod.Piece p in r.Pieces)
            {
                if (p.Joint < 0 || !w.Joints[p.Joint].Done) { if (!p.Lump) t.TurnPrim(p.Prim, p.Home, p.Axis); continue; }
                if (p.Lies) continue;
                if (double.IsNaN(p.Since))
                {
                    p.Since = now;
                    if (p.Lump && taken?.Invoke(p.Rest) == true) p.Rest = p.Rest with { Z = -12 };
                }
                double high = p.Home.Z - p.Rest.Z, down = double.IsInfinity(now) ? high : 0.5 * G * (now - p.Since) * (now - p.Since), k = high < 1e-3 ? 1 : Math.Min(1, down / high);
                Vec3 at = p.Home + (p.Rest - p.Home) * k, axis = (p.Axis + (p.Flat - p.Axis) * k).Normalized();
                if (p.Lump) t.MovePrim(p.Prim, at); else t.TurnPrim(p.Prim, at, axis);
                if (k < 1) { moving = true; continue; }
                p.Lies = true;
                if (!fresh || !double.IsInfinity(now)) landed?.Invoke(at);
            }
        }
        return moving;
    }

    private static void Park(Terrain t, int prim, bool away)
    {
        Vec3 c = t.Prims[prim].Center;
        // (a hundred metres down, straight under where it was)
        if (away == c.Z > -50) t.MovePrim(prim, c with { Z = c.Z + (away ? -100 : 100) });
    }

    private static List<Rod.Piece> Lay(Terrain t, Rod r)
    {
        var l = new List<Rod.Piece>();
        Vec3 whole = r.To - r.From;
        double length = whole.Length;
        Vec3 way = whole * (1 / length);
        double Floor(Vec3 p) => t.Height(p.X, p.Y);
        // the same every time it is cut
        var rng = new Rng(unchecked((int)Math.Round(r.To.X * 1000) * 31 + (int)Math.Round(r.To.Y * 1000) * 7 + 3));
        void Add(double from, double to, int joint)
        {
            double far = (to - from) * length;
            if (far < 0.004) return;
            Vec3 a = r.From + whole * from, b = r.From + whole * to, mid = (a + b) * 0.5;
            Vec3 flat = way with { Z = 0 };
            double turn = 2 * rng.NextDouble() - 1;
            if (r.Soft || flat.Length < 0.2) flat = new Vec3(Math.Cos(3 * turn), Math.Sin(3 * turn), 0);
            flat = flat.Normalized();
            flat = new Vec3(flat.X - 0.25 * turn * flat.Y, flat.Y + 0.25 * turn * flat.X, 0).Normalized();
            var rest = new Vec3(mid.X, mid.Y, 0);
            // (what stays or hangs on is as hard as it was, what lies about is stepped over)
            l.Add(new Rod.Piece
            {
                Prim = joint < 0 && !r.Soft ? t.AddCylinder(mid, way, r.Radius, far, r.Stuff, r.Kind) : t.AddThin(a, b, r.Radius, r.Stuff, r.Kind),
                Joint = joint, Home = mid, Axis = way, Rest = rest with { Z = Floor(rest) + r.Radius + 0.002 }, Flat = flat,
            });
        }
        double outer = 1;
        foreach (var (joint, at) in r.Cuts)
        {
            // something soft comes down in folds on top of each other
            int n = r.Soft ? Math.Max(1, (int)Math.Ceiling((outer - at) * length / Folds)) : 1;
            int first = l.Count;
            for (int i = 0; i < n; i++) Add(outer - (outer - at) * (i + 1) / n, outer - (outer - at) * i / n, joint);
            if (r.Soft)
            {
                Vec3 from = new(r.To.X, r.To.Y, 0);
                double a = Math.Tau * rng.NextDouble();
                for (int i = first; i < l.Count; i++)
                {
                    double half = t.Prims[l[i].Prim].HalfLength;
                    var d = new Vec3(Math.Cos(a), Math.Sin(a), 0);
                    Vec3 c = from + d * half;
                    (l[i].Rest, l[i].Flat) = (c with { Z = Floor(c) + r.Radius * (1 + 2 * (i - first)) + 0.002 }, d);
                    from += d * (2 * half);
                    a += Math.PI - 0.5 + rng.NextDouble();
                }
            }
            outer = at;
        }
        Add(0, outer, -1);
        for (int i = 1; i < r.Prims.Length; i++)
        {
            Prim q = t.Prims[r.Prims[i]];
            double u = Vec3.Dot(q.Center - r.From, way) / length;
            int joint = r.Cuts[^1].Joint;
            foreach (var (j, at) in r.Cuts) if (u > at) { joint = j; break; }
            var on = new Vec3(q.Center.X, q.Center.Y, 0);
            if (q.Type == PrimType.Cylinder)
            {
                double a = Math.Tau * rng.NextDouble();
                l.Add(new Rod.Piece { Prim = t.AddThin(q.Center - q.Axis * q.HalfLength, q.Center + q.Axis * q.HalfLength, q.Radius, q.Material, q.Kind), Joint = joint, Home = q.Center, Axis = q.Axis, Rest = on with { Z = Floor(on) + q.Radius + 0.002 }, Flat = new Vec3(Math.Cos(a), Math.Sin(a), 0) });
                continue;
            }
            l.Add(new Rod.Piece { Prim = r.Prims[i], Lump = true, Joint = joint, Home = q.Center, Axis = Vec3.UnitX, Flat = Vec3.UnitX, Rest = on with { Z = Floor(on) + q.Center.Z - q.Bounds.Z0 } });
        }
        return l;
    }
}

/// <summary>Traps that an arm with the right blades takes out of the way.</summary>
public static class TrapKinds
{
    public const string Bars = "bars", Vines = "vines";

    /// <summary>Bars out of a wall: each is cut in its middle first and then where it comes out, or it would whip back.</summary>
    /// <param name="bars">Each one's root and end, and its prims (itself first).</param>
    public static WorkPiece OfBars(Terrain t, Vec3 at, IReadOnlyList<(Vec3 Root, Vec3 End, int[] Prims)> bars)
    {
        var joints = new List<Joint>();
        var rods = new List<Rod>();
        var foot = new Vec3(at.X, at.Y, t.Height(at.X, at.Y));
        foreach (var (root, end, prims) in bars)
        {
            Vec3 d = end - root;
            double l = d.Length, mid = 0.5;
            // (not where a lump of the wall sits on it)
            for (int i = 1; i < prims.Length; i++) if (Math.Abs(Vec3.Dot(t.Prims[prims[i]].Center - root, d) / (l * l) - mid) < 0.12) mid -= 0.17;
            double stump = 0.055 / l;
            Vec3 on = foot; // (its frame: not turned)
            Joint Cut(double u, int after) => new()
            {
                Kind = JointKind.Bar, At = root + d * u - on, Out = new Vec3(0, 0, 1), Free = true, After = after, Radius = 0.006,
                Path = new[] { root + d * Math.Max(0.01, u - 0.03 / l) - on, root + d * (u + 0.03 / l) - on },
            };
            joints.Add(Cut(mid, -1));
            joints.Add(Cut(stump, joints.Count - 1));
            rods.Add(new Rod { From = root, To = end, Prims = prims, Cuts = new[] { (joints.Count - 2, mid), (joints.Count - 1, stump) } });
        }
        return new WorkPiece { Kind = Bars, Name = "rebar trap", At = foot, Joints = joints, Rods = rods, Centre = new Vec3(0, 0, 0.25), AutoTime = 3.5 * joints.Count };
    }

    /// <summary>What hangs across a way: one cut each, wherever it can be got at, and it comes down.</summary>
    /// <param name="lines">Each one's top and bottom end, and its prims (itself first).</param>
    public static WorkPiece OfVines(Terrain t, Vec3 at, IReadOnlyList<(Vec3 Top, Vec3 End, int[] Prims)> lines)
    {
        var joints = new List<Joint>();
        var rods = new List<Rod>();
        var foot = new Vec3(at.X, at.Y, t.Height(at.X, at.Y));
        foreach (var (top, end, prims) in lines)
        {
            Vec3 up = (top - end) * (1 / (top.Z - end.Z));
            double z = end.Z - foot.Z, low = Math.Max(0.30, z + 0.06), high = Math.Max(low + 0.05, 0.62);
            Vec3 On(double h) => end + up * (h - z) - foot;
            rods.Add(new Rod { From = top, To = end, Prims = prims, Cuts = new[] { (joints.Count, 0.0) }, Soft = true, Radius = t.Prims[prims[0]].Radius, Stuff = t.Prims[prims[0]].Material, Kind = "liana" });
            joints.Add(new Joint { Kind = JointKind.Vine, At = On(low), Out = new Vec3(0, 0, 1), Free = true, Radius = t.Prims[prims[0]].Radius, Path = new[] { On(Math.Max(z, 0.08)), On(high) } });
        }
        return new WorkPiece { Kind = Vines, Name = "vines", At = foot, Joints = joints, Rods = rods, Centre = new Vec3(0, 0, 0.35), AutoTime = 2.0 * joints.Count };
    }

    /// <summary>What an arm can do about a hazard (null: nothing).</summary>
    public static WorkPiece? Of(Terrain t, Hazard h)
    {
        if (h.Kind is not (HazardKind.Rebar or HazardKind.Lianas) || h.Lines.Count == 0 || h.Prims.Count == 0) return null;
        var l = new List<(Vec3, Vec3, int[])>();
        for (int i = 0; i < h.Lines.Count; i++) l.Add((h.Lines[i].A, h.Lines[i].B, h.Prims[i]));
        return h.Kind == HazardKind.Rebar ? OfBars(t, h.At, l) : OfVines(t, h.At, l);
    }
}
