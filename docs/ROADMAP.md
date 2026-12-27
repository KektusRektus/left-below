# Roadmap to VS1

Each milestone ends with: tests green, a short demo Patrik can run, a commit tagged `m<N>`.

| # | Milestone | Done when |
|---|-----------|-----------|
| M0 | **Setup** | Repo on GitHub, GPLv3 `LICENSE`, solution with `sim/`, `base/`, `sim/Protocol`, `tests/`, empty Godot .NET project in `game/`, CI running `dotnet test` and headless Godot. |
| M1 | **Math, RNG, golden harness** | Vector/quaternion helpers, `Rng` matches `rng_mulberry32_12345` exactly, golden JSON loader in tests. |
| M2 | **Terrain + bunker generator** | Port of `Terrain` and `genBunker`; `level_bunker_*` golden tests exact; Godot draws the level (debug view). |
| M3 | **Hopper physics** | `Robot` body, `HopperLeg`, `PropRing`, battery; `hop_*` golden tests; benchmark ≥ 20 kHz with margin. Godot shows the robot hopping under keyboard control (debug "truth" camera). |
| M4 | **Sensors + firmware** | `Imu`, `ToF8x8` (golden `tof_bunker_seed7`), Mahony estimator, hop controller, assists (lean, point-and-click). |
| M5 | **Link + base station map** ✓ | Radio model, packets, `LeftBelow.Base` mapper and scan matcher; terminal shows the live point cloud from packets only. Done 2026-12-03 (tag `m5`): radio with relays, fading and store-and-forward; dToF packets; Mapper (carving, triangulation, refinement, fine mode), Matcher (ICP, floor height, loop closure), BaseStation with correction downlink; debug view draws the map from packets (B). |
| M6 | **Camera, laser, terminal UI** ✓ | `Esp32Cam` stills with PS1 look, laser sweep, photo strip, telemetry panels, hop preview. Done 2026-12-06: camera (bit-exact), Cassette Terminal UI with gamified operator settings, laser line sweep, relays, debug panel. Hop preview moved after VS1. |
| M7 | **Horror + objective** ✓ | The Thing, strobe payload, objective, battery/link/destruction failure states, after-mission review. Done 2026-12-06: Thing (placeholder model), strobe, cabinet laser scan + mapped floor objectives, battery and contact failures, review; loop closure by operator scan spins at known places. |
| M8 | **Operator intro + VS1 build** (Patrik 2026-12-06: VS1 counts as done without M8; intro and sound later, no Windows build needed) | First-person intro (throw, walk, sit, screen goes fullscreen), sound pass, Windows build for friends, playtest notes. |

## Core (after VS1, in progress)
- [x] Main menu: Play with difficulty (Things count, speed, cooldown), debris and bunker size, site seed
- [x] Intro cutscene (placeholder art, AnimationPlayer, sound cues) → terminal; Esc back to the menu
- [x] Second unit: the walker (quadruped) from the menu, with dToF, camera, 8 relays, strobe and one Kalman filter (IMU, leg odometry, SLAM); maps the cabinet with its dToF
- [x] Lidar, settings per module, a one-shell shotgun; both units drawn as they move in the map view
- [x] The walker squeezes through holes hardly bigger than its body (tested from 48 different starts)
- [x] More undercarriages: wheels, tracks, six legs, two legs, rotors
- [x] Hazards: tripwire mines, roots and rebar, radiation, oil, gas, radio, magnetic and sound anomalies, a barricade
- [x] Instruments and payloads: ultrasonic, rangefinder, radar, microphones, Geiger, environment, thermal, magnetometer; decoy, directional mine, siren, autoloader, flamethrower, turret; every unit takes what it likes up to its load
- [x] Sounds: generated effects, ambience and drives (docs/AUDIO.md)
- [x] Robot editor (the workshop, docs/EDITOR.md)
- [ ] The hopper falls when it stops after chained hops
- [x] Dressed rooms: furniture, rubble, pipework and litter from a generator; traps that differ from each other
- [x] Doors (shut, rusted, welded), one arm (doors, wires, finds, fallen units, repairs, towing), breaching charges, salvage
- [x] Lower floors with a freight lift; a second unit (Tab); the optical fibre that makes a unit a base station
- [x] Career: contracts, scrap, a depot with a shop, repairs and upgrades (`docs/CAREER.md`)
- [x] A heavy four-legged unit; sounder (echolocation), flashbangs, grenade launcher, utility pack
- [x] Teams of up to four on one radio network with one shared map per floor (lidar and echoes fused into the same cloud)
- [x] Return along the own track (N, and by itself when the link is lost); the scout explores on its own (I); big units carry small ones (O)
- [x] Settings for every instrument, turret, siren and sounder; generic part names
- [x] The dead: skeletons and mummies as ragdolls, most of them before the gate; on the point cloud, not in the map
- [x] An outer gate in the first room; a front of its own for every bunker in the intro, from its seed
- [x] Loader, ticks (with ventilation), rigger and sentry besides the stalker, all of them machines; smoke, steam, live water; reverb from the room's shape
- [x] Bunkers laid out like built ones; a map of the country, bunkers that last, papers that lead to others
- [x] Jobs of seven kinds, hearsay before a run, one level deeper after the job, unrest, strange data (docs/CAREER.md)
- [x] Three save slots, at any time, in a run too (docs/SAVES.md)
- [x] Tech tree with a bare hopper at the start, plans in archive cabinets, tuning of single machines, places in the team; jobs that follow what is unlocked
- [x] Training site; a card after every unlocking; what a module is in plain words under the mouse
- [x] Signal job: find a transmitter, map, log hazards
- [x] Czech, by choice (docs/UI.md)
- [x] A crooked piece of map put right by two lines on the plan (v0.15.0)
- [x] The arm led by hand, step 1: breakers, and a test lab (v0.15.0)
- [x] Step 2: a dismantling arm for the heavier units, machines taken apart by hand
- [x] Step 3: thin walls, a sensor for how thick they are, concrete saw and shears; a breaching charge does the same
- [x] Step 4: letters from pockets, the filing cabinet, circuits of locked doors by hand (steps 2 to 4: v0.16.0)
- [x] Arms learn their jobs from the operator (firmware), six different insides, batteries, repairs and loading by hand, the lidar as a part (v0.17.0)
- [x] The saw goes through every wall, the wall scanner tells a room behind from rock, bricks are quicker (v0.18.0)
- [x] Chain saw on a slide, hammer, a rear mesh, rubble and dust; shears cut rebar traps and vines (v0.19.0)
- [x] The saw goes through furniture, shears take legs off chairs, tables and bunks (v0.20.0)
- [x] Everything that stands about can be cut anywhere, at any angle, and comes apart as real pieces (v0.21.0)
- [ ] A bunker of the week with a shared seed
- [ ] Story and ending (Patrik)
- [ ] Left out on purpose: a bigger hopper, the hopper charge ("pogo claymore")
- [ ] Level editor
- [ ] Models for the placeholders (docs/TWEAKING.md)

## After VS1 (not now)
Hop preview · more tools and weapons · more objective types ·
sound that goes round corners · first-person-quality animations ·
squad of 4 · microphone and sound-based Thing ·
more level types (bando, sewer, mine) · base-station software in the tech tree · free mechanisms in the
robot editor (own joints and motors; needs the multibody decision recorded in DECISIONS.md first).
