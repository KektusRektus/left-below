using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LeftBelow.Game.Lang;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Play;
using Xunit;

namespace LeftBelow.Tests.Lang;

/// <summary>The table of texts in another language: how a line of it works, and that the Czech one has everything the simulation says.</summary>
public class PhraseBookTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly PhraseBook Czech = PhraseBook.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Lang", "cs.txt")));

    [Theory]
    [InlineData("Relay", "Relé")]
    [InlineData("RELAY", "RELÉ")]
    [InlineData("relay", "relé")]
    [InlineData("> Relay ▸", "> Relé ▸")] // signs stay
    [InlineData("LED", "LED")]
    [InlineData("Bracken", "Bracken")] // nobody translates a name
    [InlineData("", "")]
    [InlineData("12.5", "12.5")]
    public void A_word_keeps_its_capitals_and_its_signs(string from, string to) => Assert.Equal(to, Table.Of(from));

    [Theory]
    [InlineData("1 item in basket", "1 kus v koši")]
    [InlineData("3 items in basket", "3 kusy v koši")]
    [InlineData("0 items in basket", "0 kusů v koši")]
    [InlineData("12 items in basket", "12 kusů v koši")]
    [InlineData("take relay, 4 m", "4 m: relé")] // turned round, and what a hole holds is translated too
    [InlineData("TAKE RELAY, 4 M", "4 M: RELÉ")]
    [InlineData("take relay, far", "take relay, far")] // that is no number
    public void Holes_take_numbers_and_words(string from, string to) => Assert.Equal(to, Table.Of(from));

    [Theory]
    [InlineData("Relay · take relay, 4 m", "Relé · 4 m: relé")]
    [InlineData("Door is open. Relay", "Dveře jsou otevřené. Relé")]
    [InlineData("Relay\nBracken\nrelay", "Relé\nBracken\nrelé")]
    [InlineData("Bracken, relay", "Bracken, relé")]
    [InlineData("[x] Relay", "[x] Relé")]
    public void A_text_of_several_parts_is_taken_apart(string from, string to) => Assert.Equal(to, Table.Of(from));

    [Theory]
    [InlineData("a => b\na => c")]
    [InlineData("a {} => {2}")]
    [InlineData("a {#} => {1:x|y}")]
    [InlineData("a =>  ")]
    [InlineData("a {# => b")]
    public void A_broken_line_is_refused(string table) => Assert.Throws<FormatException>(() => PhraseBook.Read(table));

    private static readonly PhraseBook Table = PhraseBook.Read("""
        # a remark
        Relay => Relé
        LED
        {#} items in basket => {} {1:kus|kusy|kusů} v koši
        {#} item in basket => {} kus v koši
        take {}, {#} m => {2} m: {1}
        Door is open. => Dveře jsou otevřené.
        """);

    /// <summary>What the simulation can say without anybody playing: the tree, the guides, the plain words, the parts, the jobs,
    /// the training. A new text without a Czech one fails here.</summary>
    [Fact]
    public void Czech_has_every_text_of_the_simulation()
    {
        var said = new List<string>();
        foreach (Tech t in TechTree.All)
        {
            said.Add(t.Name);
            said.Add(t.Note);
            said.Add(Guide.Of(t).What);
            said.Add(Guide.Of(t).How);
        }
        foreach (Primer p in Primer.All.Values) said.AddRange(new[] { p.What, p.Good, p.Bad });
        foreach (CataloguePart p in PartCatalogue.All.Concat(PartCatalogue.Spares)) said.AddRange(new[] { p.Name, p.Note, p.Group });
        foreach (UnitKind u in UnitKind.All) said.AddRange(new[] { u.Name, u.Note });
        foreach (Tuning t in Tuning.All) said.AddRange(new[] { t.Name, t.Note });
        foreach (Upgrade u in Upgrade.All) said.AddRange(new[] { u.Name, u.Note });
        foreach (Mission.Lesson l in Mission.Course) said.AddRange(new[] { l.Say, l.Task ?? "", l.Keys ?? "" }.Where(t => t.Length > 0));
        foreach (CataloguePart p in PartCatalogue.All.Concat(PartCatalogue.Spares)) said.AddRange(Datasheet.Of(p.Id).Split(" · "));
        foreach (string id in new[] { PartCatalogue.Camera, PartCatalogue.Laser, PartCatalogue.Strobe }) said.AddRange(Datasheet.Of(id).Split(" · "));
        foreach (Note n in NoteBook.All) said.AddRange(new[] { n.Form, n.By });
        for (int seed = 1; seed <= 12; seed++)
        {
            for (int run = 0; run < 14; run += 3)
            {
                var career = new Career { Seed = seed, Runs = run };
                foreach (Contract c in career.Offers())
                {
                    said.Add(Briefing.Task(c));
                    said.AddRange(Briefing.Hearsay(c));
                    if (c.Needs is { } needs) said.Add(needs);
                }
            }
        }
        var missing = said.Where(s => !string.IsNullOrWhiteSpace(s) && !Czech.KnowsAll(s)).Distinct().ToList();
        Assert.True(missing.Count == 0, $"{missing.Count} without a Czech text:\n" + string.Join("\n", missing));
    }

    [Theory]
    [InlineData("Scan cabinet with lidar, 16 m east of entry", "Naskenovat skříňku: lidar, 16 m východně od vstupu")]
    [InlineData("LEVEL 2, UNCHARTED · ACTIVE · MAX 3 HITS", "PATRO 2, NEZMAPOVANÉ · PROBÍHÁ · NEJVÝŠ 3 ZÁSAHY")]
    [InlineData("Ministry, Dept. 6. Map level 2, 80 % coverage.", "Ministerstvo, odbor 6. Zmapovat patro 2, 80 % plochy.")]
    [InlineData("3 items delivered, total 120. 1 relay restocked. Battery swapped. U again to extract", "Předány 3 nálezy, celkem 120. Doplněno 1 relé. Baterie vyměněna. Další U: odchod")]
    [InlineData("BATTERY 12 %. RETURN · MUTED", "BATERIE 12 %. NÁVRAT · ZTLUMENO")]
    [InlineData("ARM: opening rusted door, 5 s. Hold position", "RAMENO: otvírám, zrezivělé dveře, 5 s. Nehýbat se")]
    [InlineData("Unit online. Lift down 26 m south-east of entry. Mains off", "Jednotka online. Výtah dolů 26 m jihovýchodně od vstupu. Proud nejde")]
    [InlineData("Unit online. First breaker 24 m north-west of entry. Mains on", "Jednotka online. První jistič 24 m severozápadně od vstupu. Proud jde")]
    [InlineData("0.06 W · 19 KBIT/S", "0.06 W · 19 KBIT/S")] // units and keys are not compass points
    [InlineData("0.5 S", "0.5 S")]
    [InlineData("N", "N")]
    [InlineData("pays 120", "odměna 120")]
    [InlineData("PAYS 120", "ODMĚNA 120")]
    [InlineData("RADAR 25 G", "RADAR 25 G")]
    [InlineData("F7 TELEMETRY", "F7 TELEMETRIE")]
    [InlineData("CELLS ■□□ 40", "BATERIE ■□□ 40")]
    public void Czech_reads_as_a_sentence(string from, string to) => Assert.Equal(to, Czech.Of(from));

    /// <summary>The numbers on the screen change all the time, and every new one is looked up: that has to cost nothing to speak of.</summary>
    /// <summary>What stands on buttons is in capitals, so there one word can only mean one thing ("LOAD" was cargo on the key that loads a save).</summary>
    [Theory]
    [InlineData("LOAD SAVE", "NAČÍST")]
    [InlineData("FLAMER 120 G", "PLAMENOMET 120 G")]
    [InlineData("CUT", "VYŘÍZNOUT")]
    [InlineData("OPEN…", "OTEVŘÍT…")]
    public void A_button_says_what_it_does(string from, string to) => Assert.Equal(to, Czech.Of(from));

    /// <summary>Words the table has twice, in small letters and in capitals, with two meanings. Each was looked at where it is shown. A new one
    /// fails here: give it a text of its own ("load save"), or look at it in capitals too and add it.</summary>
    private static readonly string[] Twofold =
    {
        "cut", "docked", "empty", "fire", "flamer", "folding", "landing", "left", "load", "master", "no contract", "none", "open", "scan the cabinet", "sonar",
        "stand", "taking off", "unit", "utility used",
    };

    [Fact]
    public void No_word_has_two_meanings_unnoticed()
    {
        var by = new Dictionary<string, HashSet<string>>();
        foreach (string line in File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Lang", "cs.txt")))
        {
            int cut = line.IndexOf(" => ", StringComparison.Ordinal);
            if (line.StartsWith('#') || cut < 0) continue;
            // (capitals, the full stop and the numbers' signs aside)
            string Plain(string s) => s.Trim().TrimEnd('.').ToLowerInvariant();
            string from = Plain(line[..cut]);
            if (!by.TryGetValue(from, out HashSet<string>? to)) by[from] = to = new();
            to.Add(Plain(line[(cut + 4)..]));
        }
        List<string> two = by.Where(b => b.Value.Count > 1 && !b.Key.Contains('{')).Select(b => b.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
        foreach (string k in two) output.WriteLine($"> {k}: {string.Join(" / ", by[k])}");
        Assert.Equal(Twofold, two);
    }

    [Fact]
    public void Looking_up_is_quick()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        const int n = 4000;
        for (int i = 0; i < n; i++)
            Czech.Of((i % 4) switch
            {
                0 => $"{i} % of channel  queue {i % 7}  {i % 91} kbit/s", 1 => $"{i} cells  matched {i % 31}/{i % 57}  anchors {i % 9}",
                2 => $"kalman ±{i % 13} cm ±{i * 0.1:F1}°", _ => $"Lift down {i} m south-east of entry. Something nobody has ever heard of {i}",
            });
        double each = clock.Elapsed.TotalMilliseconds * 1000 / n;
        output.WriteLine($"{each:F1} µs a text, {Czech.Count} lines");
        Assert.True(each < 300, $"{each:F0} µs"); // (a frame asks for some twenty)
    }
}
