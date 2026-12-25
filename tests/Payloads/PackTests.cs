using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Payloads;

/// <summary>A unit takes along what it likes, up to what it carries, and still walks with it.</summary>
public class PackTests
{
    private readonly ITestOutputHelper _out;
    public PackTests(ITestOutputHelper output) => _out = output;

    public static IEnumerable<object[]> Units => UnitKind.All.Where(u => u.Walker).Select(u => new object[] { u.Name });

    private static Pack Everything => PackItem.All.Aggregate(Pack.Empty, (p, i) => p.With(i, i.Most));
    private static double Added(WalkerParams p, WalkerParams unit) => p.Chassis.BodyMass - unit.Chassis.BodyMass;

    [Theory]
    [MemberData(nameof(Units))]
    public void A_unit_takes_what_it_can_and_still_moves(string name)
    {
        WalkerParams unit = UnitKind.All.First(u => u.Name == name).Design!;
        double bare = 0;
        // nothing, then as much as it carries, taken from the light end of the list and from the heavy one
        Pack heavy = PackItem.All.Reverse().Aggregate(Pack.Empty, (p, i) => { while (p.CanAdd(unit, i)) p = p.With(i, p.Count(i) + 1); return p; });
        foreach (Pack pack in new[] { Pack.Empty, Everything.For(unit), heavy })
        {
            WalkerParams p = pack.On(unit);
            Assert.InRange(Added(p, unit), -1e-9, unit.Chassis.Payload + 1e-6);
            Assert.Equal(pack.MassOn(unit), Added(p, unit), 6);
            var t = new Terrain(20, 0.05);
            t.BuildGrid();
            var w = new World(t);
            WalkerRobot u = w.AddWalker(p, new Rng(3), new Vec2(0, 0), 0);
            w.Run(1);
            u.Input.Velocity = new Vec2(p.Chassis.TopSpeed, 0);
            bool fell = false;
            for (int i = 0; i < 40; i++) { w.Run(0.1); fell |= u.Fallen; }
            if (pack.IsEmpty) bare = u.Position.X;
            _out.WriteLine($"> {name} [{pack}]: +{Added(p, unit) * 1000:F0} of {unit.Chassis.Payload * 1000:F0} g: {u.Position.X:F2} m, fell {fell}");
            Assert.False(fell);
            Assert.True(u.Position.X > 0.85 * u.Pace * bare, "the load stops it"); // (slower by as much as it says, no more)
        }
    }

    [Theory]
    [MemberData(nameof(Units))]
    public void Each_item_alone_gets_onto_the_unit_or_is_refused(string name)
    {
        WalkerParams unit = UnitKind.All.First(u => u.Name == name).Design!;
        foreach (PackItem i in PackItem.All)
        {
            Pack one = Pack.Empty.With(i, 1);
            WalkerParams p = one.On(unit);
            bool taken = Pack.Empty.CanAdd(unit, i);
            Assert.Equal(taken && i.MassOn(unit) > 0, Added(p, unit) > 1e-9);
            Assert.Equal(taken ? one : Pack.Empty, one.For(unit));
        }
    }

    [Fact]
    public void A_pack_keeps_to_its_limits_and_reads_what_it_writes()
    {
        Pack p = Pack.Of("arm", "charge:99", "nonsense", "decoy:2", "shotgun");
        Assert.Equal(PackItem.Find("charge")!.Most, p.Count("charge"));
        Assert.Equal(p, Pack.Of(p.ToString().Split(',')));
        Assert.Equal(0, p.With(PackItem.Find("autoloader")!, 1).Count("shotgun")); // one gun
        Assert.Equal(0, p.With(PackItem.Find("arm")!, 0).Count("arm"));
        Assert.Equal(1, p.Count("arm")); // the first one did not change
    }

    /// <summary>Patrik: nothing stopped one from going in like Rambo.</summary>
    [Fact]
    public void No_unit_takes_tools_and_most_weapons()
    {
        Pack rambo = Pack.Of("arm", "charge", "utility", "launcher", "autoloader", "turret");
        foreach (UnitKind u in UnitKind.All)
        {
            if (u.Design is not { } d) continue;
            Pack got = rambo.For(d);
            _out.WriteLine($"> {u.Name}: [{got}] {got.MassOn(d):F2} of {d.Chassis.Payload:F2} kg, speed {100 * WalkerRobot.PaceWith(got.MassOn(d) / d.Chassis.Payload):F0} %");
            Assert.False(got.Count("launcher") + got.Count("turret") + got.Count("autoloader") > 1 && got.Count("arm") + got.Count("utility") + got.Count("charge") > 1);
        }
        // but each of its uses is within a big one's reach
        foreach (string job in new[] { "arm,utility,launcher", "arm,turret", "arm,charge:2,utility", "launcher,autoloader" })
            Assert.Equal(Pack.Of(job.Split(',')), Pack.Of(job.Split(',')).For(UnitKind.Heavy.Design!));
    }

    [Fact]
    public void A_load_makes_it_slower_and_hungrier()
    {
        (double Way, double Watt) Go(Pack p)
        {
            var t = new Terrain(20, 0.05);
            t.BuildGrid();
            var w = new World(t);
            WalkerRobot u = w.AddWalker(p.On(UnitKind.Tracks.Design!), new Rng(3), new Vec2(-4, 0), 0);
            w.Run(1);
            u.Input.Velocity = new Vec2(u.Params.Chassis.TopSpeed, 0);
            w.Run(5);
            return (u.Position.X + 4, u.Power.Total);
        }
        var bare = Go(Pack.Empty);
        var full = Go(Pack.Of("arm", "turret"));
        _out.WriteLine($"> bare {bare.Way:F2} m, {bare.Watt:F1} W; loaded {full.Way:F2} m, {full.Watt:F1} W");
        Assert.InRange(full.Way / bare.Way, 0.6, 0.8);
        Assert.True(full.Watt / full.Way > 1.3 * bare.Watt / bare.Way, "a metre costs it no more");
    }

    [Fact]
    public void Units_without_a_camera_can_take_one()
    {
        WalkerParams rover = UnitKind.Rover.Design!, walker = UnitKind.Quadruped.Design!;
        Assert.False(Pack.Empty.On(rover).HasCamera);
        Assert.True(Pack.Of("camera").On(rover).HasCamera);
        Assert.False(PackItem.Find("camera")!.Fits(walker));
        foreach (bool with in new[] { false, true })
        {
            var x = new Expedition(PlaySetup.Default(7) with { Unit = UnitKind.Rover, Pack = with ? Pack.Of("camera") : Pack.Empty });
            x.Team[0].Site.World.Run(0.5);
            Assert.Equal(with, x.Team[0].Robot.Camera is not null);
            Assert.Equal(with, x.Team[0].Robot.Modules.Camera is not null);
        }
    }

    /// <summary>Patrik: the hopper and the walker saw without a camera to choose. What a unit comes with is a key like the rest: on, for no
    /// extra load, until it is taken off.</summary>
    [Fact]
    public void What_a_unit_comes_with_can_stay_at_home()
    {
        PackItem camera = PackItem.Find("camera")!, laser = PackItem.Find("laser")!, gun = PackItem.Find("shotgun")!;
        foreach (UnitKind u in UnitKind.All)
            foreach (bool bare in new[] { false, true })
            {
                Rack d = u.RackOf(bare);
                Assert.True(camera.Fitted(d) ^ camera.Fits(d), u.Name); // always one of them: there is a key for it
                Assert.Equal(d.Camera, Pack.Empty.Wears(d, camera));
                Pack off = Pack.Empty.Remove(d, camera), on = off.Add(d, camera);
                foreach (var (p, has) in new[] { (off, false), (on, true) })
                {
                    PlaySetup s = PlaySetup.Default(7) with { Bare = bare, Unit = u, Pack = p };
                    Assert.Equal(has, s.CameraOn(s.Team[0]));
                    if (bare || u != UnitKind.Hopper && u != UnitKind.Quadruped && u != UnitKind.Scout) continue; // (a bunker takes a second)
                    IRobot r = new Expedition(s).Team[0].Robot;
                    Assert.Equal((has, has), (r.Camera is not null, r.Modules.Camera is not null));
                }
                if (camera.Fitted(d)) Assert.Equal(0, on.MassOn(d));
            }
        Rack quick = new HopperParams();
        Pack blind = Pack.Empty.Remove(quick, camera);
        Assert.False(blind.Wears(quick, laser)); // the camera reads it
        Assert.False(blind.On(new HopperParams()).HasLaser);
        Assert.Equal((0.0, false), (blind.On(new HopperParams()).PowerCameraIdle, blind.On(new HopperParams()).FpvOn));
        // a gun of its own: off, or in the hands of the depot while another one is on
        WalkerParams walker = UnitKind.Quadruped.Design!;
        Assert.Null(Pack.Of("-shotgun").On(walker).Shotgun);
        WalkerParams heavy = UnitKind.Heavy.Design!; // (the walker cannot carry the big one)
        Assert.Equal(5, Pack.Of("-shotgun", "autoloader").On(heavy).Shotgun!.Shells);
        Assert.False(Pack.Of("autoloader").Wears(heavy, gun));
        Assert.Equal(1, Pack.Of("autoloader").Add(heavy, gun).On(heavy).Shotgun!.Shells);
        Assert.True(Pack.Of("-strobe").On(walker).Electronics.StrobeRange == 0 && Pack.Empty.On(walker).Electronics.StrobeRange > 0);
        // everything off, as the key for it says
        WalkerParams naked = Pack.Bare(walker).On(walker);
        Assert.Equal((false, 0.0, true), (naked.HasCamera, naked.Electronics.StrobeRange, naked.Shotgun is null));
    }

    [Fact]
    public void What_stays_at_home_is_written_down()
    {
        Pack p = Pack.Of("microphone", "-camera", "decoy:2");
        Assert.Equal("decoy:2,microphone,-camera", p.ToString());
        Assert.Equal(p, Pack.Of(p.ToString().Split(',')));
        Assert.NotEqual(p, Pack.Of("microphone", "decoy:2"));
        Assert.Equal(p, p.For(UnitKind.Quadruped.Design!));
        Assert.Equal(Pack.Of("microphone", "decoy:2"), p.For(UnitKind.Rover.Design!)); // that one has none to leave
        var c = new Career { Units = new[] { new Owned("Walker") { Pack = p } } };
        Assert.Equal(p, Career.Read(c.Write())!.Units[0].Pack);
        // a career from before this: the walker keeps its camera
        string old = c.Write().Replace("\"out\"", "\"nothing\"", System.StringComparison.Ordinal);
        Assert.NotEqual(c.Write(), old);
        Assert.True(Career.Read(old)!.Units[0].Pack!.Wears(UnitKind.Quadruped.RackOf(true), PackItem.Find("camera")!));
    }

    /// <summary>Patrik: a unit without microphones must not send any sound.</summary>
    [Fact]
    public void Only_microphones_that_are_on_hear()
    {
        foreach (UnitKind u in new[] { UnitKind.Hopper, UnitKind.Rover })
            foreach (bool with in new[] { false, true })
            {
                IRobot r = new Expedition(PlaySetup.Default(7) with { Unit = u, Pack = with ? Pack.Of("microphone") : Pack.Empty }).Team[0].Robot;
                Instruments? Of() => r is WalkerRobot w ? w.Instruments : ((Hopper)r).Instruments;
                Assert.Equal(with, Of() is { Hears: true });
                if (!with) continue;
                ModuleSettings m = r.Modules;
                r.Configure(m with { Microphone = m.Microphone! with { On = false } });
                Assert.False(Of()!.Hears);
            }
    }

    [Fact]
    public void The_scout_takes_ears_only()
    {
        WalkerParams scout = UnitKind.Scout.Design!;
        Loadout l = Pack.Of("microphone", "decoy", "arm", "turret").On(scout).Loadout;
        Assert.True(l.Has(InstrumentKind.Microphone));
        Assert.Equal(0, l.Decoys);
        Assert.Null(l.Arm);
        Assert.Null(l.Turret);
    }

    /// <summary>Patrik: the hopper starts with nothing on it and carries up to 30 g.</summary>
    [Fact]
    public void A_bare_hopper_has_its_dtof_and_carries_thirty_grams()
    {
        Rack bare = HopperParams.Bare;
        Assert.Equal(0.030, bare.Payload);
        Pack all = Pack.Of("camera", "laser", "strobe");
        Assert.Equal(all, all.For(bare)); // the three together
        Assert.Equal(Pack.Of("camera", "relay"), Pack.Of("camera", "relay").For(bare));
        Assert.Equal(Pack.Of("relay:2"), Pack.Of("relay:5").For(bare)); // two and nothing else
        Assert.True(Pack.Of("laser").For(bare).IsEmpty); // the camera reads it
        foreach (string no in new[] { "arm", "shotgun", "fibre", "turret", "decoy" }) Assert.True(Pack.Of(no).For(bare).IsEmpty, no);
        foreach (bool with in new[] { false, true })
        {
            PlaySetup s = PlaySetup.Default(7) with { Bare = true, Unit = UnitKind.Hopper, Pack = with ? Pack.Of("camera", "relay") : Pack.Empty };
            var x = new Expedition(s);
            var h = (Hopper)x.Team[0].Robot;
            Assert.Equal((with, false), (h.Camera is not null, h.Laser is not null));
            Assert.Equal(with ? 1 : 0, h.Radio!.RelaysLeft);
            Assert.False(x.Team[0].Site.World.FireStrobe(h));
            Assert.NotNull(h.Tof);
        }
        // a quick run has it as it is drawn
        var quick = (Hopper)new Expedition(PlaySetup.Default(7)).Team[0].Robot;
        Assert.True(quick.Camera is not null && quick.Laser is not null && quick.Radio!.RelaysLeft == 4);
    }

    [Fact]
    public void What_a_hopper_drops_it_does_not_lift_any_more()
    {
        var x = new Expedition(PlaySetup.Default(7) with { Bare = true, Return = true, Unit = UnitKind.Hopper, Pack = Pack.Of("relay:2") });
        TeamUnit u = x.Team[0];
        var h = (Hopper)u.Robot;
        double Mass() { u.Site.World.Run(0.2); return h.Params.BodyMass; }
        double full = Mass(), bare = new HopperParams().BodyMass;
        Assert.Equal(bare + 0.030, full, 9);
        Assert.True(u.Link.DropRelay(h.Position));
        Assert.Equal(bare + 0.015, Mass(), 9);
        Assert.True(u.Link.DropRelay(h.Position));
        Assert.Equal(bare, Mass(), 9);
        Assert.False(u.Link.DropRelay(h.Position));
        // new ones at the entry, and those it dropped still stand
        Assert.Contains("2 relays restocked", x.Use(u));
        Assert.Equal((2, 2), (u.Link.RelaysLeft, u.Link.Relays.Count));
        Assert.Equal(full, Mass(), 9);
        Expedition y = Expedition.Resume(RunState.Parse(x.Save().Write())!, UnitKind.All, out _)!;
        Assert.Equal((2, 2), (y.Team[0].Link.RelaysLeft, y.Team[0].Link.Relays.Count));
    }

    /// <summary>Not only where a floor has to be cleared, and relays for a unit with a rack too.</summary>
    [Fact]
    public void Everything_used_up_is_there_again_at_the_entry_on_every_job()
    {
        var x = new Expedition(PlaySetup.Default(7) with { Return = true, Kind = LeftBelow.Sim.Missions.JobKind.Cabinet, Unit = UnitKind.Tracks, Pack = Pack.Of("mine", "decoy") });
        TeamUnit u = x.Team[0];
        var r = (WalkerRobot)u.Robot;
        World w = u.Site.World;
        w.Run(0.3);
        int mines = r.MinesLeft, decoys = r.DecoysLeft, relays = u.Link.RelaysLeft;
        Assert.True(mines > 0 && decoys > 0 && relays > 0);
        Assert.True(w.SetClaymore(r) && w.DropDecoy(r) && u.Link.DropRelay(r.Position));
        string said = x.Use(u);
        Assert.Contains("ammunition restocked", said);
        Assert.Contains("1 relay restocked", said);
        Assert.Equal((mines, decoys, relays), (r.MinesLeft, r.DecoysLeft, u.Link.RelaysLeft));
        // nothing was missing: it does not say so
        w.Run(6);
        Assert.DoesNotContain("restocked", x.Use(u));
    }

    [Fact]
    public void A_loaded_hopper_still_hops_and_its_instruments_are_heard()
    {
        double Way(Pack pack, out int seen, out int hops)
        {
            var t = new Terrain(24, 0.05);
            t.BuildGrid();
            var w = new World(t);
            Hopper h = w.AddHopper(pack.On(HopperParams.Bare) with { AssistFacesTarget = true }, new Rng(3), new Vec2(0, 0), tofRng: new Rng(4), instrumentRng: new Rng(5));
            LeftBelow.Sim.Radio.RadioLink link = w.FitRadio(h, new LeftBelow.Sim.Radio.LinkParams(), new Rng(6), new Vec2(0, 0));
            int n = 0;
            link.Delivered = (p, _) => { if (p is LeftBelow.Sim.Protocol.InstrumentPacket { Magnetic: not null } or LeftBelow.Sim.Protocol.InstrumentPacket { Gas: not null }) n++; };
            w.Run(1);
            h.Input.StickWorld = new Vec2(0.8, 0);
            w.Run(12);
            (seen, hops) = (n, h.Hops);
            Assert.False(h.Fallen);
            return MathUtil.Hypot(h.Position.X, h.Position.Y);
        }
        double bare = Way(Pack.Empty, out int none, out int a), full = Way(Pack.Of("environment", "magnetometer", "microphone", "strobe"), out int some, out int b);
        _out.WriteLine($"> bare {bare:F2} m in {a} hops, with 30 g {full:F2} m in {b} hops, {some} readings");
        Assert.Equal(0, none);
        Assert.True(some > 20);
        Assert.InRange(full / bare, 0.5, 1.02);
    }
}
