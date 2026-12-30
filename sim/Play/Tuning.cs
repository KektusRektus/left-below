using System;
using System.Collections.Generic;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Play;

/// <summary>Work on one machine's undercarriage, in up to three steps. It stays with that machine: another one of the same kind
/// is as it was built. What each step does is in <see cref="On(WalkerParams, int)"/> and nowhere else.</summary>
/// <param name="Note">What a step adds.</param>
public sealed record Tuning(string Id, string Name, string Note)
{
    public const int Steps = 3;
    public static readonly Tuning Cells = new("cells", "Cells", "+20 % charge");
    public static readonly Tuning Plating = new("plating", "Plating", "+25 % hull");
    public static readonly Tuning Drive = new("drive", "Drive", "+10 % speed");
    public static readonly Tuning Economy = new("economy", "Efficiency", "-15 % drive power");
    public static readonly Tuning Quiet = new("quiet", "Quiet drive", "-20 % noise");
    public static readonly Tuning[] All = { Cells, Plating, Drive, Economy, Quiet };
    public static Tuning? Find(string id) => Array.Find(All, t => t.Id == id);

    private static readonly double[] Shares = { 0.15, 0.25, 0.4 };
    /// <summary>What fitting the next step costs on a machine that is worth <paramref name="price"/> [scrap].</summary>
    public static int CostOf(int price, int step) => (int)(5 * Math.Max(2, Math.Round(price * Shares[Math.Clamp(step, 0, Steps - 1)] / 5)));

    public WalkerParams On(WalkerParams p, int steps)
    {
        if (steps <= 0) return p;
        if (this == Cells) return p with { CapacityAh = p.CapacityAh * (1 + 0.2 * steps) };
        if (this == Plating) return p with { Toughness = p.Toughness * (1 + 0.25 * steps) };
        if (this == Quiet) return p with { Hush = p.Hush * (1 - 0.2 * steps) };
        ChassisParams c = p.Chassis;
        if (this == Economy)
        {
            double k = 1 - 0.15 * steps;
            c = c with { PowerHold = c.PowerHold * k, PowerMove = c.PowerMove * k, PowerRecover = c.PowerRecover * k };
        }
        else if (this == Drive) c = Faster(c, 1 + 0.1 * steps);
        return c is QuadrupedParams body && p.Drive is null ? p with { Body = body } : p with { Drive = c };
    }

    private static ChassisParams Faster(ChassisParams c, double k) => c switch
    {
        RoverParams r => r with { Speed = r.Speed * k, PowerMove = r.PowerMove * k },
        StepperParams s => s with { Speed = s.Speed * k, Run = s.Run * Math.Sqrt(k), PowerMove = s.PowerMove * k },
        ScoutParams s => s with { Speed = s.Speed * k },
        QuadrupedParams q => q with { MaxSpeed = q.MaxSpeed * k, TrotMaxSpeed = q.TrotMaxSpeed * k, GallopSpeed = q.GallopSpeed * Math.Sqrt(k), PowerMove = q.PowerMove * k },
        HeavyParams h => h with { Small = (QuadrupedParams)Faster(h.Small, k), PowerMove = h.PowerMove * k },
        _ => c,
    };

    public HopperParams On(HopperParams p, int steps)
    {
        if (steps <= 0) return p;
        if (this == Cells) return p with { CapacityAh = p.CapacityAh * (1 + 0.2 * steps) };
        if (this == Plating) return p with { Toughness = p.Toughness * (1 + 0.25 * steps) };
        if (this == Quiet) return p with { Hush = p.Hush * (1 - 0.2 * steps) };
        // it leans further into every hop, and the winch is quicker
        if (this == Drive) return p with { Stride = p.Stride * (1 + 0.1 * steps), GearmotorRpm = p.GearmotorRpm * (1 + 0.1 * steps) };
        double k = 1 - 0.15 * steps;
        return p with { GearmotorStallCurrent = p.GearmotorStallCurrent * k, GearmotorNoLoadCurrent = p.GearmotorNoLoadCurrent * k, MotorPowerRef = p.MotorPowerRef * k, MotorPowerIdle = p.MotorPowerIdle * k };
    }
}

/// <summary>What has been done to one machine: tuning id and the step reached. Never changes; <see cref="With"/> makes another one.</summary>
public sealed record Tune
{
    public SortedDictionary<string, int> Steps { get; init; } = new(StringComparer.Ordinal);
    public static readonly Tune None = new();

    public int StepOf(Tuning t) => Steps.TryGetValue(t.Id, out int n) ? Math.Clamp(n, 0, Tuning.Steps) : 0;
    public Tune With(Tuning t, int step) => new() { Steps = new SortedDictionary<string, int>(Steps, StringComparer.Ordinal) { [t.Id] = step } };

    public WalkerParams On(WalkerParams p)
    {
        foreach (Tuning t in Tuning.All) p = t.On(p, StepOf(t));
        return p;
    }

    public HopperParams On(HopperParams p)
    {
        foreach (Tuning t in Tuning.All) p = t.On(p, StepOf(t));
        return p;
    }

    public bool Equals(Tune? o) => o is not null && ToString() == o.ToString();
    public override int GetHashCode() => ToString().GetHashCode(StringComparison.Ordinal);
    public override string ToString()
    {
        var l = new List<string>();
        foreach (var (id, n) in Steps) if (n > 0) l.Add($"{id}:{n}");
        return string.Join(",", l);
    }
}
