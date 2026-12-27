using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Game.Debug;

/// <summary>Who does what in a <see cref="Film"/>. Units are counted from 0 in the order of the team, times are seconds of the film:
/// <c>place time x y yaw unit</c> puts one somewhere, <c>go time x y speed unit</c> drives it there, <c>tour speed unit…</c> sends these through all the rooms, again and again,
/// <c>fire time what unit</c> (gun, turret, grenade, flash, strobe, flame, siren), <c>foe time breed x y</c> puts a hostile machine there, <c>radio ideal</c>,
/// <c>pace time factor</c>, <c>plan time metres x y</c> (the map from above), <c>keep time file</c> and <c>recall file</c> (the map), <c>chart</c> prints the floor.</summary>
public sealed class FilmCast
{
    private readonly LevelDebugView _level;
    private readonly List<(double T, Action Do)> _cues = new();
    private readonly Dictionary<int, (Vec2 To, double Speed)> _going = new();
    private readonly List<Tour> _tours = new();
    private readonly HashSet<int> _visited = new();
    private bool _ideal;

    private sealed class Tour
    {
        public int Unit, Room = -1, At;
        /// <summary>Until then it backs out of where it got stuck [s].</summary>
        public double Back;
        public double Speed, Since;
        public Vec2 Last;
        public List<Vec2> Way = new();
    }

    public FilmCast(LevelDebugView level) => _level = level;

    /// <summary>One line of the file; false: it is not for the cast.</summary>
    public bool Read(string[] w)
    {
        double F(int i) => double.Parse(w[i], CultureInfo.InvariantCulture);
        int U(int i) => w.Length > i ? int.Parse(w[i]) : 0;
        switch (w[0])
        {
            case "place": { var (at, yaw, u) = (new Vec2(F(2), F(3)), F(4) * Math.PI / 180, U(5)); Cue(F(1), () => { if (View(u) is { } v) { _going.Remove(u); v.Directed = v.Directed is null ? null : (new Vec2(0, 0), 0); v.World.Place(v.Unit, at, yaw); } }); break; }
            case "go": { var (at, speed, u) = (new Vec2(F(2), F(3)), F(4), U(5)); Cue(F(1), () => _going[u] = (at, speed)); break; }
            case "tour": for (int i = 2; i < w.Length; i++) _tours.Add(new Tour { Unit = U(i), Speed = F(1) }); break;
            case "fire": { var (what, u) = (w[2], U(3)); Cue(F(1), () => { if (View(u) is { Walker: { } by } v) Fire(v, by, what); else if (View(u) is { } h) h.World.FireStrobe(h.Unit); }); break; }
            case "foe": { var (kind, at) = (w[2], new Vec2(F(3), F(4))); Cue(F(1), () => Foe(kind, at)); break; }
            case "radio": _ideal = true; break;
            case "pace": { double k = F(2); Cue(F(1), () => _level.TimeScale = k); break; }
            case "plan": { var (span, at) = ((float)F(2), new Vec2(F(3), F(4))); Cue(F(1), () => _level.ShowPlan(span, at)); break; }
            case "keep": { string to = w[2]; Cue(F(1), () => _level.KeepMap(to)); break; }
            case "recall": { string from = w[1]; Cue(0, () => _level.RecallMap(from)); break; }
            case "chart": Cue(0, Chart); break;
            default: return false;
        }
        return true;
    }

    private void Cue(double t, Action act) => _cues.Add((t, act));
    private HopperDebugView? View(int unit) => unit < _level.Run.Team.Count ? _level.Known(_level.Run.Team[unit]) : null;

    public void Step(double time)
    {
        _level.Runner.Settle();
        for (int i = 0; i < _cues.Count; i++)
            if (_cues[i].T <= time) { _cues[i].Do(); _cues.RemoveAt(i--); }
        for (int u = 0; u < _level.Run.Team.Count; u++)
            if (_ideal && View(u) is { } v) v.Spared = v.Link.Ideal = v.Unit.Battery.Infinite = true;
        foreach (Tour t in _tours) Lead(t);
        foreach (var (u, (to, speed)) in _going)
        {
            if (View(u) is not { Walker: { } w } v) continue;
            Vec2 d = to - new Vec2(w.Position.X, w.Position.Y);
            double off = Math.IEEERemainder(Math.Atan2(d.Y, d.X) - w.Attitude.Yaw, 2 * Math.PI), away = d.Length;
            v.Directed = away < 0.12 ? (new Vec2(0, 0), 0)
                : (new Vec2(Math.Abs(off) > 0.6 ? 0 : speed * Math.Min(1, away / 0.3) * Math.Cos(off), 0), Math.Clamp(3 * off, -w.Params.Chassis.TopTurn, w.Params.Chassis.TopTurn));
        }
    }

    private static void Fire(HopperDebugView v, WalkerRobot w, string what)
    {
        switch (what)
        {
            case "gun": v.World.FireShotgun(w); break;
            case "turret": v.World.SwitchTurret(w); break;
            case "grenade": v.World.FireLauncher(w); break;
            case "flash": v.World.ThrowFlashbang(w); break;
            case "flame": v.World.LightFlamer(w); break;
            case "siren": v.World.SwitchSiren(w); break;
            default: v.World.FireStrobe(w); break;
        }
    }

    private void Foe(string kind, Vec2 at)
    {
        if (View(0) is { } v && Array.Find(LeftBelow.Sim.Creatures.Breed.All, b => b.Name.Equals(kind, StringComparison.OrdinalIgnoreCase)) is { } breed)
            v.World.AddPack(v.Site.Level, new Rng(5), new LeftBelow.Sim.Creatures.ThingParams { Breed = breed }, at);
    }

    /// <summary>A unit goes through the rooms nobody has been to, the nearest first.</summary>
    private void Lead(Tour t)
    {
        if (View(t.Unit) is not { } v) return;
        var here = new Vec2(v.Unit.Position.X, v.Unit.Position.Y);
        double now = v.World.Time;
        if ((here - t.Last).Length > 0.15) (t.Last, t.Since) = (here, now);
        bool stuck = now - t.Since > 5;
        if (t.Way.Count > 0 && !stuck && now >= t.Back)
        {
            while (t.At < t.Way.Count - 1 && (t.Way[t.At] - here).Length < 0.55) t.At++;
            if ((t.Way[^1] - here).Length > 0.4) { _going[t.Unit] = (t.Way[t.At], t.Speed); return; }
        }
        if (stuck) (t.Since, t.Back) = (now + 1.5, now + 1.5);
        if (now < t.Back) { _going.Remove(t.Unit); v.Directed = (new Vec2(-0.4, 0), (int)(now / 1.5) % 2 == 0 ? 0.8 : -0.8); return; }
        var level = v.Site.Level;
        var ways = new Paths(level, here);
        (int Room, List<Vec2>? Way) best = (-1, null);
        for (int i = 0; i < level.Rooms.Count; i++)
            if (!_visited.Contains(i) && !level.IsSealed(level.Rooms[i]) && ways.To(level.Rooms[i].Center) is { Count: > 0 } way && (best.Way is null || way.Count < best.Way.Count)) best = (i, way);
        t.Way.Clear();
        if (best.Way is null) { if (_visited.Count > 0) GD.Print($"film: all rooms seen at {now:F0} s"); _visited.Clear(); return; }
        _visited.Add(best.Room);
        (t.Room, t.Way, t.At) = (best.Room, best.Way, 0);
    }

    /// <summary>The shortest ways from one place over the walkable cells, clear of the walls.</summary>
    private sealed class Paths
    {
        private readonly LeftBelow.Sim.Levels.BunkerLevel _on;
        private readonly int[] _from;
        private readonly bool[] _free;

        public Paths(LeftBelow.Sim.Levels.BunkerLevel level, Vec2 start)
        {
            _on = level;
            bool[] walk = level.Walk();
            int n = level.OpenN;
            _free = new bool[walk.Length];
            for (int j = 1; j < n - 1; j++)
                for (int i = 1; i < n - 1; i++)
                {
                    bool all = true;
                    for (int q = 0; q < 9; q++) all &= walk[(j + q / 3 - 1) * n + i + q % 3 - 1];
                    _free[j * n + i] = all;
                }
            _from = new int[walk.Length];
            Array.Fill(_from, -1);
            int s = Nearest(start);
            if (s < 0) return;
            _from[s] = s;
            var queue = new Queue<int>();
            queue.Enqueue(s);
            while (queue.TryDequeue(out int k))
                foreach (int m in new[] { k - 1, k + 1, k - n, k + n })
                    if (_free[m] && _from[m] < 0) { _from[m] = k; queue.Enqueue(m); }
        }

        private Vec2 Middle(int k) => new(_on.Terrain.Origin + (k % _on.OpenN + 0.5) * _on.OpenCell, _on.Terrain.Origin + (k / _on.OpenN + 0.5) * _on.OpenCell);

        private int Nearest(Vec2 p)
        {
            int best = -1;
            for (int k = 0; k < _free.Length; k++) if (_free[k] && (best < 0 || (Middle(k) - p).Length < (Middle(best) - p).Length)) best = k;
            return best;
        }

        public List<Vec2>? To(Vec2 goal)
        {
            int k = Nearest(goal);
            if (k < 0 || _from[k] < 0 || (Middle(k) - goal).Length > 1.5) return null;
            var way = new List<Vec2> { Middle(k) };
            while (_from[k] != k) way.Add(Middle(k = _from[k]));
            way.Reverse();
            return way;
        }
    }

    /// <summary>The floor in letters, north up, a column for every 0.25 m: # wall, . open, f something stands there; then the rooms.</summary>
    private void Chart()
    {
        if (View(0) is not { } v) return;
        var level = v.Site.Level;
        int n = level.OpenN;
        for (int j = n - 1; j >= 0; j--)
            GD.Print($"{level.Terrain.Origin + (j + 0.5) * level.OpenCell,7:F2} " + string.Concat(Enumerable.Range(0, n).Select(i => !level.Open[j * n + i] ? '#' : level.Furnished(j * n + i) ? 'f' : '.')));
        GD.Print($"x from {level.Terrain.Origin:F2}, {level.OpenCell} m a column");
        foreach (var r in level.Rooms) GD.Print($"room ({r.Center.X:F1}, {r.Center.Y:F1}) {r.Width:F1} x {r.Depth:F1}{(level.IsSealed(r) ? " sealed" : "")}");
    }
}
