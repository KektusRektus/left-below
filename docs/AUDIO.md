# Audio

## Where the sounds come from
Every effect, drive and ambience in `game/assets/audio/robot|world|terminal|ui/` is synthesised, no recordings:

- `tools/sounds/make_sounds.py` (needs Python with numpy, and ffmpeg) makes almost all of them:
  `python tools/sounds/make_sounds.py [part of a name]`. Same seed, same file. It measures each result (peak, DC,
  silence at the start, the seam of loops) and prints `problems: 0` when all is well.
- `rain_loop`, `thunder_*`, `water_loop` and `engine_idle_loop` were rendered with the engine/rain/water synthesiser of
  another project of the author; only the rendered files are here.

- Everything mechanical (reloads, turret, deployment, relays, mines, docking, arm, doors, the rigger) and the
  terminal's alarms (`alarm_*`) were rendered with the mechanical and alarm modules of the same author's sound
  generator, which is a separate project too (`game_sounds.py` there). The cue names are its preset names.

- The electric drives (`drive_*_loop`, `lidar_loop`, `turret_loop`, `arm_loop`) are that generator's presets as they are;
  from the walking ones only the footfalls are taken out. Those are the `step_*` files, played when a foot really lands.
  A walking loop runs at the pace of the real strides, the others get faster with the speed (100 % at full speed).

They are CC BY-SA 4.0 like the other assets. Music is separate (`docs/ASSETS.md`): still placeholders.

## Replacing or adding one
Drop `<cue>.wav`, `.ogg` or `.mp3` into any of the folders (delete the old file). Numbered variants `<cue>_01`,
`<cue>_02`... are picked at random. A cue that ends in `_loop` loops by itself when it is an `.ogg`. A new cue also
goes into `SoundBank.Cues` with its volume group. A missing file is skipped (printed once).

## What the operator hears (`UnitAudio`)
- **The unit's microphone**, carried by the radio: its drive (pitch and level follow the true speed), every foot that
  comes down, hops, falls, weapons. A weak link makes it quieter, no link silences it and static comes up.
  A unit without microphones, or with them switched off (F6), sends no sound: neither its own nor the bunker's
  (`Instruments.Hears`). What is left is the terminal, the music, and the unit being let out next to the operator.
- **Around the unit**: each sound has a place. It arrives late (343 m/s), quieter with distance, dull through walls
  (bus `Muffled`), and from its side relative to the unit's nose (left and right are the unit's, not the camera's).
- **Guns and blasts** overload the microphone: music and ambience drop by up to 24 dB and come back within about two
  seconds. The output has no room above a bang, so this is what makes it loud.
- **The stalker**: steps while it walks, its idling servos within 4.5 m, a motor spooling up when it starts to stalk, a charge when it attacks.
- **The room**: rays round the unit give its size and openings; Sabine's formula turns that into the reverb of the `Sfx`
  bus, so a hall rings and a passage is dry. On the top level rain and thunder come down the way in.
- **The other machines**: a loader's steps and horn, the ticks' feet on sheet metal and their rattle in the ducts, a sentry's challenge, its
  turning head and its shots. **Bad air and power**: steam that blows off, a cable end that arcs, something that smoulders.
- **The bunker**: air, draught, water near puddles, hiss in gas, tones near anomalies; now and then a drip, groaning
  steel, falling crumbs, a thud, a knock.
- **What the unit does on command** (`HopperDebugView.Acted` names the cue): arming, an empty weapon, relay, decoy, mine,
  turret out and in, siren switch, posture, repair, fibre. The autoloader and the launcher sound by themselves after a
  shot. At the start of a run the unit is let out, the rest of its team after it.
- **The rigger**: clamps while it crawls, a run when it was seen, and a ratchet now and then while it hangs
  within 6 m: the only thing that tells it is there.
- **The terminal**: hum, link lost and back, stills arriving, a click for every Geiger count, and the alarms (`docs/UI.md`).

## Measuring the mix
The private 3D space of `UnitAudio` needs its `Camera3D`: Godot mixes placed sounds only for a viewport with a camera, and
without one they are silent with no error. `--press=K@6,K@6.3` fires the shotgun (any keys, any times) and `--demo-mine` sets off a mine at 6 s; a shot
should stand 12 dB or more over what plays around it.

Godot's movie mode writes the sound of a run: `godot --path game --fixed-fps 30 --write-movie out.avi --quit-after 360
-- --play --unit=tracks --demo-drive`.

## Stingers (`Stingers`)
Three short musical shocks for the operator, on the music bus: `stinger_attack` (something attacks), `stinger_sight` (a picture has
a machine or somebody in it for the first time), `stinger_low` (the first of the dead, a call nobody made). They ask one clock, and
most of the time it says no: `Rest`, `RestBeforeAttack` and the pause of each kind are at the top of the class. The placeholder
`attack_sting` in the music folder is still played as well where the file is there.
