# Audio

## Where the sounds come from
Every effect, drive and ambience in `game/assets/audio/robot|world|terminal|ui/` is synthesised, no recordings:

- `tools/sounds/make_sounds.py` (needs Python with numpy, and ffmpeg) makes almost all of them:
  `python tools/sounds/make_sounds.py [part of a name]`. Same seed, same file. It measures each result (peak, DC,
  silence at the start, the seam of loops) and prints `problems: 0` when all is well.
- `rain_loop`, `thunder_*`, `water_loop` and `engine_idle_loop` were rendered with the engine/rain/water synthesiser of
  another project of the author; only the rendered files are here.

They are CC BY-SA 4.0 like the other assets. Music is separate (`docs/ASSETS.md`): still placeholders.

## Replacing or adding one
Drop `<cue>.wav`, `.ogg` or `.mp3` into any of the folders (delete the old file). Numbered variants `<cue>_01`,
`<cue>_02`... are picked at random. A cue that ends in `_loop` loops by itself when it is an `.ogg`. A new cue also
goes into `SoundBank.Cues` with its volume group. A missing file is skipped (printed once).

## What the operator hears (`UnitAudio`)
- **The unit's microphone**, carried by the radio: its drive (pitch and level follow the true speed), every foot that
  comes down, hops, falls, weapons. A weak link makes it quieter, no link silences it and static comes up.
- **Around the unit**: each sound has a place. It arrives late (343 m/s), quieter with distance, dull through walls
  (bus `Muffled`), and from its side relative to the unit's nose (left and right are the unit's, not the camera's).
- **Guns and blasts** overload the microphone: music and ambience drop by up to 24 dB and come back within about two
  seconds. The output has no room above a bang, so this is what makes it loud.
- **Creatures**: steps while they walk, breath within 4.5 m, a growl when one starts to stalk, a shriek when it attacks.
- **The room**: rays round the unit give its size and openings; Sabine's formula turns that into the reverb of the `Sfx`
  bus, so a hall rings and a passage is dry. On the top level rain and thunder come down the way in.
- **The other creatures**: a husk's steps and wail, the swarm's patter, a spider's feet overhead before it drops.
- **The bunker**: air, draught, water near puddles, hiss in gas, tones near anomalies; now and then a drip, groaning
  steel, falling crumbs, a thud, a knock.
- **The terminal**: hum, link lost and back, stills arriving, warnings, a click for every Geiger count.

## Measuring the mix
The private 3D space of `UnitAudio` needs its `Camera3D`: Godot mixes placed sounds only for a viewport with a camera, and
without one they are silent with no error. `--press=K@6,K@6.3` fires the shotgun (any keys, any times) and `--demo-mine` sets off a mine at 6 s; a shot
should stand 12 dB or more over what plays around it.

Godot's movie mode writes the sound of a run: `godot --path game --fixed-fps 30 --write-movie out.avi --quit-after 360
-- --play --unit=tracks --demo-drive`.
