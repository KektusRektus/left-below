using System;
using System.Collections.Generic;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Locomotion;

namespace LeftBelow.Sim;

/// <summary>The dead (<see cref="Levels.Remains"/>): they lie, every sensor sees them, and whatever comes against them pushes them
/// aside. A unit is slowed by it a little and never stopped.</summary>
public sealed partial class World
{
    /// <summary>How much of a body's mass it is that a unit feels when it pushes some of it.</summary>
    private const double PushWeight = 0.15;
    /// <summary>One that was touched is left to come to rest for so long [s].</summary>
    private const double RestAfter = 2.5;
    private const double RattleEvery = 1.6, RattleHeard = 4;

    private Remains[] _remains = Array.Empty<Remains>();
    private Looks.RemainsSight[] _remainsSight = Array.Empty<Looks.RemainsSight>();
    private double _remainsClock;
    private readonly List<(Remains.Pusher Shape, IRobot? Unit)> _pushers = new();
    private readonly List<Remains.Pusher> _near = new();

    /// <summary>The dead on this floor.</summary>
    public IReadOnlyList<Remains> Remains => _remains;

    /// <summary>They lie where the level has them (each world has its own, to be pushed about).</summary>
    private void AddRemains(BunkerLevel level)
    {
        _remains = new Remains[level.Remains.Count];
        _remainsSight = new Looks.RemainsSight[_remains.Length];
        for (int i = 0; i < _remains.Length; i++) _remainsSight[i] = new Looks.RemainsSight(_remains[i] = level.Remains[i].Copy(), i);
    }

    /// <summary>As sensors see them.</summary>
    internal IReadOnlyList<Looks.RemainsSight> RemainsSeen()
    {
        foreach (Looks.RemainsSight s in _remainsSight) s.Now();
        return _remainsSight;
    }

    /// <summary>What a ray meets of the dead alone (null: nothing).</summary>
    public RayHit? HitRemains(Vec3 origin, Vec3 dir, double tMax)
    {
        RayHit? hit = null;
        if (_remains.Length > 0) foreach (Looks.RemainsSight b in RemainsSeen()) if (b.Hit(origin, dir, hit?.T ?? tMax) is { } dead) hit = dead;
        return hit;
    }

    /// <summary>Every <see cref="Levels.Remains.Dt"/>: only what is touched or still moves costs anything.</summary>
    private void StepRemains()
    {
        if (_remains.Length == 0 || Time - _remainsClock < Levels.Remains.Dt - 1e-9) return;
        _remainsClock = Time;
        _pushers.Clear();
        foreach (IRobot o in _units)
        {
            // (a hopper is too light to be asked: it goes over them)
            var parts = ShapeOf(o).Parts();
            double reach = 0.05;
            foreach (BodyPart p in parts) reach = Math.Max(reach, Math.Max(p.A.Length, p.B.Length) + (p.Shape == PartShape.Box ? 0.5 * p.Size.Length : p.Radius));
            _pushers.Add((new Remains.Pusher(o.Position, reach, Mat3.FromQuat(o.Attitude), parts), o));
        }
        foreach (Creatures.Thing th in _things)
        {
            if (th.Dead || th.State == Creatures.ThingState.Duct || th.Breed.Mind is Creatures.Mind.Swarm or Creatures.Mind.Guard) continue;
            double half = Math.Max(0.05, th.Tall / 2 - 0.05);
            _pushers.Add((new Remains.Pusher(th.Position, half + th.Girth, Mat3.Identity, new[] { BodyPart.Rod(new Vec3(0, 0, -half), new Vec3(0, 0, half), 0.6 * th.Girth) }), null));
        }
        foreach (Remains b in _remains)
        {
            if (b.Gone) continue;
            _near.Clear();
            foreach (var (shape, _) in _pushers) if ((shape.Middle - b.Middle).Length < shape.Reach + b.Reach && (!b.Asleep || b.Touched(shape))) _near.Add(shape);
            if (_near.Count == 0 && b.Asleep) continue;
            if (b.Asleep || b.Around.Count == 0 || (b.Middle - b.LookedFrom).Length > 0.25) b.LookAround(_ground!, 0.35);
            if (b.Asleep) { b.Wake(); b.TouchedAt = Time; }
            b.Step(_ground!, _remains, _near);
            if (b.Given.Length > 1e-5)
            {
                b.Moved = true;
                b.TouchedAt = Time;
                Answer(b);
            }
            if (Time - b.TouchedAt > RestAfter) b.Rest();
        }
    }

    /// <summary>Whoever pushes gets on slower, and it can be heard.</summary>
    private void Answer(Remains b)
    {
        double bd = double.MaxValue;
        IRobot? by = null;
        foreach (var (shape, unit) in _pushers)
            if ((shape.Middle - b.Middle).Length - shape.Reach is var d && d < bd) (by, bd) = (unit, d);
        if (by is Robots.Walkers.WalkerRobot w && b.Given.Length > 0.0005) w.Hinder(1 / (1 + PushWeight * b.Mass / w.Params.Chassis.BodyMass), Time + 0.2);
        if (b.Given.Length < 0.002 || Time - b.HeardAt < RattleEvery) return;
        b.HeardAt = Time;
        Report(new WorldEvent(Time, "bones", b.Middle));
        if (by is not null) Noise(b.Middle, RattleHeard); // (a machine that came against one would come back to look what it was, again and again)
    }

    /// <summary>An explosion throws them about.</summary>
    private void Scatter(Vec3 at, double size)
    {
        foreach (Remains b in _remains)
        {
            if (b.Gone || (b.Middle - at).Length > 2.5 * size + b.Reach) continue;
            b.LookAround(_ground!, 0.5);
            for (int i = 0; i < Levels.Remains.Count; i++)
            {
                Vec3 d = b.Points[i] - at;
                double l = Math.Max(0.12, d.Length);
                if (l > 2.5 * size || Shielded(at, d, l)) continue;
                b.Jolt(i, (d * (1 / l) + new Vec3(0, 0, 0.35)).Normalized() * Math.Min(3.5, 1.1 * size / (l * l + 0.1)));
            }
            b.TouchedAt = Time;
        }
    }

    /// <summary>A pellet or a round goes into whoever lies in its way.</summary>
    /// <param name="most">How far it flies before it hits something solid [m].</param>
    private void Riddle(Vec3 from, Vec3 dir, double most)
    {
        foreach (Remains b in _remains)
        {
            Vec3 d = b.Middle - from;
            double along = Vec3.Dot(d, dir);
            if (b.Gone || along < 0 || along > most + b.Reach || (d - dir * along).Length > b.Reach || b.On(from, dir, most, 0.1) is not (>= 0 and int i)) continue;
            b.LookAround(_ground!, 0.35);
            b.Jolt(i, dir * 0.8);
            b.TouchedAt = Time;
            return;
        }
    }

    /// <summary>Those that were moved, for the next run.</summary>
    private List<Lying> RemainsMoved()
    {
        var l = new List<Lying>();
        for (int i = 0; i < _remains.Length; i++)
        {
            if (!_remains[i].Moved) continue;
            var at = new double[3 * Levels.Remains.Count];
            for (int k = 0; k < Levels.Remains.Count; k++)
            {
                Vec3 p = _remains[i].Points[k];
                (at[3 * k], at[3 * k + 1], at[3 * k + 2]) = (Math.Round(p.X, 3), Math.Round(p.Y, 3), Math.Round(p.Z, 3));
            }
            l.Add(new Lying(i, at));
        }
        return l;
    }

    private void Recall(IReadOnlyList<Lying> moved)
    {
        foreach (Lying m in moved)
            if (m.Index >= 0 && m.Index < _remains.Length && m.At.Count == 3 * Levels.Remains.Count) _remains[m.Index].Put(m.At);
    }
}
