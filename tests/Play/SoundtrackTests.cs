using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Play;
using Xunit;

namespace LeftBelow.Tests.Play;

/// <summary>Which piece comes when (<see cref="Soundtrack"/>).</summary>
public class SoundtrackTests
{
    private const double Dt = 0.25;

    /// <summary>So long in the same scene; what changed on the way. Pieces end after <paramref name="length"/> s.</summary>
    private static List<(double At, Change To)> Go(Soundtrack m, double seconds, Scene s, double length = 480)
    {
        var l = new List<(double, Change)>();
        double played = 0;
        for (double t = 0; t < seconds; t += Dt)
        {
            if (m.Step(Dt, s) is { } c) { l.Add((t, c)); played = 0; }
            if (m.Now is not null && (played += Dt) >= length) { m.Ended(); played = 0; }
        }
        return l;
    }

    [Fact]
    public void The_first_run_begins_with_the_first_piece_and_every_piece_has_its_turn_before_one_comes_back()
    {
        var m = new Soundtrack(4);
        Assert.Equal(new Change(Soundtrack.Opening, false, 3), m.Begin(first: true));
        var heard = new List<string> { m.Now! };
        foreach (var (_, c) in Go(m, 12 * 700, new Scene())) if (c.Piece is { } p && p != Soundtrack.Whistler) heard.Add(p);
        Assert.True(heard.Count >= 12, $"only {heard.Count}");
        Assert.Equal(Soundtrack.Rooms.OrderBy(x => x), heard.Take(6).OrderBy(x => x));
        // the second time without the melody
        Assert.Equal(Soundtrack.Rooms.Select(r => Soundtrack.Tunes.Contains(r) ? r + Soundtrack.Bare : r).OrderBy(x => x), heard.Skip(6).Take(6).OrderBy(x => x));
        for (int i = 1; i < 12; i++) Assert.NotEqual(heard[i - 1].Replace(Soundtrack.Bare, ""), heard[i].Replace(Soundtrack.Bare, ""));
    }

    [Fact]
    public void Between_two_pieces_there_is_silence_for_one_to_three_minutes()
    {
        var m = new Soundtrack(11);
        m.Begin();
        double t = 0, since = -1;
        int rests = 0;
        for (; t < 6000; t += Dt)
        {
            if (m.Step(Dt, new Scene()) is { Piece: not null } && since >= 0) { Assert.InRange(t - since, Soundtrack.RestLeast - 1, Soundtrack.RestMost + 1); rests++; since = -1; }
            if (m.Now is not null && t % 300 < Dt && t > 0) { m.Ended(); since = t; }
        }
        Assert.True(rests > 5, $"{rests}");
    }

    [Fact]
    public void The_first_letter_brings_its_music_at_once_and_another_one_brings_silence()
    {
        var m = new Soundtrack(2);
        m.Begin(first: true);
        Go(m, 100, new Scene());
        Assert.Equal((0, Soundtrack.Letter), Go(m, 5, new Scene { Letters = 1, Hushed = true }).Select(x => (x.At, x.To.Piece)).Single());
        // nothing takes it away while the units are left alone, not even a lost link
        Assert.Empty(Go(m, 60, new Scene { Letters = 1, Hushed = true, Linked = false, ByHand = true, Home = true }));
        m.Ended();
        var next = Go(m, 70, new Scene { Letters = 2, Hushed = true });
        Assert.Null(m.Now);
        Assert.All(next, c => Assert.Null(c.To.Piece));
    }

    /// <summary>Two letters a run: the music box stays something rare, and it is there when a story ends.</summary>
    [Fact]
    public void The_music_of_the_letters_is_rare_but_for_the_end_of_a_story()
    {
        var m = new Soundtrack(5);
        int heard = 0;
        for (int run = 0; run < 200; run++)
        {
            m.Begin();
            Go(m, 2, new Scene());
            int here = 0;
            for (int n = 1; n <= 3; n++) here += Go(m, 2, new Scene { Letters = n, Hushed = true }).Count(c => c.To.Piece == Soundtrack.Letter);
            Assert.InRange(here, 0, 1);
            heard += here;
        }
        Assert.InRange(heard, 60, 130);
        m.Begin();
        Go(m, 2, new Scene());
        Go(m, 2, new Scene { Letters = 1, Hushed = true });
        Go(m, 2, new Scene { Letters = 2, LastPage = true, Hushed = true });
        Assert.Equal(Soundtrack.Letter, m.Now);
    }

    [Fact]
    public void A_letter_read_before_a_save_does_not_play_again()
    {
        var m = new Soundtrack(2);
        m.Begin();
        Assert.Empty(Go(m, 60, new Scene { Letters = 3 }));
    }

    [Fact]
    public void A_lost_link_is_heard_after_a_while_and_what_played_before_goes_on_where_it_was()
    {
        var m = new Soundtrack(3);
        string first = m.Begin().Piece!;
        Go(m, 30, new Scene());
        // a short one is nothing
        Assert.Empty(Go(m, Soundtrack.LostAfter - 1, new Scene { Linked = false }));
        Assert.Empty(Go(m, 5, new Scene()));
        Change gone = Go(m, 30, new Scene { Linked = false }).Single().To;
        Assert.Equal((Soundtrack.NoCarrier, true), (gone.Piece, gone.Resume));
        // it flickers: no change
        Assert.Empty(Go(m, 5, new Scene()));
        Assert.Empty(Go(m, 5, new Scene { Linked = false }));
        Change back = Go(m, 30, new Scene()).Single().To;
        Assert.Equal((first, true), (back.Piece, back.Resume));
    }

    [Fact]
    public void Work_by_hand_has_its_own_music_but_not_on_the_way_back()
    {
        var m = new Soundtrack(3);
        m.Begin();
        Go(m, 30, new Scene());
        Assert.Equal(Soundtrack.Hands, Go(m, 40, new Scene { ByHand = true }).Single().To.Piece);
        Go(m, 40, new Scene());
        Assert.Contains(m.Now, Soundtrack.Rooms);
        Assert.Equal(Soundtrack.WayBack, Go(m, 40, new Scene { ByHand = true, Home = true }).Last().To.Piece);
        Assert.Empty(Go(m, 60, new Scene { ByHand = true, Home = true }));
    }

    [Fact]
    public void When_the_music_of_the_work_ends_the_work_goes_on_with_what_was_there_before()
    {
        var m = new Soundtrack(3);
        string first = m.Begin().Piece!;
        Go(m, 20, new Scene());
        Go(m, 20, new Scene { ByHand = true });
        m.Ended();
        Assert.Equal((first, true), Go(m, 100, new Scene { ByHand = true }).Select(c => (c.To.Piece!, c.To.Resume)).Single());
    }

    /// <summary>A bunker always has one floor more than the job says: with one planned level there is nowhere to go down to.</summary>
    [Fact]
    public void A_job_on_the_first_floor_is_no_lower_level()
    {
        PlaySetup s = PlaySetup.Default(1);
        Assert.False((s with { Floors = 2, Target = 0 }).DownAt(0));
        Assert.False((s with { Floors = 1 }).DownAt(0));
        Assert.True((s with { Floors = 3, Target = 1 }).DownAt(1));
        Assert.False((s with { Floors = 3, Target = 1 }).DownAt(0));
    }

    [Fact]
    public void The_lowest_floor_and_the_way_back_come_when_their_time_comes()
    {
        var m = new Soundtrack(3);
        m.Begin();
        Go(m, 30, new Scene());
        Assert.Equal(Soundtrack.Depths, Go(m, 10, new Scene { Lowest = true }).Single().To.Piece);
        Assert.Equal(Soundtrack.WayBack, Go(m, 10, new Scene { Lowest = true, Home = true }).Single().To.Piece);
        // up and down again: once is enough
        Go(m, 10, new Scene { Home = true });
        Assert.Empty(Go(m, 10, new Scene { Lowest = true, Home = true }));
    }

    [Fact]
    public void The_whistler_and_the_roll_call_come_once_a_run_and_machines_have_their_own()
    {
        var m = new Soundtrack(8);
        m.Begin();
        var heard = Go(m, 4 * 3600, new Scene { Machines = true, Dead = 5 }).Where(c => c.To.Piece is not null).ToList();
        Assert.Equal(1, heard.Count(c => c.To.Piece == Soundtrack.RollCall));
        Assert.True(heard.Single(c => c.To.Piece == Soundtrack.Whistler).At >= Soundtrack.WhistlerFrom - 1);
        Assert.Contains(heard, c => c.To.Piece == "gears");
        Assert.Contains(heard, c => c.To.Piece == "conveyor");
        // and the ordinary ones are not forgotten over them
        Assert.True(heard.Count(c => Soundtrack.Rooms.Any(r => c.To.Piece!.StartsWith(r))) > heard.Count / 3);
    }

    [Fact]
    public void Two_runs_do_not_begin_alike_and_the_same_seed_gives_the_same_evening()
    {
        var m = new Soundtrack(6);
        string a = m.Begin().Piece!, b = m.Begin().Piece!, c = m.Begin().Piece!;
        Assert.Equal(3, new HashSet<string> { a, b, c }.Count);
        var x = new Soundtrack(77);
        var y = new Soundtrack(77);
        (x.Begin(), y.Begin()).ToString();
        Assert.Equal(Go(x, 5000, new Scene()), Go(y, 5000, new Scene()));
    }
}
