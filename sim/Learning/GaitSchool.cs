using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Learning;

/// <summary>One of the numbers a gait goes by that learning may change, and how far.</summary>
public sealed record Knob(string Name, double Low, double High, Func<QuadrupedParams, double> Get, Func<QuadrupedParams, double, QuadrupedParams> Set);

/// <summary>How a pupil did: its mark, how fast it ran on average [m/s], hardest push of a leg (of its weight), furthest tilt
/// [rad] and in how many of the exam's goes it fell.</summary>
public readonly record struct Marks(double Score, double Fast, double Push, double Tilt, int Falls);

/// <summary>One generation: what each pupil was (0..1 for every knob) and its marks, the best one first.</summary>
public sealed record SchoolClass(int Number, double Spread, IReadOnlyList<(double[] Pupil, Marks Marks)> Pupils)
{
    /// <summary>A line of a school's log, and back.</summary>
    public string Line() => string.Create(CultureInfo.InvariantCulture, $"{Number};{Spread:R};") + string.Join(";", Pupils.Select(p => string.Create(CultureInfo.InvariantCulture,
        $"{p.Marks.Score:R},{p.Marks.Fast:R},{p.Marks.Push:R},{p.Marks.Tilt:R},{p.Marks.Falls},") + string.Join(",", p.Pupil.Select(v => v.ToString("R", CultureInfo.InvariantCulture)))));

    public static SchoolClass Read(string line)
    {
        string[] at = line.Split(';');
        double N(string s) => double.Parse(s, CultureInfo.InvariantCulture);
        return new(int.Parse(at[0], CultureInfo.InvariantCulture), N(at[1]), at.Skip(2).Select(p =>
        {
            double[] v = p.Split(',').Select(N).ToArray();
            return (v[5..], new Marks(v[0], v[1], v[2], v[3], (int)v[4]));
        }).ToArray());
    }
}

/// <summary>
/// Where the four-legged units learn to run: reinforcement learning by evolution (CMA-ES: a direct search over what the
/// running controller goes by). Every generation tries a class of ways to run in the simulator, marks each of them (fast,
/// steady, sparing with force, never falling) and moves on towards the best. What comes of it is a line of numbers for
/// <see cref="QuadrupedParams"/>. Nothing is learned while playing, so the game stays the same every time.
/// </summary>
public sealed class GaitSchool
{
    public static readonly IReadOnlyList<Knob> Knobs = new Knob[]
    {
        new("Stride", 0.13, 0.30, p => p.Stride, (p, v) => p with { Stride = v }),
        new("StrideDuty", 0.28, 0.55, p => p.StrideDuty, (p, v) => p with { StrideDuty = v }),
        new("GallopApart", 0.06, 0.30, p => p.GallopApart, (p, v) => p with { GallopApart = v }),
        new("Rock", 0, 0.20, p => p.Rock, (p, v) => p with { Rock = v }),
        new("RockAt", 0, 1, p => p.RockAt, (p, v) => p with { RockAt = v }),
        new("SpineSwing", 0, 0.45, p => p.SpineSwing, (p, v) => p with { SpineSwing = v }),
        new("SpineAt", 0, 1, p => p.SpineAt, (p, v) => p with { SpineAt = v }),
        new("SpineSet", -0.15, 0.25, p => p.SpineSet, (p, v) => p with { SpineSet = v }),
        new("SpineTurn", 0, 1, p => p.SpineTurn, (p, v) => p with { SpineTurn = v }),
        new("SpineTwist", 0, 0.30, p => p.SpineTwist, (p, v) => p with { SpineTwist = v }),
        new("SpineTwistAt", 0, 1, p => p.SpineTwistAt, (p, v) => p with { SpineTwistAt = v }),
        new("Sway", 0, 1.2, p => p.Sway, (p, v) => p with { Sway = v }),
        new("GallopPlacement", 0, 0.15, p => p.GallopPlacement, (p, v) => p with { GallopPlacement = v }),
        new("LevelRoll", 10, 150, p => p.GallopLevel.X, (p, v) => p with { GallopLevel = p.GallopLevel with { X = v } }),
        new("LevelNod", 5, 120, p => p.GallopLevel.Y, (p, v) => p with { GallopLevel = p.GallopLevel with { Y = v } }),
        new("GallopHeight", 20, 300, p => p.GallopHeight, (p, v) => p with { GallopHeight = v }),
        new("GallopHold", 1, 12, p => p.GallopHold, (p, v) => p with { GallopHold = v }),
    };

    /// <summary>Goes of an exam, how long one is [s], and where it starts.</summary>
    public const int Goes = 8;
    public const double Length = 8;
    public static readonly Vec2 Start = new(-18, 0);

    private readonly Evolution _class;

    public GaitSchool(bool heavy, double top, int seed = 7, int size = 20)
    {
        Heavy = heavy;
        First = (heavy ? HeavyParams.Standard.Small : new QuadrupedParams()) with { GallopSpeed = top };
        _class = new Evolution(Of(First), seed, size, 0.15);
    }

    public bool Heavy { get; }
    /// <summary>What it started from.</summary>
    public QuadrupedParams First { get; }
    public int Generation => _class.Generation;
    /// <summary>The middle of what it has come to, and the best single pupil so far.</summary>
    public double[] Middle => _class.Middle;
    public double[] Best => _class.Best;
    /// <summary>How far apart the pupils of a class are; the search is over when it is next to nothing.</summary>
    public double Spread => _class.Spread;

    public static double[] Of(QuadrupedParams p) => Knobs.Select(k => (k.Get(p) - k.Low) / (k.High - k.Low)).ToArray();

    public QuadrupedParams Made(IReadOnlyList<double> pupil)
    {
        QuadrupedParams p = First;
        for (int i = 0; i < Knobs.Count; i++) p = Knobs[i].Set(p, Knobs[i].Low + (Knobs[i].High - Knobs[i].Low) * MathUtil.Clamp(pupil[i], 0, 1));
        return p;
    }

    /// <summary>The school's floors in turn: even, chips of concrete up to 1.6 cm high, even, lumps up to 4 cm.</summary>
    public static Terrain Floor(int go)
    {
        var t = new Terrain(44, 0.05);
        if (go % 2 == 1)
        {
            double high = go % 4 == 3 ? 0.036 : 0.012;
            var rng = new Rng(3);
            for (int k = 0; k < 160; k++)
            {
                double x = -14 + 34 * rng.NextDouble(), y = -3 + 6 * rng.NextDouble(), s = 0.02 + 0.05 * rng.NextDouble();
                t.AddAabb(x - s, y - s, 0, x + s, y + s, 0.004 + high * rng.NextDouble(), Materials.Concrete, "chip");
            }
        }
        t.BuildGrid();
        return t;
    }

    /// <summary>A pupil on its go: off and up to full speed, a bend, a shove, a bend the other way, and at the end it has to brake.</summary>
    public sealed class Go
    {
        private readonly double _v, _side, _wait, _shoveAt, _weight;
        private readonly Vec3 _shove;
        private double _push, _calm, _way, _miss;
        private int _count, _i;

        public Go(QuadrupedParams p, bool heavy, ITerrain floor, int go)
        {
            Body = heavy ? HeavyParams.Of(1.6, p).Create(floor, Start, 0) : p.Create(floor, Start, 0);
            Legs = Body as Quadruped ?? ((HeavyWalker)Body).Model;
            var r = new Rng(100 + go);
            (_v, _wait, _side, _weight) = (Body.Chassis.RunSpeed, 0.02 * go, go % 4 < 2 ? 1 : -1, Legs.Params.BodyMass * 9.81);
            Body.Input.Bold = true;
            _shoveAt = 4.2 + 0.4 * r.NextDouble();
            _shove = new Vec3(0.3 * (r.NextDouble() - 0.5), 0.45 * _side * r.NextDouble(), 0);
        }

        private const double Brakes = 6.4;

        public ILocomotion Body { get; }
        public Quadruped Legs { get; }
        public double Time => _i * Quadruped.Dt;
        public bool Fell { get; private set; }
        public bool Over => Fell || Time >= Length;
        public Marks Marks { get; private set; }

        public void Step()
        {
            if (Over) return;
            double t = Time;
            double told = t < 0.3 + _wait ? 0 : t > Brakes ? 0.35 * _v : _v;
            Body.Input.Velocity = new Vec2(told, 0);
            Body.Input.TurnRate = t is > 2.6 and < 3.6 ? _side * 0.6 : t is > 4.9 and < 6.1 ? -_side * 0.6 : 0;
            if (Math.Abs(t - _shoveAt) < Quadruped.Dt / 2) Body.Shove(_shove, Vec3.Zero);
            Vec3 was = Body.Position;
            Body.Step();
            _way += MathUtil.Hypot(Body.Position.X - was.X, Body.Position.Y - was.Y);
            if (_i++ % 10 != 0) return;
            _count++;
            // (as fast as it was told, not faster; and it has a second and a half to get there)
            if (t is > 1.8 and < Brakes or > Brakes + 1.2) _miss += Math.Abs(MathUtil.Hypot(Body.Velocity.X, Body.Velocity.Y) - told) / _v;
            Vec3 up = Mat3.FromQuat(Body.Attitude) * Vec3.UnitZ, w = Body.AngularVelocity;
            double tilt = Math.Acos(Math.Min(1, up.Z)), hard = Marks.Push;
            foreach (QuadrupedLeg l in Legs.Legs)
            {
                double f = l.Force.Length / _weight;
                _push += f * f;
                hard = Math.Max(hard, f);
            }
            _calm -= 0.02 * Math.Min(w.X * w.X + w.Z * w.Z, 40) + 3 * tilt * tilt;
            Fell = Body.Fallen || Body.Position.Z < 0.4 * Body.Chassis.RideHeight;
            double fast = _way / (_count * 0.01);
            Marks = new(Math.Min(fast / _v, 1) * 10 + (_calm - 0.6 * _push - 8 * _miss) / _count - (Fell ? 12 : 0), fast, hard, Math.Max(Marks.Tilt, tilt), Fell ? 1 : 0);
        }
    }

    private readonly Terrain[] _floors = { Floor(0), Floor(1), Floor(2), Floor(3) };

    /// <summary>The whole exam for one pupil.</summary>
    public Marks Mark(IReadOnlyList<double> pupil)
    {
        QuadrupedParams p = Made(pupil);
        Marks all = default;
        for (int k = 0; k < Goes; k++)
        {
            var go = new Go(p, Heavy, _floors[k % 4], k);
            while (!go.Over) go.Step();
            Marks m = go.Marks;
            all = new(all.Score + m.Score / Goes, all.Fast + m.Fast / Goes, Math.Max(all.Push, m.Push), Math.Max(all.Tilt, m.Tilt), all.Falls + m.Falls);
        }
        double outside = 0;
        foreach (double v in pupil) outside += Math.Pow(Math.Max(0, Math.Max(-v, v - 1)), 2);
        return all with { Score = all.Score - 5 * outside };
    }

    /// <summary>One generation: a new class about the middle, marked, and the middle moves on.</summary>
    /// <param name="threads">How many pupils are examined at once (it comes to the same with any number).</param>
    public SchoolClass Teach(int threads)
    {
        double spread = Spread;
        return new SchoolClass(Generation + 1, spread, _class.Next(Mark, m => m.Score, threads));
    }

    /// <summary>A pupil as the line of numbers that goes into the parameters.</summary>
    public string Written(IReadOnlyList<double> pupil)
    {
        QuadrupedParams p = Made(pupil);
        return string.Join(", ", Knobs.Select(k => string.Create(CultureInfo.InvariantCulture, $"{k.Name} = {k.Get(p):G4}")));
    }
}
