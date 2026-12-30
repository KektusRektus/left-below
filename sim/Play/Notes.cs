using System;
using System.Collections.Generic;
using System.IO;
using LeftBelow.Sim.Hazards;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Play;

/// <summary>What ended the garrison. A career has one of them; nobody tells the operator which. The last is none: the operator's
/// own story, the same in every career.</summary>
public enum Cause { War, Chemical, Biological, Machines, Count, Operator }

/// <summary>Something somebody wrote down below. The texts are in <c>story/notes</c>, both languages side by side.</summary>
/// <param name="Level">1: before it, 2: while it happens, 3: after.</param>
/// <param name="Needs">What has to live in the bunker for it to make sense (null: anything).</param>
public sealed record Note(string Id, Cause Cause, int Level, int Number, string Form, string By, string Found, string? Needs, string English, string Czech)
{
    /// <summary>Somebody had it on them.</summary>
    public bool Carried => Found.Contains("body");
    /// <summary>Part of the operator's own story.</summary>
    public bool Own => Cause == Cause.Operator;
    /// <summary>It comes to the depot and lies in no bunker.</summary>
    public bool Mail => Found == "depot";
    /// <summary>The last page of its story.</summary>
    public bool Last => Level == 3 && Number == 4;

    private static readonly (string Word, RoomUse[] Uses)[] Places =
    {
        ("signals", new[] { RoomUse.Signals, RoomUse.Control }), ("guard", new[] { RoomUse.Guard, RoomUse.Control }), ("workshop", new[] { RoomUse.Plant, RoomUse.Store }),
        ("infirmary", new[] { RoomUse.Infirmary, RoomUse.Wash }), ("laboratory", new[] { RoomUse.Laboratory, RoomUse.Office }), ("larder", new[] { RoomUse.Larder, RoomUse.Kitchen, RoomUse.Store }),
        ("stores", new[] { RoomUse.Store, RoomUse.Larder }), ("mess", new[] { RoomUse.Mess, RoomUse.Barracks }), ("kitchen", new[] { RoomUse.Kitchen, RoomUse.Mess }), ("barracks", new[] { RoomUse.Barracks }),
        ("observation", new[] { RoomUse.Observation, RoomUse.Control }), ("gas lock", new[] { RoomUse.GasLock, RoomUse.Filter }), ("archive", new[] { RoomUse.Archive, RoomUse.Office }), ("entrance", new[] { RoomUse.Guard, RoomUse.Office }),
    };

    /// <summary>It takes up one of a bunker's places for letters (<see cref="Plot.PlacesIn"/>).</summary>
    public bool Plain => !Own && Level < 3;

    /// <summary>The rooms it may lie in, the likeliest first.</summary>
    internal IEnumerable<RoomUse> Rooms { get { foreach (var (word, uses) in Places) if (Found.Contains(word)) foreach (RoomUse u in uses) yield return u; } }

    /// <summary>The text in a language, with the operator's own figures where the last page of all asks for them.</summary>
    public string Text(bool czech, Career? of)
    {
        string t = czech ? Czech : English;
        return t.Contains('{') ? t.Replace("{sent}", $"{of?.Sent ?? 0}").Replace("{back}", $"{(of?.Sent ?? 0) - (of?.Below ?? 0)}").Replace("{below}", $"{of?.Below ?? 0}") : t;
    }
}

/// <summary>All that was written, as read from the files.</summary>
public static class NoteBook
{
    private static readonly (string File, Cause Cause)[] Files = { ("1-war", Cause.War), ("2-chemical", Cause.Chemical), ("3-biological", Cause.Biological), ("4-machines", Cause.Machines), ("5-paranormal", Cause.Count), ("6-operator", Cause.Operator) };
    public static readonly IReadOnlyList<Note> All = Load();

    public static Note? Find(string id) { foreach (Note n in All) if (n.Id == id) return n; return null; }

    private static List<Note> Load()
    {
        var l = new List<Note>();
        foreach (var (file, cause) in Files)
        {
            using Stream s = typeof(NoteBook).Assembly.GetManifestResourceStream($"LeftBelow.Sim.Notes.{file}.md") ?? throw new InvalidDataException($"no notes: {file}");
            l.AddRange(Read(new StreamReader(s).ReadToEnd(), cause));
        }
        return l;
    }

    /// <summary>A file of notes: <c>### branch-level-number</c>, a line <c>form: … · by: … · found: … (· needs: …)</c>, then
    /// <c>CS:</c> and <c>EN:</c>, each up to the next one.</summary>
    public static List<Note> Read(string file, Cause cause)
    {
        var l = new List<Note>();
        string? id = null;
        var head = new Dictionary<string, string>();
        var text = new Dictionary<string, List<string>>();
        List<string>? now = null;
        void End()
        {
            if (id is null) return;
            string[] p = id.Split('-');
            string Head(string k) => head.TryGetValue(k, out string? v) ? v : throw new FormatException($"{id}: no {k}");
            string Text(string k) => text.TryGetValue(k, out List<string>? v) && string.Join("\n", v).Trim() is { Length: > 0 } t ? t : throw new FormatException($"{id}: no {k}");
            if (p.Length != 3 || !int.TryParse(p[1], out int level) || !int.TryParse(p[2], out int number)) throw new FormatException($"{id}: not branch-level-number");
            l.Add(new Note(id, cause, level, number, Head("form"), Head("by"), Head("found"), head.GetValueOrDefault("needs"), Text("EN"), Text("CS")));
        }
        foreach (string raw in file.Split('\n'))
        {
            string s = raw.TrimEnd('\r', ' ');
            if (s.StartsWith('#'))
            {
                End();
                id = s.StartsWith("### ") ? s[4..].Split(' ')[0] : null;
                head.Clear();
                text.Clear();
                now = null;
            }
            else if (id is null) continue;
            else if (now is null && s.StartsWith("form: "))
                foreach (string part in s.Split(" · ")) { int c = part.IndexOf(": ", StringComparison.Ordinal); if (c > 0) head[part[..c]] = part[(c + 2)..]; }
            else if (s.StartsWith("CS: ") || s.StartsWith("EN: ")) text[s[..2]] = now = new List<string> { s[4..] };
            else now?.Add(s);
        }
        End();
        return l;
    }
}

/// <summary>
/// Which notes lie in the next bunker. First only what came before it, from every branch, so that nothing is given away; then
/// mostly the branch that is true in this career, with a wrong lead now and then; then what was left of it, in order.
/// A bunker has only so many letters (<see cref="PlacesIn"/>): what was not found stays where it lies, what was read is not made up for.
/// </summary>
public static class Plot
{
    /// <summary>So many of the first level are read before the second opens, and so many of the true branch before the end does.</summary>
    public const int Premonitions = 8, Proofs = 4;
    /// <summary>How often a note of the second level belongs to the true branch.</summary>
    public const double Bias = 0.8;
    /// <summary>How many careers have the one that explains nothing.</summary>
    public const double Rare = 0.1;
    /// <summary>So many unread ones lie in a bunker at a time.</summary>
    public const int PerRun = 2;

    /// <summary>How many letters a bunker has in all: one for each planned floor, and one more on the first.</summary>
    public static int PlacesIn(int planned) => planned + 1;

    /// <summary>What was laid out in a bunker. In a save of before this was kept: nobody knows what, but so many as there were runs ("").</summary>
    public static IReadOnlyList<string> Laid(PlaceState? was, int places)
    {
        if (was is null) return Array.Empty<string>();
        if (was.Letters is { } l) return l;
        var gone = new string[Math.Min(places, PerRun * was.Runs)];
        Array.Fill(gone, "");
        return gone;
    }

    /// <summary>The floor a letter lies on, the same on every run: they are spread over the planned ones in the order they were laid out.
    /// The last page lies where the job is, the operator's own story on the first floor.</summary>
    internal static int FloorOf(Note n, IReadOnlyList<string> notes, PlaceState? was, int target)
    {
        if (n.Last) return target;
        if (n.Own) return 0;
        int i = 0;
        foreach (string id in Laid(was, PlacesIn(target + 1)))
        {
            if (id == n.Id) return i % (target + 1);
            if (NoteBook.Find(id) is not { Plain: false }) i++;
        }
        foreach (string id in notes)
        {
            if (id == n.Id) break;
            if (NoteBook.Find(id) is { Plain: true } && !Has(Laid(was, 0), id)) i++;
        }
        return i % (target + 1);
    }

    /// <summary>What a bunker's list looks like after a run: with what lay there new, and what was read of the two stories that go on anywhere.</summary>
    internal static IReadOnlyList<string> After(PlaceState was, IReadOnlyList<string> notes, IReadOnlyList<string> read, int target)
    {
        var l = new List<string>(Laid(was, PlacesIn(target + 1)));
        foreach (string id in notes) if (!l.Contains(id) && (NoteBook.Find(id) is { Plain: true } || Has(read, id))) l.Add(id);
        return l;
    }

    private static bool Has(IReadOnlyList<string> l, string id)
    {
        foreach (string s in l) if (s == id) return true;
        return false;
    }

    public static Cause CauseOf(int seed)
    {
        var rng = new Rng(unchecked(seed * 8123 + 77));
        double x = rng.NextDouble();
        return x < Rare ? Cause.Count : (Cause)Math.Min(3, (int)(4 * (x - Rare) / (1 - Rare)));
    }

    public static Fate FateOf(Cause c) => c switch { Cause.War => Fate.Fire, Cause.Chemical => Fate.Gas, Cause.Biological => Fate.Fever, Cause.Machines => Fate.Machines, Cause.Count => Fate.Count, _ => Fate.None };

    /// <summary>1, 2 or 3; 4 when the last page was read.</summary>
    public static int Level(int seed, IReadOnlyList<string> read)
    {
        Cause truth = CauseOf(seed);
        int first = 0, proofs = 0;
        foreach (string id in read)
        {
            if (NoteBook.Find(id) is not { Own: false } n) continue;
            if (n.Level == 1) first++;
            if (n.Cause != truth) continue;
            if (n.Level == 2) proofs++;
            if (n.Last) return 4;
        }
        return proofs >= Proofs ? 3 : first >= Premonitions ? 2 : 1;
    }

    /// <summary>What comes next of the operator's own story (null: all of it was read).</summary>
    public static Note? Own(IReadOnlyList<string> read)
    {
        HashSet<string> known = new(read);
        foreach (Note n in NoteBook.All) if (n.Own && !known.Contains(n.Id)) return n;
        return null;
    }

    /// <summary>The notes of the next run: what still lies there unread, and new ones as long as the bunker has places for them. The end of
    /// the story and the operator's own go on in whatever bunker comes next, one page of each in a bunker.</summary>
    /// <param name="stalkersOnly">Nothing else lives there.</param>
    /// <param name="fate">What the rooms there tell of: the notes tell of the same, as far as they may.</param>
    /// <param name="was">What was laid out there before (null: nothing).</param>
    /// <param name="planned">How many planned floors it has (0: as many letters as one likes).</param>
    /// <param name="elsewhere">What was laid out anywhere: it is not found a second time.</param>
    public static IReadOnlyList<string> Next(int seed, int run, int place, IReadOnlyList<string> read, bool stalkersOnly, Fate fate = Fate.None, PlaceState? was = null, int planned = 0, IEnumerable<string>? elsewhere = null)
    {
        HashSet<string> known = new(read), laid = new(elsewhere ?? Array.Empty<string>());
        int places = planned > 0 ? PlacesIn(planned) : int.MaxValue, taken = 0;
        bool ended = false, own = false;
        Cause truth = CauseOf(seed);
        int level = Level(seed, read);
        Rng rng = new(unchecked(seed * 4591 + run * 1301 + place * 37 + 19));
        List<string> l = new();
        foreach (string id in Laid(was, places))
        {
            Note? n = NoteBook.Find(id);
            if (n is { Own: true }) own = true;
            else if (n is { Level: 3 }) ended = true;
            else
            {
                taken++;
                if (n is not null && !known.Contains(id)) l.Add(id);
            }
        }
        laid.UnionWith(l);
        Note? Draw(Predicate<Note> what)
        {
            var can = new List<Note>();
            foreach (Note n in NoteBook.All) if (!n.Own && !known.Contains(n.Id) && !laid.Contains(n.Id) && !(stalkersOnly && (n.Needs is "ticks" or "turret")) && what(n)) can.Add(n);
            return can.Count == 0 ? null : can[(int)(rng.NextDouble() * can.Count)];
        }
        Note? One() => level switch
        {
            1 => (l.Count == 0 && fate != Fate.None ? Draw(n => n.Level == 1 && FateOf(n.Cause) == fate) : null) ?? Draw(n => n.Level == 1),
            // (where the rooms tell of something else every second one does too)
            2 => (rng.NextDouble() < (fate == Fate.None ? Bias : FateOf(truth) == fate ? 1 : 0.5) ? Draw(n => n.Level == 2 && n.Cause == truth)
                : Draw(n => n.Level == 2 && n.Cause != truth && FateOf(n.Cause) == fate) ?? Draw(n => n.Level == 2 && n.Cause != truth && n.Cause != Cause.Count)) ?? Draw(n => n.Level == 2 && n.Cause == truth),
            // (what is left of the truth)
            _ => Draw(n => n.Level < 3 && n.Cause == truth),
        };
        while (l.Count < PerRun - (level == 3 && !ended ? 1 : 0) && taken < places && One() is { } n)
        {
            l.Add(n.Id);
            laid.Add(n.Id);
            taken++;
        }
        if (level == 3 && !ended)
            foreach (Note n in NoteBook.All) if (n.Cause == truth && n.Level == 3 && !known.Contains(n.Id)) { l.Add(n.Id); break; }
        if (!own && Own(read) is { Mail: false } mine) l.Insert(Math.Max(0, l.Count - 1), mine.Id);
        return l;
    }
}

/// <summary>A note where it lies.</summary>
public sealed class LaidNote
{
    internal LaidNote(Note note, Vec3 at, Remains? on) => (Note, _at, On) = (note, at, on);
    private readonly Vec3 _at;
    public Note Note { get; }
    /// <summary>Who has it on them (null: it lies by itself).</summary>
    public Remains? On { get; }
    /// <summary>A unit had it before it, and the operator knows where it is; it was read.</summary>
    public bool Seen { get; internal set; }
    public bool Read { get; internal set; }
    public Vec3 At => On?.Middle ?? _at;
    public ObjectiveMark Mark => new("NOTE", On is null ? At : At + new Vec3(0, 0, 0.03), On is null ? new Vec3(0.12, 0.16, 0.03) : new Vec3(0.17, 0.17, 0.12));
}

public sealed partial class Site
{
    private readonly List<LaidNote> _notes = new();
    /// <summary>What somebody wrote and nobody has read yet. No part of the job.</summary>
    public IReadOnlyList<LaidNote> Notes => _notes;

    /// <summary>A sheet on a clipboard [m].</summary>
    private static readonly Vec3 Sheet = new(0.22, 0.31, 0.012);

    /// <summary>Lays out this floor's share of the notes (<see cref="Plot.FloorOf"/>), each where it lay on the run before.
    /// Comes after everything else, so that nothing else moves.</summary>
    internal void LayNotes()
    {
        foreach (string id in Setup.Notes)
        {
            if (NoteBook.Find(id) is not { } n || Plot.FloorOf(n, Setup.Notes, Setup.Before, Setup.TargetFloor) != Floor) continue;
            int mark = 7;
            foreach (char c in id) mark = unchecked(mark * 31 + c);
            var rng = new Rng(unchecked(Level.Seed * 89 + mark));
            if (n.Carried && Bearer(n, rng) is { } body) { body.Keeps = true; _notes.Add(new LaidNote(n, default, body)); continue; }
            if (RoomFor(n, rng) is not { } room) continue;
            Vec2 at = Mission.FreeSpot(Level, new Vec2(room.Center.X + 0.5 * room.Width * (rng.NextDouble() - 0.5), room.Center.Y + 0.5 * room.Depth * (rng.NextDouble() - 0.5)));
            var p = new Vec3(at.X, at.Y, Level.Terrain.Height(at.X, at.Y) + Sheet.Z / 2);
            Level.Terrain.AddBox(p, Sheet, Materials.Concrete, "note", rng.NextDouble() * Math.PI);
            _notes.Add(new LaidNote(n, p, null));
        }
    }

    /// <summary>One of the dead a unit can get to: anybody, or for the last page the one furthest in.</summary>
    private Remains? Bearer(Note n, Rng rng)
    {
        var can = new List<Remains>();
        foreach (Remains b in World.Remains)
        {
            var m = new Vec2(b.Middle.X, b.Middle.Y);
            if (!b.Gone && !b.Keeps && (m - Level.Spawn).Length > 4 && b.Middle.Z < 0.6 && (Level.NearestWalked(m) - m).Length < 0.7) can.Add(b);
        }
        if (can.Count == 0) return null;
        if (!n.Last) return can[(int)(rng.NextDouble() * can.Count)];
        Remains far = can[0];
        double Off(Remains b) => MathUtil.Hypot(b.Middle.X - Level.Spawn.X, b.Middle.Y - Level.Spawn.Y);
        foreach (Remains b in can) if (Off(b) > Off(far)) far = b;
        return far;
    }

    private Room? RoomFor(Note n, Rng rng)
    {
        List<Room> Of(Func<int, bool> what)
        {
            var l = new List<Room>();
            for (int i = 0; i < Level.Rooms.Count; i++) if (i != Level.StartRoom && what(i) && !Level.IsSealed(Level.Rooms[i]) && Level.CanWalkIn(Level.Rooms[i])) l.Add(Level.Rooms[i]);
            return l;
        }
        List<Room> can = new();
        foreach (RoomUse use in n.Rooms) if ((can = Of(i => i < Level.Uses.Count && Level.Uses[i] == use)).Count > 0) break;
        if (can.Count == 0) can = Of(_ => true);
        return can.Count == 0 ? null : can[(int)(rng.NextDouble() * can.Count)];
    }
}

public sealed partial class Expedition
{
    /// <summary>A unit this near can scan a note [m].</summary>
    public const double NoteReach = 1.0;
    private readonly List<string> _noted = new();
    /// <summary>The notes scanned in this run (<see cref="Note.Id"/>), in that order. The base station has them, whatever becomes of the unit.</summary>
    public IReadOnlyList<string> Noted => _noted;

    /// <summary>The one a unit stands at (null: none).</summary>
    public LaidNote? NoteBy(TeamUnit u)
    {
        if (u.Out || u.Lost || u.Robot.Fallen) return null;
        foreach (LaidNote n in u.Site.Notes) if (!n.Read && MathUtil.Hypot(u.Robot.Position.X - n.At.X, u.Robot.Position.Y - n.At.Y) < NoteReach) return n;
        return null;
    }

    /// <summary>The unit reads out the note it stands at.</summary>
    public string ScanNote(TeamUnit u)
    {
        if (NoteBy(u) is not { } n) return "No note in reach";
        Take(u.Site, n);
        return "Note scanned";
    }

    private void Take(Site site, LaidNote n)
    {
        n.Read = n.Seen = true;
        if (n.On is { } body)
        {
            body.Keeps = false;
            site.World.Forget(body);
        }
        _noted.Add(n.Note.Id);
        site.World.Report(new WorldEvent(site.World.Time, "note", n.At));
        foreach (Site? s in _sites) s?.World.Hush();
    }

    /// <summary>The notes on a floor the operator knows of and has not read.</summary>
    public List<ObjectiveMark> NotesSeen(Site site)
    {
        var l = new List<ObjectiveMark>();
        foreach (LaidNote n in site.Notes) if (n.Seen && !n.Read) l.Add(n.Mark);
        return l;
    }

    private void SpotNotes(Site site)
    {
        foreach (LaidNote n in site.Notes)
        {
            if (n.Seen) continue;
            foreach (TeamUnit u in _team)
                if (!u.Out && !u.Lost && u.Carrier is null && ReferenceEquals(u.Site, site) && Sees(u, n.Mark)) { n.Seen = true; break; }
        }
    }
}
