using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Sensors;
using LeftBelow.Sim.Work;

namespace LeftBelow.Sim;

/// <summary>What a saw and a hammer raise: concrete dust that comes out of the slit, drifts, spreads and settles. Cameras see it and do not
/// see through it. It is not kept: whoever comes back finds the air clear.</summary>
public sealed partial class World
{
    /// <summary>A ball of dust as it left: where, which way it goes [m/s], how big it is and how big it gets [m], how thick it is (0..1)
    /// and how long it hangs in the air [s].</summary>
    private readonly record struct Dust(Vec3 At, Vec3 Drift, double Small, double Big, double Thick, double Born, double Life);

    private const double DustEvery = 0.28;
    private const int MostDust = 44;
    private readonly List<Dust> _dust = new();
    private readonly Rng _dustRng = new(60493);
    private double _dustClock;

    /// <summary>How many balls of dust hang in the air.</summary>
    public int Dusty => _dust.Count;

    /// <summary>Wood and sheet metal make less of it than concrete.</summary>
    private const double OffFurniture = 0.45;

    private void StepDust()
    {
        if (Time - _dustClock < DustEvery) return;
        _dustClock = Time;
        _dust.RemoveAll(d => Time > d.Born + d.Life);
        foreach (WalkerRobot w in _walkers)
        {
            if (w.Hand is { Cutting: > 0.2, Tool: HandTool.Saw or HandTool.Hammer } h) Raise(h.CutAt, w.Position, (0.42 + 0.4 * h.Cutting) * (h.At?.Carving is null ? 1 : OffFurniture));
            else if (w.ArmJob is { At: { } at } j && j.ToolAt(Time) is HandTool.Saw or HandTool.Hammer && (Time - j.Started) % 7 < 5.5) Raise(at, w.Position, 0.6 * (j.Index >= 0 && j.Index < _works.Count && j.Task == ArmTask.Demolish && _works[j.Index].Carving is not null ? OffFurniture : 1));
        }
    }

    /// <summary>A blade throws it back at whoever holds it.</summary>
    private void Raise(Vec3 at, Vec3 toward, double thick)
    {
        Rng r = _dustRng;
        double R() => 2 * r.NextDouble() - 1;
        Vec3 way = ((toward - at) with { Z = 0 }).Normalized(), side = new(-way.Y, way.X, 0);
        Puff(new Dust(at + way * 0.03, way * (0.10 + 0.12 * r.NextDouble()) + side * (0.10 * R()) + new Vec3(0, 0, 0.03 + 0.05 * R()), 0.03, 0.26 + 0.14 * r.NextDouble(), thick, Time, 5 + 3 * r.NextDouble()));
    }

    /// <summary>Something heavy came down: a cloud that rolls out of there on all sides.</summary>
    /// <param name="wide">From so far around [m].</param>
    private void Billow(Vec3 at, double wide, int balls)
    {
        Rng r = _dustRng;
        for (int i = 0; i < balls; i++)
        {
            double a = Math.Tau * (i + r.NextDouble()) / balls, far = wide * (0.3 + 0.7 * r.NextDouble());
            var way = new Vec3(Math.Cos(a), Math.Sin(a), 0);
            Puff(new Dust(at + way * far + new Vec3(0, 0, 0.35 * r.NextDouble()), way * (0.10 + 0.22 * r.NextDouble()) + new Vec3(0, 0, 0.05 * r.NextDouble()), 0.16, 0.45 + 0.30 * r.NextDouble(), 0.85, Time, 7 + 5 * r.NextDouble()));
        }
    }

    private void Puff(Dust d)
    {
        if (_dust.Count >= MostDust) _dust.RemoveAt(0);
        _dust.Add(d);
    }

    /// <summary>The balls of dust as they hang in the air now: where, how big [m] and how thick (0..1).</summary>
    public IEnumerable<(Vec3 At, double Size, double Thick)> Airborne(double time)
    {
        foreach (Dust d in _dust)
        {
            double t = time - d.Born, k = t / d.Life;
            if (t < 0 || k >= 1) continue;
            // (it slows down in the air, and thins as it spreads)
            double gone = 1.6 * (1 - Math.Exp(-t / 1.6)), size = d.Small + (d.Big - d.Small) * Math.Sqrt(k), thick = d.Thick * (1 - k) * (0.35 + 0.65 * Math.Exp(-t / 2.0));
            yield return (d.At + d.Drift * gone + new Vec3(0, 0, -0.02 * t), size, thick);
        }
    }

    private void Dusts(ref Fire? f, double time)
    {
        foreach (var (at, size, thick) in Airborne(time)) (f ??= new Fire()).Puffs.Add(new(at, size, Vec3.Zero, thick));
    }
}
