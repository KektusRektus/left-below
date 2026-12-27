using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Sensors;

namespace LeftBelow.Sim;

public enum GlowKind { Muzzle, Flash, Blast }

/// <summary>A burst of light that cameras catch.</summary>
/// <param name="Size">Muzzle, flash: radius of the fire [m]; blast: its size (1 = a hand-sized mine).</param>
public readonly record struct Glow(GlowKind Kind, Vec3 At, double Size, double Start)
{
    public double Ends => Start + Kind switch { GlowKind.Muzzle => 0.09, GlowKind.Flash => 0.6, _ => 3.5 };
}

/// <summary>What the cameras see beyond the level itself: fire, flashes and smoke, and what their recogniser may box.</summary>
public sealed partial class World
{
    private readonly List<Glow> _glows = new();
    public IReadOnlyList<Glow> Glows => _glows;

    /// <summary>What the job is about on this floor, for the recogniser (null: nothing).</summary>
    public Func<IEnumerable<Missions.ObjectiveMark>>? Marked { get; set; }
    /// <summary>Notes that lie about: it knows paper with writing on it.</summary>
    public Func<IEnumerable<Missions.ObjectiveMark>>? Written { get; set; }

    private CameraSensor Eye(CameraSensor cam, IRobot owner)
    {
        cam.CreatureSeen = ThingSeen;
        cam.Fires = FireAt;
        cam.Decor = (Terrain as Terrain)?.Decor;
        cam.Targets = from => Around(from, owner);
        cam.Recogniser = new Rng(3301 + 17 * _units.Count);
        return cam;
    }

    private void Shine(Glow g)
    {
        // (whatever flashes like that shakes the place too)
        if (g.Kind == GlowKind.Muzzle) Shake(g.At, ShakeOfShot);
        else if (g.Kind == GlowKind.Blast) Shake(g.At, ShakeOfBlast * Math.Min(2, g.Size));
        _glows.RemoveAll(o => o.Ends < Time);
        _glows.Add(g);
        Snap(g.At);
    }

    /// <summary>Every camera with a clear line to a flash catches it.</summary>
    private void Snap(Vec3 at)
    {
        foreach (IRobot r in _units)
        {
            if (r.Camera is not { } cam) continue;
            Vec3 d = at - r.Position;
            double l = d.Length;
            if (l > 9 || (l > 0.5 && Terrain.RayAll(r.Position + new Vec3(0, 0, 0.05), d * (1 / l), l - 0.2, null) is { } hit && hit.Material != Materials.Unknown)) continue;
            cam.Snap(Time);
        }
    }

    /// <summary>Everything that burns at <paramref name="time"/>, or null.</summary>
    internal Fire? FireAt(double time)
    {
        Fire? f = null;
        foreach (Glow g in _glows)
        {
            double t = time - g.Start;
            if (t < -1e-6 || time > g.Ends) continue;
            f ??= new Fire();
            switch (g.Kind)
            {
                case GlowKind.Muzzle:
                {
                    double k = 1 - 0.7 * t / 0.09;
                    f.Puffs.Add(new(g.At, g.Size, new Vec3(80, 55, 26) * k, 0));
                    f.Puffs.Add(new(g.At, 1.5 * g.Size, new Vec3(9, 4, 1.2) * k, 0));
                    f.Lamps.Add(new(g.At, new Vec3(1.8, 1.2, 0.6) * k * (g.Size / 0.08)));
                    break;
                }
                case GlowKind.Flash:
                {
                    double k = Math.Exp(-14 * Math.Max(0, t - 0.05));
                    f.Puffs.Add(new(g.At, g.Size * (1 + 2 * t), new Vec3(120, 120, 130) * k, 0.4));
                    f.Lamps.Add(new(g.At, new Vec3(30, 30, 33) * k));
                    break;
                }
                default: Burst(f, g, t); break;
            }
        }
        if (_things.Count > 0)
        {
            var machines = Machines();
            for (int i = 0; i < _things.Count; i++)
                if (_things[i].Breed.Mind != Creatures.Mind.Swarm && Looks.MachineModel.Lit(_things[i], time))
                    (f ??= new Fire()).Puffs.Add(new(machines[i].Lamp(), 0.016, _things[i].Breed.Mind == Creatures.Mind.Press ? new Vec3(0.9, 0.4, 0.03) : new Vec3(1.1, 0.05, 0.02), 0));
        }
        if (_hazards is { } hz) foreach (var (at, radius, thick) in hz.Clouds(time)) (f ??= new Fire()).Clouds.Add(new(at, radius, thick));
        Dusts(ref f, time);
        foreach (WalkerRobot w in _walkers)
            if (time < w.FlameUntil && w.Params.Loadout.Flamer is { } gun) Jet(f ??= new Fire(), w, gun, time - (w.FlameUntil - gun.Burn));
        return f;
    }

    /// <summary>A ball of fire that grows, turns from yellow to dark red, and leaves smoke that rises.</summary>
    private static void Burst(Fire f, Glow g, double t)
    {
        double grown = g.Size * (0.16 + 0.30 * Math.Sqrt(Math.Min(1, t / 0.5))), heat = Math.Max(0, Math.Exp(-5 * t) - 0.02), smoke = Math.Min(0.85, 3 * t) * MathUtil.Clamp((3.5 - t) / 2, 0, 1);
        var rng = new Rng(1 + (int)(Math.Abs(g.At.X * 977 + g.At.Y * 3571) + g.Start * 100));
        for (int i = 0; i < 9; i++)
        {
            double a = Math.Tau * rng.NextDouble(), up = rng.NextDouble(), far = i == 0 ? 0 : grown * (0.5 + 0.6 * rng.NextDouble());
            Vec3 at = g.At + new Vec3(Math.Cos(a) * far * Math.Sqrt(1 - up * up * 0.8), Math.Sin(a) * far * Math.Sqrt(1 - up * up * 0.8), far * up + 0.35 * t * (0.6 + rng.NextDouble()) * g.Size);
            double r = grown * (i == 0 ? 0.8 : 0.35 + 0.35 * rng.NextDouble()) * (1 + 0.3 * t);
            f.Puffs.Add(new(at, r, new Vec3(22 * heat, 11 * heat * heat, 3.5 * heat * heat * heat), smoke));
        }
        f.Lamps.Add(new(g.At + new Vec3(0, 0, 0.15 * g.Size), new Vec3(14 * heat, 8 * heat * heat, 3 * heat * heat * heat) * g.Size));
    }

    /// <summary>The flamethrower: balls of fire that fly out of the nozzle beside the camera and swell, up to the wall.</summary>
    private void Jet(Fire f, WalkerRobot w, Robots.Payloads.FlamerParams gun, double t)
    {
        const int balls = 12;
        Mat3 r = Mat3.FromQuat(w.Attitude);
        Mat3 aim = r * LeftBelow.Sim.Robots.Payloads.Gimbal.Turn(w.Tilt);
        Vec3 fwd = aim * Vec3.UnitX, from = w.Position + r * w.Params.Tof.Position + aim * new Vec3(0.03, -0.06, 0.02);
        double free = Terrain.RayAll(from, fwd, gun.Range, null)?.T ?? gun.Range, reach = Math.Min(free, gun.Range * Math.Min(1, 0.4 + 3 * t));
        for (int i = 0; i < balls; i++)
        {
            double k = (i + 7 * t % 1) / balls, s = 0.05 + k * reach, wild = 0.35 * s * Math.Tan(gun.Spread);
            Vec3 at = from + fwd * s + new Vec3(Math.Sin(i * 2.4 + 9 * t), Math.Cos(i * 1.7 + 11 * t), Math.Sin(i * 3.1 + 7 * t)) * wild + new Vec3(0, 0, 0.10 * k * k);
            f.Puffs.Add(new(at, 0.02 + 0.75 * s * Math.Tan(gun.Spread), new Vec3(7 - 3 * k, 3.4 - 2.2 * k, 0.9 - 0.75 * k), 0.1 * k));
        }
        f.Lamps.Add(new(from + fwd * (0.35 * reach), new Vec3(1.6, 0.8, 0.25)));
        f.Lamps.Add(new(from + fwd * (0.8 * reach) + new Vec3(0, 0, 0.05), new Vec3(1.6, 0.7, 0.18)));
    }

    /// <summary>What a camera at <paramref name="from"/> might recognise: the other units, creatures, finds, the target.</summary>
    private List<Target> Around(Vec3 from, IRobot owner)
    {
        const double far = 9;
        var l = new List<Target>();
        foreach (IRobot r in _units)
            if (!ReferenceEquals(r, owner) && (r.Position - from).Length < far) l.Add(Target.Round(Sighting.Unit, r.Position, LookOf(r).Reach));
        foreach (Creatures.Thing t in _things)
            if ((t.Position - from).Length < far) l.Add(Target.Round(Sighting.Hostile, t.Position, t.Girth + 0.6 * t.Tall));
        if (_ground is not null) foreach (SalvageItem s in _salvage)
        {
            Prim p = _ground.Prims[s.Prim];
            if ((p.Center - from).Length < far) l.Add(Target.Box(s.Kind == Play.Site.Recorder ? Sighting.Objective : Sighting.Item, p.Center, p.Type == PrimType.Box ? p.HalfExtents : s.Kind.Size * 0.5, p.Type == PrimType.Box ? p.Rotation : Mat3.Identity));
        }
        int first = l.Count;
        foreach (Work.WorkPiece w in _works)
        {
            if (w.Finished || w.Blade || w.Carving is not null && !w.Lined || w.Rails is not null || (w.Middle - from).Length >= far) continue;
            var (c, half) = Work.WorkKinds.Bounds(w);
            l.Add(Target.Box(Sighting.Work, w.World(c), half, w.Turn) with { Of = Work.WorkKinds.SortOf(w) });
        }
        if (Marked is { } marks)
            foreach (Missions.ObjectiveMark m in marks())
            {
                if ((m.Center - from).Length >= far) continue;
                // (one box for one thing: a cabinet the job is about is the target, whatever else an arm works on is that)
                int same = l.FindIndex(first, t => t.What == Sighting.Work && (t.Centre - m.Center).Length < 0.4);
                if (same >= 0 && l[same].Of != Work.WorkKinds.SortOf("cabinet")) continue;
                if (same >= 0) l.RemoveAt(same);
                l.Add(Target.Box(Sighting.Objective, m.Center, m.Half, Mat3.FromYawPitchRoll(m.Yaw, 0, 0)));
            }
        if (Written is { } notes)
            foreach (Missions.ObjectiveMark m in notes())
                if ((m.Center - from).Length < far) l.Add(Target.Box(Sighting.Note, m.Center, m.Half, Mat3.Identity));
        return l;
    }
}
