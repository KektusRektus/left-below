using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Work;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Levels;

/// <summary>Where machines, bricked-up doorways and doors without current are put.</summary>
public class WorkPlannerTests(ITestOutputHelper o)
{
    private static PlaySetup Setup(int seed) => new(seed, Difficulty.Normal, DebrisLevel.Normal, BunkerSize.Medium) { Doors = 3, Salvage = 6 };

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Bunkers_have_work_for_an_arm_and_everything_can_be_got_at(int part)
    {
        int machines = 0, walls = 0, chambers = 0, circuits = 0, hidden = 0, floors = 0;
        for (int seed = part * 6 + 1; seed <= part * 6 + 6; seed++)
        {
            PlaySetup s = Setup(seed);
            int floor = seed % 3;
            BunkerOptions with = s.BunkerAt(floor);
            BunkerLevel l = BunkerGenerator.Generate(s.SeedOf(floor), with), plain = BunkerGenerator.Generate(s.SeedOf(floor), with with { Machines = 0, Walls = 0, Circuits = 0 });
            floors++;
            // nothing else has moved, and every room one could walk into is still one
            Assert.Equal(plain.Open, l.Open);
            for (int i = 0; i < plain.Doors.Count; i++) Assert.Equal(plain.Doors[i].At, l.Doors[i].At);
            for (int i = 0; i < plain.Salvage.Count; i++) Assert.Equal(plain.Salvage[i], l.Salvage[i]);
            foreach (Room r in l.Rooms) Assert.True(!plain.CanWalkIn(r) || l.CanWalkIn(r), $"{seed}: room {r.Center} is blocked");
            foreach (WorkSpec w in l.Works)
            {
                WorkPiece p = w.Make();
                // in front of it a unit can stand
                double front = w.Kind == "wall" ? WorkKinds.WallThick / 2 : w.Kind == "circuit" ? 0.055 : WorkKinds.Footprint(w.Kind).Front;
                for (double v = 0.08; v < 0.55; v += 0.1)
                {
                    Vec3 at = p.World(new Vec3(0, front + v, 0)) with { Z = 0.2 };
                    Assert.True(l.IsOpen(at.X, at.Y) || w.Kind == "wall" && v < 0.2, $"{seed} {w.Kind}: no floor before it");
                    Assert.False(l.Terrain.SolidAt(at), $"{seed} {w.Kind}: something before it");
                }
                if (w.Kind == "wall")
                {
                    walls++;
                    // behind the block is a space
                    Assert.True(l.Terrain.SolidAt(p.World(new Vec3(0, 0, 0.3))));
                    Assert.False(l.Terrain.SolidAt(p.World(new Vec3(0, -0.095, 0.3))), "no hollow behind it");
                    Assert.True(w.Cells.All(c => !l.Open[c]));
                    if (w.Cells.Length > 20) chambers++;
                }
                else if (w.Kind == "circuit")
                {
                    circuits++;
                    Door d = l.Doors[w.Of];
                    Assert.Equal(DoorLock.Powered, d.Lock);
                    // the open door does not stand before it
                    DoorPlanner.Set(l.Terrain, d, Door.Open);
                    bool free = true;
                    for (double x = -0.1; x < 0.11; x += 0.05)
                        for (double v = 0.075; v < 0.3; v += 0.02) free &= !l.Terrain.SolidAt(p.World(new Vec3(x, v, 0.2)));
                    if (!free) hidden++;
                    DoorPlanner.Set(l.Terrain, d, Door.Shut);
                }
                else machines++;
            }
        }
        o.WriteLine($"> {floors} floors: {machines} machines, {walls} walls ({chambers} chambers), {circuits} circuits, {hidden} behind an open door");
        Assert.Equal(0, hidden);
        Assert.True(machines >= 1.5 * floors && walls >= 0.6 * floors && circuits >= 0.4 * floors);
    }

    [Fact]
    public void A_wall_cut_open_is_a_way_and_a_new_run_finds_it_the_way_it_was_left()
    {
        for (int seed = 1; seed < 40; seed++)
        {
            BunkerLevel l = BunkerGenerator.Generate(seed, Setup(seed).BunkerAt(1));
            if (l.Works.FirstOrDefault(x => x.Kind == "wall") is not { } s) continue;
            var w = new World(l.Terrain);
            w.AddFixtures(l);
            WorkPiece p = w.Works.First(x => x.Key == s.Key);
            Vec3 mid = p.World(new Vec3(0, 0, 0.3));
            Assert.True(l.Terrain.SolidAt(mid));
            p.Recall(p.Joints.Select(_ => 1.0).Concat(p.Parts.Select(q => q.Role == PartRole.Block ? 1.0 : 0.0)).ToArray());
            var kept = w.Keep(1);
            var again = new World(l.Terrain);
            again.AddFixtures(l);
            Assert.True(l.Terrain.SolidAt(mid));
            Assert.False(l.Open[s.Cells[0]]);
            again.Recall(kept, new LeftBelow.Sim.Radio.LinkParams(), new Rng(1), l);
            Assert.False(l.Terrain.SolidAt(mid));
            Assert.True(l.Open[s.Cells[0]]);
            return;
        }
        Assert.Fail("no wall in 40 bunkers");
    }
}
