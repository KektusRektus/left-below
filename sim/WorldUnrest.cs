using System;
using System.Collections.Generic;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots;

namespace LeftBelow.Sim;

/// <summary>What the unrest of a floor (<see cref="Unrest"/>) does: who sleeps, who goes where, which doors open.</summary>
public sealed partial class World
{
    /// <summary>No door opens by itself this near to a unit, or where one could see it [m].</summary>
    private const double DoorAway = 5;
    private Rng? _moodRng;
    private double _moodClock, _doorDue = 60, _sendDue, _knockDue = 20;

    /// <summary>Null: creatures roam from the start, as they are.</summary>
    public Unrest? Unrest { get; private set; }

    public void AddUnrest(double level, Rng rng)
    {
        Unrest = new Unrest(level);
        _moodRng = rng;
        foreach (Thing th in _things) th.Asleep = level < Unrest.RestlessFrom;
    }

    /// <summary>Everything that makes a noise goes through here.</summary>
    /// <param name="reach">How far it carries [m].</param>
    /// <param name="share">Of its worth for the unrest (a noise that goes on is told in small pieces).</param>
    internal void Noise(Vec3 at, double reach, double share = 1)
    {
        foreach (Thing th in _things) th.Hear(at, Time, reach);
        Unrest?.Noise(at, reach, Time, share);
    }

    private void StepUnrest()
    {
        if (Unrest is not { } u || _moodRng is not { } rng || Time - _moodClock < 0.25) return;
        double dt = Time - _moodClock;
        _moodClock = Time;
        if (Hushed) return;
        var here = new List<IRobot>();
        foreach (IRobot r in _units) if (!_derelicts.Contains(r)) here.Add(r);
        if (here.Count == 0) return;
        Mood was = u.Mood;
        bool over = u.Step(dt, Time);
        foreach (Thing th in _things) th.Asleep = u.Mood == Mood.Asleep;
        if (over) foreach (Thing th in _things) th.Repel(Time, Unrest.Rest);

        // steel that works, a knock on a pipe: the more often the worse it is, from where they are
        if (Time > _knockDue)
        {
            _knockDue = Time + (6 + 60 * Math.Pow(1 - u.Level / 100, 2)) * (0.6 + 0.8 * rng.NextDouble());
            Vec3 at = _things.Count > 0 ? _things[(int)(rng.NextDouble() * _things.Count)].Position : here[0].Position;
            Report(new WorldEvent(Time, u.Mood >= Mood.Searching && rng.NextDouble() < 0.5 ? "thud" : rng.NextDouble() < 0.5 ? "knock" : "groan", at));
        }
        if (u.Mood >= Mood.Restless && Time > _doorDue)
        {
            _doorDue = Time + 40 + 60 * rng.NextDouble();
            OpenSomeDoor(here, rng);
        }
        if (u.Mood < Mood.Searching) return;
        if (u.Mood != was) _sendDue = Time;
        if (Time < _sendDue) return;
        _sendDue = Time + (u.Mood == Mood.Hunting ? 9 : 18);
        foreach (Thing th in _things)
        {
            if (th.Breed.Mind == Mind.Guard) continue;
            // to the noise; in a hunt to about where somebody is
            if (u.Mood == Mood.Hunting)
            {
                IRobot to = here[0];
                foreach (IRobot r in here) if (!r.Fallen && (to.Fallen || (r.Position - th.Position).Length < (to.Position - th.Position).Length)) to = r;
                double a = rng.NextDouble() * Math.Tau;
                if (!th.Dead && !th.HasWay(to.Position) && !OpenSomeDoor(here, rng, th)) Batter(th, here); // shut in: it gets out
                th.Send(to.Position + new Vec3(Math.Cos(a), Math.Sin(a), 0) * (2.5 * rng.NextDouble()), Time);
            }
            else if (u.Heard is { } at && Time - u.HeardAt < 40 && rng.NextDouble() < 0.6) th.Send(at, Time);
        }
    }

    /// <summary>A door that nobody is near and nobody sees stands open the next time somebody comes by.</summary>
    /// <param name="by">The nearest one that this creature can get to; else any.</param>
    private bool OpenSomeDoor(List<IRobot> here, Rng rng, Thing? by = null)
    {
        var can = new List<DoorState>();
        foreach (DoorState d in _doors)
        {
            if (d.State != Door.Shut || d.Target != Door.Shut || d.Door.Lock == DoorLock.Welded || Unpowered(d)) continue;
            bool alone = true;
            Vec3 mid = d.Door.At with { Z = 0.6 };
            foreach (IRobot r in here)
            {
                Vec3 to = mid - r.Position;
                double l = to.Length;
                alone &= l > DoorAway && (l > 14 || Terrain.RayAll(r.Position + new Vec3(0, 0, 0.1), to * (1 / l), l - 0.4, null) is not null);
            }
            if (!alone) continue;
            if (by is null) { can.Add(d); continue; }
            Vec3 across = d.Door.AlongX ? Vec3.UnitX : Vec3.UnitY;
            if (!by.HasWay(d.Door.At + across * 0.6) && !by.HasWay(d.Door.At - across * 0.6)) continue;
            if (can.Count > 0 && (can[0].Door.At - by.Position).Length <= (d.Door.At - by.Position).Length) continue;
            can.Clear();
            can.Add(d);
        }
        if (can.Count == 0) return false;
        DoorState it = can[(int)(rng.NextDouble() * can.Count)];
        it.Target = Door.Open;
        it.MovedAt = Time;
        Report(new WorldEvent(Time, it.Door.Lock == DoorLock.Rusted ? "creak" : "door", it.Door.At + new Vec3(0, 0, 0.6)));
        return true;
    }

    /// <summary>Blows on the welded door it is shut in behind; the fourth takes the door down.</summary>
    private void Batter(Thing th, List<IRobot> here)
    {
        if (th.Breed.Mind is Mind.Swarm or Mind.Guard) return;
        DoorState? near = null;
        foreach (DoorState d in _doors)
        {
            if (d.State != Door.Shut || d.Door.Lock != DoorLock.Welded) continue;
            Vec3 across = d.Door.AlongX ? Vec3.UnitX : Vec3.UnitY;
            if (!th.HasWay(d.Door.At + across * 0.6) && !th.HasWay(d.Door.At - across * 0.6)) continue;
            if (near is null || (d.Door.At - th.Position).Length < (near.Door.At - th.Position).Length) near = d;
        }
        if (near is null) return;
        foreach (IRobot r in here) if ((r.Position - near.Door.At).Length < 2) return; // (never on top of somebody)
        near.Blows++;
        Report(new WorldEvent(Time, "thud", near.Door.At));
        if (near.Blows < 4) return;
        near.Target = Door.Blown;
        Set(near, Door.Blown);
        Report(new WorldEvent(Time, "collapse", near.Door.At));
    }

    /// <summary>What it does to the radio [dB]: the worse it is, the more, in slow waves.</summary>
    internal double Murmur => Unrest is { Level: > 50 } u ? 0.12 * (u.Level - 50) * (0.5 + 0.5 * Math.Sin(0.7 * Time) * Math.Sin(0.23 * Time + 1)) : 0;
}
