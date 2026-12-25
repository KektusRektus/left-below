using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LeftBelow.Game.Lang;

/// <summary>
/// The game's texts in another language. Everything in the code stays English; a text is looked up when it is about to be shown.
/// The table is a plain file of lines <c>English =&gt; other</c>:
/// <list type="bullet">
/// <item><c>{}</c> stands for any words within one sentence, <c>{#}</c> for a number, <c>{*}</c> for anything on the line. On the other
/// side <c>{}</c> puts them back in the same order, <c>{2}</c> by number; what they hold is translated as well.</item>
/// <item><c>{1:kus|kusy|kusů}</c> picks the word for one, for two to four and for more (and for none), by what the first one holds.</item>
/// <item>A line without <c>=&gt;</c> is the same in both.</item>
/// </list>
/// Upper and lower case do not matter: a text all in capitals comes back in capitals. What is not in the table as a whole is
/// taken apart at line ends, dots, dashes and commas, and whatever is known of it is translated. Knows nothing of Godot, so it can be tested.
/// </summary>
public sealed class PhraseBook
{
    private readonly Dictionary<string, string> _exact = new(StringComparer.Ordinal), _any = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<char, List<Pattern>> _byFirst = new();
    private readonly List<Pattern> _open = new();
    private readonly Dictionary<string, string> _seen = new(StringComparer.Ordinal);
    private const int MostSeen = 6000;

    /// <summary>Texts, and parts of texts, that were asked for and that nothing in the table fits, if somebody collects them.</summary>
    public ICollection<string>? Unknown { get; set; }

    public int Count { get; private set; }

    private enum Hole { Words, Number, Anything }

    private sealed class Pattern
    {
        public required string[] Between; // one more than there are holes
        public required Hole[] Holes;
        public required string To;
        public required bool Shouted;
        public int Weight;
    }

    public static PhraseBook Read(string table)
    {
        var book = new PhraseBook();
        int at = 0;
        foreach (string raw in table.Split('\n'))
        {
            at++;
            string line = raw.TrimEnd('\r').Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            if (line.EndsWith(" =>", StringComparison.Ordinal)) throw new FormatException($"line {at}: one side is empty");
            int cut = line.IndexOf(" => ", StringComparison.Ordinal);
            string from = cut < 0 ? line : line[..cut].Trim(), to = cut < 0 ? line : line[(cut + 4)..].Trim();
            if (from.Length == 0 || to.Length == 0) throw new FormatException($"line {at}: one side is empty");
            book.Add(from, to, at);
        }
        foreach (List<Pattern> l in book._byFirst.Values) l.Sort((a, b) => b.Weight.CompareTo(a.Weight));
        book._open.Sort((a, b) => b.Weight.CompareTo(a.Weight));
        return book;
    }

    private void Add(string from, string to, int line)
    {
        Count++;
        if (from.IndexOf('{') < 0)
        {
            if (!_exact.TryAdd(from, to)) throw new FormatException($"line {line}: \"{from}\" is there twice");
            _any.TryAdd(from, to);
            return;
        }
        var between = new List<string>();
        var holes = new List<Hole>();
        int start = 0;
        for (int i = from.IndexOf('{'); i >= 0; i = from.IndexOf('{', start))
        {
            int end = from.IndexOf('}', i);
            if (end < 0) throw new FormatException($"line {line}: a bracket is not closed");
            between.Add(from[start..i]);
            holes.Add(from[(i + 1)..end] switch { "" => Hole.Words, "#" => Hole.Number, "*" => Hole.Anything, _ => throw new FormatException($"line {line}: {from[i..(end + 1)]} is not understood") });
            start = end + 1;
        }
        between.Add(from[start..]);
        var p = new Pattern { Between = between.ToArray(), Holes = holes.ToArray(), To = to, Shouted = Shouts(string.Concat(between)) };
        // the more of it is written out, the sooner it is tried; numbers say more than words
        foreach (string b in between) p.Weight += 4 * b.Length;
        foreach (Hole h in holes) p.Weight += h switch { Hole.Number => 2, Hole.Words => 1, _ => 0 };
        try { Fill(p, new string[holes.Count], false); }
        catch (Exception e) when (e is IndexOutOfRangeException or FormatException) { throw new FormatException($"line {line}: {e.Message}"); }
        if (between[0].Length == 0) _open.Add(p);
        else
        {
            char first = char.ToUpperInvariant(between[0][0]);
            if (!_byFirst.TryGetValue(first, out List<Pattern>? l)) _byFirst[first] = l = new();
            l.Add(p);
        }
    }

    /// <summary>The text in the other language, or as it came.</summary>
    public string Of(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        if (_seen.TryGetValue(text, out string? known)) return known;
        string? found = Worded(text) ? Look(text, 0, Unknown is { } l ? l.Add : null) : text;
        if (_seen.Count >= MostSeen) _seen.Clear();
        return _seen[text] = found ?? text;
    }

    /// <summary>Whether the table has something for it (as a whole or for a part of it).</summary>
    public bool Knows(string text) => !Worded(text) || Look(text, 0) is not null;

    /// <summary>Whether every part of it is known: nothing of it stays in English.</summary>
    public bool KnowsAll(string text)
    {
        bool all = true;
        if (Look(text, 0, _ => all = false) is null && Worded(text)) all = false;
        return all;
    }

    private string? Look(string s, int depth, Action<string>? missed = null)
    {
        if (depth > 8) return null;
        // the space around it stays
        string core = s.Trim();
        if (core.Length == 0) return null;
        if (core.Length != s.Length)
        {
            int lead = s.Length - s.TrimStart().Length;
            return Look(core, depth + 1, missed) is { } inner ? s[..lead] + inner + s[(lead + core.Length)..] : null;
        }
        if (!Worded(core)) return null;
        if (Exact(core) is { } whole) return whole;
        if (core[^1] is '.' or ':' or '…' && Exact(core[..^1]) is { } stopped) return stopped + core[^1];
        if (char.IsLetterOrDigit(core[^1]) && Exact(core + ".") is { } sentence) return sentence.TrimEnd('.');
        // signs in front of it and after it
        int from = 0, to = core.Length;
        if (core.StartsWith("[x] ", StringComparison.Ordinal)) from = 4;
        while (from < to && Sign(core[from]) && !(core[from] == '+' && from + 1 < to && char.IsDigit(core[from + 1]))) from++; // (+20 % is a number)
        while (to > from && Sign(core[to - 1])) to--;
        if (from > 0 || to < core.Length) return Look(core[from..to], depth + 1, missed) is { } bare ? core[..from] + bare + core[to..] : null;
        // several texts on one label; what is a sentence of its own is looked up on its own, but a pattern may take in more
        foreach (string mark in new[] { "\n", " · ", "  ", " | " })
            if (core.Contains(mark, StringComparison.Ordinal)) return Fit(core, depth, missed) ?? Parts(core, mark, depth, missed);
        if (Fit(core, depth, missed) is { } fits) return fits;
        if (core.Length > 1 && core[^1] == '.' && !core.Contains(". ", StringComparison.Ordinal)) return Look(core[..^1], depth + 1, missed) is { } said ? said + "." : null;
        foreach (string mark in new[] { ". ", ": ", ", ", " / " })
            if (core.Contains(mark, StringComparison.Ordinal) && Parts(core, mark, depth, missed) is { } parts) return parts;
        // "Rover 150", "F7 telemetry", "R-01 rover": a number behind it, a code in front of it
        int last = core.LastIndexOf(' '), first = core.IndexOf(' ');
        if (last > 0 && !Worded(core[last..])) return Look(core[..last], depth + 1, missed) is { } counted ? counted + core[last..] : null;
        if (first > 0 && HasDigit(core.AsSpan(0, first))) return Look(core[(first + 1)..], depth + 1, missed) is { } coded ? core[..(first + 1)] + coded : null;
        missed?.Invoke(core);
        return null;
    }

    private static bool HasDigit(ReadOnlySpan<char> s)
    {
        foreach (char c in s) if (char.IsDigit(c)) return true;
        return false;
    }

    private string? Parts(string s, string mark, int depth, Action<string>? missed)
    {
        string[] parts = s.Split(mark);
        bool any = false;
        bool dot = mark == ". ";
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length == 0) continue;
            // (a sentence keeps its full stop while it is looked up)
            string part = dot && i < parts.Length - 1 ? parts[i] + "." : parts[i];
            string? to = Look(part, depth + 1, missed);
            any |= to is not null;
            to ??= part;
            parts[i] = dot && i < parts.Length - 1 && to.EndsWith('.') ? to[..^1] : to;
        }
        return any ? string.Join(mark, parts) : null;
    }

    private string? Exact(string s) =>
        _exact.TryGetValue(s, out string? same) ? same
        : _any.TryGetValue(s, out string? to) ? Cased(s, to, Shouts(s)) : null;

    private string? Fit(string s, int depth, Action<string>? missed)
    {
        if (_byFirst.TryGetValue(char.ToUpperInvariant(s[0]), out List<Pattern>? l))
            foreach (Pattern p in l)
                if (Fits(p, s) is { } held) return Filled(p, held, s, depth, missed);
        foreach (Pattern p in _open)
            if (Fits(p, s) is { } held) return Filled(p, held, s, depth, missed);
        return null;
    }

    private static string[]? Fits(Pattern p, string s)
    {
        string first = p.Between[0], last = p.Between[^1];
        if (last.Length == 0 && s[^1] == '.') return null; // (a full stop is not part of what the last hole holds; see Look)
        StringComparison like = Like(p);
        if (s.Length < first.Length + last.Length || !s.StartsWith(first, like) || !s.EndsWith(last, like)) return null;
        var held = new string[p.Holes.Length];
        return Hold(p, s, 0, first.Length, held) ? held : null;
    }

    /// <summary>One written in capitals is only for a text in capitals: PAYS 120 and pays 120 may differ.</summary>
    private static StringComparison Like(Pattern p) => p.Shouted ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    private static bool Hold(Pattern p, string s, int hole, int at, string[] held)
    {
        if (hole == p.Holes.Length - 1)
        {
            int end = s.Length - p.Between[^1].Length;
            if (end < at || !May(p.Holes[hole], s.AsSpan(at, end - at))) return false;
            held[hole] = s[at..end];
            return true;
        }
        string next = p.Between[hole + 1];
        StringComparison like = Like(p);
        for (int i = s.IndexOf(next, at, like); i >= 0; i = i + 1 <= s.Length ? s.IndexOf(next, i + 1, like) : -1)
        {
            if (!May(p.Holes[hole], s.AsSpan(at, i - at))) { if (p.Holes[hole] == Hole.Number) return false; continue; }
            held[hole] = s[at..i];
            if (Hold(p, s, hole + 1, i + next.Length, held)) return true;
        }
        return false;
    }

    private static bool May(Hole h, ReadOnlySpan<char> s)
    {
        if (h == Hole.Anything) return s.IndexOf('\n') < 0;
        if (h == Hole.Number)
        {
            foreach (char c in s) if (!char.IsDigit(c) && c is not ('.' or ',' or '-' or '−' or '+' or '–' or '—' or '±' or '/' or '?')) return false;
            return s.Length > 0;
        }
        return s.IndexOf('\n') < 0 && s.IndexOf(". ") < 0 && s.IndexOf(" · ") < 0 && s.IndexOf("  ") < 0;
    }

    private string Filled(Pattern p, string[] held, string s, int depth, Action<string>? missed)
    {
        bool shout = Shouts(s);
        var to = new string[held.Length];
        for (int i = 0; i < held.Length; i++) to[i] = p.Holes[i] == Hole.Number ? held[i] : Look(held[i], depth + 1, missed) ?? held[i];
        string r = Fill(p, to, true, held);
        return p.Shouted ? r : Cased(s, r, shout);
    }

    /// <summary>The other side with its holes filled.</summary>
    private static string Fill(Pattern p, string[] to, bool real, string[]? held = null)
    {
        var b = new StringBuilder();
        int next = 0;
        for (int i = 0; i < p.To.Length; i++)
        {
            if (p.To[i] != '{') { b.Append(p.To[i]); continue; }
            int end = p.To.IndexOf('}', i);
            if (end < 0) throw new FormatException("a bracket is not closed");
            string what = p.To[(i + 1)..end];
            i = end;
            int colon = what.IndexOf(':');
            int which = what.Length == 0 || what is "#" or "*" ? next++ : int.Parse(colon < 0 ? what : what[..colon], CultureInfo.InvariantCulture) - 1;
            if (which < 0 || which >= to.Length) throw new FormatException($"there is no hole {which + 1}");
            if (colon < 0) { b.Append(real ? to[which] : ""); continue; }
            string[] forms = what[(colon + 1)..].Split('|');
            if (forms.Length != 3) throw new FormatException("three forms are needed");
            if (real) b.Append(forms[Form(held![which])]);
        }
        return b.ToString();
    }

    /// <summary>Which form goes with a number: one, two to four, the rest.</summary>
    private static int Form(string number)
    {
        if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double n)) return 2;
        if (n != Math.Floor(n)) return 1; // 1.5 metru
        return n == 1 ? 0 : n is >= 2 and <= 4 ? 1 : 2;
    }

    /// <summary>In capitals if the text was; and begins with a small or a large letter as it did.</summary>
    private static string Cased(string from, string to, bool shout)
    {
        if (shout) return to.ToUpperInvariant();
        char a = from[0], b = to[0];
        if (char.IsLower(a) && char.IsUpper(b) && (to.Length < 2 || !char.IsUpper(to[1]))) return char.ToLowerInvariant(b) + to[1..];
        if (char.IsUpper(a) && char.IsLower(b) && b != 'd' | (to.Length < 2 || to[1] != 'T')) return char.ToUpperInvariant(b) + to[1..];
        return to;
    }

    private static bool Shouts(string s)
    {
        int letters = 0;
        foreach (char c in s)
        {
            if (char.IsLower(c)) return false;
            if (char.IsLetter(c)) letters++;
        }
        return letters > 0;
    }

    private static bool Worded(string s)
    {
        foreach (char c in s) if (char.IsLetter(c)) return true;
        return false;
    }

    private static bool Sign(char c) => c is '▌' or '>' or '<' or '▸' or '◂' or '▶' or '◀' or '▲' or '▼' or '+' or '−' or '–' or '?' or '…' or '[' or ']' or ' ' or '·' or '=' or '■' or '□' or ':' or '"';
}
