using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Levels;

/// <summary>Forts: laid out like real ones, the same for a seed, every room reachable.</summary>
public class FortTests
{
    private readonly ITestOutputHelper _out;
    public FortTests(ITestOutputHelper output) => _out = output;

    private static readonly FortTheme[] Themes = Enum.GetValues<FortTheme>();
    private static BunkerOptions Options(int seed, int floor = 0) => new(new[] { 4, 5, 7 }[seed % 3], seed % 4 == 0 ? 2.2 : 1, 1, 11)
    {
        Fort = true, Theme = Themes[seed % Themes.Length], Floor = floor, Lift = seed % 2 == 0, Dressing = 1, Doors = 5, Salvage = 8,
    };

    [Fact]
    public void A_plan_has_a_way_in_as_real_ones_do_and_belongings_lie_together()
    {
        int kitchens = 0, by = 0;
        for (int seed = 1; seed <= 200; seed++)
        {
            int side = new[] { 104, 124, 164 }[seed % 3];
            FortPlan p = FortPlan.Make(new Rng(seed), side, Themes[seed % Themes.Length], seed % 5 != 0, seed % 2 == 0);
            var rooms = p.Spaces.Where(s => !s.Passage).ToList();
            Assert.InRange(rooms.Count, 8, 60);
            Assert.All(p.Spaces, s => Assert.True(s.Steps >= 0, $"seed {seed}: {s.Use} {s.Area} has no way in"));
            foreach (var a in p.Spaces)
            {
                Assert.True(a.Area.X0 >= 2 && a.Area.Y0 >= 2 && a.Area.X1 <= side - 2 && a.Area.Y1 <= side - 2, $"seed {seed}: {a.Use} {a.Area} outside");
                foreach (var b in rooms) // solid wall between any two
                    Assert.True(a == b || a.Area.X1 + 1 < b.Area.X0 || b.Area.X1 + 1 < a.Area.X0 || a.Area.Y1 + 1 < b.Area.Y0 || b.Area.Y1 + 1 < a.Area.Y0, $"seed {seed}: {a.Use} {a.Area} and {b.Use} {b.Area}");
            }
            if (seed % 5 != 0)
            {
                // nothing but the guard is reached without going through the gas lock
                FortPlan.Space gas = rooms.Single(r => r.Use == RoomUse.GasLock);
                var seen = new HashSet<FortPlan.Space> { p.Start, gas };
                var q = new Queue<FortPlan.Space>(new[] { p.Start });
                while (q.Count > 0) foreach (var o in q.Dequeue().Next) if (seen.Add(o)) q.Enqueue(o);
                Assert.All(seen, s => Assert.True(s.Passage || s.Use is RoomUse.Entrance or RoomUse.Guard or RoomUse.GasLock, $"seed {seed}: {s.Use} without the gas lock"));
            }
            Assert.Equal(seed % 2 == 0, p.LiftHall is not null);
            foreach (var k in rooms.Where(r => r.Use == RoomUse.Kitchen))
            {
                kitchens++;
                if (k.Next.Any(o => !o.Passage && o.Use == RoomUse.Mess)) by++;
            }
        }
        _out.WriteLine($"> kitchens next to a mess: {by}/{kitchens}");
        Assert.True(by > 0.8 * kitchens);
    }

    [Fact]
    public void A_built_fort_can_be_driven_through_and_is_the_same_every_time()
    {
        var times = new System.Collections.Concurrent.ConcurrentBag<double>();
        System.Threading.Tasks.Parallel.For(1, 25, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 6 }, seed =>
        {
            var sw = Stopwatch.StartNew();
            BunkerLevel l = BunkerGenerator.Generate(seed, Options(seed, seed % 5 == 0 ? 2 : 0));
            times.Add(sw.Elapsed.TotalMilliseconds);
            Assert.Equal(l.Rooms.Count, l.Uses.Count);
            Assert.False(l.Terrain.SolidAt(new Vec3(l.Spawn.X, l.Spawn.Y, 0.15)));
            Assert.Equal(seed % 2 == 0, l.Lift is not null);
            if (l.Lift is { } lift)
            {
                Room hall = l.Rooms[l.Uses.ToList().IndexOf(RoomUse.Lift)];
                Assert.True(Math.Abs(lift.X - hall.Center.X) < hall.Width / 2 && Math.Abs(lift.Y - hall.Center.Y) < hall.Depth / 2, $"seed {seed}: the lift is not in its hall");
            }
            BunkerLevel free = BunkerGenerator.Generate(seed, Options(seed, seed % 5 == 0 ? 2 : 0) with { Doors = 0 });
            bool[] can = DressingTests.Reached(free);
            for (int i = 0; i < can.Length; i++) Assert.True(can[i], $"seed {seed}: {l.Uses[i]} cannot be reached by a unit");
            Assert.True(l.Sealed.Count(s => s) <= l.Rooms.Count / 4, $"seed {seed}: {l.Sealed.Count(s => s)} of {l.Rooms.Count} sealed");
            if (seed % 6 != 0) return;
            BunkerLevel b = BunkerGenerator.Generate(seed, Options(seed));
            BunkerLevel c = BunkerGenerator.Generate(seed, Options(seed));
            Assert.Equal(c.Terrain.Prims.Select(p => (p.Kind, p.Center)), b.Terrain.Prims.Select(p => (p.Kind, p.Center)));
            Assert.Equal(c.Terrain.Heights, b.Terrain.Heights);
            _out.WriteLine($"> seed {seed}: {l.Terrain.Size} m, {l.Rooms.Count} rooms, {l.Terrain.Prims.Count} solids, {l.Doors.Count} doors, {l.Sealed.Count(s => s)} sealed, {l.Hazards.Count} hazards, {l.Salvage.Count} finds");
        });
        _out.WriteLine($"> slowest {times.Max():F0} ms");
    }
}
