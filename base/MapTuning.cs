using LeftBelow.Base.Mapping;

namespace LeftBelow.Base;

/// <summary>How the base puts the map together, as far as the operator has a say in it. It holds for every unit and may be changed at
/// any time. Not in the reference (docs/LOCALIZATION.md, "In the operator's hands").</summary>
public sealed record MapTuning
{
    /// <summary>Looks that are fitted to the map as one piece: few follow a unit that slips or turns sharply, many hold on better where
    /// there is little to see.</summary>
    public int Piece { get; init; } = 6;
    /// <summary>How much of what a fit asks for is done at once, 0..1.</summary>
    public double Pull { get; init; } = 0.6;
    /// <summary>Looks count by how certain they are.</summary>
    public bool Weigh { get; init; } = true;
    /// <summary>The line laser's sweeps are the gauge.</summary>
    public bool Laser { get; init; } = true;
    /// <summary>Distances to relays far off count.</summary>
    public bool Ranging { get; init; } = true;
    /// <summary>A longer piece that fits better elsewhere is moved there by itself.</summary>
    public bool Shift { get; init; } = true;

    /// <summary>A station's settings with these in them.</summary>
    public BaseStationParams On(BaseStationParams p) => p with { Batch = Piece, Gain = Pull, Weigh = Weigh, LaserMatch = Laser, Ranging = Ranging };
}

public sealed partial class BaseStation
{
    /// <summary>A longer piece of its record that fits better elsewhere may be moved there (<see cref="SiteMap"/>).</summary>
    internal bool Shifts { get; private set; } = true;

    /// <summary>From here on the map is put together this way. What is on record already is drawn anew if looks count otherwise now.</summary>
    public void Tune(MapTuning t)
    {
        BaseStationParams was = _p;
        Shifts = t.Shift;
        _p = Matcher.Params = t.On(was);
        if (_p == was) return;
        if (_p.Weigh == was.Weigh) { if (_p.LaserMatch != was.LaserMatch) RebuildGauge(); return; }
        Matcher.Trust = Counts;
        Redraw();
    }

    /// <summary>All of the record on a new map, where it lies: a long one beside everything else, while the old one serves.</summary>
    private void Redraw()
    {
        if (Matcher.Log.Count == 0) { Map = NewMap(); NewNav(); MapGeneration++; return; }
        if (_making is { Solved: not null }) _solve = true; // (it has not moved yet)
        _making = null;
        _saves.Clear();
        if (_p.LidarMatch && NavMap is null && Matcher.Graph is not null)
        {
            var lies = new MapTransform[Matcher.LastNode + 1];
            for (int i = 0; i < lies.Length; i++) lies[i] = Matcher.Log[Matcher.NodeFrames(i).First].T;
            if (MakeAside(lies, 0, again: false)) return;
        }
        RebuildMaps();
        MapRebuilt?.Invoke();
        BatchDone(true);
    }
}
