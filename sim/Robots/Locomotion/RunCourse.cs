using System;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Robots.Locomotion;

/// <summary>
/// The test lab's round course, a corridor 2 m wide: a straight, a sharp corner, a short straight, another corner, a
/// ceiling that came down in three places, and back over a few low slabs. For the lab and the tests.
/// </summary>
public static class RunCourse
{
    public const double HalfX = 13, HalfY = 4, Wide = 2;
    public static readonly Vec2 Start = new(-HalfX + 1, -HalfY);
    private static readonly Vec2[] Corners = { new(HalfX, -HalfY), new(HalfX, HalfY), new(-HalfX, HalfY), new(-HalfX, -HalfY) };
    /// <summary>Once round [m].</summary>
    public const double Lap = 4 * (HalfX + HalfY);

    public static Terrain Build(int seed = 5)
    {
        var t = new Terrain(32, 0.05);
        double h = 0.45, w = Wide / 2, x = HalfX, y = HalfY;
        void Wall(double x0, double y0, double x1, double y1) => t.AddAabb(x0, y0, 0, x1, y1, h, Materials.Concrete, "wall");
        Wall(-x - w - 0.2, -y - w - 0.2, x + w + 0.2, -y - w);
        Wall(-x - w - 0.2, y + w, x + w + 0.2, y + w + 0.2);
        Wall(-x - w - 0.2, -y - w, -x - w, y + w);
        Wall(x + w, -y - w, x + w + 0.2, y + w);
        Wall(-x + w, -y + w, x - w, -y + w + 0.2);
        Wall(-x + w, y - w - 0.2, x - w, y - w);
        Wall(-x + w, -y + w + 0.2, -x + w + 0.2, y - w - 0.2);
        Wall(x - w - 0.2, -y + w + 0.2, x - w, y - w - 0.2);
        // where the ceiling came down
        var r = new Rng(seed);
        foreach (double at in new[] { 8.0, 6.7, 5.6, 0.6, -0.8, -6.4, -7.6 })
            Rubble.Heap(t, new Rng((int)(r.NextDouble() * 1e6)), new Vec2(at, y - 0.45 + 0.9 * r.NextDouble()), 0.4, 0, 11, 0.36,
                Rubble.Stuff.Concrete, (px, py, _) => t.TopAt(px, py) < 0.15);
        // low slabs across the way back
        foreach (var (at, high) in new[] { (1.5, 0.03), (0.3, 0.05), (-1.2, 0.04) })
            t.AddAabb(-x - w, at - 0.2, 0, -x + w, at + 0.2, high, Materials.Concrete, "slab");
        t.BuildGrid();
        return t;
    }

    /// <summary>Somebody at the sticks who drives round it: holds full speed on a straight, turns into the corners, backs off
    /// and tries another side where it gets stuck.</summary>
    public sealed class Driver
    {
        private readonly ILocomotion _d;
        private readonly Rng _rng;
        private Vec2 _was;
        private double _stuck, _side, _back;
        private int _to;

        public Driver(ILocomotion d, int seed) => (_d, _rng, _was) = (d, new Rng(seed), new Vec2(d.Position.X, d.Position.Y));

        /// <summary>Whole legs of the course behind it (four are a lap).</summary>
        public int Legs { get; private set; }
        /// <summary>As much of full speed as it asks for on a straight.</summary>
        public double Eager { get; set; } = 1;
        /// <summary>It dares it: runs over what is low.</summary>
        public bool Bold { get; set; }

        /// <summary>Sets the sticks; call it every <paramref name="dt"/> seconds.</summary>
        public void Steer(double dt)
        {
            Vec2 at = new(_d.Position.X, _d.Position.Y), to = Corners[_to], from = Corners[(_to + 3) % 4];
            double len = (to - from).Length, along = ((at.X - from.X) * (to.X - from.X) + (at.Y - from.Y) * (to.Y - from.Y)) / len;
            Vec2 dir = (to - from) * (1 / len), left = new(-dir.Y, dir.X);
            if (len - along < 0.7) { _to = (_to + 1) % 4; Legs++; (_side, _back, _stuck) = (0, 0, 0); return; }
            // a point on the line some way ahead, moved to a side where that got it out
            double across = (at.X - from.X) * left.X + (at.Y - from.Y) * left.Y;
            double want = Math.Atan2(dir.Y, dir.X) + MathUtil.Clamp(0.9 * (_side - across), -0.7, 0.7), yaw = _d.Attitude.Yaw;
            double err = Math.Atan2(Math.Sin(want - yaw), Math.Cos(want - yaw));
            ChassisParams c = _d.Chassis;
            double fast = c.RunSpeed * Eager, v = Math.Abs(err) < 0.35 ? fast : Math.Abs(err) < 0.9 ? Math.Min(fast, c.TopSpeed) : 0.4 * c.TopSpeed;
            _stuck = (at - _was).Length < 0.1 * c.CarefulSpeed * dt ? _stuck + dt : Math.Max(0, _stuck - 0.5 * dt);
            _was = at;
            if (_stuck > 2.5) (_stuck, _back, _side) = (0, 1.5, -0.6 + 1.2 * _rng.NextDouble());
            _back -= dt;
            _d.Input.Bold = Bold && _back <= 0;
            _d.Input.Velocity = new Vec2(_back > 0 ? -c.CarefulSpeed : v, 0);
            _d.Input.TurnRate = _back > 0 ? 0 : MathUtil.Clamp(3 * err, -c.TopTurn, c.TopTurn);
        }
    }
}
