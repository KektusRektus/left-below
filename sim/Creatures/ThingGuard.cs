using System;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots;

namespace LeftBelow.Sim.Creatures;

/// <summary>The sentry: a gun on a pan and tilt head. It looks from side to side; what it finds it asks who it is, over the
/// radio, and gives it <see cref="GraceTime"/> s to answer or to be gone. Nobody has the answer any more.</summary>
public sealed partial class Thing
{
    /// <summary>How far it sees [m], half its field of view and how far it turns to either side [rad], how fast [rad/s].</summary>
    public const double GuardRange = 7.5, GuardView = 0.6, GuardSweep = 1.3, GuardTurn = 0.55, GuardSlew = 2.4;
    /// <summary>From the challenge to the first shot [s]; out of sight for this long, it has to ask again [s].</summary>
    public const double GraceTime = 5, LoseTime = 2;
    /// <summary>Shots a second in a burst; how long a burst and the pause after it last [s].</summary>
    public const double GuardRate = 5, BurstTime = 1.2, BurstPause = 1.3;

    private double _facing, _turnedUntil = -9, _shotAt = -9, _burstSince;

    /// <summary>Where its head points [rad].</summary>
    public double Aim { get; private set; }
    /// <summary>Bolted to the ceiling.</summary>
    public bool Overhead { get; private set; }
    /// <summary>When it opens fire, once it has asked.</summary>
    public double? FireAt { get; private set; }
    public int Shots { get; private set; }
    /// <summary>What it does that can be heard: "sentry_challenge", "sentry_shot", "sentry_lost".</summary>
    internal Action<string, Vec3>? Did { get; set; }
    /// <summary>The end of the barrel.</summary>
    public Vec3 Muzzle => new(Position.X + (Girth + 0.12) * Math.Cos(Aim), Position.Y + (Girth + 0.12) * Math.Sin(Aim), Position.Z + (Overhead ? -0.16 : 0.16));

    private void Bolt(Vec2 at)
    {
        State = ThingState.Lurk;
        Overhead = _rng.NextDouble() < 0.45;
        if (Overhead) _z = _terrain.RoofAt(at.X, at.Y, 1.2, BunkerGenerator.WallHeight) - 0.01 - Tall / 2;
        // it faces where there is most to see
        double most = -1;
        for (int k = 0; k < 16; k++)
        {
            double a = k * Math.Tau / 16, sum = 0;
            for (int s = -2; s <= 2; s++)
                sum += _terrain.RayAll(new Vec3(at.X, at.Y, 0.45), new Vec3(Math.Cos(a + 0.3 * s), Math.Sin(a + 0.3 * s), 0), GuardRange, null)?.T ?? GuardRange;
            if (sum > most) (most, _facing) = (sum, a);
        }
        Aim = _facing;
    }

    /// <summary>It looks where a noise or a light came from.</summary>
    private void TurnTo(Vec3 at, double time)
    {
        if (State != ThingState.Lurk) return;
        _bearing = Math.Atan2(at.Y - Position.Y, at.X - Position.X);
        _turnedUntil = time + 4;
    }
    private double _bearing;

    private static double Angle(double a) => a - Math.Tau * Math.Floor((a + Math.PI) / Math.Tau);

    private void Guard(double dt, double time, IRobot r)
    {
        if (time < _stunUntil) { State = ThingState.Stunned; FireAt = null; return; }
        if (State == ThingState.Stunned) State = ThingState.Lurk;
        double d = Flat(r.Position), to = Math.Atan2(r.Position.Y - Position.Y, r.Position.X - Position.X);
        bool onto = State is ThingState.Challenge or ThingState.Attack;
        bool sees = time >= QuietUntil && r.Armed && !r.Trapped && d < GuardRange && Math.Abs(Angle(to - Aim)) < (onto ? 1.2 : GuardView) && LineOfSight(r.Position);
        if (sees) _lastSightTime = time;

        double want = onto ? to : time < _turnedUntil ? _bearing : _facing + GuardSweep * Math.Sin(GuardTurn * time);
        double off = Angle(want - Aim), step = (onto || time < _turnedUntil ? GuardSlew : 2 * GuardTurn) * dt;
        Aim = Angle(Aim + MathUtil.Clamp(off, -step, step));

        if (!onto)
        {
            State = ThingState.Lurk;
            if (!sees) return;
            State = ThingState.Challenge;
            FireAt = time + GraceTime;
            Did?.Invoke("sentry_challenge", Position);
            Tell(r, time);
            return;
        }
        if (time - _lastSightTime > LoseTime)
        {
            State = ThingState.Lurk;
            FireAt = null;
            _turnedUntil = time + 3;
            Did?.Invoke("sentry_lost", Position);
            return;
        }
        if (sees) Tell(r, time);
        if (State == ThingState.Challenge)
        {
            if (time < FireAt) return;
            State = ThingState.Attack;
            _burstSince = time;
        }
        if (time - _burstSince > BurstTime + BurstPause) _burstSince = time;
        if (!sees || time - _burstSince > BurstTime || time - _shotAt < 1 / GuardRate - 1e-9 || Math.Abs(Angle(to - Aim)) > 0.15) return;
        _shotAt = time;
        Shots++;
        Did?.Invoke("sentry_shot", Muzzle);
        if (_rng.NextDouble() < MathUtil.Clamp(1.05 - d / 9, 0.2, 0.9)) Strike(time, r, Math.Max(d, 0.05));
    }

    /// <summary>The challenge goes out on the unit's own channel: it knows how long it has.</summary>
    private void Tell(IRobot r, double time)
    {
        if (r.Radio is { } radio) radio.Challenge = (FireAt ?? time, time);
    }
}
