using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;

namespace LeftBelow.Tests.Looks;

/// <summary>The drawn undercarriages: they fit what the unit really is, at every size the editor allows.</summary>
public class ChassisModelTests
{
    public static IEnumerable<object[]> Every()
    {
        foreach (UndercarriageType t in UndercarriageType.All)
            for (int i = 0; i < 3; i++) yield return new object[] { t.Kind, i };
    }

    private static ChassisParams Sized(UndercarriageKind kind, int size)
    {
        UndercarriageType t = UndercarriageType.Of(kind);
        double Of(SizeRange r) => size == 0 ? r.Low : size == 1 ? r.Standard : r.High;
        return t.Build(Of(t.Length), Of(t.Width), Of(t.Height), Of(t.Size), t.Standard.BodyMass, Vec3.Zero);
    }

    private static (Vec3[] At, Mat3[] Turn) Posed(ChassisModel m, IReadOnlyList<Vec3> feet, ChassisMotion motion = default)
    {
        var at = new Vec3[m.Joints];
        var turn = new Mat3[m.Joints];
        m.Pose(feet, motion, at, turn);
        return (at, turn);
    }

    private static IEnumerable<Vec3> Corners(ModelPart p, Vec3[] at, Mat3[] turn)
    {
        BodyPart s = p.Shape;
        if (s.Shape == PartShape.Cylinder)
        {
            Vec3 d = (s.B - s.A).Normalized(), u = Vec3.Cross(d, Math.Abs(d.X) < 0.9 ? Vec3.UnitX : Vec3.UnitY).Normalized(), v = Vec3.Cross(d, u);
            for (int i = 0; i < 16; i++)
                foreach (Vec3 e in new[] { s.A, s.B }) yield return at[p.Joint] + turn[p.Joint] * (e + (u * Math.Cos(i * Math.Tau / 16) + v * Math.Sin(i * Math.Tau / 16)) * s.Radius);
            yield break;
        }
        for (int i = 0; i < 8; i++) yield return at[p.Joint] + turn[p.Joint] * (s.A + new Vec3(((i & 1) - 0.5) * s.Size.X, ((i >> 1 & 1) - 0.5) * s.Size.Y, ((i >> 2 & 1) - 0.5) * s.Size.Z));
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void It_stands_on_the_floor_and_leaves_the_deck_free(UndercarriageKind kind, int size)
    {
        ChassisParams c = Sized(kind, size);
        var m = new ChassisModel(c);
        var (at, turn) = Posed(m, Array.Empty<Vec3>());
        Vec3 b = c.BodySize;
        double low = 1;
        foreach (ModelPart p in m.Parts)
            foreach (Vec3 q in Corners(p, at, turn))
            {
                Assert.True(double.IsFinite(q.X + q.Y + q.Z));
                low = Math.Min(low, q.Z);
                // modules stand here
                if (kind != UndercarriageKind.Rotors) Assert.False(Math.Abs(q.X) < 0.40 * b.X && Math.Abs(q.Y) < 0.40 * b.Y && q.Z > b.Z / 2 + 0.0055, $"{kind}: something stands on the deck at {q.X:F3} {q.Y:F3} {q.Z:F3}");
            }
        Assert.InRange(low, -c.RideHeight - 0.004, -c.RideHeight + 0.004);
    }

    [Fact]
    public void Legs_end_where_the_feet_are()
    {
        foreach (ChassisParams c in new ChassisParams[] { new QuadrupedParams(), HeavyParams.Standard, StepperParams.Hexapod, StepperParams.Biped })
        {
            Vec3[] feet = c.LegLines(Array.Empty<Vec3>()).Select((l, i) => l.Foot + new Vec3(0.02 * (i % 2), 0.01, 0.02)).ToArray();
            var m = new ChassisModel(c);
            var (at, turn) = Posed(m, feet);
            foreach (Vec3 f in feet)
            {
                double near = m.Parts.SelectMany(p => Corners(p, at, turn)).Min(q => (q - f).Length);
                Assert.True(near < 0.02, $"{c.Name}: {near * 1000:F0} mm from a foot to the nearest shape");
            }
            foreach (Mat3 r in turn) Assert.InRange(Vec3.Dot(Vec3.Cross(r * Vec3.UnitX, r * Vec3.UnitY), r * Vec3.UnitZ), 0.999, 1.001);
        }
    }

    [Fact]
    public void Wheels_turn_and_the_belt_runs_as_far_as_the_unit_goes()
    {
        var rover = new ChassisModel(RoverParams.Wheeled);
        double r = RoverParams.Wheeled.Wheels[0].Radius;
        var (_, a) = Posed(rover, Array.Empty<Vec3>());
        var (_, b) = Posed(rover, Array.Empty<Vec3>(), new ChassisMotion(0.5 * Math.PI * r, 0, 0));
        int turned = 0;
        for (int i = 0; i < a.Length; i++)
        {
            Vec3 was = a[i] * Vec3.UnitZ, now = b[i] * Vec3.UnitZ;
            if ((was - now).Length < 1e-6) continue;
            turned++;
            Assert.True(now.X > 0.999, "the top of a wheel goes forward");
        }
        Assert.Equal(2, turned); // the two on the left

        var tracks = new ChassisModel(RoverParams.TrackedUnit);
        var (p0, _) = Posed(tracks, Array.Empty<Vec3>());
        var (p1, _) = Posed(tracks, Array.Empty<Vec3>(), new ChassisMotion(0.004, 0.004, 0));
        double floor = -RoverParams.TrackedUnit.RideHeight;
        int down = 0;
        for (int i = 1; i < p0.Length; i++)
        {
            if (p0[i].Z > floor + 0.006 || p1[i].Z > floor + 0.006 || Math.Abs(p0[i].X) > 0.10) continue;
            down++;
            Assert.InRange(p1[i].X - p0[i].X, -0.0041, -0.0039); // links on the ground stay where they are on it
        }
        Assert.True(down >= 12, $"{down} links on the ground");
    }

    [Fact]
    public void A_ray_finds_the_same_shape_with_and_without_the_shortcut_by_joints()
    {
        foreach (ChassisParams c in new ChassisParams[] { new QuadrupedParams(), RoverParams.TrackedUnit, ScoutParams.Whoop })
        {
            var m = new ChassisModel(c);
            var (at, turn) = Posed(m, Array.Empty<Vec3>(), new ChassisMotion(0.01, 0.02, 0.3));
            var rng = new Rng(5);
            int hits = 0;
            for (int k = 0; k < 4000; k++)
            {
                double yaw = Math.Tau * rng.NextDouble(), up = rng.NextDouble() - 0.3;
                Vec3 o = new Vec3(Math.Cos(yaw), Math.Sin(yaw), up) * 0.8;
                Vec3 d = (new Vec3(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5) * (0.9 * c.BodySize.X) - o).Normalized();
                double best = 5, slow = 5;
                int paint = m.Shapes.Hit(at, turn, o, d, ref best, out _);
                foreach (ModelPart p in m.Parts)
                {
                    Vec3 oo = turn[p.Joint].TransposeMultiply(o - at[p.Joint]), dd = turn[p.Joint].TransposeMultiply(d);
                    if (p.Shape.Shape == PartShape.Box ? Geometry.RayBox(oo, dd, p.Shape.A, p.Shape.Size * 0.5, slow, out double t, out _) : Geometry.RayRod(oo, dd, p.Shape.A, p.Shape.B, p.Shape.Radius, slow, out t, out _)) slow = t;
                }
                Assert.Equal(slow, best, 9);
                Assert.Equal(slow < 5, paint != 0);
                if (paint != 0) hits++;
            }
            Assert.True(hits > 400, $"{c.Name}: {hits}");
        }
    }

    [Fact]
    public void The_hopper_stands_on_its_leg()
    {
        var m = new ChassisModel(new HopperParams());
        foreach (double l in new[] { 0.075, 0.10 })
        {
            var (at, turn) = Posed(m, new[] { new Vec3(0.004, 0, -l) });
            Assert.InRange(m.Parts.SelectMany(p => Corners(p, at, turn)).Min(q => q.Z), -l - 0.004, -l + 0.001);
        }
    }
}
