# Saves

Three slots, at any time: in the pause menu of a run (Esc, SAVE · LOAD), in the depot (S) and, to load only, in the main
menu (L). A slot in use is written over with a second press; so is giving up the run or the career being played.
A run that was loaded starts paused: P goes on.

A career still keeps itself up to date in `career.json` as before. A slot is a copy of it from one moment, with the run
that was under way. Loading puts that copy in its place.

NEW CAREER, in the same window, erases one career and puts a new one there, with a second press: the one being played (its maps
too; the depot opens with the new one) or the one in a slot. The others stay as they are. During a run only the slots have it.

## What a save is

`user://saves/slot1.save` to `slot3.save` (`--saves=folder` on the command line), each a zip (`sim/Play/SaveArchive.cs`):

| Part | What | Written by |
|---|---|---|
| `about.json` | the line the slot shows | `Main` |
| `career.json`, `maps/*.map` | the career and its maps of earlier runs | `CareerFile` |
| `job.json` | which contract of the career the run is for, which units went | `Main` |
| `run.json` | the run (`RunState`) | `Expedition.Save`, `World.Save` |
| `screen.json` | what only the operator's screen has: marks of things put down, the fibre's line, gait | `LevelDebugView.Saving.cs` |
| `stations/<unit>-<floor>.rec` | what a unit's base station received, and how it lies | `BaseStation.Save` |

It is not a picture of the memory but what the run is made of. The levels are generated again from the seed and changed
as they were; the maps are made again from the record. So a save stays small (about 1 MB per unit and minute of driving with a
lidar) and an old one can be read after the code has changed, as long as the generator gives the same level for a seed.
**A change to the generator moves walls under old saves of runs** (careers have the same trouble). When a file can no longer
be understood, raise `RunState.Current`, `SaveNote.Current` or the station's magic number: it is then refused, not misread.

A file is read whole and checked before anything that is there now is touched. A new save is written beside the old one
and takes its place when it is complete.

The career in it has the tech tree (what is unlocked), every machine's own tuning and the scanned plans; a run has the archive
cabinet, how far it is read, the transmitter and the training lessons done. A run of a career also has the depot's upgrades: before
2026-12-25 a loaded one had lost them.

Names in the files are the English ones whatever language is chosen, so do not rename a difficulty, unit or item without
taking care of old files.

What an arm has in its basket (`BodyState.Spares`, with what is left in each) and what was put down on a floor
(`FloorState.Dropped`) are kept too, the latter also between the runs of a career. Older files have neither and still open.
Lines are part of the floor (`FloorState.Lines`): a floor below names the one it hangs on by number. A unit has only the number of
the line it pays out and closed spools (`BodyState.Spools`); a fibre out of a save before v0.9.0 is turned into a line.

## What is not kept

What is over in a second or two:

- a grenade in the air, blast smoke, sounds on their way;
- the arm's job (it has to be started again), a leg's step (a unit stands again in its stance), a scan spin;
- packets on the air, and a turn on the spot that is not registered on the map yet;
- the explorer's plan (I has to be pressed again) and the event log;
- of the pictures the last 40 and all in which something was recognised (`BaseStation.StillsKept`);
- the numbers of the pictures: a camera counts from 1 again;
- the state of the random number streams: a run goes on differently than it would have without the save, but the same way
  every time it is loaded.

A unit that lay on its side when it was saved lies there again, and one that was towed or carried still is.

## Tests

`RunSaveTests` (a run saved, taken up and saved again is the same; two floors, loads, wrecks, towing, lift), `StationSaveTests`
(the map is there again, a unit goes on with it), `SaveArchiveTests` (broken files are refused, none throws).
In the game: `--save=2@8` saves into slot 2 after 8 s, `--load=2` goes straight into a slot.
