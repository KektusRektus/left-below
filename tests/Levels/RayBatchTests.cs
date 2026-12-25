using System;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using Xunit;

namespace LeftBelow.Tests.Levels;

/// <summary>The quick rays of the camera give exactly what the plain ones give.</summary>
public class RayBatchTests
{
    [Theory]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(12)]
    public void Same_hits_to_the_last_bit(int seed)
    {
        BunkerLevel level = BunkerGenerator.Generate(seed, PlaySetup.Default(seed).Bunker);
        Terrain t = level.Terrain;
        IRayBatch batch = t.Batch()!;
        Assert.NotNull(batch);
        var notes = new RayNotes();
        var rng = new Rng(seed);
        int hits = 0;
        for (int k = 0; k < 40000; k++)
        {
            Room room = level.Rooms[(int)(rng.NextDouble() * level.Rooms.Count)];
            var o = new Vec3(room.Center.X + 4 * rng.NextDouble() - 2, room.Center.Y + 4 * rng.NextDouble() - 2, 0.02 + 1.2 * rng.NextDouble() * rng.NextDouble());
            Vec3 d = new Vec3(rng.NextGaussian(), rng.NextGaussian(), 0.4 * rng.NextGaussian()).Normalized();
            if (k % 50 == 0) d = k % 100 == 0 ? new Vec3(1, 0, 0) : new Vec3(0, 0, -1); // along the axes too
            RayHit? a = t.RayAll(o, d, 9, null), b = batch.Cast(o, d, 9, notes);
            Assert.Equal(a, b);
            if (a is not null) hits++;
        }
        Assert.True(hits > 20000);
    }

    [Fact]
    public void Vegetation_has_no_batch()
    {
        var t = new Terrain(4, 0.05);
        t.AddLeaf(new Vec3(0, 0, 0.3), 0.2, 8, "bush");
        t.BuildGrid();
        Assert.Null(t.Batch());
    }

    /// <summary>Loose objects on the floor are in it too.</summary>
    [Fact]
    public void Loose_objects_are_seen()
    {
        var t = new Terrain(4, 0.05);
        t.BuildGrid();
        var w = new PropWorld(t);
        w.AddCrate(new Vec2(0.5, 0), new Vec3(0.2, 0.2, 0.2), 1);
        var o = new Vec3(0, 0, 0.1);
        RayHit? a = w.RayAll(o, Vec3.UnitX, 3, null);
        Assert.NotNull(a);
        Assert.Equal(a, w.Batch()!.Cast(o, Vec3.UnitX, 3, new RayNotes()));
    }
}
