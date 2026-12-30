using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Play;

/// <summary>What the dead wrote: the files, which of it lies where, and what is kept of what was read.</summary>
public class NoteTests
{
    private readonly ITestOutputHelper _out;
    public NoteTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void The_files_have_every_branch_at_every_level_in_both_languages()
    {
        Assert.Equal(NoteBook.All.Count, NoteBook.All.Select(n => n.Id).Distinct().Count());
        foreach (Cause c in Enum.GetValues<Cause>())
        {
            for (int level = 1; level <= 3; level++) Assert.InRange(NoteBook.All.Count(n => n.Cause == c && n.Level == level), 4, 8);
            Assert.Equal(new[] { 1, 2, 3, 4 }, NoteBook.All.Where(n => n.Cause == c && n.Level == 3).Select(n => n.Number));
            if (c != Cause.Operator) Assert.Equal(c != Cause.Count, NoteBook.All.Single(n => n.Cause == c && n.Last).Carried); // (the last page of the count is nobody's)
        }
        Assert.All(NoteBook.All, n => Assert.True(n.English.Length is > 40 and < 900 && n.Czech.Length is > 40 and < 900 && !n.English.Contains("CS:") && n.English != n.Czech, n.Id));
        Assert.True(Plot.Proofs <= 4);
    }

    [Fact]
    public void A_story_goes_from_all_to_one_and_ends()
    {
        var careers = new Dictionary<Cause, int>();
        int foreign = 0, second = 0;
        for (int seed = 1; seed <= 200; seed++)
        {
            Cause truth = Plot.CauseOf(seed);
            careers[truth] = careers.GetValueOrDefault(truth) + 1;
            var read = new List<string>();
            int runs = 0, level = 1;
            while (Plot.Level(seed, read) < 4 && runs < 60)
            {
                int now = Plot.Level(seed, read);
                Assert.True(now >= level, "back to an earlier level");
                level = now;
                IReadOnlyList<string> next = Plot.Next(seed, runs++, 1, read, stalkersOnly: false).Where(id => !NoteBook.Find(id)!.Own).ToList();
                Assert.True(next.Count is > 0 and <= Plot.PerRun && next.Distinct().Count() == next.Count && !next.Any(read.Contains));
                foreach (string id in next)
                {
                    Note n = NoteBook.Find(id)!;
                    if (now == 1) Assert.Equal(1, n.Level);
                    if (now == 2) { second++; if (n.Cause != truth) foreign++; Assert.True(n.Level == 2 || n.Cause == truth); }
                    if (n.Level == 3) { Assert.Equal(truth, n.Cause); Assert.Equal(read.Count(r => NoteBook.Find(r)!.Level == 3) + 1, n.Number); }
                    // (somebody who misses every third)
                    if ((seed + runs + n.Number) % 3 != 0 || now == 3) read.Add(id);
                }
            }
            Assert.Equal(4, Plot.Level(seed, read));
            Assert.InRange(runs, 8, 40);
        }
        _out.WriteLine($"> {string.Join(", ", careers.OrderBy(c => c.Key).Select(c => $"{c.Key} {c.Value}"))}; {100.0 * foreign / second:F0} % wrong leads");
        Assert.InRange(careers[Cause.Count], 8, 36);
        Assert.All(careers.Values, n => Assert.InRange(n, 8, 80));
        Assert.InRange((double)foreign / second, 0.1, 0.3);
    }

    [Fact]
    public void The_operators_own_story_goes_on_in_order_beside_the_other()
    {
        Assert.Equal(14, Region.Count); // (the texts say so)
        var c = new Career { Seed = 5 }.Christened();
        var own = new List<string>();
        int runs = 0, lay = 0;
        while (Plot.Own(c.Notes) is { } due && runs++ < 40)
        {
            // (one page of it in a bunker: each time somewhere nobody has been)
            Contract job = c.Offers().First(o => c.StateOf(o.Place.Id).Runs == 0);
            Assert.Equal(!due.Mail, job.Where.Notes.Contains(due.Id));
            Assert.True(job.Where.Notes.Count(id => NoteBook.Find(id)!.Own) == (due.Mail ? 0 : 1) && job.Where.Notes.Count <= Plot.PerRun + 1);
            // (who reads none of the others has them all lying somewhere in the end: nothing is laid twice)
            if (runs == 1) Assert.False(NoteBook.Find(job.Where.Notes[^1])!.Own);
            var run = new Expedition(c.Go(job, new Crew(UnitKind.Hopper, Pack.Empty)));
            if (!due.Mail)
            {
                lay++;
                foreach (int floor in Enumerable.Range(0, job.Where.TargetFloor + 1))
                    foreach (LaidNote n in run.At(floor).Notes.Where(n => n.Note.Own))
                    {
                        run.At(floor).World.Place(run.Team[0].Robot, run.At(floor).Level.NearestWalked(new Vec2(n.At.X, n.At.Y)), 0);
                        if (floor == 0) Assert.Equal("Note scanned", run.ScanNote(run.Team[0]));
                    }
            }
            (Career next, Settlement bill) = c.Settle(job, run, new[] { 0 }, _ => 0);
            Assert.Equal(due.Mail ? due.Id : null, bill.Mail);
            if (due.Mail) Assert.Equal(due.Id, next.Notes[^1]);
            own.AddRange(next.Notes.Skip(c.Notes.Count).Where(id => NoteBook.Find(id)!.Own));
            Assert.Equal(1, Plot.Level(5, next.Notes)); // (it opens nothing of the other)
            c = next;
        }
        _out.WriteLine($"> {own.Count} in {runs} runs, {lay} of them below");
        Assert.Equal(NoteBook.All.Where(n => n.Own).Select(n => n.Id), own);
    }

    private static PlaySetup With(int seed, params string[] notes) => PlaySetup.Default(seed) with { Unit = UnitKind.Rover, Hazards = HazardLevel.None, Difficulty = Difficulty.Empty, Notes = notes };

    [Theory]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(21)]
    public void Each_can_be_reached_scanned_once_and_is_kept_in_a_save(int seed)
    {
        var x = new Expedition(With(seed, "war-1-1", "ai-2-1"));
        Site s = x.At(0);
        Assert.Equal(2, s.Notes.Count);
        TeamUnit u = x.Team[0];
        LaidNote first = s.Notes[0];
        Assert.True(first.On is { Keeps: true });
        foreach (LaidNote n in s.Notes)
        {
            Assert.Null(x.NoteBy(u));
            var at = new Vec2(n.At.X, n.At.Y);
            Vec2 by = s.Level.NearestWalked(at);
            Assert.True((by - at).Length < 0.95, $"{n.Note.Id} {(by - at).Length:F2} m from where one can go");
            s.World.Place(u.Robot, by, 0);
            Assert.Same(n, x.NoteBy(u));
            Assert.Equal("Note scanned", x.ScanNote(u));
            Assert.Null(x.NoteBy(u));
            s.World.Place(u.Robot, s.Level.Spawn, 0);
            if (n != first) continue;
            Assert.False(first.On!.Keeps);
            Expedition again = Expedition.Resume(RunState.Parse(x.Save().Write())!, UnitKind.All, out string? why)!;
            Assert.Null(why);
            Assert.Equal(new[] { "war-1-1" }, again.Noted);
            Assert.True(again.At(0).Notes[0].Read && !again.At(0).Notes[0].On!.Keeps && !again.At(0).Notes[1].Read);
        }
        Assert.Equal(new[] { "war-1-1", "ai-2-1" }, x.Noted);
        Assert.Empty(x.NotesSeen(s));
    }

    [Fact]
    public void The_operator_learns_of_one_when_a_unit_has_it_before_it()
    {
        var x = new Expedition(With(8, "ai-2-1"));
        Site s = x.At(0);
        LaidNote n = s.Notes[0];
        TeamUnit u = x.Team[0];
        s.World.Run(1);
        x.Check(_ => new LeftBelow.Sim.Missions.MissionEvidence(0, (_, _) => 0));
        Assert.False(n.Seen);
        // 1.2 m away, from a side with a clear view
        for (int k = 0; k < 12 && !n.Seen; k++)
        {
            double a = k * Math.PI / 6;
            var p = new Vec2(n.At.X - 1.2 * Math.Cos(a), n.At.Y - 1.2 * Math.Sin(a));
            if ((s.Level.NearestWalked(p) - p).Length > 0.2) continue;
            s.World.Place(u.Robot, p, a);
            s.World.Run(1);
            x.Check(_ => new LeftBelow.Sim.Missions.MissionEvidence(0, (_, _) => 0));
        }
        Assert.True(n.Seen);
        Assert.Single(x.NotesSeen(s));
        Assert.DoesNotContain(x.Told(s), m => m.Name == "NOTE"); // no part of the job
    }

    [Fact]
    public void A_career_keeps_what_was_read_even_when_the_team_is_lost()
    {
        var c = new Career { Seed = 5 }.Christened();
        Contract job = c.Offers()[0];
        Assert.Equal(Plot.PerRun, job.Where.Notes.Count);
        Assert.All(job.Where.Notes, id => Assert.Equal(1, NoteBook.Find(id)!.Level));
        var run = new Expedition(c.Go(job, new Crew(UnitKind.Hopper, Pack.Empty)));
        Site s = run.At(0);
        LaidNote n = s.Notes[0];
        TeamUnit u = run.Team[0];
        s.World.Place(u.Robot, s.Level.NearestWalked(new Vec2(n.At.X, n.At.Y)), 0);
        run.ScanNote(u);
        (Career next, Settlement bill) = c.Settle(job, run, new[] { 0 }, _ => 0);
        Assert.Equal(new[] { n.Note.Id, bill.Mail! }, next.Notes); // (and the first of the mail)
        Assert.Contains(bill.Lines, l => l.What == "Notes filed: 1");
        Assert.Equal(1, next.Sent);
        Assert.Equal(1, next.Below);
        Career read = Career.Read(next.Write())!;
        Assert.Equal(next.Notes, read.Notes);
        Assert.Equal(1, read.Sent);
        Assert.DoesNotContain(n.Note.Id, next.Offers().SelectMany(o => o.Where.Notes));
        Note last = NoteBook.All.Single(o => o.Cause == Cause.Count && o.Last);
        Assert.Contains("IN: 1. OUT: 0. LEFT BELOW: 1", last.Text(false, next));
    }

    /// <summary>The same bunker again and again: what was not found lies where it lay, what was read does not grow back, and one day all is read.</summary>
    [Fact]
    public void A_bunker_has_only_so_many_letters_and_they_stay_where_they_are()
    {
        foreach (int which in new[] { 0, 2 })
        {
            Career c = new Career { Seed = 5 }.Christened();
            Career home = c;
            int planned = c.Offers()[which].Place.Planned, plain = 0, empty = 0;
            var lay = new Dictionary<string, (int Floor, Vec3 At)>();
            for (int k = 0; k < 9; k++)
            {
                Contract job = c.Offers()[which];
                var run = new Expedition(c.Go(job, new Crew(UnitKind.Hopper, Pack.Empty)));
                var here = new List<(int Floor, LaidNote Note)>();
                for (int floor = 0; floor <= job.Where.TargetFloor; floor++) foreach (LaidNote n in run.At(floor).Notes) here.Add((floor, n));
                Assert.Equal(job.Where.Notes.OrderBy(x => x), here.Select(h => h.Note.Note.Id).OrderBy(x => x));
                foreach (var (floor, n) in here)
                {
                    if (lay.TryGetValue(n.Note.Id, out var was)) Assert.True(was.Floor == floor && (was.At - n.At).Length < 0.5, $"{n.Note.Id} moved");
                    lay[n.Note.Id] = (floor, n.At);
                }
                // every other run somebody finds one, on the first floor
                if (k % 2 == 1 && here.FirstOrDefault(h => h.Floor == 0 && h.Note.Note.Plain) is { Note: not null } one)
                {
                    run.At(0).World.Place(run.Team[0].Robot, run.At(0).Level.NearestWalked(new Vec2(one.Note.At.X, one.Note.At.Y)), 0);
                    Assert.Equal("Note scanned", run.ScanNote(run.Team[0]));
                    plain++;
                }
                if (!here.Any(h => h.Floor == 0 && h.Note.Note.Plain)) empty++;
                c = Career.Read(c.Settle(job, run, new[] { 0 }, _ => 0).Next.Write())!;
                Assert.True(c.StateOf(job.Place.Id).Letters!.Count(id => NoteBook.Find(id)!.Plain) <= Plot.PlacesIn(planned));
            }
            _out.WriteLine($"> {planned} floors: {plain} read on the first, {empty} runs with none left there");
            Assert.Equal(2, plain); // (two of a bunker's letters lie on the first floor)
            Assert.True(empty >= 3);
            // nothing lies in two places
            var all = c.Offers().Where(o => c.StateOf(o.Place.Id).Runs == 0).SelectMany(o => o.Where.Notes).Where(id => NoteBook.Find(id)!.Plain);
            Assert.DoesNotContain(all, id => c.Places.Any(p => p.Letters!.Contains(id)));
            // a save of before this was kept: a bunker somebody was in often has nothing more to tell
            Career old = home with { Places = new[] { new PlaceState(home.Offers()[which].Place.Id) { Runs = 5, Reached = 1 } } };
            Assert.DoesNotContain(old.Offers()[which].Where.Notes, id => NoteBook.Find(id)!.Plain);
        }
    }
}
