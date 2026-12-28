using System;
using System.Collections.Generic;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Walkers;
using Joint = LeftBelow.Sim.Levels.Remains;

namespace LeftBelow.Sim;

/// <summary>How somebody is seen who is not there.</summary>
public enum FigureKind { Lean, Cross }

/// <summary>
/// The dead that do not stay. After a while in a bunker one that a unit went by is no longer where it lay, when nobody is near and
/// nobody could see it go. Some minutes later it is seen, if somebody looks closely: its head and a shoulder round a corner, or somebody crossing the end of a
/// passage where the camera's light ends, a few points of the picture hardly lighter than the dark. Only a camera's picture has it: no ray of any other sensor ends on it, the recogniser
/// says nothing, and when a unit gets there, there is nobody.
/// </summary>
public sealed partial class World
{
    /// <summary>None goes before so much time in the bunker [s]; the first is seen so long after the first has gone.</summary>
    public const double LeaveFrom = 300, SeenAfter = 150;
    /// <summary>A unit went by one when it was this near with a clear view of it [m].</summary>
    public const double PassedAt = 3.5;
    /// <summary>One leaves only when everybody is this far away, and no more than so many of a floor do [m].</summary>
    private const double LeaveAway = 6;
    private const int MostGone = 6, MostFigures = 5;
    /// <summary>It is not there any more for anything that gets this near [m].</summary>
    public const double ShyAt = 3.4;
    /// <summary>Between two looks round the corner of the search [s].</summary>
    private const double FigureStep = 0.05;

    private Rng? _figureRng;
    private double _figureClock, _nextLeave, _nextFigure = double.PositiveInfinity;
    private int _figures;
    private readonly Dictionary<int, double> _passed = new(); // (looked up by key only, never walked through)
    private Figure? _figure;

    /// <summary>One that is seen now.</summary>
    private sealed class Figure
    {
        public required FigureKind Kind;
        public required Remains Body;
        public required Looks.RemainsSight Sight;
        public required IRobot For;
        /// <summary>Lean: where the pelvis is, which way is out of cover. Cross: from where to where.</summary>
        public required Vec3 At, Way;
        public required double Yaw, Length, Low, Start;
        /// <summary>How far it is out [0..1], and since when it goes back.</summary>
        public double Out;
        public bool Back, Caught;
        public double CaughtAt;
    }

    /// <summary>What it is and where, while there is one (for tests and the developer's view).</summary>
    public (FigureKind Kind, Vec3 Head, bool Seen)? FigureNow => _figure is { } f ? (f.Kind, f.Body.Points[Joint.Head], f.Caught) : null;
    /// <summary>How many of the dead are no longer there.</summary>
    public int Gone { get { int n = 0; foreach (Remains b in _remains) if (b.Gone) n++; return n; } }

    /// <summary>What only a camera sees.</summary>
    internal Looks.RemainsSight? Apparition()
    {
        if (_figure is not { } f) return null;
        f.Sight.Now();
        return f.Sight;
    }

    public void AddFigures(Rng rng)
    {
        _figureRng = rng;
        _nextLeave = LeaveFrom + 90 * rng.NextDouble();
    }

    /// <summary>The next one leaves or is seen as soon as there is a chance (tests, scripted scares).</summary>
    public void HurryFigures() => (_nextLeave, _nextFigure) = (Time, Time);

    /// <summary>Puts a unit somewhere else, standing (tests, the developer's view).</summary>
    public void Place(IRobot r, Vec2 at, double yaw) => r.PutDown(at, yaw, new Vec3(at.X, at.Y, r.Position.Z), yaw);

    private void StepFigures()
    {
        if (_figureRng is not { } rng || _remains.Length == 0 || Time - _figureClock < FigureStep) return;
        double dt = Time - _figureClock;
        _figureClock = Time;
        if (_figure is { } f) { Act(f, dt); return; }
        if (Steps % 500 < 25) Pass(); // (about twice a second)
        if (Time > _nextLeave)
        {
            _nextLeave = Time + (Leave(rng) ? 40 + 80 * rng.NextDouble() : 5);
            if (Gone > 0 && double.IsPositiveInfinity(_nextFigure)) _nextFigure = Time + SeenAfter + 120 * rng.NextDouble();
        }
        if (Time < _nextFigure || _figures >= MostFigures || Gone == 0) return;
        _nextFigure = Time + 0.4; // (until there is a place for it)
        if (!Appear(rng)) return;
        _figures++;
        _nextFigure = Time + 80 + 150 * rng.NextDouble();
    }

    /// <summary>How many of the dead of this floor units went by.</summary>
    public int DeadPassed => _passed.Count;

    private void Pass()
    {
        foreach (IRobot r in _units)
        {
            if (_derelicts.Contains(r)) continue;
            for (int i = 0; i < _remains.Length; i++)
                if (!_remains[i].Gone && !_passed.ContainsKey(i) && (_remains[i].Middle - r.Position).Length < PassedAt && Clear(r.Position + new Vec3(0, 0, 0.1), _remains[i].Middle)) _passed[i] = Time;
        }
    }

    private bool Clear(Vec3 from, Vec3 to)
    {
        Vec3 d = to - from;
        double l = d.Length;
        return l < 0.3 || Terrain.RayAll(from, d * (1 / l), l - 0.12, null) is not { } hit || hit.Material == Materials.Unknown;
    }

    /// <summary>One that was passed is not there any more.</summary>
    private bool Leave(Rng rng)
    {
        int gone = Gone;
        if (gone >= Math.Min(MostGone, _passed.Count)) return false;
        var can = new List<int>();
        for (int i = 0; i < _remains.Length; i++)
        {
            Remains b = _remains[i];
            if (b.Gone || b.Keeps || !_passed.TryGetValue(i, out double when) || Time - when < 45) continue;
            bool alone = true;
            foreach (IRobot r in _units)
            {
                double l = (r.Position - b.Middle).Length;
                alone &= l > LeaveAway && (l > 16 || !Clear(r.Position + new Vec3(0, 0, 0.1), b.Middle));
            }
            if (alone) can.Add(i);
        }
        if (can.Count == 0) return false;
        _remains[can[(int)(rng.NextDouble() * can.Count)]].Gone = true;
        return true;
    }

    // ---------------------------------------------------------------- where it is seen

    private static Mount MountOf(IRobot r) => r switch
    {
        WalkerRobot w => new(w.Params.Tof.Position, w.Params.Tof.Depression),
        Hopper h => new(h.Params.Tof.Position, h.Params.Tof.Depression),
        _ => new(Vec3.Zero, 0),
    };
    private readonly record struct Mount(Vec3 Position, double Depression);

    private static Vec3 EyeOf(IRobot r) => r.Position + Mat3.FromQuat(r.Attitude) * MountOf(r).Position;

    /// <summary>In the picture of its camera, not at the very edge.</summary>
    private static bool Framed(IRobot r, Vec3 p)
    {
        if (r.Camera is not { } cam) return false;
        Mount m = MountOf(r);
        Vec3 d = Mat3.FromQuat(r.Attitude).TransposeMultiply(p - EyeOf(r));
        double down = m.Depression - cam.Params.Tilt, c = Math.Cos(down), s = Math.Sin(down);
        double ahead = d.X * c - d.Z * s, up = d.X * s + d.Z * c, half = Math.Tan(cam.Params.HorizontalFov / 2);
        return ahead > 0.3 && Math.Abs(d.Y) < 0.85 * half * ahead && Math.Abs(up) < 0.92 * 0.75 * half * ahead;
    }

    private bool Appear(Rng rng)
    {
        if (_site is not { } level) return false;
        var can = new List<IRobot>();
        foreach (IRobot r in _units) if (!_derelicts.Contains(r) && !r.Fallen && (Mat3.FromQuat(r.Attitude) * Vec3.UnitZ).Z > 0.96 && r.Camera is { } cam && Time - cam.LastTime < 2.5 && r.Radio is null or { Down: false }) can.Add(r);
        if (can.Count == 0) return false;
        IRobot u = can[(int)(rng.NextDouble() * can.Count)];
        RemainsLook? look = null;
        int n = (int)(rng.NextDouble() * Gone);
        foreach (Remains b in _remains) if (b.Gone && n-- == 0) look = b.Look;
        bool cross = rng.NextDouble() < 0.5;
        return cross ? CrossFor(level, u, look!, rng) || LeanFor(level, u, look!, rng) : LeanFor(level, u, look!, rng) || CrossFor(level, u, look!, rng);
    }

    private bool Stands(BunkerLevel level, Vec3 p)
    {
        int i = (int)((p.X - level.Terrain.Origin) / level.OpenCell), j = (int)((p.Y - level.Terrain.Origin) / level.OpenCell);
        if (i < 1 || j < 1 || i >= level.OpenN - 1 || j >= level.OpenN - 1 || !level.Open[j * level.OpenN + i]) return false;
        double top = Terrain.TopAt(p.X, p.Y);
        return top is > -0.05 and < 0.15 || top > 1.95;
    }

    /// <summary>Nothing of it is in something solid.</summary>
    private bool Fits(IReadOnlyList<Vec3> body)
    {
        foreach (Vec3 q in body) if (q.Z > 0.12 && Terrain.SolidAt(q)) return false;
        return true;
    }

    /// <summary>None shows itself closer to the camera than this [m].</summary>
    private const double Nearest = 3.8;

    private const double Tall = 0.83, LeanBy = 0.95;

    /// <summary>How far down it crouches, as a part of standing: low first, a small unit's camera does not see much higher up.</summary>
    private static readonly double[] Crouches = { 0.55, 0.75, 1 };

    /// <summary>Behind a corner: straight and hidden at 0, head and shoulder past it at 1.</summary>
    private static Vec3[] Leaning(double s, Vec3 at, Vec3 way, double yaw, double k, double low)
    {
        Vec3 left = new(-Math.Sin(yaw), Math.Cos(yaw), 0);
        double side = Vec3.Dot(left, way) > 0 ? 1 : -1, roll = -side * LeanBy * k;
        Mat3 turn = Mat3.FromYawPitchRoll(yaw, 0.05, roll);
        Vec3 down = turn.TransposeMultiply(new Vec3(0, 0, -1)), pelvis = at - way * (0.32 * (1 - k)) + new Vec3(0, 0, low * Tall * s - at.Z);
        // (knees forward as far as it crouches, the feet stay on the floor)
        double bend = Math.Acos(low), c = Math.Cos(yaw) * Math.Sin(bend), d = Math.Sin(yaw) * Math.Sin(bend);
        Vec3 thigh = turn.TransposeMultiply(new Vec3(c, d, -low)), shin = turn.TransposeMultiply(new Vec3(-c, -d, -low));
        return Joint.Pose(s, pelvis, turn, 0.12, thigh, thigh, shin, shin, down, down, down, down);
    }

    /// <summary>A stiff walk; <paramref name="gone"/> metres of it are behind it.</summary>
    private static Vec3[] Walking(double s, Vec3 at, double yaw, double gone)
    {
        double a = 0.42 * Math.Sin(gone * Math.PI / 0.55), b = -a;
        static Vec3 Swing(double q) => new(Math.Sin(q), 0, -Math.Cos(q));
        Vec3 pelvis = at with { Z = (Tall - 0.03 * Math.Abs(a)) * s };
        return Joint.Pose(s, pelvis, Mat3.FromYawPitchRoll(yaw, 0.08, 0), 0.22, Swing(a), Swing(b), Swing(Math.Min(a, 0) * 1.5 - 0.1), Swing(Math.Min(b, 0) * 1.5 - 0.1),
            Swing(0.12 * b), Swing(0.12 * a), Swing(0.12 * b + 0.1), Swing(0.12 * a + 0.1));
    }

    /// <summary>Whether another unit has any view of a place.</summary>
    private bool Unseen(IRobot but, Vec3 p)
    {
        foreach (IRobot r in _units)
        {
            if (ReferenceEquals(r, but)) continue;
            double l = (r.Position - p).Length;
            if (l < 3 || (l < 9 && Clear(EyeOf(r), p))) return false;
        }
        return true;
    }

    private bool LeanFor(BunkerLevel level, IRobot u, RemainsLook look, Rng rng)
    {
        Vec3 eye = EyeOf(u);
        double yaw = u.Attitude.Yaw, half = 0.42 * u.Camera!.Params.HorizontalFov;
        // where the view jumps from something near to something far there is an edge to look round: a wall for one that
        // stands, a cabinet will do for one that crouches
        double low = Crouches[(int)(rng.NextDouble() * Crouches.Length)], high = 0.35 + 0.8 * low;
        // (looked for along the camera's own view of a head some 5 m away: what stands before the lens is in the way)
        double rise = (high - eye.Z) / 5, flat = 1 / Math.Sqrt(1 + rise * rise);
        const int Rays = 110;
        Span<double> far = stackalloc double[Rays + 1];
        for (int i = 0; i <= Rays; i++)
        {
            double a = yaw - half + 2 * half * i / Rays;
            far[i] = flat * (Terrain.RayAll(eye, new Vec3(Math.Cos(a), Math.Sin(a), rise) * flat, 9, null)?.T ?? 9);
        }
        int first = (int)(rng.NextDouble() * Rays);
        for (int k = 0; k < Rays; k++)
        {
            int i = (first + k) % Rays;
            double near = Math.Min(far[i], far[i + 1]);
            if (near is < Nearest or > 7 || Math.Abs(far[i] - far[i + 1]) < 0.9) continue;
            // (left is where the angle grows)
            int open = far[i] > far[i + 1] ? -1 : 1;
            double a = yaw - half + 2 * half * (i + 0.5) / Rays;
            Vec3 dir = new(Math.Cos(a), Math.Sin(a), 0), way = new Vec3(-dir.Y, dir.X, 0) * open, edge = eye with { Z = 0 } + dir * near;
            foreach (double behind in new[] { 0.3, 0.45, 0.65 })
                foreach (double aside in new[] { 0.08, 0.16, 0.25, 0.34, 0.43 })
                {
                    Vec3 at = edge + dir * behind - way * aside;
                    if (!Stands(level, at) || !Stands(level, at - way * 0.3)) continue;
                    double face = Math.Atan2(-dir.Y, -dir.X);
                    Vec3[] hid = Leaning(look.Scale, at, way, face, 0, low), all = Leaning(look.Scale, at, way, face, 1, low);
                    if (!Fits(hid) || !Fits(all)) continue;
                    int shoulder = Vec3.Dot(all[Joint.ShoulderL] - all[Joint.ShoulderR], way) > 0 ? Joint.ShoulderL : Joint.ShoulderR;
                    if (!Framed(u, all[Joint.Head]) || !Clear(eye, all[Joint.Head]) || !Clear(eye, all[Joint.Head] - way * 0.07)) continue;
                    // (all but one of these: enough of it to be somebody)
                    int bits = 0;
                    foreach (Vec3 q in new[] { all[Joint.Head] + new Vec3(0, 0, 0.14), all[Joint.Head] - new Vec3(0, 0, 0.1), all[Joint.Neck], all[shoulder] }) if (Clear(eye, q)) bits++;
                    if (bits < 3) continue;
                    bool hidden = true;
                    foreach (int j in new[] { Joint.HipL, Joint.HipR, Joint.Waist, Joint.KneeL, Joint.KneeR, Joint.AnkleL, Joint.AnkleR }) hidden &= !Clear(eye, all[j] + way * 0.06);
                    foreach (Vec3 q in hid) hidden &= !Clear(eye, q + way * 0.1);
                    if (!hidden || !Unseen(u, at with { Z = 1.2 })) continue;
                    Begin(FigureKind.Lean, look, u, at, way, face, 0, hid, low);
                    return true;
                }
        }
        return false;
    }

    private bool CrossFor(BunkerLevel level, IRobot u, RemainsLook look, Rng rng)
    {
        Vec3 eye = EyeOf(u);
        double yaw = u.Attitude.Yaw, sign = rng.NextDouble() < 0.5 ? 1 : -1;
        foreach (double off in new[] { 0, 0.06, -0.06, 0.12, -0.12, 0.2, -0.2, 0.28, -0.28, 0.36, -0.36 })
        {
            Vec3 dir = new(Math.Cos(yaw + off), Math.Sin(yaw + off), 0);
            for (double d = 8.4; d >= Nearest + 0.6; d -= 0.3)
            {
                Vec3 mid = eye with { Z = 0 } + dir * d;
                if (!Stands(level, mid) || !Framed(u, mid with { Z = 1.35 }) || !Clear(eye, mid with { Z = 1 }) || !Clear(eye, mid with { Z = 1.4 })) continue;
                Vec3 across = new Vec3(-dir.Y, dir.X, 0) * sign;
                double? a = Cover(level, eye, mid, across * -1), b = a is null ? null : Cover(level, eye, mid, across);
                if (a is not { } back || b is not { } on || back + on < 1.2 || !Unseen(u, mid with { Z = 1 })) continue;
                Vec3 from = mid - across * back;
                double face = Math.Atan2(across.Y, across.X);
                Begin(FigureKind.Cross, look, u, from, across, face, back + on, Walking(look.Scale, from, face, 0));
                return true;
            }
        }
        return false;
    }

    /// <summary>How far to the side of <paramref name="mid"/> all of somebody is out of sight, on open floor all the way [m].</summary>
    private double? Cover(BunkerLevel level, Vec3 eye, Vec3 mid, Vec3 way)
    {
        for (double s = 0.1; s < 2.6; s += 0.1)
        {
            Vec3 p = mid + way * s;
            if (!Stands(level, p) || Terrain.SolidAt(p with { Z = 0.9 }) || Terrain.SolidAt(p with { Z = 1.35 })) return null;
            bool hidden = true;
            foreach (double side in new[] { -0.3, 0, 0.3 }) foreach (double z in new[] { 0.25, 0.8, 1.45 }) hidden &= !Clear(eye, (p + way * side) with { Z = z });
            if (hidden) return s;
        }
        return null;
    }

    private void Begin(FigureKind kind, RemainsLook look, IRobot u, Vec3 at, Vec3 way, double yaw, double length, Vec3[] pose, double low = 1)
    {
        var body = new Remains(look, pose);
        _figure = new Figure { Kind = kind, Body = body, Sight = new Looks.RemainsSight(body, Movable.Nobody), For = u, At = at, Way = way, Yaw = yaw, Length = length, Low = low, Start = Time };
    }

    /// <summary>What it does now; it ends hidden, and then it is not there at all.</summary>
    private void Act(Figure f, double dt)
    {
        Vec3 here = f.Body.Middle;
        bool near = false;
        foreach (IRobot r in _units) near |= MathUtil.Hypot(r.Position.X - here.X, r.Position.Y - here.Y) < ShyAt;
        Vec3 head = f.Body.Points[Joint.Head];
        if (!f.Caught && f.For.Camera is { } cam && cam.LastTime > f.Start && Time - cam.LastTime < 0.06 && Framed(f.For, head) && Clear(EyeOf(f.For), head))
        {
            (f.Caught, f.CaughtAt) = (true, Time);
            Report(new WorldEvent(Time, "figure", head));
        }
        // (between two pictures it is simply gone; nobody sees it run)
        if (near) { _figure = null; return; }
        if (f.Kind == FigureKind.Cross)
        {
            f.Out += (0.65 + 0.2 * Math.Sin(3.1 * (Time - f.Start))) * dt;
            if (f.Out >= f.Length || Time - f.Start > 12) { _figure = null; return; }
            f.Body.Stand(Walking(f.Body.Look.Scale, f.At + f.Way * f.Out, f.Yaw, f.Out));
            return;
        }
        // out slowly; back when it was seen for a moment, or when nobody looks for long
        f.Back |= (f.Caught && Time - f.CaughtAt > 1.8) || Time - f.Start > 14;
        f.Out = f.Back ? f.Out - dt / 0.7 : Math.Min(1, f.Out + dt / 1.3);
        if (f.Out <= 0 && f.Back) { _figure = null; return; }
        double k = MathUtil.Clamp(f.Out, 0, 1);
        f.Body.Stand(Leaning(f.Body.Look.Scale, f.At, f.Way, f.Yaw, k * k * (3 - 2 * k), f.Low));
    }

    private List<int> RemainsPassed()
    {
        var l = new List<int>();
        for (int i = 0; i < _remains.Length; i++) if (_passed.ContainsKey(i)) l.Add(i);
        return l;
    }

    /// <summary>Those that are not there any more.</summary>
    private List<int> RemainsGone()
    {
        var l = new List<int>();
        for (int i = 0; i < _remains.Length; i++) if (_remains[i].Gone) l.Add(i);
        return l;
    }
}
