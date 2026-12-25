# Robot editor (the workshop)

Main menu, WORKSHOP (or W). Parametric like Fusion 360: a robot is a list of steps, every dimension can be an
expression, and changing an early step works everything out again. Model: `sim/Design` (no Godot, tested in
`tests/Editor`). Screen: `game/src/Editor`.

## A first unit in two minutes
1. NEW, pick a ready unit (Courier has four wheels).
2. PARAMETERS, change `length` to 320: the body, sensor head and mast follow.
3. S, *From above*, drag a rectangle, EXTRUDE. On the right set the distance, wall and material.
4. S, *From above*, CIRCLE, draw over the body, CUT.
5. C, pick a decoy, nudge it with the arrows (Shift: 1 mm; PgUp and PgDn: height).
6. TEST TRACK drives it in the simulation: speed, turn, highest step, steepest ramp.
7. TAKE IT saves it and goes back to the menu with it chosen; DEPLOY.

## Screen
| Where | What |
| --- | --- |
| Browser | steps by kind; the dot leaves a step out or puts it back; `!` marks a step with a problem |
| Workspace | drag orbits, middle button pans, wheel zooms, click picks; 1-4 views; yellow: middle of mass; blue cone: what the dToF sees |
| Properties | the chosen step's dimensions (Enter confirms), or the catalogue, parameters, saved units |
| Unit | weight, load, balance, power, endurance, what is wrong (`!` blocks it from going in) |
| Timeline | steps in order; the bar is the marker: roll back and new steps go in there; right click leaves a step out |

Expressions: numbers in mm, `+ - * / ( )`, units `mm cm m in deg`, names of parameters.
Files: JSON in the user folder, `designs/` (Windows: `%APPDATA%/Godot/app_userdata/Left Below/designs`).

## What the simulation makes of it
- Weight and balance come from the real shapes (cuts included) and parts. Everything bolted on collides, as boxes and
  cylinders (a cut does not open a hole in the collision shape).
- An undercarriage can be stretched only as far as its firmware was tested to walk.
- Legs and rotors balance a weight only so far off the middle; more blocks the unit. The four-legged body still turns
  about its middle in the simulation, so its small offset has no effect yet.
- One sensor head, one lidar, one gun. No free joints or motors: that needs a multibody layer (ROADMAP).

Command line: `--editor [--design=Beetle or file.json] [--edit=step name, sketch, components, trial]`,
`--play --design=file.json` sends it straight in, `--designs=folder` keeps designs elsewhere.
