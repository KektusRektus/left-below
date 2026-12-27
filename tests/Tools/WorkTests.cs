using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Work;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Tools;

/// <summary>What arms take apart, cut open and put right.</summary>
public class WorkTests(ITestOutputHelper o)
{
    /// <summary>A piece at the origin with its front to the south, and a unit before it, this far from its front and turned a little.</summary>
    internal static (World W, WalkerRobot U, WorkPiece P) Before(Func<Vec3, double, WorkPiece> make, UnitKind kind, string pack, double gap, double x = 0, double turned = 0)
    {
        var t = new Terrain(20, 0.05);
        t.BuildGrid();
        var w = new World(t);
        WorkPiece p = w.AddWork(make(Vec3.Zero, Math.PI));
        WalkerRobot u = w.AddWalker(Pack.Of(pack).On(kind.Design!), new Rng(3), new Vec2(0, -3), Math.PI / 2);
        Assert.NotNull(u.Params.Loadout.Arm);
        double nose = u.Params.Chassis.BodySize.X / 2, yaw = Math.PI / 2 + turned, front = WorkKinds.Footprint(p.Kind).Front;
        if (p.Kind == "wall") front = WorkKinds.WallThick / 2;
        if (p.Kind == "circuit") front = 0.06;
        u.Reset(new Vec2(x - Math.Cos(yaw) * (nose + gap), -front - Math.Sin(yaw) * (nose + gap)), yaw);
        w.Run(0.4);
        return (w, u, p);
    }

    internal static double Do(World w, WalkerRobot u, WorkPiece p, double most, double lean = 0.017)
    {
        Assert.Equal("ARM: manual control", w.Lead(u, p.Middle));
        w.Run(1.8);
        var hand = new PractisedHand(u, p) { Lean = lean };
        double began = w.Time;
        while (!p.Finished && w.Time - began < most)
        {
            hand.Step(w.Time);
            w.Run(0.02);
        }
        if (!p.Finished) Assert.Fail($"{p.Kind}: not done after {most} s, {p.Count}, {hand.Doing}, next {p.Next()?.What}, tip {p.Local(u.Hand!.Tip)}, tool {u.Hand.Tool}, stretch {u.Hand.Stretch:F2}, touching {u.Hand.Touching}, at {u.Hand.At?.Kind}, next at {(p.Next() is { } n ? p.Local(n.At) : default)}");
        return w.Time - began;
    }

    public static IEnumerable<object[]> Machines() => from k in WorkKinds.Machines from u in new[] { "Tracks", "Hexapod", "Heavy" } select new object[] { k, u };
    private static UnitKind Named(string n) => Array.Find(UnitKind.All, k => k.Name.StartsWith(n))!;

    [Theory]
    [MemberData(nameof(Machines))]
    public void A_machine_is_taken_apart_for_what_is_in_it(string kind, string unit)
    {
        foreach (int seed in new[] { 1, 2 })
        {
            var (w, u, p) = Before((at, yaw) => WorkKinds.Machine(kind, at, yaw, seed, 2), Named(unit), "rig", 0.16, 0.03, 0.15);
            double took = Do(w, u, p, 45);
            w.Run(1);
            o.WriteLine($"> {unit} {kind} {seed}: {p.Joints.Count(j => j.Kind == JointKind.Weld)} welds, {took:F1} s by hand, {p.AutoTime:F0} s by itself, {u.ArmReport}, hull {u.Integrity:F2}");
            Assert.Single(u.Basket);
            Assert.Equal(1, u.Integrity, 3);
            Assert.True(p.AutoTime is > 10 and < 25 && took < 25, "either is a matter of seconds for somebody who knows how"); // (an arm by itself has to be learnt first: Firmware)
        }
    }

    [Theory]
    [InlineData(0, 0.0, 1)]
    [InlineData(1, 0.1, -1)]
    public void A_way_is_cut_through_a_bricked_up_doorway(int locker, double turned, int from)
    {
        // from either side: the drawn front is only one of two
        var (w, u, p) = Before((at, yaw) => WorkKinds.Wall(at, from > 0 ? yaw : yaw + Math.PI, from > 0 ? locker : 0), UnitKind.Heavy, "saw", 0.24, 0, turned);
        Assert.True(w.Terrain.SolidAt(new Vec3(0, 0, 0.3)));
        double took = Do(w, u, p, 100);
        w.Run(2.5);
        o.WriteLine($"> wall, locker {locker}: {took:F0} s by hand, {p.AutoTime:F0} s by itself, side {p.Side}");
        Assert.False(w.Terrain.SolidAt(new Vec3(0, 0, 0.3)));
        Assert.True(w.Terrain.SolidAt(new Vec3(0, 0, 1.2)) && w.Terrain.SolidAt(new Vec3(0.45, 0, 0.3)));
        Assert.Contains(w.Events, e => e.Kind == "wall_falls" && e.At.Y > 0); // away from the unit
        Assert.InRange(took, 0.4 * p.AutoTime, 1.3 * p.AutoTime); // (by itself it is no slower than a practised hand)
        if (locker != 0 && from > 0) Assert.Contains(p.Parts, q => q.Role == PartRole.Bystander && q.State == PartState.Lying);
    }

    [Theory]
    [InlineData("arm", "Tracks")]
    [InlineData("arm", "Rover")]
    [InlineData("rig", "Heavy")]
    public void The_circuit_of_a_door_is_put_right(string arm, string unit)
    {
        var (w, u, p) = Before((at, yaw) => WorkKinds.Circuit(at + new Vec3(0, 0, 0.08), yaw, -1), Named(unit), arm, arm == "rig" ? 0.22 : 0.13, 0.02, -0.1);
        double took = Do(w, u, p, 60);
        o.WriteLine($"> circuit, {unit} with {arm}: {took:F1} s by hand, {p.AutoTime:F0} s by itself");
        Assert.True(took < p.AutoTime);
    }

    [Theory]
    [InlineData("arm", "Tracks")]
    [InlineData("arm", "Walker")]
    [InlineData("rig", "Hexapod")]
    public void A_drawer_comes_out_and_the_folder_out_of_it(string arm, string unit)
    {
        var (w, u, p) = Before((at, yaw) => WorkKinds.Cabinet(at, yaw), Named(unit), arm, arm == "rig" ? 0.40 : 0.30);
        double took = Do(w, u, p, 40);
        w.Run(1);
        o.WriteLine($"> cabinet, {unit} with {arm}: {took:F1} s, {u.ArmReport}");
        Assert.Equal(SalvageKind.Files, Assert.Single(u.Basket));
        Assert.True(took < 12, "a little job");
    }

    [Fact]
    public void A_letter_comes_out_of_a_pocket_and_goes_where_the_pocket_goes()
    {
        bool read = false;
        var (w, u, p) = Before((at, _) => WorkKinds.Letter(new Vec3(0, 0, 0.12), Mat3.FromYawPitchRoll(Math.PI, 0, 0.8)), UnitKind.Tracks, "arm", 0.13);
        p.OnOutOf(_ => read = true);
        double took = Do(w, u, p, 20);
        w.Run(1);
        o.WriteLine($"> letter: {took:F1} s, {u.ArmReport}");
        Assert.True(read && took < 6);
        Assert.Equal(SalvageKind.Letter, Assert.Single(u.Basket));
    }

    /// <summary>Somebody who parts everything they can reach without making it safe first is told so by the machine.</summary>
    [Theory]
    [InlineData("loader", "shock")]
    [InlineData("pump", "steam")]
    [InlineData("sentry", "stray")]
    [InlineData("rigger", "whip")]
    public void What_was_not_made_safe_first_bites(string kind, string how)
    {
        var (w, u, p) = Before((at, yaw) => WorkKinds.Machine(kind, at, yaw, 1, 2), UnitKind.Tracks, "rig", 0.16);
        w.Lead(u, p.Middle);
        w.Run(1.8);
        var hand = new PractisedHand(u, p) { Careless = true };
        for (double end = w.Time + 60; w.Time < end && !p.Finished; w.Run(0.02)) hand.Step(w.Time);
        o.WriteLine($"> careless: hull {u.Integrity:F2}, {u.ArmReport}, {p.Count}, {hand.Doing}, {string.Join(' ', w.Events.Select(e => e.Kind).Distinct())}");
        Assert.True(u.Integrity < 0.99);
        Assert.Contains(w.Events, e => e.Kind == how);
    }

    /// <summary>No two kinds are taken apart the same way, and one kind is not always built the same.</summary>
    [Fact]
    public void Every_machine_is_different_inside()
    {
        string Steps(WorkPiece p) => string.Join(' ', p.Parts.Where(x => x.Role is not (PartRole.Cover or PartRole.Loot)).Select(x => x.Name).Concat(p.Joints.Where(j => j.Behind >= 0).Select(j => $"{j.Kind}")));
        var all = new HashSet<string>();
        foreach (string kind in WorkKinds.Machines)
        {
            var makes = new HashSet<string>();
            for (int seed = 0; seed < 40; seed++)
            {
                WorkPiece p = WorkKinds.Machine(kind, Vec3.Zero, 0, seed, 2), again = WorkKinds.Machine(kind, Vec3.Zero, 0, seed, 2);
                Assert.Equal(PartRole.Loot, p.Parts[^1].Role);
                Assert.Equal(p.Joints.Select(j => j.At), again.Joints.Select(j => j.At));
                Assert.True(p.Joints.Count(j => j.Behind < 0) >= 2);
                makes.Add($"{Steps(p)} {p.Parts[^1].Seat.X > 0} {p.Joints.Count(j => j.Kind == JointKind.Weld && j.Behind < 0)} {p.Joints.Count(j => j.Kind == JointKind.Screw && j.Behind < 0)}");
                if (seed == 0) { Assert.True(all.Add(Steps(p)), Steps(p)); o.WriteLine($"> {kind}: {Steps(p)}"); }
            }
            o.WriteLine($"> {kind}: {makes.Count} makes");
            Assert.True(makes.Count >= 4);
        }
    }

    /// <summary>One that was emptied before v0.17 stays empty, one that was only begun is whole again.</summary>
    [Fact]
    public void Machines_kept_by_older_versions_are_understood()
    {
        WorkPiece emptied = WorkKinds.Machine("pump", Vec3.Zero, 0, 3, 2), begun = WorkKinds.Machine("pump", Vec3.Zero, 0, 3, 2);
        emptied.Recall(new[] { 1, 1, 1, 1, 1, 1, 1, 0.5, 1 });
        begun.Recall(new[] { 1, 1, 0.4, 0, 0, 0, 0, 0, 0 });
        Assert.True(emptied.Finished);
        Assert.Equal(emptied.Count.Of, emptied.Count.Done);
        Assert.False(begun.Finished);
        Assert.Equal(0, begun.Count.Done);
    }

    [Fact]
    public void By_itself_an_arm_does_it_too_and_only_the_right_one()
    {
        var (w, u, p) = Before((at, yaw) => WorkKinds.Machine("pump", at, yaw, 2, 2), UnitKind.Tracks, "rig", 0.2);
        ArmOption job = Assert.Single(w.ArmOptions(u), a => a.Task == ArmTask.Dismantle);
        w.UseArm(u, job);
        w.Run(p.AutoTime + 2);
        Assert.True(p.Finished);
        Assert.Single(u.Basket);
        Assert.Contains(w.Events, e => e.Kind == "grind");
        var (w2, u2, _) = Before((at, yaw) => WorkKinds.Machine("pump", at, yaw, 2, 2), UnitKind.Tracks, "arm", 0.2);
        Assert.DoesNotContain(w2.ArmOptions(u2), a => a.Task == ArmTask.Dismantle);
        var (w3, u3, wall) = Before((at, yaw) => WorkKinds.Wall(at, yaw, 0), UnitKind.Heavy, "saw", 0.3);
        w3.UseArm(u3, Assert.Single(w3.ArmOptions(u3), a => a.Task == ArmTask.Demolish));
        w3.Run(wall.AutoTime + 3);
        Assert.False(w3.Terrain.SolidAt(new Vec3(0, 0, 0.3)));
    }

    [Fact]
    public void What_was_done_is_kept()
    {
        WorkPiece Make() => WorkKinds.Machine("loader", Vec3.Zero, 0, 3, 2);
        var (w, u, p) = Before((at, yaw) => WorkKinds.Machine("loader", at, yaw, 3, 2), UnitKind.Tracks, "rig", 0.16);
        w.Lead(u, p.Middle);
        w.Run(1.8);
        var hand = new PractisedHand(u, p);
        for (double end = w.Time + 60; w.Time < end && p.Count.Done < 3; w.Run(0.02)) hand.Step(w.Time);
        WorkPiece again = Make();
        again.Recall(p.Keep());
        Assert.Equal(p.Count, again.Count);
        Assert.Equal(p.Next()?.What, again.Next()?.What);
        Assert.False(again.Finished);
    }

    [Theory]
    [InlineData("pump", 2, 0.16)]
    [InlineData("sentry", 2, 0.16)]
    [InlineData("rack", 2, 0.16)]
    [InlineData("loader", 2, 0.16)]
    [InlineData("stalker", 2, 0.16)]
    [InlineData("rigger", 2, 0.16)]
    [InlineData("circuit", 0, 0.13)]
    [InlineData("cabinet", 1, 0.30)]
    [InlineData("letter", 0, 0.12)]
    [InlineData("wall", 3, 0.24)]
    [InlineData("rebar trap", 3, 0.22)]
    [InlineData("vines", 2, 0.16)]
    [InlineData("battery change", 0, 0.12)]
    [InlineData("hull repair", 1, 0.12)]
    [InlineData("shotgun loading", 0, 0.12)]
    [InlineData("turret loading", 1, 0.12)]
    [InlineData("launcher loading", 2, 0.12)]
    [InlineData("flamer loading", 0, 0.12)]
    public void The_lab_has_one_of_each_and_puts_it_back(string kind, int unit, double gap)
    {
        // (one on legs with the light arm in place of the second)
        Crew[] team = Lab.Ground.Team.ToArray();
        team[1] = new Crew(UnitKind.Quadruped, Pack.Of("camera", "microphone", "arm"));
        var run = new Expedition(Lab.Ground.With(team));
        Site site = run.At(0);
        WorkPiece p = site.World.Works.Single(x => x.Service || x.Spread ? x.Name == kind : x.Kind == kind && !x.Plain);
        TeamUnit u = run.Team[unit];
        var w = (WalkerRobot)u.Robot;
        Assert.True((p.At - new Vec3(site.Level.Spawn.X, site.Level.Spawn.Y, 0)).Length < 11);
        double front = kind switch { "wall" => WorkKinds.WallThick / 2, "circuit" => 0.055, "letter" => 0.06, "cabinet" => 0.2, "rebar trap" => 0.26, "vines" => 0.06, _ when p.Service => 0.06, _ => WorkKinds.Footprint(kind).Front } + gap + w.Params.Chassis.BodySize.X / 2;
        Vec3 out_ = p.Turn * Vec3.UnitY;
        if (kind == "letter") out_ = (out_ with { Z = 0 }).Normalized();
        if (kind == "rebar trap") // (it has no front of its own: the bars point at whoever comes)
        {
            out_ = Vec3.Zero;
            foreach (Joint j in p.Joints) out_ += j.Path[^1] - j.Path[0];
            out_ = (out_ with { Z = 0 }).Normalized();
        }
        Vec3 at = p.At + out_ * front;
        w.Reset(new Vec2(at.X, at.Y), Math.Atan2(-out_.Y, -out_.X));
        site.World.Run(0.4);
        Assert.Equal("ARM: manual control", run.Lead(u));
        site.World.Run(kind == "wall" ? 2.2 : 1.8);
        var hand = new PractisedHand(w, p);
        for (double end = site.World.Time + (kind == "wall" ? 100 : 40); site.World.Time < end && !p.Finished; site.World.Run(0.02))
        {
            hand.Step(site.World.Time);
            if ((int)(site.World.Time * 50) % 10 == 0) run.Check(_ => new LeftBelow.Sim.Missions.MissionEvidence(0, (_, _) => 0));
        }
        Assert.True(p.Finished, $"{kind}: {p.Count}, {hand.Doing}, {p.Next()?.What}, tip {p.Local(w.Hand?.Tip ?? default)}, tool {w.Hand?.Tool}, stretch {w.Hand?.Stretch:F2}, at {w.Hand?.At?.Kind}, unit {p.Local(w.Position)}, {w.ArmReport}, next {(p.Next() is { } n ? p.Local(n.At) : default)}");
        run.Check(_ => new LeftBelow.Sim.Missions.MissionEvidence(0, (_, _) => 0));
        o.WriteLine("> " + string.Join(" | ", site.Mission.Objectives.Where(x => x.Done).Select(x => $"{x.Text} {x.Note}")));
        Assert.Contains(site.Mission.Objectives, x => x.Done);
        // away with the unit, and it is as before
        run.Lead(u);
        w.Reset(new Vec2(at.X + 2 * out_.X, at.Y + 2 * out_.Y), 0);
        for (int i = 0; i < 40; i++) { site.World.Run(0.25); run.Check(_ => new LeftBelow.Sim.Missions.MissionEvidence(0, (_, _) => 0)); }
        Assert.False(p.Finished);
        Assert.Equal(0, p.Count.Done);
    }

    /// <summary>Only the bar goes into the wall, and right through it: never its motor, the drum or the wrist, however the unit is parked.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.3, 0)]
    [InlineData(-0.3, 0)]
    [InlineData(0.15, -0.1)]
    [InlineData(-0.5, -0.2)]
    public void Only_the_bar_of_the_saw_goes_into_the_wall(double askew, double aside)
    {
        var run = new Expedition(Lab.Ground);
        Site site = run.At(0);
        WorkPiece p = site.World.Works.Single(x => x.Kind == "wall" && !x.Plain);
        TeamUnit u = run.Team[3];
        var w = (WalkerRobot)u.Robot;
        double front = WorkKinds.WallThick / 2 + 0.24 + w.Params.Chassis.BodySize.X / 2;
        Vec3 out_ = p.Turn * Vec3.UnitY, at = p.World(new Vec3(aside, front, 0));
        w.Reset(new Vec2(at.X, at.Y), Math.Atan2(-out_.Y, -out_.X) + askew);
        site.World.Run(0.4);
        Assert.Equal("ARM: manual control", run.Lead(u));
        site.World.Run(2.2);
        var hand = new PractisedHand(w, p);
        double worst = 0, deepest = 0, shears = 0;
        string where = "";
        for (double end = site.World.Time + 24; site.World.Time < end && !p.Finished; site.World.Run(0.02))
        {
            hand.Step(site.World.Time);
            if ((int)Math.Round(site.World.Time * 50) % 25 != 0) continue;
            var (reach, goal) = LeftBelow.Sim.Looks.ArmModel.Now(w, site.World.Time);
            Mat3 r = Mat3.FromQuat(w.Attitude);
            foreach (var b in LeftBelow.Sim.Looks.RigModel.Pose(w.Params.Loadout.Arm!, LeftBelow.Sim.Looks.ArmModel.Mount(w.Params), reach, goal, LeftBelow.Sim.Looks.RigModel.State.Of(w, goal, site.World.Time)))
            {
                string name = new[] { "head", "bar", "rail", "nose", "run", "jaw", "wrist" }.FirstOrDefault(n => ReferenceEquals(b.Mesh, LeftBelow.Sim.Looks.WorkModels.Of("saw", n))) ?? "link";
                double into = 0;
                foreach (var (v, _, _, _, _) in b.Mesh.All())
                {
                    Vec3 l = p.Local(w.Position + r * (b.At + b.Turn * (b.Mirrored ? v with { Z = -v.Z } : v)));
                    if (Math.Abs(l.X) < WorkKinds.WallWide / 2 && l.Z < WorkKinds.WallHigh) into = Math.Max(into, WorkKinds.WallThick / 2 - l.Y);
                }
                if (name is "bar" or "rail" or "nose" or "run") deepest = Math.Max(deepest, into);
                else if (name == "jaw") shears = Math.Max(shears, into);
                else if (into > worst) (worst, where) = (into, $"{name} at {hand.Doing}, turned {w.Hand!.Turned:F2}, askew {w.Hand.Askew:F2}");
            }
        }
        o.WriteLine($"> askew {askew}, aside {aside}: bar {deepest * 1000:F0} mm in, the rest {worst * 1000:F0} mm ({where}), jaws {shears * 1000:F0} mm, {p.Count}, unit {p.Local(w.Position)}");
        if (askew > -0.4) Assert.True(deepest > WorkKinds.WallThick + 0.01, $"bar only {deepest * 1000:F0} mm");
        Assert.True(worst < 0.004, $"{worst * 1000:F0} mm: {where}");
    }

    /// <summary>The tools of the big head that rest point back at the arm: the elbow has to keep out of their way.</summary>
    [Fact]
    public void The_tools_of_the_saw_keep_out_of_its_own_arm()
    {
        var run = new Expedition(Lab.Ground);
        Site site = run.At(0);
        WorkPiece p = site.World.Works.Single(x => x.Kind == "wall" && !x.Plain);
        TeamUnit u = run.Team[3];
        var w = (WalkerRobot)u.Robot;
        double front = WorkKinds.WallThick / 2 + 0.36 + w.Params.Chassis.BodySize.X / 2;
        Vec3 out_ = p.Turn * Vec3.UnitY, at = p.World(new Vec3(0, front, 0));
        w.Reset(new Vec2(at.X, at.Y), Math.Atan2(-out_.Y, -out_.X));
        site.World.Run(0.4);
        Assert.Equal("ARM: manual control", run.Lead(u));
        site.World.Run(2.2);
        var hand = new PractisedHand(w, p);
        var arm = w.Params.Loadout.Arm!;
        Vec3 mount = LeftBelow.Sim.Looks.ArmModel.Mount(w.Params);
        var tools = new[] { "head", "bar", "rail", "nose", "run", "jaw", "chisel" }.Select(n => LeftBelow.Sim.Looks.WorkModels.Of("saw", n)).ToHashSet();
        static double Off(Vec3 q, Vec3 a, Vec3 b) => (q - a - (b - a) * Math.Clamp(Vec3.Dot(q - a, b - a) / Vec3.Dot(b - a, b - a), 0, 1)).Length;
        int seen = 0, bad = 0;
        double worst = 0;
        for (double end = site.World.Time + 55; site.World.Time < end && !p.Finished; site.World.Run(0.02))
        {
            hand.Step(site.World.Time);
            if ((int)Math.Round(site.World.Time * 50) % 15 != 0) continue;
            var (reach, goal) = LeftBelow.Sim.Looks.ArmModel.Now(w, site.World.Time);
            var state = LeftBelow.Sim.Looks.RigModel.State.Of(w, goal, site.World.Time);
            var rods = LeftBelow.Sim.Looks.RigModel.Rods(arm, mount, reach, goal, state);
            var (_, elbow, _) = rods[1];
            // (the last bit of the forearm is where the head sits on it)
            Vec3 shoulder = rods[1].From, wrist = rods[2].To, near = wrist - (wrist - elbow).Normalized() * 0.055;
            double into = 0;
            foreach (var b in LeftBelow.Sim.Looks.RigModel.Pose(arm, mount, reach, goal, state))
            {
                if (!tools.Contains(b.Mesh)) continue;
                foreach (var (v, _, _, _, _) in b.Mesh.All())
                {
                    Vec3 q = b.At + b.Turn * (b.Mirrored ? v with { Z = -v.Z } : v);
                    into = Math.Max(into, Math.Max(rods[1].Radius - Off(q, shoulder, elbow), rods[2].Radius - Off(q, elbow, near)));
                }
            }
            seen++;
            if (into > 0.005) bad++;
            worst = Math.Max(worst, into);
        }
        o.WriteLine($"> {bad} of {seen} looks at it with a tool in the arm, {worst * 1000:F0} mm at worst, {p.Count}");
        Assert.True(p.Finished, $"{p.Count}");
        Assert.True(bad <= seen * 0.10, $"{bad} of {seen}");
    }
}
