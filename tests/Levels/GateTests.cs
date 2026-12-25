using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Levels;

/// <summary>The outer gate in the first room.</summary>
public class GateTests
{
    private readonly ITestOutputHelper _out;
    public GateTests(ITestOutputHelper output) => _out = output;

    private static BunkerLevel Top(int seed, Func<BunkerOptions, BunkerOptions>? with = null)
    {
        PlaySetup set = PlaySetup.Default(seed);
        BunkerOptions o = set.BunkerAt(0);
        return BunkerGenerator.Generate(set.SeedOf(0), with?.Invoke(o) ?? o);
    }

    [Fact]
    public void Every_bunker_has_one_in_an_outer_wall_that_can_be_passed_and_leads_nowhere()
    {
        var kinds = new HashSet<GateKind>();
        int heap = 0, seeds = 0;
        for (int seed = 1; seed <= 14; seed++, seeds++)
        {
            BunkerLevel l = Top(seed);
            Assert.NotNull(l.Gate);
            Gate g = l.Gate!;
            kinds.Add(g.Look.Gate);
            Room room = l.Rooms[l.StartRoom];
            // it faces the room, the units start before it, and who stands at the way in stands in it
            Assert.True(MathUtil.Hypot(l.Base.X - g.At.X, l.Base.Y - g.At.Y) < 0.5);
            Assert.True(Math.Abs(l.Spawn.X - room.Center.X) < room.Width / 2 - 0.8 && Math.Abs(l.Spawn.Y - room.Center.Y) < room.Depth / 2 - 0.8);
            // nothing in the opening
            for (double side = -Entrance.HoleHalf + 0.02; side < Entrance.HoleHalf; side += 0.06)
                for (double up = 0.06; up < Entrance.HoleHeight; up += 0.06)
                    for (double inside = -0.4; inside < 0.25; inside += 0.05)
                    {
                        Vec2 p = g.From(side, inside);
                        Assert.False(l.Terrain.SolidAt(new Vec3(p.X, p.Y, up)), $"seed {seed}, {g.Look.Gate}: something at {side:F2}, {inside:F2}, {up:F2}");
                    }
            // and no ray gets out of the first room anywhere
            var rng = new Rng(seed);
            for (int i = 0; i < 4000; i++)
            {
                double a = 2 * Math.PI * rng.NextDouble(), up = Math.Asin(1.8 * rng.NextDouble() - 0.9);
                Vec2 from = g.From(1.2 * (rng.NextDouble() - 0.5), 0.6);
                Assert.NotNull(l.Terrain.RayAll(new Vec3(from.X, from.Y, 1.0), new Vec3(Math.Cos(a) * Math.Cos(up), Math.Sin(a) * Math.Cos(up), Math.Sin(up)), 60, null));
            }
            heap += l.Remains.Count(r => MathUtil.Hypot(r.Middle.X - g.At.X, r.Middle.Y - g.At.Y) < 1.8);
        }
        _out.WriteLine($"> {string.Join(", ", kinds)}; {(double)heap / seeds:F1} of the dead before a gate");
        Assert.True(kinds.Count >= 4);
        Assert.True(heap > 3 * seeds);
    }

    [Fact]
    public void Nothing_that_was_there_moves_for_it()
    {
        // (what comes after it, the second helping of furniture and the dead, may)
        static BunkerOptions Bare(BunkerOptions o) => o with { Extra = 0, Dead = 0 };
        for (int seed = 1; seed <= 6; seed++)
        {
            BunkerLevel with = Top(seed, Bare), without = Top(seed, o => Bare(o) with { Gate = false });
            Assert.Null(without.Gate);
            static bool Plain(Prim p) => p.Kind is not ("wall" or "gate" or "grate" or "outside");
            Assert.Equal(without.Terrain.Prims.Where(Plain).Select(p => (p.Kind, p.Center.X, p.Center.Y)), with.Terrain.Prims.Where(Plain).Select(p => (p.Kind, p.Center.X, p.Center.Y)));
            Assert.Equal(without.Open, with.Open);
            Assert.Equal(without.Doors.Select(d => d.At), with.Doors.Select(d => d.At));
            Assert.Equal(without.Salvage.Select(s => s.At), with.Salvage.Select(s => s.At));
        }
    }

    /// <summary>It is shut for bodies and open for light, and whoever stands at it can be let out.</summary>
    [Fact]
    public void The_grate_stops_a_unit_and_lets_light_through()
    {
        var run = new Expedition(PlaySetup.Default(10) with { Unit = UnitKind.Rover });
        TeamUnit t = run.Team[0];
        var u = (WalkerRobot)t.Robot;
        BunkerLevel l = t.Site.Level;
        Gate g = l.Gate!;
        // turned to the grate first, then straight at it
        for (int i = 0; i < 80; i++)
        {
            Vec3 ahead = Mat3.FromQuat(u.Attitude) * Vec3.UnitX;
            u.Input.TurnRate = Math.Clamp(2 * Math.IEEERemainder(Math.Atan2(-g.In.Y, -g.In.X) - Math.Atan2(ahead.Y, ahead.X), 2 * Math.PI), -0.8, 0.8);
            t.Site.World.Run(0.1);
        }
        double least = 9;
        bool told = false;
        for (int i = 0; i < 100; i++)
        {
            u.Input.Velocity = new Vec2(0.6, 0);
            t.Site.World.Run(0.1);
            least = Math.Min(least, (u.Position.X - g.At.X) * g.In.X + (u.Position.Y - g.At.Y) * g.In.Y);
            told |= Expedition.AtGrate(t);
        }
        _out.WriteLine($"> its middle got as far as {least:F2} m, the grate is at {Entrance.GrateAt:F2}");
        Assert.InRange(least, Entrance.GrateAt, 0.12);
        Assert.True(told);
        Assert.Equal(LiftUse.Out, run.Offers(t));

        int through = 0;
        for (int i = 0; i < 200; i++)
        {
            Vec2 from = g.From(-0.75 + 0.0075 * i, 0.5);
            if (l.Terrain.RayAll(new Vec3(from.X, from.Y, 1.1), new Vec3(-g.In.X, -g.In.Y, 0), 5, null) is { } hit && Materials.All[hit.Material].Glows) through++;
        }
        _out.WriteLine($"> {through} of 200 looks go through it");
        Assert.True(through > 120);
    }

    [Fact]
    public void Further_down_and_in_the_reference_there_is_none()
    {
        PlaySetup set = PlaySetup.Default(4) with { Floors = 2 };
        Assert.Null(BunkerGenerator.Generate(set.SeedOf(1), set.BunkerAt(1)).Gate);
        Assert.Null(BunkerGenerator.Generate(4).Gate);
    }

    [Theory]
    [InlineData("Rover")]
    [InlineData("Heavy")]
    public void A_unit_gets_to_it_and_out(string kind)
    {
        BunkerLevel l = Top(10);
        var w = new World(l.Terrain);
        w.AddFixtures(l);
        WalkerRobot u = w.AddWalker(UnitKind.All.First(k => k.Name == kind).Design!, new Rng(3), l.Spawn, tofRng: new Rng(4));
        double To() => MathUtil.Hypot(u.Position.X - l.Base.X, u.Position.Y - l.Base.Y);
        double left = 25;
        for (; left > 0 && To() > 0.5; left -= 0.1)
        {
            Vec3 ahead = Mat3.FromQuat(u.Attitude) * Vec3.UnitX;
            double yaw = Math.Atan2(ahead.Y, ahead.X), want = Math.Atan2(l.Base.Y - u.Position.Y, l.Base.X - u.Position.X), off = Math.IEEERemainder(want - yaw, 2 * Math.PI);
            u.Input.TurnRate = Math.Clamp(2 * off, -0.8, 0.8);
            u.Input.Velocity = new Vec2(Math.Abs(off) < 0.4 ? 0.3 : 0, 0);
            w.Run(0.1);
        }
        _out.WriteLine($"> {kind}: {To():F2} m from the way in after {25 - left:F0} s");
        Assert.True(To() < 0.9);
    }
}
