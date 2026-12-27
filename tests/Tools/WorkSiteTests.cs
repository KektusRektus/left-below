using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Base;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Radio;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Work;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Tools;

/// <summary>What the arms do in a bunker: papers, letters, doors without current, walls, and what a unit may carry.</summary>
public class WorkSiteTests(ITestOutputHelper o)
{
    private static PlaySetup Calm(int seed) => PlaySetup.Default(seed) with { Hazards = HazardLevel.None, Difficulty = Difficulty.Empty, Fauna = Fauna.Stalkers, Unrest = false, Haunted = false, Falls = false };

    /// <summary>Puts the first unit before a piece, square to it.</summary>
    private static WalkerRobot Stand(Expedition run, WorkPiece p, double front)
    {
        TeamUnit u = run.Team[0];
        var w = (WalkerRobot)u.Robot;
        Vec3 out_ = p.Turn * Vec3.UnitY;
        out_ = (out_ with { Z = 0 }).Normalized();
        Vec3 at = p.At + out_ * (front + w.Params.Chassis.BodySize.X / 2);
        w.Reset(new Vec2(at.X, at.Y), Math.Atan2(-out_.Y, -out_.X));
        u.Site.World.Run(0.4);
        return w;
    }

    private static void Near(Expedition run) =>
        run.Team[0].Site.World.FitRadio((WalkerRobot)run.Team[0].Robot, new LinkParams { WallLossPerMetre = 0 }, new Rng(8), run.Team[0].Site.Level.Base);

    private static void Work(Expedition run, WorkPiece p, double most)
    {
        TeamUnit u = run.Team[0];
        World world = u.Site.World;
        Near(run); // (it was put there, with no relay on the way)
        Assert.Equal("ARM: manual control", run.Lead(u));
        world.Run(1.8);
        var hand = new PractisedHand((WalkerRobot)u.Robot, p);
        for (double end = world.Time + most; world.Time < end && !p.Finished; world.Run(0.02)) hand.Step(world.Time);
        var r = (WalkerRobot)u.Robot;
        Assert.True(p.Finished, $"{p.Kind} {p.Count}: {hand.Doing}, {r.ArmReport}, next {p.Next()?.What}, body {p.Local(r.Position)}, tip {(r.Hand is { } h ? p.Local(h.Tip) : null)}, stretch {r.Hand?.Stretch:F2}, tilt {Mat3.FromQuat(r.Attitude) * Vec3.UnitZ}");
    }

    [Fact]
    public void A_folder_out_of_the_drawer_is_read_and_stays_read()
    {
        var run = new Expedition(Calm(4).With(new[] { new Crew(UnitKind.Tracks, Pack.Of("arm")) }) with { Kind = JobKind.Power, Return = true, Before = new PlaceState(0) });
        Site site = run.At(0);
        WorkPiece cabinet = site.World.Works.Single(w => w.Kind == "cabinet");
        Stand(run, cabinet, 0.2 + 0.30);
        Assert.Equal("filing cabinet", run.WorkBy(run.Team[0]));
        Work(run, cabinet, 25);
        Assert.True(site.PapersRead);
        Assert.False(run.CanRead(run.Team[0]));
    }

    [Fact]
    public void A_letter_in_the_hand_is_a_letter_read()
    {
        // (whoever has one on them lies as they fell: some can be got at from in front)
        int tried = 0, read = 0;
        for (int seed = 3; seed < 12 && read == 0; seed++)
        {
            PlaySetup setup = Calm(seed).With(new[] { new Crew(UnitKind.Tracks, Pack.Of("arm")) }) with { Notes = new[] { "war-1-1", "ai-2-1" } };
            var run = new Expedition(setup);
            Site site = run.Team[0].Site;
            foreach (LaidNote n in site.Notes.Where(n => n.On is not null))
            {
                WorkPiece p = site.World.Works.Where(w => w.Kind == "letter").OrderBy(w => (w.At - n.At).Length).First();
                var w = (WalkerRobot)run.Team[0].Robot;
                Vec3 out_ = ((p.Turn * Vec3.UnitY) with { Z = 0 }).Normalized();
                foreach (double turn in new[] { 0, 0.6, -0.6, 1.2, -1.2, Math.PI })
                {
                    Vec3 way = Mat3.FromYawPitchRoll(turn, 0, 0) * out_;
                    var at = new Vec2(p.At.X + way.X * 0.34, p.At.Y + way.Y * 0.34);
                    if ((site.Level.NearestWalked(at) - at).Length > 0.06) continue;
                    tried++;
                    site.World.Place(w, at, Math.Atan2(-way.Y, -way.X));
                    site.World.Run(0.5);
                    Near(run);
                    if (w.Fallen || run.Lead(run.Team[0]) != "ARM: manual control") continue;
                    site.World.Run(1.6);
                    var hand = new PractisedHand(w, p);
                    for (double end = site.World.Time + 7; site.World.Time < end && !n.Read; site.World.Run(0.02)) hand.Step(site.World.Time);
                    if (n.Read) { read++; Assert.False(n.On!.Keeps); break; }
                    run.Lead(run.Team[0]);
                    site.World.Run(1.2);
                }
                if (read > 0) break;
            }
        }
        o.WriteLine($"> {tried} tries, {read} read");
        Assert.True(read > 0);
    }

    [Fact]
    public void A_door_without_current_opens_when_its_circuit_is_put_right()
    {
        for (int seed = 1; seed < 40; seed++)
        {
            PlaySetup setup = Calm(seed).With(new[] { new Crew(UnitKind.Tracks, Pack.Of("arm")) }) with { Doors = 3 };
            var run = new Expedition(setup);
            Site site = run.Team[0].Site;
            if (site.World.Works.FirstOrDefault(w => w.Kind == "circuit") is not { } p) continue;
            Door d = site.Level.Doors[p.Of];
            Assert.Equal(DoorLock.Powered, d.Lock);
            WalkerRobot w = Stand(run, p, 0.055 + 0.13);
            Assert.Equal(Door.Shut, site.World.Doors[p.Of].State);
            Work(run, p, 25);
            Assert.Contains("Door opening", w.ArmReport);
            site.World.Run(3);
            Assert.Equal(Door.Open, site.World.Doors[p.Of].State);
            o.WriteLine($"> seed {seed}: door {p.Of} open");
            // shut again, it opens like any other: it has its current back
            w.Hand?.Leave();
            site.World.Run(3);
            var mid = new Vec2(d.At.X, d.At.Y);
            Vec2 along = d.AlongX ? new(1, 0) : new(0, 1);
            int side = Math.Sign((w.Position.X - mid.X) * along.X + (w.Position.Y - mid.Y) * along.Y);
            void Use(ArmTask t)
            {
                w.Reset(mid + along * (side * (t == ArmTask.CloseDoor ? 0.75 : 0.45)), Math.Atan2(-along.Y * side, -along.X * side));
                site.World.Run(0.4);
                string said = site.World.UseArm(w, site.World.ArmOptions(w).First(a => a.Task == t));
                Assert.StartsWith(t == ArmTask.CloseDoor ? "ARM: closing door" : "ARM: opening door", said);
                site.World.Run(5);
                w.Reset(mid + along * (side * 1.4), 0); // (a door does not shut on anybody)
                site.World.Run(3);
            }
            Use(ArmTask.CloseDoor);
            Assert.Equal(Door.Shut, site.World.Doors[p.Of].State);
            Use(ArmTask.OpenDoor);
            Assert.Equal(Door.Open, site.World.Doors[p.Of].State);
            return;
        }
        Assert.Fail("no circuit in 40 bunkers");
    }

    [Theory]
    [InlineData(0.3, true)]
    [InlineData(1.6, false)]
    public void A_charge_opens_a_bricked_up_doorway_at_once(double away, bool opens)
    {
        // (in the middle of a room of a bunker without anything in the way)
        BunkerLevel level = BunkerGenerator.Generate(5);
        var w = new World(level.Terrain);
        w.AddFixtures(level);
        Vec3 at = new(level.Spawn.X, level.Spawn.Y, 0);
        WorkPiece p = w.AddWork(WorkKinds.Wall(at, 0, 1));
        w.Run(0.1);
        Assert.True(level.Terrain.SolidAt(at + new Vec3(0, 0, 0.3)));
        w.Blast(at + new Vec3(0, WorkKinds.WallThick / 2 + away, 0.2), World.BreachSize);
        w.Run(0.2);
        Assert.Equal(opens, p.Finished);
        Assert.Equal(!opens, level.Terrain.SolidAt(at + new Vec3(0, 0, 0.3)));
    }

    [Fact]
    public void The_wall_scanner_knows_a_weak_wall_from_a_thick_one()
    {
        var t = new Terrain(20, 0.05);
        t.BuildGrid();
        t.AddBox(new Vec3(5, 0, 1), new Vec3(0.3, 3, 2), Materials.Concrete, "wall");
        var w = new World(t);
        w.AddWork(WorkKinds.Wall(new Vec3(-5, 0, 0), Math.PI / 2, 1));
        WalkerRobot u = w.AddWalker(Pack.Of("wallradar").On(UnitKind.Tracks.Design!), new Rng(3), new Vec2(0, 0), 0);
        w.FitRadio(u, new LinkParams(), new Rng(8), new Vec2(0, 1));
        WallReading Look(Vec2 at, double yaw)
        {
            u.Reset(at, yaw);
            w.Run(0.8);
            WallReading? last = null;
            u.Radio!.Delivered = (k, _) => { if (k is InstrumentPacket { Wall: { } r }) last = r; };
            w.Run(0.8);
            return last!.Value;
        }
        WallReading thick = Look(new Vec2(4.3, 0), 0), nothing = Look(new Vec2(0, 0), 0);
        WallReading thin = Look(new Vec2(-5 + 0.55, 0), Math.PI);
        o.WriteLine($"> thick {thick}\n> nothing {nothing}\n> weak {thin}");
        Assert.InRange(thick.Thick!.Value, 0.26, 0.34);
        Assert.Equal(-1, thick.Bars);
        Assert.True(double.IsPositiveInfinity(nothing.Distance));
        Assert.InRange(thin.Thick!.Value, 0.09, 0.15);
        Assert.Equal(4, thin.Bars);
        Assert.True(thin.Hollow);
    }

    [Fact]
    public void Only_the_strong_ones_carry_the_strong_arms_and_only_one_of_them()
    {
        PackItem rig = PackItem.Find("rig")!, saw = PackItem.Find("saw")!, arm = PackItem.Find("arm")!;
        Assert.Equal(new[] { "Heavy", "Hexapod", "Tracks" }, UnitKind.All.Where(u => !u.AsBuilt && rig.Fits(u.RackOf(true))).Select(u => u.Name).OrderBy(x => x));
        Assert.Equal(new[] { "Heavy", "Tracks" }, UnitKind.All.Where(u => !u.AsBuilt && saw.Fits(u.RackOf(true))).Select(u => u.Name).OrderBy(x => x));
        Rack heavy = UnitKind.Heavy.RackOf(true);
        Pack p = Pack.Empty.Add(heavy, arm);
        Assert.Equal(1, p.Count("arm"));
        p = p.Add(heavy, rig);
        Assert.Equal((0, 1), (p.Count("arm"), p.Count("rig")));
        p = p.Add(heavy, saw);
        Assert.Equal((0, 1), (p.Count("rig"), p.Count("saw")));
    }
}
