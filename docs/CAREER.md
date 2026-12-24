# Career

Main menu → DEPOT · CAREER (C). The save is `user://career.json` (`--career=file` uses another one); delete it to start
over. The rules are in `sim/Play/Career.cs`, the screen in `game/src/Menu/Depot.cs`.

## The map
The depot shows the country round it (`Region`, 14 bunkers, made from the career's seed). At first three of them are known. The
way to the others is in boxes of papers that lie in the bunkers, on the target's level or below it: R reads them.

Four known bunkers at most have a client at a time; the others can be visited too, for finds, plans and papers. What was done
in a bunker stays done: doors, holes, wires, what was taken, relays left standing, units left behind, and the map, which is
shown dimmed until somebody sees better. Creatures have moved. Lost units lie where they were lost and can be towed home.

## A run
1. Choose a bunker (arrows or a click). The text says what the client wants, what it takes, and what those who were there spoke
   of: always true, never everything.
2. Choose a unit and what it takes along (anything the depot has, up to what the unit carries), and more units if there are any.
   The depot remembers what each unit took last time.
3. Do the job on the target's level. The freight lift (R, stand on it) goes down and up. Once the job is done it also goes one level
   further, to one that is on no plan: more finds, three times the price for the plan, and everything there is awake sooner.
4. Bring a unit back to the way in. The first time hands over the finds, takes a wreck off the strap and changes the pack; the second
   pulls the unit out.

| Job | Done when | Takes |
|---|---|---|
| Cabinet | swept, and 40 m² mapped round it | lidar or laser |
| Survey | 80 % of the floor one can reach is on the map | lidar or laser |
| Recover | the foreign unit is at the way in | arm |
| Black box | the recorder (2 kg) is at the way in | arm |
| Power | both switches are closed (R). Then nothing sleeps any more | |
| Evidence | a still on which the recogniser is 65 % sure of something hostile | camera |

## Unrest (hidden; do not tell players the numbers)
Every floor has a level of 0 to 100 (`Unrest`). It starts at 0 to 48 by difficulty, 8 more for each level down.

| | |
|---|---|
| Being there | +1 a minute |
| Nothing louder than steps for 20 s | -3 a minute |
| Steps | next to nothing, about +2 a minute for a walker that never stops; wheels less |
| Dragging, a rusted door, a sounder | a little each time |
| Shot, blast | +8, +20 |
| Job done | at least 60, power on: at least 80 |

Below 30 they sleep and wake only when somebody is close. From 30 they roam, and doors nobody touched stand open. From 60 they go
where the noise was. At 85 they hunt for a minute and a half: what is shut in opens doors or batters a welded one down. Then it falls
to 40 and they keep away for a while. What gives it away: pipes, steel, thuds, the hum, and a radio that gets worse from 50 on.

## Data that should not be there (hidden as well)
Each once on a floor at most, and only when it is not quiet (`World.AddHaunt`). A call sign that belongs to nobody is exactly where
the nearest creature is. A still that no unit took was taken from where a creature stands. Between two visits a passage may have
been walled up, never the only way to anything, and gone the next time.

A unit on the arm's tow strap comes along in the lift and out of the way in, also a wreck: it is not lost then, only in
need of a repair (5 % whole).

There is no second try: T does nothing, and whoever is below when the operator walks away is lost.

## Money
| | |
|---|---|
| Target done and somebody came back | the contract's pay |
| Target done, nobody came back | half of it |
| Plan | 0.5 for every new square metre of floor on the map, 1.5 on a level that is on no plan, also after a failure |
| Finds | their value, once handed over at the way in |
| Everybody home (two levels or more) | a tenth of the pay on top |
| Repair | 60 % of the unit's price for all of its damage, in proportion |

Equipment (`PackItem`) and improvements are bought once and are there for every unit; the small instruments and decoys are free.
In a save from the time of the kits, the items of the kits bought stay bought. Units are bought one by one. The depot never stands
empty: when the last one is lost it lends an old rover.

## Keys that came with it
U lift, way in · Tab other unit · R arm (with several things in reach: Insert, Home, Page Up, Delete, End, Page Down choose, R or Esc closes) · 6 breaching charge · 7 let the fibre go · 8 sounder · 9 flashbang ·
0 0 grenade · J utility pack · N back along its own track · I scout explores by itself · O big unit picks up or sets down a small one. The LOAD row of the telemetry shows what the unit has.

## Traps that end a run
A tripwire is tied to a mine. A third of a second after the click it destroys any unit that pulled it, plating or not. Only
the heavy unit survives one, badly damaged. Look for the wire, cut it with the arm (R), blow it up from afar, or fly over it.

## What lives there
| | Does | Against it |
|---|---|---|
| Stalker | hides, peeks, strikes when its patience is over | watch it; strobe |
| Spider | hangs over a passage and drops on what goes under it | look up with the lidar: found out, it leaves |
| Swarm | many small ones; gnaw at the unit and the fibre | light: LED, strobe, flashbang |
| Husk | slow, comes straight on, strikes hard, takes three shots | outrun it; explosives |

Calm has stalkers only on the top level. Every step of difficulty and every level down adds one more of the others.
