using System;
using System.Collections.Generic;
using System.IO;

namespace LeftBelow.Sim.Play;

/// <summary>Until v0.6.2 the game was called Saltopto, and Godot names the user folder after the game. What the operator had there
/// is copied over once; the old folder stays as it is.</summary>
public static class OldFolder
{
    /// <summary>The old folder's name, next to the new one.</summary>
    public const string Name = "Saltopto";
    /// <summary>Written when everything has arrived: from then on what is deleted in the new folder stays deleted.</summary>
    public const string Done = "moved.txt";
    private static readonly string[] Files = { "settings.cfg", "career.json" }, Folders = { "career_maps", "saves", "designs" };

    /// <summary>Copies what is not there yet; nothing in either folder is written over or removed.</summary>
    /// <param name="why">Null, or what could not be copied (the next start tries again).</param>
    /// <returns>So many files were copied.</returns>
    public static int Bring(string from, string to, out string? why)
    {
        why = null;
        int n = 0;
        try
        {
            if (!Directory.Exists(from) || File.Exists(Path.Combine(to, Done))) return 0;
            var all = new List<string>();
            // the career last: with it there the rest is there too
            foreach (string d in Folders)
                if (Directory.Exists(Path.Combine(from, d)))
                    foreach (string f in Directory.GetFiles(Path.Combine(from, d), "*", SearchOption.AllDirectories)) all.Add(Path.GetRelativePath(from, f));
            foreach (string f in Files) if (File.Exists(Path.Combine(from, f))) all.Add(f);
            foreach (string f in all)
            {
                string at = Path.Combine(to, f), made = at + ".new";
                if (File.Exists(at)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(at)!);
                File.Copy(Path.Combine(from, f), made, overwrite: true);
                File.Move(made, at);
                n++;
            }
            Directory.CreateDirectory(to);
            File.WriteAllText(Path.Combine(to, Done), $"{n} files were copied from {from}. That folder is no longer used.\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { why = e.Message; }
        return n;
    }
}
