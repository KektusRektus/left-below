using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Work;

/// <summary>Something that moves by itself and that nothing which falls gets into: a unit. It pushes no harder than this [N].</summary>
internal sealed record Mover(Placed Solid, Vec3 Speed, double Force, Action<Body, double> Hit);

/// <summary>
/// What was cut loose falls, goes over, knocks against things and comes to rest: rigid bodies of convex pieces, their contacts solved a
/// few times over in every step. What lies still costs nothing until something moves it.
/// </summary>
internal sealed class Tumble
{
    public const double G = 9.81;
    private const double Gap = 0.004, Slop = 0.0015, Rub = 0.5, Slips = 0.08, Bounce = 0.12, Wakes = 0.30, Slow = 0.05, SlowTurn = 0.12, Rests = 0.35;
    private const int Rounds = 14;

    private sealed class Touching
    {
        public required Body A;
        /// <summary>What it is on, and the same if that can move too.</summary>
        public Body? On, B;
        public Mover? M;
        /// <summary>The way out, for A.</summary>
        public Vec3 Way, At, Ra, Rb, T1, T2, Drift;
        public double Deep, Kn, K1, K2, Jn, J1, J2, Aim, Most, Came;
    }

    private readonly Terrain _t;
    private readonly List<Body> _all = new();
    private readonly List<Touching> _on = new();
    private readonly List<(Vec3 At, Vec3 Way, double Deep)> _found = new();
    private readonly List<int> _near = new();

    public Tumble(Terrain t) => _t = t;

    /// <summary>Everything that was cut, whether it moves or not.</summary>
    public IReadOnlyList<Body> All => _all;
    public void Add(Body b) { if (!_all.Contains(b)) _all.Add(b); }
    public void Remove(Body b) => _all.Remove(b);
    public bool Moves { get { foreach (Body b in _all) if (!b.Still) return true; return false; } }

    /// <summary>What lies there gets to feel that something next to it has changed.</summary>
    public void Wake(Aabb where, double gap = 0.03)
    {
        foreach (Body b in _all) if (b.Still && !b.Fixed && Placed.Near(b.Bounds, where, gap)) Wake(b);
    }

    public static void Wake(Body b)
    {
        if (b.Fixed) return;
        (b.Still, b.Calm) = (false, 0);
    }

    /// <summary>One step.</summary>
    /// <param name="struck">Something hit something: which, where, how fast [m/s].</param>
    public void Step(double dt, IReadOnlyList<Mover> movers, Action<Body, Vec3, double> struck)
    {
        _on.Clear();
        foreach (Mover m in movers)
            if (m.Speed.Length > 0.01)
                foreach (Body b in _all)
                    if (b.Still && !b.Fixed && Placed.Near(b.Bounds, m.Solid.Bounds, 0) && Touches(b, m)) Wake(b);
        foreach (Body b in _all)
        {
            if (b.Still) continue;
            b.Speed += new Vec3(0, 0, -G * dt);
            b.Spin *= 1 - 0.6 * dt;
            if (b.Speed.Length is > 9 and var v) b.Speed *= 9 / v;
            if (b.Spin.Length is > 14 and var w) b.Spin *= 14 / w;
        }
        for (int i = 0; i < _all.Count; i++) if (!_all[i].Still) Meet(_all[i], i, movers);
        foreach (Touching c in _on) Ready(c, dt);
        for (int k = 0; k < Rounds; k++) foreach (Touching c in _on) Solve(c);
        foreach (Body b in _all) if (!b.Still) b.Go(dt);
        // what came of it
        foreach (Touching c in _on)
        {
            if (c.Jn <= 0) continue;
            if (c.On is { Still: true, Fixed: false } hit && c.Came > Wakes && hit.Mass < 12 * c.A.Mass) Wake(hit);
            if (c.M is { } m) m.Hit(c.A, c.Came);
            if (c.Came < 0.5) continue;
            struck(c.A, c.At, c.Came);
            if (c.On is { } b) struck(b, c.At, c.Came);
        }
        foreach (Body b in _all)
        {
            if (b.Still) continue;
            // (what goes on trembling for long is made to stop)
            b.Awake += dt;
            double ease = 1 + b.Awake * b.Awake / 4;
            b.Calm = b.Speed.Length < Slow * ease && b.Spin.Length < SlowTurn * ease * 1.5 ? b.Calm + dt : 0;
            b.Shaken = Math.Max(0, b.Shaken - dt);
            if (b.Calm < Rests) continue;
            (b.Still, b.Speed, b.Spin, b.Awake) = (true, Vec3.Zero, Vec3.Zero, 0);
        }
    }

    private static bool Touches(Body b, Mover m)
    {
        foreach (Placed s in b.Solids) if (Placed.Touch(s, m.Solid, 0)) return true;
        return false;
    }

    private void Meet(Body a, int index, IReadOnlyList<Mover> movers)
    {
        // the floor
        _found.Clear();
        foreach (Placed s in a.Solids)
        {
            if (s.Bounds.Z0 > 0.6) continue;
            void On(Vec3 p) { if (_t.Height(p.X, p.Y) + Gap - p.Z is > 0 and var deep) _found.Add((p, _t.Normal(p.X, p.Y), deep - Gap)); }
            foreach (Vec3 p in s.Points) On(p);
            foreach (Vec3 p in s.Of.Between) On(s.At + s.Turn * p);
        }
        Placed.Few(_found, 0, 8);
        foreach (var f in _found) Put(a, null, null, f.At, f.Way, Math.Min(f.Deep, 0.05));
        // what is built in
        Aabb o = a.Bounds;
        _near.Clear();
        _t.Near(new Aabb(o.X0 - Gap, o.Y0 - Gap, o.Z0 - Gap, o.X1 + Gap, o.Y1 + Gap, o.Z1 + Gap), _near);
        foreach (int i in _near)
        {
            Prim q = _t.Prims[i];
            if (q.Body is not null || q.Porous || q.Type == PrimType.Leaf || q.Kind is "thing" or "rubble" || Shard.Solid(q) is not { } solid) continue;
            foreach (Placed s in a.Solids) Between(a, null, null, solid, s);
        }
        // what else was cut (each two of them once)
        for (int k = 0; k < _all.Count; k++)
        {
            Body b = _all[k];
            if (k == index || k < index && !b.Still || !Placed.Near(a.Bounds, b.Bounds, Gap)) continue;
            foreach (Placed s in a.Solids)
                if (Placed.Near(s.Bounds, b.Bounds, Gap)) foreach (Placed q in b.Solids) Between(a, b, null, q, s);
        }
        foreach (Mover m in movers)
            if (Placed.Near(a.Bounds, m.Solid.Bounds, Gap)) foreach (Placed s in a.Solids) Between(a, null, m, m.Solid, s);
    }

    private void Between(Body a, Body? b, Mover? m, Placed other, Placed mine)
    {
        _found.Clear();
        Placed.Meet(other, mine, Gap, _found);
        foreach (var f in _found) Put(a, b, m, f.At, f.Way, f.Deep);
    }

    private void Put(Body a, Body? b, Mover? m, Vec3 at, Vec3 way, double deep) => _on.Add(new Touching { A = a, On = b, B = b is { Still: false } ? b : null, M = m, At = at, Way = way, Deep = deep, Drift = m?.Speed ?? Vec3.Zero });

    private static double Ease(Body b, Vec3 r, Vec3 n) => 1 / b.Mass + Vec3.Dot(Vec3.Cross(b.Light * Vec3.Cross(r, n), r), n);

    private static void Ready(Touching c, double dt)
    {
        Vec3 n = c.Way;
        c.Ra = c.At - c.A.Centre;
        if (c.B is { } b) c.Rb = c.At - b.Centre;
        c.T1 = (Math.Abs(n.X) < 0.7 ? Vec3.Cross(n, Vec3.UnitX) : Vec3.Cross(n, Vec3.UnitY)).Normalized();
        c.T2 = Vec3.Cross(n, c.T1);
        double K(Vec3 d) => 1 / (Ease(c.A, c.Ra, d) + (c.B is { } o ? Ease(o, c.Rb, d) : 0));
        (c.Kn, c.K1, c.K2) = (K(n), K(c.T1), K(c.T2));
        c.Came = -Vec3.Dot(Apart(c), n);
        // (apart they may come together; in each other they part, never fast)
        c.Aim = c.Deep < 0 ? c.Deep / dt : Math.Max(Math.Min(0.25, 0.15 / dt * Math.Max(0, c.Deep - Slop)), c.Came > 0.6 ? Bounce * c.Came : 0);
        c.Most = c.M is { } m ? m.Force * dt : double.PositiveInfinity;
    }

    private static Vec3 Apart(Touching c)
    {
        Vec3 v = c.A.Speed + Vec3.Cross(c.A.Spin, c.Ra) - c.Drift;
        return c.B is { } b ? v - b.Speed - Vec3.Cross(b.Spin, c.Rb) : v;
    }

    private static void Give(Touching c, Vec3 j)
    {
        c.A.Speed += j * (1 / c.A.Mass);
        c.A.Spin += c.A.Light * Vec3.Cross(c.Ra, j);
        if (c.B is not { } b) return;
        b.Speed -= j * (1 / b.Mass);
        b.Spin -= b.Light * Vec3.Cross(c.Rb, j);
    }

    private static void Solve(Touching c)
    {
        double was = c.Jn;
        c.Jn = Math.Clamp(was + (c.Aim - Vec3.Dot(Apart(c), c.Way)) * c.Kn, 0, c.Most);
        if (c.Jn != was) Give(c, c.Way * (c.Jn - was));
        Vec3 v = Apart(c);
        double most = (c.A.Shaken > 0 || c.B?.Shaken > 0 ? Slips : Rub) * c.Jn, a = c.J1, b = c.J2;
        double j1 = a - Vec3.Dot(v, c.T1) * c.K1, j2 = b - Vec3.Dot(v, c.T2) * c.K2, l = MathUtil.Hypot(j1, j2);
        if (l > most) (j1, j2) = (j1 * most / Math.Max(1e-12, l), j2 * most / Math.Max(1e-12, l));
        (c.J1, c.J2) = (j1, j2);
        if (j1 != a || j2 != b) Give(c, c.T1 * (j1 - a) + c.T2 * (j2 - b));
    }
}
