using System;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Design;

/// <summary>What a built unit does on the test track: how fast it really goes and turns, the highest step it gets over
/// and the steepest ramp it climbs. Null steps or ramps: it flies.</summary>
public sealed record DesignTrial(double Speed, double Turn, double? Step, double? Ramp, bool Fell)
{
    private static readonly double[] Steps = { 0.02, 0.04, 0.06, 0.08, 0.10 };
    private static readonly double[] Ramps = { 5, 10, 15, 20, 25 };

    /// <summary>Drives the unit (a few seconds of computing; safe on another thread).</summary>
    public static DesignTrial Run(WalkerParams unit)
    {
        bool fell = false, flies = unit.Chassis is ScoutParams;
        var (w, u) = Track(unit, _ => { });
        w.Run(1);
        u.Input.Velocity = new Vec2(unit.Chassis.TopSpeed, 0);
        w.Run(1.5);
        double x0 = u.Position.X;
        w.Run(3);
        fell |= u.Fallen;
        double speed = (u.Position.X - x0) / 3;
        u.Input.Velocity = new Vec2(0, 0);
        u.Input.TurnRate = unit.Chassis.TopTurn;
        w.Run(1);
        double turned = 0, last = u.Attitude.Yaw;
        for (int i = 0; i < 30; i++)
        {
            w.Run(0.1);
            double y = u.Attitude.Yaw;
            turned += Math.Atan2(Math.Sin(y - last), Math.Cos(y - last));
            last = y;
        }
        fell |= u.Fallen;
        if (flies) return new DesignTrial(speed, turned / 3, null, null, fell);

        double step = 0, ramp = 0;
        foreach (double h in Steps)
        {
            if (!Reaches(unit, t => t.AddBox(new Vec3(2, 0, h / 2), new Vec3(2.8, 4, h), Materials.Concrete, "step"), 1.2)) break;
            step = h;
        }
        foreach (double deg in Ramps)
        {
            double a = deg * MathUtil.Deg, l = 3;
            // its top face starts on the floor at x = 0.6
            var up = new Vec3(-Math.Sin(a), 0, Math.Cos(a));
            Vec3 mid = new Vec3(0.6, 0, 0) + new Vec3(Math.Cos(a), 0, Math.Sin(a)) * (l / 2) - up * 0.1;
            if (!Reaches(unit, t => t.AddBox(mid, new Vec3(l, 4, 0.2), Materials.Concrete, "ramp", 0, -a), 1.6)) break;
            ramp = deg;
        }
        return new DesignTrial(speed, turned / 3, step, ramp, fell);
    }

    private static bool Reaches(WalkerParams unit, Action<Terrain> build, double goal)
    {
        var (w, u) = Track(unit, build);
        w.Run(0.5);
        u.Input.Velocity = new Vec2(unit.Chassis.TopSpeed, 0);
        double limit = 6 + goal / unit.Chassis.CarefulSpeed;
        for (double t = 0; t < limit; t += 0.25)
        {
            w.Run(0.25);
            if (u.Fallen) return false;
            if (u.Position.X > goal) return Math.Abs(u.Position.Y) < 1.5;
        }
        return false;
    }

    private static (World, WalkerRobot) Track(WalkerParams unit, Action<Terrain> build)
    {
        var t = new Terrain(12, 0.05);
        build(t);
        t.BuildGrid();
        var w = new World(t);
        return (w, w.AddWalker(unit, new Rng(3), new Vec2(0, 0), 0));
    }
}
