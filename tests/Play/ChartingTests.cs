using System;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using Xunit;

namespace LeftBelow.Tests.Play;

public class ChartingTests
{
    private static MissionEvidence Seen(Func<Vec2, Vec2, double> floor) => new(0, (_, _) => 0) { FloorIn = floor };

    /// <summary>The true open floor, up to a line across the bunker: what a map of all that would have.</summary>
    private static Func<Vec2, Vec2, double> UpTo(BunkerLevel l, double line) => (a, b) =>
    {
        int n = 0;
        double c = l.OpenCell;
        for (double x = a.X + c / 2; x < b.X; x += c) for (double y = a.Y + c / 2; y < b.Y; y += c) if (x < line && l.IsOpen(x, y)) n++;
        return n * c * c;
    };

    [Fact]
    public void Every_room_is_reported_once_when_it_is_on_the_map()
    {
        BunkerLevel l = new Expedition(PlaySetup.Default(7)).Team[0].Site.Level;
        var c = new Charting(l);
        double from = l.Terrain.Origin, to = from + l.Terrain.Size;
        Assert.Null(c.Look(Seen(UpTo(l, from))));
        int told = 0;
        for (double line = from; line <= to; line += 0.5) if (c.Look(Seen(UpTo(l, line))) is { } area) { told++; Assert.True(area > 2); }
        Assert.InRange(told, 3, c.Rooms);
        Assert.Null(c.Look(Seen(UpTo(l, to))));
    }

    [Fact]
    public void What_was_there_at_the_first_look_is_no_news()
    {
        BunkerLevel l = new Expedition(PlaySetup.Default(7)).Team[0].Site.Level;
        var c = new Charting(l);
        Assert.Null(c.Look(Seen(UpTo(l, 1e3))));
        Assert.True(c.Rooms > 3);
    }
}
