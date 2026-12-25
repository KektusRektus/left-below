using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Godot;

namespace LeftBelow.Game.Debug;

/// <summary>
/// Where the main thread's time goes: <c>using (Perf.Of("sim"))</c> round a piece of work adds to its share. With
/// <c>godot -- --perf=file.txt</c> a line a second is written: pictures, the longest one, and each piece in ms a second
/// (its longest run after the slash); "sim+base" runs beside the pictures, gc is time the memory clean-up stopped everything. Measures the program only, nothing in the simulation reads it.
/// </summary>
public static class Perf
{
    public sealed class Piece : IDisposable
    {
        internal double Sum, Longest;
        internal long Begun;
        public void Dispose()
        {
            double ms = Stopwatch.GetElapsedTime(Begun).TotalMilliseconds;
            Sum += ms;
            Longest = Math.Max(Longest, ms);
        }
    }

    private static readonly SortedDictionary<string, Piece> _pieces = new(StringComparer.Ordinal);
    private static readonly List<double> _frames = new();
    private static long _last;
    private static double _since;
    public static string? File { get; set; }

    /// <summary>Not to be used inside a piece of the same name, main thread only.</summary>
    public static Piece Of(string name)
    {
        if (!_pieces.TryGetValue(name, out Piece? p)) _pieces[name] = p = new Piece();
        p.Begun = Stopwatch.GetTimestamp();
        return p;
    }

    /// <summary>A piece that ran on another thread, told about on the main one.</summary>
    public static void Add(string name, double ms)
    {
        if (!_pieces.TryGetValue(name, out Piece? p)) _pieces[name] = p = new Piece();
        p.Sum += ms;
        p.Longest = Math.Max(p.Longest, ms);
    }

    private static double _paused;

    /// <summary>Once per picture.</summary>
    public static void Frame(double clock)
    {
        long now = Stopwatch.GetTimestamp();
        if (_last != 0) _frames.Add(Stopwatch.GetElapsedTime(_last, now).TotalMilliseconds);
        _last = now;
        if (clock - _since < 1 || _frames.Count == 0) return;
        _since = clock;
        if (File is not null)
        {
            string F(double v) => v.ToString("F0", CultureInfo.InvariantCulture);
            double paused = GC.GetTotalPauseDuration().TotalMilliseconds;
            Add("gc", paused - _paused);
            _paused = paused;
            System.IO.File.AppendAllText(File, $"t {F(clock)} fps {F(1000 * _frames.Count / _frames.Sum())} longest {F(_frames.Max())} ms  gpu {F(RenderingServer.ViewportGetMeasuredRenderTimeGpu(((SceneTree)Engine.GetMainLoop()).Root.GetViewportRid()))}  " + string.Join("  ", _pieces.Select(p => $"{p.Key} {F(p.Value.Sum)}/{F(p.Value.Longest)}")) + "\n");
        }
        _frames.Clear();
        foreach (Piece p in _pieces.Values) p.Sum = p.Longest = 0;
    }
}
