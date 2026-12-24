using System;
using System.Collections.Generic;
using Saltopto.Sim.Creatures;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Missions;
using Saltopto.Sim.Numerics;

namespace Saltopto.Sim.Play;

/// <summary>What is said about a bunker before anybody goes in: true as far as it goes, and never all of it.</summary>
public static class Briefing
{
    /// <summary>What the client wants, in a sentence.</summary>
    public static string Task(Contract c)
    {
        int level = c.Where.TargetFloor + 1;
        return c.Kind switch
        {
            JobKind.Own => "Nobody asks for anything there now. Finds, plans and papers still pay.",
            JobKind.Cabinet => $"{c.Client}: a cabinet on level {level}. Find it, sweep it, and map 40 m² round it.",
            JobKind.Survey => $"{c.Client}: a plan of level {level}, four fifths of it at least.",
            JobKind.Recover => $"{c.Client}: one of their units stayed on level {level}. Tow it out.",
            JobKind.BlackBox => $"{c.Client}: a recorder from level {level}. It weighs 2 kg and somebody has to carry it.",
            JobKind.Power => $"{c.Client}: the current back on level {level}. Two switches in two rooms.",
            _ => $"{c.Client}: proof of what lives on level {level}. One still, clear enough to be sure.",
        };
    }

    /// <summary>Two or three things the last ones there said. The rest one finds out.</summary>
    public static IReadOnlyList<string> Hearsay(Contract c)
    {
        PlaySetup s = c.Where;
        var known = new List<string>();
        var breeds = new HashSet<string>();
        int things = 0;
        for (int f = 0; f <= s.TargetFloor; f++)
        {
            foreach (Breed b in s.Others(f)) breeds.Add(b.Name);
            things = Math.Max(things, s.ThingsAt(f));
        }
        if (breeds.Contains(Breed.Spider.Name)) known.Add("scratching in the ceiling");
        if (breeds.Contains(Breed.Swarm.Name)) known.Add("a cable they laid came back chewed through in ten places");
        if (breeds.Contains(Breed.Husk.Name)) known.Add("something heavy that walks slowly and does not turn round");
        if (things > 1) known.Add("steps in two places at once");
        else known.Add("steps that stopped whenever they stopped");
        if (s.Hazards.Count >= HazardLevel.Many.Count) known.Add("wires at the height of an ankle");
        if (s.Hazards.Count >= HazardLevel.Cursed.Count) known.Add("compasses that go round");
        if (s.Pits.Count >= PitLevel.Many.Count) known.Add("floors that have fallen through");
        if (s.Debris.Factor > 1.5) known.Add("rubble higher than a wheel");
        if (s.Size.Rooms >= BunkerSize.Large.Rooms) known.Add("a radio that was gone behind the third wall");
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
