using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Work;

namespace LeftBelow.Sim.Looks;

/// <summary>Bodies and thin things somewhere in the bunker as cameras see them, at one moment. Never changes, so that a picture can be
/// worked out while the world goes on.</summary>
public sealed class Sight
{
    private readonly record struct Rod(Vec3 A, Vec3 B, double Radius, int Paint);
    private readonly record struct Strip(Vec3 At, Vec3 Half, Mat3 Turn, int Paint);

    private readonly List<(Placed Body, Vec3 Middle, double Reach)> _bodies = new();
    private readonly List<Rod> _rods = new();
    private readonly List<Strip> _strips = new();
    private Vec3 _low = new(1e9, 1e9, 1e9), _high = new(-1e9, -1e9, -1e9);

    internal void Add(MeshLook m, Vec3 at, Mat3 turn)
    {
        Vec3 mid = at + turn * ((m.Low + m.High) * 0.5);
        double r = (m.High - m.Low).Length / 2 + 0.001;
        _bodies.Add((new Placed(m, at, turn), mid, r));
        Reach(mid, r);
    }

    internal void AddRod(Vec3 a, Vec3 b, double radius, int paint)
    {
        _rods.Add(new Rod(a, b, radius, paint));
        Reach((a + b) * 0.5, (a - b).Length / 2 + radius);
    }

    internal void AddStrip(Vec3 at, Vec3 size, Mat3 turn, int paint)
    {
        _strips.Add(new Strip(at, size * 0.5, turn, paint));
        Reach(at, size.Length / 2);
    }

    /// <summary>Every triangle where it is: its corners, the way it faces and its colour (for the game to draw the same thing).</summary>
    public IEnumerable<(Vec3 A, Vec3 B, Vec3 C, Vec3 Normal, int Paint)> All()
    {
        foreach (var (b, _, _) in _bodies)
            foreach (var (p, q, r, n, paint) in b.Mesh.All()) yield return (b.At + b.Turn * p, b.At + b.Turn * q, b.At + b.Turn * r, b.Turn * n, paint);
        const int Sides = 6;
        foreach (Rod r in _rods)
        {
            Vec3 way = (r.B - r.A).Normalized(), u = Vec3.Cross(way, Math.Abs(way.Z) < 0.9 ? Vec3.UnitZ : Vec3.UnitX).Normalized(), v = Vec3.Cross(way, u);
            for (int i = 0; i < Sides; i++)
            {
                Vec3 Out(double k) => u * Math.Cos(Math.Tau * k / Sides) + v * Math.Sin(Math.Tau * k / Sides);
                Vec3 a = Out(i) * r.Radius, b = Out(i + 1) * r.Radius, n = Out(i + 0.5);
                yield return (r.A + a, r.B + a, r.B + b, n, r.Paint);
                yield return (r.A + a, r.B + b, r.A + b, n, r.Paint);
            }
        }
        foreach (Strip s in _strips)
            for (int axis = 0; axis < 3; axis++)
                foreach (int side in new[] { -1, 1 })
                {
                    Vec3 n = axis == 0 ? Vec3.UnitX : axis == 1 ? Vec3.UnitY : Vec3.UnitZ, u = axis == 0 ? Vec3.UnitY : Vec3.UnitX, v = axis == 2 ? Vec3.UnitY : Vec3.UnitZ;
                    Vec3 Corner(int i, int j)
                    {
                        Vec3 c = n * side + u * i + v * j;
                        return s.At + s.Turn * new Vec3(c.X * s.Half.X, c.Y * s.Half.Y, c.Z * s.Half.Z);
                    }
                    yield return (Corner(-1, -1), Corner(1, -1), Corner(1, 1), s.Turn * (n * side), s.Paint);
                    yield return (Corner(-1, -1), Corner(1, 1), Corner(-1, 1), s.Turn * (n * side), s.Paint);
                }
    }

    private void Reach(Vec3 p, double r)
    {
        _low = new(Math.Min(_low.X, p.X - r), Math.Min(_low.Y, p.Y - r), Math.Min(_low.Z, p.Z - r));
        _high = new(Math.Max(_high.X, p.X + r), Math.Max(_high.Y, p.Y + r), Math.Max(_high.Z, p.Z + r));
    }

    private static bool Misses(Vec3 o, Vec3 d, double most, Vec3 middle, double reach)
    {
        Vec3 c = middle - o;
        double along = Vec3.Dot(c, d);
        return along < -reach || along > most + reach || Vec3.Dot(c, c) - along * along > reach * reach;
    }

    public RayHit? Hit(Vec3 o, Vec3 d, double tMax)
    {
        if (_low.X > _high.X || Misses(o, d, tMax, (_low + _high) * 0.5, (_high - _low).Length / 2)) return null;
        double best = tMax;
        Vec3 n = default;
        int paint = 0;
        bool hit = false;
        foreach (var (b, middle, reach) in _bodies) if (!Misses(o, d, best, middle, reach)) hit |= b.Ray(o, d, ref best, ref n, ref paint);
        foreach (Rod r in _rods)
            if (Geometry.RayRod(o, d, r.A, r.B, r.Radius, best, out double t, out Vec3 at)) (best, n, paint, hit) = (t, at, r.Paint, true);
        foreach (Strip s in _strips)
            if (Geometry.RayBox(s.Turn.TransposeMultiply(o - s.At), s.Turn.TransposeMultiply(d), Vec3.Zero, s.Half, best, out double t, out Vec3 at)) (best, n, paint, hit) = (t, s.Turn * at, s.Paint, true);
        return hit ? new RayHit(best, n, Materials.Part, false, paint) : null;
    }
}

/// <summary>How a <see cref="WorkPiece"/> looks now: bodies, screws, welds, cables, cuts, and what lies about.</summary>
public static class WorkLook
{
    private static readonly int Dark = Paints.Of(0x0c0c0d), Fresh = Paints.Of(0x9a8f80), Rust = Paints.Of(0x6b3e26), Bright = Paints.Of(0xa8acb0), Lead = Paints.Of(0x2a2a2c), Line = Paints.Of(0xff3018) | Paints.Glow;

    /// <param name="lit">A saw is at it: its laser shows the line.</param>
    public static Sight Of(WorkPiece w, bool lit)
    {
        var s = new Sight();
        foreach (var (file, body, at) in w.Fixed) s.Add(WorkModels.Of(file, body), w.World(at), w.Turn);
        foreach (WorkPart p in w.Parts)
        {
            if (p.State == PartState.Gone)
            {
                if (p.Role != PartRole.Block) continue;
                if (!w.Plain) s.Add(WorkModels.Of("brickwork", "rubble"), w.World(new Vec3(0, -w.Side * 0.46, 0)), w.Turn);
                else // all along the way through, and a little beyond
                    for (double y = w.Thick / 2; y > -w.Thick / 2 - 0.4; y -= 0.42) s.Add(WorkModels.Of("wallcut", "rubble"), w.World(new Vec3(0, w.Side * (y - 0.2), 0)), w.Turn * Mat3.FromYawPitchRoll(Math.Round(y / 0.42) % 2 == 0 ? 0 : Math.PI, 0, 0));
                continue;
            }
            if (p.Role == PartRole.Mesh) { if (w.Fell) Mesh(s, w, p); continue; }
            if (p.Model.File is null) continue; // (it looks like the wall it is in)
            if (p.Sinks && p.State == PartState.Plugged) continue;
            var (at, turn) = w.Where(p);
            s.Add(WorkModels.Of(p.Model.File, p.Model.Body), at, turn);
            if (p.Lead is null) continue;
            Vec3 a = w.LeadOf(p), b = at - turn * new Vec3(0, 0.004, 0);
            double slack = Math.Max(0, 0.16 - (a - b).Length) * 0.5;
            Vec3 last = a;
            for (int i = 1; i <= 8; i++)
            {
                double u = i / 8.0;
                Vec3 q = a + (b - a) * u - new Vec3(0, 0, slack * 4 * u * (1 - u));
                s.AddRod(last, q, 0.0028, Lead);
                last = q;
            }
        }
        if (w.Rails is { } to)
            foreach (int side in new[] { -1, 1 }) s.AddRod(w.World(new Vec3(side * 0.07, -0.055, 0.006)), w.World(to + new Vec3(side * 0.05, 0, 0)), 0.004, Bright);
        for (int i = 0; i < w.Joints.Count; i++) Add(s, w, w.Joints[i], i, lit);
        foreach (Bit b in w.Bits) s.Add(WorkModels.Of(b.Model.File, b.Model.Body), b.At, b.Turn);
        return s;
    }

    private static void Add(Sight s, WorkPiece w, Joint j, int index, bool lit)
    {
        switch (j.Kind)
        {
            case JointKind.Screw:
                if (!j.Done) s.Add(WorkModels.Of("fittings", "screw"), w.World(j.At + j.Out * (0.012 * j.Progress)), w.Turn * Mat3.FromQuat(Quat.FromAxisAngle(j.Out, -22 * j.Progress)));
                break;
            case JointKind.Weld or JointKind.Seam:
                Cut(s, w, j, lit);
                break;
            case JointKind.Cable:
                int n = j.Path.Length, mid = n / 2;
                Vec3 with = Vec3.Zero;
                bool there = true;
                foreach (WorkPart p in w.Parts)
                {
                    if (Array.IndexOf(p.HeldBy, index) < 0) continue;
                    there = p.State != PartState.Gone;
                    with = w.Where(p).At - w.World(p.Seat);
                }
                for (int i = 0; i + 1 < n; i++)
                {
                    // cut through, its ends stand apart
                    if (j.Done && i == mid) { if (i > 0) s.AddRod(w.World(j.Path[i]), w.World(j.Path[i] + (j.Path[i + 1] - j.Path[i]) * 0.15), 0.6 * j.Radius, Paints.Of(0xc77b45)); continue; }
                    if (i > mid && !there) continue;
                    Vec3 off = j.Done && i > mid ? with : Vec3.Zero;
                    s.AddRod(w.World(j.Path[i]) + off, w.World(j.Path[i + 1]) + off, j.Radius, j.Paint);
                }
                break;
            case JointKind.Spot:
                Cracks(s, w, j, index, lit);
                break;
            case JointKind.Vine: break; // (it is in the terrain)
            default:
                if (!j.Free) Bar(s, w, j);
                break;
        }
    }

    /// <summary>A weld that is there until it is ground off, or the slit a saw has left, on both sides of a wall once it is through.</summary>
    private static void Cut(Sight s, WorkPiece w, Joint j, bool lit)
    {
        bool weld = j.Kind == JointKind.Weld;
        if (j.Band is { } band)
        {
            Vec3 mid = (j.At + j.To) * 0.5;
            s.Add(WorkModels.Of(band.File, j.Done ? band.Parted : band.Whole), w.World(mid with { X = 0 }), w.Turn);
            if (j.Done) return;
        }
        else if (weld) s.Add(WorkModels.Of("fittings", "weld"), w.World((j.At + j.To) * 0.5), w.Turn);
        foreach (WorkPart p in w.Parts) if (p.Role == PartRole.Block && p.State != PartState.Seated) return;
        int n = j.Cut.Length;
        Vec3 way = (j.To - j.At) * (1.0 / n);
        double piece = way.Length;
        // (a strip lies along the line, whichever way that runs)
        Vec3 e = way.Normalized(), o = Vec3.Cross(e, j.Out).Normalized(), y = Vec3.Cross(o, e);
        Mat3 turn = w.Turn * new Mat3(o.X, y.X, e.X, o.Y, y.Y, e.Y, o.Z, y.Z, e.Z);
        for (int i = 0; i < n; i++)
        {
            Vec3 at = j.At + way * (i + 0.5);
            double c = j.Cut[i], wide = weld ? 0.004 : 0.007;
            if (j.On is { } on)
            {
                // (on whatever there is behind the line, however far)
                if (double.IsNaN(on[i])) continue;
                at -= j.Out * (on[i] - 0.0015);
            }
            if (c > 0.02)
            {
                // the dust it threw out lies along it
                Vec3 half = new(wide * Math.Min(1, 0.3 + c), 0.002, piece);
                s.AddStrip(w.World(at + j.Out * (weld ? 0.0035 : 0.001)), half, turn, Dark);
                if (!weld) s.AddStrip(w.World(at), half + new Vec3(0.012, 0, 0), turn, Fresh);
                if (c > 0.9 && w.TwoSided) s.AddStrip(w.World(at with { Y = -at.Y } - j.Out * 0.001), half, turn, Dark);
            }
            else if (lit && !weld && !w.Barred(j, i)) // (it goes out where there is steel)
                foreach (int side in w.TwoSided ? new[] { 1, -1 } : new[] { 1 })
                    s.AddStrip(w.World(new Vec3(at.X, side * (at.Y + 0.001), at.Z)), new Vec3(w.Blade ? 0.0045 : 0.004, 0.002, piece * 0.7), turn, Line);
        }
    }

    /// <summary>A bar where the slit crosses it: the brick has broken away round it.</summary>
    private static void Bar(Sight s, WorkPiece w, Joint j)
    {
        if (!j.Done && !w.Ready(j)) return;
        foreach (WorkPart p in w.Parts) if (p.Role == PartRole.Block && p.State != PartState.Seated)
            {
                // what is left of it in the wall
                Vec3 out_ = (j.Path[1] - j.Path[0]).Normalized(), from = new Vec3(j.At.X, 0, j.At.Z);
                if (Math.Abs(j.At.X) > 0.3) out_ = new Vec3(-Math.Sign(j.At.X), 0, 0); else out_ = new Vec3(0, 0, -1);
                s.AddRod(w.World(from), w.World(from + out_ * 0.03), j.Radius, Rust);
                s.AddRod(w.World(from + out_ * 0.03), w.World(from + out_ * 0.0306), 0.9 * j.Radius, Bright);
                return;
            }
        Vec3 along = (j.Path[1] - j.Path[0]).Normalized();
        bool flat = Math.Abs(along.X) > 0.5;
        foreach (int side in w.TwoSided ? new[] { 1, -1 } : new[] { 1 })
        {
            Vec3 at = new(j.At.X, side * (w.Thick / 2 + 0.0065), j.At.Z);
            s.AddStrip(w.World(at), flat ? new Vec3(0.075, 0.002, 0.055) : new Vec3(0.055, 0.002, 0.075), w.Turn, Dark);
            at += new Vec3(0, side * 0.004, 0);
            double gap = j.Done ? 0.008 : 0;
            foreach (int end in new[] { -1, 1 })
            {
                s.AddRod(w.World(at + along * (end * 0.038)), w.World(at + along * (end * gap)), j.Radius, Rust);
                if (j.Done) s.AddRod(w.World(at + along * (end * gap)), w.World(at + along * (end * (gap - 0.0006))), 0.9 * j.Radius, Bright);
            }
        }
    }

    /// <summary>The bars at the back of a wall: what holds them stays in it, the rest goes over once it is cut.</summary>
    private static void Mesh(Sight s, WorkPiece w, WorkPart p)
    {
        var (at, turn) = p.State == PartState.Seated ? (w.World(p.Seat), w.Turn) : (p.At, p.Turn);
        const double r = 0.006, low = 0.03;
        foreach (double z in WorkKinds.MeshZ) s.AddRod(at + turn * new Vec3(-WorkKinds.MeshCut, 0, z - low), at + turn * new Vec3(WorkKinds.MeshCut, 0, z - low), r, Rust);
        foreach (int side in new[] { -1, 1 })
        {
            double x = side * WorkKinds.MeshX;
            Vec3 bent = new(x + 0.015 * side, 0.03 * w.Side, 0.51);
            s.AddRod(at + turn * new Vec3(x, 0.012, 0), at + turn * new Vec3(x, 0.012, 0.47), r, Rust);
            s.AddRod(at + turn * new Vec3(x, 0.012, 0.47), at + turn * (bent + new Vec3(0, 0, 0.04)), r, Rust);
        }
        foreach (Joint j in w.Joints)
        {
            if (!j.Free) continue;
            Vec3 cut = new(j.At.X, p.Seat.Y, j.At.Z);
            double side = Math.Sign(j.At.X), gap = j.Done ? 0.008 : 0;
            s.AddRod(w.World(cut + new Vec3(side * gap, 0, 0)), w.World(cut with { X = side * WorkKinds.BlockWide / 2 }), r, Rust);
            if (j.Done) s.AddRod(w.World(cut + new Vec3(side * gap, 0, 0)), w.World(cut + new Vec3(side * (gap - 0.0006), 0, 0)), 0.9 * r, Bright);
        }
    }

    /// <summary>Where concrete breaks: hair cracks and the saw's laser on them, longer the more it was struck, and a pit in the end.</summary>
    private static void Cracks(Sight s, WorkPiece w, Joint j, int index, bool lit)
    {
        if (w.Fell || !j.Done && !w.Ready(j)) return;
        double side = lit || j.Progress > 0 ? w.Struck : 0;
        if (side == 0) return;
        Vec3 At(double x, double z, double up = 0.0012) => w.World(new Vec3(j.At.X + x, side * (j.At.Y + up), j.At.Z + z));
        var rng = new Rng(97 + 31 * index + (int)Math.Round(1000 * Math.Abs(j.At.X)));
        double first = rng.NextDouble() * Math.Tau;
        for (int i = 0; i < 6; i++)
        {
            double a = first + (i + 0.5 * rng.NextDouble()) * Math.Tau / 6, l = (0.022 + 0.20 * j.Progress) * (0.6 + 0.7 * rng.NextDouble()), x = 0, z = 0;
            for (int k = 0; k < 4; k++)
            {
                double b = a + 0.9 * (rng.NextDouble() - 0.5), nx = x + l / 4 * Math.Cos(b), nz = z + l / 4 * Math.Sin(b);
                if (Math.Abs(j.At.X + nx) > WorkKinds.BlockWide / 2 - 0.01 || j.At.Z + nz > WorkKinds.BlockHigh - 0.01 || j.At.Z + nz < 0.02) break;
                s.AddRod(At(x, z), At(nx, nz), (0.0009 + 0.0016 * j.Progress) * (1 - 0.2 * k), Dark);
                (x, z) = (nx, nz);
            }
        }
        if (j.Progress > 0.15)
        {
            double pit = 0.010 + 0.024 * j.Progress;
            s.AddStrip(At(0, 0, 0.0004), new Vec3(1.7 * pit, 0.002, 1.5 * pit), w.Turn * Mat3.FromQuat(Quat.FromAxisAngle(Vec3.UnitY, first)), Fresh);
            s.AddStrip(At(0, 0, 0.0010), new Vec3(pit, 0.002, pit), w.Turn * Mat3.FromQuat(Quat.FromAxisAngle(Vec3.UnitY, 2 * first)), Dark);
        }
        if (j.Done || !lit) return;
        foreach (double q in new[] { 0.0, Math.PI / 2 }) s.AddStrip(At(0, 0, 0.002), new Vec3(0.055, 0.002, 0.0035), w.Turn * Mat3.FromQuat(Quat.FromAxisAngle(Vec3.UnitY, q + Math.PI / 4)), Line);
    }

    /// <summary>What flies off a blade that cuts.</summary>
    internal static Sight Sparks(Vec3 at, Vec3 toward, double much, bool stone, long moment)
    {
        var s = new Sight();
        int seed = unchecked((int)(moment * 7919 + 13));
        var rng = new Rng(seed);
        int n = (int)(4 + 14 * much);
        Vec3 side = Math.Abs(toward.Z) < 0.9 ? Vec3.Cross(toward, Vec3.UnitZ).Normalized() : Vec3.UnitX, up = Vec3.Cross(side, toward);
        for (int i = 0; i < n; i++)
        {
            double far = 0.01 + 0.10 * rng.NextDouble() * much, a = rng.NextDouble() * Math.Tau, spread = 0.7 * rng.NextDouble();
            Vec3 way = (toward + side * (spread * Math.Cos(a)) + up * (spread * Math.Sin(a)) - Vec3.UnitZ * 0.35).Normalized();
            // brick gives dust and few sparks
            if (stone && i % 4 != 0) s.AddRod(at + way * far, at + way * (far + 0.004), 0.003 + 0.004 * rng.NextDouble(), Paints.Of(0xa58f7c));
            else s.AddRod(at + way * far, at + way * (far + 0.012 + 0.02 * rng.NextDouble()), 0.0011, Paints.Of(i % 3 == 0 ? 0xffe9a0 : 0xffa030) | Paints.Glow);
        }
        return s;
    }

    /// <summary>A find on the floor.</summary>
    internal static Sight Find(string name, Vec3 floor, Mat3 turn)
    {
        var s = new Sight();
        s.Add(WorkModels.Find(name), floor, turn);
        return s;
    }
}
