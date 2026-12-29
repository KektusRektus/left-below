# Terminal UI

The operator's field terminal follows Patrik's **Cassette Terminal** design system (a claude.ai design-system
artifact, "Cassette Terminal"; first built for Anten-O-Matic 3.1). The UI is written in English; Czech can be chosen (Languages, below). Screenshot:
`docs/terminal-m6.png`.

## Rules taken from the system
- **One colour.** Every UI tone is mixed from one accent on near-black. Theme: Amber (`TerminalStyle`: `Bg`,
  `Panel`, `Field`, `Line`, `Line2`, `Muted`, `MutedStrong`, `Ink`, `Acc`, `Bad`, `AccentInk`).
- **The workspace stays neutral.** The 3D map and the photos keep the blueprint palette (`ws-*`): the point cloud is
  drawn in hard height bands floor `ws-axis`, below 0.4 m `ws-sel`, below 1 m `ws-dim`, below 1.8 m `ws-ink`, above
  `ws-muted`; the unit as the base station places it `ws-edit`; a spin scan in progress `ws-hover`; go-to target
  `ws-sel` (going), `ws-edit` (arrived), `bad` (gave up).
- **Flat and sharp.** No radius, no drop shadows, no gradients; the only shadow is the 6 px glow (title, KPI values,
  live dot, hovered primary button).
- **Terminal type.** One monospaced family (Cascadia Mono, Consolas, DejaVu Sans Mono). Labels, legends, keys
  uppercase with tracking; values and sentences in sentence case. Type scale in `TerminalStyle.Type`.
- **Instrument details.** Accent corner tick on panels, `▌` before legends, `>` before status messages, blinking
  block cursor after the wordmark (menu only), dashed progress fill (`DashBar`), scanline overlay on the chrome panels (F3).
- **Solid fills mean "on".** In the settings ribbon a solid key is what runs on the robot now; a staged key (not
  yet uploaded) is an accent outline with a 16 % fill.
- **Voice.** A technical log: `SUBJECT state. Key figure`, no articles, no "you", no explaining, no exclamation marks.
  "UNKNOWN connected to network", "RELAY 2 deployed, 6 left", "GUN armed. Fire: K", "ARM: basket full. ...". A message says
  what is, at most what to press; how a thing works belongs in the docs. The same thing has the same word everywhere (link,
  salvage, contract, entry, extract, hostile, tow). Dry humour is allowed about once an hour ("Loan unit issued: rover.
  Condition: technically"), never in an alarm or an instruction.

## Components (game/src/Terminal)
| System | Here |
| --- | --- |
| ct-dot | `StatusDot` |
| ct-panel (legend, corner tick), ct-scan | `TerminalPanel` |
| ct-view, ct-fpanel | map and camera panels (`workspace: true`), map legend |
| ct-bar | `DashBar` |
| ct-ribbon, ct-rg, ct-rb | `ModuleBay`, `RibbonKey` |
| ct-main | `MainButton` (UPLOAD SETTINGS) |
| ct-status, ct-msg, ct-kbd | `LogFeed`, `TerminalStyle.Kbd` |

## The mission screen
The map is the whole window; everything else floats over it (`Hud.cs`: dark plate, corner brackets).

| Where | What |
| --- | --- |
| top left | `UnitPlate`: hull, battery with the minutes left, link with the way it takes, network load, what the unit is doing; red when it is down |
| under it | `TeamList` (hull and battery bars, state; a click takes the unit over), the contract's objectives |
| top | `HeadingTape`: compass scale with the way back to the entry on it, and what the job is about: a haze and "roughly this way" until a unit has seen it, then a frame and the distance; alarms under it |
| top right | camera (**F10** enlarges it), instruments |
| bottom | `HotBar`: one square per tool the unit really has, with its key and what is left; filled = running, covered = recharging, dim = spent. A click is the key |
| on the map | `LinesView`: fibres blue, power cables orange with a ring as wide as the field, dead ones brown, a red cross where one is cut |
| over the bar | `ActionMenuPanel`: six keys. R lists what is in reach, B what is in the basket and, for one thing out of it, what can be done with it. Page Down is always the way back (or folding up); more than fits comes in pages |
| bottom left | `LogFeed`: the last six reports with their time, trouble in red |
| bottom right | panels that are put away until wanted: **F6** module settings, **F7** the full telemetry table, **F8** legend, **F9** keys |

Nothing was dropped against the older screen with fixed panels: the numbers that were always on are on F7.

**UNKNOWN.** When a call sign that is not ours comes on the network, the map tears (`Glitch`: slipped rows, blocks gone, colours
apart), settles, and jumps in short bursts for as long as it stays; its mark on the map does not keep still and its letters
do not either. The panels stay clean, so nothing one has to read is lost. The shader is only on while there is something to show.

ct-tape is the heading scale, the console log is `LogFeed`. Not used yet: tabs, menus.

## Settings (gamified)
The robot's settings are staged on the ribbon and sent with UPLOAD SETTINGS over the radio
(`RadioLink.SendCommand`, `Hopper.Configure`): without a link nothing changes, and a robot reset forgets them (they
are staged again). Each group shows what its choice costs (power, radio rate); the uplink group shows the expected
power with the time left on the battery and the share of the radio channel the sensors will use.

The ribbon has pages when a unit carries more than the usual sensors: SENSORS (dToF, CAM, LED, laser, lidar), INSTR (the
small instruments) and PAYLOAD (turret, siren, sounder); the display group is on all of them. Every small instrument has
a rate (off, slow, normal, fast: faster costs power and radio; a Geiger counter that counts longer is steadier) and, where
it makes sense, a second way to work: ultrasonic narrow and far, radar and microphones more sensitive with more false
reports, thermal with four times the pixels and twice the noise. dToF has an integration time, the lidar a window (full,
flat, up) that packs the same points closer. Parts have generic names (CAM, dToF), not those of a product.

The page MAP (F6) is the player's, not the unit's: it needs no link and is kept with the settings of the game (`MapMatching`). Piece, pull and trust say how the map is put
together, laser, relays and shift what it may lean on. See docs/LOCALIZATION.md.

## The handbook (depot, H)
`game/lang/handbook.md`, read by `sim/Play/Handbook.cs`, shown by `NoteReader`: thirteen chapters on how the systems work together. Whoever changes a rule of the game
looks whether a line there is still true.

## Alarms
`AlertBoard` (base) decides from what the terminal received what is wrong, `AlertStrip` shows it at the top of the map
(four at most, the worst first) and each has its own sound (`alarm_*`). Three levels:

| Level | On the map | Sound | Which |
| --- | --- | --- | --- |
| caution | accent frame | once | link weak, battery < 25 %, magnetic field, movement on the radar |
| warning | frame in `Bad` | every 12 s | no link, hit, unit down, gas > 20 % LEL, radiation > 50 µSv/h, movement within 2.5 m |
| critical | solid blinking plate, dashed frame round the map | every 5 s | battery < 10 %, damage > 65 %, unit caught, gas > 80 %, radiation > 2000 µSv/h, unit lost (sounds once) |

They sound one at a time, at least 1.6 s apart, new ones before repeats. **Y** silences what is on now: it stays on the
map, dimmed, and sounds again only if it gets worse. Each goes off a little later than it came on, so a reading on the
edge does not chatter. Without a link the unit's own alarms stay as they were last known. The radar needs two looks
within 2 s, as it now and then sees what is not there.

## What was laid, and the sights
A mine, a charge or a decoy is on the map in its colour while it works and grey (`#4a5058`) once it has gone off or fallen
silent. A mine also has its arc on the floor: what comes in there sets it off; the arrow is the way it fires.
Over the camera's still there is a cross for every weapon fixed to the hull (gun, grenade launcher, flamer), where the shot
goes at 4 m (`Aim`), with a ring as wide as it scatters there. Grey: it cannot fire. The weapons tilt with the camera (PgUp / PgDn), and the crosses
with them.

## Sending units, and following
- **Right click** on the map sends the driven unit there, whatever it moves on. The base station finds the way on the shared map (`Navigator`,
  `GroundPlan`); a blue ring marks the place, a dashed line the way. Any movement key takes the unit back.
- **F**: the other units on the level come after the driven one; again: they stay. A right click on a unit in the team list, or on its model on
  the map, does it for one pair, R lists it as well. The list says after whom each one goes. At a lift they wait.
- W is forward for every unit, the hopper included: where its front points, however the map is turned.
- **Shift+F**: the map goes along with the unit, turns with it, or is free (WASD moves it).
- **F11**: the map as a plan, from straight above, north up, without perspective. All that is higher than 1.9 m over the floor is cut away
  (`OrbitCamera.CutAt`), so there is no ceiling in it. A drag moves it, the wheel zooms, a right click sends the unit as ever.
- **No-go zones**, on the plan only: **Shift and drag** closes a rectangle, **Shift and click** opens it again. Whatever finds its own way (a
  right click, following, AUTO-EXPLORE) goes round it or says that there is no way; one drawn before a moving unit turns it at once.
  By hand a unit can be driven in. The way back after a lost link is the one it came by, zones or not. They are kept with the map
  of the place, and in a save.

## A crooked map put right by hand (`SiteMap.Align`, `AlignView`)
On the plan (F11): **Ctrl and drag** a line along something on the piece that lies wrong (red), then a second one where that belongs (green). Both
begin with a square and have to run the same way. While the second is drawn the piece is shown as it would lie. The lines give the rough move;
the base station finds out which part of the record is meant, from when to when, and fits it closely round there. **Ctrl + Z** takes it back,
a click with Ctrl cancels. The driven unit's map is meant when it has something along the line, else that of whoever has most there.
To try it: F12, "mislead 60°", drive on for a few seconds. See docs/LOCALIZATION.md.

## The arm led by hand (`HandPanel`, `sim/WorldHand.cs`)
R, "manual arm". The unit stays exactly where it stands, the world goes on. In the middle of the screen is what the camera on the arm sends: up to 14
pictures a second over the unit's own link, so a weak signal makes them fewer and none leaves the last one standing.
Mouse: sideways, up and down. Wheel: in and out. Left button held: grip, or the tool runs. Keys 1 to 4 or TAB: another tool. Shift: finely.
W S A D: the unit creeps. Right button, R or Esc: fold.

Under the picture stands the next step ("PUMP SET 3/9, unscrew, 4 cm ahead"), the tools with the one in use, how far the arm is stretched, how hard it
pushes and how hot its motor is. Brackets in the picture show where the step is; they are as far off as the last picture is old. A wrong tool, a place out
of reach and a blade that is stuck are said in one line, in red.

**What it works on** (`WorkPiece`, `WorkKinds`, `GuidedHandWork`). Every part is a body with friction and a way it comes out:
- *Breaker*: a lever with a spring that goes over the middle, weight and friction. Let go past the middle it slams home (loud, enemies hear it);
  held back all the way it is quiet. Closed, it is behind a catch: only a hand that holds the grip and pulls it on purpose opens it again.
- *Machine* (pump set, equipment rack, and the four kinds of enemy once they are down): screws, welds, a cover, an isolator, cables, then a part of value.
  A cable cut before the isolator is out gives the unit a shock.
- *Bricked-up doorway*: three cuts along a chalk line, then four bars, then the piece falls. Too much pressure stalls the blade and heats the motor. The
  saw only goes in when the wrist is square to the wall.
- *Rebar trap* (two cuts for each bar: the free end, then the stub) and *vines* (one cut each): anywhere along them.
- *Door circuit*: cover off, burnt fuse out, the spare one in, the plug in. The door opens.
- *Letter* and *filing cabinet*: pull it out, let go.

| Arm (`PartCatalogue`) | Tools | On | Does not |
|---|---|---|---|
| `arm` | gripper | everything with a mount | screws, cables, walls |
| `rig` | gripper, driver, grinder, cutters | tracks, hexapod, heavy | doors |
| `saw` | chain saw, shears, hammer | heavy | carry, doors |

**On a tray** (`ServiceKinds`, `sim/WorldService.cs`). A battery, a repair and a load are done by hand too, with fingers only. The unit that is looked
after holds a tray out before the arm; it goes along with the unit with the arm, and nothing has happened to anybody until all on it is done. Folding the
arm gives up. New things stand on the right, old ones go to the left.
- *Battery*: contact block out, old one aside, new one in, contact block back in.
- *Repair*: torn plate off, burnt board out, new board in, its plug, new plate on. Takes a utility pack, as before.
- *Shotgun*: shells one by one through the gate, then the pump back and forth. *Turret*: feed cover up, box out and in, the end of the belt into the feed,
  cover down. *Launcher*: each grenade into a free chamber, lock out. *Flamethrower*: valve shut, tanks changed, hose on, valve open. Mines, charges,
  decoys and flashbangs: into the holder, safety pin out.

**Practice and firmware** (`Firmware`, only in a career). An arm does a job by itself only after its operator did the same by hand three times (a wall: five
times) and bought the update in the tech tree. Until then the list says "by hand, practice 1/3". By itself it is about as quick as a practised hand and as
loud, and the operator can look after other units meanwhile. A quick run and the test lab have every update.

**Boxes in the camera picture.** What an arm can work on has a dashed box, a full one when this unit has the arm for it; beside it stands what is missing.
The wall scanner (`wallradar`) writes WALL, thickness, bars, WEAK, ROOM BEHIND, ROCK BEHIND and OBJECT BEHIND among the instruments, from closer than 0.9 m, up to
125 cm deep.

**Cutting walls** (`WorldCuts`). The saw goes through every concrete wall that has a room behind it, up to 125 cm. Park about 25 cm from it, as square as you can, R,
manual control: a red line shows the block. One metre of wall must be flat and clear. The list says "concrete wall"; with the scanner also how thick it is or that
there is only rock. Without it the first finished cut tells, and that place is done for. Bricked-up doorways are weak places: 48 s by itself, the usual 75 cm of concrete 80 s.

The order on a concrete wall (`WorkPiece`, `sim/WorldCuts.cs`):
1. *Saw*. The bar sits on a slide of 13 cm. While the left button is held it runs out and presses with 58 % of the arm's strength by itself; the operator only leads it
   along the red line. Let go, it draws back. The line goes out where a bar lies under it. Whoever saws into a bar anyway catches the chain: CHAIN CAUGHT ON REBAR, let go.
2. *Shears* for the bars in the slits. The jaws turn square to each bar.
3. *Hammer* on the three or four red crosses. They are elsewhere in every wall and always the same in one wall. Then the block goes to pieces.
4. *Rear mesh*, in walls over 30 cm. It is left standing at the far end of the opening: drive in, cut its four bars, it falls away from the unit.
By itself the arm does 1 to 3 from where it stands, says "Rear mesh left", and does 4 when it is sent again from inside. Bricks have no hammer and no rear mesh.

Dust (`sim/WorldDust.cs`) comes off every cut and blow and most of all off the falling block; it hides the picture for some seconds and the laser sees it. Rubble stays on both
sides of the opening and along its jambs, the middle is free.

**Rebar traps and vines** (`sim/Work/Rods.cs`). They are in the list as "cut rebar trap", "cut vines". Shears cut both, the cutters of the dismantling arm cut vines only. What
is out of reach stays: "cuts left 3. Drive up to them". A trap with every bar off is harmless for good, also after loading.

**Cutting things up** (`sim/WorldProps.cs`, `sim/Work/`: `Hull`, `Shard`, `Body`, `Carving`, `Tumble`). A saw led by hand cuts whatever stands or hangs there, wherever the operator holds it: furniture,
machines, pipes, ducts, lamps, pit props. The red line is where the plane of the saw meets the thing; it goes with the hand until the chain bites, and then stays. Middle button or F: upright or level.
CTRL + wheel: tilt, 15° a step. The cut is a plane as long as the line and as deep as the thing; what it parts are bodies of their own that fall, tip and slide. "Cut loose", "Cut in two", "Cut. Still
holds". What is mostly of wood or thin sheet goes to pieces when it lands, steel equipment stays whole. Shears (and the cutters of the dismantling arm) snip thin parts within reach: a chair leg, the post
of a bunk. Pieces lower than 17 cm or lighter than 9 kg are not in a unit's way, it shoves them along. Gas bottles and ammunition can be cut too, and explode: the panel says "will explode if cut", and
the arm by itself leaves them alone. By itself (firmware "furniture cutting", 3 times by hand) it cuts a passage of about 60 to 70 cm; "Cut through. More of it behind": drive in and cut on. Not cut like
this: doors and gates, walls (see above), traps, machines with a job on them.

**Test lab** (main menu, T; `--lab`): one hall with four breakers, one of everything else (a concrete wall of 50 cm, a rebar trap and vines, a wardrobe, a bunk, a chair and a table too) and a tray of each kind, no hostiles, four units with an arm each (TAB). A thing that
was done is put back after six seconds when nobody stands before it. Each shows the best time. T starts it all again.

## Radio path on the map
A thin line from the driven unit over the relays to the antenna (`RadioPathView`), with the signal of each hop in dBm;
the weakest hop decides. `ws-hover` blue: good; `ws-dim` amber under −85 dBm: packets get lost; orange-red under −91:
more than half are. No link: broken red line and "NO LINK". The other units have a faint line without numbers.

Every running unit passes the others' signals on, like a relay: LINK then says "H-01" (the unit), "R2" (own
relay) or "TEAM" (a team relay).
A relay some unit has measured is drawn where it says it is; CORR shows how far off the unit was from it ("relay 3 cm off").

## Our own units on the map
What a sensor sees where another unit says it stands is that unit, not a wall: it is drawn for 2.5 s as mint dots ("our
units"), never enters the map, and on the radar it is a square that raises no alarm.

## The master map
One unit's map is the master, at first that of the first unit; the others' maps are fitted to it. **Home** makes the driven
unit's map the master (a unit without a lidar, such as the drone, cannot lead while one with a lidar is there). The MAP line says MASTER, "fit 85 %" (how well the last seconds lie on the master map) or "no overlap"
(the master has not been there; the unit goes by its own map). When a piece of its map is moved the report line says so.

## Boxes in the camera picture
The unit's own recogniser draws boxes over the still (`SightBoxes`): FRIEND mint, HOSTILE red, TARGET amber, ITEM blue, each
with how sure it is. It is wrong now and then, most often about what is small or dark. A flash (shot, blast, flame) triggers a
still at once.

## Tilt and erasing
**PgUp / PgDn** tilt all that looks ahead (`Gimbal`): camera, dToF, line laser, sonar, rangefinder, radar, thermal camera, and the weapons
on the hull; in steps of 15°, with **Shift** 5°, 60° at most either way (CAM ribbon, row TILT, for the usual ones; it works without a camera too).
The lidar and the turret have no part in it. It is a command over the radio and fails without a link. A unit without a lidar that is sent
somewhere, or follows, levels itself first: tilted up it would not see what stands in its way. **Backspace** takes the last 5 s of the driven unit's record out of
the map; pressed again, the 5 s before those. The unit then looks for its place: MAP says "POSITION LOST" and draws
nothing new until it has found it (turning on the spot helps), for at most 30 batches of frames (about 12 s). Photos stay.

## Debug panel (F12)
`DebugPanel` floats over the map with a warning-tone (`Bad`) frame and legend, and a "DEBUG · …" line over the map
lists every switch that is on, so a screenshot never passes for the real game. Switches: true level, ideal radio
(`RadioLink.Ideal`: −40 dBm and no packet loss everywhere, for long trips without relays), infinite battery
(`Battery.Infinite`), pause and sim speed ×0.1–×4, reset unit, previous/next bunker seed. It also shows the truth:
the unit's real position and how far the base station's estimate is from it. The switches survive a unit reset.
`--debug` on the command line opens it (for screenshots).

## Sound settings (`AudioLevels`, `VolumePanel`)
Three volumes, MASTER, SFX and MUSIC, in SETTINGS of the main menu (S) and in the pause menu: drag, click or wheel, 5 % a step.
SFX is everything that is not a music track: effects, the bunker's air and the terminal's own sounds. Kept in `user://settings.cfg`.
The scale is squared, so 50 % is -12 dB and sounds about half as loud; 0 mutes.

## Saves (`SaveSlots`, `SlotsMenu`)
Three rows over the screen they were opened from: number, what is in it, when it was made; SAVE or OVERWRITE, and LOAD. What
would lose something turns into CONFIRM and the line below says what is lost. From the pause menu, the depot (S) and, to load
only, the main menu (L). docs/SAVES.md.

## What is this? (`Tip`, `sim/Play/Primer.cs`)
The mouse resting on a module, a unit or a tool brings up a plate for somebody who has never heard of it: one or two sentences
what it is and how it works, `+` its strength, `-` its weakness. It works in the tech tree, on the equipment and unit keys of the depot and the main menu,
on the tuning keys, on the titles of the module groups (F6, marked `?`) and on the tool bar. This is the one place where the voice above does not
hold: no jargon, no key figures one has to know how to read. A new unit or item needs a `Primer`; a test asks for it and for its length.
`--hover=x:y@t` puts the mouse there for a screenshot, `--click=x:y@t` presses its left button.

## Languages (`game/src/Lang`, `game/lang/cs.txt`)
The code and everything it writes stays English. What is shown goes through a **phrase table** just before it is drawn: Godot does it for
labels, keys and tooltips (`Phrases`, a `Translation`), and what is drawn by hand asks with `Tr()`. The key is in the main menu (ČEŠTINA / ENGLISH) and in
SETTINGS; it works at once and is kept in `user://settings.cfg`.

`cs.txt` is one phrase a line, `English => Czech`:

| | |
|---|---|
| `Relay => Relé` | a text; capitals follow the English one |
| `Radar` | the same in both |
| `Map {#} m² of this level => Zmapovat {} m² patra` | `{#}` a number, `{}` words (translated as well), `{*}` anything |
| `{#} units => {} {1:jednotka\|jednotky\|jednotek}` | the form that goes with the first number |

A sentence that is put together of parts (`. `, ` · `, `, `, `: `) needs only its parts. What the table does not know stays English, so a
new text never breaks anything. `Czech_has_every_text_of_the_simulation` fails when a unit, item, job, guide or primer has no Czech.
`--lang=cs --untranslated=file` writes down what was shown and is missing. Call signs, code names of places, units of measure and the debug
panel are not translated. Another language is another file and a line in `Language`.

## Main menu (game/src/Menu/MainMenu.cs)
Same system as the terminal: Title brand with the cursor glow, one `TerminalPanel` "Play · new operation" with
two panels of independent ribbon-key rows, who goes in and where to (solid fill = chosen), the site seed (◀ ▶
random), a summary line, then `MainButton` DEPLOY ▸, DEPOT (the career, docs/CAREER.md), WORKSHOP (the robot editor, docs/EDITOR.md) and QUIT. Units built there have their own row. Keys: Enter deploy,
←/→ seed, C depot, W workshop, S settings, Esc quit. In the terminal, Esc opens the pause menu (`PauseMenu`: RESUME ▸, ABANDON · MAIN MENU,
QUIT; Esc again resumes); the level stops processing while it is open.

Display group: **Pts max** 25k / 50k / 100k / all caps the points drawn per cloud (map, laser); over it the points
far from the unit are thinned first (`CloudThinning`), the maps themselves keep everything.

## Help windows
The mouse on a module (depot, tech tree, tool bar, module bay) opens a plate: its name, a moving drawing of what it does
(`ModuleDemo`), the plain words (`Primer`), what is good and bad about it, and its numbers (`Datasheet`). All drawings at once:
`--modules`. A new module needs a scene in `ModuleDemo.Scenes`, or an entry in the list of those that share one.
