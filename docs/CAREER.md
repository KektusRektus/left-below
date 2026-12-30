# Career

Main menu → DEPOT · CAREER (C). The save is `user://career.json` (`--career=file` uses another one); delete it to start
over. The rules are in `sim/Play/Career.cs`, the screen in `game/src/Menu/Depot.cs`.

## The start and the training site
A new career has a bare hopper (it carries 30 g), two relays and the training site next to the depot. The relays are the one
thing besides the hopper because no target in any bunker is within reach of the radio at the entry.

The **training site** (`Mission.Course`, `Drill`) is a small bunker with nothing alive in it, no traps, no bodies and no losses. Nobody's
own units go there: the depot lends a tracked one with a camera and a microphone (`Drill.Loan`), which does not fall over. An instructor
talks the operator through it (`LessonPlate`), one thing at a time: the empty map, the model of the drone, the mouse, turning, driving,
the camera, sending the unit with a right click, a relay, the tool bar, taking scans back, the cabinet, the way out. A line goes on with ENTER, or when what it asks for is
done; what was done before it was asked for is read all the same. Until the model appears nothing runs. From then on the instructor's own
small drone follows the unit (`EscortPlate`): the unit as it really is, in the middle of the picture, seen from the side the map is seen from. It
exists only here. The course can be repeated; it pays once. A new career opens with it chosen, and with nothing else on the screen to decide.

## The tech tree
T in the depot (`sim/Play/TechTree.cs` for the data, `game/src/Menu/TechScreen.cs` for the screen). Every box is one of these:

| Kind | What unlocking gives |
|---|---|
| Unit | one of the kind stands in the depot, more can be bought |
| Item | equipment for every unit that can carry it |
| Upgrade | relays, fibre, basket, arm speed: of all units, step by step; spare ammunition |
| Basket | batteries S, M and L; with "spare ammunition" also what the unlocked weapons fire |
| Arm firmware | an arm does one kind of job by itself (below) |
| Machine tuning | the right to fit a step of cells, plating, drive, efficiency or quiet drive |
| Team | two, three, four units in one run |

**Arm firmware** (`sim/Play/Firmware.cs`): taking apart each of the six kinds of machine, cutting a wall, a door circuit, changing a battery, loading, repairing. A
box can be bought once the same was done by hand three times (a wall: five). Practice is counted on every run that ends, and in a save in the middle of one.

**The lidar** is a part like others since v0.17.0 (box "lidar", 0.18 kg): every unit with a place for it can take one. Without it a unit costs 40 less, its battery
lasts about twice as long, and its map comes from the dToF alone. An arm hides a part of its view. Units and runs from older saves keep theirs.

**Machine tuning** (`sim/Play/Tuning.cs`) is then paid for machine by machine, under the unit chosen in the depot: of two tracked
units one can be the quick one. It stays with that machine and is lost with it.

**Berths.** The heavy walker has two, the tracked and the six-legged unit one each: hoppers and scouts of the depot can be put there before the
run (BERTHS under the unit, `Boarding`). They take no place in the team, only the most of four units in one run holds for all. O sets them down below and
takes them up again; on the back they are charged.

**Plans.** Eight boxes nobody sells (`TechTree.Hidden`: flamethrower, autoloader, sounder, cells 3, grenade launcher, turret,
plating 3, heavy walker). Their drawings are in archive cabinets, one in each of the eight bunkers after the first three (`TechTree.ArchiveAt`), the better the
further away. Whoever scans the cabinet (laser, lidar or dToF) and brings a unit back has the plans; the box is then paid for like any other. On a cabinet job it is the target's own
cabinet; on any other job a second one, optional and with its direction in the list.

After each unlocking a card says what the thing is in plain words, how to use it with its keys, and which jobs it opens. The texts are
`Guide` (use) and `Primer` (what it is, one strength, one weakness; also shown when the mouse rests on a module, see docs/UI.md).

**Jobs follow the tree.** A client offers only what the depot could do: no photographs without a camera, no recovery without
an arm, no clearing without a weapon, no hazard logging without the instrument for it.

Careers from before the tree keep everything they had (`Career.BeforeTheTree`), a full team too.

**Three arms.** The small one opens doors, carries and repairs. After it come the dismantling arm (tracks, hexapod, heavy: takes machines apart, carries 4 kg)
and the concrete saw (heavy and tracks: a way through any wall, quickest where a doorway was bricked up). On tracks it stands on a frame, leaves no
payload for anything but a camera, and a wall costs a fifth of the battery or more, against a tenth of the heavy unit's. The saw also cuts up everything that stands about, and its shears take the legs off it. They also cut rebar traps and vines, the cutters of
the dismantling arm only vines. A unit has one of them; contracts that ask for an arm mean one that can carry.
After the rangefinder comes the wall scanner.

## The stores
A box of the tree says *what may be bought*; what there is lies in the stores (`Stock`, screen **I**), by the piece (`Supply`: modules,
batteries, ammunition in single rounds, and what is used up below). The first piece comes with its box, a weapon with something to fire.
Selling pays half. Relays are not counted: they are issued with the radio.

- A unit goes in with what it takes off the shelves. A module that is missing has to be bought or taken off first (one key buys all that is
  missing for the team); a weapon may go in with fewer rounds.
- At the entry batteries are swapped as before, but what was fired, thrown or set down comes off the shelves too, as long as there is any
  (`Expedition.Stock`, kept in saves).
- After the run everything the units that came out have on them goes back (`Expedition.On`): modules, the rounds left, batteries. A lost unit takes
  its things with it; a wreck brought home brings its modules back.
- The training ground, the lab and a quick run count nothing (`PlaySetup.Stock` is null).
- Careers from before the stores get what all their units took along last time, one of everything unlocked at least, and a full load
  (`Career.Stocked`).

## What a bunker tells

Each bunker has one ending of the notes to show (`Fate`): who lies where, what they have on, the colours, what is on the walls and on the floor.

| `Fate` | The dead | Walls | What else |
| --- | --- | --- | --- |
| Fire (siege) | in bunks, at tables, round the larder; coats | ochre over dark green | empty tins, sandbags, days in fives |
| Gas | masks on, on the way out, a heap at the gate | mint over dark green, residue near the floor | used filters, water nobody drank, lime at the doors |
| Fever | along the walls, one behind the other, eyes bandaged; nobody at the gate | white over sea green, rubbed off at the height of a hand | cots, buckets, a dashed line down the middle of the way |
| Machines | laid out in beds, upright on chairs, nobody on the floor | light grey over fresh green, inventory numbers | boots in rows, served tins |
| Count | sitting in the corners, facing the room | faded, much of it gone | 58 strokes; some arrows lead the wrong way |

The first three bunkers show three of them, one is what happened in this career. Later about six in ten show the true one, and all new ones from
story level 3 on. The notes found in a bunker lean towards what its rooms show. A bunker that was visited keeps its look (`PlaceState.Fate`).

## The map
The depot shows the country round it (`Region`, 14 bunkers, made from the career's seed). At first three of them are known. The
way to the others is in boxes of papers that lie in the bunkers, on the target's level or below it: R reads them.

Besides them ten small **observation posts** (OP and a number, `Region.Posts`) lie near the depot: one level, short ways, for units that have
neither a fibre nor a cable yet. The operator always knows of the next two nobody has been in, and the nearer one has a client, so an early
career is not the same three bunkers over and over. They are drawn from the same seed after the fourteen, which stay as they were in older careers.

Four known bunkers at most have a client at a time; the others can be visited too, for finds, plans and papers. What was done
in a bunker stays done: doors, holes, wires, what was taken, relays left standing, units left behind, and the map, which is
shown dimmed until somebody sees better. The machines have moved. Lost units lie where they were lost and can be towed home.

## A run
1. Choose a bunker (arrows or a click). The text says what the client wants, what it takes, and what those who were there spoke
   of: always true, never everything.
2. Choose a unit and what it takes along (anything the depot has, up to what the unit carries), and more units if there are any.
   The depot remembers what each unit took last time.
3. Do the job on the target's level. The freight lift (R, stand on it) goes down and up. Once the job is done it also goes one level
   further, to one that is on no plan: more finds, three times the price for the plan, and everything there is awake sooner.
4. Bring a unit back to the way in, before the gate in the first room. The grate behind the gate is locked: nothing walks out, the crew lets units out. The first time hands over the finds, takes a wreck off the strap and changes the pack; the second
   pulls the unit out.

| Job | Done when | Takes |
|---|---|---|
| Cabinet | swept, and 40 m² mapped round it | lidar or laser |
| Survey | 80 % of the floor one can reach is on the map | lidar or laser |
| Recover | the foreign unit is at the way in | arm |
| Black box | the recorder (2 kg) is at the way in | arm |
| Power | both switches are closed (R). Then nothing sleeps any more | arm |
| Clear the floor | nothing hostile is left on the floor. The last contact's rough place is told | a weapon |
| Signal | the transmitter is found and identified (R beside it), 60 m² are mapped, and the hazards asked for are logged with the right instrument (three readings each) | nothing; instruments only if hazards are asked for |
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
the nearest machine is. A still that no unit took was taken from where a machine stands. Between two visits a passage may have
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

Equipment (`PackItem`) and upgrades are bought once, in the tech tree, and are there for every unit. Units are bought one by one. The depot never stands
empty: when the last one is lost it lends an old rover.

## The basket
A unit with an arm has a basket of 2.5 kg (0.8 more with every upgrade). Finds, spare batteries and spare ammunition share it,
so what is taken along costs room for salvage; it does not count as payload, but its weight slows the unit.

- **Batteries** come in three sizes (S 0.02 kg: hopper, scout; M 0.3 kg: walker, rover, biped; L 0.6 kg: tracks, hexapod, heavy).
  Changing one takes 4 s at arm's length, on another unit or on the arm's own one. The states of charge change places: the
  empty one is in the basket afterwards. A unit whose battery went flat wakes up.
- **Ammunition**: shells, turret belt, grenades, flamer tank, mines, charges, decoys, flashbangs. A box fills a weapon up as far
  as it goes and keeps the rest.
- **B** opens the basket. Choose a thing, then what to do with it: into a unit, or put it down. **R** picks up what lies there.
- What was put down stays where it is, for the next run into the same bunker too. Lidar and camera see it.
- At the entry the unit gets again what it came with, full.

In code: `SpareKind` (`sim/Robots/Payloads/Spare.cs`), `World.Drop/UsesOf/Use` (`sim/WorldCargo.cs`).

## Spools: fibre and power cable
Both work the same way (`Line`, `sim/WorldLines.cs`). A spool unrolls behind its unit from the entry and is never wound back.

| | Fibre | Power cable |
| --- | --- | --- |
| Who pulls it | any unit but the hopper and the scout | tracks, hexapod, heavy |
| The unit on it | perfect link | uses nothing of its battery |
| The end, on the unit or on the floor | as good as the entry antenna | a field of 1.5 m: whoever lies folded there charges 0.8 % a second, batteries in its basket too. A flat unit wakes up |
| Price of a run | 25 | 40 |

- **7** (cable: **Shift+7**, both also under **R**) puts the end down, or takes one that lies within 0.9 m. When the spool is empty that happens by itself.
- A ride **down** takes 8 m off the spool; with less than that the end stays above. Going **up**, the end stays below.
- Blasts, shutting doors and creatures cut both, a cable less easily. Everything beyond the cut is dead, on lower floors too.
- On the floor both can be seen, by cameras too: the fibre as a thin pale thread, the cable orange with a light every metre as long as it
  carries power (`StrandLook`). On the map they lie where the unit believed it was.
- After the run the lines stay in the bunker and go on working, but the spools are used up: the next run needs new ones. They
  are paid for at Deploy (`Career.Provide`); the training ground gives them.
- The **reconnector** (900 scrap, the dearest box of the tree) connects a spool to an end that lies there, or to a cut. With it, a
  new spool stays closed if a line of its kind is in the bunker already, and after a cut the rest on the spool is not lost.

## Keys that came with it
U lift, way in · Tab other unit · R arm (with several things in reach: Insert, Home, Page Up, Delete, End, Page Down choose, R or Esc closes) · B basket · 6 breaching charge · 7 fibre end, Shift+7 power cable end · 8 sounder · 9 flashbang ·
0 0 grenade · J utility pack · N back along its own track · I scout explores by itself · O big unit picks up or sets down a small one. The LOAD row of the telemetry shows what the unit has.

Walking machines: **Shift** runs, **Ctrl** crawls, **Space + W** climbs, **Shift + Space + W** leaps up, both jump down at an edge, **Ctrl + Shift**
forces a step the unit refuses, G keeps one gait, H raises it. All others: **Ctrl** drives slowly. The hopper: Shift full stride, Ctrl small hops.

## How they walk
All of it is physics: feet push on the floor, joints have their limits, and who comes down badly tumbles and gets up again.

- **Ground.** What the depth sensors saw round the unit is kept for a while (`GroundMemory`). Feet look for a level spot in it, the steps get
  higher and the body rises before the rubble comes. What a foot found counts for more than what was seen, and where nothing is known the ground
  goes on as the last four feet found it (`FeltFootholds`). A ray that goes on down past an edge says that there is a hole, though the bottom of it is
  in the shadow. Nothing of this is the truth of the level: what a walker neither saw nor felt, it does not know.
- **Reflexes.** A foot that runs into something is pulled up along it, one that finds nothing reaches down up to 13 cm and the body follows. A foot
  that slides tells how slippery it is here, and the unit speeds up, turns and brakes no harder than that lets it. Three seconds later it has forgotten.
- **Gaits.** Crawl, walk, trot and, for the four-legged, a gallop. The small walker has a joint in its back with three axes, like the Cheetah of
  Boston Dynamics: it tucks and stretches in the gallop, bends in corners and twists on uneven ground. All knees point back.
- **Speed.** Nothing on the ground slows it down, only a wall or a hole it knows of. Walking it stops at any edge it can see. At a run it often sees an edge
  too late, and backwards it sees nothing: that is the operator's risk. An edge it has been to it keeps for two minutes. Sharp bends, a heavy load and a
  slippery floor still cost speed, that is physics.
- **Climbing.** Up on the hind legs, forelegs on the edge, pull, hind legs after. The movements were learned by trial for each height (`ClimbSchool`).
- **Leaping.** A plan says how hard each leg pushes and for how long (`LeapPlan`), from the weight of the unit and what the legs can do.
- **Learning.** The gallop and the climbing were learned in the simulation (`sim/Learning`, `tools/LearnGait`) and are fixed numbers in the game. Nothing is
  learned while playing, so a seed gives the same run every time.
- **Wall feet** (tech tree) are the one exception to being an ordinary machine: a hexapod that has them walks on walls, for 2.6 times the power.

Labs to look at all this, scenes of their own, F6 in Godot: `RunLab` (a course), `ClimbLab` (obstacles), `LearnLab` (a class at school), `ReflexLab` (blind over steps, holes, oil; running at a wall and a hole), `LineLab` (spools).

## The signal
On a signal job every unit has a direction finder: a bar and a beep that grow with the strength. The transmitter sends on long
wave, so walls take only 0.4 of what they take from the units' own radio (`World`, beacon): with the full loss it could not be
heard from the next room, and there would be nothing to follow. Above -44 dBm the source is boxed on the map.

## Work for an arm
`WorkPlanner` puts it into every bunker, from the seed: machines with parts in them, now and then a bricked-up doorway (12 cm, to a chamber with
finds or as a shorter way), and doors without current whose circuit is on the wall beside them. Enemies that were stopped can be taken apart too, with the
dismantling arm. Any other wall can be sawn through as well, in more time (`WorldCuts`); half of them have only rock behind. A bricked-up doorway is also opened by a breaching charge, at once and louder. What was done stays done (`PlaceState.Works`), half-done things as well.
All of it by hand or by itself: docs/UI.md.

## Traps that end a run
A tripwire is tied to a mine. A third of a second after the click it destroys any unit that pulled it, plating or not. Only
the heavy unit survives one, badly damaged. Look for the wire, cut it with the arm (R), blow it up from afar, or fly over it.

## What lives there
| | Does | Against it |
|---|---|---|
| Stalker | patrol machine: hides, peeks, strikes when its patience is over | watch it; strobe |
| Rigger | pipe fitter: hangs over a passage and drops on what goes under it | look up with the lidar: found out, it leaves |
| Ticks | 6 to 16 duct cleaners that keep together and to the walls; gnaw at the unit and the fibre; travel by the ventilation | light: LED, strobe, flashbang; seal the grilles with the arm |
| Loader | stacker: slow, comes straight on, strikes hard, takes three shots | outrun it; explosives |
| Sentry | a gun on the floor or under the ceiling: asks for identification, waits 5 s, fires at what it still sees | get out of its sight in time; its back; explosives |

All of them are machines (Patrik, 2026-12-24). They are drawn from simple shapes on joints (`sim/Looks/MachineLook.cs`),
the same for the cameras of the units and for the game.

**Ventilation.** Grilles near the floor, joined by ducts nobody drew. Ticks that are hurt, blinded or lose the trail leave by
the nearest one and come out of another. The arm (R) seals a grille for good.

**Air and power.** Smoke hides everything from the camera and scatters the lidar; the radar and the sounder see through it.
Steam blows off every 9 s for 2.4 s and scalds. Live water shocks whatever stands in it; a drone flies over.

Calm has stalkers only on the top level. Every step of difficulty and every level down adds one more of the others.
