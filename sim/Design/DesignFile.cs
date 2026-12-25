using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LeftBelow.Sim.Design;

/// <summary>A design as text (JSON), to keep and to pass on.</summary>
public static class DesignFile
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true, IgnoreReadOnlyProperties = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Converters = { new JsonStringEnumConverter() },
    };

    public static string Write(RobotDesign d) => JsonSerializer.Serialize(d, Options);

    /// <summary>Null when the text is not a design.</summary>
    public static RobotDesign? Read(string json, out string error)
    {
        error = "";
        try
        {
            if (JsonSerializer.Deserialize<RobotDesign>(json, Options) is { Name: not null, Parameters: not null, Timeline: not null } d)
            {
                var seen = new HashSet<int>();
                foreach (Feature f in d.Timeline)
                    if (f is null || !seen.Add(f.Id)) { error = "two steps have the same number"; return null; }
                return d;
            }
            error = "it is empty";
        }
        catch (JsonException e) { error = e.Message; }
        catch (NotSupportedException e) { error = e.Message; }
        return null;
    }
}

/// <summary>Undo and redo: every state of the design as it was, up to 200 back.</summary>
public sealed class DesignHistory
{
    private readonly List<RobotDesign> _states = new();
    private int _at;

    public DesignHistory(RobotDesign first) => _states.Add(first);

    public RobotDesign Current => _states[_at];
    public bool CanUndo => _at > 0;
    public bool CanRedo => _at < _states.Count - 1;

    public void Do(RobotDesign next)
    {
        if (ReferenceEquals(next, Current)) return;
        _states.RemoveRange(_at + 1, _states.Count - _at - 1);
        _states.Add(next);
        if (_states.Count > 200) _states.RemoveAt(0);
        _at = _states.Count - 1;
    }

    public void Undo() { if (CanUndo) _at--; }
    public void Redo() { if (CanRedo) _at++; }
}
