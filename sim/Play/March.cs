using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Play;

/// <summary>
/// The chosen team on its way over open ground into the bunker's door, one after another: what the operator watches in
/// the intro. The same bodies and controllers as in a run, so everybody moves as it will below. North (+y) is the door.
/// </summary>
public sealed class March
{
    /// <summary>One of the team on its way.</summary>
    public sealed class Marcher
    {
        public required Crew Crew { get; init; }
        public required IRobot Robot { get; init; }
        /// <summary>When it is to be in the door [s].</summary>
        public required double Due { get; init; }
        /// <summary>Where across the door it goes in [m].</summary>
        public required double Lane { get; init; }
        public bool Inside { get; internal set; }
    }

    /// <summary>They stand until then [s].</summary>
    public const double Go = 2.2;
    /// <summary>One goes in this long after the other [s].</summary>
    public const double Apart = 1.3;
    /// <summary>A hopper's pace over open ground at two thirds of the stick [m/s].</summary>
    private const double HopperPace = 0.3;

    private readonly double _door;
    private readonly List<Marcher> _team = new();

    /// <param name="door">How far north the door is [m] (the ground reaches 30 m).</param>
    /// <param name="last">When the last one is in it [s].</param>
    public March(PlaySetup setup, double door, double last)
    {
        _door = door;
        var ground = new Terrain(60, 0.1);
        ground.BuildGrid();
        World = new World(ground);
        IReadOnlyList<Crew> crew = setup.Team;
        for (int i = 0; i < crew.Count; i++)
        {
            WalkerParams? outfit = setup.OutfitOf(crew[i]);
            double due = last - Apart * (crew.Count - 1 - i), side = i % 2 == 0 ? 1 : -1;
            double pace = outfit is null ? HopperPace : 0.68 * outfit.Chassis.TopSpeed;
            // the slower, the nearer it was let out; side by side, not in each other's way
            var at = new Vec2((crew.Count == 1 ? 0.4 : 0.55 + 0.35 * (i / 2)) * side, door - pace * (due - Go));
            var rng = new Rng(3 + 1009 * i);
            _team.Add(new Marcher
            {
                Crew = crew[i], Due = due, Lane = crew.Count == 1 ? 0 : 0.35 * side,
                Robot = outfit is null
                    ? World.AddHopper(new HopperParams(), rng, at)
                    : World.AddWalker(outfit, rng, at, lidarRng: crew[i].Unit.Lidar ? new Rng(5 + 1009 * i) : null),
            });
        }
    }

    public World World { get; }
    public IReadOnlyList<Marcher> Team => _team;

    /// <summary>Goes on by <paramref name="seconds"/> (a frame's worth).</summary>
    public void Run(double seconds)
    {
        foreach (Marcher m in _team) Steer(m);
        World.Run(seconds);
    }

    private void Steer(Marcher m)
    {
        Vec3 p = m.Robot.Position;
        m.Inside |= p.Y > _door;
        // on through the door, and a little further in the dark
        bool walk = World.Time > Go && p.Y < _door + 1;
        double left = _door - p.Y, across = MathUtil.Clamp(m.Lane - p.X, -1, 1);
        double heading = Math.Atan2(Math.Max(1.2, 0.5 * left), across);
        if (m.Robot is Hopper h)
        {
            double push = m.Inside ? 0.75 : MathUtil.Clamp(0.67 * left / Math.Max(0.3, m.Due - World.Time) / HopperPace, 0.35, 1);
            h.Input.StickWorld = walk ? new Vec2(Math.Cos(heading), Math.Sin(heading)) * push : new Vec2(0, 0);
            return;
        }
        var w = (WalkerRobot)m.Robot;
        double top = w.Params.Chassis.TopSpeed, need = m.Inside ? top : left / Math.Max(0.3, m.Due - World.Time);
        double off = heading - w.Attitude.Yaw;
        off = Math.Atan2(Math.Sin(off), Math.Cos(off));
        w.Input.Velocity = new Vec2(walk ? MathUtil.Clamp(need, 0.35 * top, top) * Math.Max(0.2, Math.Cos(off)) : 0, 0);
        w.Input.TurnRate = walk ? MathUtil.Clamp(1.5 * off, -0.5 * w.Params.Chassis.TopTurn, 0.5 * w.Params.Chassis.TopTurn) : 0;
    }
}
