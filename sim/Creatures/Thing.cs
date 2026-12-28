using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots;

namespace LeftBelow.Sim.Creatures;

/// <summary>What the Thing is doing.</summary>
public enum ThingState
{
    /// <summary>Wanders from room to room; knows nothing.</summary>
    Roam,
    /// <summary>Heard a hop or saw light: goes to where it came from.</summary>
    Hunt,
    /// <summary>Has the robot in sight: keeps its distance, hides behind corners and peeks out.</summary>
    Stalk,
    /// <summary>Charges the robot (slowed while a sensor is on it).</summary>
    Attack,
    /// <summary>Dazzled by the strobe.</summary>
    Stunned,
    /// <summary>Runs away (after the strobe or after a hit), then leaves the robot alone for a while.</summary>
    Fleeing,
    /// <summary>Shot: a heap on the floor, for good.</summary>
    Dead,
    /// <summary>Quite still, waiting (rigger), or looking about (sentry).</summary>
    Lurk,
    /// <summary>In the ventilation: nothing sees it (ticks).</summary>
    Duct,
    /// <summary>Has asked who is there and counts down (sentry).</summary>
    Challenge,
}

/// <summary>
/// One of the machines that still run in the bunker. Started as a port of the reference's <c>class Thing</c> (walks the open cells to the
/// robot while nobody looks, knocks it over, jams the radio); the behaviour is now a state machine (docs/DECISIONS.md
/// 2026-12-07): it roams, hunts what it hears (hops) or sees (the LED, the laser, the strobe), stalks the robot from
/// cover and peeks out, ducks back when a sensor catches it, and only attacks after stalking for a while. After a hit or
/// the strobe it runs and keeps away for a long time. Own random stream.
/// </summary>
/// <summary>How dangerous a Thing is (the play setup's difficulty). 1 = the tuned values in <see cref="Thing"/>.</summary>
/// <param name="Speed">Scales every walking speed.</param>
/// <param name="Cooldown">Scales how long it leaves the robot alone: after the strobe, after a hit, and how long it
/// stalks before it attacks.</param>
public sealed record ThingParams(double Speed = 1.0, double Cooldown = 1.0)
{
    public Breed Breed { get; init; } = Breed.Stalker;
}

public sealed partial class Thing
{
    public const double Radius = 0.2, Height = 1.5;
    public const double RoamSpeed = 0.3, HuntSpeed = 0.5, StalkSpeed = 0.45, AttackSpeed = 1.0, WatchedAttackSpeed = 0.3, FleeSpeed = 1.0;
    /// <summary>A sensor glimpse counts as being watched this long [s].</summary>
    public const double WatchHold = 0.6;
    public const double ReachDistance = 0.42, JamTime = 3;
    /// <summary>How far it sees the robot (line of sight) and hears a hop (half through walls) [m].</summary>
    public const double SightRange = 6.5, HearRange = 5.0;
    /// <summary>Strobe: frozen this long, then fleeing this long [s]; then no interest for <see cref="StrobeCooldown"/>.</summary>
    public const double StunTime = 1.5, FleeTime = 6, StrobeCooldown = 30;
    /// <summary>After a hit: running away, then no interest for this long [s].</summary>
    public const double HitFleeTime = 8, HitCooldown = 45;
    /// <summary>Stalk distances: it keeps between these from the robot [m].</summary>
    public const double StalkNear = 2.2, StalkFar = 4.5;
    /// <summary>How long before the planned contact it commits to an attack [s] (the game starts the attack music
    /// then, so its climax lands on the hit).</summary>
    public const double StrikeLead = 20;
    /// <summary>A robot this close makes it strike at once [m].</summary>
    public const double CorneredDistance = 0.9;

    private readonly Terrain _terrain;
    private readonly BunkerLevel _level;
    private readonly Rng _rng;
    private readonly int _prim;
    private int[]? _field;
    private Vec2 _fieldGoal = new(double.NaN, double.NaN);
    private double _fieldTime = -9;
    private double _stunUntil = -9, _fleeUntil = -9, _cooldownUntil = -9;
    private Vec2? _goal;
    private double _phaseUntil, _stalkSince, _lastSightTime = -9;
    private bool _peeking;
    private Vec2 _lastSeenRobot;

    /// <param name="reuse">Index of a "thing" prim left in the terrain by an earlier world (a robot reset keeps the
    /// level): moved here instead of adding another; -1 = add one.</param>
    public Thing(BunkerLevel level, Vec2 position, Rng rng, int reuse = -1, ThingParams? p = null, Pack? pack = null)
    {
        Params = p ?? new ThingParams();
        _level = level;
        _terrain = level.Terrain;
        _rng = rng;
        Breed b = Params.Breed;
        Health = b.Health;
        _z = b.Height / 2;
        if (b.Mind == Mind.Ambush)
        {
            // as high as there is room, under pipes and beams
            _ceiling = _terrain.RoofAt(position.X, position.Y, 1.2, BunkerGenerator.WallHeight) - 0.02;
            _z = _ceiling - b.Height / 2;
            State = ThingState.Lurk;
            _phaseUntil = 60;
        }
        if (b.Mind == Mind.Swarm)
        {
            _pack = pack ?? new Pack();
            _pack.Members.Add(this);
            _feet = position;
            _perch = 0.12 + 1.5 * rng.NextDouble();
        }
        if (b.Mind == Mind.Guard) Bolt(position);
        var c = new Vec3(position.X, position.Y, _z);
        if (reuse >= 0)
        {
            _prim = reuse;
            _terrain.MovePrim(_prim, c);
        }
        else _prim = _terrain.AddCylinder(c, new Vec3(0, 0, 1), b.Radius, b.Height, Materials.Unknown, b.Solid);
        AttackAfter = (25 + 20 * _rng.NextDouble()) * Params.Cooldown;
    }

    public ThingParams Params { get; }
    public Breed Breed => Params.Breed;
    /// <summary>Its radius and height [m].</summary>
    public double Girth => Params.Breed.Radius;
    public double Tall => Params.Breed.Height;
    /// <summary>Middle of the body over the floor [m].</summary>
    private double _z;
    /// <summary>The unit it dealt with last.</summary>
    public IRobot? Prey { get; private set; }
    public Vec3 Position => _terrain.Prims[_prim].Center;
    public double SeenTime { get; private set; } = -9;
    public int Attacks { get; private set; }
    /// <summary>Separate sightings (a new one after 2 s unseen). Reference: <c>seenCount</c>.</summary>
    public int SeenCount { get; private set; }
    public bool Moving { get; private set; }
    public ThingState State { get; private set; } = ThingState.Roam;
    /// <summary>When it means to reach the robot: set <see cref="StrikeLead"/> s ahead once it commits to an attack
    /// (late if the robot comes within arm's reach first); null when it is not going to attack.</summary>
    public double? StrikeAt { get; private set; }
    /// <summary>Stalking this long makes it attack [s] (drawn anew after each attack).</summary>
    public double AttackAfter { get; set; }
    /// <summary>Where it is heading (hunt: the noise or light; stalk: the hiding or peeking spot).</summary>
    public Vec2? Goal => _goal;
    /// <summary>Stalk: true while it stands where it can see the robot.</summary>
    public bool Peeking => State == ThingState.Stalk && _peeking;

    /// <summary>A sensor return from <paramref name="p"/> at <paramref name="time"/>: if it is on the Thing, the Thing is
    /// watched. Reference: <c>Sim.thingSeen</c>.</summary>
    public void Seen(Vec3 p, double time)
    {
        if (MathUtil.Hypot(Position.X - p.X, Position.Y - p.Y) >= Girth + 0.3) return;
        if (time - SeenTime > 2) SeenCount++;
        SeenTime = time;
    }

    private bool Calm(double time) => time < _cooldownUntil || time < QuietUntil || State is ThingState.Stunned or ThingState.Fleeing or ThingState.Dead;

    public bool Dead => State == ThingState.Dead;
    /// <summary>Height of what is left after a shot [m].</summary>
    public const double HeapHeight = 0.35;

    /// <summary>The robot landed a hop at <paramref name="at"/>: heard within <see cref="HearRange"/> (half through walls).</summary>
    /// <param name="range">How far this noise carries (a shot: much further than a hop).</param>
    public void Hear(Vec3 at, double time, double range = HearRange)
    {
        if (Calm(time) || State is ThingState.Stalk or ThingState.Attack) return;
        double d = Flat(at);
        if (Params.Breed.Mind == Mind.Guard) { if (d < range) TurnTo(at, time); return; }
        if (Asleep) range *= 0.5;
        if (d > range || (d > range / 2 && !LineOfSight(at))) return;
        if (Params.Breed.Mind == Mind.Ambush) { if (State == ThingState.Lurk && d > 1.5) { State = ThingState.Hunt; _goal = NewLair(new Vec2(at.X, at.Y)); _phaseUntil = time + 30; } return; }
        if (_pack is { } k) { k.Goal = new Vec2(at.X, at.Y); k.Until = time + 25; k.Hunting = true; return; }
        StartHunt(at, time);
    }

    /// <summary>What it still takes.</summary>
    public double Health { get; private set; }
    /// <summary>So much at once dazes one that does not run.</summary>
    private const double Heavy = 60;
    private double _blow, _blowAt = -9;

    /// <summary>Something hit it for <paramref name="hp"/>: it runs, or goes down.</summary>
    public void Hurt(double hp, double time)
    {
        if (Dead || hp <= 0) return;
        Provoke();
        Health -= hp;
        if (Health <= 0) { Kill(); return; }
        _blow = time - _blowAt < 0.2 ? _blow + hp : hp;
        _blowAt = time;
        if (Params.Breed.Mind is Mind.Press or Mind.Guard)
        {
            if (_blow >= Heavy) _stunUntil = time + 1.2;
            return; // it does not run
        }
        Repel(time, 4);
    }

    /// <summary>It goes down and stays down (what is left is a low heap the sensors still see).</summary>
    public void Kill()
    {
        if (Dead) return;
        Health = 0;
        State = ThingState.Dead;
        StrikeAt = null;
        _goal = null;
        Moving = false;
        Vec3 p = Position;
        if (Overhead) return; // it stays where it is bolted, and hangs its head
        _terrain.MovePrim(_prim, new Vec3(p.X, p.Y, Params.Breed.Mind is Mind.Stalk or Mind.Press ? HeapHeight - Tall / 2 : 0.2 * Tall));
    }

    private Vec3 _was, _ahead = Vec3.UnitX;
    private bool _tracked;

    /// <summary>How far it has gone [m], for its legs; where its head is turned from straight ahead [rad].</summary>
    public double Walked { get; private set; }
    public double Look { get; private set; }

    /// <summary>What is up for its feet: they are on the floor, on the ceiling or on a wall.</summary>
    public Vec3 Up => Params.Breed.Mind switch
    {
        Mind.Ambush when !Dead && _z > 1.2 => new Vec3(0, 0, -1),
        Mind.Guard when Overhead => new Vec3(0, 0, -1),
        Mind.Swarm when !Dead && _face is (int side, _) && _z > Tall && MathUtil.Hypot(Position.X - _feet.X, Position.Y - _feet.Y) > 0.01 => side < 2 ? new Vec3(side == 0 ? -1 : 1, 0, 0) : new Vec3(0, side == 2 ? -1 : 1, 0),
        _ => Vec3.UnitZ,
    };

    /// <summary>Its axes: ahead, left, up.</summary>
    public Mat3 Axes
    {
        get
        {
            Vec3 z = Up, x = _ahead - z * Vec3.Dot(_ahead, z);
            if (x.Length < 0.05) x = Math.Abs(z.Z) > 0.5 ? Vec3.UnitX : Vec3.UnitZ;
            x = x.Normalized();
            Vec3 y = Vec3.Cross(z, x);
            return new Mat3(x.X, y.X, z.X, x.Y, y.Y, z.Y, x.Z, y.Z, z.Z);
        }
    }

    /// <summary>Which way it goes and how far (only for its looks).</summary>
    internal void Track(double dt)
    {
        Vec3 p = Position, d = p - _was;
        _was = p;
        if (!_tracked) { _tracked = true; return; }
        double l = d.Length;
        if (Dead || l > 1) return;
        Walked += l;
        Vec3 to = l > 0.002 ? d * (1 / l) : State is ThingState.Attack && Prey is { } r ? (r.Position - p) with { Z = 0 } : default;
        if (to.Length > 1e-6) _ahead = _ahead * (1 - Math.Min(1, 6 * dt)) + to.Normalized() * Math.Min(1, 6 * dt);
        if (_ahead.Length < 1e-3) _ahead = to.Length > 0 ? to.Normalized() : Vec3.UnitX;
        double want = Prey is { } u && State is ThingState.Stalk or ThingState.Attack
            ? Angle(Math.Atan2(Prey!.Position.Y - p.Y, Prey.Position.X - p.X) - Math.Atan2(_ahead.Y, _ahead.X)) : 0.5 * Math.Sin(0.7 * Walked + 0.13 * p.X);
        Look += MathUtil.Clamp(MathUtil.Clamp(want, -1.6, 1.6) - Look, -2 * dt, 2 * dt);
    }

    private double _luredUntil = -9;

    /// <summary>A lure calls at <paramref name="at"/>: even one that stalks the robot goes to look (not one that has set
    /// off to attack).</summary>
    public void Lure(Vec3 at, double range, double time)
    {
        if (Calm(time) || State is ThingState.Attack or ThingState.Duct || Params.Breed.Mind == Mind.Guard || Flat(at) > range) return;
        if (Flat(at) > range / 2 && !LineOfSight(at)) return;
        _luredUntil = time + 2.5;
        StrikeAt = null;
        if (_pack is { } k) { k.Goal = new Vec2(at.X, at.Y); k.Until = time + 5; k.Hunting = true; return; }
        if (State != ThingState.Hunt || Flat(at) > 0.8) StartHunt(at, time);
    }

    /// <summary>Drives it off for <paramref name="seconds"/> (a siren, a flame, a wound).</summary>
    public void Repel(double time, double seconds)
    {
        if (Dead || Params.Breed.Mind == Mind.Guard) return;
        if (Params.Breed.Mind == Mind.Press) seconds *= 0.4;
        _fleeUntil = Math.Max(_fleeUntil, time + seconds);
        _cooldownUntil = Math.Max(_cooldownUntil, _fleeUntil + 6 * Params.Cooldown);
        _goal = null;
        StrikeAt = null;
    }

    /// <summary>Light at <paramref name="at"/> (LED still, laser line, strobe): seen within <paramref name="range"/> in line of sight.</summary>
    public void Light(Vec3 at, double range, double time)
    {
        if (Calm(time) || State is ThingState.Stalk or ThingState.Attack) return;
        if (Flat(at) > range || !LineOfSight(at)) return;
        if (Params.Breed.Mind == Mind.Swarm) { if (Flat(at) < ScatterRange) Scatter(time); return; }
        if (Params.Breed.Mind == Mind.Ambush) return;
        if (Params.Breed.Mind == Mind.Guard) { TurnTo(at, time); return; }
        StartHunt(at, time);
    }

    /// <summary>Its floor is quiet: it stays where it is until something is near or loud.</summary>
    public bool Asleep { get; internal set; }
    /// <summary>So near a unit wakes it, if it is in sight [m].</summary>
    public const double WakeRange = 2.4;

    /// <summary>It sets off to look at a place, unless it has something better to do.</summary>
    internal void Send(Vec3 to, double time)
    {
        if (Calm(time) || State is ThingState.Stalk or ThingState.Attack || Params.Breed.Mind is Mind.Ambush or Mind.Guard) return;
        if (_pack is { } k) { k.Goal = new Vec2(to.X, to.Y); k.Until = time + 25; k.Hunting = true; return; }
        StartHunt(to, time);
    }

    private void StartHunt(Vec3 at, double time)
    {
        State = ThingState.Hunt;
        _goal = new Vec2(at.X, at.Y);
        _phaseUntil = time + 25; // gives up after a while
    }

    /// <summary>Where it walks: under itself, for one that hangs on a wall at the foot of it.</summary>
    /// <summary>The swarm it belongs to (null: it is alone).</summary>
    public Pack? With => _pack;

    private Vec3 Here => _pack is null ? Position : new Vec3(_feet.X, _feet.Y, _z);
    private double Flat(Vec3 p) => MathUtil.Hypot(p.X - Here.X, p.Y - Here.Y);
    /// <summary>What hides one thing from another without being solid (smoke), if the world has any.</summary>
    internal Func<Vec3, Vec3, bool>? Veil { get; set; }

    /// <summary>Nothing stands between it and a place.</summary>
    public bool Sees(Vec3 p) => LineOfSight(p);

    /// <summary>Clear line between the Thing's head (or <paramref name="from"/>) and <paramref name="p"/>.</summary>
    private bool LineOfSight(Vec3 p, Vec2? from = null)
    {
        Vec2 f = from ?? new Vec2(Position.X, Position.Y);
        Vec3 target = p with { Z = p.Z + 0.05 };
        Vec3 head = new(f.X, f.Y, Params.Breed.Mind == Mind.Stalk ? 1.0 : Params.Breed.Mind == Mind.Press ? 0.9 : _z + 0.03);
        Vec3 d = target - head;
        double len = d.Length;
        if (len < 1e-6) return true;
        if (Veil?.Invoke(head, target) == true) return false;
        Vec3 u = d * (1 / len);
        Vec3 start = head + u * (Girth + 0.05); // out of its own body
        double rest = len - Girth - 0.05;
        if (rest <= 0) return true;
        return _terrain.RayAll(start, u, rest - 0.05, null) is not { } hit || hit.Material == Materials.Unknown;
    }

    /// <summary>The strobe went off at <paramref name="from"/>: if the Thing is within <paramref name="range"/> and in
    /// line of sight, it freezes and then flees. True if it was hit.</summary>
    public bool Flash(Vec3 from, double range, double time)
    {
        if (Dead || State == ThingState.Duct || Flat(from) > range || !LineOfSight(from)) return false;
        _stunUntil = time + StunTime;
        if (Params.Breed.Mind is Mind.Press or Mind.Guard) { _stunUntil = time + 2 * StunTime; return true; } // dazed, not driven off
        _fleeUntil = _stunUntil + FleeTime;
        _cooldownUntil = _fleeUntil + StrobeCooldown * Params.Cooldown;
        _goal = null;
        return true;
    }

    /// <summary>One update (every 50 ms) against the robot <paramref name="r"/>.</summary>
    public void Update(double dt, double time, IRobot r)
    {
        Moving = false;
        _now = time;
        Prey = r;
        if (Dead) return;
        if (State == ThingState.Duct) { InDuct(time); return; }
        if (Params.Breed.Mind == Mind.Guard) { Guard(dt, time, r); return; }
        bool watched = time - SeenTime < WatchHold;
        if (time < _stunUntil) { State = ThingState.Stunned; StrikeAt = null; return; }
        if (time < _fleeUntil)
        {
            State = ThingState.Fleeing;
            StrikeAt = null;
            if (Params.Breed.Mind == Mind.Ambush) _z = Math.Min(_ceiling - Tall / 2, _z + 0.9 * dt); // up and away
            if (_pack is { Duct: not null } bolted) { ToVent(dt, FleeSpeed, bolted, time); return; }
            Walk(dt, FleeSpeed, new Vec2(r.Position.X, r.Position.Y), away: true, time);
            if (_pack is not null) Cling(dt, time);
            return;
        }
        if (State is ThingState.Stunned || (State == ThingState.Fleeing && Params.Breed.Mind != Mind.Ambush)) { State = ThingState.Roam; _goal = null; }

        double d = Flat(r.Position);
        if (time < QuietUntil && Params.Breed.Mind != Mind.Ambush) { KeepAway(dt, time, r, d); return; }
        bool sees = (d < 1.2 || time >= _luredUntil) && d < SightRange && LineOfSight(r.Position);
        if (sees)
        {
            _lastSightTime = time;
            _lastSeenRobot = new Vec2(r.Position.X, r.Position.Y);
        }
        bool calm = time < _cooldownUntil;
        // asleep it only stirs when somebody comes close
        if (Asleep && State == ThingState.Roam && Params.Breed.Mind != Mind.Ambush && !(sees && d < WakeRange)) return;
        switch (Params.Breed.Mind)
        {
            case Mind.Press: Press(dt, time, r, sees, d); return;
            case Mind.Swarm: Swarm(dt, time, r, sees, d); return;
            case Mind.Ambush: Ambush(dt, time, r, d); return;
        }

        switch (State)
        {
            case ThingState.Roam:
            case ThingState.Hunt:
                if (sees && !calm && !r.Fallen) { StartStalk(time); break; }
                if (State == ThingState.Hunt && (time > _phaseUntil || (_goal is Vec2 hg && Flat(new Vec3(hg.X, hg.Y, 0)) < 0.5)))
                {
                    // nothing here: wait a moment, then wander again
                    State = ThingState.Roam;
                    _goal = null;
                    _phaseUntil = time + 3;
                }
                if (State == ThingState.Roam)
                {
                    if (time < _phaseUntil) return;
                    if (_goal is not Vec2 g || Flat(new Vec3(g.X, g.Y, 0)) < 0.6) _goal = RandomRoom();
                }
                Walk(dt, State == ThingState.Hunt ? HuntSpeed : RoamSpeed, _goal!.Value, away: false, time);
                break;

            case ThingState.Stalk:
                if (calm || r.Fallen) { State = ThingState.Roam; _goal = null; break; }
                if (time - _lastSightTime > 10)
                {
                    // lost it: look where it was last
                    StartHunt(new Vec3(_lastSeenRobot.X, _lastSeenRobot.Y, 0), time);
                    break;
                }
                // once its patience (AttackAfter of stalking) runs out it commits: the hit is planned StrikeLead s
                // ahead, and it keeps stalking until it must set off to arrive then. Only a robot that blunders into
                // arm's reach brings the hit forward.
                if (StrikeAt is null && time - _stalkSince >= AttackAfter) StrikeAt = time + StrikeLead;
                if (d < CorneredDistance) StrikeAt = Math.Min(StrikeAt ?? double.MaxValue, time + d / (AttackSpeed * Params.Speed));
                if (StrikeAt is double at && time >= at - d / (AttackSpeed * Params.Speed)) { State = ThingState.Attack; _goal = null; break; }
                Stalk(dt, time, r, sees, watched, d);
                break;

            case ThingState.Attack:
                if (calm) { State = ThingState.Roam; break; }
                if (d > 9) { StartHunt(r.Position, time); break; }
                if (!r.Fallen && Reaches(r, d, ReachDistance)) { Hit(time, r, d); break; }
                Walk(dt, watched ? WatchedAttackSpeed : AttackSpeed, new Vec2(r.Position.X, r.Position.Y), away: false, time);
                break;
        }
        if (State is not (ThingState.Stalk or ThingState.Attack)) StrikeAt = null;
    }

    private void StartStalk(double time)
    {
        State = ThingState.Stalk;
        _stalkSince = time;
        _peeking = true; // it has just seen the robot: hide first
        _phaseUntil = time;
        _goal = null;
    }

    /// <summary>Hide behind something, wait, step out where it can see the robot, look, hide again; caught by a
    /// sensor it ducks back at once.</summary>
    private void Stalk(double dt, double time, IRobot r, bool sees, bool watched, double d)
    {
        var robot = new Vec2(r.Position.X, r.Position.Y);
        bool phaseOver = time >= _phaseUntil && (_goal is not Vec2 g0 || Flat(new Vec3(g0.X, g0.Y, 0)) < 0.35);
        if (_peeking && (watched || phaseOver))
        {
            _peeking = false;
            _goal = Spot(r.Position, wantSight: false);
            _phaseUntil = time + 3 + 3 * _rng.NextDouble();
        }
        else if (!_peeking && phaseOver)
        {
            _peeking = true;
            _goal = Spot(r.Position, wantSight: true);
            _phaseUntil = time + 1.5 + 1.5 * _rng.NextDouble();
        }
        if (_goal is Vec2 g && Flat(new Vec3(g.X, g.Y, 0)) > 0.3) Walk(dt, StalkSpeed, g, away: false, time);
        else if (d < StalkNear) Walk(dt, StalkSpeed, robot, away: true, time); // too close: back off
    }

    /// <summary>The nearest open spot <see cref="StalkNear"/>..<see cref="StalkFar"/> m from the robot that sees it
    /// (<paramref name="wantSight"/>) or is hidden from it; null if none.</summary>
    private Vec2? Spot(Vec3 robot, bool wantSight)
    {
        Vec2? best = null;
        double bd = double.MaxValue;
        for (double rr = StalkNear + 0.3; rr <= StalkFar; rr += 0.55)
            for (int k = 0; k < 20; k++)
            {
                double a = k * Math.Tau / 20;
                var p = new Vec2(robot.X + Math.Cos(a) * rr, robot.Y + Math.Sin(a) * rr);
                if (!OpenAt(p)) continue;
                double dist = MathUtil.Hypot(p.X - Position.X, p.Y - Position.Y);
                if (dist >= bd || LineOfSight(robot, p) != wantSight) continue;
                bd = dist;
                best = p;
            }
        return best;
    }

    /// <summary>Whether its middle can be in cell <paramref name="k"/>: small ones creep under and between things, what
    /// hangs under the ceiling passes over them.</summary>
    internal bool Free(int k) => _level.Open[k] && (Params.Breed.Mind is Mind.Swarm or Mind.Ambush || !_level.Furnished(k));

    private int CellOf(double x, double y)
    {
        int n = _level.OpenN;
        int i = (int)Math.Floor((x - _terrain.Origin) / _level.OpenCell), j = (int)Math.Floor((y - _terrain.Origin) / _level.OpenCell);
        return i >= 0 && j >= 0 && i < n && j < n ? j * n + i : -1;
    }

    /// <summary>The free cell nearest to <paramref name="p"/> (within a metre), its own if that is free; -1 if none.</summary>
    private int NearestFree(Vec2 p)
    {
        int own = CellOf(p.X, p.Y);
        if (own >= 0 && Free(own)) return own;
        int n = _level.OpenN, best = -1;
        double g = _level.OpenCell, o = _terrain.Origin, bd = 1.0;
        int ci = (int)Math.Floor((p.X - o) / g), cj = (int)Math.Floor((p.Y - o) / g);
        for (int j = Math.Max(0, cj - 4); j <= Math.Min(n - 1, cj + 4); j++)
            for (int i = Math.Max(0, ci - 4); i <= Math.Min(n - 1, ci + 4); i++)
            {
                double d = MathUtil.Hypot(o + (i + 0.5) * g - p.X, o + (j + 0.5) * g - p.Y);
                if (d >= bd || !Free(j * n + i)) continue;
                bd = d;
                best = j * n + i;
            }
        return best;
    }

    /// <summary>It can get at the unit: near enough, no wall between; and it reaches under what it cannot walk into.</summary>
    private bool Reaches(IRobot r, double d, double arm)
    {
        if (d >= arm)
        {
            int k = CellOf(r.Position.X, r.Position.Y);
            if (d >= 0.95 || k < 0 || !_level.Open[k] || Free(k)) return false;
        }
        return LineOfSight(r.Position) || d < Girth + 0.1;
    }

    private bool OpenAt(Vec2 p)
    {
        int n = _level.OpenN;
        double g = _level.OpenCell, o = _terrain.Origin;
        int i = (int)Math.Floor((p.X - o) / g), j = (int)Math.Floor((p.Y - o) / g);
        return i >= 0 && j >= 0 && i < n && j < n && Free(j * n + i);
    }

    private Vec2 RandomRoom()
    {
        var big = new List<Room>();
        foreach (Room rm in _level.Rooms) if (rm.Big && Flat(new Vec3(rm.Center.X, rm.Center.Y, 0)) > 3) big.Add(rm);
        if (big.Count == 0) big.AddRange(_level.Rooms);
        return big[(int)Math.Floor(_rng.NextDouble() * big.Count)].Center;
    }

    private void Hit(double time, IRobot r, double d)
    {
        double tx = r.Position.X - Position.X, ty = r.Position.Y - Position.Y;
        r.Kick(new Vec3(-tx / d * 1.5, -ty / d * 1.5, 1.2), new Vec3(8 * (_rng.NextDouble() - 0.5), 8 * (_rng.NextDouble() - 0.5), 6));
        if (r.Radio is { } radio) radio.JamUntil = time + JamTime;
        Attacks++;
        AttackAfter = (25 + 20 * _rng.NextDouble()) * Params.Cooldown;
        _fleeUntil = time + HitFleeTime;
        _cooldownUntil = _fleeUntil + HitCooldown * Params.Cooldown;
        State = ThingState.Fleeing;
        _goal = null;
    }

    /// <summary>Breadth-first distances (in cells) from <paramref name="target"/> over the open cells; null if the
    /// target is nowhere near open space.</summary>
    internal int[]? Flow(Vec2 target)
    {
        if (_pack is not null) return AlongWalls(target);
        int n = _level.OpenN;
        int rk = NearestFree(target);
        if (rk < 0) return null;
        var dist = new int[n * n];
        Array.Fill(dist, -1);
        var q = new Queue<int>();
        dist[rk] = 0;
        q.Enqueue(rk);
        ReadOnlySpan<(int A, int B)> nb = stackalloc (int, int)[] { (1, 0), (-1, 0), (0, 1), (0, -1) };
        while (q.Count > 0)
        {
            int k = q.Dequeue(), i = k % n, j = k / n;
            foreach (var (a, b) in nb)
            {
                int ii = i + a, jj = j + b, kk = jj * n + ii;
                if (ii < 0 || jj < 0 || ii >= n || jj >= n || !Free(kk) || dist[kk] >= 0) continue;
                dist[kk] = dist[k] + 1;
                q.Enqueue(kk);
            }
        }
        return dist;
    }

    /// <summary>One step along the flow field: downhill towards <paramref name="goal"/>, or uphill away from it.</summary>
    private void Walk(double dt, double speed, Vec2 goal, bool away, double time)
    {
        speed *= Params.Speed;
        Vec3 p = Here;
        double tx = goal.X - p.X, ty = goal.Y - p.Y, d = MathUtil.Hypot(tx, ty);
        Vec2 dir = d > 1e-6 ? new Vec2(tx / d, ty / d) : new Vec2(0, 0);
        if (away) dir = new Vec2(-dir.X, -dir.Y);
        if (_field is null || time - _fieldTime > 1 || (goal - _fieldGoal).Length > 0.25)
        {
            _field = _pack is { } all ? all.Way(this, goal, time) : Flow(goal);
            _fieldTime = time;
            _fieldGoal = goal;
        }
        if (_field is not { } f) { NoWay(time); return; }
        {
            int n = _level.OpenN;
            double g = _level.OpenCell, o = _terrain.Origin;
            int i = (int)Math.Floor((p.X - o) / g), j = (int)Math.Floor((p.Y - o) / g);
            int here = i >= 0 && j >= 0 && i < n && j < n ? f[j * n + i] : -1;
            if (here < 0 && CellOf(p.X, p.Y) is >= 0 and var stands && Free(stands)) { NoWay(time); return; } // shut in
            double bd = here >= 0 ? here : (away ? -1 : 1e9);
            (int A, int B)? best = null;
            for (int b = -1; b <= 1; b++)
                for (int a = -1; a <= 1; a++)
                {
                    int ii = i + a, jj = j + b;
                    if (ii < 0 || jj < 0 || ii >= n || jj >= n) continue;
                    if (a != 0 && b != 0 && here >= 0 && (f[j * n + ii] < 0 || f[jj * n + i] < 0)) continue; // not round a corner through it
                    int v = f[jj * n + ii];
                    if (v >= 0 && (away ? v > bd : v < bd))
                    {
                        bd = v;
                        best = (a, b);
                    }
                }
            if (best is var (ba, bb))
            {
                double l = MathUtil.Hypot(ba, bb);
                dir = new Vec2(ba / l, bb / l);
                if (time < _squeezeUntil)
                {
                    double cx = o + (i + ba + 0.5) * g - p.X, cy = o + (j + bb + 0.5) * g - p.Y, c = Math.Max(1e-6, MathUtil.Hypot(cx, cy));
                    dir = new Vec2(cx / c, cy / c);
                }
            }
            else if (away) dir = new Vec2(0, 0); // cornered: a dead end, stays put
            else if (here < 0)
            {
                // it stands where it cannot walk (a door shut on it, put there), or there is no way to the goal
                int own = CellOf(p.X, p.Y), k = NearestFree(new Vec2(p.X, p.Y));
                if (k < 0 || k == own) { NoWay(time); return; }
                double kx = o + (k % n + 0.5) * g - p.X, ky = o + (k / n + 0.5) * g - p.Y, l = Math.Max(1e-6, MathUtil.Hypot(kx, ky));
                dir = new Vec2(kx / l, ky / l);
                d = l;
            }
            // in the goal's cell: straight to it (not into what the goal stands under)
        }
        double step = Math.Min(speed * dt, away ? speed * dt : d);
        if (step <= 0) return;
        MoveTo(new Vec2(p.X + dir.X * step, p.Y + dir.Y * step), time < _squeezeUntil ? dir : null);
        // the corners of a gap narrower than itself push it back by as much as it walks: for a moment it makes for the
        // middle of the gap, and they only push it sideways
        _held = Flat(p) < 0.25 * step ? _held + dt : 0;
        if (_held > 0.4) { _held = 0; _squeezeUntil = time + 1.5; }
        Moving = true;
    }

    /// <summary>It could walk there, as the doors are now.</summary>
    public bool HasWay(Vec3 to)
    {
        if (Flow(new Vec2(to.X, to.Y)) is not { } f) return false;
        int k = NearestFree(new Vec2(Here.X, Here.Y));
        return k >= 0 && f[k] >= 0;
    }

    private double _held, _squeezeUntil = -1;

    /// <summary>No way there: whoever only wanders picks another place.</summary>
    private void NoWay(double time)
    {
        if (State != ThingState.Roam) return;
        _goal = null;
        _phaseUntil = time + 1;
        if (_pack is { Hunting: false } k) (k.Goal, k.Chosen) = (null, null);
    }

    /// <summary>Goes there as far as walls and furniture let it: never into a cell that is not free, and its body keeps off
    /// the walls (in a gap narrower than itself it squeezes through the middle).</summary>
    /// <param name="through">It squeezes through a gap that way: nothing pushes it back.</param>
    private void MoveTo(Vec2 at, Vec2? through = null)
    {
        Vec3 p = Here;
        int from = CellOf(p.X, p.Y);
        bool Ok(double x, double y) { int k = CellOf(x, y); return k >= 0 && (k == from || Free(k)); }
        if (from >= 0 && Free(from))
        {
            double x = at.X, y = at.Y;
            if (!Ok(x, y)) { if (Ok(x, p.Y)) y = p.Y; else if (Ok(p.X, y)) x = p.X; else (x, y) = (p.X, p.Y); }
            double g = _level.OpenCell, o = _terrain.Origin, px = 0, py = 0, r = Girth;
            int n = _level.OpenN, ci = (int)Math.Floor((x - o) / g), cj = (int)Math.Floor((y - o) / g), w = (int)Math.Ceiling(r / g);
            double left = 0, right = 0, down = 0, up = 0;
            for (int j = cj - w; j <= cj + w; j++)
                for (int i = ci - w; i <= ci + w; i++)
                {
                    if (i >= 0 && j >= 0 && i < n && j < n && _level.Open[j * n + i]) continue;
                    double nx = MathUtil.Clamp(x, o + i * g, o + (i + 1) * g), ny = MathUtil.Clamp(y, o + j * g, o + (j + 1) * g);
                    double dx = x - nx, dy = y - ny, l = MathUtil.Hypot(dx, dy);
                    if (l >= r || l < 1e-9) continue;
                    double ex = dx / l * (r - l), ey = dy / l * (r - l);
                    right = Math.Max(right, ex); left = Math.Min(left, ex);
                    up = Math.Max(up, ey); down = Math.Min(down, ey);
                }
            px = right + left;
            py = up + down;
            if (through is Vec2 t && px * t.X + py * t.Y is < 0 and var back) (px, py) = (px - back * t.X, py - back * t.Y);
            if (Ok(x + px, y + py)) (x, y) = (x + px, y + py);
            at = new Vec2(x, y);
        }
        _feet = at;
        _terrain.MovePrim(_prim, new Vec3(at.X, at.Y, _z));
    }
}
