using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Missions;

/// <summary>The test lab: breakers of several kinds round the way in, and how well they were thrown.</summary>
public sealed partial class Mission
{
    /// <summary>One breaker of the lab. It can be opened again.</summary>
    /// <param name="Askew">How far its front is turned away from the way in [rad]: nobody parks quite straight.</param>
    public sealed record Station(string Name, LeverParams Lever, double Askew);

    public static readonly IReadOnlyList<Station> Stations = new Station[]
    {
        new("standard", new() { Latches = false }, 0),
        new("low, soft", new() { Latches = false, Height = 0.21, Spring = 0.4 }, 25 * MathUtil.Deg),
        new("high, stiff", new() { Latches = false, Height = 0.27, Spring = 0.9 }, -20 * MathUtil.Deg),
        new("askew, sluggish", new() { Latches = false, Drag = 0.14, Spring = 0.6 }, 50 * MathUtil.Deg),
    };

    /// <summary>The best of each: how long it took from when the arm was out [s], and how loud it was (0..1).</summary>
    public sealed record LabRecord(int Times, double Fastest, double Quietest);
    private LabRecord?[] _lab = Array.Empty<LabRecord?>();
    private double _threw;
    public LabRecord? RecordOf(int station) => _lab[station];

    private void SetUpLab(BunkerLevel level)
    {
        _lab = new LabRecord?[Stations.Count];
        bool[] walk = level.Walk();
        var taken = new List<Vec2>();
        foreach (Station s in Stations)
        {
            Vec2 at = Free(level, walk, taken) ?? FreeSpot(level, level.Spawn);
            taken.Add(at);
            // its front (its y) to where the units come in
            double yaw = Math.Atan2(level.Spawn.Y - at.Y, level.Spawn.X - at.X) - Math.PI / 2 + s.Askew;
            var foot = new Vec3(at.X, at.Y, _terrain.Height(at.X, at.Y));
            Switches.Add(new Switch(foot, s.Name, MissionProps.Breaker(_terrain, foot, yaw, s.Lever, turned: true)));
        }
    }

    /// <summary>The nearest free place to the way in, with room to drive round.</summary>
    private Vec2? Free(BunkerLevel level, bool[] walk, List<Vec2> taken)
    {
        for (double r = 1.7; r < 5; r += 0.25)
            for (int k = 0; k < 24; k++)
            {
                double a = k * Math.Tau / 24;
                var p = new Vec2(level.Spawn.X + r * Math.Cos(a), level.Spawn.Y + r * Math.Sin(a));
                bool ok = (p - new Vec2(level.Base.X, level.Base.Y)).Length > 1.2 && Spot(level, p, 0.45, 0.1, walk) is not null;
                foreach (Vec2 t in taken) ok &= (t - p).Length > 1.9;
                // and nothing between it and them
                for (double d = 0; d < r - 0.4 && ok; d += 0.1) ok = !_terrain.SolidAt(new Vec3(level.Spawn.X + d * Math.Cos(a), level.Spawn.Y + d * Math.Sin(a), 0.2));
                if (ok) return p;
            }
        return null;
    }

    /// <summary>A hand has thrown one.</summary>
    /// <param name="since">When that arm was out.</param>
    /// <returns>Whether it was quicker than ever before.</returns>
    internal bool Thrown(Switch s, bool on, double loud, double time, double since)
    {
        int i = Switches.IndexOf(s);
        double took = time - Math.Max(since, _threw);
        _threw = time;
        if (Kind != JobKind.Lab || !on) return false;
        bool best = _lab[i] is { } was && took < was.Fastest - 0.05;
        _lab[i] = _lab[i] is { } b ? new(b.Times + 1, Math.Min(b.Fastest, took), Math.Min(b.Quietest, loud)) : new(1, took, loud);
        return best;
    }

    private List<Objective> JudgeLab()
    {
        var l = new List<Objective>();
        for (int i = 0; i < Switches.Count; i++)
            l.Add(new Objective($"Breaker {i + 1}: {Stations[i].Name}", Switches[i].On, Switches[i].On ? 1 : 0,
                _lab[i] is { } b ? $"{b.Fastest:F1} s · noise {b.Quietest * 100:F0} %" : "open"));
        return l;
    }
}
