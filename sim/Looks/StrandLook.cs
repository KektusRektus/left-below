using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Payloads;

namespace LeftBelow.Sim.Looks;

/// <summary>A fibre or a power cable as it lies there, thicker than it is so that a camera has something of it. The cable has a light in it every
/// metre, on as long as it carries power. It is kept in pieces: only the last one changes while a unit lays it.</summary>
internal sealed class StrandLook
{
    public const double Apart = 1.0;
    private const int Piece = 16;
    private const double FibreRadius = 0.0025, CableRadius = 0.007;
    private static readonly int Fibre = Paints.Of(0x9ad8ff), Cable = Paints.Of(0xb8541a), Lamp = Paints.Of(0xff8a1e) | Paints.Glow, Off = Paints.Of(0x5a3010);

    private readonly Line _line;
    /// <summary>Each with the point it goes up to and how far along the line that is.</summary>
    private readonly List<(Sight Look, int To, double Along)> _pieces = new();
    private bool _live;

    public StrandLook(Line line) => _line = line;

    public Line Of => _line;

    public void AddTo(List<Sight> l)
    {
        IReadOnlyList<Vec3> p = _line.Path;
        if (_live != _line.Live || _pieces.Count > 0 && _pieces[^1].To >= p.Count) _pieces.Clear();
        _live = _line.Live;
        // (the last piece is not full yet)
        if (_pieces.Count > 0 && _pieces[^1].To < p.Count - 1 && _pieces[^1].To % Piece != 0) _pieces.RemoveAt(_pieces.Count - 1);
        for (int from = _pieces.Count == 0 ? 0 : _pieces[^1].To; from < p.Count - 1; from = _pieces[^1].To)
            _pieces.Add(Made(from, Math.Min(p.Count - 1, from + Piece), _pieces.Count == 0 ? 0 : _pieces[^1].Along));
        foreach (var (look, _, _) in _pieces) l.Add(look);
    }

    private (Sight, int, double) Made(int from, int to, double along)
    {
        bool cable = _line.Kind == LineKind.Power;
        // (one unit may lay both: they do not lie in each other)
        var off = cable ? new Vec3(0.035, 0.035, CableRadius - 0.01) : new Vec3(0, 0, FibreRadius - 0.01);
        var s = new Sight();
        for (int i = from; i < to; i++)
        {
            Vec3 a = _line.Path[i] + off, b = _line.Path[i + 1] + off;
            double l = (b - a).Length;
            if (l < 1e-6) continue;
            s.AddRod(a, b, cable ? CableRadius : FibreRadius, cable ? Cable : Fibre);
            if (cable)
                for (double at = Math.Ceiling(along / Apart + 1e-9) * Apart; at < along + l; at += Apart)
                {
                    Vec3 way = (b - a) * (1 / l), mid = a + way * (at - along);
                    s.AddRod(mid - way * 0.016, mid + way * 0.016, CableRadius + 0.004, _live ? Lamp : Off);
                }
            along += l;
        }
        return (s, to, along);
    }
}
