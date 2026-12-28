using System.Collections.Generic;
using Godot;
using LeftBelow.Game.Debug;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Game.Audio;

/// <summary>
/// Short musical shocks: something attacks, a picture has something in it that should not be there, the first of the dead. They are
/// worth something only while they are rare, so there is one clock for all of them: after one, none for a while, and each kind has
/// a longer pause of its own. An attack may come sooner after another one than the rest. Not heard on the unit's microphone: this is
/// for the operator, on the music bus.
/// </summary>
public partial class Stingers : Node
{
    /// <summary>Quiet after any of them [s]; an attack needs only the shorter one.</summary>
    public const double Rest = 50, RestBeforeAttack = 15;

    /// <summary>What there is: how long until the same kind may come again [s], and how loud it is [dB].</summary>
    private static readonly Dictionary<string, (double Again, float Db)> Kinds = new()
    {
        ["stinger_attack"] = (60, -4), ["stinger_sight"] = (120, -5), ["stinger_low"] = (300, -7),
    };

    private readonly SoundBank? _bank;
    private readonly Dictionary<string, double> _last = new();
    private readonly HashSet<Thing> _attacking = new(), _met = new();
    private readonly List<(double Due, string Cue)> _soon = new();
    private double _clock, _any = double.NegativeInfinity;
    private object? _world;
    private int _events, _photos;
    private bool _dead, _stray;

    /// <summary>The music is loud enough by itself: an attack needs none.</summary>
    public bool Covered { get; set; }

    public Stingers(SoundBank? bank) => _bank = bank;
    public Stingers() : this(null) { }

    /// <summary>How many were played (for checks).</summary>
    public int Played { get; private set; }

    /// <summary>Asks for one; most of the time nothing comes of it.</summary>
    public bool Ask(string cue)
    {
        if (Covered && cue == "stinger_attack") return false;
        var (again, db) = Kinds[cue];
        if (_clock - _any < (cue == "stinger_attack" ? RestBeforeAttack : Rest) || (_last.TryGetValue(cue, out double at) && _clock - at < again)) return false;
        _any = _last[cue] = _clock;
        Played++;
        _bank?.Play(cue, db);
        return true;
    }

    public void Update(HopperDebugView h, double delta)
    {
        _clock += delta;
        if (!ReferenceEquals(_world, h.World))
        {
            _world = h.World;
            (_events, _photos) = (h.World.Events.Count, h.Station.Photos.Count);
            _attacking.Clear();
        }
        for (int i = _soon.Count - 1; i >= 0; i--)
        {
            if (_clock < _soon[i].Due) continue;
            Ask(_soon[i].Cue);
            _soon.RemoveAt(i);
        }
        Vec3 here = h.Unit.Position;
        foreach (Thing t in h.Things)
        {
            if (t.StrikeAt is null) { _attacking.Remove(t); continue; }
            if ((t.Position - here).Length < 9 && _attacking.Add(t)) Ask("stinger_attack");
        }
        for (; _events < h.World.Events.Count; _events++)
        {
            WorldEvent e = h.World.Events[_events];
            // (when the picture is there, not when it is taken)
            if (e.Kind == "figure") _soon.Add((_clock + 0.55, "stinger_low")); // (hardly to be seen, and no louder than that)
        }
        // the first picture of a machine
        if (h.Station.Photos.Count != _photos)
        {
            _photos = h.Station.Photos.Count;
            foreach (Thing t in h.Things)
                if (!t.Dead && t.Breed.Mind != Mind.Swarm && (t.Position - here).Length < 7 && !_met.Contains(t) && t.Sees(here) && Ahead(h, t.Position)) { _met.Add(t); Ask("stinger_sight"); }
        }
        if (!_stray && h.Station.Stray is not null) { _stray = true; Ask("stinger_low"); }
        if (!_dead)
            foreach (Remains r in h.World.Remains)
                if (!r.Gone && (r.Middle - here).Length < 2.5 && Ahead(h, r.Middle)) { _dead = true; Ask("stinger_low"); break; }
    }

    private static bool Ahead(HopperDebugView h, Vec3 p)
    {
        Vec3 d = p - h.Unit.Position;
        double yaw = h.Unit.Attitude.Yaw;
        return d.X * System.Math.Cos(yaw) + d.Y * System.Math.Sin(yaw) > 0.85 * MathUtil.Hypot(d.X, d.Y);
    }
}
