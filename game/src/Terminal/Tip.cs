using Godot;
using LeftBelow.Sim.Play;

namespace LeftBelow.Game.Terminal;

/// <summary>What appears when the mouse rests on something. One text, line by line: the first line of an explanation is its title, a
/// line that begins with "+ " is a strong side and one with "− " a weak one.</summary>
public static class Tip
{
    private const string Title = "▌ ";
    /// <summary>Before the name of a <see cref="ModuleDemo"/>, and before the numbers of a part.</summary>
    private const string Show = "▷", Numbers = "≡ ";

    /// <summary>A thing in plain words; <paramref name="more"/> goes under it.</summary>
    public static string Of(string name, Primer? p, string more = "") =>
        p is null ? more.Length > 0 ? Plain(name, more) : "" : $"{Title}{name}\n{p.What}\n+ {p.Good}\n− {p.Bad}{(more.Length > 0 ? "\n" + more : "")}";

    /// <summary>A part: what it does is shown and told, then its numbers.</summary>
    public static string Of(string name, string id, string more = "")
    {
        Primer? p = Primer.Find(id);
        string shown = ModuleDemo.Has(id) ? $"\n{Show}{id}" : "", numbers = Datasheet.Of(id) is { Length: > 0 } d ? $"\n{Numbers}{d}" : "", under = more.Length > 0 ? "\n" + more : "";
        if (p is not null) return $"{Title}{name}{shown}\n{p.What}\n+ {p.Good}\n− {p.Bad}{numbers}{under}";
        return Sim.Design.PartCatalogue.Find(id) is { Note: var note } ? $"{Title}{name}{shown}\n{Capital(note)}{numbers}{under}" : more.Length > 0 ? Plain(name, more) : "";
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>Something that needs no more than a sentence.</summary>
    public static string Plain(string name, string text) => $"{Title}{name}\n{text}";

    /// <summary>The plate itself, for <c>_MakeCustomTooltip</c>.</summary>
    public static Control Make(string text)
    {
        var box = new PanelContainer();
        box.AddThemeStyleboxOverride("panel", TerminalStyle.Box(TerminalStyle.Panel, TerminalStyle.Acc, 1, 11, 8));
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 4);
        box.AddChild(v);
        foreach (string line in text.Split('\n'))
        {
            if (line.StartsWith(Show) && ModuleDemo.Of(line[Show.Length..]) is { } demo) { v.AddChild(demo); continue; }
            bool numbers = line.StartsWith(Numbers);
            bool title = line.StartsWith(Title), good = line.StartsWith("+ "), bad = line.StartsWith("− ");
            string sign = good ? "+ " : bad ? "− " : "", words = numbers ? line[Numbers.Length..] : title ? line[Title.Length..] : sign.Length > 0 ? line[2..] : line;
            words = v.Tr(words);
            Label l = title ? TerminalStyle.Text(Title + words.ToUpperInvariant(), TerminalStyle.Type.Legend, TerminalStyle.Acc)
                : TerminalStyle.Text(sign + words, TerminalStyle.Type.Body, good ? Plus : bad ? TerminalStyle.Bad : numbers ? TerminalStyle.MutedStrong : TerminalStyle.Ink);
            // (a short line keeps the plate narrow, a long one wraps)
            if (TerminalStyle.FontOf(TerminalStyle.Type.Body).GetStringSize(l.Text, HorizontalAlignment.Left, -1, 13).X > Wide)
            {
                l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                l.CustomMinimumSize = new Vector2(Wide, 0);
            }
            v.AddChild(l);
        }
        return box;
    }

    private const float Wide = 380;
    /// <summary>What is good about a thing.</summary>
    public static readonly Color Plus = new("#8fd14f");
}

/// <summary>A panel that explains itself.</summary>
public partial class TipPanel : PanelContainer
{
    public override Control _MakeCustomTooltip(string text) => Tip.Make(text);
}
