using System;
using System.Collections.Generic;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim;

/// <summary>
/// The ceiling does not hold for ever: now and then a piece of it comes down, or a length of air duct. Seldom by itself, much
/// more often after something exploded or after long shooting. It cracks a moment before. What lies under it is hit, what came
/// down stays, and no way is ever closed by it.
/// </summary>
public sealed partial class World
{
    /// <summary>By itself about once in so long [s], and how much more often per unit of shaking [1/s].</summary>
    public const double FallEvery = 540, FallPerShake = 0.02;
    /// <summary>The shaking a blast of size 1 leaves, a shot, and how fast it fades [s].</summary>
    public const double ShakeOfBlast = 1.5, ShakeOfShot = 0.05, ShakeFades = 40;
    /// <summary>Under so much of it one is hit [m].</summary>
    public const double FallReach = 0.42;
    private const int MostFalls = 10;
    /// <summary>Not this near to where units come in and go out [m].</summary>
    private const double KeepClear = 2.5;

    private Rng? _fallRng;
    private double _fallClock, _shake;
    private Vec3? _shookAt;
    private int _fellNow;
    private readonly List<Fall> _falls = new();
    private readonly List<(Vec2 At, int Duct, double When)> _loose = new();
    private IReadOnlyList<Vec3> _under = Array.Empty<Vec3>();

    /// <summary>What came down here, this run and before.</summary>
    public IReadOnlyList<Fall> Falls => _falls;
    /// <summary>How much the place has been shaken lately.</summary>
    public double Shaken => _shake;

    /// <param name="keepOff">Where nothing may come down: what a job is about, what has to be reached.</param>
    public void AddFalls(Rng rng, IReadOnlyList<Vec3> keepOff) => (_fallRng, _under, _fallClock) = (rng, keepOff, Time);

    private void Shake(Vec3 at, double much)
    {
        _shake = Math.Min(4, _shake + much);
        if (much > 0.3 || _shookAt is null) _shookAt = at;
    }

    private void StepFalls()
    {
        if (_fallRng is not { } rng || Time - _fallClock < 0.1) return;
        double dt = Time - _fallClock;
        _fallClock = Time;
        for (int i = _loose.Count - 1; i >= 0; i--)
        {
            if (Time < _loose[i].When) continue;
            var (at, duct, _) = _loose[i];
            _loose.RemoveAt(i);
            Drop(at, duct, rng);
        }
        _shake *= Math.Exp(-dt / ShakeFades);
        if (_shake < 0.02) (_shake, _shookAt) = (0, null);
        if (_site is null || Hushed || _fellNow + _loose.Count >= MostFalls || rng.NextDouble() > dt * (1 / FallEvery + FallPerShake * _shake)) return;
        Loosen(rng);
    }

    /// <summary>Something up there gives way: near what shook it, else near somebody, now and then right over them.</summary>
    /// <returns>False when there is no place for it.</returns>
    public bool Loosen(Rng rng)
    {
        _reached = -1;
        var here = new List<IRobot>();
        foreach (IRobot r in _units) if (!_derelicts.Contains(r)) here.Add(r);
        if (here.Count == 0 || _site is not { } level) return false;
        IRobot by = here[(int)(rng.NextDouble() * here.Count)];
        bool over = rng.NextDouble() < 0.2;
        for (int tries = 0; tries < 40; tries++)
        {
            double a = rng.NextDouble() * Math.Tau, far = over && tries < 4 ? 0.25 * rng.NextDouble() : 0.8 + 5 * rng.NextDouble();
            Vec3 from = _shookAt is { } s && !over && rng.NextDouble() < 0.7 ? s : by.Position;
            var at = new Vec2(from.X + far * Math.Cos(a), from.Y + far * Math.Sin(a));
            if (!Droppable(level, at, 0.6)) continue;
            int duct = DuctOver(at);
            if (duct >= 0 && rng.NextDouble() < 0.6)
            {
                Vec3 c = _ground!.Prims[duct].Center;
                if (Droppable(level, new Vec2(c.X, c.Y), 0.7)) at = new Vec2(c.X, c.Y); else duct = -1;
            }
            else duct = -1;
            double warned = 0.9 + 1.4 * rng.NextDouble();
            _loose.Add((at, duct, Time + warned));
            _shake = Math.Max(0, _shake - 0.7);
            Report(new WorldEvent(Time, "crack", new Vec3(at.X, at.Y, BunkerGenerator.WallHeight - 0.1)));
            return true;
        }
        return false;
    }

    /// <summary>Open floor away from what matters, where a heap leaves a way round to everything.</summary>
    private bool Droppable(BunkerLevel level, Vec2 at, double wide)
    {
        int n = level.OpenN, i = (int)((at.X - level.Terrain.Origin) / level.OpenCell), j = (int)((at.Y - level.Terrain.Origin) / level.OpenCell);
        if (i < 2 || j < 2 || i >= n - 2 || j >= n - 2 || !level.Open[j * n + i] || level.Furnished(j * n + i)) return false;
        if ((at - level.Spawn).Length < KeepClear || (at - level.Base).Length < KeepClear) return false;
        if (level.Lift is { } lift && (at - lift).Length < KeepClear) return false;
        bool Near(Vec3 p, double r) => MathUtil.Hypot(p.X - at.X, p.Y - at.Y) < r;
        foreach (Vec3 p in _under) if (Near(p, 1.3)) return false;
        foreach (DoorState d in _doors) if (Near(d.Door.At, 1.2)) return false;
        foreach (Fall f in _falls) if (MathUtil.Hypot(f.X - at.X, f.Y - at.Y) < 1.1) return false;
        for (int k = 0; k < _salvage.Count; k++) if (!_taken[k] && Near(_salvage[k].At, 0.8)) return false;
        foreach (Dropped d in _put) if (!d.Gone && Near(d.At, 0.8)) return false;
        foreach (Radio.RadioLink l in _links) foreach (Vec3 r in l.Relays) if (Near(r, 0.6)) return false;
        // what a unit cannot get over is there for good: everything else has to be in reach still
        int reach = (int)Math.Ceiling(wide / level.OpenCell);
        var shut = new HashSet<int>();
        for (int y = -reach; y <= reach; y++)
            for (int x = -reach; x <= reach; x++)
                if (MathUtil.Hypot(x, y) * level.OpenCell <= wide && i + x >= 0 && i + x < n && j + y >= 0 && j + y < n && level.Open[(j + y) * n + i + x]) shut.Add((j + y) * n + i + x);
        int free = 0;
        foreach (int c in shut) if (!level.Furnished(c)) free++;
        if (_reached < 0) _reached = Reached(level, null);
        return Reached(level, shut) >= _reached - free;
    }

    /// <summary>How many squares can be walked to from the way in.</summary>
    /// <param name="shut">These are no longer open.</param>
    private static int Reached(BunkerLevel level, HashSet<int>? shut)
    {
        int n = level.OpenN;
        double g = level.OpenCell, o = level.Terrain.Origin;
        int start = (int)((level.Spawn.Y - o) / g) * n + (int)((level.Spawn.X - o) / g);
        var seen = new bool[n * n];
        var q = new Queue<int>();
        q.Enqueue(start);
        seen[start] = true;
        int c = 0;
        while (q.Count > 0)
        {
            int k = q.Dequeue();
            c++;
            foreach (int m in new[] { k - 1, k + 1, k - n, k + n })
                if (m >= 0 && m < seen.Length && !seen[m] && level.Open[m] && !level.Furnished(m) && shut?.Contains(m) != true) { seen[m] = true; q.Enqueue(m); }
        }
        return c;
    }

    /// <summary>A length of duct that still hangs up there (its first solid; -1: none).</summary>
    private int DuctOver(Vec2 at)
    {
        int best = -1;
        double bd = 1.6;
        for (int i = 0; i + 1 < _ground!.Prims.Count; i++)
        {
            Prim p = _ground.Prims[i];
            if (p.Kind != "duct" || p.Bounds.Z0 < 1.6 || _ground.Prims[i + 1] is not { Kind: "duct" } rim || (rim.Center - p.Center).Length > 1e-6) continue;
            double d = MathUtil.Hypot(p.Center.X - at.X, p.Center.Y - at.Y);
            if (d < bd) (best, bd) = (i, d);
        }
        return best;
    }

    /// <summary>Down it comes.</summary>
    private void Drop(Vec2 at, int duct, Rng rng)
    {
        double half = FallReach;
        if (duct >= 0)
        {
            Aabb b = _ground!.Prims[duct].Bounds;
            half = 0.5 * Math.Max(b.X1 - b.X0, b.Y1 - b.Y0);
        }
        var spared = new List<Vec3>();
        foreach (IRobot r in _units)
        {
            double d = MathUtil.Hypot(r.Position.X - at.X, r.Position.Y - at.Y), body = Girth(r);
            if (d > half + body + 0.35) continue;
            spared.Add(new Vec3(r.Position.X, r.Position.Y, body + 0.04));
            bool hit = duct < 0 ? d < half + 0.5 * body : Under(_ground!.Prims[duct], r.Position, 0.6 * body);
            if (!hit) continue;
            // (the closer to the middle, the bigger what one gets on top)
            double hard = (duct < 0 ? 0.34 : 0.22) * (1.15 - 0.5 * Math.Min(1, d / (half + body))) * (0.75 + 0.5 * rng.NextDouble());
            Vec3 away = new Vec3(r.Position.X - at.X + 0.01, r.Position.Y - at.Y, 0).Normalized();
            r.Kick(new Vec3(0.9 * away.X, 0.9 * away.Y, -0.8), new Vec3(-away.Y * 2.2, away.X * 2.2, 0.5));
            r.Hurt(hard * (r is WalkerRobot w ? w.Params.Chassis.BlastShare : 1));
            r.Camera?.Rush();
        }
        // one that a duct came down on lies beside it: lumps find their place, a duct does not
        if (duct >= 0 && spared.Count > 0) duct = Beside(duct, spared) ?? -1;
        foreach (Creatures.Thing th in _things)
            if (!th.Dead && MathUtil.Hypot(th.Position.X - at.X, th.Position.Y - at.Y) < half + th.Girth) { th.Hurt(160, Time); spared.Add(th.Position with { Z = th.Girth }); }
        Vec3 c = duct >= 0 ? _ground!.Prims[duct].Center : new Vec3(at.X, at.Y, 0);
        Lay(new Fall(Math.Round(c.X + _beside.X, 3), Math.Round(c.Y + _beside.Y, 3), duct, (int)(rng.NextDouble() * 1e6)) { Spared = spared });
        _beside = new Vec2(0, 0);
        _fellNow++;
        var there = new Vec3(at.X, at.Y, 0.2);
        Report(new WorldEvent(Time, duct >= 0 ? "duct_fall" : "ceiling_fall", there));
        Noise(there, 22);
        foreach (Levels.Remains b in _remains) if (!b.Gone && MathUtil.Hypot(b.Middle.X - at.X, b.Middle.Y - at.Y) < half + b.Reach) { b.LookAround(_ground!, 0.5); for (int i = 0; i < Levels.Remains.Count; i++) b.Jolt(i, new Vec3(0, 0, 0.5)); b.TouchedAt = Time; }
    }

    private Vec2 _beside;
    private int _reached;

    private static double Girth(IRobot r) => r is WalkerRobot w ? 0.5 * MathUtil.Hypot(w.Params.Chassis.BodySize.X, w.Params.Chassis.BodySize.Y) : 0.09;

    private static bool Under(Prim duct, Vec3 p, double more)
    {
        Vec3 l = duct.Rotation.TransposeMultiply(new Vec3(p.X - duct.Center.X, p.Y - duct.Center.Y, 0));
        return Math.Abs(l.X) < duct.HalfExtents.X + more && Math.Abs(l.Y) < duct.HalfExtents.Y + more;
    }

    /// <summary>Pushes a falling duct to the side of whoever is under it.</summary>
    /// <returns>Null: there is no room for it.</returns>
    private int? Beside(int duct, List<Vec3> spared)
    {
        Prim p = _ground!.Prims[duct];
        Vec3 side = p.Rotation * Vec3.UnitY;
        foreach (double s in new[] { 0, 0.25, -0.25, 0.45, -0.45, 0.65, -0.65 })
        {
            bool free = true;
            foreach (Vec3 u in spared) free &= !Under(p, new Vec3(u.X - side.X * s, u.Y - side.Y * s, 0), u.Z);
            for (double x = -1; x <= 1 && free; x += 0.5)
            {
                Vec3 q = p.Center + side * s + p.Rotation * new Vec3(x * p.HalfExtents.X, 0, 0);
                free = _ground.TopAt(q.X, q.Y) is var top && (top < 0.12 || top > 1.6);
            }
            if (!free) continue;
            _beside = new Vec2(side.X * s, side.Y * s);
            return duct;
        }
        return null;
    }

    /// <summary>What came down lies there from now on.</summary>
    private void Lay(Fall f)
    {
        _falls.Add(f);
        Terrain ter = _ground!;
        if (f.Duct >= 0 && f.Duct + 1 < ter.Prims.Count && ter.Prims[f.Duct] is { Kind: "duct" } d)
        {
            double floor = ter.Height(f.X, f.Y);
            var c = new Vec3(f.X, f.Y, floor + d.HalfExtents.Z + 0.02);
            ter.MovePrim(f.Duct, c);
            ter.MovePrim(f.Duct + 1, c);
        }
        else
        {
            bool Clear(double x, double y, double r)
            {
                foreach (Vec3 s in f.Spared) if (MathUtil.Hypot(x - s.X, y - s.Y) < s.Z + r) return false;
                return ter.TopAt(x, y) is < 0.15 or > 1.6 && Walkable(x, y);
            }
            Rubble.Heap(ter, new Rng(f.Seed), new Vec2(f.X, f.Y), 0.4, 0, 11, 0.36, Rubble.Stuff.Concrete, Clear);
        }
        _site?.Changed();
    }

    private bool Walkable(double x, double y)
    {
        if (_site is not { } l) return true;
        int i = (int)((x - l.Terrain.Origin) / l.OpenCell), j = (int)((y - l.Terrain.Origin) / l.OpenCell);
        return i >= 0 && j >= 0 && i < l.OpenN && j < l.OpenN && l.Open[j * l.OpenN + i];
    }

    private void Recall(IReadOnlyList<Fall> falls)
    {
        foreach (Fall f in falls) if (!_falls.Exists(o => o.X == f.X && o.Y == f.Y && o.Seed == f.Seed)) Lay(f);
    }
}
