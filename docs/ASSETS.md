# Assets

How models, textures and sounds get into the game. Assets are licensed **CC BY-SA 4.0** unless `CREDITS.md`
says otherwise.

## Where things go
```
assets-src/                 source files: .blend, Audacity projects, raw recordings (Godot never sees these)
game/assets/models/robots/      exported .glb: robot bodies and modules
game/assets/models/creatures/   exported .glb: enemies
game/assets/models/props/       exported .glb: obstacles, furniture, level pieces
game/assets/textures/           .png textures (small, see style)
game/assets/audio/robot/        robot sounds (motor, ratchet, landing, props)
game/assets/audio/terminal/     operator side: terminal hum, keys, radio static
game/assets/audio/world/        world events: impacts, explosions, the creatures
```
`.blend` files stay outside `game/`: Godot would try to import them, which needs Blender installed and breaks CI.

## Models (Blender -> glTF)
- Export: File -> Export -> glTF 2.0, format **glTF Binary (.glb)**. Default options are fine (+Y up is converted).
- **Scale: 1 Blender unit = 1 m.** The simulation is in SI; a 9 cm robot is 0.09 units wide.
- **Origin:** props at bottom centre on the floor; robot modules at their mounting point; creatures between the feet.
- **Name the parts** that move (`leg`, `ratchet`, `prop_fl`, `prop_fr`, `prop_rl`, `prop_rr`, `jaw`...). Mechanical
  parts are separate objects with their pivot at the joint, not rigged: code moves them from the simulation state.
- **Style (PS1):** low poly (hundreds of triangles), textures 64-256 px or vertex colours only, flat or simple shading.
  Wobble, dithering and low resolution come from the game's shaders; do not bake them in.
- **Visual only.** The simulation never sees the model. Every object also needs data for the simulation: collision
  shape built from boxes/cylinders, mass, material (dToF reflectance) and, for robot modules, power draw and mount
  pose. These live in a data file next to the model (format decided when the first asset arrives).
- Organic creatures may use an armature (Blender: parent mesh to armature "With Automatic Weights"). Animations
  must hold up in the operator's first-person view. Do not use Mixamo: its licence conflicts with redistributing
  assets in this open repository.

## From CAD (Fusion) without working in Blender
For parts that need no texture and no bending: draw it in mm with z up and the origin where it stands or turns, export
as OBJ, put the file in `assets-src/`, then

    blender --background --python tools/models/obj_to_glb.py -- assets-src/props/relay.obj game/assets/models/props/relay.glb 0.3

A part that turns about a point other than the file's origin gets its own with `name=x,y,z` in mm (the body's name in the CAD):

    blender --background --python tools/models/obj_to_glb.py -- assets-src/LIDAR.obj game/assets/models/robots/lidar.glb head=0,0,36

The angle of a slanted axis is not in the file but in the code that turns it (`LidarModel`). The turret:

    blender --background --python tools/models/obj_to_glb.py -- assets-src/Turret_.obj game/assets/models/robots/turret.glb "Turret head=-20,35,60"

The simulated cameras look at the same parts. After a change of a model on a unit, make its triangles anew as well:

    python tools/models/obj_to_look.py assets-src/Turret_.obj sim/Looks/turret.look
    python tools/models/obj_to_look.py assets-src/LIDAR.obj sim/Looks/lidar.look

Colours go by body and material name (`sim/Looks/Paints.cs`).

It turns millimetres into metres (times the last number, if there is one) and prints the size and the number of triangles. `PartLook` shows how a model is used:
solid in the truth view, its edges on the map.

Parts that do not move are listed in `PartModel` (`sim/Looks`): add the name there, make `sim/Looks/<name>.look` and `<name>.glb`, and it is
shown on units, on the floor, on the map, in the editor and to the cameras. The front looks along -y in the file; what stands on
the floor may have its origin anywhere. For files drawn in centimetres the number at the end is 10, for both tools:

    blender --background --python tools/models/obj_to_glb.py -- assets-src/Decoy.obj game/assets/models/props/decoy.glb 10
    python tools/models/obj_to_look.py assets-src/Decoy.obj sim/Looks/decoy.look 10

| File in `assets-src/` | Name | File | Name |
| --- | --- | --- | --- |
| Breaching_Charge | props/charge | Siren | robots/siren |
| Decoy | props/decoy | sensor head | robots/head |
| Directional_mine | props/mine | general sensor | robots/instrument |
| props/relay (times 0.3) | props/relay | Uarm | robots/arm |

The arm is posed by `ArmModel`: turns about the vertical at 0,0,0; axes of the four links and the gripper at height 8 and y 0, 75, 0, 75, 0 mm.

### Drawn by a script
The strong arms and everything the arms work on (machines, brickwork, circuits, cabinets, papers, parts) are drawn by `tools/models/make_work.py` with the small
toolkit `forge.py` (boxes, rounded bodies, turned bodies, gears, screws, cables, stamped text):

    python tools/models/make_work.py [part ...]

It writes `assets-src/work/*.obj` (open them in Fusion or Blender to look) and `sim/Looks/*.look`, which the game draws straight away (`LookMesh`): no .glb.
A body of one's own can take the place of any of them: same body names, same origin, then `obj_to_look.py`.

### Envelope sizes (length x width x height, mm; x points forward)
Read from the simulation (`ChassisParams.Parts`, `PartCatalogue`); if a number changes there, that one is right.

Units standing, with legs or wheels, without load, lidar or gun:

| Unit | All of it | Body alone | Body middle above the floor |
| --- | --- | --- | --- |
| Hopper | 94 x 94 x 169 | hub dia. 36 x 25 | 100 |
| Walker | 300 x 234 x 255 | 300 x 160 x 80 | 210 |
| Rover | 320 x 245 x 120 | 260 x 150 x 70 | 70 |
| Tracks | 410 x 250 x 125 | 280 x 130 x 70 | 65 |
| Hexapod | 402 x 432 x 165 | 340 x 140 x 70 | 130 |
| Biped | 201 x 146 x 369 | 140 x 130 x 130 | 300 |
| Scout | 110 x 110 x 35 | 45 x 30 x 20 | 18 (landed) |
| Heavy | 480 x 374 x 408 | 480 x 256 x 128 | 336 |

| Module | Size | Module | Size |
| --- | --- | --- | --- |
| Sensor head | 22 x 50 x 30 | Siren | 50 x 50 x 36 |
| Lidar | 65 x 65 x 60 | Breaching charge | 57 x 70 x 70 |
| Each small instrument | 16 x 30 x 20 | Arm, folded (reach 450) | 105 x 21 x 24 |
| Cell 0.3 Ah | 40 x 12 x 7 | | |
| Cell 0.6 Ah | 55 x 20 x 8 | Fibre spool | 70 x 50 x 70 |
| Pack 1.5 Ah | 60 x 34 x 10 | Flashbang | 35 x 35 x 70 |
| Pack 3 Ah | 65 x 18 x 18 | Sounder | 50 x 50 x 30 |
| Pack 5 Ah | 70 x 21 x 21 | Utility pack | 80 x 60 x 50 |
| Relay | 30 x 30 x 27 | Grenade launcher | 160 x 50 x 60 |
| Decoy | 45 x 45 x 30 | Shotgun, one shell / five | 140 x 22 x 22 / 180 x 50 x 45 |
| Directional mine | 38 x 90 x 73 | Flamethrower | 120 x 50 x 50 |
| | | Turret | 99 x 55 x 76 |

## Sounds
- Short effects: **.wav**, mono, 44.1 or 48 kHz, 16 or 24 bit. Long loops and ambience: **.ogg**.
- Trim leading silence, normalise peaks to about -1 dBFS, make loops seamless.
- Record **dry** (as little room reverb as possible): delay, echo and reverb are added by the game from the level's
  geometry, so the same explosion sounds different at the robot's microphone and at the operator outside.
- Several variants for repeated sounds: `land_concrete_01.wav`, `land_concrete_02.wav`, ...
- File names: `<what>_<detail>_<nn>`; lowercase, underscores.
- Real recordings of real parts (N20 gearmotor, ratchet click, small props) are ideal; a contact microphone helps.

### Sound cues
The list of every cue, what it is for and its volume group is `SoundBank.Cues` (`game/src/Audio/SoundBank.cs`); how
the present sounds were made and how to replace one is in `docs/AUDIO.md`.

### Music and long ambiences (`game/assets/audio/music/`, `MusicDirector`)
The current tracks are placeholders taken from YouTube: they stay on Patrik's machine (`*.mp3` in this folder is
in .gitignore) and must be replaced by licensed music before anything is published.

| File | Plays |
|---|---|
| `main_menu.mp3` | main menu (loop); also one of the in-game ambiences, never the first |
| `intro_sounds.mp3` | with the intro cutscene (fades out when the terminal fills the window) |
| `ambience_1.mp3` … `ambience_4.mp3` | in the game, random one after another; the first of a run is always one of these |
| `ambience_5.mp3` | the robot editor; also one of the in-game ambiences, never the first |
| `stalker.mp3` | loop while a Thing stalks the unit (fades in over the ambience, which ducks) |
| `attack_sting.mp3` | when a Thing commits to an attack, 20 s (`Thing.StrikeLead`) before the planned hit; its hit should sit 20 s into the file. Faded out if the attack is called off (strobe, lost sight) |

The ambience starts when the terminal fills the window. The pause menu pauses the stalker loop and the sting.

## Licences of third-party material
Only CC0, or CC BY / CC BY-SA with an entry in `CREDITS.md` (file, author, source URL, licence). Nothing with
"no redistribution" or "personal use only" terms.

## Handing assets over
Put the files in the right folder and describe them in one line each (what it is, which parts move and along which
axis, which event a sound belongs to). The integration (import settings, scripts, playing sounds on simulation
events) is done in code.
