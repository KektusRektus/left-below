using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Missions;

/// <summary>The test lab: breakers of several kinds round the way in, and how well they were thrown.</summary>
public sealed partial class Mission
{
    /// <summary>One breaker of the lab. It can be opened again.</summary>
    /// <param name="Askew">How far its front is turned away from the way in [rad]: nobody parks quite straight.</param>
    public sealed record Station(string Name, LeverParams Lever, double Askew);

    public static readonly IReadOnlyList<Station> Stations = new Station[]
    {
        new("standard", new() { Latches = false }, 0),
        new("low, soft", new() { Latches = false, Height = 0.21, Spring = 0.4 }, 25 * MathUtil.Deg),
        new("high, stiff", new() { Latches = false, Height = 0.27, Spring = 0.9 }, -20 * MathUtil.Deg),
        new("askew, sluggish", new() { Latches = false, Drag = 0.14, Spring = 0.6 }, 50 * MathUtil.Deg),
    };

    /// <summary>The best of each: how long it took from when the arm was out [s], and how loud it was (0..1).</summary>
    public sealed record LabRecord(int Times, double Fastest, double Quietest);
    private LabRecord?[] _lab = Array.Empty<LabRecord?>();
    private double _threw;
    public LabRecord? RecordOf(int station) => _lab[station];

    /// <summary>What else there is to work on in the lab. Once done it is put back as soon as nobody is at it any more.</summary>
    public IReadOnlyList<Work.WorkPiece> Bench => _bench;
    private readonly List<Work.WorkPiece> _bench = new();
    private static readonly string[] BenchNames = { "bricked-up doorway", "pump set, screws", "gun post, welds", "door circuit", "filing cabinet", "letter", "equipment rack", "power unit", "sensor head", "cable drum" };
    private double[] _benchAt = Array.Empty<double>(), _benchBest = Array.Empty<double>();
    public double? BestOf(int bench) => _benchBest[bench] is < 1e9 and var b ? b : null;

    private void SetUpBench(BunkerLevel level, bool[] walk, List<Vec2> taken)
    {
        for (int i = 0; i < BenchNames.Length; i++)
        {
            bool wall = i == 0;
            if (Free(level, walk, taken, 11, wall ? 0.60 : 0.45, wall ? 2.2 : 1.7, false) is not { } at) continue;
            taken.Add(at);
            var foot = new Vec3(at.X, at.Y, _terrain.Height(at.X, at.Y));
            double yaw = MissionProps.Front(_terrain, foot, 0.4 + 0.7 * i);
            Mat3 turn = Mat3.FromYawPitchRoll(yaw, 0, 0);
            Vec3 On(double x, double y, double z) => foot + turn * new Vec3(x, y, z);
            switch (i)
            {
                case 3: // on a frame
                    foreach (int side in new[] { -1, 1 }) _terrain.AddBox(On(side * 0.10, -0.075, 0.20), new Vec3(0.04, 0.04, 0.40), turn, Materials.PaintedSteel, "stand");
                    _terrain.AddBox(On(0, -0.075, 0.02), new Vec3(0.40, 0.30, 0.03), turn, Materials.PaintedSteel, "stand");
                    break;
                case 5: // in a tray
                    _terrain.AddBox(On(0, -0.03, 0.09), new Vec3(0.30, 0.14, 0.18), turn, Materials.Wood, "crate");
                    break;
            }
            _bench.Add(i switch
            {
                1 => Work.WorkKinds.Machine("pump", foot, yaw, 3), 2 => Work.WorkKinds.Machine("sentry", foot, yaw, 5, 2), 3 => Work.WorkKinds.Circuit(On(0, 0, 0.05), yaw, -1), 4 => Work.WorkKinds.Cabinet(foot, yaw),
                6 => Work.WorkKinds.Machine("rack", foot, yaw, 4, 2), 7 => Work.WorkKinds.Machine("loader", foot, yaw, 6, 2), 8 => Work.WorkKinds.Machine("stalker", foot, yaw, 7, 2), 9 => Work.WorkKinds.Machine("rigger", foot, yaw, 8, 2),
                5 => Work.WorkKinds.Letter(On(0, 0.035, 0.18), turn * Mat3.FromQuat(Quat.FromAxisAngle(Vec3.UnitX, 0.7))), _ => Work.WorkKinds.Wall(foot, yaw, 1),
            });
            _benchNames.Add(BenchNames[i]);
        }
        (_benchAt, _benchBest) = (new double[_bench.Count], new double[_bench.Count]);
        Array.Fill(_benchBest, double.PositiveInfinity);
        for (int i = 0; i < _bench.Count; i++) _bench[i].Key = "bench" + i;
    }
    private readonly List<string> _benchNames = new();

    /// <summary>Looks after the bench: takes the time, and puts back what is done.</summary>
    internal void Mind(World world)
    {
        for (int i = 0; i < _bench.Count; i++)
        {
            Work.WorkPiece w = _bench[i];
            if (!w.Finished)
            {
                // from the first moment a hand is out at it
                bool at = false;
                foreach (Robots.IRobot r in world.Units) at |= r is Robots.Walkers.WalkerRobot { Hand: { Out: >= 1 } h } && ReferenceEquals(h.At, w);
                if (_benchAt[i] <= 0) _benchAt[i] = at ? world.Time : 0;
                continue;
            }
            if (_benchAt[i] > 0) (_benchBest[i], _benchAt[i]) = (Math.Min(_benchBest[i], world.Time - _benchAt[i]), -world.Time);
            if (world.Time + _benchAt[i] < 6) continue;
            bool near = false;
            foreach (Robots.IRobot r in world.Units) near |= (r.Position - w.At).Length < 1.0 + (w.Kind == "wall" ? 0.4 : 0) || r is Robots.Walkers.WalkerRobot { Hand: { } h } && (h.Tip - w.At).Length < 1.5;
            if (near) continue;
            world.Renew(w);
            _benchAt[i] = 0;
        }
    }

    private void SetUpLab(BunkerLevel level)
    {
        _lab = new LabRecord?[Stations.Count];
        bool[] walk = level.Walk();
        var taken = new List<Vec2>();
        foreach (Station s in Stations)
        {
            Vec2 at = Free(level, walk, taken) ?? FreeSpot(level, level.Spawn);
            taken.Add(at);
            // its front (its y) to where the units come in
            double yaw = Math.Atan2(level.Spawn.Y - at.Y, level.Spawn.X - at.X) - Math.PI / 2 + s.Askew;
            var foot = new Vec3(at.X, at.Y, _terrain.Height(at.X, at.Y));
            Switches.Add(new Switch(foot, s.Name, MissionProps.Breaker(_terrain, foot, yaw, s.Lever, turned: true)));
        }
        SetUpBench(level, walk, taken);
    }

    /// <summary>The nearest free place to the way in, with room to drive round.</summary>
    private Vec2? Free(BunkerLevel level, bool[] walk, List<Vec2> taken, double far = 5, double half = 0.45, double apart = 1.9, bool seen = true)
    {
        for (double r = 1.7; r < far; r += 0.25)
            for (int k = 0; k < 24; k++)
            {
                double a = k * Math.Tau / 24;
                var p = new Vec2(level.Spawn.X + r * Math.Cos(a), level.Spawn.Y + r * Math.Sin(a));
                bool ok = (p - new Vec2(level.Base.X, level.Base.Y)).Length > 1.2 && Spot(level, p, half, 0.1, walk) is not null;
                foreach (Vec2 t in taken) ok &= (t - p).Length > apart;
                // and nothing between it and them
                for (double d = 0; d < r - 0.4 && ok && seen; d += 0.1) ok = !_terrain.SolidAt(new Vec3(level.Spawn.X + d * Math.Cos(a), level.Spawn.Y + d * Math.Sin(a), 0.2));
                if (ok) return p;
            }
        return null;
    }

    /// <summary>A hand has thrown one.</summary>
    /// <param name="since">When that arm was out.</param>
    /// <returns>Whether it was quicker than ever before.</returns>
    internal bool Thrown(Switch s, bool on, double loud, double time, double since)
    {
        int i = Switches.IndexOf(s);
        double took = time - Math.Max(since, _threw);
        _threw = time;
        if (Kind != JobKind.Lab || !on) return false;
        bool best = _lab[i] is { } was && took < was.Fastest - 0.05;
        _lab[i] = _lab[i] is { } b ? new(b.Times + 1, Math.Min(b.Fastest, took), Math.Min(b.Quietest, loud)) : new(1, took, loud);
        return best;
    }

    private List<Objective> JudgeLab()
    {
        var l = new List<Objective>();
        for (int i = 0; i < Switches.Count; i++)
            l.Add(new Objective($"Breaker {i + 1}: {Stations[i].Name}", Switches[i].On, Switches[i].On ? 1 : 0,
                _lab[i] is { } b ? $"{b.Fastest:F1} s · noise {b.Quietest * 100:F0} %" : "open"));
        for (int i = 0; i < _bench.Count; i++) l.Add(new Objective(char.ToUpperInvariant(_benchNames[i][0]) + _benchNames[i][1..], _bench[i].Finished, _bench[i].Count is { Of: > 0 } c ? (double)c.Done / c.Of : 0, BestOf(i) is { } b ? $"{b:F1} s" : $"{_bench[i].Count.Done}/{_bench[i].Count.Of}"));
        return l;
    }
}
