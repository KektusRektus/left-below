using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using LeftBelow.Base.Exploration;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Base;

/// <summary>The map of a floor from one run to the next: it is kept in a file, and the next time it is there until somebody
/// sees better. It is a picture and a plan only; units are not fitted to it.</summary>
public sealed partial class SiteMap
{
    private const int Magic = 0x32504d53, WithoutZones = 0x31504d53;
    /// <summary>A point is kept to this [m].</summary>
    private const double Grain = 0.005;
    private const double OldCell = 0.25;

    private Vec3[] _old = Array.Empty<Vec3>();
    private readonly HashSet<long> _oldSquares = new();
    private double? _oldFloor;
    private byte[]? _oldPlan;

    /// <summary>From this point on <see cref="Points"/> are those of earlier runs.</summary>
    public int OldFrom { get; private set; }
    public int Remembered => _old.Length;

    private FloorPlan Blank(MapBounds bounds)
    {
        var plan = new FloorPlan(bounds);
        if (_oldPlan is null) return plan;
        using var from = new BinaryReader(new MemoryStream(_oldPlan));
        return plan.Read(from) ? plan : new FloorPlan(bounds);
    }

    /// <summary>All of it as it is now, what was known before included (empty: nobody has seen anything).</summary>
    public byte[] Save()
    {
        Refresh();
        if (Count == 0 || FloorZ is not double floor) return Array.Empty<byte>();
        var squares = new HashSet<long>(_oldSquares);
        foreach (BaseStation s in _stations) s.Map.FloorSquares(squares, OldCell);
        using var file = new MemoryStream();
        using (var packed = new GZipStream(file, CompressionLevel.Fastest, leaveOpen: true))
        using (var to = new BinaryWriter(packed))
        {
            to.Write(Magic);
            to.Write(floor);
            to.Write(Count);
            foreach (float v in Points) to.Write((short)Math.Clamp(Math.Round(v / Grain), short.MinValue, short.MaxValue));
            to.Write(squares.Count);
            foreach (long s in squares) to.Write(s);
            to.Write(Zones.Length);
            foreach (Exploration.NoGoZone z in Zones) { to.Write(z.Low.X); to.Write(z.Low.Y); to.Write(z.High.X); to.Write(z.High.Y); }
            to.Write(Plan is not null || _oldPlan is not null);
            if (Plan is not null) Plan.Write(to);
            else if (_oldPlan is not null) to.Write(_oldPlan);
        }
        return file.ToArray();
    }

    /// <summary>The map of an earlier run (before any unit joins). False: that is none, and nothing changes.</summary>
    public bool Recall(byte[] saved)
    {
        try
        {
            using var from = new BinaryReader(new GZipStream(new MemoryStream(saved), CompressionMode.Decompress));
            int kind = from.ReadInt32();
            if (kind is not (Magic or WithoutZones)) return false;
            double floor = from.ReadDouble();
            var pts = new Vec3[from.ReadInt32()];
            for (int i = 0; i < pts.Length; i++) pts[i] = new Vec3(from.ReadInt16() * Grain, from.ReadInt16() * Grain, from.ReadInt16() * Grain);
            var squares = new long[from.ReadInt32()];
            for (int i = 0; i < squares.Length; i++) squares[i] = from.ReadInt64();
            var zones = new Exploration.NoGoZone[kind == Magic ? from.ReadInt32() : 0];
            for (int i = 0; i < zones.Length; i++) zones[i] = new(new(from.ReadDouble(), from.ReadDouble()), new(from.ReadDouble(), from.ReadDouble()));
            byte[]? plan = null;
            if (from.ReadBoolean())
            {
                using var rest = new MemoryStream();
                from.BaseStream.CopyTo(rest);
                plan = rest.ToArray();
            }
            (_old, _oldFloor, _oldPlan, _seen, Zones) = (pts, floor, plan, -1, zones);
            _oldSquares.Clear();
            _oldSquares.UnionWith(squares);
            return true;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or OverflowException) { return false; }
    }
}
