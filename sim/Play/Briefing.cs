using System;
using System.Collections.Generic;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Play;

/// <summary>What is said about a bunker before anybody goes in: true as far as it goes, and never all of it.</summary>
public static class Briefing
{
    /// <summary>What the client wants, in a sentence.</summary>
    public static string Task(Contract c)
    {
        int level = c.Where.TargetFloor + 1;
        return c.Kind switch
        {
            JobKind.Own => "No active contract. Salvage, mapping and documents still pay.",
            JobKind.Cabinet => $"{c.Client}. Scan cabinet on level {level}, map 40 m² around it.",
            JobKind.Survey => $"{c.Client}. Map level {level}, 80 % coverage.",
            JobKind.Recover => $"{c.Client}. Recover disabled unit from level {level}. Tow required.",
            JobKind.BlackBox => $"{c.Client}. Recover flight recorder from level {level}, 2 kg.",
            JobKind.Power => $"{c.Client}. Restore mains on level {level}. 2 breakers. Expect attention.",
            JobKind.Clear => $"{c.Client}. Clear level {level}. Contacts on record: {c.Where.ContactsAt(c.Where.TargetFloor)}. Ammunition supplied at entry.",
            JobKind.Signal => $"{c.Client}. Unregistered transmission from level {level}. Find the source, map 60 m² around it{(c.Where.Wanted.Count > 0 ? ", log hazards" : "")}.",
            JobKind.Training => "Depot. Course for operators: movement, map, relays, targets, extraction. No hostiles, no losses.",
            _ => $"{c.Client}. Photographic evidence of one hostile, level {level}.",
        };
    }

    /// <summary>Two or three things the last ones there said. The rest one finds out.</summary>
    public static IReadOnlyList<string> Hearsay(Contract c)
    {
        PlaySetup s = c.Where;
        if (c.Kind == JobKind.Training) return new[] { "Nothing to report" };
        var known = new List<string>();
        var breeds = new HashSet<string>();
        int things = 0;
        for (int f = 0; f <= s.TargetFloor; f++)
        {
            foreach (Breed b in s.Others(f)) breeds.Add(b.Name);
            things = Math.Max(things, s.ThingsAt(f));
        }
        if (breeds.Contains(Breed.Rigger.Name)) known.Add("Scraping above ceiling panels");
        if (breeds.Contains(Breed.Tick.Name)) known.Add("Fibre severed in 10 places. Rodents ruled out");
        if (breeds.Contains(Breed.Loader.Name)) known.Add("Heavy footfall, slow, constant heading");
        if (breeds.Contains(Breed.Sentry.Name)) known.Add("IFF challenge on open channel. Origin below ground");
        if (things > 1) known.Add("Movement on two bearings at once");
        else known.Add("Footsteps. Stop when crew stops");
        if (s.Hazards.Count >= HazardLevel.Many.Count) known.Add("Tripwires at ankle height");
        if (s.Hazards.Count >= HazardLevel.Cursed.Count) known.Add("Compass drift, 360 degrees");
        if (s.Pits.Count >= PitLevel.Many.Count) known.Add("Floor collapsed in places");
        if (s.Debris.Factor > 1.5) known.Add("Rubble exceeds wheel clearance");
        if (s.Size.Rooms >= BunkerSize.Large.Rooms) known.Add("No radio past the third wall");
        var rng = new Rng(unchecked(s.Seed * 17 + 3 * s.Job + 1));
        var said = new List<string>();
        int n = Math.Min(known.Count, 2 + (rng.NextDouble() < 0.3 ? 1 : 0));
        while (said.Count < n)
        {
            int k = (int)(rng.NextDouble() * known.Count);
            said.Add(known[k]);
            known.RemoveAt(k);
        }
        return said;
    }
}
