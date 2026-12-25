using System;
using System.Collections.Generic;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Base.Exploration;

/// <summary>
/// What the base station knows of one floor from above, in squares of <see cref="Cell"/>: where a sensor's ray went
/// through at the height a small drone flies at, where one ended there, where floor was seen. Everything else is
/// unknown. Fed by every unit on the floor (<see cref="SiteMap"/>).
/// </summary>
public sealed class FloorPlan
{
    public const double Cell = 0.1;
    /// <summary>The heights that matter to a flyer, over the floor [m].</summary>
    public const double Low = 0.35, High = 0.95;
    private const int Hit = 3, Most = 12, Least = -6;

    private readonly MapBounds _b;
    private readonly int _n;
    private readonly sbyte[] _score;
    private readonly bool[] _floor;

    public FloorPlan(MapBounds bounds)
    {
        _b = bounds;
        _n = (int)Math.Ceiling(bounds.Size / Cell);
        _score = new sbyte[_n * _n];
        _floor = new bool[_n * _n];
    }

    /// <summary>What is known now, to go back to (<see cref="Restore"/>).</summary>
    public FloorPlan Copy()
    {
        var c = new FloorPlan(_b);
        c.Restore(this);
        return c;
    }

    public void Restore(FloorPlan from)
    {
        from._score.CopyTo(_score, 0);
        from._floor.CopyTo(_floor, 0);
    }

    /// <summary>For a file.</summary>
    public void Write(System.IO.BinaryWriter to)
    {
        to.Write(_n);
        foreach (sbyte s in _score) to.Write(s);
        foreach (bool f in _floor) to.Write(f);
    }

    /// <summary>False: it was made for another size of floor.</summary>
    public bool Read(System.IO.BinaryReader from)
    {
        if (from.ReadInt32() != _n) return false;
        for (int i = 0; i < _score.Length; i++) _score[i] = from.ReadSByte();
        for (int i = 0; i < _floor.Length; i++) _floor[i] = from.ReadBoolean();
        return true;
    }

    public void Clear()
    {
        Array.Clear(_score);
        Array.Clear(_floor);
    }

    /// <summary>Squares a side.</summary>
    public int Side => _n;
    public int Index(Vec2 p)
    {
        int i = (int)Math.Floor((p.X - _b.Origin) / Cell), j = (int)Math.Floor((p.Y - _b.Origin) / Cell);
        return i < 0 || j < 0 || i >= _n || j >= _n ? -1 : j * _n + i;
    }
    public Vec2 Centre(int s) => new(_b.Origin + (s % _n + 0.5) * Cell, _b.Origin + (s / _n + 0.5) * Cell);

    public bool Blocked(int s) => _score[s] > 2;
    /// <summary>Known to be open.</summary>
    public bool Open(int s) => !Blocked(s) && (_floor[s] || _score[s] < 0);
    public bool Unknown(int s) => _score[s] == 0 && !_floor[s];
    /// <summary>Open floor known [m²].</summary>
    public double OpenArea
    {
        get
        {
            int n = 0;
            for (int s = 0; s < _score.Length; s++) if (Open(s)) n++;
            return n * Cell * Cell;
        }
    }

    /// <summary>One look: rays from <paramref name="from"/> that ended at <paramref name="ends"/>.</summary>
    public void See(Vec3 from, IReadOnlyList<Vec3> ends, double floorZ)
    {
        foreach (Vec3 e in ends)
        {
            Vec3 d = e - from;
            double l = d.Length;
            if (l < 1e-6 || !double.IsFinite(l)) continue;
            int last = -1, end = Index(new Vec2(e.X, e.Y));
            for (double t = 0; t < l - 0.1; t += 0.5 * Cell)
            {
                Vec3 p = from + d * (t / l);
                double h = p.Z - floorZ;
                if (h < Low || h > High) continue;
                int s = Index(new Vec2(p.X, p.Y));
                if (s < 0 || s == last || s == end) continue;
                last = s;
                if (_score[s] > Least) _score[s]--;
                if (_score[s] == 0) _score[s]--; // (looked at: not unknown)
            }
            if (end < 0) continue;
            double he = e.Z - floorZ;
            if (Math.Abs(he) < 0.08) _floor[end] = true;
            else if (he >= Low && he <= High) _score[end] = (sbyte)Math.Min(Most, _score[end] + Hit);
        }
    }
}
