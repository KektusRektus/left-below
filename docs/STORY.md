# The story in the notes

(Spoilers for the texts are in `story/notes/`, not here.)

Every career has one thing that ended the garrison. Which one follows from the career's seed (`Plot.CauseOf`) and is told to nobody.
The operator finds out from what the garrison wrote: notes that lie in rooms and that some of the dead have on them. They are no
part of any job and pay nothing.

## How they come
| Level | What lies in the bunkers | Opens the next one |
|---|---|---|
| 1 before it | from all branches, so nothing is given away | 8 read (`Plot.Premonitions`) |
| 2 while it happens | 80 % the true branch, else a wrong lead (`Plot.Bias`) | 4 read of the true branch (`Plot.Proofs`) |
| 3 after | the true branch only, one a run, in order; the last on whoever got furthest in | the end |

A bunker has one letter for each planned floor and one more (`Plot.PlacesIn`), and never gets others. At most `Plot.PerRun` unread ones lie
there at a time. Each has one place, which follows from the bunker's seed and the letter alone, so an unread one lies there again next time,
and one that was read is gone for good. No letter lies in two bunkers. Which ones a bunker had is kept in `PlaceState.Letters`; who wants more
of the story goes somewhere new. The last page of a story lies on the floor of the job. The odd branch, *the count*, is true in about one career in ten (`Plot.Rare`) and never appears as a wrong lead.

## The operator's own story
Beside the five there is a sixth file, `6-operator.md` (`Cause.Operator`), the same in every career and read in its order, one
after the other (`Plot.Own`). It says why every bunker on the map had the same garrison and why somebody sits in a vehicle and
sends machines down. What has `found: depot` is mail: it lies in the depot after the next run and opens by itself. The others lie
below, one a run, on top of the two of the story. It opens nothing of the other story and waits for nothing in it.

The short of it, for whoever writes more: the bunkers are fourteen posts of one Line (the small observation posts, OP, belong to them). Names are kit, the same fifty-seven at every
post, so that whoever listens hears one garrison. So the dead of all bunkers may have the same names and are not the same people.

The truth is for the player alone. No client asks for it, and there is no report to fill in.

## In a run
The camera's recogniser frames a note (NOTE); any unit that has one before it within 2.5 m, or a camera within 6 m, puts it on the
map in its own colour. From 1 m away: action menu (R), *scan note*. It goes over the radio at once, so it is kept even when the
unit is lost. The run stands still while it is read. After that nothing
attacks for 75 s (`World.Hush`). Older ones: pause menu and depot, *notes*. One of the dead with an unread note
on it never vanishes.

## Writing them
One file for each branch in `story/notes/`, both languages side by side; they are built into the game, nothing else has to be
changed. `NoteBook.Read` explains the form:

```
### war-1-1                  branch-level-number, the number says the order at level 3
form: Letter, not sent · by: Pvt. T. Beck · found: on a body, breast pocket · needs: ticks
CS: …
EN: …
```

- `form` and `by` need a Czech line in `game/lang/cs.txt`.
- `found`: anything with *body* is carried by one of the dead; else the words of `Note.Places` choose the kind of room.
- `found: depot` lies in no bunker (only in `6-operator.md`).
- `needs: ticks` or `turret`: not where only stalkers live.
- `{sent}`, `{back}`, `{below}`: how many units the operator sent, got back, left below.
- `NoteTests` checks that every branch has four or more at every level and that the last of level 3 is number 4.

Try one: `--depot --demo-mail` opens the depot with the newest note of the career; `--play --notes=war-1-1 --demo-note` stands a unit before it.
