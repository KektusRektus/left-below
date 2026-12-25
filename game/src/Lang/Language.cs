using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using LeftBelow.Game.Audio;

namespace LeftBelow.Game.Lang;

/// <summary>
/// Which language the terminal speaks: English, or Czech from <c>game/lang/cs.txt</c>. Godot asks a <see cref="Translation"/> for
/// every text a label, a button or a tooltip is about to show, and this one answers from the table; what is drawn by hand asks with
/// <c>Tr()</c>. Nothing else in the game knows about it. Kept in the settings file.
/// </summary>
public static class Language
{
    public const string English = "en", Czech = "cs";
    private static PhraseBook? _book;
    private static HashSet<string>? _unknown;

    public static string Now { get; private set; } = English;

    public static event Action? Changed;

    /// <summary>From the settings, or as asked for on the command line (<c>--lang=cs</c>; not saved).</summary>
    /// <param name="listen">Collects what is not in the table (<see cref="Unknown"/>).</param>
    public static void Start(string? asked, bool listen = false)
    {
        if (listen) _unknown = new();
        var file = new ConfigFile();
        string kept = file.Load(AudioLevels.Path) == Error.Ok ? file.GetValue("ui", "language", English).AsString() : English;
        Set(asked ?? kept);
    }

    /// <summary>Changes it at once, everywhere.</summary>
    public static void Set(string language)
    {
        Now = language == Czech ? Czech : English;
        if (Now == Czech && _book is null)
        {
            using Stream? s = typeof(Language).Assembly.GetManifestResourceStream("cs.txt");
            if (s is null) { GD.PushError("the Czech texts are missing"); Now = English; return; }
            try { _book = PhraseBook.Read(new StreamReader(s).ReadToEnd()); }
            catch (FormatException e) { GD.PushError($"the Czech texts: {e.Message}"); Now = English; return; }
            _book.Unknown = _unknown;
            TranslationServer.AddTranslation(new Phrases { Locale = Czech });
        }
        TranslationServer.SetLocale(Now);
        Changed?.Invoke();
    }

    public static void Save()
    {
        var file = new ConfigFile();
        file.Load(AudioLevels.Path); // other settings stay
        file.SetValue("ui", "language", Now);
        if (file.Save(AudioLevels.Path) is var e && e != Error.Ok) GD.PushWarning($"settings not saved: {e}");
    }

    /// <summary>For a text that no node shows.</summary>
    public static string Of(string text) => Now == Czech && _book is { } b ? b.Of(text) : text;

    /// <summary>What was shown and is not in the table, in order.</summary>
    public static IReadOnlyList<string> Unknown()
    {
        var l = new List<string>(_unknown ?? new());
        l.Sort(StringComparer.Ordinal);
        return l;
    }
}

/// <summary>Godot's door to the table.</summary>
public partial class Phrases : Translation
{
    public override StringName _GetMessage(StringName text, StringName context) => Language.Of(text.ToString());
}
