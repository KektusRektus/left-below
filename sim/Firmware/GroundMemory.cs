using System;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Sensors;

namespace LeftBelow.Sim.Firmware;

/// <summary>What a unit makes of the ground ahead of it from what its own sensors have seen.</summary>
/// <param name="Seen">How far ahead it has seen the ground, without a gap or a wall in it [m].</param>
/// <param name="Lump">The highest thing on the ground within the next steps [m].</param>
public readonly record struct GroundAhead(double Seen, double Lump);

/// <summary>
/// A unit's memory of the ground round it: a grid of heights a few metres wide, filled with the points of its own dToF and
/// lidar where its own filter says it was when it measured them. Every cell keeps a running mean and forgets after
/// <see cref="Keeps"/> s. It goes along with the unit (a cell far off is overwritten by one near by). Works on board, from
/// the unit's own measurements only.
/// </summary>
public sealed class GroundMemory
{
    public const double Cell = 0.06, Keeps = 20;
    private const int N = 128;
    /// <summary>What is this much higher than the ground before it is no lump but a wall [m]; a stretch longer than this
    /// without a point on it has not been seen [m]; it looks this far [m].</summary>
    private const double Wall = 0.25, Gap = 0.4, Far = 4;

    private readonly float[] _height = new float[N * N];
    private readonly double[] _seen = new double[N * N];
    private readonly (int X, int Y)[] _of = new (int, int)[N * N];

    public GroundMemory() => Clear();

    public void Clear() => Array.Fill(_seen, double.NegativeInfinity);

    /// <summary>A measured point, in the frame of the unit's own estimate.</summary>
    public void Add(Vec3 p, double time)
    {
        int x = (int)Math.Floor(p.X / Cell), y = (int)Math.Floor(p.Y / Cell), k = Index(x, y);
        // (much higher or lower than what was there: that is something else now, or the edge of something)
        bool again = _of[k] == (x, y) && time - _seen[k] < Keeps && Math.Abs(p.Z - _height[k]) < Wall;
        _height[k] = again ? (float)(_height[k] + 0.35 * (p.Z - _height[k])) : (float)p.Z;
        _seen[k] = time;
        _of[k] = (x, y);
    }

    /// <summary>The points of a dToF frame. Those above <paramref name="top"/> are no ground.</summary>
    public void Add(TofFrame f, double top)
    {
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
            Vec3 p = from - s.EstimatedVelocity * s.Age[i] + d * s.Range[i];
            if (p.Z < top) Add(p, s.Time);
        }
    }

    /// <summary>The height it remembers there [m] (null: it has not seen it, or long ago).</summary>
    public double? Height(double x, double y, double time)
    {
        int i = (int)Math.Floor(x / Cell), j = (int)Math.Floor(y / Cell), k = Index(i, j);
        return _of[k] == (i, j) && time - _seen[k] < Keeps ? _height[k] : null;
    }

    /// <summary>Looks along <paramref name="yaw"/> from <paramref name="at"/>, where the ground is at <paramref name="level"/>,
    /// over a strip <paramref name="half"/> wide to both sides.</summary>
    /// <param name="start">So far ahead its sensors begin to see [m].</param>
    public GroundAhead Look(Vec2 at, double yaw, double level, double half, double start, double time)
    {
        var dir = new Vec2(Math.Cos(yaw), Math.Sin(yaw));
        var side = new Vec2(-dir.Y, dir.X);
        double seen = start, lump = 0, ground = level;
        int lanes = Math.Max(1, (int)Math.Ceiling(half / Cell));
        for (double d = 0.1; d < Far; d += Cell)
        {
            double sum = 0, top = double.NegativeInfinity;
            int n = 0;
            for (int l = -lanes; l <= lanes; l++)
            {
                Vec2 p = at + dir * d + side * (half * l / lanes);
                if (Height(p.X, p.Y, time) is not double z) continue;
                top = Math.Max(top, z);
                if (z - ground > Wall) return new(Math.Max(start, d - Cell), lump);
                sum += z;
                n++;
            }
            if (n == 0)
            {
                if (d - seen > Gap) break;
                continue;
            }
            if (d < NextSteps) lump = Math.Max(lump, top - ground);
            // (a slope is followed, a lump is not)
            ground += MathUtil.Clamp(sum / n - ground, -0.4 * Cell, 0.4 * Cell);
            seen = Math.Max(seen, d);
        }
        return new(seen, Math.Max(0, lump));
    }

    /// <summary>So far ahead the next steps go [m].</summary>
    private const double NextSteps = 0.75;

    private static int Index(int x, int y) => (x & (N - 1)) * N + (y & (N - 1));
}
