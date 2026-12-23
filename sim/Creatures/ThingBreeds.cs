using System;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Robots;

namespace Saltopto.Sim.Creatures;

/// <summary>What the other breeds do: the husk that keeps coming, the swarm, the spider under the ceiling.</summary>
public sealed partial class Thing
{
    public const double HuskSpeed = 0.34, SwarmSpeed = 0.42, SwarmRush = 0.65, CrawlSpeed = 0.45, ScuttleSpeed = 1.3;
    /// <summary>The spider drops on what comes within this of the point below it [m].</summary>
    public const double DropRange = 0.75;
    /// <summary>A light this close scatters a swarm, for this long [m, s].</summary>
    public const double ScatterRange = 3.0, ScatterTime = 3.5;

    private readonly Pack? _pack;
    private double _hitAt = -9, _lostAt = -9, _now, _ceiling, _seenSince = -1;
    private int _lives;
    private Vec2 _offset;

    // ---------------------------------------------------------------- the husk

    /// <summary>Roams till it hears or sees a unit; then it walks to it, watched or not, and strikes again and again.</summary>
    private void Press(double dt, double time, IRobot r, bool sees, double d)
    {
        if (sees && !r.Trapped) { State = ThingState.Attack; _goal = null; }
        if (State == ThingState.Attack)
        {
            if (time - _lastSightTime > 12 || !r.Armed) { StartHunt(new Vec3(_lastSeenRobot.X, _lastSeenRobot.Y, 0), time); return; }
            if (time - _hitAt < 3.5) return; // it stands over what it hit
            if (Reaches(r, d, Girth + 0.25) && Math.Abs(r.Position.Z - 0.4) < Tall) { Strike(time, r, d); _hitAt = time; return; }
            Walk(dt, HuskSpeed, sees ? new Vec2(r.Position.X, r.Position.Y) : _lastSeenRobot, away: false, time);
            return;
        }
        Wander(dt, time, 0.7 * HuskSpeed, HuskSpeed);
    }

    /// <summary>Roam and hunt as every walking creature does them.</summary>
    private void Wander(double dt, double time, double roam, double hunt)
    {
        if (State == ThingState.Hunt && (time > _phaseUntil || (_goal is Vec2 hg && Flat(new Vec3(hg.X, hg.Y, 0)) < 0.5)))
        {
            State = ThingState.Roam;
            _goal = null;
            _phaseUntil = time + 3;
        }
        if (State != ThingState.Hunt)
        {
            State = ThingState.Roam;
            if (time < _phaseUntil) return;
            if (_goal is not Vec2 g || Flat(new Vec3(g.X, g.Y, 0)) < 0.6) _goal = RandomRoom();
        }
        Walk(dt, State == ThingState.Hunt ? hunt : roam, _goal!.Value, away: false, time);
    }

    // ---------------------------------------------------------------- the swarm

    private void Swarm(double dt, double time, IRobot r, bool sees, double d)
    {
        Pack k = _pack!;
        if (sees && !r.Airborne && d < 3.5) { k.Goal = new Vec2(r.Position.X, r.Position.Y); k.Until = time + 5; k.Hunting = true; }
        if (ReferenceEquals(k.Leader, this))
        {
            if (time > k.Until) k.Hunting = false;
            if (!k.Hunting && (k.Goal is not Vec2 g || Flat(new Vec3(g.X, g.Y, 0)) < 0.7)) k.Goal = RandomRoom();
        }
        if (k.Goal is not Vec2 to) return;
        State = k.Hunting ? d < 1.5 ? ThingState.Attack : ThingState.Hunt : ThingState.Roam;
        if (d < Girth + 0.20 && r.Position.Z < 0.6 && r.Armed)
        {
            if (time - _hitAt < 1.4) return; // holds on and gnaws
            _hitAt = time;
            Strike(time, r, Math.Max(d, 0.05));
            return;
        }
        // each keeps its own way beside the others, and changes it
        if (_rng.NextDouble() < 0.03) _offset = new Vec2((_rng.NextDouble() - 0.5) * 1.1, (_rng.NextDouble() - 0.5) * 1.1);
        Vec2 at = d < 1.2 && k.Hunting ? new Vec2(r.Position.X, r.Position.Y) : to + _offset;
        if (!OpenAt(at)) at = to;
        Walk(dt, (k.Hunting ? SwarmRush : SwarmSpeed) * (0.8 + 0.4 * _rng.NextDouble()), at, away: false, time);
    }

    private void Scatter(double time)
    {
        _fleeUntil = Math.Max(_fleeUntil, time + ScatterTime * (0.7 + 0.6 * _rng.NextDouble()));
        if (_pack is { } k) { k.Hunting = false; k.Goal = null; }
    }

    // ---------------------------------------------------------------- the spider

    private void Ambush(double dt, double time, IRobot r, double d)
    {
        // the ceiling where it is now: it goes under beams, pipes and lintels
        _ceiling = _terrain.RoofAt(Position.X, Position.Y, 1.2, BunkerGenerator.WallHeight) - 0.02;
        double roof = _ceiling - Tall / 2;
        if (State != ThingState.Attack && _z > roof) _z = Math.Max(roof, _z - 1.5 * dt);
        if (State == ThingState.Attack)
        {
            // the drop: down fast, a little towards the unit
            _z = Math.Max(Tall / 2, _z - 4.5 * dt);
            if (d > 0.05) Walk(dt, 1.4, new Vec2(r.Position.X, r.Position.Y), away: false, time);
            else MoveTo(new Vec2(Position.X, Position.Y));
            if (d < Girth + 0.2 && LineOfSight(r.Position) && Math.Abs(r.Position.Z - _z) < 0.4) { Strike(time, r, Math.Max(d, 0.05)); Retreat(time, 25); }
            else if (time > _phaseUntil) Retreat(time, 10);
            return;
        }
        if (_z < roof - 0.01)
        {
            _z = Math.Min(roof, _z + 0.9 * dt);
            MoveTo(new Vec2(Position.X, Position.Y));
            Moving = true;
            return;
        }
        bool looked = time - SeenTime < WatchHold;
        if (!looked) _seenSince = -1;
        else if (_seenSince < 0) _seenSince = time;
        // found out: it goes somewhere else
        if (looked && time - _seenSince > 1.5 && d > DropRange) { _goal = NewLair(null); _seenSince = -1; State = ThingState.Fleeing; _phaseUntil = time + 8; }
        if (_goal is Vec2 g && Flat(new Vec3(g.X, g.Y, 0)) > 0.25 && time < _phaseUntil)
        {
            Walk(dt, State == ThingState.Fleeing ? ScuttleSpeed : CrawlSpeed, g, away: false, time);
            return;
        }
        if (_goal is not null || State is ThingState.Hunt or ThingState.Fleeing) { _goal = null; _phaseUntil = time + 60 + 60 * _rng.NextDouble(); }
        State = ThingState.Lurk;
        if (d < DropRange && time >= _cooldownUntil && !r.Trapped && r.Position.Z < _z && LineOfSight(r.Position))
        {
            State = ThingState.Attack;
            _phaseUntil = time + 1.2;
            return;
        }
        if (time > _phaseUntil) { _goal = NewLair(null); _phaseUntil = time + 40; State = ThingState.Hunt; }
    }

    private void Retreat(double time, double rest)
    {
        _cooldownUntil = time + rest * Params.Cooldown;
        _goal = NewLair(null);
        State = ThingState.Fleeing;
        _phaseUntil = time + 12;
    }

    /// <summary>A place to hang: near <paramref name="near"/>, else anywhere a few metres off, in a passage if it can be.</summary>
    private Vec2 NewLair(Vec2? near)
    {
        Vec2 c = near ?? new Vec2(Position.X, Position.Y), best = c;
        double worth = double.MinValue;
        for (int k = 0; k < 24; k++)
        {
            double a = Math.Tau * _rng.NextDouble(), l = near is null ? 2.5 + 4 * _rng.NextDouble() : 1.5 * _rng.NextDouble();
            var p = new Vec2(c.X + l * Math.Cos(a), c.Y + l * Math.Sin(a));
            if (!OpenAt(p)) continue;
            // the fewer open cells around, the more surely something passes right under it
            int open = 0;
            for (int i = 0; i < 8; i++) if (OpenAt(new Vec2(p.X + 0.8 * Math.Cos(i * Math.Tau / 8), p.Y + 0.8 * Math.Sin(i * Math.Tau / 8)))) open++;
            double w = -open + 0.5 * _rng.NextDouble();
            if (w > worth) { worth = w; best = p; }
        }
        return best;
    }

    /// <summary>A hit: shove, damage, a deaf radio.</summary>
    private void Strike(double time, IRobot r, double d)
    {
        Breed b = Params.Breed;
        double tx = r.Position.X - Position.X, ty = r.Position.Y - Position.Y;
        r.Kick(new Vec3(tx / d * b.Shove, ty / d * b.Shove, 0.4 * b.Shove), new Vec3(3 * b.Shove * (_rng.NextDouble() - 0.5), 3 * b.Shove * (_rng.NextDouble() - 0.5), b.Shove));
        r.Hurt(b.Damage);
        if (b.Jam > 0 && r.Radio is { } radio) radio.JamUntil = time + b.Jam;
        Attacks++;
    }
}
