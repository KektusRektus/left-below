using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Learning;

/// <summary>
/// Learning by evolution (separable CMA-ES): a class of tries spread about a middle, each of them marked, and the middle moves
/// towards the better half while the class spreads out along what helped. It comes to the same every time, whatever the number of threads.
/// </summary>
public sealed class Evolution
{
    private readonly double[] _mean, _spread, _ps, _pc, _weights;
    private readonly double _mueff, _cs, _ds, _cc, _c1, _cmu, _chi;
    private readonly Rng _dice;
    private readonly int _size, _parents;

    /// <param name="spread">How far apart the first class is.</param>
    public Evolution(IReadOnlyList<double> start, int seed, int size, double spread)
    {
        int n = start.Count;
        (_size, _parents, _dice, Spread) = (size, size / 2, new Rng(seed), spread);
        _mean = start.ToArray();
        _spread = Enumerable.Repeat(1.0, n).ToArray();
        (_ps, _pc) = (new double[n], new double[n]);
        _weights = Enumerable.Range(0, _parents).Select(i => Math.Log(_parents + 0.5) - Math.Log(i + 1)).ToArray();
        double sum = _weights.Sum();
        for (int i = 0; i < _parents; i++) _weights[i] /= sum;
        _mueff = 1 / _weights.Sum(w => w * w);
        _cs = (_mueff + 2) / (n + _mueff + 5);
        _ds = 1 + 2 * Math.Max(0, Math.Sqrt((_mueff - 1) / (n + 1)) - 1) + _cs;
        _cc = (4 + _mueff / n) / (n + 4 + 2 * _mueff / n);
        _c1 = 2 / ((n + 1.3) * (n + 1.3) + _mueff) * (n + 2) / 3;
        _cmu = Math.Min(1 - _c1, 2 * (_mueff - 2 + 1 / _mueff) / ((n + 2.0) * (n + 2) + _mueff) * (n + 2) / 3);
        _chi = Math.Sqrt(n) * (1 - 1.0 / (4 * n) + 1.0 / (21.0 * n * n));
    }

    public int Generation { get; private set; }
    /// <summary>What it has come to, and the best single try so far.</summary>
    public double[] Middle => (double[])_mean.Clone();
    public double[] Best { get; private set; } = Array.Empty<double>();
    public double BestScore { get; private set; } = double.NegativeInfinity;
    /// <summary>How far apart a class is; the search is over when it is next to nothing.</summary>
    public double Spread { get; private set; }

    /// <summary>One generation: a new class, marked, the best first, and the middle moves on.</summary>
    /// <param name="threads">How many are marked at once.</param>
    public IReadOnlyList<(double[] Try, T Marks)> Next<T>(Func<double[], T> mark, Func<T, double> score, int threads)
    {
        int n = _mean.Length;
        double[][] z = new double[_size][], x = new double[_size][];
        var marks = new T[_size];
        double spread = Spread;
        for (int k = 0; k < _size; k++)
        {
            (z[k], x[k]) = (new double[n], new double[n]);
            for (int i = 0; i < n; i++)
            {
                z[k][i] = _dice.NextGaussian();
                x[k][i] = _mean[i] + spread * Math.Sqrt(_spread[i]) * z[k][i];
            }
        }
        Parallel.For(0, _size, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, threads) }, k => marks[k] = mark(x[k]));
        int[] order = Enumerable.Range(0, _size).OrderByDescending(k => score(marks[k])).ToArray();
        if (score(marks[order[0]]) > BestScore) (BestScore, Best) = (score(marks[order[0]]), (double[])x[order[0]].Clone());
        Generation++;
        var step = new double[n];
        double norm = 0;
        for (int i = 0; i < n; i++)
        {
            for (int k = 0; k < _parents; k++) step[i] += _weights[k] * z[order[k]][i];
            _mean[i] += spread * Math.Sqrt(_spread[i]) * step[i];
            _ps[i] = (1 - _cs) * _ps[i] + Math.Sqrt(_cs * (2 - _cs) * _mueff) * step[i];
            norm += _ps[i] * _ps[i];
        }
        norm = Math.Sqrt(norm);
        bool steady = norm / Math.Sqrt(1 - Math.Pow(1 - _cs, 2 * Generation)) < (1.4 + 2.0 / (n + 1)) * _chi;
        for (int i = 0; i < n; i++)
        {
            double rank = 0;
            for (int k = 0; k < _parents; k++) rank += _weights[k] * _spread[i] * z[order[k]][i] * z[order[k]][i];
            _pc[i] = (1 - _cc) * _pc[i] + (steady ? Math.Sqrt(_cc * (2 - _cc) * _mueff) * Math.Sqrt(_spread[i]) * step[i] : 0);
            _spread[i] = (1 - _c1 - _cmu) * _spread[i] + _c1 * _pc[i] * _pc[i] + _cmu * rank;
        }
        Spread *= Math.Exp(_cs / _ds * (norm / _chi - 1));
        return order.Select(k => (x[k], marks[k])).ToArray();
    }
}
