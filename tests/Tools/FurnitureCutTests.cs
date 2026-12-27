using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Work;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Tools;

/// <summary>Saws go through furniture, shears take the legs off it, and what nothing holds any more comes down.</summary>
public class FurnitureCutTests(ITestOutputHelper o)
{
    private static readonly FurnitureKind[] All = typeof(Furniture).GetFields().Where(f => f.FieldType == typeof(FurnitureKind)).Select(f => (FurnitureKind)f.GetValue(null)!).ToArray();

    private static Expedition Run(int seed, double dressing) => new(PlaySetup.Default(seed).With(new[] { new Crew(UnitKind.Heavy, Pack.Of("saw")) }) with
        { Hazards = HazardLevel.None, Difficulty = Difficulty.Empty, Fauna = Fauna.Stalkers, Unrest = false, Haunted = false, Falls = false, Dressing = dressing });

    /// <summary>A bare bunker with one thing in the middle of its largest room, and the unit before one of its sides (0: its front).</summary>
    private static (Expedition Run, WalkerRobot Unit, int Index) Before(string kind, int seed, int side = 0, double aside = 0, double gap = 0.24)
    {
        Expedition run = Run(4, 0);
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

    /// <summary>By hand, until nothing is left of what was laid out.</summary>
    private static (double Time, string Said) ByHand(Expedition run, WalkerRobot w, double most, Func<WorkPiece, bool>? enough = null)
    {
        World world = run.Team[0].Site.World;
        Assert.Equal("ARM: manual control", run.Lead(run.Team[0]));
        WorkPiece? p = world.Works.LastOrDefault(x => x.Kind == "furniture");
        Assert.NotNull(p);
        world.Run(0.6);
        double start = world.Time;
        var hand = new PractisedHand(w, p!);
        while (!p!.Finished && world.Time < start + most && enough?.Invoke(p) != true) { hand.Step(world.Time); world.Run(0.02); }
        double time = world.Time - start;
        string doing = hand.Doing;
        world.Run(1.2);
        return (p.Finished || enough?.Invoke(p) == true ? time : double.PositiveInfinity, $"{w.ArmReport}; {doing}; {p.Count}");
    }

    /// <summary>What stands in the way of a unit that goes on straight ahead for so far.</summary>
    private static List<string> InTheWay(World world, WalkerRobot w, int index, double far, double half = 0.22, Vec3? along = null)
    {
        var t = (Terrain)world.Terrain;
        Furnishing f = t.Furnishings[index];
        var its = new HashSet<Prim>(t.Prims.Where((q, i) => q.Kind is "furniture" or "scrap" || i >= f.First && i < f.First + f.Count));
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

    [Theory]
    [InlineData("wardrobe", 1, 0)]
    [InlineData("wardrobe", 2, 2)]
    [InlineData("lockers", 3, 0)]
    [InlineData("files", 3, 0)]
    [InlineData("bookcase", 2, 0)]
    [InlineData("shelf", 5, 0)]
    [InlineData("desk", 1, 0)]
    [InlineData("sofa", 1, 0)]
    [InlineData("crates", 2, 0)]
    [InlineData("bunk", 1, 0)]
    [InlineData("wardrobe", 1, 0, 0.18)]
    [InlineData("wardrobe", 1, 0, 0.32, 0.1)]
    [InlineData("lockers", 4, 0, 0.45, -0.1)]
    public void A_saw_makes_a_way_through_it(string kind, int seed, int side, double gap = 0.24, double aside = 0)
    {
        var (run, w, index) = Before(kind, seed, side, aside, gap);
        World world = run.Team[0].Site.World;
        FurnitureSpot spot = world.FurnitureBefore(w)!;
        Assert.True(spot is not null, Around(world, w, index));
        Assert.False(spot!.TooDeep);
        string label = run.WorkBy(run.Team[0])!;
        Assert.True(label == kind || label.StartsWith(kind + ","), label);
        var (time, said) = ByHand(run, w, 45);
        var way = InTheWay(world, w, index, 1.2);
        o.WriteLine($"> {kind} {seed}/{side}: {time:F1} s, {said}, in the way {way.Count}: {string.Join(" | ", way.Take(6))}");
        Assert.True(time < 30, $"{time:F1} s, {said}");
        Assert.True(way.Count == 0, $"{way.Count}: {string.Join(" | ", way.Take(6))}");
    }

    /// <summary>The arm does it by itself, and the unit walks on over what lies about.</summary>
    [Theory]
    [InlineData("wardrobe", 2)]
    [InlineData("lockers", 3)]
    [InlineData("bunk", 1)]
    [InlineData("shelf", 5)]
    public void And_the_unit_walks_through(string kind, int seed)
    {
        var (run, w, _) = Before(kind, seed, 2);
        World world = run.Team[0].Site.World;
        world.UseArm(w, world.ArmOptions(w).Single(x => x.What == kind));
        world.Run(w.ArmJob!.Done - w.ArmJob.Started + 2.5);
        Vec3 from = w.Position;
        w.Input.Velocity = new Vec2(0.15, 0);
        world.Run(14);
        o.WriteLine($"> {kind}: {w.ArmReport}; walked {(w.Position - from).Length:F2} m in 14 s, fallen {w.Fallen}, integrity {w.Integrity:F2}");
        Assert.True((w.Position - from).Length > 0.9 && !w.Fallen && w.Integrity > 0.8);
    }

    /// <summary>What the unit has before it, for a report.</summary>
    private static string Around(World world, WalkerRobot w, int index)
    {
        Terrain t = (Terrain)world.Terrain;
        Furnishing f = t.Furnishings[index];
        var l = Enumerable.Range(f.First, f.Count).Select(i => t.Prims[i].Bounds).ToList();
        return $"unit {w.Position} looks {w.Attitude.Yaw:F2}, it is {l.Min(b => b.X0):F2}..{l.Max(b => b.X1):F2}, {l.Min(b => b.Y0):F2}..{l.Max(b => b.Y1):F2}, {l.Min(b => b.Z0):F2}..{l.Max(b => b.Z1):F2}; before {world.FurnitureBefore(w)}, wall {world.AtWall(w)}, fallen {w.Fallen}";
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
                void Go(double most) { double end = world.Time + most; while (world.Time < end && world.FurnitureBefore(w) is null) { w.Input.Velocity = new Vec2(0.12, 0); w.Input.TurnRate = Math.Clamp(2 * Math.IEEERemainder(facing - w.Attitude.Yaw, Math.Tau), -0.4, 0.4); world.Run(0.05); } w.Input.Velocity = default; w.Input.TurnRate = 0; world.Run(0.5); }
                for (int i = 0; i < 6 && world.Works.Any(x => x.Plain && !x.Finished && x.Fell); i++)
                {
                    if (world.ArmOptions(w).Find(o => o.What == "concrete wall") is { } mesh) { world.UseArm(w, mesh); world.Run(w.ArmJob!.Done - w.ArmJob.Started + 2); }
                    else Go(0.8);
                }
                Go(6);
                Vec3 from = w.Position;
                for (int cuts = 1; ; cuts++)
                {
                    FurnitureSpot? there = world.FurnitureBefore(w);
                    o.WriteLine($"> {seed}: {f.Name} behind {spot.Thick * 100:F0} cm, {said} then {there}, {w.ArmReport}, {(w.Position - spot.At).Length:F2} m from the middle of the wall");
                    Assert.NotNull(there);
                    Assert.False(there!.TooDeep);
                    world.UseArm(w, world.ArmOptions(w).Single(o => o.What == there.Name));
                    WorkPiece cut = world.Works[^1]; // (it goes as the thing stands, which need not be quite straight)
                    double takes = w.ArmJob!.Done - w.ArmJob.Started;
                    world.Run(takes + 2.5);
                    List<string> left = InTheWay(world, w, there.Index, 0.9, 0.2, cut.Turn * Vec3.UnitY * -1);
                    o.WriteLine($"> {takes:F0} s more, {w.ArmReport}, in the way {string.Join(" | ", left.Take(8))}");
                    Assert.Equal(left.Count == 0 ? "Cut through. Way open" : "Cut through. More of it behind", w.ArmReport);
                    if (left.Count == 0) break;
                    Assert.True(cuts < 3);
                    Go(6);
                }
                w.Input.Velocity = new Vec2(0.15, 0);
                world.Run(12);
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

    [Theory]
    [InlineData("chair", 1, 0)]
    [InlineData("chair", 2, 0)]
    [InlineData("chair", 5, 0)]
    [InlineData("chair", 9, 0.1)]
    [InlineData("table", 1, 0.3)]
    [InlineData("table", 5, -0.4)]
    [InlineData("bunk", 1, 0.75)]
    [InlineData("bunk", 4, -0.8)]
    [InlineData("trolley", 1, 0)]
    public void Shears_take_a_leg_off_it(string kind, int seed, double aside)
    {
        var (run, w, index) = Before(kind, seed, aside: aside);
        World world = run.Team[0].Site.World;
        // (what there is for a saw is left alone)
        Assert.Equal("ARM: manual control", run.Lead(run.Team[0]));
        WorkPiece p = world.Works.Last(x => x.Kind == "furniture");
        var bars = p.Joints.Where(j => j.Kind == JointKind.Bar).ToList();
        o.WriteLine($"> {kind} {seed}: {p.Joints.Count(j => j.Line)} lines, legs {string.Join(" ", bars.Select(j => $"({j.At.X:F2} {j.At.Y:F2} {j.At.Z:F2})"))}, at {p.Local(w.Position).Y:F2}");
        Assert.NotEmpty(bars);
        world.Run(2.2);
        double floor = 0, start = world.Time, before = Shape(world, index).Count;
        Joint leg = bars[0];
        // straight to it, the shears before the hand
        Vec3 Aim(Vec3 local) => Mat3.FromQuat(w.Attitude).TransposeMultiply(p.World(local) - w.Position) - LeftBelow.Sim.Looks.ArmModel.Mount(w.Params);
        int phase = 0;
        while (!leg.Done && world.Time < start + 14 && w.Hand is { } h)
        {
            Vec3 clear = leg.At + new Vec3(0, 0.12, 0);
            if (phase == 0 && (p.Local(h.Tip) - clear).Length < 0.03 && h.Tool == HandTool.Shears && h.Changed >= 1) phase = 1;
            h.Order(Aim(phase == 0 ? clear : leg.At), phase == 1 && (p.Local(h.Tip) - leg.At).Length < 0.05, HandTool.Shears);
            world.Run(0.02);
        }
        double took = world.Time - start;
        string hand = w.Hand is { } n ? $"tip {p.Local(n.Tip)}" : "no hand";
        world.Run(2.5);
        Terrain t = (Terrain)world.Terrain;
        var made = t.Prims.Where(q => q.Kind is "furniture" or "scrap" && q.Center.Z > -1).ToList();
        o.WriteLine($"> {took:F1} s, {hand}, {w.ArmReport}; standing {made.Count(q => q.Kind == "furniture")}, scrap {made.Count(q => q.Kind == "scrap")}, highest {made.Select(q => q.Bounds.Z1).DefaultIfEmpty().Max():F2}, turned {t.Prims.Count(q => q.Turns && q.Center.Z > -1)}, integrity {w.Integrity:F2}, {string.Join(" ", world.Events.Where(e => e.Kind is "bar_cut" or "clatter" or "locker_falls").Select(e => e.Kind).Distinct())}");
        Assert.True(leg.Done, $"not cut: {hand}");
        Assert.NotEmpty(made);
        Assert.Contains(world.Events, e => e.Kind == "clatter" || e.Kind == "locker_falls");
        Assert.All(made, q => Assert.True(q.Bounds.Z0 > floor - 0.03, $"{q.Kind} {q.Bounds}"));
        Assert.True(w.Integrity > 0.8);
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
        Assert.Contains(then, s => s.StartsWith("scrap"));
        FloorState kept = world.Keep(0);
        var (later, _, same) = Before(kind, seed);
        World again = later.Team[0].Site.World;
        Assert.NotEqual(then, Shape(again, same));
        again.Recall(kept, new LeftBelow.Sim.Radio.LinkParams(), new Rng(1), later.Team[0].Site.Level);
        Assert.Equal(then, Shape(again, same));
        Assert.Equal(kept.Works.Single(x => x.Key.StartsWith("furniture")).Did, again.Keep(0).Works.Single(x => x.Key.StartsWith("furniture")).Did);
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
                    if (world.FurnitureBefore(w) is not { } s || s.Index != i || w.Position.Z > 0.6) continue; // (not from on top of something)
                    at = true;
                    if (s.TooDeep) { deep++; continue; }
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
            foreach (Joint j in piece.Joints) Assert.True(j.At.X is > -0.6 and < 0.6 && j.At.Z is > 0 and < 0.7, $"{f.Name}: {j.At}");
            world.UseArm(w);
            Assert.Null(w.ArmJob);
        }
        o.WriteLine($"> {seed}: {pieces} pieces, {places} got at, {cut} cut, {deep} times too deep; not: {string.Join(", ", none.Select(x => $"{x.Key} {x.Value}"))}");
        Assert.True(cut > 0.6 * pieces);
    }

    [Fact]
    public void It_says_why_it_cannot()
    {
        var (run, w, _) = Before("wardrobe", 1, gap: 0.10);
        Assert.Equal("wardrobe: too close for the saw, back off", run.WorkBy(run.Team[0]));
        // (a sofa from its end is longer than any saw)
        (run, w, _) = Before("sofa", 1, side: 1);
        Assert.Equal("sofa: too deep from this side", run.WorkBy(run.Team[0]));
        (run, w, _) = Before("gas bottles", 1);
        Assert.Equal("gas bottles: do not cut", run.WorkBy(run.Team[0]));
        Assert.DoesNotContain(run.Team[0].Site.World.ArmOptions(w), x => x.What == "gas bottles");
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
            FurnitureSpot? spot = null;
            for (double d = 2.0; d > 0.4 && spot is null; d -= 0.05)
            {
                w.Reset(new Vec2(f.At.X + d * way.X, f.At.Y + d * way.Y), Math.Atan2(-way.Y, -way.X));
                spot = w.Position.Z < 0.6 ? site.World.FurnitureBefore(w) : null;
            }
            Assert.True(spot is { TooDeep: false } && spot.Index == i, $"{f.Name}: {spot}");
            // (a hand's width before it)
            double before = its.Where(p => p.Bounds.Z0 < 0.6).Max(p => new[] { p.Bounds.X0 * way.X, p.Bounds.X1 * way.X }.Max() + new[] { p.Bounds.Y0 * way.Y, p.Bounds.Y1 * way.Y }.Max()) - Vec3.Dot(f.At, way) + 0.24 + w.Params.Chassis.BodySize.X / 2;
            w.Reset(new Vec2(f.At.X + before * way.X, f.At.Y + before * way.Y), Math.Atan2(-way.Y, -way.X));
            site.World.Run(0.5);
            // (what stands there is solid, and seen)
            Assert.Contains(its, p => site.World.Terrain.SolidAt(p.Center));
            site.World.UseArm(w, site.World.ArmOptions(w).Single(x => x.What == f.Name));
            Assert.NotNull(w.ArmJob);
            site.World.Run(w.ArmJob!.Done - w.ArmJob.Started + 2);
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
