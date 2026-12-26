using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Play;

/// <summary>The rooms of one floor the operator has on the map: each is reported once, when most of its floor is there.</summary>
public sealed class Charting
{
    /// <summary>How much of a room's open floor makes it mapped (what lies under furniture is hard to see).</summary>
    public const double Enough = 0.7;

    private readonly List<(Vec2 Min, Vec2 Max, double Open)> _left = new();
    private bool _begun;

    /// <summary>How many are on the map.</summary>
    public int Rooms { get; private set; }

    public Charting(BunkerLevel level)
    {
        double c = level.OpenCell;
        foreach (Room r in level.Rooms)
        {
            Vec2 min = new(r.Center.X - r.Width / 2, r.Center.Y - r.Depth / 2), max = new(r.Center.X + r.Width / 2, r.Center.Y + r.Depth / 2);
            int n = 0;
            for (double x = min.X + c / 2; x < max.X; x += c)
                for (double y = min.Y + c / 2; y < max.Y; y += c) if (level.IsOpen(x, y)) n++;
            double open = n * c * c;
            if (open > 2) _left.Add((min, max, open)); // (a niche is no room)
        }
    }

    /// <summary>The floor of a room that has just come onto the map [m²], null when there is none. What was there at the first look
    /// (an earlier visit, a save) is only counted.</summary>
    public double? Look(MissionEvidence seen)
    {
        if (seen.FloorIn is not { } floor) return null;
        double? now = null;
        for (int i = _left.Count - 1; i >= 0; i--)
        {
            var (min, max, open) = _left[i];
            if (floor(min, max) < Enough * open) continue;
            _left.RemoveAt(i);
            Rooms++;
            if (_begun) now = (now ?? 0) + open;
        }
        _begun = true;
        return now;
    }
}
