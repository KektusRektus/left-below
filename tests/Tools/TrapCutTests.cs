using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Radio;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Work;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Tools;

/// <summary>Rebar traps and vines are cut out of the way: a bar takes two cuts, a vine one.</summary>
public class TrapCutTests(ITestOutputHelper o)
{
    private static PlaySetup Trapped(int seed, UnitKind kind, string arm, bool learner) => PlaySetup.Default(seed).With(new[] { new Crew(kind, Pack.Of(arm)) })
        with { Hazards = HazardLevel.Many, Difficulty = Difficulty.Empty, Fauna = Fauna.Stalkers, Unrest = false, Haunted = false, Falls = false, Practice = learner ? new SortedDictionary<string, int>(StringComparer.Ordinal) : null };

    /// <summary>A unit before the first trap of a kind that has room before it.</summary>
    private static (Expedition Run, WalkerRobot Unit, Hazard Trap, WorkPiece Piece, Vec3 Way) At(HazardKind kind, UnitKind body, string arm, bool learner = false)
    {
        for (int seed = 1; seed < 40; seed++)
        {
            var run = new Expedition(Trapped(seed, body, arm, learner));
            Site site = run.Team[0].Site;
            var w = (WalkerRobot)run.Team[0].Robot;
            var all = site.Level.Hazards.Concat(site.Level.Planted).ToList();
            for (int i = 0; i < all.Count; i++)
            {
                Hazard h = all[i];
                if (h.Kind != kind || site.World.Works.FirstOrDefault(x => x.Key == $"trap-{i}") is not { } p) continue;
                Vec3 mean = Vec3.Zero;
                foreach (var (a, b) in h.Lines) mean += b - a;
                Vec3[] ways = kind == HazardKind.Rebar ? new[] { Math.Abs(mean.X) > Math.Abs(mean.Y) ? new Vec3(Math.Sign(mean.X), 0, 0) : new Vec3(0, Math.Sign(mean.Y), 0) } : new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitX * -1, Vec3.UnitY * -1 };
                foreach (Vec3 way in ways)
                {
                    double far = h.Lines.Max(l => Math.Max(Vec3.Dot(l.A - h.At, way), Vec3.Dot(l.B - h.At, way))) + 0.08 + w.Params.Chassis.BodySize.X / 2;
                    Vec3 at = h.At + way * far;
                    if (!Enumerable.Range(-2, 5).All(k => Enumerable.Range(-2, 5).All(m => at.X + 0.13 * k is var x && at.Y + 0.13 * m is var y && site.Level.IsOpen(x, y) && site.Level.Terrain.TopAt(x, y) is < 0.03 or > 1.5))) continue;
                    site.World.FitRadio(w, new LinkParams { WallLossPerMetre = 0 }, new Rng(8), site.Level.Base);
                    w.Reset(new Vec2(at.X, at.Y), Math.Atan2(-way.Y, -way.X));
                    site.World.Run(0.5);
                    if (!w.Fallen && (w.Position - at) is var off && MathUtil.Hypot(off.X, off.Y) < 0.05) return (run, w, h, p, way);
                }
            }
        }
        throw new InvalidOperationException("no such trap");
    }

    /// <summary>To the next cut: on legs sideways too, on tracks round to it.</summary>
    private static void Approach(WalkerRobot w, WorkPiece p)
    {
        HandParams h = w.Params.Loadout.Arm!.Hand;
        (w.Input.Velocity, w.Input.TurnRate) = (new Vec2(0, 0), 0);
        if (p.Next(null, w.Hand?.Tip ?? w.Position) is not { } n) return;
        // (a hand that gets at it from here needs nobody to move)
        Vec3 d = Mat3.FromQuat(w.Attitude).TransposeMultiply(n.At - w.Position) - LeftBelow.Sim.Looks.ArmModel.Mount(w.Params);
        double far = MathUtil.Hypot(d.X, d.Y), off = Math.Atan2(d.Y, d.X), up = d.Z - h.Rise, most = h.Fingers + Math.Sqrt(Math.Max(0, 0.85 * h.Wrist * h.Wrist - up * up));
        if (far > h.Least + 0.02 && far < most && Math.Abs(off) < 0.8 * h.Side) return;
        w.Input.Velocity = new Vec2(far >= most && Math.Abs(off) < 0.6 ? 0.10 : far <= h.Least + 0.02 ? -0.08 : 0, 0);
        w.Input.TurnRate = Math.Abs(off) < 0.3 ? 0 : 0.4 * Math.Sign(off);
    }

    private double Cut(Expedition run, WalkerRobot w, WorkPiece p, double most)
    {
        World world = run.Team[0].Site.World;
        Assert.Equal("ARM: manual control", run.Lead(run.Team[0]));
        world.Run(1.8);
        var hand = new PractisedHand(w, p);
        double from = world.Time;
        for (double end = from + most; world.Time < end && !p.Finished && w.Hand is not null; world.Run(0.02))
        {
            hand.Step(world.Time);
            Approach(w, p);
            if (w.Fallen) o.WriteLine($"> fell at {world.Time - from:F1} s, {p.Count}, {hand.Doing}, unit {w.Position} yaw {w.Attitude.Yaw:F2}, last {string.Join(" ", world.Events.TakeLast(12).Select(e => e.Kind))}");
        }
        (w.Input.Velocity, w.Input.TurnRate) = (new Vec2(0, 0), 0);
        Assert.True(p.Finished, $"{p.Kind} {p.Count} after {world.Time - from:F0} s, {w.ArmReport}: {hand.Doing}, next {p.Next(null, w.Hand?.Tip)?.At}, tip {w.Hand?.Tip}, unit {w.Position} {w.Attitude.Yaw:F2}, tool {w.Hand?.Tool}, fallen {w.Fallen}");
        return world.Time - from;
    }

    [Theory]
    [InlineData(HazardKind.Rebar, "saw")]
    [InlineData(HazardKind.Lianas, "saw")]
    [InlineData(HazardKind.Lianas, "rig")]
    public void A_trap_is_cut_out_of_the_way_by_hand(HazardKind kind, string arm)
    {
        var (run, w, trap, p, way) = At(kind, arm == "saw" ? UnitKind.Heavy : UnitKind.Tracks, arm, learner: true);
        Site site = run.Team[0].Site;
        Terrain t = site.Level.Terrain;
        bool bars = kind == HazardKind.Rebar;
        Assert.Equal(trap.Lines.Count * (bars ? 2 : 1), p.Joints.Count);
        // it is in the way all over
        (double Low, double High) Highest() => (t.Prims.Where(Its).Min(q => q.Bounds.Z0), t.Prims.Where(Its).Max(q => q.Bounds.Z1));
        bool Its(Prim q) => q.Kind == (bars ? "rebar" : "liana") && q.Bounds.Z1 > -1 && MathUtil.Hypot(q.Center.X - trap.At.X, q.Center.Y - trap.At.Y) < 1.6;
        Assert.True(Highest().High > (bars ? 0.05 : 2));
        Assert.False(site.World.Hazards!.Spent(trap));
        double took = Cut(run, w, p, 90);
        site.World.Run(1);
        o.WriteLine($"> {trap.Lines.Count} {p.Name}, {p.Joints.Count} cuts: {took:F0} s by hand, by itself {p.AutoTime:F0} s; {w.ArmReport}");
        Assert.True(site.World.Hazards.Spent(trap));
        Assert.Equal(1, run.Practised[p.Kind]);
        // all of it lies on the floor, but for stumps no longer than a finger at the wall
        foreach (Prim q in t.Prims.Where(Its))
            Assert.True(q.Bounds.Z1 < t.Height(q.Center.X, q.Center.Y) + (q.Type == PrimType.Chunk ? 0.14 : 0.09) || bars && q.HalfLength < 0.03 && trap.Lines.Any(l => (l.A - q.Center).Length < 0.04), $"{q.Kind} {q.Type} at {q.Center}, {2 * q.HalfLength:F2} m");
        double before = trap.Lines.Sum(l => (l.B - l.A).Length), now = t.Prims.Where(q => Its(q) && q.Type == PrimType.Cylinder && !(q.Radius < 0.0021)).Sum(q => 2 * q.HalfLength);
        Assert.InRange(now, before - 0.02 * trap.Lines.Count, before + 0.02 * trap.Lines.Count); // (nothing got lost)
        // it is the same after loading
        Expedition again = Expedition.Resume(RunState.Parse(run.Save().Write())!, UnitKind.All, out _)!;
        WorkPiece same = again.Team[0].Site.World.Works.Single(x => x.Key == p.Key);
        Assert.True(same.Finished);
        Assert.True(again.Team[0].Site.World.Hazards!.Spent(again.Team[0].Site.Level.Hazards.Concat(again.Team[0].Site.Level.Planted).ElementAt(int.Parse(p.Key[5..]))));
        Assert.Equal(Highest().High, again.Team[0].Site.Level.Terrain.Prims.Where(Its).Max(q => q.Bounds.Z1), 2);
    }

    [Fact]
    public void A_bar_goes_in_the_middle_first_and_then_at_the_wall()
    {
        var (run, w, trap, p, _) = At(HazardKind.Rebar, UnitKind.Heavy, "saw");
        Terrain t = run.Team[0].Site.Level.Terrain;
        for (int i = 0; i < p.Joints.Count; i += 2)
        {
            Assert.True(p.Ready(p.Joints[i]));
            Assert.False(p.Ready(p.Joints[i + 1]));
        }
        var (root, end) = trap.Lines[0];
        bool There(double u) => t.RayAll(root + (end - root) * u + new Vec3(0, 0, 0.03), new Vec3(0, 0, -1), 0.06, null) is { } hit && Math.Abs(hit.T - 0.024) < 0.006;
        Assert.True(There(0.9) && There(0.2));
        double[] did = p.Keep();
        did[0] = 1;
        p.Recall(did);
        run.Team[0].Site.World.Run(1.2);
        Assert.False(There(0.9));
        Assert.True(There(0.2));
        Assert.True(p.Ready(p.Joints[1]));
        did[1] = 1;
        p.Recall(did);
        run.Team[0].Site.World.Run(1.2);
        Assert.False(There(0.2));
        Assert.False(p.Finished);
    }

    /// <summary>What it has learnt the arm does by itself, as far as it reaches.</summary>
    [Theory]
    [InlineData(HazardKind.Rebar, "saw")]
    [InlineData(HazardKind.Lianas, "rig")]
    public void The_arm_cuts_a_trap_by_itself_too(HazardKind kind, string arm)
    {
        var (run, w, _, p, way) = At(kind, arm == "saw" ? UnitKind.Heavy : UnitKind.Tracks, arm);
        World world = run.Team[0].Site.World;
        for (int turn = 0; turn < 8 && !p.Finished; turn++)
        {
            if (world.ArmOptions(w).Find(a => a.Task == ArmTask.Clear) is { } job)
            {
                Assert.StartsWith("ARM: cutting ", world.UseArm(w, job));
                world.Run(w.ArmJob!.Done - world.Time + 0.1);
                o.WriteLine($"> {w.ArmReport}");
            }
            for (int i = 0; i < 40 && !p.Finished; i++) { Approach(w, p); world.Run(0.05); }
            (w.Input.Velocity, w.Input.TurnRate) = (new Vec2(0, 0), 0);
            world.Run(0.6);
        }
        Assert.True(p.Finished, $"{p.Count} {w.ArmReport}");
    }
}
