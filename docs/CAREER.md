# Career

Main menu → DEPOT · CAREER (C). The save is `user://career.json` (`--career=file` uses another one); delete it to start
over. The rules are in `sim/Play/Career.cs`, the screen in `game/src/Menu/Depot.cs`.

## A run
1. Take one of three contracts: one, two, or three and more levels. They get harder and pay more with every second one done.
   They stay the same until a run was played.
2. Choose a unit and what it takes along (anything the depot has, up to what the unit carries), and more units if there are any.
   The depot remembers what each unit took last time.
3. The target is the cabinet on the lowest level. The freight lift (U, stand on it) goes down and up.
4. Bring a unit back to the way in. U hands over the finds and changes the pack; U again pulls the unit out.

A unit on the arm's tow strap comes along in the lift and out of the way in, also a wreck: it is not lost then, only in
need of a repair (5 % whole).

There is no second try: T does nothing, and whoever is below when the operator walks away is lost.

## Money
| | |
|---|---|
| Target done and somebody came back | the contract's pay |
| Target done, nobody came back | half of it |
| Plan | 0.5 for every square metre of floor on the map, also after a failure |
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
