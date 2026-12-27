using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;
using R = LeftBelow.Sim.Levels.Remains;

namespace LeftBelow.Sim.Looks;

/// <summary>
/// One of the dead as simple shapes on thirteen joints: bones, dried skin, and what they wore. Every sensor and the game's
/// own view see the same shapes; how they lie comes from the points of <see cref="Remains"/>.
/// </summary>
public sealed class RemainsModel
{
    private const int Chest = 0, Hips = 1, Skull = 2, Arm = 3, Fore = 5, Thigh = 7, Shin = 9, Foot = 11;
    public const int Joints = 13;

    private readonly List<ModelPart> _parts = new();
    private readonly RemainsLook _look;
    private readonly double _s, _face, _tip;

    public IReadOnlyList<ModelPart> Parts => _parts;

    private static int Of(int rgb) => rgb | 1 << 24;
    private static readonly int Hollow = Of(0x14100D), Teeth = Of(0xC9BE9C), Leather = Of(0x2B2622), Black = Of(0x1B1B1C), Glass = Of(0x5E6E6A), Canister = Of(0x55583F), Steel = Of(0x6B6E6C), Hair = Of(0x35291F);

    public RemainsModel(RemainsLook look)
    {
        _look = look;
        _s = look.Scale;
        var rng = new Rng(unchecked(look.Seed * 17 + 3));
        _face = 0.7 * (rng.NextDouble() - 0.5);
        _tip = 0.5 * (rng.NextDouble() - 0.5);
        int bone = Shade(0xAFA282, rng), skin = look.Mummy ? Shade(0x544632, rng) : bone;
        int cloth = Shade(look.Attire switch
        {
            Attire.Uniform => rng.NextDouble() < 0.7 ? 0x4A4C36 : 0x4B4A45,
            Attire.Coverall => rng.NextDouble() < 0.6 ? 0x33414F : 0x5A4A33,
            Attire.Coat => 0x9A9582,
            Attire.Suit => 0x4F5337,
            _ => 0,
        }, rng);
        Head(bone, skin, rng);
        Torso(bone, skin, cloth, rng);
        for (int side = 0; side < 2; side++) Limbs(side, skin, cloth, rng);
        // (those of one joint together: they are tested together)
        _parts.Sort((a, b) => a.Joint.CompareTo(b.Joint));
    }

    /// <summary>A colour, a little lighter or darker.</summary>
    private static int Shade(int rgb, Rng rng)
    {
        double k = 0.82 + 0.32 * rng.NextDouble();
        int C(int v) => Math.Clamp((int)(v * k), 0, 255);
        return Of(C(rgb >> 16 & 255) << 16 | C(rgb >> 8 & 255) << 8 | C(rgb & 255));
    }

    private void Box(int joint, double x, double y, double z, double lx, double ly, double lz, int paint) =>
        _parts.Add(new(joint, BodyPart.Box(new Vec3(x, y, z) * _s, new Vec3(lx, ly, lz) * _s), paint));

    private void Rod(int joint, double x0, double y0, double z0, double x1, double y1, double z1, double r, int paint) =>
        _parts.Add(new(joint, BodyPart.Rod(new Vec3(x0, y0, z0) * _s, new Vec3(x1, y1, z1) * _s, r * _s), paint));

    /// <summary>x where the face looks, z to the crown, from the middle of the skull.</summary>
    private void Head(int bone, int skin, Rng rng)
    {
        // three short drums through each other: round enough from everywhere
        Rod(Skull, -0.012, 0, -0.045, -0.012, 0, 0.066, 0.066, skin);
        Rod(Skull, -0.088, 0, 0.012, 0.046, 0, 0.012, 0.064, skin);
        Rod(Skull, -0.014, -0.071, 0.012, -0.014, 0.071, 0.012, 0.060, skin);
        Rod(Skull, -0.02, 0, -0.16, -0.02, 0, -0.03, _look.Mummy ? 0.036 : 0.018, skin); // the neck
        if (_look.Mask)
        {
            Rod(Skull, 0.01, 0, -0.035, 0.075, 0, -0.035, 0.069, Black);
            foreach (int s in new[] { -1, 1 })
            {
                Rod(Skull, 0.070, 0.031 * s, -0.012, 0.084, 0.033 * s, -0.012, 0.026, Leather);
                Rod(Skull, 0.084, 0.033 * s, -0.012, 0.086, 0.033 * s, -0.012, 0.021, Glass);
            }
            Rod(Skull, 0.070, 0, -0.068, 0.100, 0, -0.080, 0.022, Black);
            Rod(Skull, 0.100, 0, -0.080, 0.150, 0, -0.100, 0.041, Canister);
            Box(Skull, -0.012, 0, 0.012, 0.150, 0.150, 0.016, Black); // the strap
        }
        else
        {
            foreach (int s in new[] { -1, 1 }) Rod(Skull, 0.040, 0.028 * s, -0.006, 0.0615, 0.028 * s, -0.006, 0.017, Hollow);
            Box(Skull, 0.045, 0, 0.018, 0.034, 0.088, 0.012, skin); // the brow
            Box(Skull, 0.042, 0, -0.045, 0.050, 0.070, 0.050, skin);
            Rod(Skull, 0.060, 0, -0.032, 0.069, 0, -0.032, 0.009, Hollow);
            Box(Skull, 0.0665, 0, -0.064, 0.006, 0.044, 0.013, Teeth);
            double open = _look.Mummy ? 0.02 + 0.02 * rng.NextDouble() : 0.008 + 0.03 * rng.NextDouble();
            Box(Skull, 0.034, 0, -0.080 - open, 0.062, 0.066, 0.020, skin);
            Box(Skull, 0.062, 0, -0.068 - open, 0.005, 0.040, 0.010, Teeth);
            if (_look.Bandaged)
            {
                int linen = Shade(0xA39C86, rng);
                Rod(Skull, -0.012, 0, -0.024, -0.012, 0, 0.018, 0.0775, linen);
                Box(Skull, -0.095, 0.02, -0.03, 0.012, 0.03, 0.07, linen); // the ends of the knot
            }
        }
        if (_look.Helmet)
        {
            double z = 0.022;
            foreach (var (r, up) in new[] { (0.114, 0.034), (0.100, 0.060), (0.090, 0.080), (0.074, 0.095), (0.050, 0.106) })
            {
                Rod(Skull, -0.012, 0, z, -0.012, 0, up, r, Canister);
                z = up;
            }
        }
        else if (_look.Mummy && !_look.Mask && rng.NextDouble() < 0.7) Box(Skull, -0.045, 0, 0.02, 0.075, 0.125, 0.10, Hair);
    }

    /// <summary>The chest from the waist up (x ahead, z to the neck, 0.38 long), the hips from between the hip joints.</summary>
    private void Torso(int bone, int skin, int cloth, Rng rng)
    {
        bool dressed = _look.Attire != Attire.None, open = dressed && _look.Attire is Attire.Uniform or Attire.Coat && rng.NextDouble() < 0.4;
        if (!dressed || open)
        {
            Rod(Chest, -0.055, 0, -0.10, -0.065, 0, 0.37, _look.Mummy ? 0.024 : 0.015, skin);
            if (_look.Mummy) Box(Chest, -0.012, 0, 0.21, 0.125, 0.225, 0.26, skin);
            for (int i = 0; i < 5; i++)
            {
                double z = 0.09 + 0.052 * i, w = 0.118 - 0.006 * Math.Abs(i - 1.5) * 2;
                foreach (int s in new[] { -1, 1 })
                {
                    if (rng.NextDouble() < 0.08) continue;
                    Rod(Chest, -0.062, 0, z + 0.02, -0.02, w * s, z + 0.008, 0.0065, bone);
                    Rod(Chest, -0.02, w * s, z + 0.008, 0.045, 0.80 * w * s, z - 0.012, 0.0065, bone);
                    if (i > 0) Rod(Chest, 0.045, 0.80 * w * s, z - 0.012, 0.068, 0, z, 0.006, bone);
                }
            }
            Box(Chest, 0.069, 0, 0.225, 0.012, 0.030, 0.17, bone);
        }
        foreach (int s in new[] { -1, 1 }) if (!dressed || open) Rod(Chest, 0.062, 0.01 * s, 0.315, -0.01, 0.165 * s, 0.335, 0.0075, bone);
        if (dressed)
        {
            // (what they wore has sunk in on them)
            if (open)
            {
                foreach (int s in new[] { -1, 1 })
                {
                    Box(Chest, 0.0, 0.115 * s, 0.17, 0.165, 0.055, 0.36, cloth);
                    Box(Chest, 0.082, 0.082 * s, 0.17, 0.010, 0.09, 0.34, cloth);
                }
                Box(Chest, -0.078, 0, 0.18, 0.018, 0.25, 0.36, cloth);
            }
            else
            {
                Box(Chest, -0.005, 0, 0.20, 0.165, 0.265, 0.28, cloth);
                Box(Chest, -0.008, 0, 0.01, 0.150, 0.235, 0.14, cloth);
            }
            Box(Chest, -0.012, 0, 0.330, 0.115, 0.345, 0.055, cloth);
            Rod(Chest, -0.022, 0, 0.35, -0.018, 0, 0.392, 0.058, _look.Attire == Attire.Suit ? Black : cloth);
            if (_look.Attire == Attire.Uniform)
            {
                Box(Chest, -0.005, 0, -0.055, 0.170, 0.262, 0.035, Leather);
                Box(Chest, 0.085, 0, -0.055, 0.010, 0.040, 0.040, Steel);
                foreach (int s in new[] { -1, 1 }) if (!open) Box(Chest, 0.080, 0.068 * s, 0.235, 0.012, 0.075, 0.065, cloth);
                if (rng.NextDouble() < 0.5) Box(Chest, 0.075, 0.095, -0.07, 0.045, 0.060, 0.085, Leather); // a pouch
            }
            else if (_look.Attire == Attire.Coverall && !open) Rod(Chest, 0.080, 0, -0.05, 0.080, 0, 0.33, 0.006, Black);
            else if (_look.Attire == Attire.Suit)
            {
                Box(Chest, -0.095, 0, 0.18, 0.05, 0.20, 0.22, Canister);
                Rod(Chest, 0.080, 0, -0.05, 0.080, 0, 0.33, 0.010, Black);
            }
            int below = _look.Attire == Attire.Coat ? Shade(0x3B3A38, rng) : cloth;
            Box(Hips, -0.005, 0, 0.02, 0.155, 0.250, 0.17, below);
            if (_look.Attire == Attire.Coat) Box(Hips, -0.088, 0, -0.06, 0.012, 0.27, 0.34, cloth);
            return;
        }
        // hip bones, and what is left of underwear
        foreach (int s in new[] { -1, 1 })
        {
            Rod(Hips, -0.055, 0.02 * s, 0.045, -0.01, 0.115 * s, 0.075, 0.017, skin);
            Rod(Hips, -0.01, 0.115 * s, 0.075, 0.045, 0.10 * s, 0.020, 0.013, skin);
            Rod(Hips, 0.045, 0.10 * s, 0.020, 0.052, 0, -0.030, 0.012, skin);
            Rod(Hips, -0.045, 0.055 * s, 0.02, 0.020, 0.060 * s, -0.055, 0.013, skin);
        }
        Box(Hips, -0.055, 0, 0.045, 0.030, 0.07, 0.10, skin);
        if (rng.NextDouble() < 0.7) Box(Hips, 0.0, 0, 0.0, 0.150, 0.235, 0.10, Shade(0x7D7663, rng));
    }

    /// <summary>Each piece along z from its upper joint.</summary>
    private void Limbs(int side, int skin, int cloth, Rng rng)
    {
        const double arm = 0.29, thigh = 0.42, shin = 0.41;
        bool dressed = _look.Attire != Attire.None, dry = _look.Mummy;
        int a = Arm + side, f = Fore + side, t = Thigh + side, l = Shin + side, o = Foot + side;
        // bones, with their ends thicker
        Rod(a, 0, 0, 0, 0, 0, arm, dry ? 0.024 : 0.012, skin);
        Rod(a, 0, 0, -0.012, 0, 0, 0.022, dry ? 0.032 : 0.023, skin);
        Rod(a, 0, -0.02, arm, 0, 0.02, arm, dry ? 0.024 : 0.018, skin);
        if (dry) Rod(f, 0, 0, 0, 0, 0, 0.23, 0.019, skin);
        else foreach (int s in new[] { -1, 1 }) Rod(f, 0, 0.012 * s, 0, 0, 0.010 * s, 0.23, 0.0075, skin);
        int hand = _look.Attire == Attire.Suit ? Black : skin;
        Box(f, 0, 0, 0.265, 0.020, 0.062, 0.065, hand);
        for (int i = 0; i < 4; i++)
        {
            double y = -0.024 + 0.016 * i, bent = 0.012 + 0.035 * rng.NextDouble();
            Rod(f, 0, y, 0.29, bent * 0.5, y, 0.335, 0.006, hand);
            Rod(f, bent * 0.5, y, 0.335, bent * 1.5, y, 0.365, 0.0055, hand);
        }
        Rod(f, 0, 0.028, 0.25, 0.020, 0.052, 0.295, 0.007, hand);
        Rod(t, 0, 0, 0, 0, 0, thigh, dry ? 0.036 : 0.015, skin);
        Rod(t, 0, -0.026, thigh, 0, 0.026, thigh, dry ? 0.034 : 0.026, skin);
        Rod(l, 0, 0, 0, 0, 0, shin, dry ? 0.025 : 0.013, skin);
        bool boots = dressed && rng.NextDouble() < 0.85, sleeve = dressed && (_look.Attire != Attire.Uniform || rng.NextDouble() < 0.9);
        if (dressed)
        {
            Rod(a, 0, 0, -0.03, 0, 0, arm + 0.005, 0.044, cloth);
            if (sleeve) Rod(f, 0, 0, -0.01, 0, 0, 0.215, 0.037, cloth);
            int trousers = _look.Attire == Attire.Coat ? Of(0x33322F) : cloth;
            double torn = rng.NextDouble() < 0.2 ? 0.2 : 0.38;
            Rod(t, 0, 0, -0.03, 0, 0, thigh + 0.005, 0.064, trousers);
            Rod(l, 0, 0, -0.01, 0, 0, torn, 0.050, trousers);
        }
        if (boots)
        {
            Rod(l, 0, 0, 0.27, 0, 0, shin + 0.02, 0.056, Leather);
            Box(o, 0.055, 0, 0.0, 0.265, 0.092, 0.075, Leather);
            Box(o, 0.055, 0, -0.042, 0.275, 0.098, 0.014, Black);
        }
        else
        {
            Box(o, -0.03, 0, -0.012, 0.050, 0.045, 0.045, skin);
            Box(o, 0.045, 0, -0.012, 0.110, 0.060, 0.024, skin);
            for (int i = 0; i < 4; i++) Rod(o, 0.095, -0.024 + 0.016 * i, -0.016, 0.145, -0.027 + 0.018 * i, -0.022, 0.007, skin);
        }
    }

    // ---------------------------------------------------------------- how it lies

    /// <summary>Axes with z along <paramref name="z"/> and x as near to <paramref name="x"/> as that allows.</summary>
    private static Mat3 Axes(Vec3 z, Vec3 x, Vec3 spare)
    {
        z = z.Length > 1e-9 ? z.Normalized() : Vec3.UnitZ;
        Vec3 a = x - z * Vec3.Dot(x, z);
        if (a.Length < 0.15) a = spare - z * Vec3.Dot(spare, z);
        if (a.Length < 1e-6) a = Math.Abs(z.X) < 0.8 ? Vec3.UnitX - z * z.X : Vec3.UnitY - z * z.Y;
        a = a.Normalized();
        Vec3 y = Vec3.Cross(z, a);
        return new Mat3(a.X, y.X, z.X, a.Y, y.Y, z.Y, a.Z, y.Z, z.Z);
    }

    /// <summary>Where every joint is for these points.</summary>
    public void Pose(IReadOnlyList<Vec3> p, Vec3[] at, Mat3[] turn)
    {
        Vec3 hips = (p[R.HipL] + p[R.HipR]) * 0.5, up = p[R.Waist] - hips, front = Vec3.Cross(p[R.HipL] - p[R.HipR], up).Normalized();
        Vec3 spine = p[R.Neck] - p[R.Waist], chest = Vec3.Cross(p[R.ShoulderL] - p[R.ShoulderR], spine).Normalized();
        (at[Chest], turn[Chest]) = (p[R.Waist], Axes(spine, chest, front));
        (at[Hips], turn[Hips]) = (hips, Axes(up, front, chest));
        (at[Skull], turn[Skull]) = (p[R.Head], Axes(p[R.Head] - p[R.Neck], chest, front) * Mat3.FromYawPitchRoll(_face, 0, 0));
        for (int i = 0; i < 2; i++)
        {
            Vec3 shoulder = p[R.ShoulderL + i], elbow = p[R.ElbowL + i], hand = p[R.HandL + i], hip = p[R.HipL + i], knee = p[R.KneeL + i], ankle = p[R.AnkleL + i];
            (at[Arm + i], turn[Arm + i]) = (shoulder, Axes(elbow - shoulder, chest, spine));
            (at[Fore + i], turn[Fore + i]) = (elbow, Axes(hand - elbow, chest, spine));
            (at[Thigh + i], turn[Thigh + i]) = (hip, Axes(knee - hip, front, up));
            Vec3 toe = front + (knee - hip).Normalized() * 0.5, down = (ankle - knee).Normalized();
            Mat3 leg = Axes(ankle - knee, toe, up);
            (at[Shin + i], turn[Shin + i]) = (knee, leg);
            // the foot points ahead of the shin; not into the floor when it lies on its toes
            var ahead = new Vec3(leg.M00, leg.M10, leg.M20);
            ahead = (ahead + down * 0.15).Normalized();
            if (ahead.Z < -0.15) ahead = new Vec3(ahead.X, ahead.Y, 0) + new Vec3(down.X, down.Y, 0) * -ahead.Z * 2 + new Vec3(0, 0, -0.05);
            ahead = ahead.Length > 1e-6 ? ahead.Normalized() : Vec3.UnitX;
            (at[Foot + i], turn[Foot + i]) = (ankle, Sole(ahead, down * -1));
        }
    }

    /// <summary>x along the foot, z up from the sole.</summary>
    private static Mat3 Sole(Vec3 x, Vec3 z)
    {
        z -= x * Vec3.Dot(x, z);
        if (z.Length < 0.1) z = Vec3.UnitZ - x * x.Z;
        z = z.Length > 1e-6 ? z.Normalized() : Vec3.UnitY;
        Vec3 y = Vec3.Cross(z, x);
        return new Mat3(x.X, y.X, z.X, x.Y, y.Y, z.Y, x.Z, y.Z, z.Z);
    }
}

/// <summary>One of the dead as every sensor sees it.</summary>
internal sealed class RemainsSight
{
    private readonly RemainsModel _model;
    private readonly JointedShapes _shapes;
    private readonly R _body;
    private readonly Vec3[] _at = new Vec3[RemainsModel.Joints];
    private readonly Mat3[] _turn = new Mat3[RemainsModel.Joints];
    private readonly int _material;
    private int _version = -1;

    private readonly int _index;

    /// <param name="index">Which of the floor's it is.</param>
    public RemainsSight(R body, int index)
    {
        _index = index;
        _body = body;
        _model = new RemainsModel(body.Look);
        _shapes = new JointedShapes(_model.Parts);
        _material = body.Look.Attire == Attire.None ? Materials.Concrete : Materials.Dirt;
    }

    public void Now()
    {
        if (_version == _body.Version) return;
        _version = _body.Version;
        _model.Pose(_body.Points, _at, _turn);
    }

    public RayHit? Hit(Vec3 origin, Vec3 dir, double tMax)
    {
        if (_body.Gone) return null;
        Vec3 c = _body.Middle - origin;
        double along = Vec3.Dot(c, dir), reach = _body.Reach;
        if (along < -reach || along > tMax + reach || Vec3.Dot(c, c) - along * along > reach * reach) return null;
        double best = tMax;
        int paint = _shapes.Hit(_at, _turn, origin, dir, ref best, out Vec3 n);
        return paint == 0 ? null : new RayHit(best, n, _material, false, paint, Protocol.Movable.Tag(_index, _body.Place));
    }
}
