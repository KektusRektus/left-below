using System;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Firmware;

/// <summary>What takes the base station's orders on board, whatever the unit moves on: a hopper's go-to assist, everybody
/// else's pilot.</summary>
public static class Autopilot
{
    public static bool Can(IRobot r) => r is Hopper or WalkerRobot { Pilot: not null };

    /// <summary>What the base station has to know of it to find it a way.</summary>
    public static Footprint FootprintOf(IRobot r)
    {
        if (r is not WalkerRobot w) return new(0.12, 0.06, 0.45);
        ChassisParams c = w.Params.Chassis;
        double half = Math.Clamp(0.5 * c.BodySize.Y + 0.05, 0.12, 0.3);
        if (c is ScoutParams) return new(half + 0.05, 0.3, 0.95, true);
        if (c.Strafes) half += 0.06; // (its feet stand further out than its body)
        return new(half, c is RoverParams ? Math.Max(0.06, 0.6 * c.RideHeight) : 0.08, c.RideHeight + 0.5 * c.BodySize.Z + 0.08);
    }

    public static void Send(IRobot r, FlightOrder o, double time)
    {
        if (r is Hopper h) h.Assist.GoAlong(o.Path, time);
        else if (r is WalkerRobot { Pilot: { } p }) p.Take(o);
    }

    /// <summary>It is doing what it was told.</summary>
    public static bool Busy(IRobot r) => r switch
    {
        Hopper h => h.Assist.State == GoToState.Going && h.Recovery is not { State: RecoveryState.Retracing or RecoveryState.Listening },
        WalkerRobot { Pilot: { } p } => p.State == PilotState.Order,
        _ => false,
    };

    /// <summary>It looks for the radio by itself and hears nobody.</summary>
    public static bool Astray(IRobot r) => r switch
    {
        Hopper { Recovery: { State: RecoveryState.Retracing or RecoveryState.Listening } } => true,
        WalkerRobot { Pilot: { State: PilotState.ToSignal or PilotState.Lost } } => true,
        _ => false,
    };

    /// <summary>It gave up what it was told: something is in the way.</summary>
    public static bool Stuck(IRobot r, ref int seen)
    {
        if (r is Hopper h) return h.Assist.State == GoToState.Stuck;
        if (r is not WalkerRobot { Pilot: { } p }) return false;
        bool more = p.GivenUp > seen;
        seen = p.GivenUp;
        return more;
    }

    public static void Stop(IRobot r)
    {
        if (r is Hopper h) h.Assist.Cancel();
        else if (r is WalkerRobot { Pilot: { State: PilotState.Order } p }) p.Release();
    }
}
