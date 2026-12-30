using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Looks;

/// <summary>What of an undercarriage moves besides its feet.</summary>
/// <param name="Left">How far the wheels or the belt of each side have rolled [m].</param>
/// <param name="Rotor">Angle of the rotors [rad].</param>
public readonly record struct ChassisMotion(double Left, double Right, double Rotor)
{
    /// <summary>How its back is bent.</summary>
    public SpineBend Spine { get; init; }
}

/// <summary>
/// How the operator's own units are built: simple shapes on joints in the body frame (x ahead, y left, z up), sized after
/// the undercarriage's data so that a stretched one from the editor gets its own. Cameras of the other units, the true
/// view, the intro and the editor draw this; bodies bump and ranging sensors measure with the few shapes of
/// <see cref="ChassisParams.Parts"/>, and nothing here changes how a unit moves.
/// </summary>
/// <remarks>The deck stays flat and free: modules stand on it, the head sits in the middle of the front.</remarks>
public sealed class ChassisModel
{
    private enum Moves { Fixed, Thigh, Shank, Foot, Wheel, Belt, Rotor, Upper, Lower, Coil, Rear }
    private readonly record struct Joint(Moves How, Vec3 At, Mat3 Turn, int Index, double Phase);

    private readonly List<ModelPart> _parts = new();
    private readonly List<Joint> _joints = new() { new(Moves.Fixed, Vec3.Zero, Mat3.Identity, 0, 0) };
    private readonly ChassisParams? _chassis;
    private JointedShapes? _shapes;

    public IReadOnlyList<ModelPart> Parts => _parts;
    public int Joints => _joints.Count;
    public JointedShapes Shapes => _shapes ??= new JointedShapes(_parts);

    private const int Mark = 1 << 24;
    private static readonly int Shell = Paints.Shell, Dark = Paints.Limb, Pale = Paints.WalkerLeg, Frame = 0x4B4E53 | Mark, Steel = 0xA2A6A9 | Mark, Rubber = 0x1A1A1C | Mark,
        Accent = 0xC96F14 | Mark, Glass = 0x15242D | Mark, Bright = 0xDDE2E4 | Mark, Copper = 0x8A5A32 | Mark, Green = 0x30C850 | Mark;

    public ChassisModel(ChassisParams c)
    {
        _chassis = c;
        switch (c)
        {
            case HeavyParams h: Four(h.BodySize, h.LegLines(Array.Empty<Vec3>()), h.Small.Segment * h.Scale, heavy: true, null); break;
            case QuadrupedParams q: Four(q.BodySize, q.LegLines(Array.Empty<Vec3>()), q.Segment, heavy: false, q.SpineJoint); break;
            case RoverParams { Tracked: true } r: Tracks(r); break;
            case RoverParams r: Rover(r); break;
            case StepperParams { Balancing: true } s: Biped(s); break;
            case StepperParams s: Hexapod(s); break;
            case ScoutParams s: Scout(s); break;
        }
        Sort();
    }

    public ChassisModel(HopperParams p)
    {
        Hopper(p);
        Sort();
    }

    /// <summary>Shapes of one joint next to each other (rays skip a joint as a whole).</summary>
    private void Sort()
    {
        var by = new List<ModelPart>[_joints.Count];
        foreach (ModelPart p in _parts) (by[p.Joint] ??= new()).Add(p);
        _parts.Clear();
        foreach (List<ModelPart>? l in by) if (l is not null) _parts.AddRange(l);
    }

    // ---------------------------------------------------------------- building blocks

    private int Add(Moves how, Vec3 at, Mat3 turn, int index = 0, double phase = 0)
    {
        _joints.Add(new(how, at, turn, index, phase));
        return _joints.Count - 1;
    }

    private int Fixed(Vec3 at, double yaw, double pitch, double roll) => Add(Moves.Fixed, at, Mat3.FromYawPitchRoll(yaw, pitch, roll));

    private void Box(int joint, Vec3 at, double lx, double ly, double lz, int paint, int of = 0) => _parts.Add(new(joint, BodyPart.Box(at, new Vec3(lx, ly, lz)), paint) { Of = of });
    private void Rod(int joint, Vec3 a, Vec3 b, double r, int paint, int of = 0) => _parts.Add(new(joint, BodyPart.Rod(a, b, r), paint) { Of = of });
    /// <summary>A disc or drum round the joint's y axis.</summary>
    private void Drum(int joint, Vec3 at, double half, double r, int paint) => Rod(joint, at - new Vec3(0, half, 0), at + new Vec3(0, half, 0), r, paint);

    private static readonly int[] Sides = { 1, -1 };

    /// <summary>The hull all bigger units share: a dark tub, a deck with rails, leaning side plates, a sloped nose with
    /// lamps either side of the head, a tail with fins, handle, aerial and a status light.</summary>
    /// <param name="sides">Length of the side plates [m].</param>
    private void Hull(Vec3 m, Vec3 size, double sides, double u)
    {
        double x = size.X / 2, y = size.Y / 2, z = size.Z / 2;
        Box(0, m + new Vec3(0, 0, -0.10 * z), size.X - 0.026 * u, size.Y - 0.034 * u, 1.62 * z, Dark);
        Box(0, m + new Vec3(-0.004 * u, 0, z - 0.006 * u), size.X - 0.030 * u, size.Y - 0.016 * u, 0.009 * u, Shell);
        foreach (int s in Sides)
        {
            Box(0, m + new Vec3(-0.004 * u, 0.62 * y * s, z - 0.003 * u), size.X - 0.050 * u, 0.007 * u, 0.006 * u, Frame); // rail
            int side = Fixed(m + new Vec3(0, s * (y - 0.009 * u), 0), 0, 0, s * 0.20);
            Box(side, Vec3.Zero, sides, 0.007 * u, 1.55 * z, Shell);
            Box(side, new Vec3(-0.30 * sides, 0.001 * u * s, 0), 0.10 * sides, 0.008 * u, 1.55 * z, Accent);
            for (int i = 0; i < 3; i++) Box(side, new Vec3((0.10 + 0.11 * i) * sides, 0.001 * u * s, 0.10 * z), 0.05 * sides, 0.008 * u, 0.75 * z, Dark); // louvres
            foreach (int e in Sides) Rod(side, new Vec3(0.46 * sides * e, -0.004 * u * s, 0.5 * z), new Vec3(0.46 * sides * e, 0.006 * u * s, 0.5 * z), 0.0035 * u, Steel);
            // lamps
            Rod(0, m + new Vec3(x - 0.020 * u, s * (y - 0.024 * u), 0.10 * z), m + new Vec3(x - 0.001 * u, s * (y - 0.024 * u), 0.10 * z), 0.012 * u, Frame);
            Rod(0, m + new Vec3(x - 0.004 * u, s * (y - 0.024 * u), 0.10 * z), m + new Vec3(x + 0.0005 * u, s * (y - 0.024 * u), 0.10 * z), 0.009 * u, Bright);
            // handle
            Rod(0, m + new Vec3(-x + 0.014 * u, 0.45 * y * s, 0.62 * z), m + new Vec3(-x - 0.012 * u, 0.45 * y * s, 0.62 * z), 0.0035 * u, Steel);
        }
        Rod(0, m + new Vec3(-x - 0.012 * u, -0.45 * y, 0.62 * z), m + new Vec3(-x - 0.012 * u, 0.45 * y, 0.62 * z), 0.0045 * u, Accent);
        int nose = Fixed(m + new Vec3(x - 0.014 * u, 0, -0.35 * z), 0, 0.42, 0), brow = Fixed(m + new Vec3(x - 0.016 * u, 0, 0.62 * z), 0, -0.62, 0);
        Box(nose, Vec3.Zero, 0.008 * u, size.Y - 0.050 * u, 1.05 * z, Shell);
        Box(brow, Vec3.Zero, 0.008 * u, size.Y - 0.022 * u, 0.60 * z, Shell);
        for (int i = -3; i <= 3; i++) Box(0, m + new Vec3(-x + 0.008 * u, 0.24 * y * i, -0.20 * z), 0.014 * u, 0.0035 * u, 1.15 * z, Frame);
        Rod(0, m + new Vec3(-x + 0.012 * u, -0.80 * y, 0.2 * z), m + new Vec3(-x + 0.012 * u, -0.80 * y, z + 0.055 * u), 0.0018 * u, Dark);
        Rod(0, m + new Vec3(-x + 0.012 * u, -0.80 * y, 0.2 * z), m + new Vec3(-x + 0.012 * u, -0.80 * y, z + 0.008 * u), 0.004 * u, Frame);
        _parts.Add(new(0, BodyPart.Rod(m + new Vec3(-x + 0.010 * u, 0.80 * y, 0.55 * z), m + new Vec3(-x - 0.001 * u, 0.80 * y, 0.55 * z), 0.004 * u), Green) { Lamp = true });
        Box(0, m + new Vec3(-0.03 * u, 0, -0.93 * z), 0.46 * size.X, 0.56 * size.Y, 0.14 * z, Frame); // battery
    }

    /// <summary>The two joints of a leg: x along the limb from its upper end, y along the knee's axis, z to the outside of
    /// the bend.</summary>
    private (int Thigh, int Shank) Limb(int leg) => (Add(Moves.Thigh, Vec3.Zero, Mat3.Identity, leg), Add(Moves.Shank, Vec3.Zero, Mat3.Identity, leg));

    // ---------------------------------------------------------------- the units

    /// <summary>The small walker's hull: two halves with a joint between them. The rear one is on its own joint, which the
    /// back bends.</summary>
    private int SplitHull(Vec3 size, double joint, double u)
    {
        double x = size.X / 2, y = size.Y / 2, z = size.Z / 2, gap = 0.016 * u;
        int rear = Add(Moves.Rear, new Vec3(joint, 0, 0), Mat3.Identity);
        void Half(int on, double from, double to, bool front)
        {
            double mid = (from + to) / 2, l = to - from;
            Box(on, new Vec3(mid, 0, -0.10 * z), l - 0.010 * u, size.Y - 0.034 * u, 1.62 * z, Dark);
            Box(on, new Vec3(mid, 0, z - 0.006 * u), l - 0.012 * u, size.Y - 0.016 * u, 0.009 * u, Shell);
            foreach (int s in Sides)
            {
                Box(on, new Vec3(mid, 0.62 * y * s, z - 0.003 * u), l - 0.024 * u, 0.007 * u, 0.006 * u, Frame); // rail
                Box(on, new Vec3(front ? from + 0.028 * u : to - 0.028 * u, s * (y - 0.009 * u), 0), 0.050 * u, 0.007 * u, 1.50 * z, Shell);
                Box(on, new Vec3(front ? from + 0.010 * u : to - 0.010 * u, s * (y - 0.0080 * u), 0), 0.008 * u, 0.0075 * u, 1.50 * z, Accent);
                for (int i = 0; i < 2; i++) Box(on, new Vec3((front ? from + 0.030 * u : to - 0.030 * u) + (front ? 1 : -1) * 0.013 * u * i, s * (y - 0.0080 * u), 0.10 * z), 0.006 * u, 0.0080 * u, 0.75 * z, Dark);
            }
        }
        Half(0, joint + gap, x, true);
        Half(rear, -x - joint, -gap, false);
        // the joint: ribs of a bellows, half of them on either side, the drive across it and two rods along the top
        Drum(0, new Vec3(joint, 0, 0), y - 0.030 * u, 0.0135 * u, Steel);
        Drum(0, new Vec3(joint, 0, 0), y - 0.024 * u, 0.0085 * u, Accent);
        foreach (int s in Sides)
        {
            Rod(rear, new Vec3(-0.030 * u, s * 0.30 * y, 0.72 * z), new Vec3(0.014 * u, s * 0.30 * y, 0.80 * z), 0.0028 * u, Steel);
            Rod(0, new Vec3(joint + 0.004 * u, s * 0.30 * y, 0.80 * z), new Vec3(joint + 0.034 * u, s * 0.30 * y, 0.74 * z), 0.0046 * u, Dark);
        }
        for (int i = 0; i < 2; i++)
        {
            double d = (0.004 + 0.007 * i) * u, k = 0.80 - 0.05 * i;
            Box(0, new Vec3(joint + d, 0, -0.06 * z), 0.0035 * u, size.Y * k, 1.50 * z * k, Rubber);
            Box(rear, new Vec3(-d, 0, -0.06 * z), 0.0035 * u, size.Y * k, 1.50 * z * k, Rubber);
        }
        // the nose and its lamps, the tail with fins, handle and status light
        foreach (int s in Sides)
        {
            Rod(0, new Vec3(x - 0.020 * u, s * (y - 0.024 * u), 0.10 * z), new Vec3(x - 0.001 * u, s * (y - 0.024 * u), 0.10 * z), 0.012 * u, Frame);
            Rod(0, new Vec3(x - 0.004 * u, s * (y - 0.024 * u), 0.10 * z), new Vec3(x + 0.0005 * u, s * (y - 0.024 * u), 0.10 * z), 0.009 * u, Bright);
            Rod(rear, new Vec3(-x - joint + 0.014 * u, 0.45 * y * s, 0.62 * z), new Vec3(-x - joint - 0.012 * u, 0.45 * y * s, 0.62 * z), 0.0035 * u, Steel);
        }
        double tail = -x - joint;
        Rod(rear, new Vec3(tail - 0.012 * u, -0.45 * y, 0.62 * z), new Vec3(tail - 0.012 * u, 0.45 * y, 0.62 * z), 0.0045 * u, Accent);
        int nose = Fixed(new Vec3(x - 0.014 * u, 0, -0.35 * z), 0, 0.42, 0), brow = Fixed(new Vec3(x - 0.016 * u, 0, 0.62 * z), 0, -0.62, 0);
        Box(nose, Vec3.Zero, 0.008 * u, size.Y - 0.050 * u, 1.05 * z, Shell);
        Box(brow, Vec3.Zero, 0.008 * u, size.Y - 0.022 * u, 0.60 * z, Shell);
        for (int i = -3; i <= 3; i++) Box(rear, new Vec3(tail + 0.008 * u, 0.24 * y * i, -0.20 * z), 0.014 * u, 0.0035 * u, 1.15 * z, Frame);
        Rod(rear, new Vec3(tail + 0.012 * u, -0.80 * y, 0.2 * z), new Vec3(tail + 0.012 * u, -0.80 * y, z + 0.055 * u), 0.0018 * u, Dark);
        Rod(rear, new Vec3(tail + 0.012 * u, -0.80 * y, 0.2 * z), new Vec3(tail + 0.012 * u, -0.80 * y, z + 0.008 * u), 0.004 * u, Frame);
        _parts.Add(new(rear, BodyPart.Rod(new Vec3(tail + 0.010 * u, 0.80 * y, 0.55 * z), new Vec3(tail - 0.001 * u, 0.80 * y, 0.55 * z), 0.004 * u), Green) { Lamp = true });
        Box(0, new Vec3(joint + 0.045 * u, 0, -0.93 * z), 0.066 * u, 0.56 * size.Y, 0.14 * z, Frame); // battery
        return rear;
    }

    private void Four(Vec3 size, IReadOnlyList<LegLine> legs, double seg, bool heavy, Vec3? spine)
    {
        double u = seg / 0.13, k = heavy ? 1.15 * u : u;
        int rear = 0;
        if (spine is { } back) rear = SplitHull(size, back.X, u);
        else Hull(Vec3.Zero, size, size.X - 0.125 * u, u);
        for (int i = 0; i < legs.Count; i++)
        {
            // (the hind hips are on the rear half)
            int on = legs[i].Hip.X > 0 ? 0 : rear;
            Vec3 hip = legs[i].Hip - (on > 0 ? spine!.Value : Vec3.Zero);
            int e = legs[i].Hip.X > 0 ? 1 : -1, o = hip.Y > 0 ? 1 : -1, of = i + 1;
            // the motor that swings the leg out lies along the body, the other two sit on the thigh
            Rod(on, hip + new Vec3(-0.020 * u * e, 0, 0), hip + new Vec3(0.016 * u * e, 0, 0), 0.0185 * u, Dark);
            Rod(on, hip + new Vec3(0.016 * u * e, 0, 0), hip + new Vec3(0.021 * u * e, 0, 0), 0.013 * u, Steel);
            Rod(on, hip + new Vec3(0.021 * u * e, 0, 0), hip + new Vec3(0.0225 * u * e, 0, 0), 0.005 * u, Accent);
            Box(on, hip + new Vec3(-0.012 * u * e, -0.012 * u * o, 0.016 * u), 0.026 * u, 0.030 * u, 0.022 * u, Shell);
            var (thigh, shank) = Limb(i);
            Drum(thigh, Vec3.Zero, 0.013 * k, 0.0205 * k, Dark);
            Drum(thigh, Vec3.Zero, 0.0155 * k, 0.0135 * k, Steel);
            Drum(thigh, Vec3.Zero, 0.0165 * k, 0.005 * k, Accent);
            foreach (int s in Sides) Box(thigh, new Vec3(0.53 * seg, 0.0075 * k * s, 0), 0.80 * seg, 0.0045 * k, 0.021 * k, Pale, of);
            Box(thigh, new Vec3(0.30 * seg, 0, -0.001 * k), 0.34 * seg, 0.012 * k, 0.017 * k, Frame);
            Rod(thigh, new Vec3(0.30 * seg, 0, 0.004 * k), new Vec3(0.92 * seg, 0, 0.010 * k), 0.0030 * k, Steel);
            Drum(thigh, new Vec3(seg, 0, 0), 0.0115 * k, 0.0120 * k, Dark);
            Drum(thigh, new Vec3(seg, 0, 0), 0.0130 * k, 0.0050 * k, Steel);
            Box(shank, new Vec3(0.24 * seg, 0, 0.001 * k), 0.40 * seg, 0.0095 * k, 0.0150 * k, Pale, of);
            Rod(shank, new Vec3(0.10 * seg, 0, 0), new Vec3(seg - 0.012 * k, 0, 0), 0.0056 * k, Pale, of);
            Drum(shank, new Vec3(0.47 * seg, 0, 0), 0.0060 * k, 0.0082 * k, Accent);
            Drum(shank, new Vec3(seg - 0.0115 * k, 0, 0), (heavy ? 0.0050 : 0.0075) * k, 0.0085 * k, Rubber); // (narrow: the leg leans out)
            if (!heavy) continue;
            // plates on the thigh and a damper beside the shank
            Box(thigh, new Vec3(0.50 * seg, 0, 0.0145 * k), 0.62 * seg, 0.024 * k, 0.005 * k, Shell);
            Box(thigh, new Vec3(0.36 * seg, 0, 0.0155 * k), 0.10 * seg, 0.0245 * k, 0.005 * k, Accent);
            Rod(shank, new Vec3(0.02 * seg, 0, -0.012 * k), new Vec3(0.42 * seg, 0, -0.012 * k), 0.0045 * k, Frame);
            Rod(shank, new Vec3(0.40 * seg, 0, -0.012 * k), new Vec3(0.68 * seg, 0, -0.004 * k), 0.0028 * k, Steel);
        }
        if (!heavy) return;
        double x = size.X / 2, y = size.Y / 2, z = size.Z / 2;
        foreach (int s in Sides)
        {
            // a bar round the front and the rear to push things aside with
            foreach (int e in Sides) Rod(0, new Vec3(e * (x - 0.02), 0.70 * y * s, -0.55 * z), new Vec3(e * (x + 0.022), 0.70 * y * s, -0.55 * z), 0.006, Frame);
            Box(0, new Vec3(0.01, s * (y + 0.002), -0.30 * z), 0.30 * size.X, 0.012, 0.62 * z, Shell);
            for (int i = -1; i <= 1; i++) Rod(0, new Vec3(0.01 + 0.12 * size.X * i, s * (y + 0.004), -0.30 * z), new Vec3(0.01 + 0.12 * size.X * i, s * (y + 0.011), -0.30 * z), 0.006, Steel);
        }
        foreach (int e in Sides) Rod(0, new Vec3(e * (x + 0.022), -0.78 * y, -0.55 * z), new Vec3(e * (x + 0.022), 0.78 * y, -0.55 * z), 0.008, Accent);
    }

    private void Rover(RoverParams r)
    {
        Vec3 m = r.CentreOfMass * -1, size = r.BodySize;
        double y = size.Y / 2, z = size.Z / 2;
        Hull(m, size, size.X - 0.050, 0.95);
        double first = -1, last = 1;
        foreach (Wheel w in r.Wheels) (first, last) = (Math.Max(first, w.Position.X), Math.Min(last, w.Position.X));
        for (int i = 0; i < r.Wheels.Count; i++)
        {
            Wheel w = r.Wheels[i];
            int s = w.Position.Y > 0 ? 1 : -1;
            Vec3 at = m + w.Position;
            double half = w.Width / 2, R = w.Radius, inner = Math.Abs(w.Position.Y) - half;
            // rocker, axle, spring
            if (w.Position.X == first && inner - y > 0.004) Box(0, m + new Vec3((first + last) / 2, s * (y + 0.35 * (inner - y)), w.Position.Z), first - last, 0.5 * (inner - y), 0.016, Frame);
            Rod(0, m + new Vec3(w.Position.X, s * (y - 0.02), w.Position.Z), at - new Vec3(0, s * half, 0), 0.010, Dark);
            double lean = -0.16 * w.Position.X;
            Rod(0, m + new Vec3(w.Position.X + lean, s * (y - 0.004), 0.72 * z), m + new Vec3(w.Position.X, s * (y + 0.004), w.Position.Z), 0.0055, Accent);
            Rod(0, m + new Vec3(w.Position.X + 0.5 * lean, s * (y - 0.001), 0.36 * z), m + new Vec3(w.Position.X, s * (y + 0.004), w.Position.Z), 0.0075, Steel);
            int j = Add(Moves.Wheel, at, Mat3.Identity, s, R);
            Drum(j, Vec3.Zero, half - 0.0015, R - 0.004, Rubber);
            const int lugs = 11;
            for (int n = 0; n < lugs; n++)
            {
                // two staggered rows of lugs
                double a = Math.Tau * n / lugs, b = a + Math.PI / lugs, d = R - 0.0042;
                Rod(j, new Vec3(d * Math.Cos(a), -half, d * Math.Sin(a)), new Vec3(d * Math.Cos(a), 0.1 * half, d * Math.Sin(a)), 0.0042, Rubber);
                Rod(j, new Vec3(d * Math.Cos(b), -0.1 * half, d * Math.Sin(b)), new Vec3(d * Math.Cos(b), half, d * Math.Sin(b)), 0.0042, Rubber);
            }
            Drum(j, Vec3.Zero, half - 0.0005, 0.66 * R, Shell);
            Drum(j, Vec3.Zero, half + 0.0010, 0.56 * R, Dark);
            for (int n = 0; n < 5; n++)
            {
                double a = Math.Tau * n / 5;
                Rod(j, new Vec3(0.12 * R * Math.Cos(a), s * half, 0.12 * R * Math.Sin(a)), new Vec3(0.60 * R * Math.Cos(a), s * half, 0.60 * R * Math.Sin(a)), 0.0042, Shell);
            }
            Drum(j, Vec3.Zero, half + 0.0045, 0.20 * R, Accent);
        }
    }

    private void Tracks(RoverParams r)
    {
        Vec3 m = r.CentreOfMass * -1, size = r.BodySize;
        double y = size.Y / 2, z = size.Z / 2, x0 = 1, x1 = -1, top = -1, low = 1, wd = 0, R = 0;
        Hull(m, size, size.X - 0.050, 0.95);
        foreach (Wheel w in r.Wheels)
        {
            (x0, x1, top, low) = (Math.Min(x0, w.Position.X), Math.Max(x1, w.Position.X), Math.Max(top, w.Position.Z), Math.Min(low, w.Position.Z));
            (wd, R) = (w.Width, w.Radius);
        }
        _belt = new Belt(r.Wheels, m, R - 0.0045);
        foreach (int s in Sides)
        {
            double t = s * r.HalfTrack;
            Box(0, m + new Vec3(0, s * (y + 0.5 * (r.HalfTrack - wd / 2 - y)), (top + low) / 2), 0.86 * (x1 - x0), Math.Max(0.004, 0.7 * (r.HalfTrack - wd / 2 - y)), 0.030, Frame);
            // a guard over the upper run, on two brackets
            Box(0, m + new Vec3(0, t, top + R + 0.0055), 0.80 * (x1 - x0), wd + 0.006, 0.003, Shell);
            foreach (int e in Sides)
            {
                Box(0, m + new Vec3(0.30 * (x1 - x0) * e, s * (y + 0.5 * (r.HalfTrack - y)), top + R + 0.0035), 0.014, r.HalfTrack - y + 0.010, 0.003, Frame);
                Box(0, m + new Vec3(0.37 * (x1 - x0) * e, t, top + R + 0.0058), 0.022, wd + 0.007, 0.003, Accent);
            }
            Rod(0, m + new Vec3(0.055, t, top - 0.012), m + new Vec3(-0.055, t, top - 0.012), 0.006, Steel);
            const double pitch = 0.0235;
            int links = Math.Max(8, (int)Math.Round(_belt.Length / pitch));
            for (int i = 0; i < links; i++)
            {
                int j = Add(Moves.Belt, new Vec3(0, t + m.Y, 0), Mat3.Identity, s, _belt.Length * i / links);
                double l = _belt.Length / links;
                Box(j, Vec3.Zero, l - 0.0008, wd, 0.0060, Rubber);
                Box(j, new Vec3(0, 0, 0.0036), 0.0065, wd, 0.0035, i % 9 == 0 ? Frame : Rubber);
            }
        }
        foreach (Wheel w in r.Wheels)
        {
            int s = w.Position.Y > 0 ? 1 : -1;
            bool end = w.Position.X == x0 || w.Position.X == x1;
            double inside = R - 0.0085, half = w.Width / 2;
            int j = Add(Moves.Wheel, m + w.Position, Mat3.Identity, s, R);
            Drum(j, Vec3.Zero, half - 0.004, inside, end ? Frame : Dark);
            Drum(j, Vec3.Zero, half - 0.002, 0.72 * inside, Shell);
            for (int n = 0; n < (end ? 6 : 4); n++)
            {
                double a = Math.Tau * n / (end ? 6 : 4);
                Drum(j, new Vec3(0.48 * inside * Math.Cos(a), 0, 0.48 * inside * Math.Sin(a)), half - 0.001, 0.0040, Dark);
            }
            Drum(j, Vec3.Zero, half + 0.0015, 0.20 * R, end ? Accent : Steel);
        }
    }

    /// <summary>A round body plate over a tub, six insect legs that end in spikes.</summary>
    private void Hexapod(StepperParams p)
    {
        Vec3 m = p.CentreOfMass * -1, size = p.BodySize;
        double y = size.Y / 2, z = size.Z / 2, seg = 0.52 * p.Reach;
        Hull(m, size, 0.36 * size.X, 0.95);
        IReadOnlyList<LegLine> legs = p.LegLines(Array.Empty<Vec3>());
        for (int i = 0; i < legs.Count; i++)
        {
            Vec3 hip = legs[i].Hip;
            int o = hip.Y > m.Y ? 1 : -1;
            // the motor that swings the leg fore and aft stands upright
            Rod(0, hip + new Vec3(0, -0.004 * o, -0.026), hip + new Vec3(0, -0.004 * o, 0.026), 0.0225, Dark);
            Rod(0, hip + new Vec3(0, -0.004 * o, 0.026), hip + new Vec3(0, -0.004 * o, 0.0305), 0.0165, Shell);
            Rod(0, hip + new Vec3(0, -0.004 * o, 0.0305), hip + new Vec3(0, -0.004 * o, 0.0325), 0.0055, Accent);
            Rod(0, hip + new Vec3(0, -0.004 * o, -0.030), hip + new Vec3(0, -0.004 * o, -0.026), 0.0165, Steel);
            var (thigh, shank) = Limb(i);
            Drum(thigh, new Vec3(0.012, 0, 0), 0.0135, 0.0165, Dark);
            Drum(thigh, new Vec3(0.012, 0, 0), 0.0150, 0.0070, Steel);
            foreach (int s in Sides) Box(thigh, new Vec3(0.54 * seg, 0.0105 * s, 0), 0.80 * seg, 0.0040, 0.0230, Shell);
            Box(thigh, new Vec3(0.30 * seg, 0, 0), 0.30 * seg, 0.0170, 0.0170, Frame);
            Box(thigh, new Vec3(0.62 * seg, 0, 0.0100), 0.44 * seg, 0.0170, 0.0040, Accent);
            Drum(thigh, new Vec3(seg, 0, 0), 0.0150, 0.0135, Dark);
            Drum(thigh, new Vec3(seg, 0, 0), 0.0165, 0.0060, Steel);
            Box(shank, new Vec3(0.20 * seg, 0, 0.001), 0.34 * seg, 0.0130, 0.0190, Shell);
            Rod(shank, new Vec3(0.30 * seg, 0, 0), new Vec3(0.66 * seg, 0, 0), 0.0075, Dark);
            Rod(shank, new Vec3(0.60 * seg, 0, 0), new Vec3(0.90 * seg, 0, 0), 0.0048, Steel);
            Rod(shank, new Vec3(0.88 * seg, 0, 0), new Vec3(0.995 * seg, 0, 0), 0.0062, Rubber);
        }
        // the tail end carries a drum between two hoops
        double x = size.X / 2;
        Rod(0, m + new Vec3(-0.30 * x, -0.45 * y, -0.80 * z), m + new Vec3(-0.30 * x, 0.45 * y, -0.80 * z), 0.45 * z, Frame);
        foreach (int s in Sides) Rod(0, m + new Vec3(-0.30 * x, 0.25 * y * s - 0.003, -0.80 * z), m + new Vec3(-0.30 * x, 0.25 * y * s + 0.003, -0.80 * z), 0.50 * z, Accent);
    }

    /// <summary>A box on two bird legs: sloped face, drums over the hips, a pack on its back.</summary>
    private void Biped(StepperParams p)
    {
        Vec3 m = p.CentreOfMass * -1, size = p.BodySize;
        double x = size.X / 2, y = size.Y / 2, z = size.Z / 2, seg = 0.52 * p.Reach;
        Box(0, m + new Vec3(-0.06 * x, 0, 0.12 * z), 1.55 * x, 1.50 * y, 1.60 * z, Dark);
        Box(0, m + new Vec3(-0.03 * x, 0, z - 0.006), 1.70 * x, 1.86 * y, 0.010, Shell);
        int face = Fixed(m + new Vec3(0.84 * x, 0, 0.44 * z), 0, -0.24, 0), chin = Fixed(m + new Vec3(0.76 * x, 0, -0.42 * z), 0, 0.50, 0);
        Box(face, Vec3.Zero, 0.009, 1.72 * y, 0.94 * z, Shell);
        Box(chin, Vec3.Zero, 0.009, 1.50 * y, 0.86 * z, Shell);
        foreach (int s in Sides)
        {
            Box(0, m + new Vec3(-0.05 * x, s * 0.86 * y, 0.35 * z), 1.35 * x, 0.012, 1.05 * z, Shell);
            Box(0, m + new Vec3(-0.45 * x, s * 0.875 * y, 0.35 * z), 0.16 * x, 0.012, 1.05 * z, Accent);
            for (int i = 0; i < 3; i++) Box(0, m + new Vec3(0.20 * x, s * 0.875 * y, (0.10 + 0.24 * i) * z), 0.55 * x, 0.012, 0.09 * z, Dark);
            Rod(0, m + new Vec3(0.80 * x, s * 0.60 * y, 0.48 * z), m + new Vec3(0.99 * x, s * 0.60 * y, 0.48 * z), 0.0105, Frame);
            Rod(0, m + new Vec3(0.95 * x, s * 0.60 * y, 0.48 * z), m + new Vec3(1.00 * x, s * 0.60 * y, 0.48 * z), 0.0082, Bright);
            Rod(0, m + new Vec3(-0.90 * x, s * 0.42 * y, -0.45 * z), m + new Vec3(-0.90 * x, s * 0.42 * y, 0.70 * z), 0.017, Frame); // two flasks on the back
            Rod(0, m + new Vec3(-0.90 * x, s * 0.42 * y, 0.70 * z), m + new Vec3(-0.90 * x, s * 0.42 * y, 0.78 * z), 0.009, Steel);
        }
        Box(0, m + new Vec3(-0.92 * x, 0, 0.12 * z), 0.040, 1.30 * y, 0.010, Accent);
        Rod(0, m + new Vec3(-0.90 * x, -0.82 * y, 0.6 * z), m + new Vec3(-0.90 * x, -0.82 * y, z + 0.060), 0.0018, Dark);
        _parts.Add(new(0, BodyPart.Rod(m + new Vec3(-0.84 * x, 0.80 * y, z - 0.002), m + new Vec3(-0.84 * x, 0.80 * y, z + 0.003), 0.0040), Green) { Lamp = true });
        IReadOnlyList<LegLine> legs = p.LegLines(Array.Empty<Vec3>());
        if (legs.Count == 2) Rod(0, legs[0].Hip, legs[1].Hip, 0.015, Frame);
        for (int i = 0; i < legs.Count; i++)
        {
            Vec3 hip = legs[i].Hip;
            Drum(0, hip, 0.014, 0.0250, Dark);
            Drum(0, hip, 0.0165, 0.0165, Shell);
            Drum(0, hip, 0.0180, 0.0060, Accent);
            var (thigh, shank) = Limb(i);
            Box(thigh, new Vec3(0.44 * seg, 0, 0), 0.66 * seg, 0.0150, 0.0240, Shell);
            Box(thigh, new Vec3(0.44 * seg, 0, 0), 0.40 * seg, 0.0160, 0.0100, Dark);
            Box(thigh, new Vec3(0.86 * seg, 0, 0), 0.26 * seg, 0.0120, 0.0150, Frame);
            Rod(thigh, new Vec3(0.16 * seg, 0, -0.0165), new Vec3(0.60 * seg, 0, -0.0165), 0.0055, Accent);
            Rod(thigh, new Vec3(0.55 * seg, 0, -0.0165), new Vec3(0.96 * seg, 0, -0.0090), 0.0030, Steel);
            Drum(thigh, new Vec3(seg, 0, 0), 0.0130, 0.0145, Dark);
            Drum(thigh, new Vec3(seg, 0, 0), 0.0145, 0.0065, Steel);
            foreach (int s in Sides) Rod(shank, new Vec3(0.04 * seg, 0.0065 * s, 0), new Vec3(0.92 * seg, 0.0045 * s, 0), 0.0045, Steel);
            Box(shank, new Vec3(0.34 * seg, 0, 0.002), 0.42 * seg, 0.0170, 0.0125, Shell);
            Drum(shank, new Vec3(0.93 * seg, 0, 0), 0.0105, 0.0095, Dark);
            // two toes ahead, one behind
            int foot = Add(Moves.Foot, Vec3.Zero, Mat3.Identity, i);
            double sx = p.Sole.X, sy = p.Sole.Y;
            Box(foot, new Vec3(0, 0, 0.0085), 0.70 * sx, 1.50 * sy, 0.0090, Frame);
            foreach (int s in Sides) Box(foot, new Vec3(0.50 * sx, 0.60 * sy * s, 0.0040), 1.00 * sx, 0.78 * sy, 0.0080, Rubber);
            Box(foot, new Vec3(-0.50 * sx, 0, 0.0040), 1.00 * sx, 1.00 * sy, 0.0080, Rubber);
        }
    }

    /// <summary>A small flyer: a stack of boards under a canopy, four eight-sided ducts, blades that turn.</summary>
    private void Scout(ScoutParams p)
    {
        Vec3 m = p.CentreOfMass * -1;
        double R = p.RotorRadius, o = p.BodySize.X / 2 - R - 0.003, oy = p.BodySize.Y / 2 - R - 0.003, u = R / 0.02;
        Box(0, m + new Vec3(0, 0, -0.004), 0.046, 0.026, 0.010, Dark);
        Box(0, m + new Vec3(-0.002, 0, 0.005), 0.036, 0.022, 0.009, Shell);
        Box(0, m + new Vec3(-0.012, 0, 0.0055), 0.006, 0.0225, 0.0095, Accent);
        Box(0, m + new Vec3(0, 0, -0.0115), 0.038, 0.016, 0.006, Frame); // cell
        Rod(0, m + new Vec3(0.018, 0, 0.004), m + new Vec3(0.026, 0, 0.005), 0.0045, Dark);
        Rod(0, m + new Vec3(0.026, 0, 0.005), m + new Vec3(0.0272, 0, 0.005), 0.0032, Glass);
        Rod(0, m + new Vec3(-0.018, 0, 0.006), m + new Vec3(-0.026, 0, 0.022), 0.0008, Dark);
        _parts.Add(new(0, BodyPart.Rod(m + new Vec3(-0.020, 0.006, 0.004), m + new Vec3(-0.0212, 0.006, 0.004), 0.002), Green) { Lamp = true });
        int slant = Fixed(Vec3.Zero, Math.PI / 4, 0, 0);
        for (int i = 0; i < 4; i++)
        {
            int ex = (i & 1) == 0 ? 1 : -1, ey = (i & 2) == 0 ? 1 : -1;
            Vec3 c = m + new Vec3(o * ex, oy * ey, 0);
            Rod(0, m + new Vec3(0.014 * ex, 0.008 * ey, -0.003), c - new Vec3(0, 0, 0.003), 0.0026 * u, Dark);
            Ring(0, slant, c, R + 0.0018, 0.0028, 0.013 * u, ex > 0 ? Accent : Shell);
            Rod(0, c - new Vec3(0, 0, 0.0070 * u), c + new Vec3(0, 0, 0.0010), 0.0042 * u, Steel);
            foreach (int s in Sides) Rod(0, c + new Vec3(0, 0, -0.0045 * u), c + new Vec3(R * 0.7 * s, R * 0.7 * -s * ex * ey, -0.0045 * u), 0.0010 * u, Dark);
            Rod(0, c - new Vec3(0, 0, p.BodySize.Z / 2), c - new Vec3(0, 0, 0.0060 * u), 0.0016 * u, Rubber); // it stands on these
            int j = Add(Moves.Rotor, c + new Vec3(0, 0, 0.0030 * u), Mat3.Identity, ex * ey);
            Rod(j, new Vec3(0, 0, -0.002), new Vec3(0, 0, 0.0025), 0.0030 * u, Copper);
            Box(j, Vec3.Zero, 1.86 * R, 0.0052 * u, 0.0010, Bright);
            Box(j, Vec3.Zero, 0.0052 * u, 1.86 * R, 0.0010, Bright);
        }
    }

    /// <summary>An eight-sided ring round z out of straight pieces: four square to the frame, four on the slanted joint.</summary>
    private void Ring(int straight, int slanted, Vec3 c, double r, double thick, double tall, int paint)
    {
        double side = 2 * r * Math.Tan(Math.PI / 8) + 0.6 * thick, d = r + thick / 2;
        Mat3 back = _joints[slanted].Turn;
        foreach (int s in Sides)
        {
            Box(straight, c + new Vec3(d * s, 0, 0), thick, side, tall, paint);
            Box(straight, c + new Vec3(0, d * s, 0), side, thick, tall, paint);
            Vec3 q = back.TransposeMultiply(c);
            Box(slanted, q + new Vec3(d * s, 0, 0), thick, side, tall, paint);
            Box(slanted, q + new Vec3(0, d * s, 0), side, thick, tall, paint);
        }
    }

    /// <summary>The hopper: a hub, four guarded propellers standing on edge round it, a sprung leg.</summary>
    private void Hopper(HopperParams p)
    {
        Rod(0, new(0, 0, -0.012), new(0, 0, 0.010), 0.0165, Pale);
        Rod(0, new(0, 0, 0.010), new(0, 0, 0.0135), 0.0125, Dark);
        Rod(0, new(0, 0, -0.004), new(0, 0, -0.001), 0.0172, Accent);
        Rod(0, new(0, 0, -0.018), new(0, 0, -0.012), 0.0105, Frame);
        Box(0, new(0.0165, 0, 0.001), 0.008, 0.013, 0.012, Dark);
        Rod(0, new(0.020, 0, 0.002), new(0.0218, 0, 0.002), 0.0042, Glass);
        Box(0, new(-0.018, 0, 0.000), 0.007, 0.018, 0.015, Shell); // cell
        Rod(0, new(-0.018, 0.005, 0.006), new(-0.021, 0.006, 0.040), 0.0008, Dark);
        _parts.Add(new(0, BodyPart.Rod(new(-0.0212, 0, 0.002), new(-0.0222, 0, 0.002), 0.002), Green) { Lamp = true });
        Prop[] props = new PropRing(p).Props;
        for (int i = 0; i < props.Length; i++)
        {
            Vec3 at = props[i].Position, axis = props[i].Direction;
            Vec3 outward = new Vec3(at.X, at.Y, 0).Normalized();
            Rod(0, outward * 0.012 + new Vec3(0, 0, 0.004), at - outward * 0.010 - new Vec3(0, 0, 0.014), 0.0022, Dark);
            Rod(0, outward * 0.012 + new Vec3(0, 0, -0.004), at - outward * 0.002 - new Vec3(0, 0, 0.018), 0.0014, Steel);
            // a frame whose z is the thrust
            var turn = Columns(outward, Vec3.Cross(axis, outward), axis);
            int guard = Add(Moves.Fixed, at, turn), slant = Add(Moves.Fixed, at, turn * Mat3.FromYawPitchRoll(Math.PI / 4, 0, 0));
            Ring(guard, slant, Vec3.Zero, 0.0165, 0.0014, 0.0050, i == 2 ? Accent : Shell);
            Rod(guard, new(0, 0, -0.0050), new(0, 0, 0.0004), 0.0036, Dark);
            Rod(guard, new(-0.0165, 0, -0.0030), new(0.0165, 0, -0.0030), 0.0010, Dark);
            int j = Add(Moves.Rotor, at + axis * 0.0014, turn, i % 2 == 0 ? 1 : -1);
            _parts.Add(new(j, BodyPart.Box(Vec3.Zero, new Vec3(0.0310, 0.0040, 0.0008)), Bright) { Of = i + 1 });
            Rod(j, new(0, 0, -0.0008), new(0, 0, 0.0014), 0.0020, Copper);
        }
        int upper = Add(Moves.Upper, Vec3.Zero, Mat3.Identity), lower = Add(Moves.Lower, Vec3.Zero, Mat3.Identity);
        double l = p.LegExtended;
        Rod(upper, new(0.012, 0, 0), new(0.56 * l, 0, 0), 0.0045, Frame);
        Rod(upper, new(0.54 * l, 0, 0), new(0.57 * l, 0, 0), 0.0058, Accent);
        Rod(lower, new(0.004, 0, 0), new(0.58 * l, 0, 0), 0.0026, Steel);
        Rod(lower, new(0.0045, 0, 0), new(0.012, 0, 0), 0.0042, Dark);
        Rod(lower, new(-0.0015, 0, 0), new(0.0050, 0, 0), 0.0066, Rubber, of: 5);
        for (int i = 0; i < 6; i++) Rod(Add(Moves.Coil, Vec3.Zero, Mat3.Identity, 0, (i + 0.5) / 6), new(-0.0007, 0, 0), new(0.0007, 0, 0), 0.0056, Copper);
        _coil = (0.57 * l, 0.012);
    }

    private (double Top, double Bottom) _coil;

    // ---------------------------------------------------------------- where everything is

    /// <summary>The way of a belt round its wheels in the plane of one side.</summary>
    private sealed class Belt
    {
        private readonly List<(double X, double Z, double Dx, double Dz, double Length, double Turn)> _runs = new();
        private readonly double _r;
        public double Length { get; }

        public Belt(IReadOnlyList<Wheel> wheels, Vec3 middle, double r)
        {
            _r = r;
            // the hull of the axles (wheels of one size), against the clock seen from the left side: x ahead, z up
            var p = new List<(double X, double Z)>();
            foreach (Wheel w in wheels) if (w.Position.Y > 0) p.Add((w.Position.X + middle.X, w.Position.Z + middle.Z));
            p.Sort();
            var hull = new List<(double X, double Z)>();
            for (int pass = 0; pass < 2; pass++)
            {
                int start = hull.Count;
                foreach (var q in p)
                {
                    while (hull.Count >= start + 2 && Cross(hull[^2], hull[^1], q) <= 1e-9) hull.RemoveAt(hull.Count - 1);
                    hull.Add(q);
                }
                hull.RemoveAt(hull.Count - 1);
                p.Reverse();
            }
            for (int i = 0; i < hull.Count; i++)
            {
                var (a, b, c) = (hull[i], hull[(i + 1) % hull.Count], hull[(i + 2) % hull.Count]);
                double dx = b.X - a.X, dz = b.Z - a.Z, l = MathUtil.Hypot(dx, dz), turn = Math.Atan2(Cross(a, b, c), dx * (c.X - b.X) + dz * (c.Z - b.Z));
                _runs.Add((a.X, a.Z, dx / l, dz / l, l, turn));
                Length += l + turn * r;
            }
        }

        private static double Cross((double X, double Z) a, (double X, double Z) b, (double X, double Z) c) => (b.X - a.X) * (c.Z - b.Z) - (b.Z - a.Z) * (c.X - b.X);

        /// <summary>A point of it and the way it runs there.</summary>
        public (double X, double Z, double Dx, double Dz) At(double s)
        {
            s -= Math.Floor(s / Length) * Length;
            foreach (var (x, z, dx, dz, l, turn) in _runs)
            {
                if (s <= l) return (x + dx * s + dz * _r, z + dz * s - dx * _r, dx, dz);
                s -= l;
                double arc = turn * _r;
                if (s <= arc)
                {
                    double a = s / _r, c = Math.Cos(a), n = Math.Sin(a), ex = dx * c - dz * n, ez = dz * c + dx * n;
                    return (x + dx * l + ez * _r, z + dz * l - ex * _r, ex, ez);
                }
                s -= arc;
            }
            var first = _runs[0];
            return (first.X + first.Dz * _r, first.Z - first.Dx * _r, first.Dx, first.Dz);
        }
    }

    private Belt? _belt;

    private static Mat3 Columns(Vec3 x, Vec3 y, Vec3 z) => new(x.X, y.X, z.X, x.Y, y.Y, z.Y, x.Z, y.Z, z.Z);

    /// <summary>x along <paramref name="along"/>, y as near to <paramref name="aside"/> as that allows.</summary>
    private static Mat3 Along(Vec3 along, Vec3 aside)
    {
        double l = along.Length;
        Vec3 x = l > 1e-9 ? along * (1 / l) : Vec3.UnitX, y = aside - x * Vec3.Dot(aside, x);
        if (y.Length < 1e-6) y = Vec3.Cross(Math.Abs(x.Z) < 0.9 ? Vec3.UnitZ : Vec3.UnitX, x);
        y = y.Normalized();
        return Columns(x, y, Vec3.Cross(x, y));
    }

    /// <summary>Where every joint is in the body frame.</summary>
    /// <param name="feet">The feet in the body frame (none: as it stands; a hopper: its one foot).</param>
    public void Pose(IReadOnlyList<Vec3> feet, in ChassisMotion motion, Vec3[] at, Mat3[] turn)
    {
        IReadOnlyList<LegLine> legs = _chassis?.LegLines(feet, motion.Spine) ?? Array.Empty<LegLine>();
        Vec3 foot = feet.Count > 0 ? feet[0] : new Vec3(0, 0, -0.1);
        for (int i = 0; i < _joints.Count; i++)
        {
            Joint j = _joints[i];
            (at[i], turn[i]) = (j.At, j.Turn);
            switch (j.How)
            {
                case Moves.Thigh or Moves.Shank:
                {
                    LegLine l = legs[j.Index];
                    Vec3 up = l.Knee - l.Hip, down = l.Foot - l.Knee, axis = Vec3.Cross(up, down);
                    if (axis.Length < 1e-9) axis = Vec3.UnitY;
                    (at[i], turn[i]) = j.How == Moves.Thigh ? (l.Hip, Along(up, axis)) : (l.Knee, Along(down, axis));
                    break;
                }
                // (behind the joint in the back)
                case Moves.Rear: (at[i], turn[i]) = (_chassis!.SpineJoint is { } b ? motion.Spine.Bent(j.At, b) : j.At, motion.Spine.Turned * j.Turn); break;
                case Moves.Foot: at[i] = legs[j.Index].Foot; break;
                case Moves.Wheel: turn[i] = Mat3.FromYawPitchRoll(0, (j.Index > 0 ? motion.Left : motion.Right) / j.Phase, 0); break;
                case Moves.Belt:
                {
                    // the lower run goes back as the unit goes ahead
                    var (x, z, dx, dz) = _belt!.At(j.Phase - (j.Index > 0 ? motion.Left : motion.Right));
                    at[i] = new Vec3(x, j.At.Y, z);
                    turn[i] = Columns(new Vec3(-dx, 0, -dz), new Vec3(0, 1, 0), new Vec3(dz, 0, -dx));
                    break;
                }
                case Moves.Rotor: turn[i] = j.Turn * Mat3.FromYawPitchRoll(j.Index * motion.Rotor, 0, 0); break;
                case Moves.Upper: turn[i] = Along(foot, Vec3.UnitY); break;
                case Moves.Lower: (at[i], turn[i]) = (foot, Along(foot * -1, Vec3.UnitY)); break;
                case Moves.Coil:
                {
                    double l = foot.Length, from = Math.Min(_coil.Top, l - _coil.Bottom - 0.002);
                    turn[i] = Along(foot, Vec3.UnitY);
                    at[i] = turn[i] * new Vec3(from + (l - _coil.Bottom - from) * j.Phase, 0, 0);
                    break;
                }
            }
        }
    }

    /// <summary>What moves on a unit now besides its feet.</summary>
    public static ChassisMotion Motion(IRobot unit, double time) => unit switch
    {
        WalkerRobot { Drive: Quadruped q } => new(0, 0, 0) { Spine = q.Spine },
        WalkerRobot { Drive: Rover r } => new(r.Travelled.Left, r.Travelled.Right, 0),
        WalkerRobot { Drive: Scout { Resting: false } } => new(0, 0, time % 1000 * 160),
        Hopper { Contact: false } => new(0, 0, time % 1000 * 160),
        _ => default,
    };
}
