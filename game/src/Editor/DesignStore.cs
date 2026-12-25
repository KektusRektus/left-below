using System;
using System.Collections.Generic;
using Godot;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Play;

namespace LeftBelow.Game.Editor;

/// <summary>The robots built in the editor, one JSON file each in the game's user folder.</summary>
public static class DesignStore
{
    /// <summary>Changed with <c>--designs=folder</c> on the command line.</summary>
    public static string Folder { get; set; } = "user://designs";

    public static List<RobotDesign> All()
    {
        var l = new List<RobotDesign>();
        using DirAccess? dir = DirAccess.Open(Folder);
        if (dir is null) return l;
        string[] files = dir.GetFiles();
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        foreach (string f in files)
        {
            if (!f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
            if (DesignFile.Read(FileAccess.GetFileAsString(Folder.PathJoin(f)), out string error) is { } d) l.Add(d);
            else GD.PushWarning($"{f} is not a robot design: {error}");
        }
        return l;
    }

    /// <summary>Every unit there is: the stock ones and those built here that can go in.</summary>
    public static List<UnitKind> Kinds()
    {
        var l = new List<UnitKind>(UnitKind.All);
        foreach (RobotDesign d in All()) if (DesignBuilder.Build(d).Kind is { } k && !l.Exists(o => o.Name == k.Name)) l.Add(k);
        return l;
    }

    /// <summary>Whether a file of that name is there already.</summary>
    public static bool Has(string name) => FileAccess.FileExists(PathOf(name));

    /// <summary>Null when it worked, else why not.</summary>
    public static string? Save(RobotDesign d)
    {
        Error made = DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(Folder));
        if (made != Error.Ok) return made.ToString();
        using FileAccess? f = FileAccess.Open(PathOf(d.Name), FileAccess.ModeFlags.Write);
        if (f is null) return FileAccess.GetOpenError().ToString();
        f.StoreString(DesignFile.Write(d));
        return null;
    }

    private static string PathOf(string name)
    {
        var s = new System.Text.StringBuilder();
        foreach (char c in name.Trim()) s.Append(char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_');
        return Folder.PathJoin((s.Length == 0 ? "unit" : s.ToString()) + ".json");
    }
}
