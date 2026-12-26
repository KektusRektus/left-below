using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;

namespace LeftBelow.Base.Exploration;

public enum NavState { Idle, Going, Following, Arrived, Blocked }

/// <summary>
/// The base station sends one unit where the operator pointed, round what the map shows (<see cref="GroundPlan"/>), or
/// after another unit, along the track that one left. It looks at the map again on the way: what turns up in front of the unit
/// is gone round, and where the unit got stuck it does not try again. The unit itself only ever gets points to go to
/// (<see cref="FlightOrder"/>).
/// </summary>
public sealed class Navigator
{
    /// <summary>Seconds between two looks at the map, and how close is there [m].</summary>
    public const double Every = 0.8, There = 0.3;
    /// <summary>Distance kept to the unit ahead, and what each one more in the row adds [m].</summary>
    public const double Gap = 0.9, More = 0.7;
    private const int MostTries = 6;

    private readonly SiteMap _site;
    private readonly Footprint _unit;
    private readonly List<(Vec2 At, double Reach)> _avoid = new();
    private readonly List<Vec2> _track = new();
    private List<Vec2> _way = new();
    private double _next;
    private int _tries;
    private Vec2? _sentTo;
    private const double Patience = 7;
    private Vec2 _rest;
    private double _restSince, _moved, _faced;

    public Navigator(SiteMap site, Footprint unit) => (_site, _unit) = (site, unit);

    public NavState State { get; private set; }
    public bool Active => State is NavState.Going or NavState.Following;
    public Vec2? Goal { get; private set; }
    /// <summary>The corners still ahead, for the map.</summary>
    public IReadOnlyList<Vec2> Way => _way;
    /// <summary>Distance to keep to the unit ahead [m].</summary>
    public double Keep { get; set; } = Gap;
    /// <summary>How long the way ahead is from <paramref name="at"/> [m].</summary>
    public double Left(Vec2 at)
    {
        double l = 0;
        foreach (Vec2 p in _way) { l += (p - at).Length; at = p; }
        return l;
    }

    public void Go(Vec2 goal)
    {
        Stop();
        (Goal, State) = (goal, NavState.Going);
    }

    /// <summary>After another unit: tell it where that one is with every <see cref="Step"/>.</summary>
    public void Follow()
    {
        Stop();
        State = NavState.Following;
    }

    public void Stop()
    {
        State = NavState.Idle;
        Goal = null;
        _avoid.Clear();
        _track.Clear();
        _way = new();
        (_next, _tries, _sentTo) = (0, 0, null);
    }

    /// <summary>The unit is at <paramref name="at"/> (map frame). Returns new orders for it, or null: it goes on with those it has.</summary>
    /// <param name="busy">It is still under way.</param>
    /// <param name="stuck">It gave up since the last call.</param>
    /// <param name="ahead">Where the unit it follows is (null: gone from this floor).</param>
    public FlightOrder? Step(double time, Vec2 at, double yaw, bool busy, bool stuck, Vec2? ahead = null)
    {
        if (!Active) return null;
        if (State == NavState.Following && ahead is Vec2 a && (_track.Count == 0 || (_track[^1] - a).Length > 0.2)) _track.Add(a);
        // whatever it says itself: not from the spot for so long is stuck
        if (!busy && !stuck || (at - _rest).Length > 0.15) (_rest, _restSince, _moved, _faced) = (at, time, time, yaw);
        else if (Math.Abs(Math.IEEERemainder(yaw - _faced, 2 * Math.PI)) > 0.25 && time - _moved < 2.2 * Patience) (_restSince, _faced) = (time, yaw); // (big ones take their time to turn)
        else if (time - _restSince > Patience) (stuck, _restSince, _moved) = (true, time, time);
        while (_way.Count > 1 && (_way[0] - at).Length < There) _way.RemoveAt(0);
        if (stuck)
        {
            if (++_tries > MostTries) { State = NavState.Blocked; _way = new(); return null; }
            // what it ran into is ahead of it, not on the map
            Vec2 to = _way.Count > 0 ? _way[0] - at : new Vec2(Math.Cos(yaw), Math.Sin(yaw));
            _avoid.Add((at + to * ((_unit.HalfWidth + 0.15) / Math.Max(1e-6, to.Length)), 0.2));
            _next = 0;
        }
        if (time < _next) return null;
        _next = time + Every;
        return State == NavState.Following ? After(at, busy) : Towards(at, busy);
    }

    private FlightOrder? Towards(Vec2 at, bool busy)
    {
        Vec2 goal = Goal!.Value;
        if ((goal - at).Length < There || !busy && _sentTo is Vec2 end && (end - at).Length < There) { State = NavState.Arrived; _way = new(); return null; }
        if (GroundPlan.Of(_site, _unit, _avoid) is not { } plan) return null;
        if (busy && _way.Count > 0 && Clear(plan, at) && (_way[^1] - goal).Length < 0.5) return null;
        if (plan.Way(at, goal) is not { Count: > 0 } way) { State = NavState.Blocked; _way = new(); return null; }
        // no nearer than where it stands: that is as near as it gets
        if ((way[^1] - at).Length < There) { State = (way[^1] - goal).Length < 0.6 ? NavState.Arrived : NavState.Blocked; _way = new(); return null; }
        return Send(at, way);
    }

    private FlightOrder? After(Vec2 at, bool busy)
    {
        if (_track.Count == 0) return null;
        // the place on the track that is far enough behind
        int stop = _track.Count - 1;
        double off = 0;
        while (stop > 0 && off < Keep) off += (_track[stop] - _track[--stop]).Length;
        int near = 0;
        for (int i = 1; i <= stop; i++) if ((_track[i] - at).Length <= (_track[near] - at).Length) near = i;
        if ((_track[near] - at).Length < 0.7)
        {
            // on the track: where the other one went there is a way
            if (near > 8) { _track.RemoveRange(0, near - 4); stop -= near - 4; near = 4; }
            if ((_track[^1] - at).Length < Keep && !busy || (_track[stop] - at).Length < There) return null;
            if (busy && _site.Zones.Length == 0 && _sentTo is Vec2 e && (e - _track[stop]).Length < 0.25) return null;
            var way = new List<Vec2>();
            for (int i = near + 1; i <= stop; i++) if ((_track[i] - (way.Count > 0 ? way[^1] : at)).Length > 0.35 || i == stop) way.Add(_track[i]);
            if (way.Count == 0) return null;
            if (_site.Zones.Length > 0 && GroundPlan.Of(_site, _unit, _avoid) is { } fenced && !Allowed(fenced, at, way))
            {
                // the operator has closed a place the other one went through: round it, or it waits outside
                if (fenced.Way(at, _track[stop]) is not { Count: > 0 } outside || (outside[^1] - at).Length < There) return null;
                if (busy && _sentTo is Vec2 o && (o - outside[^1]).Length < 0.25 && Clear(fenced, at)) return null;
                return Send(at, outside);
            }
            if (busy && _sentTo is Vec2 same && (same - _track[stop]).Length < 0.25) return null;
            return Send(at, way);
        }
        if (off < Keep && (_track[^1] - at).Length < Keep + There) return null;
        if (GroundPlan.Of(_site, _unit, _avoid) is not { } plan) return null;
        Vec2 to = _track[near];
        if (busy && _way.Count > 0 && _sentTo is Vec2 s && (s - to).Length < 0.6 && Clear(plan, at)) return null;
        if (plan.Way(at, to) is not { Count: > 0 } round || (round[^1] - at).Length < There) return null; // (it waits; the map grows)
        return Send(at, round);
    }

    private static bool Allowed(GroundPlan plan, Vec2 at, List<Vec2> way)
    {
        foreach (Vec2 p in way)
        {
            if (!plan.Allowed(at, p)) return false;
            at = p;
        }
        return true;
    }

    private bool Clear(GroundPlan plan, Vec2 at)
    {
        foreach (Vec2 p in _way)
        {
            if (!plan.Free(at, p)) return false;
            at = p;
        }
        return true;
    }

    private FlightOrder Send(Vec2 at, List<Vec2> way)
    {
        _way = way;
        _sentTo = way[^1];
        return new FlightOrder(way.ToArray()) { Through = true, Pace = State == NavState.Following && Left(at) > 1.5 ? 0.95 : 0.65 };
    }
}
