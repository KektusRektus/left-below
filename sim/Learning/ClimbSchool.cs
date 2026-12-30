using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Learning;

/// <summary>How a climb went, on average over the goes: its mark, the share of goes that ended with it standing on top, how long
/// it took [s] and in how many it fell.</summary>
public readonly record struct ClimbMarks(double Score, double Up, double Time, int Falls);

/// <summary>
/// Where the four-legged units learn to climb up on a block of one height: evolution over the numbers of <see cref="ClimbMoves"/>, the
/// climb itself done by the same physics as in the game. The school only finds moves that the legs' strength, reach and grip
/// allow; for a block that is too high there are none.
/// </summary>
public sealed class ClimbSchool
{
    public const int Goes = 8;
    private readonly Evolution _class;
    private readonly double[] _low, _high;
    private readonly Terrain _floor;

    /// <param name="high">Height of the block for the small walker [m] (for the heavy one: of its small model).</param>
    /// <param name="from">What to begin with (moves for another height do).</param>
    public ClimbSchool(QuadrupedParams body, double high, ClimbMoves from, int seed = 7, int size = 32, double spread = 0.08)
    {
        (Body, High) = (body with { MostRise = high }, high);
        (_low, _high) = Range(high);
        // (moves for a lower block: what is high up goes higher with it)
        double[] row = from.Row();
        for (int i = 0; i < ClimbMoves.Moves; i++) row[2 * ClimbMoves.Moves + i] += (high - from.High) * (i + 1) / ClimbMoves.Moves;
        _class = new Evolution(row.Select((v, i) => (v - _low[i]) / (_high[i] - _low[i])).ToArray(), seed, size, spread);
        _floor = Block(high);
    }

    public QuadrupedParams Body { get; }
    public double High { get; }
    public int Generation => _class.Generation;
    public double Spread => _class.Spread;
    public ClimbMoves Best => Made(_class.Best);
    public ClimbMoves Middle => Made(_class.Middle);

    private static (double[], double[]) Range(double high)
    {
        var (low, top) = (new List<double>(), new List<double>());
        void Add(double a, double b, int times = 1) { for (int i = 0; i < times; i++) { low.Add(a); top.Add(b); } }
        Add(0.15, 1.0, ClimbMoves.Moves);
        Add(-0.40, 0.25, ClimbMoves.Moves);
        Add(0.10, high + 0.27, ClimbMoves.Moves);
        Add(-0.5, 1.3, ClimbMoves.Moves);
        Add(0.02, 0.12);
        Add(0.08, 0.26);
        Add(0.02, 0.12);
        Add(-0.05, 0.08);
        return (low.ToArray(), top.ToArray());
    }

    private ClimbMoves Made(double[] x) => ClimbMoves.Of(High, x.Select((v, i) => _low[i] + (_high[i] - _low[i]) * MathUtil.Clamp(v, 0, 1)).ToArray());

    public static Terrain Block(double high)
    {
        var t = new Terrain(8, 0.05);
        t.AddAabb(0, -1.5, 0, 2, 1.5, high, Materials.Concrete, "block");
        t.BuildGrid();
        return t;
    }

    /// <summary>One go: it stands before the block, not quite straight and not quite in the middle, every other time with a load, and climbs.</summary>
    public static ClimbMarks Go(QuadrupedParams p, ITerrain floor, double high, int go, Action<Quadruped>? watch = null)
    {
        var r = new Rng(300 + go);
        if (go % 2 == 1) p = p with { BodyMass = 1.3 * p.BodyMass };
        var q = new Quadruped(p, floor, new TerrainFootholds(floor), new Vec2(-p.ClimbFrom + 0.012 - 0.035 * r.NextDouble(), 0.1 * (r.NextDouble() - 0.5)), 0.3 * (r.NextDouble() - 0.5));
        q.Run(0.2);
        (q.Input.RearUp, q.Input.Velocity) = (true, new Vec2(p.MaxSpeed, 0));
        double off = 0, most = 0, push = 0, upAt = 9, wild = 0;
        int n = 0;
        for (int i = 0; i < 9000; i++)
        {
            q.Step();
            watch?.Invoke(q);
            if (q.Clambering)
            {
                most = Math.Max(most, q.ClimbMove + 1);
                off += q.ClimbOff;
                n++;
                Vec3 w = q.AngularVelocity;
                wild += Math.Max(0, Vec3.Dot(w, w) - 2) + 4 * Math.Max(0, Vec3.Dot(q.Velocity, q.Velocity) - 0.25);
                foreach (QuadrupedLeg l in q.Legs) push += l.Force.Length / p.Strength;
            }
            if (q.ClimbsDone > 0 && upAt > 8) { upAt = q.Time; (q.Input.RearUp, q.Input.Velocity) = (false, default); }
            if (q.Fallen || q.ClimbsFailed > 0 || q.Time > upAt + 1) break;
            // (once up it has to stay calm)
            if (upAt < 9) wild += 2 * Vec3.Dot(q.AngularVelocity, q.AngularVelocity);
        }
        int feet = q.Legs.Count(l => l.Phase == LegPhase.Stance && l.Foot.Z > high - 0.02);
        bool up = q.ClimbsDone > 0 && !q.Fallen && feet == 4;
        double time = Math.Min(upAt, 9);
        return new(1.5 * most + feet + (up ? 8 - 0.3 * time : 0) - (q.Fallen ? 2 : 0) - 8 * off / Math.Max(n, 1) - 0.3 * push / Math.Max(n, 1) - Math.Min(0.6 * wild / Math.Max(n, 1), 6), up ? 1 : 0, time, q.Fallen ? 1 : 0);
    }

    /// <summary>The whole exam for one way to climb.</summary>
    public ClimbMarks Mark(ClimbMoves moves)
    {
        QuadrupedParams p = Body with { Climbs = new[] { moves } };
        ClimbMarks all = default;
        for (int k = 0; k < Goes; k++)
        {
            ClimbMarks m = Go(p, _floor, High, k);
            all = new(all.Score + m.Score / Goes, all.Up + m.Up / Goes, all.Time + m.Time / Goes, all.Falls + m.Falls);
        }
        return all;
    }

    /// <summary>One generation; returns the marks, the best first.</summary>
    public IReadOnlyList<ClimbMarks> Teach(int threads) => _class.Next(x =>
    {
        double outside = 0;
        foreach (double v in x) outside += Math.Pow(Math.Max(0, Math.Max(-v, v - 1)), 2);
        ClimbMarks m = Mark(Made(x));
        return m with { Score = m.Score - 20 * outside };
    }, m => m.Score, threads).Select(p => p.Marks).ToArray();
}
