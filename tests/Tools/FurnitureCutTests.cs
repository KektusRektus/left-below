using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Work;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Tools;

/// <summary>Saws go through furniture, shears take the legs off it, and what nothing holds any more comes down.</summary>
public class FurnitureCutTests(ITestOutputHelper o)
{
    private static readonly FurnitureKind[] All = typeof(Furniture).GetFields().Where(f => f.FieldType == typeof(FurnitureKind)).Select(f => (FurnitureKind)f.GetValue(null)!).ToArray();

    private static Expedition Run(int seed, double dressing, UnitKind? unit = null) => new(PlaySetup.Default(seed).With(new[] { new Crew(unit ?? UnitKind.Heavy, Pack.Of("saw")) }) with
        { Hazards = HazardLevel.None, Difficulty = Difficulty.Empty, Fauna = Fauna.Stalkers, Unrest = false, Haunted = false, Falls = false, Dressing = dressing });

    /// <summary>A bare bunker with one thing in the middle of its largest room, and the unit before one of its sides (0: its front).</summary>
    private static (Expedition Run, WalkerRobot Unit, int Index) Before(string kind, int seed, int side = 0, double aside = 0, double gap = 0.24, UnitKind? unit = null)
    {
        Expedition run = Run(4, 0, unit);
        Site site = run.Team[0].Site;
        Terrain t = site.Level.Terrain;
        Room room = site.Level.Rooms.Where(r => r.Big).MaxBy(r => Math.Min(r.Width, r.Depth))!;
        FurnitureKind k = All.Single(x => x.Name == kind);
        var back = new Vec3(room.Center.X, side == 0 ? room.Center.Y - room.Depth / 2 + 0.35 : room.Center.Y - k.Depth / 2, 0);
        int first = t.Prims.Count;
        k.Build(new Stand(t, new Rng(seed), back + new Vec3(0, 0, 0.008), Mat3.Identity));
        t.Furnishings.Add(new Furnishing(k.Name, first, t.Prims.Count - first, back, 0, Array.Empty<int>()));
        var w = (WalkerRobot)run.Team[0].Robot;
        site.World.FitRadio(w, new LeftBelow.Sim.Radio.LinkParams { WallLossPerMetre = 0 }, new Rng(8), site.Level.Base);
        Vec3 way = side switch { 0 => new Vec3(0, 1, 0), 1 => new Vec3(1, 0, 0), 2 => new Vec3(0, -1, 0), _ => new Vec3(-1, 0, 0) };
        // (how far it reaches that way, below where a unit is)
        double far = -1e9;
        for (int i = first; i < t.Prims.Count; i++)
        {
            Aabb b = t.Prims[i].Bounds;
            if (b.Z0 > 0.6) continue;
            far = Math.Max(far, side switch { 0 => b.Y1, 1 => b.X1, 2 => -b.Y0, _ => -b.X0 });
        }
        double off = side % 2 == 0 ? room.Center.X + aside : room.Center.Y + aside, from = far + gap + w.Params.Chassis.BodySize.X / 2;
        w.Reset(side switch { 0 => new Vec2(off, from), 1 => new Vec2(from, off), 2 => new Vec2(off, -from), _ => new Vec2(-from, off) }, Math.Atan2(-way.Y, -way.X));
        site.World.Run(0.4);
        return (run, w, t.Furnishings.Count - 1);
    }

    /// <summary>Somebody holds the saw before a place, turned so far from upright, waits for the line and leads the blade along it to its end.</summary>
    private static (double Time, WorkPiece? Line, string Said) Saw(World world, WalkerRobot w, Vec3 at, double turn, double most = 14)
    {
        GuidedHand h = w.Hand!;
        Vec3 way = Mat3.FromQuat(w.Attitude) * Vec3.UnitX;
        void To(Vec3 p, bool on) => h.Order(Mat3.FromQuat(w.Attitude).TransposeMultiply(p - w.Position) - ArmModel.Mount(w.Params), on, HandTool.Saw, turn);
        void Until(double long_, Func<bool> there, Action lead) { double end = world.Time + long_; while (world.Time < end && !there() && w.Hand is not null) { lead(); world.Run(0.02); } }
        Vec3 before = at - way * 0.06;
        Until(6, () => (h.Tip - before).Length < 0.02 && h.Changed >= 1 && h.Tool == HandTool.Saw && Math.Abs(h.Wants - turn) < 1e-6, () => To(before, false));
        world.Run(0.5);
        WorkPiece? p = world.Works.LastOrDefault(x => x.Kind == "furniture"), first = p;
        if (p is null) return (0, null, "no line");
        Joint j = p.Joints[0];
        Vec3 a = p.World(j.At), d = p.World(j.To) - a;
        double from = Vec3.Dot(h.Tip - a, d) / d.Length;
        Until(3, () => (h.Tip - (a + d.Normalized() * 0.01 - way * 0.05)).Length < 0.03, () => To(a + d.Normalized() * 0.01 - way * 0.05, false));
        double start = world.Time, length = d.Length;
        string said = w.ArmReport ?? "";
        w.ArmReport = "";
        Until(most, () => w.ArmReport is { Length: > 0 }, () =>
        {
            if (world.Works.LastOrDefault(x => x.Kind == "furniture") is { } now) (p, j) = (now, now.Joints[0]);
            double u = ((world.Time - start) * 0.12) % (2 * length);
            Vec3 on = a + d.Normalized() * (length - Math.Abs(length - u)), n = p.Turn * -Vec3.UnitY;
            on += n * Vec3.Dot(p.World(j.At) - on, n);
            double[] far = j.On!;
            int c = Math.Clamp((int)(Vec3.Dot(on - p.World(j.At), d.Normalized()) / j.Length * far.Length), 0, far.Length - 1);
            To(on + n * (j.Deep + (double.IsNaN(far[c]) ? 0 : Math.Min(0.1, far[c]))), true);
        });
        double took = world.Time - start;
        Until(0.8, () => false, () => To(before, false));
        said = w.ArmReport ?? "";
        world.Run(2.5);
        return (took, first, said);
    }

    private void Tell(World world) => o.WriteLine($"> {string.Join("; ", world.Pieces().Select(p => $"{p.Name} ({p.At.X:F2} {p.At.Y:F2} {p.At.Z:F2}) {p.Mass:F1} kg x{p.Shapes}{(p.Fixed ? " fixed" : p.Still ? "" : " moves")}"))}");

    [Fact]
    public void A_table_sawn_in_two_falls_and_goes_to_pieces()
    {
        // (one that stands on its legs)
        int seed = 1;
        var (run, w, index) = Before("table", seed, gap: 0.36);
        while (((Terrain)run.Team[0].Site.World.Terrain).Prims[((Terrain)run.Team[0].Site.World.Terrain).Furnishings[index].First].Bounds is not { Z0: > 0.6, Z1: < 0.9 }) (run, w, index) = Before("table", ++seed, gap: 0.36);
        World world = run.Team[0].Site.World;
        Terrain t = (Terrain)world.Terrain;
        Furnishing f = t.Furnishings[index];
        double top = Enumerable.Range(f.First, f.Count).Where(i => t.Prims[i].HalfExtents.X > 0.4).Max(i => t.Prims[i].Bounds.Z1), edge = Enumerable.Range(f.First, f.Count).Max(i => t.Prims[i].Bounds.Y1);
        Assert.Equal("ARM: manual control", run.Lead(run.Team[0]));
        world.Run(2.2);
        var (time, line, said) = Saw(world, w, new Vec3(w.Position.X, edge, top - 0.08), 0);
        world.Run(3);
        o.WriteLine($"> {time:F1} s, {said}, line {line?.Joints[0].Length:F2} m");
        Tell(world);
        Assert.StartsWith("Cut loose", said);
        Assert.True(time < 5);
        var its = world.Pieces().ToList();
        Assert.True(its.Count >= 5);
        Assert.All(its, p => Assert.True(p.At.Z < 0.3 && p.Shapes == 1 && p.Still, $"{p}"));
        Assert.Contains(world.Events, e => e.Kind is "clatter" or "locker_falls");
    }

    /// <summary>The same blade, turned level: what is over it comes off, what is under it stays.</summary>
    [Fact]
    public void The_blade_goes_where_the_operator_holds_it()
    {
        var (run, w, _) = Before("crates", 2, aside: 0.15);
        World world = run.Team[0].Site.World;
        Assert.Equal("ARM: manual control", run.Lead(run.Team[0]));
        world.Run(2.2);
        GuidedHand h = w.Hand!;
        Vec3 way = Mat3.FromQuat(w.Attitude) * Vec3.UnitX, from = h.Tip;
        // the line goes with the hand, and lies in the plane of the blade
        foreach (double turn in new[] { 0, Math.PI / 4, Math.PI / 2, -Math.PI / 6 })
            foreach (double up in new[] { 0.02, 0.10 })
            {
                Vec3 to = from + new Vec3(0, 0, up);
                for (int i = 0; i < 60; i++) { h.Order(Mat3.FromQuat(w.Attitude).TransposeMultiply(to - w.Position) - ArmModel.Mount(w.Params), false, HandTool.Saw, turn); world.Run(0.02); }
                WorkPiece p = Assert.Single(world.Works, x => x.Kind == "furniture");
                Vec3 d = (p.World(p.Joints[0].To) - p.World(p.Joints[0].At)).Normalized(), n = Vec3.Cross(d, p.Turn * Vec3.UnitY).Normalized();
                o.WriteLine($"> turned {turn:F2} up {up:F2}: {p.Joints[0].Length:F2} m along {d}, {Math.Abs(Vec3.Dot(n, h.Tip - p.World(p.Joints[0].At))) * 1000:F0} mm off the blade");
                Assert.Equal(Math.Abs(Math.Cos(turn)), Math.Abs(d.Z), 2);
                Assert.True(Math.Abs(Vec3.Dot(n, h.Tip - p.World(p.Joints[0].At))) < 0.006);
            }
        Assert.Empty(world.Pieces());
    }

    /// <summary>What is of steel comes down as it is, what is of wood and what is on it goes to pieces.</summary>
    [Theory]
    [InlineData("tank", true)]
    [InlineData("lathe", true)]
    [InlineData("rack", true)]
    [InlineData("bookcase", false)]
    [InlineData("desk", false)]
    [InlineData("wardrobe", false)]
    public void Steel_stays_whole_when_it_falls(string kind, bool whole)
    {
        var (run, _, index) = Before(kind, 1, gap: 0.8);
        World world = run.Team[0].Site.World;
        Terrain t = (Terrain)world.Terrain;
        Furnishing f = t.Furnishings[index];
        var all = Enumerable.Range(f.First, f.Count).Select(i => t.Prims[i].Bounds).ToList();
        double x = (all.Min(b => b.X0) + all.Max(b => b.X1)) / 2, high = all.Max(b => b.Z1);
        // a slanted cut from side to side: the upper part slides off
        bool loose = world.CutThrough(new Vec3(x, all.Max(b => b.Y1) + 0.05, 0.55 * high), new Vec3(1, 0, 0.6), new Vec3(0, -1, 0), 2, 2);
        double upper = world.Pieces().Select(p => p.At.Z).Max();
        world.Run(6);
        Tell(world);
        Assert.True(loose);
        var its = world.Pieces().ToList();
        Assert.All(its, p => Assert.True(p.Still));
        Assert.True(its.Max(p => p.At.Z) < upper - 0.05, $"{its.Max(p => p.At.Z):F2} m, before {upper:F2}");
        if (whole) Assert.Contains(its, p => p.Shapes > 2); else Assert.True(its.Count(p => p.Shapes == 1) > 4);
    }

    /// <summary>Nothing gets lost but what the blade took, whichever way it went, and all of it comes to rest on the floor.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Cuts_keep_what_there_is(int seed)
    {
        var rng = new Rng(seed);
        foreach (string kind in new[] { "generator", "sofa", "barrels", "workbench" })
        {
            var (run, _, index) = Before(kind, seed, gap: 0.8);
            World world = run.Team[0].Site.World;
            Terrain t = (Terrain)world.Terrain;
            Furnishing f = t.Furnishings[index];
            void Cut()
            {
                Aabb b = t.Prims[f.First + (int)(rng.NextDouble() * f.Count)].Bounds;
                double a = rng.NextDouble() * Math.Tau, s = rng.NextDouble() * Math.PI;
                Vec3 into = new(Math.Cos(a), Math.Sin(a), 0);
                if (b.Z0 < -1) b = world.Pieces().Select(p => new Aabb(p.At.X, p.At.Y, p.At.Z, p.At.X, p.At.Y, p.At.Z)).First();
                world.CutThrough(new Vec3((b.X0 + b.X1) / 2, (b.Y0 + b.Y1) / 2, (b.Z0 + b.Z1) / 2) - into, Vec3.UnitZ * Math.Cos(s) + new Vec3(-into.Y, into.X, 0) * Math.Sin(s), into, 2, 2);
            }
            Cut();
            double all = world.Pieces().Sum(p => p.Mass);
            world.Run(2);
            for (int i = 0; i < 4; i++) { Cut(); world.Run(1); }
            world.Run(5);
            var its = world.Pieces().ToList();
            o.WriteLine($"> {kind}: {all:F1} kg, after five cuts {its.Sum(p => p.Mass):F1} kg in {its.Count}, {its.Count(p => !p.Still)} move");
            Assert.InRange(its.Sum(p => p.Mass), 0.88 * all, all + 0.01);
            Assert.All(its, p => Assert.True(p.Still && double.IsFinite(p.At.X) && p.At.Z > -0.01 && p.At.Z < 2.5, $"{p}"));
        }
    }

    /// <summary>What stands in the way of a unit that goes on straight ahead for so far.</summary>
    private static List<string> InTheWay(World world, WalkerRobot w, int index, double far, double half = 0.22, Vec3? along = null)
    {
        var t = (Terrain)world.Terrain;
        Furnishing f = t.Furnishings[index];
        var its = new HashSet<Prim>(t.Prims.Where((q, i) => q.Kind == Prim.Cut || i >= f.First && i < f.First + f.Count));
        var l = new SortedSet<string>();
        Vec3 way = along ?? Mat3.FromQuat(w.Attitude) * Vec3.UnitX, side = new(-way.Y, way.X, 0);
        double nose = w.Params.Chassis.BodySize.X / 2 + 0.05;
        for (double x = nose; x < nose + far; x += 0.01)
            for (double y = -half; y <= half + 1e-9; y += 0.02)
                for (double z = 0.05; z < 0.55; z += 0.02)
                {
                    Vec3 p = w.Position + way * x + side * y;
                    p = p with { Z = z };
                    if (t.Inside(p, its.Contains)) l.Add($"{x:F1} {y:F1} {z:F1}");
                }
        return l.ToList();
    }

    /// <summary>The arm cuts a way through it by itself, and the unit walks on over what lies about.</summary>
    [Theory]
    [InlineData("wardrobe", 1, 2)]
    [InlineData("wardrobe", 2, 2)]
    [InlineData("lockers", 3, 2)]
    [InlineData("files", 3, 2)]
    [InlineData("bookcase", 2, 2)]
    [InlineData("shelf", 5, 2)]
    [InlineData("desk", 1, 0)]
    [InlineData("sofa", 1, 2)]
    [InlineData("crates", 2, 2)]
    [InlineData("bunk", 1, 2)]
    [InlineData("wardrobe", 1, 0, 0.32, 0.1)]
    [InlineData("lockers", 4, 0, 0.45, -0.1)]
    public void An_arm_makes_a_way_through_it(string kind, int seed, int side, double gap = 0.24, double aside = 0)
    {
        var (run, w, index) = Before(kind, seed, side, aside, gap);
        World world = run.Team[0].Site.World;
        PropSpot? spot = world.PropBefore(w);
        Assert.True(spot is { Way: true }, Around(world, w, index));
        string label = run.WorkBy(run.Team[0])!;
        Assert.True(label == kind || label.StartsWith(kind + ","), label);
        world.UseArm(w, world.ArmOptions(w).Single(x => x.What == kind));
        double time = w.ArmJob!.Done - w.ArmJob.Started;
        WorkPiece laid = world.Works[^1];
        o.WriteLine($"> {string.Join("; ", laid.Joints.Select(j => $"{j.At} to {j.To}"))}, {laid.Thick:F2} m thick");
        world.Run(time + 3);
        o.WriteLine($"> stands: {string.Join("; ", world.Pieces().Where(p => p.Mass > 8).Select(p => $"({p.At.X:F2} {p.At.Y:F2} {p.At.Z:F2}) {p.Mass:F1} kg x{p.Shapes}{(p.Fixed ? " fixed" : "")}"))}");
        string said = w.ArmReport!;
        Vec3 from = w.Position;
        w.Input.Velocity = new Vec2(0.15, 0);
        var how = new SortedDictionary<string, int>(StringComparer.Ordinal);
        double room = side == 0 ? 0.7 : 1.1;
        // (its feet know the pieces that lie about only by sight, not which of them would give way: that takes it up to 22 s)
        for (int i = 0; i < 88 && (i < 56 || (w.Position - from).Length < room + 0.1); i++) { world.Run(0.25); string s = w.Drive.Status.Split("  ")[0]; how[s] = how.GetValueOrDefault(s) + 1; }
        o.WriteLine($"> {string.Join("; ", how.Select(x => $"{x.Key} {x.Value}"))}");
        double far = (w.Position - from).Length;
        o.WriteLine($"> {kind} {seed}/{side}: {time:F1} s, {said}; walked {far:F2} m, fallen {w.Fallen}, integrity {w.Integrity:F2}");
        if (far < room) { Tell(world); o.WriteLine($"> in the way {string.Join(" | ", InTheWay(world, w, index, 0.3).Take(8))}"); }
        Assert.InRange(time, 4, 30);
        Assert.Equal("Cut through. Way open", said);
        Assert.True(far > room && !w.Fallen && w.Integrity > 0.75);
    }

    /// <summary>What the unit has before it, for a report.</summary>
    private static string Around(World world, WalkerRobot w, int index)
    {
        Terrain t = (Terrain)world.Terrain;
        Furnishing f = t.Furnishings[index];
        var l = Enumerable.Range(f.First, f.Count).Select(i => t.Prims[i].Bounds).ToList();
        return $"unit {w.Position} looks {w.Attitude.Yaw:F2}, it is {l.Min(b => b.X0):F2}..{l.Max(b => b.X1):F2}, {l.Min(b => b.Y0):F2}..{l.Max(b => b.Y1):F2}, {l.Min(b => b.Z0):F2}..{l.Max(b => b.Z1):F2}; before {world.PropBefore(w)}, wall {world.AtWall(w)}, fallen {w.Fallen}";
    }

    /// <summary>What is behind a wall of the building is often a wardrobe: first the wall, then that, and the way is free.</summary>
    [Theory]
    [InlineData(11)]
    [InlineData(5)]
    public void Through_a_wall_and_the_furniture_behind_it(int seed)
    {
        Expedition run = Run(seed, 1);
        Site site = run.Team[0].Site;
        World world = site.World;
        BunkerLevel l = site.Level;
        Terrain t = l.Terrain;
        var w = (WalkerRobot)run.Team[0].Robot;
        world.FitRadio(w, new LeftBelow.Sim.Radio.LinkParams { WallLossPerMetre = 0 }, new Rng(8), l.Base);
        double half = w.Params.Chassis.BodySize.X / 2;
        int walls = 0;
        foreach (Furnishing f in t.Furnishings)
        {
            if (f.Cells.Length < 4 || f.Name is "gas bottles" or "ammunition") continue;
            var mid = Vec3.Zero;
            for (int k = f.First; k < f.First + f.Count; k++) mid += t.Prims[k].Center * (1.0 / f.Count);
            // from the other side of the wall at its back
            Vec3 way = Mat3.FromYawPitchRoll(Math.Round(f.Yaw / (Math.PI / 2)) * Math.PI / 2, 0, 0) * Vec3.UnitY;
            for (double d = 1.2; d < 2.2; d += 0.05)
            {
                var at = new Vec2(mid.X - d * way.X, mid.Y - d * way.Y);
                if (!l.IsOpen(at.X, at.Y) || !l.IsOpen(at.X - 0.3 * way.X, at.Y - 0.3 * way.Y)) continue;
                w.Reset(at, Math.Atan2(way.Y, way.X));
                if (w.Position.Z > 0.6 || world.WallBefore(w) is not { Blind: false } spot || spot.Thick > 0.8 || (spot.Face - w.Position with { Z = spot.Face.Z }).Length < half + 0.2 || world.ArmOptions(w).Count != 1) continue;
                walls++;
                double facing = w.Attitude.Yaw;
                string said = world.UseArm(w, world.ArmOptions(w).Single(o => o.What == "concrete wall"));
                world.Run(w.ArmJob!.Done - w.ArmJob.Started + 3);
                // into the opening, and what is left of the wall there
                void Go(double most) { double end = world.Time + most; while (world.Time < end && world.PropBefore(w) is not { Way: true }) { w.Input.Velocity = new Vec2(0.12, 0); w.Input.TurnRate = Math.Clamp(2 * Math.IEEERemainder(facing - w.Attitude.Yaw, Math.Tau), -0.4, 0.4); world.Run(0.05); } w.Input.Velocity = default; w.Input.TurnRate = 0; world.Run(0.5); }
                for (int i = 0; i < 6 && world.Works.Any(x => x.Plain && !x.Finished && x.Fell); i++)
                {
                    if (world.ArmOptions(w).Find(o => o.What == "concrete wall") is { } mesh) { world.UseArm(w, mesh); world.Run(w.ArmJob!.Done - w.ArmJob.Started + 2); }
                    else Go(0.8);
                }
                Go(6);
                Vec3 from = w.Position;
                for (int cuts = 1; ; cuts++)
                {
                    PropSpot? there = world.PropBefore(w);
                    o.WriteLine($"> {seed}: {f.Name} behind {spot.Thick * 100:F0} cm, {said} then {there}, {w.ArmReport}, {(w.Position - spot.At).Length:F2} m from the middle of the wall");
                    Assert.NotNull(there);
                    Assert.True(there!.Way);
                    world.UseArm(w, world.ArmOptions(w).Single(o => o.What == there.Name));
                    WorkPiece cut = world.Works[^1]; // (it goes as the thing stands, which need not be quite straight)
                    double takes = w.ArmJob!.Done - w.ArmJob.Started;
                    world.Run(takes + 2.5);
                    o.WriteLine($"> {takes:F0} s more, {w.ArmReport}");
                    Assert.StartsWith("Cut through", w.ArmReport);
                    // (as straight as it goes)
                    Vec3 stood = w.Position;
                    w.Input.Velocity = new Vec2(0.15, 0);
                    world.Run(12); // (as long as it took before: it is slow in there)
                    w.Input.Velocity = new Vec2(0, 0);
                    world.Run(1);
                    o.WriteLine($"> then {(w.Position - stood).Length:F2} m on, {w.Drive.Status}");
                    if ((w.Position - stood).Length > 0.7) break;
                    Assert.True(cuts < 3, $"{w.Drive.Status}, {world.PropBefore(w)}");
                }
                w.Input.Velocity = new Vec2(0.15, 0);
                world.Run(5);
                o.WriteLine($"> walked {(w.Position - from).Length:F2} m, fallen {w.Fallen}, integrity {w.Integrity:F2}");
                Assert.True((w.Position - from).Length > 0.7 && !w.Fallen);
                return;
            }
        }
        Assert.Fail($"no such wall, {walls}");
    }

    /// <summary>What stands, as the heights and places of its shapes: the same after the same cuts.</summary>
    private static List<string> Shape(World world, int index)
    {
        Terrain t = (Terrain)world.Terrain;
        Furnishing f = t.Furnishings[index];
        double r = 2.2;
        return t.Prims.Where((p, i) => (i >= f.First && i < f.First + f.Count || i >= f.First + f.Count) && p.Center.Z > -1 && Math.Abs(p.Center.X - f.At.X) < r && Math.Abs(p.Center.Y - f.At.Y) < r && p.Kind is not ("wall" or "ceiling" or "work" or "salvage"))
            .Select(p => $"{p.Kind} {p.Center.X:F3} {p.Center.Y:F3} {p.Center.Z:F3} {p.HalfExtents.Length + p.Radius:F3}").OrderBy(s => s, StringComparer.Ordinal).ToList();
    }

    /// <summary>The shears go to a thin part of it and close on it.</summary>
    private static string Snip(World world, WalkerRobot w, Vec3 leg)
    {
        GuidedHand h = w.Hand!;
        Vec3 way = Mat3.FromQuat(w.Attitude) * Vec3.UnitX, before = leg - way * 0.11;
        void To(Vec3 p, bool on) => h.Order(Mat3.FromQuat(w.Attitude).TransposeMultiply(p - w.Position) - ArmModel.Mount(w.Params), on, HandTool.Shears);
        double end = world.Time + 7;
        while (world.Time < end && ((h.Tip - before).Length > 0.02 || h.Tool != HandTool.Shears || h.Changed < 1)) { To(before, false); world.Run(0.02); }
        w.ArmReport = "";
        end = world.Time + 7;
        while (world.Time < end && w.ArmReport is not { Length: > 0 }) { To(leg, (h.Tip - leg).Length < 0.04); world.Run(0.02); }
        string said = w.ArmReport ?? "";
        end = world.Time + 0.7;
        while (world.Time < end) { To(before, false); world.Run(0.02); }
        return said;
    }

    /// <summary>One leg off, and it stands on three; the other one too, and it falls and goes to pieces.</summary>
    [Theory]
    [InlineData("chair", 1)]
    [InlineData("chair", 5)]
    public void Shears_take_the_legs_off_it(string kind, int seed)
    {
        var (run, w, index) = Before(kind, seed, gap: 0.34);
        World world = run.Team[0].Site.World;
        Terrain t = (Terrain)world.Terrain;
        Furnishing f = t.Furnishings[index];
        // the legs on this side, that are thin
        var legs = Enumerable.Range(f.First, f.Count).Select(i => t.Prims[i]).Where(p => p.Bounds.Z0 < 0.05 && Math.Max(p.Bounds.X1 - p.Bounds.X0, p.Bounds.Y1 - p.Bounds.Y0) < 0.12 && p.Bounds.Z1 > 0.3).Select(p => p.Center).OrderByDescending(p => p.Y).Take(2).ToList();
        Assert.Equal(2, legs.Count);
        w.Reset(new Vec2((legs[0].X + legs[1].X) / 2, w.Position.Y), w.Attitude.Yaw);
        world.Run(0.3);
        Assert.Equal("ARM: manual control", run.Lead(run.Team[0]));
        world.Run(2.2);
        int after = 0;
        foreach (Vec3 leg in legs)
        {
            string said = Snip(world, w, leg with { Z = 0.27 });
            world.Run(3);
            o.WriteLine($"> {said}");
            Tell(world);
            Assert.StartsWith("Cut off", said);
            Assert.True(world.Pieces().Count() > after);
            after = world.Pieces().Count();
            if (after > 3 && !world.Pieces().Any(p => p.Shapes > 1)) break; // (it was too much for it already)
        }
        Assert.True(after > 3);
        Assert.All(world.Pieces(), p => Assert.True(p.At.Z < 0.4 && p.Still, $"{p}"));
        Assert.True(w.Integrity > 0.7);
    }

    [Theory]
    [InlineData("wardrobe", 1)]
    [InlineData("lockers", 2)]
    [InlineData("table", 5)]
    public void It_does_it_by_itself_and_a_save_keeps_it(string kind, int seed)
    {
        var (run, w, index) = Before(kind, seed);
        World world = run.Team[0].Site.World;
        ArmOption option = world.ArmOptions(w).Single(x => x.What == kind);
        string said = world.UseArm(w, option);
        world.Run(0.1);
        Assert.NotNull(w.ArmJob);
        double takes = w.ArmJob!.Done - w.ArmJob.Started;
        world.Run(takes + 3);
        o.WriteLine($"> {kind}: {said} {w.ArmReport}");
        Assert.InRange(takes, 4, 32);
        Assert.Null(w.ArmJob);
        List<string> then = Shape(world, index);
        Assert.Contains(then, s => s.StartsWith(Prim.Cut));
        FloorState kept = world.Keep(0);
        var (later, _, same) = Before(kind, seed);
        World again = later.Team[0].Site.World;
        Assert.NotEqual(then, Shape(again, same));
        again.Recall(kept, new LeftBelow.Sim.Radio.LinkParams(), new Rng(1), later.Team[0].Site.Level);
        Assert.Equal(then, Shape(again, same));
        Assert.Equal(kept.Works.Single(x => x.Key.StartsWith("prop-")).Did, again.Keep(0).Works.Single(x => x.Key.StartsWith("prop-")).Did);
    }

    [Theory]
    [InlineData(11)]
    [InlineData(23)]
    [InlineData(38)]
    public void In_a_bunker_every_piece_can_be_cut_up(int seed)
    {
        Expedition run = Run(seed, 1);
        Site site = run.Team[0].Site;
        World world = site.World;
        Terrain t = site.Level.Terrain;
        var w = (WalkerRobot)run.Team[0].Robot;
        var none = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int cut = 0, places = 0, deep = 0, pieces = t.Furnishings.Count;
        Assert.True(pieces > 20, $"{pieces} pieces");
        for (int i = 0; i < pieces; i++)
        {
            Furnishing f = t.Furnishings[i];
            bool any = false, at = false;
            var mid = Vec3.Zero;
            for (int k = f.First; k < f.First + f.Count; k++) mid += t.Prims[k].Center * (1.0 / f.Count);
            for (int k = 0; k < 8 && !any; k++)
            {
                double a = f.Yaw + Math.PI / 2 + k * Math.PI / 4;
                // from where it stands free up to it
                Vec3 way = new(Math.Cos(a), Math.Sin(a), 0);
                for (double d = 1.6; d > 0.3; d -= 0.1)
                {
                    var p = new Vec2(mid.X + d * way.X, mid.Y + d * way.Y);
                    bool free = site.Level.IsOpen(p.X, p.Y);
                    for (double u = -0.35; u <= 0.36 && free; u += 0.07) for (double v = -0.24; v <= 0.25 && free; v += 0.08) free &= !t.SolidAt(new Vec3(p.X + u * way.X - v * way.Y, p.Y + u * way.Y + v * way.X, 0.3));
                    if (!free) continue;
                    w.Reset(p, Math.Atan2(-way.Y, -way.X));
                    if (world.PropBefore(w) is not { } s || s.Index != i || w.Position.Z > 0.6) continue; // (not from on top of something)
                    at = true;
                    if (!s.Way) { deep++; continue; }
                    any = true;
                    break;
                }
            }
            if (at) places++;
            if (!any) { none[f.Name] = none.GetValueOrDefault(f.Name) + 1; continue; }
            cut++;
            int before = t.Prims.Count;
            world.Run(0.05);
            ArmOption? option = world.ArmOptions(w).Find(x => x.What == f.Name);
            if (option is null) { if (none.Count < 12) o.WriteLine($"> {f.Name}: {Around(world, w, i)}"); none[f.Name + "?"] = none.GetValueOrDefault(f.Name + "?") + 1; continue; }
            world.UseArm(w, option);
            WorkPiece piece = world.Works[^1];
            Assert.Equal("furniture", piece.Kind);
            foreach (Joint j in piece.Joints) Assert.True(j.At.X is > -0.6 and < 0.6 && j.At.Z is > 0 and < 0.9, $"{f.Name}: {j.At}");
            world.UseArm(w);
            Assert.Null(w.ArmJob);
        }
        o.WriteLine($"> {seed}: {pieces} pieces, {places} got at, {cut} cut, {deep} times too deep; not: {string.Join(", ", none.Select(x => $"{x.Key} {x.Value}"))}");
        Assert.True(cut > 0.6 * pieces);
    }

    [Fact]
    public void It_says_why_it_cannot()
    {
        var (run, w, _) = Before("crates", 2, gap: 0.10);
        Assert.Equal("crates: too close for the saw, back off", run.WorkBy(run.Team[0]));
        // (a sofa from its end is longer than any saw goes in: by hand it can be cut all the same, a piece at a time)
        (run, w, _) = Before("sofa", 1, side: 1);
        Assert.Equal("sofa", run.WorkBy(run.Team[0]));
        Assert.DoesNotContain(run.Team[0].Site.World.ArmOptions(w), x => x.What == "sofa");
        (run, w, _) = Before("gas bottles", 1);
        Assert.Equal("gas bottles: will explode if cut", run.WorkBy(run.Team[0]));
        Assert.DoesNotContain(run.Team[0].Site.World.ArmOptions(w), x => x.What == "gas bottles");
    }

    /// <summary>Whoever saws into a gas bottle all the same has it in the face.</summary>
    [Fact]
    public void Gas_bottles_go_off()
    {
        var (run, w, index) = Before("gas bottles", 1);
        World world = run.Team[0].Site.World;
        Furnishing f = ((Terrain)world.Terrain).Furnishings[index];
        world.CutThrough(f.At + new Vec3(0, 1, 0.4), new Vec3(1, 0, 0), new Vec3(0, -1, 0), 1, 2);
        Assert.Contains(world.Events, e => e.Kind == "blast");
        Assert.True(w.Integrity < 0.95, $"{w.Integrity}");
    }

    /// <summary>A pipe holds on to its wall: one cut leaves it there, a piece between two cuts falls out of it.</summary>
    [Fact]
    public void Pipes_and_ducts_can_be_cut_too()
    {
        foreach (string kind in new[] { "pipe", "duct" })
        {
            Expedition run = Run(11, 1);
            World world = run.Team[0].Site.World;
            Terrain t = run.Team[0].Site.Level.Terrain;
            Prim p = t.Prims.Where(q => q.Kind == kind && q.Center.Z > 0).MaxBy(q => Math.Max(q.Bounds.X1 - q.Bounds.X0, q.Bounds.Y1 - q.Bounds.Y0))!;
            Vec3 middle = p.Center, along = p.Bounds.X1 - p.Bounds.X0 > p.Bounds.Y1 - p.Bounds.Y0 ? Vec3.UnitX : Vec3.UnitY, into = new(along.Y, along.X, 0);
            double held = 0;
            for (int i = 0; i < 2; i++)
            {
                world.CutThrough(middle + along * (0.3 * i) - into * 0.5, Vec3.UnitZ, into, 0.6, 1);
                world.Run(2.5);
                if (i == 0) held = world.Pieces().Sum(x => x.Mass);
            }
            o.WriteLine($"> {kind} at {middle}, {held:F1} kg");
            Tell(world);
            Assert.Contains(world.Pieces(), x => x.Fixed);
            Assert.Contains(world.Pieces(), x => !x.Fixed && x.At.Z < 0.4 || kind == "duct");
        }
    }

    /// <summary>What lies there gives way to a unit that walks into it, if it is light; and the same is the same each time.</summary>
    [Fact]
    public void Loose_things_are_pushed_along()
    {
        List<(string, Vec3, double, bool, bool, int)> Once()
        {
            var (run, w, index) = Before("bookcase", 3, 2, gap: 0.5, unit: UnitKind.Tracks); // (the heavy strides over all of it)
            World world = run.Team[0].Site.World;
            Furnishing f = ((Terrain)world.Terrain).Furnishings[index];
            world.CutThrough(f.At + new Vec3(0, -1, 0.9), new Vec3(1, 0, 0.6), new Vec3(0, 1, 0), 2, 2.4);
            world.Run(4);
            var was = world.Pieces().ToList();
            w.Input.Velocity = new Vec2(0.25, 0);
            world.Run(8);
            var now = world.Pieces().ToList();
            Assert.True(!w.Fallen);
            Assert.Contains(now, p => !was.Exists(q => (q.At - p.At).Length < 0.03));
            return now;
        }
        Assert.Equal(Once(), Once());
    }

    /// <summary>In the test lab it stands there again once the unit has gone.</summary>
    [Fact]
    public void The_lab_puts_it_together_again()
    {
        var run = new Expedition(Lab.Ground);
        Site site = run.Team[0].Site;
        Terrain t = site.Level.Terrain;
        o.WriteLine($"> {string.Join(", ", t.Furnishings.Select(f => f.Name))}; {string.Join(", ", run.Team.Select(u => u.Name))}");
        Assert.Equal(new[] { "wardrobe", "bunk", "chair", "table" }, t.Furnishings.Select(f => f.Name));
        // (all of the lab is inside the building)
        Assert.All(site.Mission.Bench, p => Assert.True(site.Level.IsOpen(p.At.X, p.At.Y), $"{p.Name} {p.At}"));
        Assert.All(t.Furnishings, f => Assert.True(site.Level.IsOpen(f.At.X, f.At.Y), $"{f.Name} {f.At}"));
        Assert.Equal(19, site.Mission.Bench.Count);
        TeamUnit u = run.Team.First(x => x.Robot is WalkerRobot { Params.Loadout.Arm: { } a } && a.Has(HandTool.Saw));
        var w = (WalkerRobot)u.Robot;
        Vec2 home = new(w.Position.X, w.Position.Y);
        double yaw = w.Attitude.Yaw;
        void Pass(double most) { for (double s = 0; s < most; s += 0.25) { site.World.Run(0.25); run.Check(_ => new MissionEvidence(0, (_, _) => 0)); } }
        for (int i = 0; i < 4; i++)
        {
            Furnishing f = t.Furnishings[i];
            var its = Enumerable.Range(f.First, f.Count).Select(k => t.Prims[k]).ToList();
            var was = its.Select(p => (p.Center, p.HalfExtents)).ToList();
            Vec3 way = Mat3.FromYawPitchRoll(f.Yaw, 0, 0) * Vec3.UnitY;
            PropSpot? spot = null;
            for (double d = 2.0; d > 0.4 && spot is not { Way: true }; d -= 0.05)
            {
                w.Reset(new Vec2(f.At.X + d * way.X, f.At.Y + d * way.Y), Math.Atan2(-way.Y, -way.X));
                spot = w.Position.Z < 0.6 ? site.World.PropBefore(w) : null;
            }
            // (under the table it goes without a saw: that one is cut by hand)
            bool under = f.Name == "table";
            Assert.True(under || spot is { Way: true } && spot.Index == i, $"{f.Name}: {spot}");
            // (a hand's width before it)
            double before = its.Where(p => p.Bounds.Z0 < 0.6).Max(p => new[] { p.Bounds.X0 * way.X, p.Bounds.X1 * way.X }.Max() + new[] { p.Bounds.Y0 * way.Y, p.Bounds.Y1 * way.Y }.Max()) - Vec3.Dot(f.At, way) + 0.24 + w.Params.Chassis.BodySize.X / 2;
            w.Reset(new Vec2(f.At.X + before * way.X, f.At.Y + before * way.Y), Math.Atan2(-way.Y, -way.X));
            site.World.Run(0.5);
            // (what stands there is solid, and seen)
            Assert.Contains(its, p => site.World.Terrain.SolidAt(p.Center));
            if (under) Assert.True(site.World.CutThrough(f.At + way * 1.5 + new Vec3(0, 0, 0.7), Vec3.UnitZ, way * -1, 1, 2));
            else
            {
                site.World.UseArm(w, site.World.ArmOptions(w).Single(x => x.What == f.Name));
                Assert.NotNull(w.ArmJob);
            }
            site.World.Run((w.ArmJob is { } job ? job.Done - job.Started : 0) + 2);
            Pass(0.1);
            o.WriteLine($"> {f.Name}: {w.ArmReport}, {string.Join(", ", site.Mission.Objectives.TakeLast(4).Select(x => $"{x.Text} {x.Note}"))}");
            Assert.Contains(site.Mission.Objectives, x => x.Text.Equals(f.Name, StringComparison.OrdinalIgnoreCase) && x.Done);
            Assert.NotEqual(was, its.Select(p => (p.Center, p.HalfExtents)).ToList());
            w.Reset(home, yaw);
            Pass(5);
            Assert.Equal(was, its.Select(p => (p.Center, p.HalfExtents)).ToList());
        }
    }
}
