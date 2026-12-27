using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Play;

/// <summary>A run put into a save at any moment, and taken up again from it (docs/SAVES.md).</summary>
public sealed partial class Expedition
{
    public RunState Save()
    {
        var hauled = new List<string>();
        foreach (SalvageKind k in _hauled) hauled.Add(k.Name);
        var floors = new List<SiteState>();
        foreach (Site? s in _sites) if (s is not null) floors.Add(s.Save());
        var notes = new List<string>();
        foreach (Site? s in _sites) if (s is not null) foreach (LaidNote n in s.Notes) if (n.Seen) notes.Add(n.Note.Id);
        return new RunState
        {
            Noted = _noted.ToArray(), Practised = Practised, NotesSeen = notes,
            Stock = Stock?.Items, Setup = SetupState.Of(Setup), GoalMet = GoalMet, Deepest = Deepest, Hauled = hauled, Read = _read.ToArray(), Floors = floors,
            Team = _team.ConvertAll(Save), Wrecks = _wrecks.ConvertAll(Save),
        };
    }

    private UnitState Save(TeamUnit u)
    {
        var floors = new List<int>(u.Bodies.Keys);
        floors.Sort();
        var bodies = new List<BodyState>();
        foreach (int f in floors) bodies.Add(u.Bodies[f].Save() with { Floor = f });
        return new UnitState(u.Site.Floor)
        {
            Out = u.Out, Carrier = u.Carrier?.Index, Towing = u.Out ? null : Towed(u)?.Index, Bodies = bodies,
            Lift = u.Ride is var (to, done, from) ? new LiftState(to, done, from) : null,
        };
    }

    /// <summary>The run again.</summary>
    /// <param name="kinds">Every unit there is, with those of the workshop.</param>
    /// <param name="why">Null, or why it cannot be taken up.</param>
    public static Expedition? Resume(RunState s, IReadOnlyList<UnitKind> kinds, out string? why)
    {
        PlaySetup? setup = s.Setup.Build(kinds, out string? missing);
        why = missing is null ? null : $"design {missing} not found";
        if (setup is null) return null;
        why = "damaged file";
        if (s.Team.Count != setup.Team.Count) return null;
        var there = new HashSet<int>();
        foreach (SiteState f in s.Floors) if (f.Floor.Floor < 0 || f.Floor.Floor >= Math.Max(1, setup.Floors) || !there.Add(f.Floor.Floor)) return null;
        var all = new List<UnitState>(s.Team);
        all.AddRange(s.Wrecks);
        foreach (UnitState u in all)
        {
            bool here = false;
            foreach (BodyState b in u.Bodies)
            {
                here |= b.Floor == u.Floor;
                if (!there.Contains(b.Floor)) return null;
            }
            if (!here || u.Carrier is < 0 || u.Carrier >= s.Team.Count || u.Towing >= s.Team.Count || u.Towing < -s.Wrecks.Count) return null;
        }
        var run = new Expedition(setup, s);
        if (run._wrecks.Count != s.Wrecks.Count) { why = "design of a wreck not found"; return null; }
        why = null;
        return run;
    }

    private Expedition(PlaySetup setup, RunState s)
    {
        Setup = setup;
        _sites = new Site?[Math.Max(1, setup.Floors)];
        // the floors first, each with its own clock, from the top as they were found
        var floors = new List<SiteState>(s.Floors);
        floors.Sort((a, b) => a.Floor.Floor.CompareTo(b.Floor.Floor));
        foreach (SiteState f in floors) { At(f.Floor.Floor).Resume(f); _sites[f.Floor.Floor]!.World.HangLines(LineOf); }
        (GoalMet, Deepest) = (s.GoalMet, s.Deepest);
        if (s.Stock is { } shelves) Stock = new Stock { Items = new(shelves, StringComparer.Ordinal) };
        _read.AddRange(s.Read);
        _noted.AddRange(s.Noted);
        foreach (var (kind, n) in s.Practised) Practised[kind] = n;
        foreach (Site? f in _sites)
            if (f is not null) foreach (LaidNote n in f.Notes)
            {
                (n.Seen, n.Read) = (Has(s.NotesSeen, n.Note.Id), Has(s.Noted, n.Note.Id));
                if (!n.Read || n.On is not { } body) continue;
                body.Keeps = false;
                f.World.Forget(body);
            }
        static bool Has(IReadOnlyList<string> l, string id) { foreach (string x in l) if (x == id) return true; return false; }
        foreach (string name in s.Hauled)
            if (name == Site.Recorder.Name) _hauled.Add(Site.Recorder);
            else foreach (SalvageKind k in SalvageKind.All) if (k.Name == name) { _hauled.Add(k); break; }
        foreach (Crew c in setup.Team)
            _team.Add(new TeamUnit { Kind = c.Unit, Outfit = setup.OutfitOf(c), Hopper = setup.HopperOf(c), Radio = setup.RadioOf(c), Condition = c.Condition, Name = c.Name, Index = _team.Count, Site = _sites[s.Team[_team.Count].Floor]!, Out = s.Team[_team.Count].Out });
        if (_wrecks.Count != s.Wrecks.Count) return;

        // the units floor by floor, in the order their radios came onto its network: the relays go by that number
        foreach (Site? site in _sites)
        {
            if (site is null) continue;
            var here = new List<(TeamUnit Unit, BodyState Body)>();
            for (int i = 0; i < _team.Count; i++) foreach (BodyState b in s.Team[i].Bodies) if (b.Floor == site.Floor) here.Add((_team[i], b));
            here.Sort((a, b) => (a.Body.Radio?.Number ?? 0) != (b.Body.Radio?.Number ?? 0) ? (a.Body.Radio?.Number ?? 0).CompareTo(b.Body.Radio?.Number ?? 0) : a.Unit.Index.CompareTo(b.Unit.Index));
            foreach (var (u, b) in here) site.World.Resume(Make(u, site, new Vec2(b.At.X, b.At.Y)), b);
            for (int i = 0; i < _wrecks.Count; i++)
                foreach (BodyState b in s.Wrecks[i].Bodies)
                {
                    if (b.Floor != site.Floor) continue;
                    TeamUnit w = _wrecks[i];
                    if (!w.Bodies.ContainsKey(b.Floor)) Lay(w, site, new Vec2(b.At.X, b.At.Y), b.Attitude.Yaw);
                    site.World.Resume(w.Bodies[b.Floor], b with { Limp = true });
                }
        }
        for (int i = 0; i < _wrecks.Count; i++) (_wrecks[i].Site, _wrecks[i].Out) = (_sites[s.Wrecks[i].Floor]!, s.Wrecks[i].Out);

        // who is not there: gone to another floor, out, or on somebody's back
        for (int i = 0; i < _team.Count; i++)
        {
            UnitState was = s.Team[i];
            TeamUnit u = _team[i];
            if (was.Carrier is int on) (u.Carrier, u.ChargedAt) = (_team[on], u.Site.World.Time);
            if (was.Lift is { } l) u.Ride = (l.To, l.Done, l.From);
        }
        void Absent(TeamUnit u)
        {
            foreach (Site? site in _sites)
                if (site is not null && u.Bodies.TryGetValue(site.Floor, out IRobot? body) && (u.Out || u.Carrier is not null || !ReferenceEquals(u.Site, site))) site.World.Leave(body);
        }
        foreach (TeamUnit u in _team) Absent(u);
        foreach (TeamUnit u in _wrecks) Absent(u);
        foreach (TeamUnit u in _team) if (!u.Out) Ride(u);
        for (int i = 0; i < _team.Count; i++)
            if (s.Team[i].Towing is int t && !_team[i].Out && _team[i].Robot is WalkerRobot { Limp: null } w)
            {
                TeamUnit behind = t >= 0 ? _team[t] : _wrecks[-1 - t];
                if (!behind.Out && ReferenceEquals(behind.Site, _team[i].Site)) behind.Site.World.Hitch(w, behind.Robot);
            }
    }
}
