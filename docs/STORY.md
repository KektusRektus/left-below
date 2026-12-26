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

`Plot.PerRun` notes lie in a bunker each run: the first on the way, the last on the floor of the job. One that is not read comes
again later. The odd branch, *the count*, is true in about one career in ten (`Plot.Rare`) and never appears as a wrong lead.

## In a run
The camera's recogniser frames a note (NOTE); any unit that has one before it within 2.5 m, or a camera within 6 m, puts it on the
map in its own colour. From 1 m away: action menu (R), *scan note*. It goes over the radio at once, so it is kept even when the
unit is lost. The run stands still while it is read. Older ones: pause menu and depot, *notes*. One of the dead with an unread note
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
- `needs: ticks` or `turret`: not where only stalkers live.
- `{sent}`, `{back}`, `{below}`: how many units the operator sent, got back, left below.
- `NoteTests` checks that every branch has four or more at every level and that the last of level 3 is number 4.

Try one: `--play --notes=war-1-1 --demo-note` stands a unit before it.
