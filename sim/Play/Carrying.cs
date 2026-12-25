using System;
using System.Collections.Generic;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Play;

/// <summary>Big units carry small ones on their backs: over what the small one cannot cross, down the lift, and with
/// their battery charged on the way.</summary>
public sealed partial class Expedition
{
    /// <summary>How near a small unit has to stand to be taken on [m].</summary>
    public const double DockReach = 1.2;
    /// <summary>The carrier charges what it carries [W].</summary>
    public const double DockPower = 15;

    /// <summary>The units on the back of <paramref name="u"/>.</summary>
    public List<TeamUnit> Aboard(TeamUnit u) => _team.FindAll(o => ReferenceEquals(o.Carrier, u));

    private static bool Ready(TeamUnit u) => !u.Out && !u.Lost && u.Ride is null && !u.Robot.Fallen;
    private static double Between(TeamUnit a, TeamUnit b) => ReferenceEquals(a.Site, b.Site) && Math.Abs(a.Robot.Position.Z - b.Robot.Position.Z) < 0.6
        ? MathUtil.Hypot(a.Robot.Position.X - b.Robot.Position.X, a.Robot.Position.Y - b.Robot.Position.Y) : double.PositiveInfinity;

    /// <summary>A small unit climbs onto the nearest big one with room; a big one takes on the small ones beside it, or
    /// sets down what it carries.</summary>
    public string Dock(TeamUnit u)
    {
        if (u.Carrier is { } on) return SetDown(on);
        if (!Ready(u)) return "Unit unable";
        if (u.Kind.Berths > 0)
        {
            if (Aboard(u).Count > 0) return SetDown(u);
            var near = _team.FindAll(o => o.Kind.Rides && o.Carrier is null && Ready(o) && Between(u, o) < DockReach);
            if (near.Count == 0) return "No dockable unit in reach";
            near.Sort((a, b) => Between(u, a) != Between(u, b) ? Between(u, a).CompareTo(Between(u, b)) : a.Index.CompareTo(b.Index));
            int n = Math.Min(near.Count, u.Kind.Berths);
            for (int i = 0; i < n; i++) TakeOn(u, near[i]);
            return n == 1 ? $"{near[0].Kind.Name} docked. Release: O" : $"{n} units docked. Release: O";
        }
        if (!u.Kind.Rides) return "No dock on this unit";
        TeamUnit? best = null;
        foreach (TeamUnit o in _team)
            if (o.Kind.Berths > Aboard(o).Count && Ready(o) && Between(u, o) < DockReach && (best is null || Between(u, o) < Between(u, best))) best = o;
        if (best is null) return "No carrier with a free berth in reach";
        TakeOn(best, u);
        return $"{u.Kind.Name} docked on {best.Kind.Name}";
    }

    /// <param name="quietly">Done before they went in.</param>
    private void TakeOn(TeamUnit carrier, TeamUnit small, bool quietly = false)
    {
        small.Site.World.Leave(small.Robot);
        small.Carrier = carrier;
        small.ChargedAt = carrier.Site.World.Time;
        if (!quietly) carrier.Site.World.Report(new WorldEvent(carrier.Site.World.Time, "dock", carrier.Robot.Position));
        Ride(carrier);
    }

    private string SetDown(TeamUnit carrier)
    {
        if (carrier.Ride is not null) return "Lift in motion";
        int n = 0;
        bool flies = false;
        foreach (TeamUnit s in Aboard(carrier))
        {
            if (Room(carrier) is not Vec2 at)
            {
                if (!carrier.Lost) return n > 0 ? "No clearance for second unit" : "No clearance";
                at = new Vec2(carrier.Robot.Position.X, carrier.Robot.Position.Y); // thrown off a wreck
            }
            PutDown(carrier, s, at);
            flies |= s.Robot is WalkerRobot { Drive: Robots.Locomotion.Scout };
            n++;
        }
        string fly = flies ? ". Drone takeoff: H or W" : "";
        return n == 1 ? $"Undocked. Control: TAB{fly}" : $"{n} units undocked. Control: TAB{fly}";
    }

    private static void PutDown(TeamUnit carrier, TeamUnit s, Vec2 at)
    {
        IRobot big = carrier.Robot, small = s.Robot;
        s.Carrier = null;
        World w = carrier.Site.World;
        double yaw = big.Attitude.Yaw, top = carrier.Site.Level.Terrain.TopAt(at.X, at.Y);
        w.SetBeside(big, small, at, yaw);
        w.Return(small);
        w.Report(new WorldEvent(w.Time, "undock", new Vec3(at.X, at.Y, top)));
    }

    /// <summary>A flat enough free spot next to the carrier, in front of it if there is one.</summary>
    private static Vec2? Room(TeamUnit carrier)
    {
        IRobot big = carrier.Robot;
        Terrain t = carrier.Site.Level.Terrain;
        double yaw = big.Attitude.Yaw, floor = big.Position.Z - ((WalkerRobot)big).Params.Chassis.RideHeight;
        Vec3 size = ((WalkerRobot)big).Params.Chassis.BodySize;
        for (double gap = 0.30; gap < 0.75; gap += 0.09)
            for (int k = 0; k < 12; k++)
            {
                double a = ((k + 1) / 2) * ((k & 1) == 0 ? 1 : -1) * Math.PI / 6, r = gap + 0.5 * (Math.Abs(Math.Cos(a)) * size.X + Math.Abs(Math.Sin(a)) * size.Y);
                var p = new Vec2(big.Position.X + r * Math.Cos(yaw + a), big.Position.Y + r * Math.Sin(yaw + a));
                bool free = true;
                foreach (IRobot o in carrier.Site.World.Units)
                    free &= ReferenceEquals(o, big) || MathUtil.Hypot(o.Position.X - p.X, o.Position.Y - p.Y) > 0.35;
                double z = t.Height(p.X, p.Y);
                free &= Math.Abs(z - floor) < 0.25;
                for (double x = -0.09; x < 0.1 && free; x += 0.09)
                    for (double y = -0.09; y < 0.1 && free; y += 0.09)
                        free = Math.Abs(t.Height(p.X + x, p.Y + y) - z) < 0.05 && !t.SolidAt(new Vec3(p.X + x, p.Y + y, z + 0.06)) && !t.SolidAt(new Vec3(p.X + x, p.Y + y, z + 0.2));
                // nothing between the two
                for (int i = 1; i < 6 && free; i++)
                {
                    double u = i / 6.0;
                    free = !t.SolidAt(new Vec3(big.Position.X + (p.X - big.Position.X) * u, big.Position.Y + (p.Y - big.Position.Y) * u, big.Position.Z + 0.03));
                }
                if (free) return p;
            }
        return null;
    }

    /// <summary>What is aboard goes where the carrier goes, and is charged.</summary>
    private void Ride(TeamUnit carrier)
    {
        List<TeamUnit> on = Aboard(carrier);
        if (on.Count == 0) return;
        IRobot big = carrier.Robot;
        Vec3 size = ((WalkerRobot)big).Params.Chassis.BodySize;
        Mat3 r = Mat3.FromQuat(big.Attitude);
        for (int i = 0; i < on.Count; i++)
        {
            double x = on.Count == 1 ? -0.1 * size.X : (i == 0 ? 0.12 : -0.32) * size.X;
            double up = 0.5 * size.Z + 0.01 + (on[i].Robot is Hopper h ? h.Params.LegExtended : ((WalkerRobot)on[i].Robot).Params.Chassis.RideHeight);
            on[i].Robot.Place(big.Position + r * new Vec3(x, 0, up), big.Attitude);
            double now = carrier.Site.World.Time, dt = Math.Max(0, now - on[i].ChargedAt);
            on[i].ChargedAt = now;
            if (on[i].Robot.Battery.Soc >= 1 || big.Battery.Soc < 0.1) continue;
            on[i].Robot.Battery.Charge(0.9 * DockPower * dt);
            if (!big.Battery.Fed) big.Battery.Charge(-DockPower * dt);
        }
    }

    /// <summary>The carrier came to another floor: what is aboard with it.</summary>
    private void BringAlong(TeamUnit carrier)
    {
        foreach (TeamUnit s in Aboard(carrier))
        {
            Enter(s, carrier.Site);
            carrier.Site.World.Leave(s.Robot);
            s.ChargedAt = carrier.Site.World.Time;
        }
        Ride(carrier);
    }
}
