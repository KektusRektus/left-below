using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Robots.Locomotion;

/// <summary>What a unit clambers with. Everything in the body frame, from the centre of the body.</summary>
public sealed record ClamberShape
{
    /// <summary>How far the middle of the body is from what it holds on to [m], half its length and width [m].</summary>
    public required double Stand { get; init; }
    public required double HalfLength { get; init; }
    public required double HalfWidth { get; init; }
    /// <summary>Hips, where the feet rest (as seen from above), and which feet step together.</summary>
    public required IReadOnlyList<Vec3> Hips { get; init; }
    public required IReadOnlyList<Vec2> Homes { get; init; }
    public required IReadOnlyList<int> Groups { get; init; }
    /// <summary>Longest leg [m].</summary>
    public required double Reach { get; init; }
    /// <summary>The highest thing it gets over [m], and how fast it goes on it [m/s].</summary>
    public required double MostRise { get; init; }
    public required double Speed { get; init; }
    /// <summary>It holds on to walls (hooks and suction in its feet): it goes up any wall and stays there.</summary>
    public bool Walls { get; init; }
}

/// <summary>
/// Clambering: hand over hand (foot over foot) up the face of an obstacle, over its edge and on; with feet that hold on to
/// walls, up those and about on them. The body keeps to the surface: rays all round it find what is there, it turns its belly to
/// it and holds its distance, and the feet step from hold to hold, half of them always holding. What the holds can carry
/// is limited: a blow tears it off, and then it falls like anything else.
/// </summary>
public sealed class Clamber
{
    private const double G = 9.81;
    /// <summary>It looks round every so many seconds.</summary>
    private const double LookEvery = 0.01;
    /// <summary>So far off where it should be, it has been torn off [m].</summary>
    private const double Torn = 0.09;
    /// <summary>Most acceleration the holds give the body [m/s²].</summary>
    private const double Grip = 30;
    /// <summary>It does not go upside down: no further over than this (the up of the surface).</summary>
    private const double Overhang = -0.25;

    private readonly ITerrain _t;
    private readonly ClamberShape _s;
    private readonly Vec3[] _feet, _from, _to;
    private readonly double[] _swing;
    private Vec3 _p, _u, _f, _n;
    private double _ground, _lookT, _calm, _start, _rise, _clear, _far, _time;
    private bool _walls;

    public Clamber(ITerrain terrain, ClamberShape shape)
    {
        _t = terrain;
        _s = shape;
        int n = shape.Hips.Count;
        (_feet, _from, _to, _swing) = (new Vec3[n], new Vec3[n], new Vec3[n], new double[n]);
    }

    public bool Active { get; private set; }
    /// <summary>It has hold of a wall (or of the face of an obstacle), not of the ground.</summary>
    public bool OnWall => Active && _u.Z < 0.7;
    public int Steps { get; private set; }
    public IReadOnlyList<Vec3> Feet => _feet;
    public bool Holds(int i) => _swing[i] < 0;

    /// <summary>Starts if there is something to clamber up right ahead: a face, not a slope, no higher than it gets over, with room on
    /// top of it. <paramref name="ground"/> is where it stands now.</summary>
    public bool Begin(Vec3 position, Quat attitude, double ground, IReadOnlyList<Vec3> feet)
    {
        if (Active) return true;
        Mat3 r = Mat3.FromQuat(attitude);
        if (r.M22 < 0.8) return false;
        var f = new Vec3(r.M00, r.M10, 0).Normalized();
        double look = _s.HalfLength + 0.8 * _s.Stand;
        RayHit? face = null;
        Vec3 at = default;
        foreach (double z in new[] { ground + 0.35 * _s.Stand, ground + 0.7 * _s.Stand, position.Z })
        {
            var o = new Vec3(position.X, position.Y, z);
            if (_t.RayFirm(o, f, look) is not { } hit || Math.Abs(hit.Normal.Z) > 0.5) continue;
            face = hit;
            at = o + f * hit.T;
            break;
        }
        if (face is not { } h) return Brink(position, r, f, ground, feet, look);
        var n = new Vec3(h.Normal.X, h.Normal.Y, 0).Normalized();
        if (-Vec3.Dot(n, f) < 0.5) return false; // (too much from the side)
        Vec3 on = at - n * 0.05;
        double top = _t.TopAt(on.X, on.Y, position.Z + _s.MostRise + 0.3);
        bool over = top - ground <= _s.MostRise && top > ground + 0.2 * _s.Stand;
        if (over)
        {
            // (room for it on top)
            var up = new Vec3(on.X, on.Y, top + 0.01);
            over = _t.RayFirm(up, Vec3.UnitZ, 1.4 * _s.Stand) is null;
        }
        if (!over && !_s.Walls) return false;
        _walls = !over;
        Take(position, r, ground, over ? top - ground : double.PositiveInfinity, feet);
        return true;
    }

    /// <summary>Nothing to go up ahead, but an edge to go down over, no deeper than it can (with feet for walls: any).</summary>
    private bool Brink(Vec3 position, Mat3 r, Vec3 f, double ground, IReadOnlyList<Vec3> feet, double look)
    {
        Vec3 o = position + f * look;
        double deep = _s.MostRise + 0.1;
        double drop = _t.RayFirm(new Vec3(o.X, o.Y, position.Z), -Vec3.UnitZ, position.Z - ground + deep) is { } h ? position.Z - h.T - ground : double.NegativeInfinity;
        if (drop > -0.5 * _s.Stand || drop < -_s.MostRise && !_s.Walls) return false;
        _walls = drop < -_s.MostRise;
        Take(position, r, ground, _walls ? double.PositiveInfinity : -drop, feet);
        return true;
    }

    private void Take(Vec3 position, Mat3 r, double ground, double rise, IReadOnlyList<Vec3> feet)
    {
        (_p, _u, _f, _n) = (position, new Vec3(r.M02, r.M12, r.M22), new Vec3(r.M00, r.M10, r.M20), Vec3.UnitZ);
        (_ground, _start, _rise) = (_s.Stand, ground, rise);
        (_lookT, _calm, _far) = (0, 0, 0);
        _clear = 1;
        for (int i = 0; i < _feet.Length; i++) { _feet[i] = feet[i]; _swing[i] = -1; }
        Active = true;
    }

    public void Stop() => Active = false;

    /// <summary>One step of <paramref name="dt"/>: moves the body it is given. False: it is no longer clambering (it stands again, or it
    /// was torn off: <paramref name="torn"/>).</summary>
    /// <param name="want">Where to, in the body frame [m/s].</param>
    /// <param name="held">The operator still wants it to climb. Let go of, it goes on over the top or back down, whichever is
    /// nearer (on a wall it can hold on to, it stays).</param>
    public bool Step(double dt, Vec2 want, double turn, bool held, ref Vec3 position, ref Vec3 velocity, ref Quat attitude, ref Vec3 spin, out bool torn)
    {
        torn = false;
        if (!Active) return false;
        _time += dt;
        if (!held && !_walls && !_s.Walls)
        {
            want = new Vec2(Math.Abs(position.Z - _s.Stand - _start) > 0.4 * _rise ? _s.Speed : -_s.Speed, 0);
            turn = 0;
            // (all four on the level: here it stops)
            if (_u.Z > 0.97 && Even()) want = new Vec2(0, 0);
        }
        else if (!_walls && !_s.Walls) (want, turn) = (new Vec2(want.X, 0), 0); // (over an obstacle: straight)
        double l = want.Length;
        if (l > _s.Speed) want *= _s.Speed / l;
        // it waits for its feet
        int holding = 0;
        foreach (double s in _swing) if (s < 0) holding++;
        if (holding * 2 < _swing.Length) want *= 0.3;
        if ((_lookT -= dt) <= 0) { _lookT = LookEvery; Look(want); }
        if (want.X > 0) want = new Vec2(want.X * _clear, want.Y);

        Vec3 left = Vec3.Cross(_u, _f);
        Vec3 v = _f * want.X + left * want.Y;
        // keep the distance
        v += _u * MathUtil.Clamp((_s.Stand - _ground) * 9, -0.35, 0.35);
        _p += v * dt;
        _far += want.Length * dt;
        // the belly to the surface
        double most = (0.6 + 9 * want.Length) * dt;
        Vec3 axis = Vec3.Cross(_u, _n);
        double angle = Math.Atan2(axis.Length, Vec3.Dot(_u, _n));
        if (angle > 1e-6 && axis.Length > 1e-9)
        {
            Mat3 q = Mat3.FromQuat(Quat.FromAxisAngle(axis.Normalized(), Math.Min(angle, most)));
            (_u, _f) = ((q * _u).Normalized(), q * _f);
        }
        if (turn != 0) _f = Mat3.FromQuat(Quat.FromAxisAngle(_u, turn * dt)) * _f;
        _f = (_f - _u * Vec3.Dot(_f, _u)).Normalized();
        Feet3(want, dt);

        // the holds pull the body to where it should be
        Vec3 off = _p - position;
        if (off.Length > Torn)
        {
            Active = false;
            torn = true;
            return false;
        }
        Vec3 a = off * 400 + (v - velocity) * 36;
        if (a.Length > Grip) a *= Grip / a.Length;
        velocity += a * dt;
        position += velocity * dt;
        Quat aim = Facing(_f, _u), e = aim * attitude.Conjugate();
        Vec3 err = new Vec3(e.X, e.Y, e.Z) * (e.W < 0 ? -2 : 2);
        spin = Mat3.FromQuat(attitude).TransposeMultiply(err * 14);
        attitude = attitude.Integrate(spin, dt);

        // on level ground again, and nothing before it that it wants to climb
        _calm = _u.Z > 0.97 && _far > 0.04 && Math.Abs(_s.Stand - _ground) < 0.03 && (!held || _clear >= 1) && Level() ? _calm + dt : 0;
        if (_calm < (held ? 0.35 : 0.1)) return true;
        Active = false;
        return false;
    }

    /// <summary>All its feet hold on to the ground it stands over, none to an edge or a face behind it.</summary>
    private bool Level()
    {
        for (int i = 0; i < _feet.Length; i++)
            if (_swing[i] >= 0 || Math.Abs(Vec3.Dot(_p - _feet[i], _u) - _s.Stand) > 0.25 * _s.Stand) return false;
        return true;
    }

    private bool Even()
    {
        for (int i = 0; i < _feet.Length; i++)
            if (Math.Abs(Vec3.Dot(_p - Hold(i, new Vec2(0, 0)), _u) - _s.Stand) > 0.2 * _s.Stand) return false;
        return true;
    }

    /// <summary>What is round it: which way the surface faces, how far it is, and whether something bars the way.</summary>
    private void Look(Vec2 want)
    {
        Vec3 left = Vec3.Cross(_u, _f), sum = Vec3.Zero;
        double far = 2.1 * _s.Stand, depth = 0, weight = 0;
        double lead = want.X < 0 ? -1 : 1;
        void Hit(Vec3 o, Vec3 d, double reach, double share, bool under)
        {
            if (_t.RayFirm(o, d, reach) is not { } h) return;
            double w = share * (1 - 0.8 * h.T / reach);
            Vec3 n = h.Normal;
            if (n.Z < Overhang && n.Z < _u.Z) return; // (it does not go up onto a ceiling)
            sum += n * w;
            if (!under) return;
            Vec3 at = o + d * h.T;
            depth += Vec3.Dot(_p - at, _u) * w;
            weight += w;
        }
        foreach (double deg in Fan)
        {
            double s = Math.Sin(deg * MathUtil.Deg), c = Math.Cos(deg * MathUtil.Deg);
            bool under = Math.Abs(deg) < 40;
            // (what lies the way it goes counts for more)
            Hit(_p, _f * (s * lead) - _u * c, far, deg > 40 ? 1.5 : 1, under);
            if (deg == 0) continue;
            Hit(_p, left * s - _u * c, far, 0.5, under);
        }
        // past an edge: the face beyond it, looked back at
        Edge(_f * lead, want.X != 0 ? 2.2 : 1);
        if (want.Y != 0) Edge(left * Math.Sign(want.Y), 1.5);
        void Edge(Vec3 way, double share)
        {
            Vec3 o = _p + way * (0.75 * _s.HalfLength);
            double down = 1.45 * _s.Stand;
            if (_t.RayFirm(_p, way, 0.75 * _s.HalfLength) is not null || _t.RayFirm(o, -_u, down) is not null) return;
            Hit(o - _u * down, -way, _s.HalfLength * 1.6, share, false);
        }
        if (sum.Length > 1e-6) _n = sum.Normalized();
        _ground = weight > 0 ? depth / weight : _s.Stand * 1.3;
        // (its nose does not go into what is before it: it waits until it has turned up along it)
        _clear = 1;
        foreach (double h in new[] { 0.0, 0.45 })
            if (_t.RayFirm(_p + _u * (h * _s.Stand), _f, _s.HalfLength + 0.10) is { } b)
                _clear = Math.Min(_clear, MathUtil.Clamp((b.T - _s.HalfLength * 0.8) / 0.06, 0, 0.99));
    }

    private static readonly double[] Fan = { -70, -45, -20, 0, 20, 45, 70, 92 };

    /// <summary>The feet: each keeps its hold until the body has gone on too far from it, then its group steps to the next.</summary>
    private void Feet3(Vec2 want, double dt)
    {
        const double swing = 0.16;
        Vec3 left = Vec3.Cross(_u, _f);
        int stepping = -1;
        for (int i = 0; i < _feet.Length; i++) if (_swing[i] >= 0) stepping = _s.Groups[i];
        double worst = 0.045;
        int next = -1;
        for (int i = 0; i < _feet.Length; i++)
        {
            Vec3 at = Hold(i, want);
            if (_swing[i] >= 0)
            {
                _swing[i] += dt / swing;
                _to[i] = at;
                double k = Math.Min(1, _swing[i]), e = k * k * (3 - 2 * k);
                _feet[i] = _from[i] + (_to[i] - _from[i]) * e + _u * (0.045 * 4 * k * (1 - k));
                if (k < 1) continue;
                _swing[i] = -1;
                Steps++;
                continue;
            }
            double off = (Hold(i, new Vec2(0, 0)) - _feet[i]).Length;
            Vec3 hip = _p + _f * _s.Hips[i].X + left * _s.Hips[i].Y + _u * _s.Hips[i].Z;
            if ((_feet[i] - hip).Length > 0.97 * _s.Reach) off += 0.1;
            if (off > worst) { worst = off; next = _s.Groups[i]; }
        }
        if (stepping >= 0 || next < 0) return;
        for (int i = 0; i < _feet.Length; i++)
            if (_s.Groups[i] == next) { _swing[i] = 0; _from[i] = _feet[i]; }
    }

    /// <summary>Where foot <paramref name="i"/> finds a hold: on the surface under its place, or on what is beside or before it.</summary>
    private Vec3 Hold(int i, Vec2 want)
    {
        Vec3 left = Vec3.Cross(_u, _f), hip = _p + _f * _s.Hips[i].X + left * _s.Hips[i].Y + _u * _s.Hips[i].Z;
        Vec2 h = _s.Homes[i] + want * 0.14;
        Vec3 rest = _p + _f * h.X + left * h.Y - _u * _s.Stand;
        double reach = 0.96 * _s.Reach;
        // straight from the hip to its place, and on; then more and more under the body
        for (double k = 1; k > -0.1; k -= 0.25)
        {
            Vec3 aim = rest - _u * (0.4 * _s.Stand) + (_p - _u * (1.5 * _s.Stand) - rest) * (1 - k);
            Vec3 d = aim - hip;
            if (d.Length < 1e-6) continue;
            d = d.Normalized();
            if (_t.RayFirm(hip, d, reach) is { } hit) return hip + d * hit.T;
        }
        return hip + (rest - hip) * Math.Min(1, reach / Math.Max(1e-6, (rest - hip).Length));
    }

    /// <summary>The attitude with that forward and that up.</summary>
    internal static Quat Facing(Vec3 f, Vec3 u)
    {
        Vec3 l = Vec3.Cross(u, f);
        double t = f.X + l.Y + u.Z;
        if (t > 0)
        {
            double s = 2 * Math.Sqrt(1 + t);
            return new Quat(0.25 * s, (l.Z - u.Y) / s, (u.X - f.Z) / s, (f.Y - l.X) / s).Normalized();
        }
        if (f.X > l.Y && f.X > u.Z)
        {
            double s = 2 * Math.Sqrt(1 + f.X - l.Y - u.Z);
            return new Quat((l.Z - u.Y) / s, 0.25 * s, (l.X + f.Y) / s, (u.X + f.Z) / s).Normalized();
        }
        if (l.Y > u.Z)
        {
            double s = 2 * Math.Sqrt(1 + l.Y - f.X - u.Z);
            return new Quat((u.X - f.Z) / s, (l.X + f.Y) / s, 0.25 * s, (u.Y + l.Z) / s).Normalized();
        }
        double w = 2 * Math.Sqrt(1 + u.Z - f.X - l.Y);
        return new Quat((f.Y - l.X) / w, (u.X + f.Z) / w, (u.Y + l.Z) / w, 0.25 * w).Normalized();
    }
}
