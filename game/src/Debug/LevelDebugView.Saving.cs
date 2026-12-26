using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Godot;
using LeftBelow.Sim.Play;

namespace LeftBelow.Game.Debug;

/// <summary>What the operator's screen has of a run beside the run itself.</summary>
/// <param name="Active">The unit being driven.</param>
/// <param name="Views">One for each unit on each floor it was on; those of a floor in the order their maps go by.</param>
/// <param name="Zones">The closed places: floor, then the corners of one [m].</param>
public sealed record ScreenState(int Active, IReadOnlyList<ViewState> Views, IReadOnlyList<double[]>? Zones = null);

/// <summary>A run taken up from a save, still to be shown.</summary>
/// <param name="Parts">The save's parts, with the base stations' records.</param>
public sealed record ResumedRun(Expedition Run, ScreenState Screen, IReadOnlyDictionary<string, byte[]> Parts);

/// <summary>The run and everything on the operator's screen into a save, and back (docs/SAVES.md).</summary>
public partial class LevelDebugView
{
    private const string RunPart = "run.json", ScreenPart = "screen.json";
    private static string StationPart(int unit, int floor) => $"stations/{unit}-{floor}.rec";

    /// <summary>A run to go on with instead of a new one (set before the view enters the tree).</summary>
    public ResumedRun? Resumed { get; set; }

    /// <summary>Adds the run to a save's parts.</summary>
    public void Save(Dictionary<string, byte[]> parts)
    {
        Runner.Settle();
        parts[RunPart] = Encoding.UTF8.GetBytes(_run.Save().Write());
        var views = new List<HopperDebugView>();
        foreach (Storey f in _storeys)
            foreach (var s in f.Cloud.Map.Stations)
                foreach (HopperDebugView v in _views.Values) if (ReferenceEquals(v.Station, s)) views.Add(v);
        parts[ScreenPart] = JsonSerializer.SerializeToUtf8Bytes(new ScreenState(_active, views.ConvertAll(v => v.Save()),
            _storeys.SelectMany(f => f.Cloud.Map.Zones.Select(z => new[] { f.Site.Floor, z.Low.X, z.Low.Y, z.High.X, z.High.Y })).ToList()));
        var records = new byte[views.Count][];
        System.Threading.Tasks.Parallel.For(0, records.Length, i => records[i] = views[i].Station.Save());
        for (int i = 0; i < records.Length; i++) parts[StationPart(views[i].Member.Index, views[i].Site.Floor)] = records[i];
    }

    /// <summary>Reads the run out of a save.</summary>
    /// <param name="why">Null, or why it cannot be taken up.</param>
    public static ResumedRun? Read(IReadOnlyDictionary<string, byte[]> parts, IReadOnlyList<UnitKind> kinds, out string? why)
    {
        why = "damaged file";
        if (!parts.TryGetValue(RunPart, out byte[]? run) || RunState.Parse(Encoding.UTF8.GetString(run)) is not { } state) return null;
        if (Expedition.Resume(state, kinds, out why) is not { } again) return null;
        ScreenState? screen = null;
        try { if (parts.TryGetValue(ScreenPart, out byte[]? s)) screen = JsonSerializer.Deserialize<ScreenState>(s); }
        catch (JsonException e) { GD.PushWarning($"screen not restored: {e.Message}"); }
        return new ResumedRun(again, screen is { Views: not null } ? screen : new ScreenState(0, new List<ViewState>()), parts);
    }

    /// <summary>Is there a run in it?</summary>
    public static bool HasRun(IReadOnlyDictionary<string, byte[]> parts) => parts.ContainsKey(RunPart);

    /// <summary>The views of a run that was under way, with the maps made again from the records.</summary>
    private void Show(ResumedRun r)
    {
        ulong begun = Time.GetTicksMsec();
        var views = new List<(HopperDebugView View, ViewState State)>();
        foreach (ViewState s in r.Screen.Views)
        {
            if (s.Unit < 0 || s.Unit >= _run.Team.Count || _run.Team[s.Unit].On(s.Floor) is null) continue;
            views.Add((ViewOf(_run.Team[s.Unit], _run.At(s.Floor)), s));
        }
        foreach (TeamUnit u in _run.Team) ViewOf(u);
        System.Threading.Tasks.Parallel.ForEach(views, x =>
        {
            if (r.Parts.TryGetValue(StationPart(x.State.Unit, x.State.Floor), out byte[]? record)) x.View.Station.Load(record);
        });
        foreach (Storey f in _storeys) f.Cloud.Map.Resume();
        if (r.Screen.Zones is { } zones)
            foreach (Storey f in _storeys)
                f.Cloud.Map.Recall(zones.Where(z => z.Length == 5 && (int)z[0] == f.Site.Floor).Select(z => new LeftBelow.Base.Exploration.NoGoZone(new(z[1], z[2]), new(z[3], z[4]))).ToArray());
        foreach (var (view, state) in views) view.Restore(state);
        foreach (Storey f in _storeys) if (_views.Values.FirstOrDefault(v => ReferenceEquals(v.Site, f.Site)) is { } first) first.ShowLaid();
        int active = System.Math.Clamp(r.Screen.Active, 0, _run.Team.Count - 1);
        if (_run.Team[active].Out || _run.Team[active].Carrier is not null)
            active = _run.Team.FirstOrDefault(u => !u.Out && u.Carrier is null)?.Index ?? active;
        Activate(active);
        // the operator looks round first
        Paused = true;
        _run.Check(Evidence); // (what is left to do is on the screen meanwhile)
        GD.Print($"Run restored in {Time.GetTicksMsec() - begun} ms");
    }
}
