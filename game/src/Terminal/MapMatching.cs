using Godot;
using LeftBelow.Base;
using LeftBelow.Game.Audio;

namespace LeftBelow.Game.Terminal;

/// <summary>How the operator wants maps put together (<see cref="MapTuning"/>), kept with the other settings of the game: it is a habit of
/// theirs, not of a unit or a run.</summary>
public sealed class MapMatching
{
    private const string Section = "map";
    private MapTuning _now;

    public MapMatching()
    {
        var file = new ConfigFile();
        _now = new MapTuning();
        if (file.Load(AudioLevels.Path) != Error.Ok) return;
        _now = new MapTuning
        {
            Piece = System.Math.Clamp(file.GetValue(Section, "piece", _now.Piece).AsInt32(), 2, 24),
            Pull = System.Math.Clamp(file.GetValue(Section, "pull", _now.Pull).AsDouble(), 0.1, 1),
            Weigh = file.GetValue(Section, "weigh", _now.Weigh).AsBool(),
            Laser = file.GetValue(Section, "laser", _now.Laser).AsBool(),
            Ranging = file.GetValue(Section, "ranging", _now.Ranging).AsBool(),
            Shift = file.GetValue(Section, "shift", _now.Shift).AsBool(),
        };
    }

    public MapTuning Now
    {
        get => _now;
        set
        {
            if (_now == value) return;
            _now = value;
            var file = new ConfigFile();
            file.Load(AudioLevels.Path); // (other settings stay)
            file.SetValue(Section, "piece", value.Piece);
            file.SetValue(Section, "pull", value.Pull);
            file.SetValue(Section, "weigh", value.Weigh);
            file.SetValue(Section, "laser", value.Laser);
            file.SetValue(Section, "ranging", value.Ranging);
            file.SetValue(Section, "shift", value.Shift);
            if (file.Save(AudioLevels.Path) is var e && e != Error.Ok) GD.PushWarning($"settings not saved: {e}");
        }
    }
}
