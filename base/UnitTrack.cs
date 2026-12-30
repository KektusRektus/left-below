using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;

namespace LeftBelow.Base;

/// <summary>
/// Where a unit is now, between two packets: every packet says where the unit believed to be when it was made, and from the last
/// few of them follows how fast it goes and turns. So the picture of it runs on smoothly and is not late by a packet. Only from what
/// came over the radio. It looks ahead for a moment only: a unit that is not heard of any more goes back to where it was last.
/// </summary>
public sealed class UnitTrack
{
    /// <summary>Looks no further ahead than this [s].</summary>
    public const double Reach = 0.35;
    /// <summary>The way of the last so many seconds says how fast it goes.</summary>
    private const double Window = 0.22;

    private readonly List<(double Time, Vec3 P, Quat Q)> _last = new();
    private int _resets;

    /// <summary>The unit's own reckoning, without any correction [m/s, rad/s].</summary>
    public Vec2 Velocity { get; private set; }
    public double Turn { get; private set; }
    public double Time => _last.Count > 0 ? _last[^1].Time : double.NegativeInfinity;
    /// <summary>Its feet in the body frame by the newest packet that had them (null: none did).</summary>
    public Vec3[]? Feet { get; private set; }
    public byte FeetStance { get; private set; }
    /// <summary>Goes up with every pair of feet.</summary>
    public int Steps { get; private set; }

    internal void Add(double time, Vec3 at, Quat attitude, MapCorrection? applied, int resets, Vec3[]? feet = null, byte stance = 0)
    {
        if (_last.Count > 0 && resets != _resets) _last.Clear();
        _resets = resets;
        if (time <= Time) return; // (a still takes its time to get through)
        var (p, q) = Mapping.Matcher.Apply(Vec3.Zero, 0, at, attitude, applied);
        _last.Add((time, p, q));
        while (_last.Count > 2 && _last[1].Time < time - Window) _last.RemoveAt(0);
        double dt = time - _last[0].Time;
        if (dt > 0.02 && dt < 1)
        {
            Vec3 way = p - _last[0].P;
            Velocity = new Vec2(way.X / dt, way.Y / dt);
            double turned = 0;
            for (int i = 1; i < _last.Count; i++) turned += Mapping.Pose4.Wrap(_last[i].Q.Yaw - _last[i - 1].Q.Yaw);
            Turn = turned / dt;
        }
        else (Velocity, Turn) = (default, 0);
        if (feet is not null) (Feet, FeetStance, Steps) = (feet, stance, Steps + 1);
    }

    /// <summary>Where it is at <paramref name="time"/> in the unit's own reckoning; null before the first packet.</summary>
    public (Vec3 P, Quat Q)? At(double time)
    {
        if (_last.Count == 0) return null;
        var (t, p, q) = _last[^1];
        double ahead = Math.Max(0, time - t);
        if (ahead > Reach) ahead = Math.Max(0, 2 * Reach - ahead);
        return (new Vec3(p.X + Velocity.X * ahead, p.Y + Velocity.Y * ahead, p.Z), Quat.FromAxisAngle(Vec3.UnitZ, Turn * ahead) * q);
    }
}
