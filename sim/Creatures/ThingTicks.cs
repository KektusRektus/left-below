using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots;

namespace LeftBelow.Sim.Creatures;

/// <summary>The ticks: always the whole pack, along the walls and up them, through the ventilation where that is shorter or
/// where a shut door is in the way.</summary>
public sealed partial class Thing
{
    /// <summary>Open floor counts this many times as far as floor along a wall.</summary>
    public const int OpenFloor = 4;
    /// <summary>How fast they get through a duct [m/s], and how much shorter it must be than the walk.</summary>
    public const double DuctSpeed = 1.1, DuctWorth = 0.7;
    /// <summary>A grille this near is where they run from a light [m].</summary>
    public const double BoltRange = 5;
    /// <summary>Where a tick is kept while it is in a duct [m]: under the floor, where nothing looks.</summary>
    private const double Hidden = -6;

    private Vec2 _feet;
    private double _perch;

    /// <summary>In the ventilation, and whereabouts (for what can be heard of it).</summary>
    public Vec3? DuctAt { get; private set; }

    private void Swarm(double dt, double time, IRobot r, bool sees, double d)
    {
        Pack k = _pack!;
        var unit = new Vec2(r.Position.X, r.Position.Y);
        if (sees && !r.Airborne && d < 3.5) { k.Goal = unit; k.Until = time + 5; k.Hunting = true; k.Duct = null; }
        if (ReferenceEquals(k.Leader, this))
        {
            if (time > k.Until) k.Hunting = false;
            if (!k.Hunting && (k.Goal is not Vec2 g || Flat(new Vec3(g.X, g.Y, 0)) < 0.7)) k.Goal = RandomRoom();
            Choose(k, time);
        }
        if (k.Goal is not Vec2 to) return;
        if (k.Duct is not null) { State = ThingState.Hunt; ToVent(dt, k.Hunting ? SwarmRush : SwarmSpeed, k, time); return; }
        State = k.Hunting ? d < 1.5 ? ThingState.Attack : ThingState.Hunt : ThingState.Roam;
        if (d < Girth + 0.20 && r.Position.Z < 0.6 && r.Armed)
        {
            if (time - _hitAt < 1.4) return; // holds on and gnaws
            _hitAt = time;
            Strike(time, r, Math.Max(d, 0.05));
            return;
        }
        Walk(dt, (k.Hunting ? SwarmRush : SwarmSpeed) * (0.8 + 0.4 * _rng.NextDouble()), d < 1.2 && k.Hunting ? unit : to, away: false, time);
        Apart(k);
        Cling(dt, time);
    }

    private void Scatter(double time)
    {
        _fleeUntil = Math.Max(_fleeUntil, time + ScatterTime * (0.7 + 0.6 * _rng.NextDouble()));
        if (_pack is not { } k) return;
        k.Hunting = false;
        (k.Goal, k.Chosen) = (null, null);
        if (k.Duct is null) Bolt(k);
    }

    /// <summary>A grille near enough: the whole pack makes for it and comes out somewhere else.</summary>
    private void Bolt(Pack k)
    {
        Vent? near = null, other = null;
        double best = BoltRange;
        foreach (Vent v in _level.Vents)
            if (!v.Sealed && Flat(new Vec3(v.At.X, v.At.Y, 0)) is var d && d < best) (best, near) = (d, v);
        if (near is null) return;
        double far = -1;
        foreach (Vent v in _level.Vents)
        {
            double d = (v.At - near.At).Length * (0.6 + 0.8 * _rng.NextDouble());
            if (!v.Sealed && !ReferenceEquals(v, near) && d > far) (far, other) = (d, v);
        }
        if (other is null) return;
        k.Duct = (near, other);
        foreach (Thing m in k.Members) m._through = null;
    }

    /// <summary>Whether the way there is better through the ventilation; looked at when the goal has changed.</summary>
    private void Choose(Pack k, double time)
    {
        if (k.Duct is { } now)
        {
            // everybody through (or shut in the meantime)
            if (now.In.Sealed || now.Out.Sealed || k.Members.TrueForAll(m => m.Dead || m._through == now.Out)) k.Duct = null;
            return;
        }
        if (_level.Vents.Count < 2 || k.Goal is not Vec2 to || (k.Chosen is Vec2 c && (c - to).Length < 2)) return;
        k.Chosen = to;
        int[]? there = k.Way(this, to, time), from = k.Way(this, new Vec2(Here.X, Here.Y), time);
        int own = NearestFree(new Vec2(Here.X, Here.Y));
        if (there is null || from is null || own < 0) return;
        double g = _level.OpenCell, walk = there[own] < 0 ? double.PositiveInfinity : there[own] * g, best = DuctWorth * walk;
        foreach (Vent a in _level.Vents)
            foreach (Vent b in _level.Vents)
            {
                if (ReferenceEquals(a, b) || a.Sealed || b.Sealed) continue;
                int i = NearestFree(a.At), j = NearestFree(b.At);
                if (i < 0 || j < 0 || from[i] < 0 || there[j] < 0) continue;
                double way = (from[i] + there[j]) * g + (a.At - b.At).Length;
                if (way < best) { best = way; k.Duct = (a, b); }
            }
        if (k.Duct is not null) foreach (Thing m in k.Members) m._through = null;
    }

    /// <summary>The grille it came out of on the way the pack is on now.</summary>
    private Vent? _through;

    private void ToVent(double dt, double speed, Pack k, double time)
    {
        var (a, b) = k.Duct!.Value;
        if (_through == b) { Cling(dt, time); return; } // through already: waits for the others
        if (a.Sealed || b.Sealed) { k.Duct = null; return; }
        if ((new Vec2(Here.X, Here.Y) - a.At).Length < 0.28)
        {
            State = ThingState.Duct;
            _through = b;
            (_ductFrom, _ductTo) = (a, b);
            _ductSince = time;
            _ductUntil = time + (b.At - a.At).Length / DuctSpeed * (0.9 + 0.2 * _rng.NextDouble()) + 0.5;
            _fleeUntil = _stunUntil = -9;
            DuctAt = new Vec3(a.At.X, a.At.Y, 2.3);
            Did?.Invoke("vent", a.Middle);
            _terrain.MovePrim(_prim, new Vec3(a.At.X, a.At.Y, Hidden));
            return;
        }
        Walk(dt, speed * (0.8 + 0.4 * _rng.NextDouble()), a.At, away: false, time);
        Cling(dt, time);
    }

    private Vent? _ductFrom, _ductTo;
    private double _ductSince, _ductUntil;

    private void InDuct(double time)
    {
        Vec2 a = _ductFrom!.At, b = _ductTo!.At;
        double u = MathUtil.Clamp((time - _ductSince) / Math.Max(0.1, _ductUntil - _ductSince), 0, 1);
        DuctAt = new Vec3(a.X + (b.X - a.X) * u, a.Y + (b.Y - a.Y) * u, 2.3);
        if (time < _ductUntil) return;
        // shut meanwhile: back out where it went in
        Vec2 at = _ductTo.Sealed && !_ductFrom.Sealed ? a : b;
        State = ThingState.Roam;
        DuctAt = null;
        Did?.Invoke("vent", (at == b ? _ductTo : _ductFrom).Middle);
        _z = Tall / 2;
        _feet = at;
        _field = null;
        _terrain.MovePrim(_prim, new Vec3(at.X, at.Y, _z));
    }

    /// <summary>They do not sit on top of each other.</summary>
    private void Apart(Pack k)
    {
        double px = 0, py = 0;
        foreach (Thing m in k.Members)
        {
            if (ReferenceEquals(m, this) || m.Dead || m.State == ThingState.Duct) continue;
            double dx = _feet.X - m._feet.X, dy = _feet.Y - m._feet.Y, d = MathUtil.Hypot(dx, dy);
            if (d >= 0.16) continue;
            if (d < 1e-6) { double a = Math.Tau * _rng.NextDouble(); (dx, dy, d) = (Math.Cos(a), Math.Sin(a), 1); }
            px += dx / d * (0.16 - Math.Min(d, 0.16));
            py += dy / d * (0.16 - Math.Min(d, 0.16));
        }
        if (px != 0 || py != 0) MoveTo(new Vec2(_feet.X + 0.3 * px, _feet.Y + 0.3 * py));
    }

    /// <summary>Beside a wall it goes up it and runs along it at its own height; away from one it comes down.</summary>
    private void Cling(double dt, double time)
    {
        int cell = CellOf(_feet.X, _feet.Y);
        if (cell != _faceOf) (_faceOf, _face) = (cell, Face());
        Vec2? wall = State == ThingState.Attack ? null : _face is not (int side, double at) ? null : side < 2 ? new Vec2(at, _feet.Y) : new Vec2(_feet.X, at);
        double want = wall is null ? Tall / 2 : _perch;
        _z = _z < want ? Math.Min(want, _z + 0.6 * dt) : Math.Max(want, _z - (wall is null ? 2.0 : 0.6) * dt);
        Vec2 p = wall is Vec2 w && _z > Tall && !_terrain.Inside(new Vec3(w.X, w.Y, _z), q => q.Material != Materials.Unknown) ? w : _feet;
        _terrain.MovePrim(_prim, new Vec3(p.X, p.Y, _z));
    }

    private int _faceOf = -1;
    private (int Side, double At)? _face;

    /// <summary>What there is to climb beside it: which way, and where its own middle is once it hangs there.</summary>
    private (int, double)? Face()
    {
        (int, double)? found = null;
        double reach = 0.42;
        for (int s = 0; s < 4; s++)
        {
            double sign = s % 2 == 0 ? 1 : -1;
            for (double t = 0.02; t < reach; t += 0.02)
            {
                Vec3 p = s < 2 ? new Vec3(_feet.X + sign * t, _feet.Y, _perch) : new Vec3(_feet.X, _feet.Y + sign * t, _perch);
                if (!_terrain.Inside(p, q => q.Material != Materials.Unknown)) continue;
                reach = t;
                found = (s, (s < 2 ? _feet.X : _feet.Y) + sign * (t - 0.03));
            }
        }
        return found;
    }

    /// <summary>Distances as <see cref="Flow"/> gives them, but open floor is dear: the way there keeps to the walls.</summary>
    private int[]? AlongWalls(Vec2 target)
    {
        int n = _level.OpenN, start = NearestFree(target);
        if (start < 0) return null;
        var dist = new int[n * n];
        Array.Fill(dist, -1);
        // a ring of queues, one for each distance ahead
        var ring = new Queue<int>[OpenFloor + 1];
        for (int q = 0; q < ring.Length; q++) ring[q] = new Queue<int>();
        ring[0].Enqueue(start);
        int waiting = 1;
        ReadOnlySpan<(int A, int B)> nb = stackalloc (int, int)[] { (1, 0), (-1, 0), (0, 1), (0, -1) };
        for (int at = 0; waiting > 0; at++)
        {
            Queue<int> now = ring[at % ring.Length];
            while (now.Count > 0)
            {
                int k = now.Dequeue(), i = k % n, j = k / n;
                waiting--;
                if (dist[k] >= 0) continue;
                dist[k] = at;
                foreach (var (a, b) in nb)
                {
                    int ii = i + a, jj = j + b, kk = jj * n + ii;
                    if (ii < 0 || jj < 0 || ii >= n || jj >= n || dist[kk] >= 0 || !Free(kk)) continue;
                    ring[(at + (Walled(ii, jj) ? 1 : OpenFloor)) % ring.Length].Enqueue(kk);
                    waiting++;
                }
            }
        }
        return dist;
    }

    private bool Walled(int i, int j)
    {
        int n = _level.OpenN;
        return i < 1 || j < 1 || i >= n - 1 || j >= n - 1 || !_level.Open[j * n + i + 1] || !_level.Open[j * n + i - 1] || !_level.Open[(j + 1) * n + i] || !_level.Open[(j - 1) * n + i];
    }
}
