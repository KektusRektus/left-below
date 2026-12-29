using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LeftBelow.Sim.Play;

/// <summary>One chapter of the operator's handbook, in both languages: some lines of what it is about, then tips that begin with "- ".</summary>
public sealed record Chapter(string Id, string TitleCzech, string TitleEnglish, string Czech, string English)
{
    public string Title(bool czech) => czech ? TitleCzech : TitleEnglish;
    public string Text(bool czech) => czech ? Czech : English;
}

/// <summary>What the depot tells a player who wants to get the most out of the systems: how they work and how they work together. Written in
/// <c>game/lang/handbook.md</c>; it does not say what the game keeps to itself (docs/CAREER.md).</summary>
public static class Handbook
{
    public static readonly IReadOnlyList<Chapter> All = Load();

    private static List<Chapter> Load()
    {
        using Stream s = typeof(Handbook).Assembly.GetManifestResourceStream("LeftBelow.Sim.Handbook.md") ?? throw new InvalidDataException("no handbook");
        return Read(new StreamReader(s).ReadToEnd());
    }

    /// <summary><c>## id | Czech title | English title</c>, then <c>CS:</c> and <c>EN:</c> on lines of their own, each up to the next one.</summary>
    public static List<Chapter> Read(string file)
    {
        var l = new List<Chapter>();
        string[]? head = null;
        var text = new Dictionary<string, List<string>>();
        List<string>? now = null;
        void End()
        {
            if (head is null) return;
            string Text(string k) => text.TryGetValue(k, out List<string>? v) && v.Count > 0 ? string.Join("\n", v) : throw new FormatException($"{head[0]}: no {k}");
            l.Add(new Chapter(head[0], head[1], head[2], Text("CS"), Text("EN")));
        }
        foreach (string raw in file.Split('\n'))
        {
            string s = raw.TrimEnd('\r', ' ');
            if (s.StartsWith("## "))
            {
                End();
                head = s[3..].Split('|').Select(p => p.Trim()).ToArray();
                if (head.Length != 3) throw new FormatException($"{s}: not id | Czech | English");
                text.Clear();
                now = null;
            }
            else if (head is null) continue;
            else if (s is "CS:" or "EN:") text[s[..2]] = now = new List<string>();
            else if (s.Length > 0) now?.Add(s);
        }
        End();
        return l;
    }
}
