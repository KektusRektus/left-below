using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Work;

/// <summary>Shards that hold together. It is fixed to the building, or it stands, falls and lies like any other thing with a weight.</summary>
internal sealed class Body
{
    public required Carving Of { get; init; }
    public required int Id { get; init; }
    public List<Shard> Shards { get; } = new();
    /// <summary>Where its frame is in the level, and how it is turned.</summary>
    public Vec3 At;
    public Quat Turned = Quat.Identity;
    public Mat3 Turn = Mat3.Identity;
    /// <summary>Its middle in its frame, and how that moves.</summary>
    public Vec3 Middle, Speed, Spin;
    public double Mass;
    /// <summary>One over its inertia, in its frame.</summary>
    private Mat3 _light;
    public Mat3 Light;
    /// <summary>Something of it is fixed to the building.</summary>
    public bool Fixed;
    /// <summary>It does not move: what comes against it finds it as hard as a wall, until it is hit.</summary>
    public bool Still = true;
    /// <summary>It goes to pieces when it hits something.</summary>
    public bool Breaks;
    /// <summary>For so long it has hardly moved [s].</summary>
    public double Calm;
    /// <summary>For so long it has been moving [s].</summary>
    public double Awake;
    /// <summary>The saw has shaken it: for so long it slips where it would have held [s].</summary>
    public double Shaken;
    /// <summary>When it last hurt somebody or made a noise.</summary>
    public double HurtAt = -9, HeardAt = -9;
    public Aabb Bounds;
    /// <summary>The level knows that it lies there.</summary>
    public bool Settled = true;
    public Placed[] Solids = Array.Empty<Placed>();

    public Vec3 Centre => At + Turn * Middle;
    public Vec3 World(Vec3 p) => At + Turn * p;
    public Vec3 Local(Vec3 p) => Turn.TransposeMultiply(p - At);
    public Vec3 SpeedAt(Vec3 p) => Speed + Vec3.Cross(Spin, p - Centre);

    /// <summary>Its shards are other ones: it is weighed again. Its middle goes on as it did.</summary>
    public void Weigh()
    {
        double all = 0;
        Vec3 first = Vec3.Zero;
        Mat3 c = default;
        foreach (Shard s in Shards)
        {
            var (v, mid, spread) = s.Shape.Weigh();
            double k = s.Mass / Math.Max(1e-12, v), m = s.Mass;
            Vec3 o = s.Turn * mid * m;
            c = Plus(c, Times(s.Turn * spread * Flip(s.Turn), k), Outer(s.At, o), Outer(o, s.At), Outer(s.At * m, s.At));
            first += s.At * m + o;
            all += m;
        }
        Vec3 was = Shards.Count > 0 && Mass > 0 ? Speed - Vec3.Cross(Spin, Turn * Middle) : Vec3.Zero;
        (Mass, Middle) = (Math.Max(1e-3, all), first * (1 / Math.Max(1e-9, all)));
        Speed = was + Vec3.Cross(Spin, Turn * Middle);
        c = Plus(c, Times(Outer(Middle, Middle), -all));
        double tr = c.M00 + c.M11 + c.M22, least = 1e-5 + 2e-4 * Mass; // (a needle would turn at any touch)
        _light = Inverse(new Mat3(tr - c.M00 + least, -c.M01, -c.M02, -c.M10, tr - c.M11 + least, -c.M12, -c.M20, -c.M21, tr - c.M22 + least));
        Solids = Shards.ConvertAll(s => new Placed(s.Shape)).ToArray();
        Put();
    }

    /// <summary>Its solids go where it is.</summary>
    public void Put()
    {
        Turn = Mat3.FromQuat(Turned);
        Light = Turn * _light * Flip(Turn);
        double x0 = 1e9, y0 = 1e9, z0 = 1e9, x1 = -1e9, y1 = -1e9, z1 = -1e9;
        for (int i = 0; i < Solids.Length; i++)
        {
            Solids[i].Put(At + Turn * Shards[i].At, Turn * Shards[i].Turn);
            Aabb b = Solids[i].Bounds;
            (x0, y0, z0, x1, y1, z1) = (Math.Min(x0, b.X0), Math.Min(y0, b.Y0), Math.Min(z0, b.Z0), Math.Max(x1, b.X1), Math.Max(y1, b.Y1), Math.Max(z1, b.Z1));
        }
        Bounds = new Aabb(x0, y0, z0, x1, y1, z1);
    }

    /// <summary>It moves on by what its speed makes of a moment.</summary>
    public void Go(double dt)
    {
        Vec3 c = Centre + Speed * dt;
        double w = Spin.Length;
        if (w > 1e-9) Turned = (Quat.FromAxisAngle(Spin * (1 / w), w * dt) * Turned).Normalized();
        At = c - Mat3.FromQuat(Turned) * Middle;
        Put();
    }

    public void Push(Vec3 impulse, Vec3 at)
    {
        Speed += impulse * (1 / Mass);
        Spin += Light * Vec3.Cross(at - Centre, impulse);
    }

    /// <summary>The shapes of the level go where it is.</summary>
    public void Show(Terrain t)
    {
        foreach (Shard s in Shards)
        {
            Vec3 at = At + Turn * s.At;
            Mat3 turn = Turn * s.Turn;
            if (s.Form is ShardForm.Round || s.Form == ShardForm.Ring) t.TurnPrim(s.Prim, at, turn * Vec3.UnitZ); else t.PosePrim(s.Prim, at, turn);
        }
    }

    private static Mat3 Flip(Mat3 m) => new(m.M00, m.M10, m.M20, m.M01, m.M11, m.M21, m.M02, m.M12, m.M22);
    private static Mat3 Outer(Vec3 a, Vec3 b) => new(a.X * b.X, a.X * b.Y, a.X * b.Z, a.Y * b.X, a.Y * b.Y, a.Y * b.Z, a.Z * b.X, a.Z * b.Y, a.Z * b.Z);
    private static Mat3 Times(Mat3 m, double k) => new(m.M00 * k, m.M01 * k, m.M02 * k, m.M10 * k, m.M11 * k, m.M12 * k, m.M20 * k, m.M21 * k, m.M22 * k);
    private static Mat3 Plus(params Mat3[] all)
    {
        Mat3 s = default;
        foreach (Mat3 m in all) s = new(s.M00 + m.M00, s.M01 + m.M01, s.M02 + m.M02, s.M10 + m.M10, s.M11 + m.M11, s.M12 + m.M12, s.M20 + m.M20, s.M21 + m.M21, s.M22 + m.M22);
        return s;
    }

    private static Mat3 Inverse(Mat3 m)
    {
        double a = m.M11 * m.M22 - m.M12 * m.M21, b = m.M12 * m.M20 - m.M10 * m.M22, c = m.M10 * m.M21 - m.M11 * m.M20, k = 1 / (m.M00 * a + m.M01 * b + m.M02 * c);
        return new Mat3(a * k, (m.M02 * m.M21 - m.M01 * m.M22) * k, (m.M01 * m.M12 - m.M02 * m.M11) * k, b * k, (m.M00 * m.M22 - m.M02 * m.M20) * k, (m.M02 * m.M10 - m.M00 * m.M12) * k,
            c * k, (m.M01 * m.M20 - m.M00 * m.M21) * k, (m.M00 * m.M11 - m.M01 * m.M10) * k);
    }
}
