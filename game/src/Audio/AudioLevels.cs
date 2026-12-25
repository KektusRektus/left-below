using System;
using Godot;

namespace LeftBelow.Game.Audio;

/// <summary>
/// How loud the operator wants it: everything, the effects and the music, 0 to 1 each, kept in the game's user folder.
/// Made by Main and handed to the menus. It sets the volumes of the buses and nothing else does: what ducks a bus for a
/// moment (a bang) uses an effect on it, so the two never undo each other.
/// </summary>
public sealed class AudioLevels
{
    /// <summary>Changed with <c>--settings=file</c> on the command line.</summary>
    public static string Path { get; set; } = "user://settings.cfg";

    public enum Group { Master, Sfx, Music }

    // Muffled runs into Sfx, so it follows
    private static readonly (string Bus, Group Group)[] Buses =
    {
        ("Master", Group.Master), ("Sfx", Group.Sfx), ("Ambience", Group.Sfx), ("Ui", Group.Sfx), ("Music", Group.Music),
    };

    private readonly double[] _level = { 1, 1, 1 };
    private readonly float[] _full = new float[Buses.Length];

    public AudioLevels()
    {
        for (int i = 0; i < Buses.Length; i++) _full[i] = AudioServer.GetBusVolumeDb(AudioServer.GetBusIndex(Buses[i].Bus));
        var file = new ConfigFile();
        if (file.Load(Path) == Error.Ok)
            foreach (Group g in Enum.GetValues<Group>())
            {
                double v = file.GetValue("audio", Name(g), 1.0).AsDouble();
                _level[(int)g] = double.IsFinite(v) ? Math.Clamp(v, 0, 1) : 1;
            }
        Apply();
    }

    public double this[Group g]
    {
        get => _level[(int)g];
        set
        {
            _level[(int)g] = Math.Clamp(value, 0, 1);
            Apply();
        }
    }

    public void Save()
    {
        var file = new ConfigFile();
        file.Load(Path); // other settings stay
        foreach (Group g in Enum.GetValues<Group>()) file.SetValue("audio", Name(g), Math.Round(_level[(int)g], 2));
        if (file.Save(Path) is var e && e != Error.Ok) GD.PushWarning($"settings not saved: {e}");
    }

    private static string Name(Group g) => g.ToString().ToLowerInvariant();

    private void Apply()
    {
        for (int i = 0; i < Buses.Length; i++)
        {
            int bus = AudioServer.GetBusIndex(Buses[i].Bus);
            if (bus < 0) continue;
            double v = _level[(int)Buses[i].Group];
            AudioServer.SetBusMute(bus, v <= 0);
            // squared: half way sounds about half as loud (-12 dB)
            AudioServer.SetBusVolumeDb(bus, _full[i] + Mathf.LinearToDb((float)Math.Max(v * v, 1e-6)));
        }
    }
}
