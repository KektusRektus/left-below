using System;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Sensors;

namespace LeftBelow.Sim.Firmware;

/// <summary>What a unit makes of the ground ahead of it from what its own sensors have seen.</summary>
/// <param name="Seen">How far ahead it has seen the ground, without a gap or a wall in it [m].</param>
/// <param name="Lump">The highest thing on the ground within the next steps [m].</param>
/// <param name="End">So far ahead it knows of a wall or a hole [m] (infinite: of none).</param>
/// <param name="Hole">What ends there is the ground: a hole or a brink (else a wall).</param>
public readonly record struct GroundAhead(double Seen, double Lump, double End = double.PositiveInfinity, bool Hole = false);

/// <summary>
/// A unit's memory of the ground round it: a grid of heights a few metres wide, filled with the points of its own dToF and
/// lidar where its own filter says it was when it measured them. Every cell keeps a running mean and forgets after
/// <see cref="Keeps"/> s. It goes along with the unit (a cell far off is overwritten by one near by). Works on board, from
/// the unit's own measurements only.
/// A ray says something about the way it went too: where it passed, the ground is lower. So a brink is known although what lies
/// behind it is in its shadow.
/// </summary>
public sealed class GroundMemory
{
    public const double Cell = 0.06, Keeps = 20;
    /// <summary>A brink, and what the feet felt, does not go away: that it keeps longer [s].</summary>
    public const double KeepsFelt = 120;
    private const int N = 128;
    /// <summary>What is this much higher than the ground before it is no lump but a wall [m]; a stretch longer than this
    /// without a point on it has not been seen [m]; it looks this far [m].</summary>
    private const double Wall = 0.25, Gap = 0.4, Far = 4;

    private readonly float[] _height = new float[N * N];
    private readonly double[] _seen = new double[N * N];
    private readonly (int X, int Y)[] _of = new (int, int)[N * N];
    // the same grid for what the feet felt there
    private readonly float[] _felt = new float[N * N];
    private readonly double[] _feltAt = new double[N * N];
    private readonly (int X, int Y)[] _feltOf = new (int, int)[N * N];
    // and for how low a ray went over a cell that no point came from
    private readonly float[] _under = new float[N * N];
    private readonly double[] _underAt = new double[N * N];
    private readonly byte[] _underBy = new byte[N * N];
    private readonly (int X, int Y)[] _underOf = new (int, int)[N * N];
    // how many rays went through what it remembers there since it was seen last
    private readonly byte[] _through = new byte[N * N];
    /// <summary>So much lower a ray has to go through it to speak against it [m].</summary>
    private const double Gone = 0.06;
    // where the estimate's frame lies in the memory's own: a correction of the map moves the unit, not the ground round it
    private double _cos = 1, _sin;
    private Vec3 _shift;

    public GroundMemory() => Clear();

    public void Clear()
    {
        Array.Fill(_seen, double.NegativeInfinity);
        Array.Fill(_feltAt, double.NegativeInfinity);
        Array.Fill(_underAt, double.NegativeInfinity);
        (_cos, _sin, _shift) = (1, 0, Vec3.Zero);
    }

    private Vec3 Own(Vec3 p) => new(_cos * p.X - _sin * p.Y + _shift.X, _sin * p.X + _cos * p.Y + _shift.Y, p.Z + _shift.Z);

    /// <summary>The unit was told that it is elsewhere than it thought: what it remembers goes along with it.</summary>
    public void Moved(Vec3 was, double wasYaw, Vec3 now, double nowYaw)
    {
        // own(now) has to be where own(was) was, turned by as much
        Vec3 at = Own(was);
        double turn = Math.Atan2(_sin, _cos) + wasYaw - nowYaw;
        (_cos, _sin) = (Math.Cos(turn), Math.Sin(turn));
        _shift = Vec3.Zero;
        _shift = at - Own(now);
    }

    /// <summary>A foot stood there: that is where the ground is, whatever was seen.</summary>
    public void Felt(Vec3 p, double time)
    {
        p = Own(p);
        int x = (int)Math.Floor(p.X / Cell), y = (int)Math.Floor(p.Y / Cell), k = Index(x, y);
        (_felt[k], _feltAt[k], _feltOf[k]) = ((float)p.Z, time, (x, y));
    }

    /// <summary>The height a foot found there [m] (null: none has been there lately).</summary>
    public double? Touch(double x, double y, double time)
    {
        Vec3 p = Own(new Vec3(x, y, 0));
        int i = (int)Math.Floor(p.X / Cell), j = (int)Math.Floor(p.Y / Cell), k = Index(i, j);
        return _feltOf[k] == (i, j) && time - _feltAt[k] < KeepsFelt ? _felt[k] - _shift.Z : null;
    }

    /// <summary>A measured point, in the frame of the unit's own estimate.</summary>
    public void Add(Vec3 p, double time)
    {
        p = Own(p);
        int x = (int)Math.Floor(p.X / Cell), y = (int)Math.Floor(p.Y / Cell), k = Index(x, y);
        // (much higher or lower than what was there: that is something else now, or the edge of something)
        bool again = _of[k] == (x, y) && time - _seen[k] < Keeps && Math.Abs(p.Z - _height[k]) < Wall;
        _height[k] = again ? (float)(_height[k] + 0.35 * (p.Z - _height[k])) : (float)p.Z;
        _seen[k] = time;
        _of[k] = (x, y);
        _through[k] = 0;
    }

    /// <summary>A ray from <paramref name="from"/> got as far as <paramref name="to"/> with nothing in its way.</summary>
    private void Pass(Vec3 from, Vec3 to, double time)
    {
        (from, to) = (Own(from), Own(to));
        double dx = to.X - from.X, dy = to.Y - from.Y, dz = to.Z - from.Z, flat = MathUtil.Hypot(dx, dy);
        if (dz >= 0 || flat < 2 * Cell) return;
        for (double s = 1.5 * Cell; s < flat - 0.5 * Cell; s += Cell)
        {
            double k = s / flat, z = from.Z + dz * (s - 0.5 * Cell) / flat;
            int x = (int)Math.Floor((from.X + dx * k) / Cell), y = (int)Math.Floor((from.Y + dy * k) / Cell), i = Index(x, y);
            if (_underOf[i] != (x, y) || time - _underAt[i] > KeepsFelt) (_underOf[i], _under[i], _underBy[i]) = ((x, y), (float)z, 1);
            else if (z < _under[i] + 0.03)
            {
                // (one ray gone wrong makes no hole)
                _under[i] = (float)Math.Max(z, _underBy[i] < 2 ? z : _under[i] - 0.05);
                if (_underBy[i] < 255) _underBy[i]++;
            }
            _underAt[i] = time;
            // (what stood there is gone when rays go through it: it was cut away, pushed aside, or it was a leg of somebody. A few, since
            // one that goes along a wall crosses a cell of it as well)
            bool seen = _of[i] == (x, y) && _height[i] > z + Gone, felt = _feltOf[i] == (x, y) && _felt[i] > z + Gone;
            if ((seen || felt) && ++_through[i] >= 4)
            {
                if (seen) _seen[i] = double.NegativeInfinity;
                if (felt) _feltAt[i] = double.NegativeInfinity;
                _through[i] = 0;
            }
        }
    }

    /// <summary>The ground there is lower than this [m], as rays went over it; null: none did, or a point came from there.</summary>
    public double? Below(double x, double y, double time)
    {
        Vec3 p = Own(new Vec3(x, y, 0));
        int i = (int)Math.Floor(p.X / Cell), j = (int)Math.Floor(p.Y / Cell), k = Index(i, j);
        if (_underOf[k] != (i, j) || _underBy[k] < 3 || time - _underAt[k] >= KeepsFelt || _of[k] == (i, j) && time - _seen[k] < Keeps) return null;
        return _under[k] - _shift.Z;
    }

    /// <summary>Concrete nearer than this always answers the dToF: where nothing came back there is nothing [m].</summary>
    private const double Void = 1.4;

    /// <summary>The points of a dToF frame. Those above <paramref name="top"/> are no ground.</summary>
    public void Add(TofFrame f, double top)
    {
        Mat3 r = Mat3.FromQuat(f.EstimatedAttitude);
        Vec3 from = f.EstimatedPosition + r * f.MountPosition;
        for (int k = 0; k < f.Zones * f.Zones; k++)
            Pass(from, from + r * TofGeometry.ZoneDirection(f.Zones, f.FieldOfView, f.Depression, k / f.Zones, k % f.Zones) * (f.Valid[k] == 0 ? Void : f.Ranges[k]), f.Time);
        foreach (TofPoint p in TofGeometry.Points(f, f.EstimatedPosition, f.EstimatedAttitude))
            if (p.Position.Z < top) Add(p.Position, f.Time);
    }

    /// <summary>The points of a lidar window, each from where the unit was when it was measured.</summary>
    public void Add(LidarPacket s, double top)
    {
        Mat3 r = Mat3.FromQuat(s.EstimatedAttitude);
        Vec3 from = s.EstimatedPosition + r * s.MountPosition, w = r * s.Gyro;
        for (int i = 0; i < s.Range.Length; i++)
        {
            Vec3 d = r * LidarGeometry.Direction(s.Head[i], s.Fast[i], s.Tilt);
            d -= Vec3.Cross(w, d) * s.Age[i];
            Vec3 lens = from - s.EstimatedVelocity * s.Age[i], p = lens + d * s.Range[i];
            Pass(lens, p, s.Time);
            if (p.Z < top) Add(p, s.Time);
        }
    }

    /// <summary>The height it remembers there [m] (null: it has not seen it, or long ago).</summary>
    public double? Height(double x, double y, double time)
    {
        Vec3 p = Own(new Vec3(x, y, 0));
        int i = (int)Math.Floor(p.X / Cell), j = (int)Math.Floor(p.Y / Cell), k = Index(i, j);
        return _of[k] == (i, j) && time - _seen[k] < Keeps ? _height[k] - _shift.Z : null;
    }

    /// <summary>Looks along <paramref name="yaw"/> from <paramref name="at"/>, where the ground is at <paramref name="level"/>,
    /// over a strip <paramref name="half"/> wide to both sides.</summary>
    /// <param name="start">So far ahead its sensors begin to see [m].</param>
    public GroundAhead Look(Vec2 at, double yaw, double level, double half, double start, double time)
    {
        var dir = new Vec2(Math.Cos(yaw), Math.Sin(yaw));
        var side = new Vec2(-dir.Y, dir.X);
        double seen = start, lump = 0, ground = level, brink = double.NaN;
        double last = 0, deep = 0;
        int lanes = Math.Max(1, (int)Math.Ceiling(half / Cell));
        for (double d = 0.1; d < Far; d += Cell)
        {
            double sum = 0, top = double.NegativeInfinity;
            int n = 0, past = 0;
            for (int l = -lanes; l <= lanes; l++)
            {
                Vec2 p = at + dir * d + side * (half * l / lanes);
                if (Height(p.X, p.Y, time) is not double z)
                {
                    // (the further off, the more a filter a little askew makes of it)
                    if (Below(p.X, p.Y, time) is not double under || under - ground > -0.08 - 0.05 * d) continue;
                    z = under;
                    past++;
                }
                top = Math.Max(top, z);
                if (z - ground > Wall) return new(Math.Max(start, d - Cell), lump, d - Cell);
                sum += z;
                n++;
            }
            if (n == 0)
            {
                if (d - Math.Max(seen, deep) > Gap) break;
                continue;
            }
            // (a dip as short as a stride is no hole. Rays that go on down past an edge: right behind it they are not much lower yet, and behind
            // a lump they end on the floor soon)
            if (2 * past > n && sum / n - ground > -Hole)
            {
                if (double.IsNaN(brink)) brink = Math.Max(last, d - 0.5);
                deep = d;
                continue;
            }
            if (sum / n - ground > -Hole) brink = double.NaN;
            else
            {
                if (double.IsNaN(brink)) brink = Math.Max(last, d - 0.5);
                deep = d;
                if (d - brink > HoleLong) return new(Math.Max(start, brink), Math.Max(0, lump), brink, true);
                continue;
            }
            last = d;
            if (d < NextSteps) lump = Math.Max(lump, top - ground);
            // (a slope is followed, a lump is not)
            ground += MathUtil.Clamp(sum / n - ground, -0.4 * Cell, 0.4 * Cell);
            seen = Math.Max(seen, d);
        }
        return new(seen, Math.Max(0, lump));
    }

    /// <summary>Lower than this, and for longer than that, the ground is a hole and not a dip [m].</summary>
    private const double Hole = 0.15, HoleLong = 0.3;

    /// <summary>So far ahead the next steps go [m].</summary>
    private const double NextSteps = 0.75;

    private static int Index(int x, int y) => (x & (N - 1)) * N + (y & (N - 1));
}
