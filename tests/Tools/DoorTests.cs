using System;
using System.Collections.Generic;
using System.Linq;
using Saltopto.Base;
using Saltopto.Base.Mapping;
using Saltopto.Sim;
using Saltopto.Sim.Hazards;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Radio;
using Saltopto.Sim.Robots.Locomotion;
using Saltopto.Sim.Robots.Payloads;
using Saltopto.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace Saltopto.Tests.Tools;

/// <summary>Doors, the manipulator, breaching charges and finds.</summary>
public class DoorTests
{
    private readonly ITestOutputHelper _out;
    public DoorTests(ITestOutputHelper output) => _out = output;

    private static BunkerOptions Full => new(Pits: 1, Hazards: 5) { Dressing = 1, Doors = 5, Salvage = 12 };

    private static bool[] Reached(BunkerLevel l) => HazardPlanner.Rooms(l.Open, l.OpenN, l.OpenCell, l.Terrain.Origin, l.Rooms, l.Rooms[l.StartRoom]);

    [Fact]
    public void Doors_and_finds_are_the_same_for_a_seed_and_only_sealed_rooms_are_cut_off()
    {
        var locks = new SortedDictionary<DoorLock, int>();
        int doors = 0, sealedRooms = 0, finds = 0;
        double worth = 0, most = 0;
        for (int seed = 1; seed <= 12; seed++)
        {
            BunkerLevel a = BunkerGenerator.Generate(seed, Full), b = BunkerGenerator.Generate(seed, Full), plain = BunkerGenerator.Generate(seed, Full with { Doors = 0, Salvage = 0 });
            Assert.Equal(a.Doors.Select(d => (d.At, d.Lock)), b.Doors.Select(d => (d.At, d.Lock)));
            Assert.Equal(a.Salvage.Select(s => (s.Kind.Name, s.At)), b.Salvage.Select(s => (s.Kind.Name, s.At)));
            Assert.Equal(plain.Terrain.Prims.Select(p => p.Center), a.Terrain.Prims.Take(plain.Terrain.Prims.Count).Select(p => p.Center));
            bool[] now = Reached(a), before = Reached(plain);
            for (int i = 0; i < now.Length; i++) if (before[i] && !now[i]) Assert.True(a.Sealed[i], $"seed {seed}: room {i} is cut off and not marked");
            most = Math.Max(most, (double)a.Sealed.Count(s => s) / a.Rooms.Count);
            Assert.False(a.Sealed[a.StartRoom]);
            foreach (Door d in a.Doors) locks[d.Lock] = locks.GetValueOrDefault(d.Lock) + 1;
            doors += a.Doors.Count;
            sealedRooms += a.Sealed.Count(s => s);
            finds += a.Salvage.Count;
            worth += a.Salvage.Sum(s => s.Kind.Value);
        }
        _out.WriteLine($"> 12 bunkers: {doors} doors ({string.Join(", ", locks.Select(k => $"{k.Key} {k.Value}"))}), {sealedRooms} sealed rooms (at most {most:P0} of a bunker), {finds} finds worth {worth / 12:F0} each");
        Assert.True(doors >= 36);
        Assert.True(sealedRooms > 0);
        Assert.True(most <= 1.0 / 3);
        Assert.Equal(3, locks.Count);
    }

    /// <summary>A corridor along x, 1.4 m wide, with a door at x = 1.2.</summary>
    private static BunkerLevel Corridor(DoorLock how, IReadOnlyList<Hazard>? hazards = null, bool door = true, SalvageKind? find = null)
    {
        for (int seed = 1; seed < 200; seed++)
        {
            var t = new Terrain(12, 0.05);
            foreach (int s in new[] { -1, 1 }) t.AddBox(new Vec3(0, s * 0.875, 1.2), new Vec3(12, 0.25, 2.4), Materials.Concrete, "wall");
            var open = new bool[48 * 48];
            for (int j = 21; j <= 26; j++) for (int i = 0; i < 48; i++) open[j * 48 + i] = true;
            var rooms = new[] { new Room(0, 0, new Vec2(-4, 0), 1, 1.4, true), new Room(1, 0, new Vec2(4, 0), 1, 1.4, true) };
            var (doors, shut) = door ? DoorPlanner.Place(t, open, null, 48, 0.25, rooms, rooms[0], Array.Empty<Hazard>(), 1, seed) : (new List<Door>(), new bool[2]);
            if (door && (doors.Count == 0 || doors[0].Lock != how)) continue;
            var finds = new List<SalvageItem>();
            if (find is not null) finds.Add(new SalvageItem(find, new Vec3(0.7, 0, 0.025), t.AddGhost(new Vec3(0.7, 0, 0.025), find.Size, Mat3.Identity, find.Material, "salvage"), false));
            t.BuildGrid();
            return new BunkerLevel
            {
                Seed = 1, Terrain = t, Open = open, OpenN = 48, OpenCell = 0.25, Rooms = rooms, StartRoom = 0, Spawn = new Vec2(door ? doors[0].At.X - 0.45 : 0, 0), Base = new Vec2(-5, 0),
                Puddles = Array.Empty<Puddle>(), Labels = Array.Empty<LevelLabel>(), Hazards = hazards ?? Array.Empty<Hazard>(), Doors = doors, Sealed = shut, Salvage = finds,
            }.Keep();
        }
        throw new InvalidOperationException("no seed gives that door");
    }

    private static (World World, WalkerRobot Unit) Go(BunkerLevel level, Loadout load, ChassisParams? drive = null)
    {
        var w = new World(level.Terrain);
        WalkerRobot u = w.AddWalker(new WalkerParams { Drive = drive, Loadout = load }, new Rng(3), level.Spawn, 0, instrumentRng: new Rng(5));
        w.AddFixtures(level);
        w.AddHazards(level, new Rng(4));
        return (w, u);
    }

    [Theory]
    [InlineData(DoorLock.Shut, 6)]
    [InlineData(DoorLock.Rusted, 16)]
    public void The_arm_opens_a_door_and_the_unit_goes_through(DoorLock how, double seconds)
    {
        BunkerLevel level = Corridor(how);
        var (w, u) = Go(level, new Loadout { Arm = ArmParams.Utility }, RoverParams.Wheeled);
        w.Run(1);
        Door d = level.Doors[0];
        u.Input.Velocity = new Vec2(0.3, 0);
        w.Run(4);
        Assert.True(u.Position.X < d.At.X, "it went through a shut door");
        u.Input.Velocity = new Vec2(0, 0);
        w.Run(0.5);
        string said = w.UseArm(u);
        w.Run(seconds);
        _out.WriteLine($"> {how}: {said} | {u.ArmReport} state {w.Doors[0].State}");
        Assert.Equal(Door.Open, w.Doors[0].State);
        Assert.All(d.Cells, c => Assert.True(level.Open[c]));
        u.Input.Velocity = new Vec2(0.3, 0);
        w.Run(6);
        Assert.True(u.Position.X > d.At.X + 0.5, $"stuck at {u.Position.X - d.At.X:F2}");
        // a new run finds it shut
        level.Restore();
        Assert.All(d.Cells, c => Assert.False(level.Open[c]));
        Assert.True(level.Terrain.SolidAt(d.At + new Vec3(0, 0, 1)));
    }

    [Fact]
    public void Opening_and_closing_a_door_are_heard_as_two_different_things()
    {
        BunkerLevel level = Corridor(DoorLock.Shut);
        var (w, u) = Go(level, new Loadout { Arm = ArmParams.Utility }, RoverParams.Wheeled);
        w.Run(1);
        u.Input.Velocity = new Vec2(0.3, 0);
        w.Run(4);
        u.Input.Velocity = new Vec2(0, 0);
        w.Run(0.5);
        w.UseArm(u);
        w.Run(6);
        Assert.Equal(new[] { "door" }, w.Events.Where(e => e.Kind.StartsWith("door")).Select(e => e.Kind));
        string said = w.UseArm(u);
        w.Run(6);
        _out.WriteLine($"> {said} | {u.ArmReport}");
        Assert.DoesNotContain(w.Events, e => e.Kind == "door_shut"); // the unit still stands in its way
        u.Input.Velocity = new Vec2(-0.4, 0);
        w.Run(4);
        Assert.Equal(Door.Shut, w.Doors[0].State);
        Assert.Equal(new[] { "door", "door_shut" }, w.Events.Where(e => e.Kind.StartsWith("door")).Select(e => e.Kind));
    }

    [Fact]
    public void A_welded_door_takes_a_charge()
    {
        BunkerLevel level = Corridor(DoorLock.Welded);
        var (w, u) = Go(level, new Loadout { Arm = ArmParams.Utility, Charges = 1 }, RoverParams.Wheeled);
        w.Run(1);
        Assert.Contains("welded", w.UseArm(u));
        Assert.True(w.DropCharge(u));
        Assert.False(w.DropCharge(u));
        u.Input.Velocity = new Vec2(-0.45, 0);
        w.Run(7);
        Assert.Equal(Door.Shut, w.Doors[0].State);
        w.Run(2);
        _out.WriteLine($"> {string.Join(",", w.Events.Where(e => e.Kind != "beep").Select(e => e.Kind))} integrity {u.Integrity:F2} at {u.Position.X - level.Doors[0].At.X:F2}");
        Assert.Equal(Door.Blown, w.Doors[0].State);
        Assert.True(u.Integrity > 0.7, "backing off was not enough");
        Assert.False(level.Terrain.SolidAt(level.Doors[0].At + new Vec3(0, 0, 1)));
    }

    [Fact]
    public void A_find_is_seen_marked_and_carried()
    {
        SalvageKind kind = SalvageKind.All[0];
        BunkerLevel level = Corridor(DoorLock.Shut, door: false, find: kind);
        var (w, u) = Go(level, new Loadout { Arm = ArmParams.Salvage });
        var log = new BaseStation(new BaseStationParams(), new MapBounds(level.Terrain.Origin, level.Terrain.Size));
        w.FitRadio(u, new LinkParams(), new Rng(9), level.Base).Delivered = log.Receive;
        w.Run(1.5);
        Mark m = Assert.Single(log.Instruments.Marks);
        Assert.InRange(MathUtil.Hypot(m.Point.X - 0.7, m.Point.Y), 0, 0.1);
        if (w.ArmReach(u) is null) { u.Input.Velocity = new Vec2(0.15, 0); while (w.ArmReach(u) is null && w.Time < 8) w.Run(0.1); w.Run(0.6); u.Input.Velocity = new Vec2(0, 0); w.Run(0.5); }
        string said = w.UseArm(u);
        w.Run(4);
        _out.WriteLine($"> {said} | {u.ArmReport}");
        Assert.Equal(new[] { kind }, u.Basket);
        Assert.True(w.Taken(0));
        w.Run(1);
        Assert.Empty(log.Instruments.Marks);
    }

    [Fact]
    public void The_utility_arm_cuts_a_trip_wire_and_moving_off_lets_go()
    {
        var wire = new Hazard(HazardKind.Tripwire, new Vec3(0.45, 0.6, 0.09), new Vec3(0.45, -0.6, 0.09), 1.6, 1, Array.Empty<(Vec3, Vec3)>());
        var (w, u) = Go(Corridor(DoorLock.Shut, new[] { wire }, false), new Loadout { Arm = ArmParams.Utility });
        w.Run(1);
        Assert.Contains("wire", w.UseArm(u));
        u.Input.Velocity = new Vec2(-0.3, 0);
        w.Run(2);
        Assert.Null(u.ArmJob);
        Assert.Contains("lost hold", u.ArmReport);
        u.Input.Velocity = new Vec2(0.15, 0);
        while (w.ArmReach(u) is null && w.Time < 10) w.Run(0.1);
        u.Input.Velocity = new Vec2(0, 0);
        w.Run(0.3);
        w.UseArm(u);
        w.Run(5);
        u.Input.Velocity = new Vec2(0.3, 0);
        w.Run(4);
        Assert.DoesNotContain(w.Events, e => e.Kind == "blast");
        Assert.True(u.Position.X > 0.6);
    }
}
