using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Play;

/// <summary>What the choice of music goes by while nothing attacks.</summary>
public readonly record struct Scene
{
    public Scene() { }
    /// <summary>The driven unit answers.</summary>
    public bool Linked { get; init; } = true;
    /// <summary>An arm is led by hand.</summary>
    public bool ByHand { get; init; }
    /// <summary>A floor with machines on it.</summary>
    public bool Machines { get; init; }
    /// <summary>The floor of the job, the last of several.</summary>
    public bool Lowest { get; init; }
    /// <summary>The job is done, all that is left is the way back.</summary>
    public bool Home { get; init; }
    /// <summary>Nothing attacks just now (<see cref="World.Hush"/>).</summary>
    public bool Hushed { get; init; }
    /// <summary>How many letters were found on this run, and how many of the dead were passed on this floor.</summary>
    public int Letters { get; init; }
    /// <summary>One of them was the last page of its story.</summary>
    public bool LastPage { get; init; }
    public int Dead { get; init; }
}

/// <param name="Piece">The file's name, or null: silence.</param>
/// <param name="Resume">It goes on where it was left.</param>
/// <param name="Fade">[s]</param>
public readonly record struct Change(string? Piece, bool Resume, double Fade);

/// <summary>
/// Chooses the pieces of a run and the silence between them. Nothing comes back before the others of its group were heard, and the
/// second time round it comes without its melody. It knows nothing about players and files: the game asks and plays.
/// </summary>
public sealed class Soundtrack
{
    public const string Menu = "main_menu", Hands = "hands", NoCarrier = "no_carrier", Letter = "what_they_left", WayBack = "way_back", Depths = "lower_level",
        RollCall = "roll_call", Whistler = "whistler", Daylight = "daylight", Opening = "first_rooms", HeldBreath = "held_breath", WrongHeart = "wrong_heart";
    public static readonly IReadOnlyList<string> Rooms = new[] { Opening, "long_corridor", "point_cloud", "standing_water", "ventilation", "night_shift" };
    public static readonly IReadOnlyList<string> Works = new[] { "gears", "conveyor" };
    /// <summary>These have a version without the melody, with this at the end of the name (ventilation never had one).</summary>
    public static readonly IReadOnlyList<string> Tunes = new[] { Opening, "long_corridor", "point_cloud", "standing_water", "night_shift" };
    public const string Bare = "_bare";

    /// <summary>Silence between two pieces, at least and at most [s].</summary>
    public const double RestLeast = 60, RestMost = 180;
    /// <summary>How long the link has to be gone, and back, before the music says so [s]; the same for work by hand.</summary>
    public const double LostAfter = 10, FoundAfter = 15, HandsAfter = 12, HandsOffAfter = 12;
    /// <summary>The whistler comes once a run, and not before so long below [s]; the roll call once, after so many of the dead.</summary>
    public const double WhistlerFrom = 2400;
    public const int RollCallFrom = 3;
    /// <summary>The music box of the letters is heard once a run at most, and only with so many of the letters; the others get silence. It is sure to
    /// come with somebody's first letter and with the end of a story.</summary>
    public const double LetterChance = 0.2;

    private readonly Rng _rng;
    private readonly List<string> _rooms = new(), _works = new();
    private int _round;
    private string? _lastRoom, _base, _aside, _told;
    private bool _begun, _seen, _home, _lowest, _whistled, _called, _worked, _spent, _back, _boxed, _new, _ended;
    private double _rest, _below, _lost, _linked, _hands, _off;
    private int _letters;

    public Soundtrack(int seed) => _rng = new Rng(seed);

    /// <summary>What is to be heard now (null: silence).</summary>
    public string? Now => _aside ?? _base;

    /// <summary>A run begins. What was heard on the ones before it still counts, so two runs do not begin alike.</summary>
    /// <param name="first">Somebody's first run: it begins with the first piece.</param>
    public Change Begin(bool first = false)
    {
        (_seen, _home, _lowest, _whistled, _called, _worked, _spent) = (false, false, false, false, false, false, false);
        (_rest, _below, _lost, _linked, _hands, _off, _aside) = (0, 0, 0, 0, 0, 0, null);
        (_boxed, _new, _ended) = (false, _new || first, false);
        _base = first || !_begun ? Room(Opening) : Room(null);
        _begun = true;
        _told = Now;
        return new Change(Now, false, 3);
    }

    /// <summary>The piece came to its end by itself.</summary>
    public void Ended()
    {
        if (_aside is not null) { _aside = null; _spent = true; _back = true; }
        else { _base = null; _rest = RestLeast + (RestMost - RestLeast) * _rng.NextDouble(); }
        _told = null;
    }

    /// <summary>Null: it goes on as it is.</summary>
    public Change? Step(double dt, Scene s)
    {
        _below += dt;
        double fade = 3;
        if (!_seen) { _seen = true; (_letters, _ended) = (s.Letters, s.LastPage); } // (a run that goes on: those were read before)

        if (s.Letters > _letters)
        {
            // it stands alone: with its music, or with none
            _aside = null;
            bool ends = s.LastPage && !_ended;
            if (ends || !_boxed && (_new || _rng.NextDouble() < LetterChance)) { _base = Letter; (_boxed, _new) = (true, false); }
            else if (_base != Letter) { _base = null; _rest = World.HushTime; }
            fade = 5;
        }
        (_letters, _ended) = (s.Letters, s.LastPage);
        if (!s.Hushed)
        {
            if (s.Lowest && !_lowest) { _lowest = true; if (!s.Home) { _base = Depths; fade = 6; } }
            if (s.Home && !_home) { _home = true; _base = WayBack; _aside = null; fade = 6; }
        }

        (_lost, _linked) = s.Linked ? (0.0, _linked + dt) : (_lost + dt, 0.0);
        (_hands, _off) = s.ByHand ? (_hands + dt, 0.0) : (0.0, _off + dt);
        if (_aside == NoCarrier && _linked >= FoundAfter || _aside == Hands && _off >= HandsOffAfter) { _aside = null; _back = true; fade = 5; }
        if (_spent && _linked >= FoundAfter && _off >= HandsOffAfter) _spent = false;
        if (!s.Hushed && !_spent)
        {
            if (_lost >= LostAfter && _aside != NoCarrier) { _aside = NoCarrier; fade = 4; }
            // (work goes on under the big ones)
            else if (_hands >= HandsAfter && _aside is null && _base is not (Letter or WayBack)) { _aside = Hands; fade = 4; }
        }

        if (Now is null && (_rest -= dt) <= 0) _base = Next(s);
        if (Now == _told) { _back = false; return null; }
        // what was put aside, and what was interrupted by it, goes on where it was
        bool resume = _back || _aside is not null;
        _back = false;
        _told = Now;
        return new Change(Now, resume, fade);
    }

    private string Next(Scene s)
    {
        if (!_whistled && _below >= WhistlerFrom && !s.Home) { _whistled = true; return Whistler; }
        if (!_called && s.Dead >= RollCallFrom) { _called = true; return RollCall; }
        if (s.Machines && !_worked && _rng.NextDouble() < 0.6)
        {
            _worked = true;
            if (_works.Count == 0) Shuffle(_works, Works, null);
            return Take(_works, null);
        }
        _worked = false;
        return Room(null);
    }

    private string Room(string? wanted)
    {
        if (_rooms.Count == 0) { Shuffle(_rooms, Rooms, _lastRoom); _round++; }
        string piece = _lastRoom = Take(_rooms, wanted);
        return _round % 2 == 0 && Contains(Tunes, piece) ? piece + Bare : piece;
    }

    private static string Take(List<string> from, string? wanted)
    {
        int i = wanted is null ? 0 : Math.Max(0, from.IndexOf(wanted));
        string piece = from[i];
        from.RemoveAt(i);
        return piece;
    }

    private static bool Contains(IReadOnlyList<string> all, string piece)
    {
        foreach (string p in all) if (p == piece) return true;
        return false;
    }

    private void Shuffle(List<string> into, IReadOnlyList<string> all, string? notFirst)
    {
        into.AddRange(all);
        for (int i = into.Count - 1; i > 0; i--)
        {
            int k = (int)(_rng.NextDouble() * (i + 1));
            (into[i], into[k]) = (into[k], into[i]);
        }
        if (into[0] == notFirst) (into[0], into[^1]) = (into[^1], into[0]);
    }
}
