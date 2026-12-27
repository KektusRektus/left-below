using System;
using System.Collections.Generic;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Work;

namespace LeftBelow.Sim;

/// <summary>A place in a wall of the building where a saw can start.</summary>
/// <param name="Face">On the surface in the middle of the block, at the height of the block's middle.</param>
/// <param name="At">On the floor in the middle of the wall.</param>
/// <param name="Blind">There is rock behind it.</param>
/// <param name="Cells">What one can walk through once it is open.</param>
public sealed record WallSpot(Vec3 Face, Vec3 At, double Yaw, double Thick, bool Blind, int[] Cells);

/// <summary>Saws go through every wall of the building, not only through what was bricked up. A wall becomes something to work on where a
/// saw starts, and a wall like any other again when nothing was cut.</summary>
public sealed partial class World
{
    /// <summary>In an <see cref="ArmOption"/>: a wall that nobody has started on.</summary>
    internal const int AnyWall = -2;
    /// <summary>It starts from no further than this, and no more askew than this.</summary>
    private const double WallNear = 0.75, WallSquare = 0.75, Crumbles = 0.45, ShowsRock = 0.5, KeptRock = 0.45;

    private readonly List<(WorkPiece Piece, WallSpot Spot, double Since)> _cuts = new();
    private int _cut;

    /// <summary>There is a wall before a unit with a saw, whether it can start there or not.</summary>
    public bool AtWall(WalkerRobot w)
    {
        if (w.Params.Loadout.Arm is not { } arm || !arm.Has(HandTool.Saw)) return false;
        Vec3 way = Mat3.FromQuat(w.Attitude) * Vec3.UnitX, s = Shoulder(w);
        return Terrain.RayAll(s with { Z = Terrain.Height(s.X, s.Y) + 0.30 }, (way with { Z = 0 }).Normalized(), WallNear, null) is { Material: Levels.Materials.Concrete };
    }

    /// <summary>Where the saw of a unit would start on the wall before it (null: it has none, or there is no plain piece of wall).</summary>
    public WallSpot? WallBefore(WalkerRobot w)
    {
        if (w.Params.Loadout.Arm is not { } arm || !arm.Has(HandTool.Saw) || Terrain is not Levels.Terrain ground) return null;
        Vec3 way = Mat3.FromQuat(w.Attitude) * Vec3.UnitX, s = Shoulder(w);
        way = (way with { Z = 0 }).Normalized();
        s = s with { Z = Terrain.Height(s.X, s.Y) + 0.30 };
        if (Terrain.RayAll(s, way, WallNear, null) is not { } hit || hit.Material != Levels.Materials.Concrete) return null;
        Vec3 n = hit.Normal;
        if (Math.Max(Math.Abs(n.X), Math.Abs(n.Y)) < 0.999 || -Vec3.Dot(n, way) < WallSquare) return null;
        // (straight before the arm, whichever way the unit looks: a little to the side, and the far line is out of the wrist's turn)
        Vec3 face = (s - n * Vec3.Dot(s - (s + way * hit.T), n)) with { Z = 0 }, side = new(-n.Y, n.X, 0);
        WallSpot? blind = null;
        for (int k = 0; k <= 4; k++)
        {
            double u = 0.02 * ((k + 1) / 2) * (k % 2 == 0 ? 1 : -1);
            if (Spot(ground, face + side * u, n) is not { } spot) continue;
            if (!spot.Blind) return spot;
            blind ??= spot;
        }
        return blind;
    }

    private WallSpot? Spot(Terrain ground, Vec3 face, Vec3 n)
    {
        const double half = WorkKinds.WallWide / 2, block = WorkKinds.BlockWide / 2, high = WorkKinds.BlockHigh + WorkKinds.CutOver;
        Vec3 side = new(-n.Y, n.X, 0);
        foreach (var (p, _, _) in _cuts)
        {
            Vec3 l = p.Local(face);
            if (Math.Abs(l.X) < WorkKinds.WallWide + 0.02 && Math.Abs(l.Y) < p.Thick / 2 + 0.1) return null;
        }
        // flat, a wall all over, and nothing on it or before it
        for (int i = 0; i <= 8; i++)
        {
            Vec3 p = face + side * ((i / 4.0 - 1) * (half - 0.005));
            if (Math.Abs(ground.Height(p.X + 0.2 * n.X, p.Y + 0.2 * n.Y)) > 0.03) return null;
            for (int k = 0; k <= 4; k++)
            {
                Vec3 q = p with { Z = 0.04 + k / 4.0 * (high - 0.05) };
                if (!ground.Inside(q - n * 0.01, w => w.Kind == "wall" && w.Material == Levels.Materials.Concrete)) return null;
                for (double v = 0.012; v < 0.34; v += 0.055) if (ground.SolidAt(q + n * v)) return null;
            }
        }
        double g = _site?.OpenCell ?? 0.05;
        int most = (int)Math.Round(WorkKinds.MostThick / g), thick = 0;
        bool All(int deep, double wide, bool open)
        {
            for (int i = 0; i <= 8; i++) if (Hollow(face + side * ((i / 4.0 - 1) * wide) - n * ((deep + 0.5) * g)) != open) return false;
            return true;
        }
        while (thick <= most && All(thick, half - 0.005, false)) thick++;
        bool blind = thick > most || thick == 0 || !All(thick, block - 0.01, true) || !All(thick + 1, block - 0.01, true) || Math.Abs(Beyond(ground, face - n * ((thick + 1) * g))) > 0.03;
        double deep = blind ? _site?.OpenCell ?? 0.25 : thick * g;
        return new WallSpot(face with { Z = WorkKinds.BlockHigh / 2 }, face - n * (deep / 2), Math.Atan2(-n.X, n.Y), deep, blind, blind ? Array.Empty<int>() : Passage(face, side, n, thick));
    }

    private static double Beyond(Terrain ground, Vec3 p) => ground.Height(p.X, p.Y);

    /// <summary>One could stand there, were one there: a room, a passage, a chamber that somebody closed up.</summary>
    private bool Hollow(Vec3 p)
    {
        if (_site is not { } level) return !Terrain.SolidAt(p with { Z = 0.3 });
        return level.IsOpen(p.X, p.Y) || Chamber(CellAt(level, p)) is not null || Behindhand(CellAt(level, p));
    }

    private static int CellAt(BunkerLevel l, Vec3 p) => (int)Math.Floor((p.Y - l.Terrain.Origin) / l.OpenCell) * l.OpenN + (int)Math.Floor((p.X - l.Terrain.Origin) / l.OpenCell);

    /// <summary>The bricked-up doorway behind whose chamber this cell belongs to. (Its first two cells are those in the doorway.)</summary>
    private WorkPiece? Chamber(int cell)
    {
        foreach (WorkPiece w in _works) if (w.Kind == "wall" && !w.Finished && !w.Plain && w.Cells.Length > 20 && Array.IndexOf(w.Cells, cell, 2) >= 0) return w;
        return null;
    }

    /// <summary>The cells that lie in the opening with all their width, and those of a chamber it leads into.</summary>
    private int[] Passage(Vec3 face, Vec3 side, Vec3 n, int thick)
    {
        if (_site is not { } level) return Array.Empty<int>();
        double g = level.OpenCell;
        var l = new List<int>();
        for (int k = 0; k <= thick; k++)
            for (double u = -WorkKinds.BlockWide / 2 + g / 2; u <= WorkKinds.BlockWide / 2 - g / 2 + 1e-9; u += 0.05)
            {
                Vec3 p = face + side * u - n * ((k + 0.5) * g);
                int c = CellAt(level, p);
                if (k == thick) { if (Chamber(c) is { } w) foreach (int o in w.Cells.AsSpan(2)) if (!l.Contains(o)) l.Add(o); continue; }
                var mid = new Vec3(level.Terrain.Origin + (c % level.OpenN + 0.5) * g, level.Terrain.Origin + (c / level.OpenN + 0.5) * g, 0);
                if (Math.Abs(Vec3.Dot(mid - face, side)) <= WorkKinds.BlockWide / 2 - g / 2 + 0.01 && !l.Contains(c)) l.Add(c);
            }
        return l.ToArray();
    }

    /// <summary>How thick a wall is from a point on its surface on (null: more than anybody saws through, or nothing but rock).</summary>
    private double? Through(Vec3 at, Vec3 way)
    {
        double step = _site is null ? 0.01 : 0.05, thick = 0;
        // (something that stands in a room, a pillar, is as thick as it is)
        if (_site is not null && Hollow(at + way * 0.03))
        {
            while (thick <= WorkKinds.MostThick && Terrain.SolidAt(at + way * (thick + 0.005))) thick += 0.01;
            return thick;
        }
        while (thick <= WorkKinds.MostThick + 0.05 && !Hollow(at + way * (thick + step / 2))) thick += step;
        return thick > WorkKinds.MostThick + 0.05 || _site is not null && !Hollow(at + way * (thick + 0.30)) ? null : thick;
    }

    /// <summary>A saw starts on the wall before a unit.</summary>
    internal WorkPiece? StartOn(WalkerRobot w) => WallBefore(w) is { } spot ? Mark(spot) : null;

    private WorkPiece Mark(WallSpot s, string? key = null)
    {
        WorkPiece p = WorkKinds.Cut(s.At, s.Yaw, s.Thick, s.Blind);
        (p.Key, p.Cells) = (key ?? $"cut-{_cut++}", s.Cells);
        Vec3 x = p.Turn * new Vec3(WorkKinds.WallWide / 2, 0, 0), y = p.Turn * new Vec3(0, s.Thick / 2 + 0.001, 0);
        double ex = Math.Abs(x.X) + Math.Abs(y.X), ey = Math.Abs(x.Y) + Math.Abs(y.Y);
        ((Terrain)Terrain).Cut(new Aabb(s.At.X - ex, s.At.Y - ey, -1, s.At.X + ex, s.At.Y + ey, WorkKinds.BlockHigh + WorkKinds.CutOver), "wall");
        AddWork(p);
        _cuts.Add((p, s, Time));
        return p;
    }

    /// <summary>Where nothing was cut and nobody is about to, it is only a wall again.</summary>
    private void Unmark()
    {
        for (int i = _cuts.Count - 1; i >= 0; i--)
        {
            var (p, _, since) = _cuts[i];
            if (Time < since + 2 || p.Finished || p.Touched) continue;
            int at = _works.IndexOf(p);
            bool busy = false;
            foreach (WalkerRobot r in _walkers) busy |= r.Hand is not null && (r.Position - p.At).Length < 2 || r.ArmJob is { Task: ArmTask.Demolish } j && j.Index == at;
            if (busy) continue;
            _cuts.RemoveAt(i);
            Withdraw(p);
        }
    }

    /// <summary>A good part of the first slit is through, and there is rock at the end of it.</summary>
    private void Probe(WorkPiece w)
    {
        bool through = false;
        foreach (Joint j in w.Joints) through |= j.Line && j.Share > ShowsRock;
        if (!through) return;
        (w.Finished, w.Version) = (true, w.Version + 1);
        foreach (WalkerRobot r in _walkers)
            if (r.Params.Loadout.Arm is { } arm && arm.Has(HandTool.Saw) && (r.Position - w.At).Length < 1.8) r.ArmReport = "ARM: solid rock behind. No way through here";
    }

    /// <summary>A block of concrete does not fall over, it goes to pieces.</summary>
    private void Crumble(WorkPiece w, WorkPart p)
    {
        if (Time - p.Since < Crumbles) return;
        p.State = PartState.Gone;
        Vec3 there = w.World(new Vec3(0, 0, 0.2));
        Report(new WorldEvent(Time, "wall_falls", there, 1));
        Noise(there, 20);
        Shake(there, 0.6 * ShakeOfBlast);
        Billow(w.World(new Vec3(0, w.Side * w.Thick / 2, 0)), 0.4, 14);
        Billow(there, 0.25, 6);
        Litter(w);
        if (w.Parts.Count == 1) { Opened(w); return; }
        _site?.Changed();
        foreach (WalkerRobot r in _walkers)
            if (r.Params.Loadout.Arm is { } arm && arm.Has(HandTool.Shears) && (r.Position - w.At).Length < 1.8) r.ArmReport = "ARM: concrete out. Rear mesh left: drive up and cut it";
    }

    /// <summary>What is left of the block: heaps to both sides of the opening, before it and behind it, and lumps along its sides. The middle is
    /// free for whoever made it. Always the same in the same place.</summary>
    private void Litter(WorkPiece w)
    {
        if (_ground is not { } ter) return;
        const double free = 0.29;
        int first = ter.Prims.Count;
        var rng = new Rng(unchecked((int)Math.Round(w.At.X * 40) * 5009 + (int)Math.Round(w.At.Y * 40) * 60013 + 23));
        var spared = new List<Vec3>();
        foreach (Robots.IRobot r in _units) if ((r.Position - w.At).Length < 2.5) spared.Add(new Vec3(r.Position.X, r.Position.Y, Girth(r) + 0.03));
        double half = w.Thick / 2;
        bool Clear(double x, double y, double r)
        {
            foreach (Vec3 s in spared) if (MathUtil.Hypot(x - s.X, y - s.Y) < s.Z + r) return false;
            Vec3 l = w.Local(new Vec3(x, y, 0));
            if (Math.Abs(l.X) < free + r) return false;
            if (Math.Abs(l.Y) < half) return Math.Abs(l.X) + 0.5 * r < WorkKinds.BlockWide / 2;
            return Math.Abs(l.Y) > half + 0.4 * r && ter.TopAt(x, y) < 0.26 && Walkable(x, y);
        }
        foreach (double way in new[] { w.Side, -w.Side })
            foreach (int s in new[] { -1, 1 })
            {
                // (a passage stays a passage)
                Vec3 foot = w.World(new Vec3(s * 0.56, way * (half + 0.02), 0.25)), out_ = w.Turn * new Vec3(0, way, 0);
                bool narrow = Terrain.RayAll(foot, out_, 1.4, null) is not null;
                Vec3 c = w.World(new Vec3(s * (narrow ? 0.52 : 0.58), way * (half + (narrow ? 0.10 : 0.20)), 0));
                Rubble.Heap(ter, rng, new Vec2(c.X, c.Y), narrow ? 0.17 : 0.21, 0, way == w.Side ? 18 : 12, narrow ? 0.25 : 0.30, Rubble.Stuff.Concrete, Clear, 0.20);
            }
        for (int i = 0, n = (int)(w.Thick * 12); i < n; i++)
        {
            double l = 0.06 + 0.06 * rng.NextDouble();
            Vec3 c = w.World(new Vec3((i % 2 == 0 ? 1 : -1) * (0.37 - 0.3 * l), (rng.NextDouble() - 0.5) * (w.Thick - 0.1), 0.3 * l));
            if (!Clear(c.X, c.Y, 0.3 * l)) continue;
            ter.AddChunk(c, Rubble.Lump(rng, new Vec3(l, 0.7 * l, 0.6 * l), Mat3.FromYawPitchRoll(6 * rng.NextDouble(), 0.6 * rng.NextDouble() - 0.3, 0.6 * rng.NextDouble() - 0.3)), Levels.Materials.Concrete, "rubble");
        }
        for (int i = first; i < ter.Prims.Count; i++) w.Litter.Add(i);
        _site?.Changed();
    }

    /// <summary>A mesh that nothing holds any more goes over, away from whoever cut it.</summary>
    private void Over(WorkPiece w, WorkPart p, double dt)
    {
        p.Speed = new Vec3(p.Speed.X + (1.5 * WorkG / 0.6 * Math.Sin(Math.Max(0.15, p.Tip)) + 1) * dt, 0, 0);
        p.Tip = Math.Min(WorkPiece.MeshLies, p.Tip + p.Speed.X * dt);
        (p.At, p.Turn) = w.Leaning(p, p.Tip);
        if (p.Tip < WorkPiece.MeshLies) return;
        p.State = PartState.Lying;
        Vec3 there = w.World(p.Seat - new Vec3(0, 0.3 * w.Side, 0));
        Report(new WorldEvent(Time, "mesh_falls", there, 0.8));
        Noise(there, 12);
        Opened(w);
    }

    // ---------------------------------------------------------------- how it is kept

    private void KeepCuts(List<WorkState> l)
    {
        foreach (var (p, s, _) in _cuts)
            if (p.Touched) l.Add(new WorkState(p.Key + ":cut", new[] { s.At.X, s.At.Y, s.Yaw, s.Thick, s.Blind ? 1 : 0 }));
    }

    private bool RecallCut(WorkState s)
    {
        if (s.Key.Split(':') is not [var key, "cut"] || s.Did.Count != 5) return false;
        // (from its middle back to its front, and only if that wall still stands there)
        Mat3 turn = Mat3.FromYawPitchRoll(s.Did[2], 0, 0);
        Vec3 n = turn * Vec3.UnitY, at = new(s.Did[0], s.Did[1], 0), face = at + n * (s.Did[3] / 2);
        n = new Vec3(Math.Round(n.X), Math.Round(n.Y), 0);
        for (int i = -1; i <= 1; i++) if (!((Terrain)Terrain).Inside(face - n * 0.01 + turn * new Vec3(0.45 * i, 0, 0.3), w => w.Kind == "wall")) return true;
        bool blind = s.Did[4] > 0;
        int thick = _site is { } level ? (int)Math.Round(s.Did[3] / level.OpenCell) : 0;
        Mark(new WallSpot(face with { Z = WorkKinds.BlockHigh / 2 }, at, s.Did[2], s.Did[3], blind, blind ? Array.Empty<int>() : Passage(face, new Vec3(-n.Y, n.X, 0), n, thick)), "old" + key);
        return true;
    }
}
