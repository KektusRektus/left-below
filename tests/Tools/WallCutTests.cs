using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Radio;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Work;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Tools;

/// <summary>A saw goes through every wall of a bunker, and the scanner knows where that leads somewhere.</summary>
public class WallCutTests(ITestOutputHelper o)
{
    private static Expedition Run(int seed, UnitKind? unit = null) => new(PlaySetup.Default(seed).With(new[] { new Crew(unit ?? UnitKind.Heavy, unit == UnitKind.Tracks ? Pack.Of("saw") : Pack.Of("saw", "wallradar")) }) with
        { Hazards = HazardLevel.None, Difficulty = Difficulty.Empty, Fauna = Fauna.Stalkers, Unrest = false, Haunted = false, Falls = false });

    /// <summary>Places before walls, facing them: from all over the bunker, the same every time.</summary>
    private static IEnumerable<(Vec2 At, double Yaw)> Fronts(BunkerLevel l, double away, int every = 7)
    {
        int n = l.OpenN, step = 0;
        bool[] walk = l.Walk();
        for (int k = 0; k < walk.Length; k++)
        {
            if (!walk[k] || ++step % every != 0) continue;
            var c = new Vec2(l.Terrain.Origin + (k % n + 0.5) * l.OpenCell, l.Terrain.Origin + (k / n + 0.5) * l.OpenCell);
            foreach (var (dx, dy) in new[] { (1, 0), (0, 1), (-1, 0), (0, -1) })
                if (!walk[k + dx + dy * n] && walk[k - dx - dy * n] && walk[k - 2 * dx - 2 * dy * n])
                    yield return (new Vec2(c.X + dx * (l.OpenCell / 2 - away), c.Y + dy * (l.OpenCell / 2 - away)), Math.Atan2(dy, dx));
        }
    }

    /// <summary>Stands the unit before the first wall that will do.</summary>
    private static (WalkerRobot Unit, WallSpot Spot) Before(Expedition run, Func<WallSpot, bool> will, double gap = 0.24, int every = 7)
    {
        Site site = run.Team[0].Site;
        var w = (WalkerRobot)run.Team[0].Robot;
        site.World.FitRadio(w, new LinkParams { WallLossPerMetre = 0 }, new Rng(8), site.Level.Base);
        foreach (var (at, yaw) in Fronts(site.Level, gap + w.Params.Chassis.BodySize.X / 2, every))
        {
            w.Reset(at, yaw);
            if (site.World.WallBefore(w) is not { } s || !will(s)) continue;
            site.World.Run(0.5);
            if (!w.Fallen && site.World.WallBefore(w) is { } now && will(now)) return (w, now);
        }
        throw new InvalidOperationException("no such wall");
    }

    private static double Saw(Expedition run, WalkerRobot w, WorkPiece p, double most)
    {
        World world = run.Team[0].Site.World;
        world.Run(2.2);
        var hand = new PractisedHand(w, p);
        double from = world.Time;
        for (double end = from + most; world.Time < end && !p.Finished; world.Run(0.02))
        {
            hand.Step(world.Time);
            // the mesh at the back is out of reach from outside: into the opening with the unit
            bool drive = p.Fell && p.Next() is { } n && (n.At - w.Position with { Z = n.At.Z }).Length > w.Params.Chassis.BodySize.X / 2 + 0.42;
            w.Input.Velocity = new Vec2(drive ? 0.10 : 0, 0);
        }
        w.Input.Velocity = new Vec2(0, 0);
        Assert.True(p.Finished, $"{p.Count}: {hand.Doing}, {w.ArmReport}, unit {p.Local(w.Position)}, askew {w.Hand?.Askew:F2}");
        return world.Time - from;
    }

    /// <summary>Tracks carry it too, and little else: it does the same work, and eats a good part of their battery.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void On_tracks_the_saw_costs_a_good_part_of_the_battery(bool byHand)
    {
        double[] used = new double[2];
        foreach (UnitKind kind in new[] { UnitKind.Tracks, UnitKind.Heavy })
        {
            Expedition run = Run(5, kind);
            var (w, _) = Before(run, s => !s.Blind && Math.Abs(s.Thick - 0.75) < 0.01);
            World world = run.Team[0].Site.World;
            Assert.True(w.Params.Loadout.Arm is { Model: "saw" });
            double soc = w.Battery.Soc;
            if (byHand) { run.Lead(run.Team[0]); Saw(run, w, world.Works[^1], 170); }
            else
            {
                string said = world.UseArm(w, world.ArmOptions(w).Single(x => x.What == "concrete wall"));
                double end = world.Time + 170;
                while (w.ArmJob is not null && world.Time < end) world.Run(0.2);
                o.WriteLine($"> {said} {w.ArmReport}");
                Assert.True(world.Works[^1].Fell, w.ArmReport); // (the mesh at the back comes after that, from inside)
            }
            used[kind == UnitKind.Heavy ? 1 : 0] = soc - w.Battery.Soc;
            Assert.False(w.Fallen);
            Assert.Equal(1.0, w.Integrity);
        }
        o.WriteLine($"> a wall: tracks {used[0] * 100:F0} %, heavy {used[1] * 100:F0} %");
        Assert.InRange(used[0], 0.12, 0.35);
        Assert.InRange(used[1], 0.02, 0.10);
    }

    [Theory]
    [InlineData(25, 0.25)]
    [InlineData(5, 0.75)]
    [InlineData(18, 1.25)]
    public void Any_wall_with_a_room_behind_it_is_cut_open_by_hand(int seed, double thick)
    {
        // (nearly all are 75 cm thick, the others are rare)
        Expedition run = Run(seed);
        var (w, spot) = Before(run, s => !s.Blind && Math.Abs(s.Thick - thick) < 0.01, every: thick == 0.75 ? 7 : 1);
        Site site = run.Team[0].Site;
        Assert.NotEmpty(spot.Cells);
        Assert.All(spot.Cells, c => Assert.False(site.Level.Open[c]));
        int works = site.World.Works.Count;
        Assert.Equal("concrete wall, " + $"{thick * 100:F0} cm", run.WorkBy(run.Team[0]));
        Assert.Equal("ARM: manual control", run.Lead(run.Team[0]));
        Assert.Equal(works + 1, site.World.Works.Count);
        WorkPiece p = site.World.Works[^1];
        // (it still is a wall all over)
        for (double x = -0.488; x <= 0.49; x += 0.05) for (double z = 0.03; z < 1.2; z += 0.06) Assert.True(site.Level.Terrain.SolidAt(p.World(new Vec3(x, thick / 2 - 0.01, z))), $"a hole at {x:F2}, {z:F2}");
        int before = site.Level.Terrain.Prims.Count;
        double took = Saw(run, w, p, 160);
        site.World.Run(1.5);
        o.WriteLine($"> {thick * 100:F0} cm: {took:F0} s by hand, {p.AutoTime:F0} s by itself, bricks {WorkKinds.Wall(Vec3.Zero, 0, 0).AutoTime:F0} s");
        Assert.InRange(took, 0.6 * (p.AutoTime + p.BackTime), 1.3 * (p.AutoTime + p.BackTime));

        Assert.True(p.AutoTime > 1.1 * WorkKinds.Wall(Vec3.Zero, 0, 0).AutoTime, "a weak place is the quicker one");
        // (the block goes to pieces before the unit, not onto it)
        Assert.Equal(1.0, w.Integrity);
        // a way through, with a wall on both sides of it and above
        for (double y = thick / 2 + 0.1; y > -thick / 2 - 0.2; y -= 0.05)
            for (double x = -0.38; x <= 0.39; x += 0.076)
                for (double z = 0.03; z < 0.64; z += 0.1) Assert.False(site.Level.Terrain.Inside(p.World(new Vec3(x, y, z)), q => q.Kind == "wall"), $"shut at {x:F2} {y:F2} {z:F2}");
        for (double y = thick / 2 - 0.02; y > -thick / 2; y -= 0.05)
        {
            foreach (int s in new[] { -1, 1 }) Assert.True(site.Level.Terrain.SolidAt(p.World(new Vec3(0.43 * s, y, 0.3))));
            Assert.True(site.Level.Terrain.SolidAt(p.World(new Vec3(0, y, 0.69))));
        }
        Assert.All(spot.Cells, c => Assert.True(site.Level.Open[c]));
        Assert.Contains(site.World.Events, e => e.Kind == "wall_falls");
        // rubble that is there for everybody, a lot of it, and none where one goes through
        // (what lay there before does not count)
        var rubble = site.Level.Terrain.Prims.Skip(before).Where(q => q.Kind == "rubble" && (q.Center - p.At).Length < 1.7).ToList();
        o.WriteLine($"> {rubble.Count} lumps, the highest {rubble.Max(q => q.Bounds.Z1) * 100:F0} cm");
        Assert.True(rubble.Count > 20);
        Assert.InRange(rubble.Max(q => q.Bounds.Z1), 0.10, 0.45);
        for (double y = thick / 2 + 0.5; y > -thick / 2 - 0.5; y -= 0.04)
            for (double x = -0.25; x <= 0.25; x += 0.05) { Vec3 q = p.World(new Vec3(x, y, 0)); Assert.False(site.Level.Terrain.Inside(q with { Z = 0.06 }, z => z.Kind == "rubble" && (z.Center - p.At).Length < 1.7), $"rubble in the way at {x:F2} {y:F2}"); }
        // and the next run finds it open
        FloorState kept = site.World.Keep(0);
        Expedition again = Run(seed);
        Vec3 mid = p.World(new Vec3(0, 0, 0.3)), front = p.World(new Vec3(0, thick / 2 - 0.02, 0.3));
        Assert.True(again.Team[0].Site.Level.Terrain.SolidAt(front));
        again.Team[0].Site.World.Recall(kept, new LinkParams(), new Rng(1), again.Team[0].Site.Level);
        Assert.False(again.Team[0].Site.Level.Terrain.SolidAt(front) || again.Team[0].Site.Level.Terrain.SolidAt(mid));
        Assert.All(spot.Cells, c => Assert.True(again.Team[0].Site.Level.Open[c]));
        FloorState twice = again.Team[0].Site.World.Keep(0);
        Assert.Equal(kept.Works.Count, twice.Works.Count);
        Assert.True(again.Team[0].Site.Level.Terrain.Prims.Count(q => q.Kind == "rubble" && (q.Center - p.At).Length < 1.7) >= rubble.Count - 6); // (lumps that lay under the unit)
        // (of the ways through, the unit that made it fits)
        Assert.True(w.Params.Chassis.BodySize.Y < WorkKinds.BlockWide - 0.2);
    }

    [Fact]
    public void Rock_behind_a_wall_shows_with_the_first_slit_and_the_wall_stays()
    {
        Expedition run = Run(3);
        Site site = run.Team[0].Site;
        var (w, spot) = Before(run, s => s.Blind);
        Assert.Equal("concrete wall, solid rock behind", run.WorkBy(run.Team[0]));
        run.Lead(run.Team[0]);
        WorkPiece p = site.World.Works[^1];
        double took = Saw(run, w, p, 60);
        site.World.Run(1);
        o.WriteLine($"> rock: {took:F0} s, {w.ArmReport}");
        Assert.Contains("solid rock behind", w.ArmReport);
        Assert.True(site.Level.Terrain.SolidAt(p.World(new Vec3(0, 0, 0.3))));
        Assert.Null(site.World.WallBefore(w)); // not twice in the same place
        Assert.True(took < 40);
        var again = Run(3).Team[0].Site;
        again.World.Recall(site.World.Keep(0), new LinkParams(), new Rng(1), again.Level);
        Assert.True(again.World.Works[^1].Finished);
    }

    [Fact]
    public void A_wall_nobody_cut_into_is_only_a_wall_again()
    {
        Expedition run = Run(3);
        Site site = run.Team[0].Site;
        var (w, _) = Before(run, s => !s.Blind);
        int works = site.World.Works.Count;
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal("ARM: manual control", run.Lead(run.Team[0]));
            Assert.Equal(works + 1, site.World.Works.Count);
            site.World.Run(2.5);
            run.Lead(run.Team[0]);
            site.World.Run(4);
            Assert.Equal(works, site.World.Works.Count);
        }
        Assert.Empty(site.World.Keep(0).Works);
        Assert.NotNull(site.World.WallBefore(w));
    }

    [Fact]
    public void The_arm_saws_a_wall_by_itself_too()
    {
        Expedition run = Run(3);
        Site site = run.Team[0].Site;
        var (w, spot) = Before(run, s => !s.Blind && s.Thick < 0.8);
        ArmOption job = Assert.Single(site.World.ArmOptions(w), a => a.Task == ArmTask.Demolish);
        Assert.StartsWith("ARM: sawing concrete wall, ", site.World.UseArm(w, job));
        WorkPiece p = site.World.Works[^1];
        Assert.False(p.Fell);
        site.World.Run(p.AutoTime + 2);
        // the back of it is out of its reach from outside
        Assert.True(p.Fell, w.ArmReport);
        Assert.False(p.Finished);
        Assert.Contains("Rear mesh left", w.ArmReport);
        Assert.True(site.World.Dusty > 5);
        Assert.All(site.World.Airborne(site.World.Time), d => Assert.True(d.Size is > 0 and < 1 && d.Thick is > 0 and <= 1));
        Assert.InRange(site.World.Airborne(site.World.Time).Count(), 1, site.World.Dusty);
        Assert.All(spot.Cells, c => Assert.False(site.Level.Open[c]));
        Vec3 there = p.World(p.Local(w.Position) with { Y = 0 });
        Assert.NotNull(site.Level.Terrain.RayAll(there with { Z = 0.28 }, (w.Position - there) with { Z = 0 } * (-1 / (w.Position - there with { Z = w.Position.Z }).Length), 0.6, null)); // (a bar of it)
        Assert.DoesNotContain(site.World.ArmOptions(w), a => a.Task == ArmTask.Demolish);
        w.Input.Velocity = new Vec2(0.1, 0);
        for (int i = 0; i < 20 && !site.World.ArmOptions(w).Exists(a => a.Task == ArmTask.Demolish); i++) site.World.Run(0.5);
        w.Input.Velocity = new Vec2(0, 0);
        site.World.Run(0.5);
        Assert.StartsWith("ARM: cutting the rear mesh, ", site.World.UseArm(w, site.World.ArmOptions(w).First(a => a.Task == ArmTask.Demolish)));
        site.World.Run(p.BackTime + 2);
        Assert.True(p.Finished, w.ArmReport);
        Assert.All(spot.Cells, c => Assert.True(site.Level.Open[c]));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public void The_scanner_tells_a_way_through_from_rock(int seed)
    {
        Expedition run = Run(seed);
        Site site = run.Team[0].Site;
        var w = (WalkerRobot)run.Team[0].Robot;
        site.World.FitRadio(w, new LinkParams { WallLossPerMetre = 0 }, new Rng(8), site.Level.Base);
        WallReading? last = null;
        w.Radio!.Delivered = (k, _) => { if (k is InstrumentPacket { Wall: { } r }) last = r; };
        int free = 0, rock = 0, wrong = 0;
        foreach (var (at, yaw) in Fronts(site.Level, 0.30 + w.Params.Chassis.BodySize.X / 2).Where((_, i) => i % 5 == 0))
        {
            if (free + rock >= 24) break;
            w.Reset(at, yaw);
            if (site.World.WallBefore(w) is not { } s) continue;
            last = null;
            site.World.Run(0.7);
            if (last is not { } r || double.IsInfinity(r.Distance)) continue;
            if (s.Blind) rock++; else free++;
            // (it looks straight ahead, the saw a little to the side as well)
            if (s.Blind ? r.Thick is not null : r.Thick is not { } t || Math.Abs(t - s.Thick) > 0.08) wrong++;
        }
        o.WriteLine($"> seed {seed}: {free} ways through, {rock} times rock, {wrong} read otherwise");
        Assert.True(free >= 3 && rock >= 3 && wrong <= (free + rock) / 6);
    }

    /// <summary>Steel stops the chain: it hangs there until the trigger is let go, and nothing but the shears gets the bar out of the way.</summary>
    [Fact]
    public void The_chain_catches_on_a_bar_and_the_shears_part_it()
    {
        Expedition run = Run(5);
        var (w, _) = Before(run, s => !s.Blind);
        World world = run.Team[0].Site.World;
        run.Lead(run.Team[0]);
        world.Run(2.2);
        WorkPiece p = world.Works[^1];
        GuidedHand h = w.Hand!;
        Joint line = p.Joints[0], bar = p.Joints.First(j => j.Kind == JointKind.Bar && j.Across == 0);
        double front = p.Local(w.Position).Y > 0 ? 1 : -1;
        Vec3 At(double deep, double z) => p.World(new Vec3(line.At.X, front * (line.At.Y + h.Params.Radius - deep), z));
        void To(Vec3 at, bool on, HandTool t) => h.Order(Mat3.FromQuat(w.Attitude).TransposeMultiply(at - w.Position) - LeftBelow.Sim.Looks.ArmModel.Mount(w.Params), on, t);
        for (double end = world.Time + 1.5; world.Time < end; world.Run(0.02)) To(At(-0.04, bar.At.Z), false, HandTool.Saw);
        // (held still before the wall, its slide does the rest)
        for (double end = world.Time + 25; world.Time < end && !h.Jammed; world.Run(0.02)) To(At(-0.03, bar.At.Z), true, HandTool.Saw);
        Assert.True(h.Jammed, $"{line.Share:F2}, tip {p.Local(h.Tip)}");
        Assert.Contains(world.Events, e => e.Kind == "jam");
        double deep = line.At.Y + h.Params.Radius - front * p.Local(h.Tip).Y;
        Assert.InRange(deep, 0.040, 0.060);
        // it hangs there, the motor stands still
        for (double end = world.Time + 1; world.Time < end; world.Run(0.02)) To(At(-0.06, bar.At.Z), true, HandTool.Saw);
        Assert.True(h.Jammed);
        Assert.Equal(0, h.Spin);
        Assert.InRange(line.At.Y + h.Params.Radius - front * p.Local(h.Tip).Y, 0.025, 0.060);
        for (double end = world.Time + 1.2; world.Time < end; world.Run(0.02)) To(At(-0.05, bar.At.Z), false, HandTool.Saw);
        Assert.False(h.Jammed);
        Assert.True(front * p.Local(h.Tip).Y > line.At.Y);
        // both sides of it sawn, the shears take the bar and what is round it
        p.Recall(p.Keep().Select((k, i) => i < 3 ? 0.97 : 0).ToArray());
        Assert.False(line.Done);
        var hand = new PractisedHand(w, p);
        for (double end = world.Time + 25; world.Time < end && !bar.Done; world.Run(0.02)) hand.Step(world.Time);
        Assert.True(bar.Done);
        Assert.True(line.Done);
    }

    /// <summary>The blades of the shears stand square to whatever bar they are at.</summary>
    [Fact]
    public void The_shears_turn_square_to_every_bar()
    {
        Expedition run = Run(5);
        var (w, _) = Before(run, s => !s.Blind);
        World world = run.Team[0].Site.World;
        run.Lead(run.Team[0]);
        world.Run(2.2);
        WorkPiece p = world.Works[^1];
        p.Recall(p.Keep().Select((k, i) => i < 3 ? 1.0 : 0).ToArray()); // (sawn already)
        var hand = new PractisedHand(w, p);
        var seen = new Dictionary<Joint, double>();
        for (double end = world.Time + 60; world.Time < end && !p.Fell; world.Run(0.02))
        {
            hand.Step(world.Time);
            GuidedHand h = w.Hand!;
            if (h.Tool != HandTool.Shears || h.Grip < 0.5 || h.Changed < 1) continue;
            foreach (Joint j in p.Joints)
                if (j is { Kind: JointKind.Bar, Done: false } && j.Progress > 0.3)
                {
                    // the pin the blades turn on, and the bar
                    Vec3 pin = Mat3.FromQuat(w.Attitude) * (Mat3.FromYawPitchRoll(Math.Atan2(h.Local.Y, h.Local.X) + h.Turned, 0, 0) * Mat3.FromYawPitchRoll(0, 0, h.Roll) * Vec3.UnitY);
                    seen[j] = Math.Abs(Vec3.Dot(pin, p.Turn * (j.Path[1] - j.Path[0]).Normalized()));
                }
        }
        Assert.True(p.Fell);
        Assert.Equal(p.Joints.Count(j => j.Kind == JointKind.Bar && !j.Free), seen.Count);
        o.WriteLine("> " + string.Join(", ", seen.Values.Select(v => $"{v:F3}")));
        Assert.All(seen.Values, v => Assert.True(v > 0.9, $"{v:F2}"));
    }
}
