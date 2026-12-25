using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Levels;

/// <summary>The dead: how they come to lie, where, and what happens when something comes against them.</summary>
public class RemainsTests
{
    private readonly ITestOutputHelper _out;
    public RemainsTests(ITestOutputHelper o) => _out = o;

    private static readonly RemainsLook Bones = new(false, Attire.Uniform, true, false, 1, 5);

    private static Terrain Flat()
    {
        var t = new Terrain(8, 0.05);
        Array.Fill(t.Heights, 0f);
        Array.Fill(t.Materials, (byte)Materials.ConcreteFloor);
        return t;
    }

    private static Vec3[] Sitting(double z, double lean = -0.1)
    {
        Vec3 ahead = new(1, 0.1, 0), down = new(0, 0, -1), arm = new(0.3, 0.2, -1);
        return Remains.Pose(1, new Vec3(0, 0, z), Mat3.FromYawPitchRoll(0.7, lean, 0.05), 0.1, ahead, ahead with { Y = -0.1 }, down, down, arm, arm, ahead, ahead);
    }

    /// <summary>A level with one of them on the floor.</summary>
    private static BunkerLevel Lying(double x)
    {
        Terrain t = Flat();
        t.BuildGrid();
        var r = new Remains(Bones, Remains.Pose(1, new Vec3(x, 0, 0.2), Mat3.FromYawPitchRoll(Math.PI / 2, 0, 0) * new Mat3(0, 0, 1, 0, -1, 0, 1, 0, 0), 0,
            new(0, 0.1, -1), new(0, -0.1, -1), new(0, 0, -1), new(0, 0, -1), new(0, 0.2, -1), new(0, -0.2, -1), new(0, 0, -1), new(0, 0, -1)));
        r.Settle(t, Array.Empty<Remains>());
        return new BunkerLevel
        {
            Seed = 1, Terrain = t, Open = Enumerable.Repeat(true, 32 * 32).ToArray(), OpenN = 32, OpenCell = 0.25, Rooms = new[] { new Room(0, 0, new Vec2(0, 0), 8, 8, true) }, StartRoom = 0,
            Spawn = new Vec2(0, 0), Base = new Vec2(0, 0), Puddles = Array.Empty<Puddle>(), Labels = Array.Empty<LevelLabel>(), Remains = new[] { r },
        }.Keep();
    }

    [Fact]
    public void It_falls_over_and_stays_in_one_piece()
    {
        Terrain t = Flat();
        t.BuildGrid();
        Vec3[] from = Sitting(0.6);
        var r = new Remains(Bones, from);
        r.Settle(t, Array.Empty<Remains>(), 800);
        _out.WriteLine($"> {string.Join(" ", r.Points.Select(p => $"({p.X:F2} {p.Y:F2} {p.Z:F2})"))}");
        Assert.True(r.Points[Remains.Head].Z < 0.35, "it sits in the air");
        foreach (Vec3 p in r.Points) Assert.InRange(p.Z, 0.015, 0.6);
        foreach (var (a, b) in new[] { (Remains.HipL, Remains.KneeL), (Remains.KneeR, Remains.AnkleR), (Remains.ShoulderL, Remains.ElbowL), (Remains.Neck, Remains.Waist), (Remains.Head, Remains.Neck) })
            Assert.InRange((r.Points[a] - r.Points[b]).Length / (from[a] - from[b]).Length, 0.95, 1.05);
    }

    [Fact]
    public void On_a_chair_a_stiff_one_stays_and_a_loose_one_falls()
    {
        // (how it leans decides; so many ways each)
        int Stays(double stiff)
        {
            int n = 0;
            for (int i = 0; i < 12; i++) if (Head(stiff, -0.25 + 0.05 * i) > 1.0) n++;
            return n;
        }
        double Head(double stiff, double lean)
        {
            Terrain t = Flat();
            t.AddBox(new Vec3(0, 0, 0.45), new Vec3(0.42, 0.42, 0.03), Materials.Wood, "chair", 0.7);
            t.AddBox(new Vec3(-0.21 * Math.Cos(0.7), -0.21 * Math.Sin(0.7), 0.78), new Vec3(0.02, 0.42, 0.18), Materials.Wood, "chair", 0.7);
            t.BuildGrid();
            var r = new Remains(Bones, Sitting(0.57, lean), stiff);
            r.Settle(t, Array.Empty<Remains>(), 600);
            return r.Points[Remains.Head].Z;
        }
        int stiff = Stays(1), loose = Stays(0);
        _out.WriteLine($"> of 12 stiff ones {stiff} stay sitting, of 12 loose ones {loose}");
        Assert.True(stiff > loose && stiff >= 4 && loose <= 6);
    }

    [Fact]
    public void They_are_where_people_would_be_and_in_nobodys_way()
    {
        var lines = new string[8];
        var bad = new List<string>();
        int all = 0, masks = 0, dressed = 0, mummies = 0, beds = 0, seats = 0;
        Parallel.For(1, 9, seed =>
        {
            PlaySetup set = PlaySetup.Default(seed) with { Floors = 2 };
            int floor = seed % 4 == 0 ? 1 : 0;
            BunkerLevel l = BunkerGenerator.Generate(set.SeedOf(floor), set.BunkerAt(floor)), bare = BunkerGenerator.Generate(set.SeedOf(floor), set.BunkerAt(floor) with { Dead = 0 });
            void Bad(string what) { lock (bad) bad.Add($"{seed}: {what}"); }
            if (!bare.Terrain.Prims.Select(p => p.Center).SequenceEqual(l.Terrain.Prims.Select(p => p.Center))) Bad("something else moved");
            Room start = l.Rooms[l.StartRoom];
            int door = 0;
            foreach (Remains r in l.Remains)
            {
                Vec2 at = new(r.Middle.X, r.Middle.Y);
                if (Math.Abs(at.X - start.Center.X) < start.Width / 2 && Math.Abs(at.Y - start.Center.Y) < start.Depth / 2) door++;
                if (r.Points.Any(p => MathUtil.Hypot(p.X - l.Spawn.X, p.Y - l.Spawn.Y) < 0.5)) Bad("one where the units start");
                foreach (Vec3 p in r.Points)
                {
                    if (l.Terrain.Contact(p) is { Depth: > 0.02 } c) Bad($"a joint {c.Depth * 1000:F0} mm in something at {p}");
                    if (p.Z < -0.03) Bad($"under the floor at {p}");
                }
                lock (bad)
                {
                    all++;
                    if (r.Look.Mask) masks++;
                    if (r.Look.Attire != Attire.None) dressed++;
                    if (r.Look.Mummy) mummies++;
                    if (r.Points[Remains.Waist].Z > 0.4) { if (Math.Abs(r.Points[Remains.Head].Z - r.Points[Remains.HipL].Z) < 0.25) beds++; else seats++; }
                }
            }
            if (floor == 0 && door < 5) Bad($"only {door} at the entrance");
            if (l.Remains.Count is < 10 or > RemainsPlanner.Most) Bad($"{l.Remains.Count} in all");
            lines[seed - 1] = $"> {seed}: {l.Remains.Count} dead, {door} in the first room";
        });
        foreach (string s in lines) _out.WriteLine(s);
        _out.WriteLine($"> {all}: {masks} with masks, {dressed} dressed, {mummies} mummies, {seats} on seats, {beds} in beds");
        foreach (string b in bad.Take(20)) _out.WriteLine("> " + b);
        Assert.Empty(bad);
        Assert.InRange(masks / (double)all, 0.12, 0.55);
        Assert.InRange(dressed / (double)all, 0.75, 0.97);
        Assert.InRange(mummies / (double)all, 0.3, 0.7);
        Assert.True(beds >= 5 && seats >= 8);
    }

    [Fact]
    public void The_same_seed_gives_the_same_dead_and_a_plain_bunker_has_none()
    {
        PlaySetup set = PlaySetup.Default(11);
        BunkerLevel a = BunkerGenerator.Generate(set.SeedOf(0), set.BunkerAt(0)), b = BunkerGenerator.Generate(set.SeedOf(0), set.BunkerAt(0));
        Assert.Equal(a.Remains.SelectMany(r => r.Points), b.Remains.SelectMany(r => r.Points));
        Assert.Equal(a.Remains.Select(r => r.Look), b.Remains.Select(r => r.Look));
        Assert.Empty(BunkerGenerator.Generate(11).Remains);
    }

    [Theory]
    [InlineData("Walker")]
    [InlineData("Tracks")]
    [InlineData("Hexapod")]
    public void A_unit_pushes_it_aside_and_goes_on(string name)
    {
        BunkerLevel l = Lying(1.0);
        var w = new World(l.Terrain);
        w.AddFixtures(l);
        WalkerRobot u = w.AddWalker(UnitKind.All.First(k => k.Name == name).Design!, new Rng(3), new Vec2(0, 0.35), 0);
        Remains r = Assert.Single(w.Remains);
        Vec3 lay = r.Middle;
        w.Run(2);
        Assert.Equal(0, r.Version); // (nobody touched it)
        Assert.Empty(w.Keep(0).Dead);
        double most = u.Params.Chassis.TopSpeed;
        for (int i = 0; i < 160 && u.Position.X < 2; i++) { u.Input.Velocity = new Vec2(0.7 * most, 0); w.Run(0.1); }
        double moved = (r.Middle - lay).Length;
        _out.WriteLine($"> {name}: at {u.Position.X:F2} m after {w.Time - 2:F1} s, it was moved {moved:F2} m, {w.Events.Count(e => e.Kind == "bones")} times heard");
        Assert.False(u.Fallen);
        Assert.True(u.Position.X > 1.6, "stuck in it");
        Assert.True(moved > 0.03);
        Assert.Contains(w.Events, e => e.Kind == "bones");
        // and then it lies again
        u.Input.Velocity = new Vec2(0, 0);
        w.Run(4);
        Assert.True(r.Asleep);
        int still = r.Version;
        w.Run(1);
        Assert.Equal(still, r.Version);
        // the next run finds it there
        FloorState s = JsonSerializer.Deserialize<FloorState>(JsonSerializer.Serialize(w.Keep(0)))!;
        var next = new World(l.Terrain);
        next.AddFixtures(l);
        Assert.True((next.Remains[0].Middle - lay).Length < 1e-9);
        next.Recall(s, new LeftBelow.Sim.Radio.LinkParams(), new Rng(1), l);
        Assert.True((next.Remains[0].Middle - r.Middle).Length < 0.002);
    }

    [Fact]
    public void Sensors_and_cameras_see_it_the_same_way()
    {
        BunkerLevel l = Lying(1.0);
        var w = new World(l.Terrain);
        w.AddFixtures(l);
        WalkerRobot u = w.AddWalker(UnitKind.Quadruped.Design!, new Rng(3), new Vec2(0, 0), 0);
        UnitSight ranging = new(w) { Owner = u }, camera = new(w) { Owner = u, Detailed = true };
        var notes = new RayNotes();
        int on = 0;
        for (int i = 0; i < 400; i++)
        {
            var from = new Vec3(-0.5, 0, 0.6);
            Vec3 dir = (new Vec3(1 + 0.02 * (i % 20 - 10), 0.12 * (i / 20 - 10), 0.05) - from).Normalized();
            RayHit? a = ranging.RayAll(from, dir, 4, null), b = camera.RayAll(from, dir, 4, null), c = camera.Batch()!.Cast(from, dir, 4, notes), d = ranging.Batch()!.Cast(from, dir, 4, notes);
            Assert.Equal(a, b);
            Assert.Equal(a, c);
            Assert.Equal(a, d);
            if (a is { Paint: not 0 }) on++;
        }
        _out.WriteLine($"> {on} of 400 rays end on it");
        Assert.InRange(on, 40, 390);
        Assert.Null(l.Terrain.Contact(w.Remains[0].Middle)); // (it is in nobody's way)
    }

    [Fact]
    public void A_blast_throws_it()
    {
        BunkerLevel l = Lying(1.0);
        var w = new World(l.Terrain);
        w.AddFixtures(l);
        Vec3 lay = w.Remains[0].Middle;
        w.Blast(new Vec3(0.75, 0, 0.05), 1);
        w.Run(4);
        double moved = (w.Remains[0].Middle - lay).Length;
        _out.WriteLine($"> thrown {moved:F2} m");
        Assert.InRange(moved, 0.05, 2.5);
        Assert.True(w.Remains[0].Asleep);
        foreach (Vec3 p in w.Remains[0].Points) Assert.InRange(p.Z, 0, 0.6);
    }

    [Fact]
    public void Every_look_has_a_body_on_all_its_joints()
    {
        foreach (Attire a in Enum.GetValues<Attire>())
            foreach (bool mummy in new[] { false, true })
                foreach (bool on in new[] { false, true })
                {
                    var look = new RemainsLook(mummy, a, on, on, 1, 40 + (int)a);
                    var m = new RemainsModel(look);
                    Assert.Equal(RemainsModel.Joints, m.Parts.Select(p => p.Joint).Distinct().Count());
                    Assert.True(m.Parts.Count < 130, $"{look}: {m.Parts.Count} shapes");
                    var at = new Vec3[RemainsModel.Joints];
                    var turn = new Mat3[RemainsModel.Joints];
                    m.Pose(Sitting(0.6), at, turn);
                    foreach (Mat3 t in turn) Assert.Equal(1, Vec3.Dot(Vec3.Cross(t * Vec3.UnitX, t * Vec3.UnitY), t * Vec3.UnitZ), 6);
                }
    }

    /// <summary>A cupboard does not stand through a bunk, nor a table in one.</summary>
    [Fact]
    public void No_furniture_stands_through_other_furniture()
    {
        var bad = new List<string>();
        int looked = 0;
        Parallel.For(1, 13, seed =>
        {
            var o = new BunkerOptions(Pits: 1, Hazards: 8) { Doors = 2, Salvage = 6, Dressing = 1, Extra = 1, Fort = true };
            BunkerLevel l = BunkerGenerator.Generate(seed, o);
            foreach (Prim p in l.Terrain.Prims)
            {
                if (p.Kind is not ("bunk" or "mattress" or "table" or "cot") || p.Type != PrimType.Box || p.HalfExtents.X < 0.3) continue;
                System.Threading.Interlocked.Increment(ref looked);
                for (int k = 0; k < 25; k++)
                {
                    Vec3 q = p.Center + p.Rotation * new Vec3((k % 5 - 2) * 0.4 * p.HalfExtents.X, (k / 5 - 2) * 0.4 * p.HalfExtents.Y, 0);
                    foreach (Prim other in l.Terrain.Prims)
                        if (!ReferenceEquals(other, p) && other.Kind is "bunk" or "mattress" or "table" or "cot" or "lockers" or "shelf" or "files" or "bookcase" or "desk" or "wardrobe" or "rack" or "bench" or "console" && other.Kind != p.Kind
                            && !(p.Kind == "mattress" && other.Kind is "bunk" or "cot") && other.Bounds.Contains(q) && l.Terrain.Inside(q, x => ReferenceEquals(x, other)))
                            lock (bad) bad.Add($"{seed}: a {other.Kind} through a {p.Kind} at {p.Center}");
                }
            }
        });
        foreach (string b in bad.Distinct()) _out.WriteLine("> " + b);
        _out.WriteLine($"> {looked} beds and tables");
        Assert.Empty(bad);
    }
}
