using System;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Firmware;

/// <summary>
/// Footholds from what the unit knows by itself: what its depth sensors saw (<see cref="GroundMemory"/>), and what its feet
/// felt. A foot that stood somewhere knows better than any sensor. How far the two are apart tells how much the sight is worth
/// just now: a steady difference is taken off it, and one that keeps changing (smoke, stuff that moves, a filter gone astray)
/// means the feet feel their way. Where nothing is known, the ground goes on as the last feet found it.
/// </summary>
public sealed class FeltFootholds : IFootholds
{
    private readonly GroundMemory _memory;
    private readonly Func<(Vec3 At, double Yaw)> _body, _believed;
    private readonly Func<double> _time;
    private readonly double _size;
    private readonly Vec3[] _last = new Vec3[4];
    private double _off, _doubt, _cos = 1, _sin;
    private Vec3 _at, _own;
    private double _atTime = double.NaN;

    /// <param name="body">Where the body is, in the frame the feet are placed in; <paramref name="believed"/>: where its filter
    /// thinks it is, the frame of the memory.</param>
    /// <param name="size">What one metre of the asker is in the world (a unit computed at another size).</param>
    public FeltFootholds(GroundMemory memory, Func<(Vec3 At, double Yaw)> body, Func<(Vec3 At, double Yaw)> believed, Func<double> time, double size = 1) =>
        (_memory, _body, _believed, _time, _size) = (memory, body, believed, time, size);

    /// <summary>How little the sight has been worth lately: how far what was seen is from what the feet found [m].</summary>
    public double Doubt => _doubt;
    /// <summary>Seen this much too low on average [m].</summary>
    public double Off => _off;
    /// <summary>With more doubt than this the feet go by themselves [m].</summary>
    public const double Lost = 0.045;

    public bool BySight => true;

    /// <summary>It stands somewhere new, on these feet (world).</summary>
    public void StartOver(System.Collections.Generic.IReadOnlyList<Robots.Locomotion.FootState> feet)
    {
        (_off, _doubt) = (0, 0);
        _atTime = double.NaN;
        for (int i = 0; i < 4; i++) Touched(i, feet[i].World * (1 / _size));
    }

    /// <summary>From the frame of the feet (at the asker's size) into the memory's.</summary>
    private Vec3 In(double x, double y, double z)
    {
        double t = _time();
        if (t != _atTime)
        {
            _atTime = t;
            double yaw, own;
            ((_at, yaw), (_own, own)) = (_body(), _believed());
            (_cos, _sin) = (Math.Cos(own - yaw), Math.Sin(own - yaw));
        }
        double dx = x * _size - _at.X, dy = y * _size - _at.Y;
        return new Vec3(_own.X + _cos * dx - _sin * dy, _own.Y + _sin * dx + _cos * dy, _own.Z + z * _size - _at.Z);
    }

    private double Out(double z) => (z - _own.Z + _at.Z) / _size;

    /// <summary>The height there as far as it is known (null: not at all) [m, the asker's].</summary>
    public double? Known(double x, double y)
    {
        Vec3 p = In(x, y, 0);
        double t = _time();
        if (_memory.Touch(p.X, p.Y, t) is double f) return Out(f);
        return _doubt < Lost ? Sight(p, t) is double s ? Out(s + _off) : null : null;
    }

    private double? Sight(Vec3 p, double t)
    {
        if (_memory.Height(p.X, p.Y, t) is double h) return h;
        // (a gap of one cell between seen ones)
        double sum = 0;
        int n = 0;
        for (int k = 0; k < 4; k++)
        {
            double dx = k < 2 ? (k == 0 ? 1 : -1) * GroundMemory.Cell : 0, dy = k < 2 ? 0 : (k == 2 ? 1 : -1) * GroundMemory.Cell;
            if (_memory.Height(p.X + dx, p.Y + dy, t) is double z) { sum += z; n++; }
        }
        return n >= 2 ? sum / n : null;
    }

    /// <summary>The ground as the last feet found it, carried on: their mean height and as much of their slope as is likely.</summary>
    private double Plane(double x, double y)
    {
        Vec3 m = Vec3.Zero;
        foreach (Vec3 f in _last) m += f * 0.25;
        // least squares with a pull towards level: four feet on lumps are no slope
        double sxx = 0.01, sxy = 0, syy = 0.01, sxz = 0, syz = 0;
        foreach (Vec3 f in _last)
        {
            Vec3 d = f - m;
            sxx += d.X * d.X; sxy += d.X * d.Y; syy += d.Y * d.Y; sxz += d.X * d.Z; syz += d.Y * d.Z;
        }
        double det = sxx * syy - sxy * sxy, gx = (sxz * syy - syz * sxy) / det, gy = (syz * sxx - sxz * sxy) / det;
        Vec3 p = In(x, y, 0);
        double dx = p.X - m.X, dy = p.Y - m.Y, far = MathUtil.Hypot(dx, dy), k = far > 0.5 ? 0.5 / far : 1;
        return Out(m.Z + (gx * dx + gy * dy) * k);
    }

    private double Level(double x, double y) => Known(x, y) ?? Plane(x, y);

    /// <summary>Nothing is known to be there but that the ground is much lower: a brink, and the foot would step past it.</summary>
    private bool Gone(double x, double y, double z)
    {
        Vec3 p = In(x, y, 0);
        return _doubt < Lost && _memory.Touch(p.X, p.Y, _time()) is null && _memory.Below(p.X, p.Y, _time()) is double b && Out(b) < z - Deep / _size;
    }

    /// <summary>So much lower the ground has to be, or it could be what the filter is off [m].</summary>
    private const double Deep = 0.08;

    public Vec3? Choose(Vec2 wanted, Vec3 from)
    {
        double z = Level(wanted.X, wanted.Y);
        const double margin = TerrainFootholds.EdgeMargin;
        if (Gone(wanted.X, wanted.Y, z)) return null;
        for (int k = 0; k < 4; k++)
        {
            double x = wanted.X + (k == 0 ? margin : k == 1 ? -margin : 0), y = wanted.Y + (k == 2 ? margin : k == 3 ? -margin : 0);
            if (Known(x, y) is double e && Math.Abs(e - z) > 0.05 || Gone(x, y, z)) return null;
        }
        return new Vec3(wanted.X, wanted.Y, z);
    }

    /// <summary>Close to a wall the memory's cells hold the wall as well: what is not about level there is not believed.</summary>
    public Vec3? ChooseTight(Vec2 wanted, Vec3 from)
    {
        double z = Plane(wanted.X, wanted.Y);
        if (Known(wanted.X, wanted.Y) is double e && Math.Abs(e - z) < 0.03) z = e;
        return new Vec3(wanted.X, wanted.Y, z);
    }

    public Vec3? ChooseAny(Vec2 wanted, Vec3 from) => new Vec3(wanted.X, wanted.Y, Level(wanted.X, wanted.Y));

    public double Over(Vec2 at, double fromZ) => Level(at.X, at.Y);

    public Vec3? Normal(Vec3 at)
    {
        double d = GroundMemory.Cell / _size, z = at.Z;
        double gx = ((Known(at.X + d, at.Y) ?? z) - (Known(at.X - d, at.Y) ?? z)) / (2 * d), gy = ((Known(at.X, at.Y + d) ?? z) - (Known(at.X, at.Y - d) ?? z)) / (2 * d);
        return new Vec3(-gx, -gy, 1).Normalized();
    }

    public void Touched(int leg, Vec3 at)
    {
        Vec3 p = In(at.X, at.Y, at.Z);
        double t = _time();
        if (Sight(p, t) is double seen)
        {
            double miss = p.Z - seen - _off;
            _off = MathUtil.Clamp(_off + 0.1 * MathUtil.Clamp(miss, -0.05, 0.05), -0.05, 0.05);
            _doubt += 0.12 * (Math.Min(0.12, Math.Abs(miss)) - _doubt);
        }
        else _doubt *= 0.98; // (nothing to compare with: it gets another chance)
        _memory.Felt(p, t);
        _last[leg] = p;
    }

    public void Bumped(Vec3 at, Vec3 along)
    {
        // (just behind where it was hit it is at least that high)
        Vec3 p = In(at.X, at.Y, at.Z), q = In(at.X + along.X * 0.02, at.Y + along.Y * 0.02, at.Z);
        _memory.Felt(new Vec3(q.X, q.Y, p.Z + 0.025), _time());
    }

    public void Missed(Vec3 at)
    {
        // (a sole's width round it as well, or the next step goes right beside it; what a foot stood on stays)
        double t = _time();
        for (int i = -1; i <= 1; i++)
            for (int j = -1; j <= 1; j++)
            {
                Vec3 p = In(at.X, at.Y, at.Z - 0.3) + new Vec3(i * GroundMemory.Cell, j * GroundMemory.Cell, 0);
                if (i == 0 && j == 0 || _memory.Touch(p.X, p.Y, t) is null) _memory.Felt(p, t);
            }
    }
}
