using System;
using System.Collections.Generic;

namespace LeftBelow.Sim.Robots.Walkers;

/// <summary>
/// How a four-legged unit gets up on a block of one height, as six moves: it sits down on its haunches; both front feet go up on
/// the edge; it heaves itself up on them while the hind legs push; the front feet go further in; one hind foot comes up, then the
/// other. For each move how long it takes [s] and where the body is to be at its end: how far past the face [m], how
/// high over the ground [m] and how far nose up [rad]. The feet: how far behind the edge the front ones land first and then,
/// and the hind ones. It is only what the unit tries: what comes of it is up to the forces its legs have.
/// </summary>
public sealed record ClimbMoves
{
    public const int Moves = 6;
    /// <summary>The height these are for [m].</summary>
    public double High { get; init; } = 0.30;
    public IReadOnlyList<double> Time { get; init; } = new[] { 0.5, 0.3, 0.4, 0.5, 0.35, 0.35 };
    public IReadOnlyList<double> X { get; init; } = new[] { -0.29, -0.22, -0.12, -0.08, 0.0, 0.08 };
    public IReadOnlyList<double> Z { get; init; } = new[] { 0.19, 0.23, 0.33, 0.35, 0.39, 0.45 };
    public IReadOnlyList<double> Pitch { get; init; } = new[] { 0.75, 0.85, 0.75, 0.65, 0.45, 0.2 };
    public double FrontFirst { get; init; } = 0.04;
    public double FrontThen { get; init; } = 0.17;
    public double Hind { get; init; } = 0.04;
    /// <summary>How far it leans over the feet that stay while a hind foot comes up [m].</summary>
    public double Lean { get; init; } = 0.02;

    /// <summary>All of it as one row of numbers, and back.</summary>
    public double[] Row()
    {
        var r = new List<double>();
        foreach (IReadOnlyList<double> l in new[] { Time, X, Z, Pitch }) r.AddRange(l);
        r.AddRange(new[] { FrontFirst, FrontThen, Hind, Lean });
        return r.ToArray();
    }

    public static ClimbMoves Of(double high, IReadOnlyList<double> row)
    {
        double[] Part(int k) { var p = new double[Moves]; for (int i = 0; i < Moves; i++) p[i] = row[k * Moves + i]; return p; }
        return new() { High = high, Time = Part(0), X = Part(1), Z = Part(2), Pitch = Part(3), FrontFirst = row[24], FrontThen = row[25], Hind = row[26], Lean = row[27] };
    }

    /// <summary>What the small walker has learned (sim/Learning/ClimbSchool.cs), for six heights.</summary>
    public static readonly IReadOnlyList<ClimbMoves> Learned = new[]
    {
        Of(0.16, new[] { 0.226, 0.15, 0.164, 0.221, 0.179, 0.15, -0.277, -0.19, -0.102, 0.093, 0.076, 0.128, 0.166, 0.17, 0.184, 0.207, 0.181, 0.157, 0.691, -0.014, 0.866, 0.886, -0.246, 0.079, 0.032, 0.157, 0.087, -0.021 }),
        Of(0.2, new[] { 0.15, 0.197, 0.288, 0.15, 0.15, 0.214, -0.226, -0.179, -0.119, 0.062, 0.076, 0.094, 0.225, 0.255, 0.186, 0.246, 0.209, 0.185, -0.028, 0.056, 1.293, 0.64, -0.154, 0.186, 0.022, 0.172, 0.084, -0.005 }),
        Of(0.25, new[] { 0.26, 0.15, 0.181, 0.15, 0.217, 0.15, -0.231, -0.2, -0.093, 0.054, 0.113, 0.131, 0.216, 0.246, 0.286, 0.28, 0.278, 0.35, 0.275, 0.665, 1.162, 0.809, 0.089, 0.152, 0.02, 0.164, 0.086, -0.008 }),
        Of(0.3, new[] { 0.24, 0.15, 0.19, 0.16, 0.159, 0.185, -0.008, -0.19, -0.119, -0.005, 0.121, 0.14, 0.266, 0.206, 0.29, 0.347, 0.348, 0.388, -0.346, 0.688, 1.183, 0.836, 0.315, 0.189, 0.041, 0.175, 0.096, -0.025 }),
        Of(0.34, new[] { 0.183, 0.15, 0.15, 0.15, 0.269, 0.22, -0.009, -0.178, -0.203, 0.118, 0.118, 0.208, 0.226, 0.356, 0.267, 0.435, 0.381, 0.447, -0.226, 0.891, 1.128, 0.838, 0.212, 0.189, 0.02, 0.165, 0.088, -0.045 }),
        Of(0.38, new[] { 0.18, 0.15, 0.38, 0.15, 0.168, 0.225, 0.05, -0.135, -0.161, 0.042, 0.054, 0.216, 0.16, 0.383, 0.243, 0.483, 0.529, 0.431, -0.192, 0.079, 1.041, 0.663, 0.218, 0.234, 0.02, 0.176, 0.086, -0.028 }),
    };

    /// <summary>For any height: the moves for the next higher one that is known, lowered with it.</summary>
    public static ClimbMoves For(IReadOnlyList<ClimbMoves> known, double high)
    {
        if (high <= known[0].High) return known[0];
        for (int i = 1; i < known.Count; i++)
        {
            if (high > known[i].High) continue;
            double[] row = known[i].Row();
            for (int j = 0; j < Moves; j++) row[2 * Moves + j] += (high - known[i].High) * Math.Min(1, (j + 1) / 3.0);
            return Of(high, row);
        }
        return known[^1];
    }
}
