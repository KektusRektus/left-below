using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Robots.Payloads;

public enum LineKind { Fibre, Power }

/// <summary>A fibre or a power cable from a spool: it begins at the entry, at the foot of the lift shaft or at the end of another
/// one, and is never wound back. Its end is on the unit that pays it out, or lies on the floor. While nothing between it and the
/// entry is broken, the end of a fibre is as good as the base station, and round the end of a power cable units charge.</summary>
public sealed class Line
{
    public required LineKind Kind { get; init; }
    /// <summary>Its number in the bunker (0: still closed, not connected to anything).</summary>
    public int Id { get; internal set; }

    private readonly List<Vec3> _path = new(), _told = new();
    /// <summary>Where it lies on this floor, from where it begins.</summary>
    public IReadOnlyList<Vec3> Path => _path;
    /// <summary>The same as the units that laid it believe it lies: this is what the operator's map has.</summary>
    public IReadOnlyList<Vec3> Told => _told;
    /// <summary>It is connected, so it unrolls.</summary>
    public bool Tied => _path.Count > 0;
    public Vec3 End => _path[^1];
    /// <summary>Still on the spool [m].</summary>
    public double Left { get; internal set; }

    /// <summary>Who pays it out (null: the end lies on the floor).</summary>
    public WalkerRobot? By { get; internal set; }
    /// <summary>What it hangs on (null: the entry), and what goes on from its end.</summary>
    public Line? Feed { get; private set; }
    public Line? Next { get; internal set; }
    /// <summary>It goes on down the lift shaft.</summary>
    public bool Down { get; internal set; }

    /// <summary>What broke it (null: nothing): it ends there now.</summary>
    public string? Cut { get; private set; }
    public bool Whole => Cut is null;
    private int _cuts, _feedCuts;
    private bool _orphan;
    /// <summary>What it hangs on is in order back to the entry.</summary>
    public bool Fed => Tied && !_orphan && (Feed is null || Feed._cuts == _feedCuts && Feed.Fed);
    /// <summary>It works at its end.</summary>
    public bool Live => Whole && Fed;
    /// <summary>Its end lies there and does something.</summary>
    public bool Serves => Live && By is null && Next is null && !Down;

    /// <summary>The solid that stands for the spool on the floor (-1: there was none yet).</summary>
    internal int Prim { get; set; } = -1;
    internal bool WasLive { get; set; }
    /// <summary>From a save: the number of the one it hangs on.</summary>
    internal int FeedId { get; private set; }

    /// <summary>Connects it.</summary>
    internal void Tie(int id, Line? to, Vec3 at, Vec3 told)
    {
        Id = id;
        Hang(to);
        _path.Add(at);
        _told.Add(told);
        WasLive = Live;
    }

    internal void Hang(Line? to)
    {
        Feed = to;
        if (to is null) return;
        _feedCuts = to._cuts;
        to.Next = this;
        to.Left = 0;
    }

    internal void Lay(Vec3 p, Vec3 told, double step = 0.12)
    {
        double l = (p - _path[^1]).Length;
        if (l < step) return;
        Left = Math.Max(0, Left - l);
        _path.Add(p);
        _told.Add(told);
    }

    /// <summary>The place of it that is within <paramref name="r"/> of <paramref name="at"/> (while a unit pays
    /// it out its last metre, just off the spool, does not count; -1: none).</summary>
    public int Near(Vec3 at, double r)
    {
        for (int i = 0; i < _path.Count - (By is null ? 0 : 8); i++) if (MathUtil.Hypot(_path[i].X - at.X, _path[i].Y - at.Y) < r && Math.Abs(_path[i].Z - at.Z) < 0.6) return i;
        return -1;
    }

    /// <summary>Broken at a place: what comes after it is dead, whatever hangs on it too.</summary>
    internal void Break(int at, string why)
    {
        if (at + 1 < _path.Count) { _path.RemoveRange(at + 1, _path.Count - at - 1); _told.RemoveRange(at + 1, _told.Count - at - 1); }
        Cut = why;
        _cuts++;
        (Next, Down, Left, By) = (null, false, 0, null);
    }

    internal Play.LineState Save(bool run) => new(Id, Kind, _path.ToArray(), run ? Left : 0, Cut, Feed?.Id ?? 0, Down, !Fed) { Told = run ? _told.ToArray() : null };

    internal static Line Of(Play.LineState s)
    {
        var l = new Line { Kind = s.Kind, Id = s.Id, Left = s.Left, Cut = s.Cut, Down = s.Down, FeedId = s.Feed, _orphan = s.Dead };
        l._path.AddRange(s.Path);
        l._told.AddRange(s.Told is { } t && t.Count == s.Path.Count ? t : s.Path);
        return l;
    }

    /// <summary>What it hung on is gone.</summary>
    internal void Orphan() => _orphan = true;
}
