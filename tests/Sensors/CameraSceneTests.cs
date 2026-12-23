using System;
using System.Linq;
using Saltopto.Sim;
using Saltopto.Sim.Creatures;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Looks;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Play;
using Saltopto.Sim.Protocol;
using Saltopto.Sim.Robots.Payloads;
using Saltopto.Sim.Robots.Walkers;
using Saltopto.Sim.Sensors;
using Xunit;
using Xunit.Abstractions;

namespace Saltopto.Tests.Sensors;

/// <summary>What the cameras see beyond the bare level: units in their colours, fire, and boxes around what matters.</summary>
public class CameraSceneTests
{
    private readonly ITestOutputHelper _out;
    public CameraSceneTests(ITestOutputHelper output) => _out = output;

    private static readonly Loadout Armed = new() { Flamer = new FlamerParams(), Turret = new TurretParams() };

    private static (World World, WalkerRobot Rover) Hall(double wall = 4)
    {
        var t = new Terrain(24, 0.05);
        t.AddBox(new Vec3(wall, 0, 1), new Vec3(0.2, 8, 2), Materials.Concrete, "wall");
        t.BuildGrid();
        var w = new World(t);
        WalkerRobot r = w.AddWalker(UnitKind.Rover.Design! with { Loadout = Armed }, new Rng(1), new Vec2(0, 0), 0, new Rng(2), new Rng(3), new Rng(4));
        return (w, r);
    }

    private static double Mean(byte[] rgb, int channel) => Enumerable.Range(0, rgb.Length / 3).Average(i => (double)rgb[i * 3 + channel]);

    [Fact]
    public void A_mesh_is_met_where_its_triangles_are()
    {
        // the turret's base is a drum of 25 mm radius, 20 mm high, and the muzzle is at the end of the barrel
        MeshLook b = TurretModel.Bodies[TurretModel.Base], head = TurretModel.Bodies[TurretModel.HeadBody];
        Assert.True(b.Ray(new Vec3(0.1, 0, 0.01), new Vec3(-1, 0, 0), 1, out double t, out Vec3 n, out int paint));
        Assert.Equal(0.075, t, 3);
        Assert.True(n.X > 0.95);
        Assert.Equal(Paints.TurretBase, paint);
        Assert.False(b.Ray(new Vec3(0.1, 0, 0.2), new Vec3(-1, 0, 0), 1, out _, out _, out _));
        Assert.True(head.Ray(new Vec3(0.0035, -0.2, 0.0703 + 0.0015), new Vec3(0, 1, 0), 1, out t, out _, out paint));
        Assert.Equal(0.1506, t, 2);
        Assert.Equal(Paints.TurretGun, paint);
        // seen on the unit: ahead when it looks ahead, up when it is raised
        Vec3 size = new(0.3, 0.2, 0.08), level = TurretModel.Muzzle(size, 0, 0), up = TurretModel.Muzzle(size, 0, 0.5), left = TurretModel.Aim(Math.PI / 2, 0);
        Assert.InRange(level.X, -0.002, 0.001);
        Assert.InRange(level.Z, 0.11, 0.111);
        Assert.True(up.Z > level.Z + 0.03);
        Assert.InRange(left.Y, 0.999, 1.001);
    }

    [Fact]
    public void Another_unit_shows_its_colours_and_gets_a_box()
    {
        var (w, r) = Hall();
        WalkerRobot o = w.AddWalker(UnitKind.Rover.Design! with { Loadout = Armed }, new Rng(7), new Vec2(0.9, 0), Math.PI, new Rng(8), null, new Rng(9));
        w.Run(1.5);
        CameraStill s = r.Camera!.Last!;
        var sight = new UnitSight(w) { Owner = r, Detailed = true };
        var paints = new System.Collections.Generic.HashSet<int>();
        for (int y = -60; y < 60; y++)
            for (int z = -30; z < 60; z++)
                if (sight.RayAll(r.Position, new Vec3(0.9, y * 0.005, z * 0.005).Normalized(), 3, null) is { Paint: not 0 } hit) paints.Add(hit.Paint);
        _out.WriteLine($"> {paints.Count} colours; {string.Join(", ", s.Detections)}");
        foreach (int p in new[] { Paints.Shell, Paints.Limb, Paints.Nose, Paints.LidarTower, Paints.LidarHead, Paints.TurretBase, Paints.TurretGun }) Assert.Contains(p, paints);
        Detection d = Assert.Single(s.Detections);
        Assert.InRange(d.Confidence, 0.5, 0.99);
        Assert.InRange((d.X0 + d.X1) / 2, 0.4, 0.6);
        Assert.True(d.X1 - d.X0 is > 0.15f and < 0.6f);
        Assert.NotNull(o);
    }

    [Fact]
    public void It_is_mostly_right_and_now_and_then_takes_an_enemy_for_a_friend()
    {
        int right = 0, wrong = 0, near = 0, far = 0;
        double sureNear = 0, sureFar = 0;
        for (int seed = 0; seed < 60; seed++)
        {
            var t = new Terrain(24, 0.05);
            double at = seed % 2 == 0 ? 1.2 : 3.4;
            t.AddCylinder(new Vec3(at, 0, 0.5), Vec3.UnitZ, 0.2, 1.0, Materials.Unknown, "thing");
            t.BuildGrid();
            var cam = new CameraSensor(new CameraParams(), new TofParams(), t, new Rng(seed + 1))
            {
                Recogniser = new Rng(100 + seed), Targets = _ => new() { Target.Round(Sighting.Hostile, new Vec3(at, 0, 0.5), 0.6) },
            };
            foreach (Detection d in cam.Capture(1, new TofPose(new Vec3(0, 0, 0.12), Quat.Identity, Vec3.Zero, Vec3.Zero), false, 0.1).Detections)
            {
                if (d.What == Sighting.Hostile) right++; else wrong++;
                if (seed % 2 == 0) { near++; sureNear += d.Confidence; } else { far++; sureFar += d.Confidence; }
            }
        }
        _out.WriteLine($"> right {right}, wrong {wrong}; near {near} at {sureNear / near:P0}, far {far} at {sureFar / Math.Max(1, far):P0}");
        Assert.True(right > 6 * wrong);
        Assert.True(wrong > 0);
        Assert.True(near >= 28);
        Assert.True(far > 0 && sureNear / near > sureFar / far);
    }

    [Fact]
    public void Blasts_flames_and_shots_are_in_the_picture()
    {
        var (w, r) = Hall();
        w.Run(2);
        byte[] dark = r.Camera!.Last!.Image;
        double Red(byte[] i) => Mean(i, 0) - Mean(i, 2);
        int White(byte[] i) => Enumerable.Range(0, i.Length / 3).Count(k => i[k * 3] > 245);
        byte[] After(Action a, double run = 0.1)
        {
            int n = r.Camera!.Captures;
            a();
            w.Run(run);
            Assert.True(r.Camera.Captures > n, "no still of it");
            return r.Camera.Last!.Image;
        }
        byte[] shot = After(() => Assert.NotNull(w.FireShotgun(r)));
        w.Run(4);
        byte[] flame = After(() => Assert.True(w.LightFlamer(r)));
        w.Run(4);
        byte[] blast = After(() => w.Blast(r.Position + new Vec3(2.5, 0.2, 0.1), 0.8));
        _out.WriteLine($"> red over blue / white pixels: before {Red(dark):F0}/{White(dark)}, shot {Red(shot):F0}/{White(shot)}, flames {Red(flame):F0}/{White(flame)}, blast {Red(blast):F0}/{White(blast)}");
        Assert.True(Red(shot) > Red(dark) + 5);
        Assert.True(Red(flame) > Red(dark) + 15);
        Assert.True(Red(blast) > Red(dark) + 10);
        Assert.True(White(blast) > White(dark) + 100);
    }

    [Fact]
    public void Behind_a_wall_a_blast_is_not_seen()
    {
        var (w, r) = Hall(1.5);
        w.Run(2);
        int n = r.Camera!.Captures;
        double before = Mean(r.Camera.Last!.Image, 0);
        w.Blast(new Vec3(3, 0, 0.3), 0.5);
        Assert.False(r.Camera.Urgent);
        w.Run(1.1);
        Assert.True(r.Camera.Captures > n);
        Assert.InRange(Mean(r.Camera.Last!.Image, 0), before - 4, before + 4);
    }

    /// <summary>A rover put down in the real bunker about a metre from something, facing it, and what its camera boxes.</summary>
    internal static CameraStill Look(Site site, Vec3 what, int stream)
    {
        for (int i = 0; i < 24; i++)
        {
            double a = i * Math.Tau / 24;
            var at = new Vec2(what.X + 1.1 * Math.Cos(a), what.Y + 1.1 * Math.Sin(a));
            var eye = new Vec3(at.X, at.Y, 0.15);
            Vec3 d = what - eye;
            // room for the unit, a clear view, a flat floor
            bool room = Math.Abs(site.Level.Terrain.Height(at.X, at.Y)) < 0.02;
            // nothing overhead either: a unit is set down on the topmost thing, pipes under the ceiling included
            for (int k = 0; k < 9 && room; k++)
                room = site.Level.Terrain.RayAll(eye + new Vec3((k % 3 - 1) * 0.15, (k / 3 - 1) * 0.15, 0), Vec3.UnitZ, 1.9, null) is null;
            for (int k = 0; k < 12 && room; k++)
                room = site.Level.Terrain.RayAll(eye, new Vec3(Math.Cos(k * Math.Tau / 12), Math.Sin(k * Math.Tau / 12), 0), 0.4, null) is null;
            if (!room || site.Level.Terrain.RayAll(eye, d.Normalized(), d.Length - 0.45, null) is not null) continue;
            WalkerRobot w = site.World.AddWalker(UnitKind.Rover.Design!, new Rng(stream), at, a + Math.PI, new Rng(stream + 1), new Rng(stream + 2), new Rng(stream + 3));
            site.World.Run(1.2);
            return w.Camera!.Last!;
        }
        throw new InvalidOperationException("nowhere to stand");
    }

    [Fact]
    public void The_target_and_the_finds_in_a_bunker_get_boxes()
    {
        var x = new Expedition(PlaySetup.Default(7) with { Hazards = HazardLevel.None, Pits = PitLevel.None, Unit = UnitKind.Rover, Kit = Kit.Bare, Fauna = Fauna.Stalkers });
        Site site = x.At(0);
        Aabb c = site.Mission.Cabinet;
        CameraStill target = Look(site, new Vec3((c.X0 + c.X1) / 2, (c.Y0 + c.Y1) / 2, 0.2), 50);
        _out.WriteLine($"> cabinet: {string.Join(", ", target.Detections)}");
        Assert.Contains(target.Detections, d => d.What == Sighting.Objective && d.Confidence > 0.5);
        int seen = 0, looked = 0;
        foreach (SalvageItem item in site.World.Salvage.Where(i => !i.Sealed).Take(4))
        {
            CameraStill s;
            try { s = Look(site, item.At, 60 + 5 * looked); } catch (InvalidOperationException) { continue; }
            looked++;
            if (s.Detections.Any(d => d.What == Sighting.Item)) seen++;
            _out.WriteLine($"> {item.Kind.Name}: {string.Join(", ", s.Detections)}");
        }
        Assert.True(looked > 0 && seen > 0, $"{seen} of {looked}");
    }

    [Fact]
    public void A_creature_gets_a_box()
    {
        BunkerLevel level = Payloads.PayloadTests.Room();
        level.Terrain.AddBox(new Vec3(5, 0, 1), new Vec3(0.2, 8, 2), Materials.Concrete, "wall");
        var w = new World(level.Terrain);
        WalkerRobot r = w.AddWalker(UnitKind.Rover.Design!, new Rng(1), new Vec2(0, 0), 0, new Rng(2), new Rng(3), new Rng(4));
        w.AddThing(level, new Rng(5), new Vec2(1.8, 0.1));
        w.Run(0.8);
        _out.WriteLine($"> {string.Join(", ", r.Camera!.Last!.Detections)}");
        Assert.Single(r.Camera.Last!.Detections);
    }
}
