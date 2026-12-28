using System;
using System.Collections.Generic;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Sensors;

namespace LeftBelow.Sim;

/// <summary>
/// Data that should not be there. It is rare, and it has rules the operator can find out and is never told:
/// a call sign that belongs to nobody is where the nearest creature is; a still nobody took was taken by what stands
/// there; and between two visits a passage can be walled up, never the only way to anything.
/// Each of the first two comes once on a floor at most, and only when it is far from quiet there.
/// </summary>
public sealed partial class World
{
    public const double StrayFrom = 45, StrayTime = 26, StrayPeriod = 2, StillFrom = 50, StillRange = 10;
    private Rng? _hauntRng;
    private double _hauntDue, _strayUntil = -1, _strayDue, _nextStray, _nextStill;
    private bool _strayed, _pictured;
    private CameraSensor? _eye;
    private (IRobot Unit, Vec3 At, Quat Look, double Taken)? _still;
    private int _number;

    /// <param name="number">The call sign after the last of the team's.</param>
    public void AddHaunt(Rng rng, int number)
    {
        _hauntRng = rng;
        _number = number;
        _nextStray = 90 + 240 * rng.NextDouble();
        _nextStill = 120 + 240 * rng.NextDouble();
        _strayed = rng.NextDouble() < 0.35; // (then it does not come at all)
        _pictured = rng.NextDouble() < 0.15;
    }

    private void StepHaunt()
    {
        if (_hauntRng is null || Unrest is not { } u) return;
        if (_still is { } s && _eye!.Continue(Time) is { } done)
        {
            _still = null;
            s.Unit.Radio?.Push(new CameraPacket
            {
                Time = s.Taken, Sequence = 0, ThumbWidth = CameraStill.ThumbWidth, ThumbHeight = CameraStill.ThumbHeight, Thumb = done.Thumb,
                TilesX = done.TilesX, TilesY = done.TilesY, Labels = done.Labels, Confidence = done.Confidence, Gain = done.Gain, Led = false, BlurPx = done.BlurPx,
                HorizontalFov = _eye.Params.HorizontalFov, Readout = _eye.Params.Readout, AtApex = false, MountPosition = Vec3.Zero, Depression = 0,
                EstimatedPosition = s.At, EstimatedAttitude = s.Look, Gyro = Vec3.Zero, ResetCount = 0, AppliedCorrection = null, Detections = done.Detections,
            });
        }
        if (Time < _hauntDue || Hushed) return;
        _hauntDue = Time + 0.5;
        if (!_strayed && Time > _nextStray && u.Level > StrayFrom && Near(null) is not null)
        {
            _strayed = true;
            _strayUntil = Time + StrayTime;
        }
        if (Time < _strayUntil && Time >= _strayDue && Near(null) is { } n)
        {
            _strayDue = Time + StrayPeriod;
            double d = (n.Thing.Position - n.Unit.Position).Length;
            // everybody hears it who hears anything
            foreach (IRobot r in _units) if (r.Radio is { } radio && !_derelicts.Contains(r)) radio.Push(new StrayPacket { Time = Time, Number = _number, At = n.Thing.Position with { Z = 0.2 }, Rssi = -48 - 22 * Math.Log10(1 + d) });
        }
        if (_pictured || _still is not null || Time < _nextStill || u.Level < StillFrom || Near(StillRange) is not { } by) return;
        _pictured = true;
        // from where it stands, at the unit
        Vec3 from = by.Thing.Position with { Z = by.Thing.Position.Z + (by.Thing.Breed.Mind == Mind.Ambush ? 0 : 0.35 * by.Thing.Breed.Height) }, to = by.Unit.Position - from;
        double flat = MathUtil.Hypot(to.X, to.Y);
        from += new Vec3(to.X / flat, to.Y / flat, 0) * (by.Thing.Girth + 0.06);
        to = by.Unit.Position - from;
        // (what light there is comes from nowhere)
        _eye = Eye(new CameraSensor(new CameraParams { Led = CameraLed.On, LedK = 2.2, HorizontalFov = Math.Clamp(1.6 / flat, 24 * MathUtil.Deg, 62 * MathUtil.Deg), Tilt = Math.Atan2(to.Z, MathUtil.Hypot(to.X, to.Y)) },
            new TofParams { Depression = 0, Position = Vec3.Zero }, new UnitSight(this) { Detailed = true }, new Rng(8111 + _number)), by.Unit);
        Quat look = Quat.FromAxisAngle(Vec3.UnitZ, Math.Atan2(to.Y, to.X));
        _still = (by.Unit, from, look, Time);
        _eye.Begin(Time, new TofPose(from, look, Vec3.Zero, Vec3.Zero), false, 0.3);
    }

    /// <summary>The creature nearest to a unit that has a radio; within <paramref name="sight"/> metres and in clear view when that is given.</summary>
    private (Thing Thing, IRobot Unit)? Near(double? sight)
    {
        (Thing, IRobot)? best = null;
        double bd = sight ?? double.MaxValue;
        foreach (IRobot r in _units)
        {
            if (_derelicts.Contains(r) || r.Radio is null or { Down: true }) continue;
            foreach (Thing th in _things)
            {
                if (th.Dead || th.State == ThingState.Duct || (sight is not null && th.Breed.Mind is Mind.Swarm or Mind.Guard)) continue;
                Vec3 to = r.Position - th.Position;
                double d = to.Length;
                if (d >= bd || (sight is not null && (d < 1.2 || !th.Sees(r.Position)))) continue;
                bd = d;
                best = (th, r);
            }
        }
        return best;
    }

    /// <summary>
    /// Walls up a passage that is not the only way to anything: every place that could be reached still can be.
    /// </summary>
    /// <returns>Where, or null when the floor has no passage that can be spared.</returns>
    public Vec3? WallUp(BunkerLevel level, Rng rng, IReadOnlyList<Vec3> keepOff)
    {
        int n = level.OpenN;
        double g = level.OpenCell, o = level.Terrain.Origin;
        int start = (int)((level.Spawn.Y - o) / g) * n + (int)((level.Spawn.X - o) / g);
        int Count(HashSet<int>? shut)
        {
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
        int all = Count(null);
        for (int tries = 0; tries < 400; tries++)
        {
            int i = 2 + (int)(rng.NextDouble() * (n - 4)), j = 2 + (int)(rng.NextDouble() * (n - 4));
            bool alongX = rng.NextDouble() < 0.5; // the wall's own direction
            int step = alongX ? 1 : n, across = alongX ? n : 1, k = j * n + i;
            if (!level.Open[k]) continue;
            int a = k, b = k;
            while (level.Open[a - step] && k - a < 8 * step) a -= step;
            while (level.Open[b + step] && b - k < 8 * step) b += step;
            int wide = (b - a) / step + 1;
            if (wide is < 3 or > 8 || level.Open[a - step] || level.Open[b + step]) continue;
            // a passage, not a room: as wide for a stretch on both sides
            bool passage = true;
            var shut = new HashSet<int>();
            for (int s = -3; s <= 3 && passage; s++)
            {
                int row = a + s * across;
                passage = row - step >= 0 && row + wide * step < n * n && !level.Open[row - step] && !level.Open[row + wide * step];
                for (int w = 0; w < wide && passage; w++) passage = level.Open[row + w * step] && !level.Furnished(row + w * step);
            }
            if (!passage) continue;
            for (int w = 0; w < wide; w++) shut.Add(a + w * step);
            Vec3 at = new(o + ((a % n) + (b % n) + 1) * g / 2, o + ((a / n) + (b / n) + 1) * g / 2, 1.2);
            bool free = true;
            foreach (Vec3 p in keepOff) free &= MathUtil.Hypot(p.X - at.X, p.Y - at.Y) > 3;
            foreach (Thing th in _things) free &= MathUtil.Hypot(th.Position.X - at.X, th.Position.Y - at.Y) > 1;
            if (!free || Count(shut) != all - wide) continue;
            double long_ = wide * g + 0.1;
            level.Terrain.AddBox(at, alongX ? new Vec3(long_, g, 2.4) : new Vec3(g, long_, 2.4), Materials.Concrete, "wall");
            foreach (int c in shut) level.Open[c] = false;
            level.Changed();
            return at;
        }
        return null;
    }
}
