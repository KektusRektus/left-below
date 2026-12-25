using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Firmware;

public enum PilotState
{
    /// <summary>The operator drives.</summary>
    Idle,
    /// <summary>No radio: back along its own track until the base is heard well.</summary>
    ToSignal,
    /// <summary>Back along its own track to where it started (asked for).</summary>
    Home,
    /// <summary>Doing what the base station ordered.</summary>
    Order,
    /// <summary>The track is used up and still no radio: it waits.</summary>
    Lost,
}

/// <summary>
/// What a unit on legs, wheels, tracks or rotors can do by itself. It remembers its track (a crumb of its own
/// estimated position every <see cref="Spacing"/> m; loops are cut out), and goes back along it when the radio has been
/// quiet for <see cref="LostAfter"/> s, or all the way when asked. It can also follow points sent by the base station
/// (<see cref="FlightOrder"/>). Knows only its own estimate and the acknowledgements. The hopper has its own
/// (<see cref="LinkRecovery"/>: it can only listen between hops).
/// </summary>
public sealed class TrailPilot
{
    public const double Spacing = 0.3, LostAfter = 3.5, Reach = 0.18;
    public const int MaxCrumbs = 1500;
    /// <summary>Signal with margin over the radio's limit (−92 dBm) [dBm], and how long it has to last [s].</summary>
    public const double SolidRssi = -84, SolidFor = 0.6;
    /// <summary>Under this a frame still gets through now and then, after hundreds of tries, but no command does [dBm].</summary>
    public const double DeafRssi = -92;
    private const double Period = 0.02, Patience = 5;

    private readonly WalkerRobot _unit;
    private readonly List<Vec2> _track = new();
    private readonly Queue<Vec2> _way = new();
    private Vec2? _goal;
    private double _next, _solidSince = double.NaN, _best, _bestAt, _swept;
    private int _skipped;
    private FlightOrder? _order;
    private double _lastYaw;
    private double? _heardAt;

    public TrailPilot(WalkerRobot unit) => _unit = unit;

    public PilotState State { get; private set; }
    /// <summary>It steers: the operator's sticks do nothing.</summary>
    public bool Steering => State is not PilotState.Idle;
    public IReadOnlyList<Vec2> Track => _track;
    /// <summary>Times it went back for the radio.</summary>
    public int Returns { get; private set; }
    /// <summary>Orders done, and orders it gave up (something in the way).</summary>
    public int Done { get; private set; }
    public int GivenUp { get; private set; }

    /// <summary>The operator asks for the way back to the start.</summary>
    public bool GoHome()
    {
        if (_track.Count == 0) return false;
        Start(PilotState.Home);
        return true;
    }

    /// <summary>The base station's order.</summary>
    public void Take(FlightOrder o)
    {
        if (State is PilotState.ToSignal or PilotState.Lost) return; // it did not hear it, strictly speaking
        Start(PilotState.Order);
        _order = o;
        _swept = 0;
        _way.Clear();
        foreach (Vec2 p in o.Path) _way.Enqueue(p);
    }

    /// <summary>The operator takes over (needs the radio: whoever calls this has checked).</summary>
    public void Release()
    {
        State = PilotState.Idle;
        _order = null;
        _goal = null;
        Halt();
    }

    /// <summary>Set down somewhere else: the track starts here.</summary>
    internal void StartOver()
    {
        Release();
        _track.Clear();
        _heardAt = null;
    }

    /// <summary>The track it had, from a save.</summary>
    internal void Retrace(IReadOnlyList<Vec2> track)
    {
        StartOver();
        _track.AddRange(track);
    }

    /// <summary>It was off for a while: that was no loss of the radio.</summary>
    internal void Rejoin() => _heardAt = null;

    private void Start(PilotState s)
    {
        State = s;
        _goal = null;
        _skipped = 0;
        _unit.Input.SitUp = false;
        _unit.Input.RearUp = false;
        _unit.Input.Gait = WalkerGait.Auto;
    }

    private void Halt()
    {
        _unit.Input.Velocity = new Vec2(0, 0);
        _unit.Input.TurnRate = 0;
    }

    public void Tick(double time, double lastAck, double rssi)
    {
        if (time < _next) return;
        _next = time + Period;
        var here = new Vec2(_unit.Estimator.Position.X, _unit.Estimator.Position.Y);
        double yaw = _unit.Estimator.Attitude.Yaw;
        bool heard = time - lastAck < 0.5 && rssi > DeafRssi;
        if (heard) _heardAt = time;
        if (!(heard && rssi > SolidRssi)) _solidSince = double.NaN;
        else if (double.IsNaN(_solidSince)) _solidSince = time;
        bool solid = time - _solidSince >= SolidFor;
        if (_unit.Fallen || !_unit.Armed) { _bestAt = time; return; }

        if (State is PilotState.Idle or PilotState.Order)
        {
            Remember(here);
            if (_heardAt is double last && time - last > LostAfter)
            {
                Start(PilotState.ToSignal);
                _order = null;
                Returns++;
            }
        }
        switch (State)
        {
            case PilotState.Idle: return;
            case PilotState.Lost:
                if (solid) Release();
                return;
            case PilotState.ToSignal when solid: Release(); return;
            case PilotState.Order: Follow(time, here, yaw); return;
        }
        // back along the track
        if (_goal is null)
        {
            while (_track.Count > 0 && (_track[^1] - here).Length < Reach + 0.05) _track.RemoveAt(_track.Count - 1);
            if (_track.Count == 0)
            {
                if (State == PilotState.Home || heard) { Release(); return; }
                Wait();
                return;
            }
            Aim(_track[^1], time, here);
            _track.RemoveAt(_track.Count - 1);
        }
        switch (Steer(time, here, yaw, backwards: !_unit.Params.Chassis.Strafes))
        {
            case Leg.There: _goal = null; _skipped = 0; break;
            case Leg.Stuck:
                _goal = null;
                if (++_skipped > 4) Wait();
                break;
        }
    }

    /// <summary>Nothing more to try: stand still (a drone lands and saves its battery).</summary>
    private void Wait()
    {
        State = PilotState.Lost;
        Halt();
        _unit.Input.SitUp = _unit.Drive is Scout;
    }

    private void Remember(Vec2 here)
    {
        if (_track.Count > 0 && (_track[^1] - here).Length < Spacing) return;
        // back at a place it has been to: what lies between was a loop
        for (int i = 0; i < _track.Count - 4; i++)
            if ((_track[i] - here).Length < 0.6 * Spacing) { _track.RemoveRange(i + 1, _track.Count - i - 1); break; }
        _track.Add(here);
        if (_track.Count > MaxCrumbs) _track.RemoveAt(0);
    }

    private void Follow(double time, Vec2 here, double yaw)
    {
        FlightOrder o = _order!;
        if (_goal is null && _way.Count > 0) Aim(_way.Dequeue(), time, here);
        if (_goal is not null)
        {
            Leg l = Steer(time, here, yaw, false);
            if (l == Leg.There) { _goal = null; _lastYaw = yaw; }
            if (l == Leg.Stuck) { GivenUp++; Release(); }
            return;
        }
        // there: turn to one end of the sweep, then through it
        double turn = Math.Min(1.0, _unit.Params.Chassis.TopTurn);
        if (o.Look is double look && _swept == 0 && o.Sweep < 6)
        {
            double off = Math.IEEERemainder(look - 0.5 * o.Sweep - yaw, 2 * Math.PI);
            if (Math.Abs(off) > 0.1)
            {
                _unit.Input.Velocity = new Vec2(0, 0);
                _unit.Input.TurnRate = Math.Clamp(3 * off, -turn, turn);
                _lastYaw = yaw;
                if (time - _bestAt < 8) return;
            }
        }
        _swept += Math.Max(1e-6, Math.IEEERemainder(yaw - _lastYaw, 2 * Math.PI));
        _lastYaw = yaw;
        if (_swept >= o.Sweep || time - _bestAt > 20) { Done++; Release(); return; }
        _unit.Input.Velocity = new Vec2(0, 0);
        _unit.Input.TurnRate = turn;
    }

    private enum Leg { Going, There, Stuck }

    private void Aim(Vec2 goal, double time, Vec2 here)
    {
        _goal = goal;
        _best = (goal - here).Length;
        _bestAt = time;
    }

    /// <summary>Turns to the goal and goes there. <paramref name="backwards"/>: a unit that cannot step sideways backs out
    /// of where it could not turn round.</summary>
    private Leg Steer(double time, Vec2 here, double yaw, bool backwards)
    {
        Vec2 to = _goal!.Value - here;
        double d = to.Length;
        if (d < Reach) { Halt(); return Leg.There; }
        if (d < _best - 0.04) { _best = d; _bestAt = time; }
        if (time - _bestAt > Patience) { Halt(); return Leg.Stuck; }
        double off = Math.IEEERemainder(Math.Atan2(to.Y, to.X) - yaw, 2 * Math.PI), sign = 1;
        if (backwards && Math.Abs(off) > Math.PI / 2) { sign = -1; off = Math.IEEERemainder(off + Math.PI, 2 * Math.PI); }
        ChassisParams c = _unit.Params.Chassis;
        double turn = 0.8 * c.TopTurn;
        _unit.Input.TurnRate = Math.Clamp(2.5 * off, -turn, turn);
        double v = Math.Min(0.7 * c.TopSpeed, 0.12 + 1.5 * d) * Math.Clamp((0.7 - Math.Abs(off)) / 0.4, 0, 1);
        _unit.Input.Velocity = new Vec2(sign * v, 0);
        if (Math.Abs(off) > 0.5) _bestAt = Math.Max(_bestAt, time - 0.6 * Patience); // turning is not being stuck
        return Leg.Going;
    }
}
