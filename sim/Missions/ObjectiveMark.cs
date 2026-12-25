using System;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Missions;

/// <summary>Something the job is about and where the client says it is: a box round it, for the map and for the recogniser of
/// the cameras. What the operator gets of it is <see cref="Play.Expedition.Told"/>.</summary>
/// <param name="Half">Half of its size each way [m].</param>
/// <param name="Area">Not there but somewhere this near to it [m] (0: right there).</param>
public sealed record ObjectiveMark(string Name, Vec3 Center, Vec3 Half, double Yaw = 0, double Area = 0)
{
    public bool Rough => Area > 0;
}

/// <summary>The things a unit has to find and work on. They are made of solids, so every sensor sees them, and none of the
/// furniture looks like them.</summary>
public static class MissionProps
{
    public static readonly Vec3 BreakerSize = new(0.45, 0.28, 0.95), FileSize = new(0.46, 0.40, 0.66);
    /// <summary>The lever of a breaker over the floor [m] (low enough for a small arm), and how far it stands out.</summary>
    public const double LeverAt = 0.32, LeverOut = 0.10;

    /// <summary>A breaker's lever hangs while it is open and stands up, with a lamp over it, once it is closed.</summary>
    public sealed record Lever(int[] Open, int[] Closed, Vec3[] OpenAt, Vec3[] ClosedAt)
    {
        /// <summary>Where a hand takes it.</summary>
        public Vec3 Grip => OpenAt[1];
        internal void Set(Terrain t, bool on)
        {
            for (int i = 0; i < Open.Length; i++) t.MovePrim(Open[i], on ? OpenAt[i] with { Z = DoorPlanner.Parked } : OpenAt[i]);
            for (int i = 0; i < Closed.Length; i++) t.MovePrim(Closed[i], on ? ClosedAt[i] : ClosedAt[i] with { Z = DoorPlanner.Parked });
        }
    }

    /// <summary>A switch box as tall as a man's chest: a dark panel, a yellow plate and a yellow lever on its front.</summary>
    public static Lever Breaker(Terrain t, Vec3 foot, double yaw)
    {
        yaw = Front(t, foot, yaw);
        Mat3 r = Mat3.FromYawPitchRoll(yaw, 0, 0);
        double f = BreakerSize.Y / 2;
        int Box(Vec3 at, Vec3 size, int material) => t.AddBox(foot + r * at, size, r, material, "breaker");
        Box(new Vec3(0, 0, BreakerSize.Z / 2), BreakerSize, Materials.PaintedSteel);
        Box(new Vec3(0, f + 0.008, LeverAt), new Vec3(0.34, 0.016, 0.40), Materials.Rubber);
        Box(new Vec3(0, f + 0.006, 0.72), new Vec3(0.24, 0.012, 0.18), Materials.Sign);
        foreach (int side in new[] { -1, 1 }) Box(new Vec3(side * 0.055, f + 0.03, LeverAt), new Vec3(0.02, 0.05, 0.08), Materials.RustySteel);
        // (parts that move wait under the floor)
        (int[], Vec3[]) Handle(bool on)
        {
            Vec3 pin = new(0, f + 0.035, LeverAt), end = pin + new Vec3(0, LeverOut * 0.8, on ? 0.16 : -0.16), mid = foot + r * ((pin + end) * 0.5), grip = foot + r * end;
            var prims = new System.Collections.Generic.List<int>
            {
                t.AddCylinder(mid with { Z = DoorPlanner.Parked }, r * (end - pin).Normalized(), 0.013, (end - pin).Length, Materials.Sign, "breaker"),
                t.AddCylinder(grip with { Z = DoorPlanner.Parked }, r * Vec3.UnitX, 0.017, 0.12, Materials.Sign, "breaker"),
            };
            var home = new System.Collections.Generic.List<Vec3> { mid, grip };
            if (on)
            {
                Vec3 lamp = foot + r * new Vec3(0.12, f + 0.02, LeverAt + 0.14);
                prims.Add(t.AddBox(lamp with { Z = DoorPlanner.Parked }, new Vec3(0.03, 0.02, 0.03), r, Materials.Lamp, "breaker"));
                home.Add(lamp);
            }
            return (prims.ToArray(), home.ToArray());
        }
        var (open, openAt) = Handle(false);
        var (closed, closedAt) = Handle(true);
        var lever = new Lever(open, closed, openAt, closedAt);
        lever.Set(t, false);
        return lever;
    }

    public static readonly Vec3 TransmitterSize = new(0.30, 0.20, 0.24);

    /// <summary>A field transmitter on the floor: a box with a carrying handle, a whip and a lamp that is on.</summary>
    /// <returns>The middle of its box.</returns>
    public static Vec3 Transmitter(Terrain t, Vec3 foot, double yaw)
    {
        yaw = Front(t, foot, yaw);
        Mat3 r = Mat3.FromYawPitchRoll(yaw, 0, 0);
        Vec3 s = TransmitterSize;
        void Box(Vec3 at, Vec3 size, int material) => t.AddBox(foot + r * at, size, r, material, "transmitter");
        Box(new Vec3(0, 0, s.Z / 2), s, Materials.PaintedSteel);
        Box(new Vec3(-0.05, s.Y / 2 + 0.005, 0.13), new Vec3(0.14, 0.01, 0.12), Materials.Rubber);
        Box(new Vec3(0.09, s.Y / 2 + 0.008, 0.16), new Vec3(0.03, 0.016, 0.03), Materials.Lamp);
        foreach (int side in new[] { -1, 1 }) Box(new Vec3(side * 0.08, 0, s.Z + 0.02), new Vec3(0.012, 0.02, 0.04), Materials.RustySteel);
        Box(new Vec3(0, 0, s.Z + 0.045), new Vec3(0.18, 0.02, 0.014), Materials.RustySteel);
        t.AddThin(foot + r * new Vec3(-0.12, -0.06, s.Z), foot + r * new Vec3(-0.15, -0.08, s.Z + 0.75), 0.004, Materials.RustySteel, "transmitter");
        // a cable to a battery beside it
        Box(new Vec3(0.27, -0.02, 0.05), new Vec3(0.14, 0.10, 0.10), Materials.Rubber);
        t.AddThin(foot + r * new Vec3(0.15, -0.02, 0.05), foot + r * new Vec3(0.21, -0.02, 0.09), 0.004, Materials.Rubber, "transmitter");
        return foot + new Vec3(0, 0, s.Z / 2);
    }

    /// <summary>A filing cabinet with its bottom drawer pulled out, papers in it and on the floor in front.</summary>
    /// <returns>The middle of the drawer.</returns>
    public static Vec3 Files(Terrain t, Vec3 foot, double yaw)
    {
        yaw = Front(t, foot, yaw);
        Mat3 r = Mat3.FromYawPitchRoll(yaw, 0, 0);
        double f = FileSize.Y / 2;
        void Box(Vec3 at, Vec3 size, int material, double turn = 0) => t.AddBox(foot + r * at, size, turn == 0 ? r : r * Mat3.FromYawPitchRoll(turn, 0, 0), material, "papers");
        Box(new Vec3(0, 0, FileSize.Z / 2), FileSize, Materials.PaintedSteel);
        for (int i = 0; i < 2; i++)
        {
            Box(new Vec3(0, f + 0.006, 0.33 + 0.20 * i), new Vec3(0.42, 0.012, 0.18), Materials.PaintedSteel);
            Box(new Vec3(0, f + 0.02, 0.36 + 0.20 * i), new Vec3(0.12, 0.02, 0.02), Materials.RustySteel);
        }
        // the drawer and what stands in it
        Box(new Vec3(0, f + 0.09, 0.06), new Vec3(0.40, 0.18, 0.015), Materials.PaintedSteel);
        foreach (int side in new[] { -1, 1 }) Box(new Vec3(side * 0.195, f + 0.09, 0.12), new Vec3(0.012, 0.18, 0.12), Materials.PaintedSteel);
        Box(new Vec3(0, f + 0.186, 0.13), new Vec3(0.42, 0.012, 0.18), Materials.PaintedSteel);
        Box(new Vec3(0, f + 0.20, 0.15), new Vec3(0.12, 0.02, 0.02), Materials.RustySteel);
        for (int i = 0; i < 5; i++) Box(new Vec3(0, f + 0.03 + 0.03 * i, 0.145 + 0.012 * (i % 3)), new Vec3(0.34, 0.012, 0.16), i % 2 == 0 ? Materials.Concrete : Materials.Wood);
        Box(new Vec3(-0.10, f + 0.32, 0.006), new Vec3(0.21, 0.30, 0.008), Materials.Concrete, 0.5);
        Box(new Vec3(0.13, f + 0.28, 0.004), new Vec3(0.21, 0.30, 0.006), Materials.Concrete, -0.3);
        return foot + r * new Vec3(0, f + 0.10, 0.20);
    }

    /// <summary>The way of the four that has the most room before it: there the front is.</summary>
    private static double Front(Terrain t, Vec3 foot, double yaw)
    {
        double best = -1, at = yaw;
        for (int k = 0; k < 4; k++)
        {
            double a = yaw + k * Math.PI / 2, free = 0;
            foreach (double z in new[] { 0.25, 0.6 })
                foreach (double off in new[] { -0.3, 0, 0.3 })
                    free += Math.Max(0, t.Raycast(foot + new Vec3(0, 0, z), new Vec3(-Math.Sin(a + off), Math.Cos(a + off), 0), 2.5) is var d && d < 0 ? 2.5 : d);
            if (free > best + 1e-6) (best, at) = (free, a);
        }
        return at;
    }
}
