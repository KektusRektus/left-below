# SLAM on small robots: what the game does, and how to build it for real

A working document, begun 2026-12-29. Part A describes the localization and mapping chain of the game closely enough to write it again on
real hardware. Part B says what the game makes easier than reality is. Part C is an order of work for a real drone or rover.

Three kinds of statements are kept apart:
- **[measured in sim]**: from this repository's tests. The sensor models are detailed, but nothing here has run on hardware.
- **[literature]**: from a paper listed at the end.
- **[assumption]**: an engineering guess. Measure it before you rely on it.

The history of how each step was found is in [LOCALIZATION.md](LOCALIZATION.md).

---

# Part A. The chain

```
 ROBOT (ESP32 class)                              BASE STATION (PC)
 IMU 1 kHz ──► error-state Kalman filter ◄──┐     raw log of all frames
 wheels, legs, flow ──► speed updates       │            │
 dToF / lidar / line laser ─► frame + pose ─┼─ radio ─►  place frame = correction ∘ raw pose
 UWB ranges ────────────────► packet ───────┘            │
                                                   batch matching (ICP) ─► small correction
                          correction ◄──── radio ──      │
                                                   pose graph ─► moves the whole log, map drawn again
```

The most important decision: **the robot never sends a map, and the base never tells the robot where it is.** The robot sends measurements,
each with its own raw idea of its pose. The base sends back a *correction*. This survives a slow and broken radio link, keeps the heavy work off the
robot, and keeps every raw measurement, so the map can always be made again with better knowledge.

## A1. Frames, and the correction that travels both ways

Two frames, as in ROS (REP 105): `odom` is smooth but drifts, `map` is right but may jump.

A correction is a rigid move of the plane plus height, `C = (t, θ)`: `p_map = R_z(θ)·p_odom + t`. Roll and pitch are never corrected from outside,
because gravity gives them and the map does not know better.

The trap is the delay. The base computes a correction from a frame 0.2 to 1 s old; meanwhile the robot has applied an earlier one. Without bookkeeping
the same error is corrected twice and the estimate oscillates. The remedy:

- Every packet carries `(time, estimated position, estimated attitude, applied correction)`.
- The base takes the applied correction out again: `raw = C_applied⁻¹ ∘ estimate`. The raw track is continuous whatever happens.
- The base places a frame by `C_now ∘ raw`. It sends `C_now` as an absolute value, never as a difference. A lost packet then costs nothing.
- The robot fuses `C_now` against its own `C_applied` as a **measurement** in its filter (sigma 3 cm and 1°), so a confident filter moves slowly and an
  uncertain one quickly. More than 30 cm is taken at once, as a gradual pull across a wall makes no sense.

## A2. The filter on the robot

Error-state Kalman filter with 15 error states (`WalkerEstimator`): position, velocity, attitude (small world rotation), gyro bias, accelerometer bias.

Prediction at the IMU rate, with `R` the attitude, `f = R(a − b_a)`:

```
v ← v + (f − g)·dt        p ← p + v·dt        q ← q ⊗ exp((ω − b_g)·dt)
δp' = δv      δv' = −[f]× δθ − R δb_a      δθ' = −R δb_g
```

Measurement updates:

| Update | Measurement | Note |
|---|---|---|
| Wheel, leg or flow speed | `y = Rᵀv` in the body frame, sigma 0.05 m/s | The Jacobian has a part for attitude, `Rᵀ[v]×`. Without it a heading error is taken for a speed error |
| Standstill (ZUPT) | `v = 0` | Also fixes roll and pitch, since the accelerometer then feels gravity alone |
| **No turning (ZARU)** | `mean gyro = b_g` | New 2026-12-29, see below |
| Correction | position and heading in the map | A1 |

**ZARU is cheap and pays at once.** A gyro zero wrong by 0.4 °/s turns a map by 16° in a 40 s laser sweep. Whoever knows that the robot stands (nothing commanded for
0.6 s, gyro quiet, accelerometer near 1 g) averages the gyro for 0.1 s and feeds the mean as a measurement of the bias. [measured in sim] A zero set wrong by
0.4 °/s was right to 0.02 °/s after 10 s of standing, with a heading error of 0.08°. On one tracked trip the heading error at the end fell from 12.5° to 1.3°.

**Slip.** A Kalman filter believes standing wheels, even while the robot slides. Two rules help:
1. An innovation far beyond its sigma does not enter. All such speeds stay out until the difference has been steady for 0.15 s: friction changes a slide,
   while a difference that stays the same is the filter's own old error, and is then taken out.
2. After a blow at the accelerometer's limit the speed is uncertain (raise its covariance), because the clipped part was never measured.

**Legs and encoders tell the mean speed, not the speed now.** The feet are read every 10 ms or so, and what comes out is the mean over that time. While a leg
throws the body into the air the speed changes by tenths of a metre a second in one such period, always the same way as long as a foot stands, so
the error does not average out: it is a bias. Cure: add the difference between the filter's speed now and its own mean over the period to the
measurement. [measured in sim] A biped at 6 m/s thought it had sunk by 24 to 36 cm in 13 m, and by 1 to 2 cm with it. The same holds for wheel encoders in a
hard braking and for optical flow with a long exposure.

**Say how lost you are.** Every packet carries `Wander`, the integral of the speed's standard deviation. It only grows, so the base takes the
difference between any two packets and knows how far to search. Costs 2 bytes.

## A3. Sensors and their noise

| Sensor | Modelled on | Used figures | What it is good for |
|---|---|---|---|
| IMU | 6-axis MEMS | gyro 0.004 rad/s per sample, zero 0.4 °/s; accelerometer 0.03 m/s², zero 0.05 m/s² | attitude, the short time between looks |
| dToF | VL53L5CX / L8CX | 8×8 zones over 45°, 15 Hz, up to 4 m in the dark, integration 5 to 60 ms | obstacles, coarse map, floor height |
| Rotating lidar | 2-axis, 10 m | 2 cm range noise, 2000 points/s sent | holds the robot in place by itself |
| Line laser | 1 mW line, baseline 5 cm to an ESP32-CAM | 0.5° a frame, up to 2 m, 5 frames/s at 800×600 | the most exact surface there is on board |
| UWB | DW3000 | 4 cm noise and 3 cm fixed error per pair, clear line only [assumption] | absolute position without drift |

**dToF zones are cones, not rays.** At 2 m a zone is 20 cm wide. Consequences: carve free space for the cone, not its axis; treat the edge of a zone's target as
uncertain; never match two single frames with each other. A short integration (20 ms) blurs less while turning, a long one reaches farther: range goes
with `t^¼`, noise with `t^−½`.

**Line laser.** The camera finds the brightest column in every row (sub-pixel), the depth follows from the baseline: `z ≈ f·b / disparity`, error `σ_z ≈ z²·σ_px / (f·b)`.
It grows with the square of the distance, hence the 2 m limit. The calibration matters more than the pixels: a baseline wrong by 0.5 mm and a toe-in by 0.1° are typical,
2 mm and 0.5° careless. Calibrate against a flat wall at three distances.

**How true one look is** [measured in sim], distance of the points from the real surface in addition to sensor noise:

| Situation | Spread |
|---|---|
| Standing | 4 mm, plus 3 mm per rad/s of turning |
| Driving | 4 mm, plus 7 mm per rad/s above 0.3 rad/s |
| Hopper in flight | 22 mm, plus 8 mm per rad/s |

All points of one look are wrong *together*. A hundred points do not make it ten times better. This is the most common mistake in weighting ICP: cap the
information of one look (A6).

## A4. Matching a batch with the map (dToF)

One 8×8 frame says too little. Six frames (0.4 s) are matched as one rigid piece, in `x, y, z, yaw` only.

Point-to-plane, for every point `p_i`, with the nearest map plane `(q_i, n_i)`:

```
r_i = n_iᵀ (T·p_i − q_i)       J_i = [ n_x, n_y, n_z, n_y(p_x−c_x) − n_x(p_y−c_y) ]   (yaw about the centre c)
H = Σ w_i J_iᵀJ_i               b = −Σ w_i J_iᵀ r_i          dx = (H + λI)⁻¹ b
```

- The search radius shrinks from 30 to 7 cm over 8 iterations. Huber weights. At least 30 pairs, residual at most 5 cm.
- The largest step is 12 cm and 4°: anything more is not a match but a mistake.
- 60 % of the result is applied (`Pull`), which averages over several batches.

**Do not move where nothing is known.** In a bare corridor the along-direction has no information, and ICP would slide freely. Take the eigenvectors `u_e` of the `x, y, yaw`
block and remove from `dx` every component with an eigenvalue under a threshold:

```
if λ_e < 20:  dx ← dx − (u_eᵀ dx) u_e
```

The heading is scaled by a lever (1 m) so that metres and radians compare. Without this step nothing else in this document works in a corridor.

**How large should a piece be?** [measured in sim] 20 trips to a cabinet and back, share of map points more than 10 cm off:

| Piece | Hopper | Ground units |
|---|---|---|
| 0.2 s | 14 % | 9.5 % |
| 0.4 s (default) | 13 % | 11.5 % |
| 0.8 s | 21 % | 13 % |

A long piece is itself bent by odometry, and a rigid fit cannot bend it back. Small is as good or better, large is clearly worse. The first two rows differ by less than two runs do.

**Floor under a standing robot.** The robot reports where its foot or wheel touches; the map says how high the floor is there. The densest height band wins,
weighted by a Gaussian (12 cm) around the estimate. This removes height drift almost entirely (worst case 26-50 → 8-12 cm). Ten lines of code, do it early.

## A5. Matching a lidar

Two packets (0.1 s, up to 250 points) against a voxel map of planes (`PlaneMap`, voxels of 0.25 m and 0.6 m; each keeps count, mean and covariance of its points, a plane if the smallest
eigenvalue is small). Point-to-plane, 4 degrees of freedom, blind directions left to odometry as above. Only walls count for the quality, as floor and ceiling fit everywhere.

[measured in sim] 1-2 % of the points are more than 10 cm off, against 5-33 % with dToF alone. If a real robot can carry a lidar, most of this document becomes optional.

## A6. Weighting by certainty

A map cell, a carved ray and a matched point count by how certain their look is:

```
w = 1 / (1 + (s / 1 cm)²)        s: spread from the table in A3
```

A standing robot's look counts about 0.85, a hopper's in flight 0.05 to 0.2. What is certain stays, what is not gives way.
[measured in sim, 20 trips] Hopper: 17.8 → 9.5 % of the points more than 10 cm off, 90 % within 17 → 10 cm. Ground units: no clear change (11.9 against 13.4 %).

Rule for real robots: **derive `s` from what the robot knows about itself** (turn rate, contact, flight phase), and measure the constants once against a flat wall.

## A7. Pose graph

A node is a batch pose `x_i = (x, y, z, yaw)`. Minimise the sum of weighted squared residuals over the edges:

| Edge | Residual | Sigma |
|---|---|---|
| Odometry | `(x_i⁻¹ ∘ x_j) − z` | 4 mm + 3 % of the way; yaw 0.1° + 0.5°/m + 1 % of the turn |
| Prior (scan at a known place) | `x_i − z` | 1 cm, 0.3° |
| Tie to a laser sweep | relative, with a full 4×4 information matrix | A8 |
| Sight of a relay (distance and direction) | `x_i ∘ seen − mark` | ≥ 3 cm, 1.2° |
| Range to a relay | `‖x_i ∘ antenna − mark‖ − d` | 5 cm, Cauchy at 3 σ |

Gauss-Newton with preconditioned conjugate gradients, 6 iterations; a few milliseconds for thousands of nodes on a PC. After a solve every logged frame moves with its node, and the map
is drawn anew in the background while the old one stays in use. **Keep the raw frames.** They are small (a dToF frame of 8 x 8 zones with one target each is 420 bytes) and they are what makes a repair possible.

Two rules learned the hard way:
- The information of an edge must have the *shape* of what was seen. A look at one wall ties across the wall and not along it. A tie with equal sigma in all directions
  drags the robot along the corridor.
- One range alone must not enter. See A9.

## A8. The line laser as the gauge

The idea: the most exact sensor sets the scale, the rest is bent to it. The robot stands and sweeps; the sweep becomes a surface map of its own (the *gauge*). Every batch that sees a swept
surface, before or after, is fitted to it and gets a tie in the graph:

```
Λ = m / (8 mm + s)² · AᵀGA       G: geometry of the fit (n nᵀ terms), A: lever from the node to the points, m ≤ 1: share of points
```

- A 360° sweep is *not* one rigid thing. In 40 s the heading wandered by 4-5° (before ZARU). It is cut into parts of 24 frames, and each part hangs on its own node.
- About 90 % of the laser points fall on the floor. They fix the height and say nothing of `x, y, yaw`: take three quarters of the fitted points from walls.

[measured in sim] While a robot stands and sweeps, map points off fell on most units (8 → 4 % twice, 16 → 14 % once), and rose once (7 → 12 %). On whole trips the effect is small, because the laser reaches only 2 m.
It is a precise ruler for what matters, not a source of position.

## A9. Radio beacons (relays, UWB anchors)

A beacon with a known place removes drift for good. It is the strongest single improvement in this whole chain [measured in sim]: a drone whose odometry was knocked by 40° and 0.6 m
ends 227 cm off without beacons and 4.5 cm with them (median of 12 bunkers).

**Position from three ranges.** With the height `z` known from the floor, solve for `x, y`:

```
min Σ w_i (‖(x, y, z) − m_i‖ − d_i)²       w_i = 1 / (σ² + (σ_z · Δz_i/d_i)²)       (Gauss-Newton)
```

Details that matter:
- Start from the believed position *and* from 8 points round the beacons. Three beacons nearly in a line give two mirrored answers; take one only if it is far nearer to the belief than the other, else reject both.
- Reject when the predicted sigma is over 30 cm or the residual over 15 cm.
- **Height is weak.** Beacons that all stand on the floor see `z` only slantwise. For a real 3D fix place one of them high, or take height from floor or barometer. Four anchors, not in one plane, are the textbook minimum.
- **Heading does not follow from one fix.** It follows from two fixes a metre apart plus odometry, or from two antennas.

**What went wrong first.** Single ranges entered the graph as edges. In a corridor with one beacon in sight the solver satisfied the range by turning the path: 15° of heading error out of
a correct 3 cm measurement. Now ranges enter only together, when at least three of them give a fix. [measured in sim] Then they do no harm on ordinary trips, and a unit whose odometry was knocked 2 m off
is back within 3 cm.

**Walls.** Through a wall the first path is delayed or missing, and the range is too long by decimetres, always too long and never too short. Therefore: use the chip's first-path to total power
ratio to reject, and keep the Cauchy loss for what slips through.

## A10. When it is lost anyway

1. **Notice it.** Doubt from `Wander` over 20 cm, or matching that fails.
2. **Stop drawing.** A lost robot destroys a good map within seconds. Hold frames back.
3. **Search.** Try the scan all around in `x, y, yaw`, up to three times the doubt. Accept only when three searches in a row, and more than half of all, agree. A place that merely looks alike changes from scan to scan, the right one does not.
4. **Move as one piece.** Everything since the blow moves together, cut at the moment of greatest lean.
5. **Let a person do it.** Two lines drawn on the map (what lies wrong, where it belongs) solve in seconds what no search solves. The fit then only refines, and it must stay close to what
   was drawn: many points on one plain wall otherwise slide along it (80 cm in one test, 4 cm after a penalty per metre).

## A11. Counting metres honestly

What the operator sees must not flicker. Floor area counts squares of floor within a height band, taken per 2 m part of the map, not for the whole level: a part of the map 12 cm too high is still floor.
Things once reached (area, a scanned object) stay reached.

## A12. A height map for the feet

Walking needs another map than finding the way: small, new and true close by, wrong further off without harm. `GroundMemory` keeps the last height
seen in cells of 6 cm for 20 s, in the frame of the robot's own estimate (not the corrected one, or a correction would tear steps into the floor;
after a jump of the estimate it is emptied). Three uses, in the order of what they gave:
1. **Look ahead along the way:** the highest lump and the clear distance. Legs lift and the body rises before the obstacle, and the speed follows the clear way.
2. **Where to put a foot:** a level cell near the planned spot instead of an edge. Unknown cells count as no reason to slow down.
3. **Nothing seen there:** the feet decide by touch, as if there were no map. That keeps a robot going whose sensors are dirty.

A cell takes over a third of every new point, so one bad return does not become a step, and a real step is there after a few looks.

---

# Part B. What the game makes easier

| In the game | In reality | What to do |
|---|---|---|
| A beacon is told its own place (1 cm) | Nobody tells it | Beacons range among each other and are solved with the robot's path. See C6 |
| Perfect clocks | Robot, camera and UWB each have their own | One MCU stamps everything in one clock; trigger the camera from it. 10 ms at 1 rad/s are 2 cm at 2 m |
| Known mounting positions | Millimetres and degrees off | Calibrate offsets of every sensor against a wall and a corner. An angle wrong by 1° is 3.5 cm at 2 m |
| Material is mostly friendly | Glass, black paint, water, shiny steel | Use target status, signal and sigma of the VL53L5CX, never the distance alone |
| No multipath for UWB | Steel rooms are the worst case | Measure the error in the real room before trusting any sigma |
| IMU without vibration | Propellers shake it and saturate it | Soft mounting, high sample rate, on-chip low-pass, notch at the motor frequency |
| Base station computes at leisure | Same, if the link holds | Robot must be able to stop or hover safely with no link at all |
| Walls are planes, corners are square | Mostly true in buildings | Take advantage: see C8 |

---

# Part C. For real drones and rovers: an order of work

Each step is useful alone and has a test. Do not go on before the test passes.

**C0. Log everything first.** Raw IMU, ToF frames, ranges, commands, one clock, to an SD card or over WiFi. Build a replay that runs the PC side from a file. All tuning happens on logs. The game works exactly like this
(`StationFile` holds the raw record), and it is the reason why anything could be measured at all.
*Test:* the same log gives the same map, bit for bit.

**C1. Hardware for a first unit** [assumption]. ESP32-S3 (two cores: control on one, radio on the other); IMU with a FIFO on SPI at 1 kHz; one to four VL53L5CX on I²C at 1 MHz (each needs its own address, set at start through the LPn pins, and about 90 kB of firmware loaded into it);
optical flow with a height sensor on a drone, wheel encoders on a rover; DW3000 module. Start with a **rover**: same software, no crashes, and standing still is a gift for calibration.
NanoSLAM shows that four VL53L5CX are enough for a graph SLAM even on a 30 g class drone, all on board [literature: accuracy 4.5 cm, under 250 ms, 88 mW for the added processor].

**C2. Filter with ZUPT and ZARU.** Port A2. Tune with the innovations: they should be white, and about 68 % within one sigma.
*Test:* drive a 10 m square, back at the start within 3 % of the way and 3°. Stand for 60 s, heading within 0.3°.

**C3. Transport.** Packets with raw pose and applied correction (A1). UDP, sequence numbers, no retransmission for frames; the correction is sent again every 0.5 s.
*Test:* pull the link for 10 s while driving. Nothing jumps afterwards except by the drift.

**C4. Mapping with a trusted pose**, then batch matching (A4) with the blind directions left out.
*Test:* up and down a bare corridor five times. Walls stay single. If the corridor becomes shorter or longer, the eigenvalue threshold is too low.

**C5. Graph and certainty** (A6, A7). On a PC take GTSAM or g2o instead of writing a solver; the edge types of A7 are all standard there.
*Test:* turn once round in place at the start and at the end. The map bends back, walls coincide within 3 cm.

**C6. UWB beacons that find their own place.** This is what the game leaves out, and it is solved in the literature:
   1. Beacons range among each other (two-way ranging, averaged over some seconds) wherever they see each other.
   2. First guess of the layout from the mutual distances (multidimensional scaling). A mirror image remains; the robot's first metres decide it.
   3. Put the beacon positions into the graph as unknowns, with one fixed error per pair of radios, and solve them together with the robot's path. The robot drops them, so its own pose at that moment is a good start (30 cm).
   4. Cauchy loss first, then throw out what lies beyond the threshold and solve again [literature: this two-stage scheme is used in *Outlier-aware anchor self-calibration*, below].
   *Test:* four beacons, tape measure. Beacons within 10 cm, robot within 10 cm in the open.

   Antenna delay must be calibrated for every module (known distance, 5 to 10 m): uncalibrated it is worth decimetres. Range error also depends on received power; the vendor's correction table is worth using.

**C7. Laser gauge** (A8), if there is a camera: cheap, and by far the best surfaces. Mind the eye-safety class of the laser (class 2 at most, below 1 mW, no optics near it).

**C8. What practice has and this chain does not yet:**
   - **A robust kernel or GNC on loop closures.** One wrong loop ruins a whole graph. LAMP 2.0 uses graduated non-convexity for exactly that; `gtsam::GncOptimizer` is ready to use.
   - **Heading from the building.** Walls are mostly at right angles (Manhattan world). A histogram of wall normals gives the heading modulo 90° without drift. Probably the best return for the least code in buildings.
   - **Place recognition** (scan context or similar), so loops are found without already knowing where one is.
   - **Continuous-time correction of a scan** while the robot moves (deskew by the IMU for every point, not every frame).
   - **Beacon self-localization** (C6) and two antennas for heading.
   - **Marginal covariances** from the graph, to say honestly how certain a place is.

**C9. Several robots.** All stations fit into the same map; a unit without a lidar is matched mostly to the maps of units with one. Shared beacons join their maps without any search. A fixed order of processing keeps it reproducible.

## Parameters to start with

| Parameter | Value | If it goes wrong |
|---|---|---|
| Batch | 0.4 s, down to 0.2 s for a jumpy robot | walls doubled in turns → smaller |
| Applied share of a match | 0.6 | trembles → 0.3; lags behind → 0.9 |
| Eigenvalue threshold | 20 (6 frames, 8×8, unit weights) | corridor stretches → higher |
| Largest step | 12 cm, 4° | robot loses the map after bumps → relocate instead of raising it |
| Voxel, dToF map | 5 cm | |
| Voxel, planes | 0.25 m and 0.6 m | |
| ZARU | after 0.6 s still, 0.1 s mean | a slow turn learned as bias → stricter gyro limit |
| Range sigma | 5 cm, Cauchy 3 σ | measure in your room |

## Sources

- NanoSLAM, four VL53L5CX and graph SLAM on a Crazyflie: https://arxiv.org/html/2309.12008v2, code https://github.com/ETH-PBL/NanoSLAM
- Mapping with a swarm of such drones: https://arxiv.org/html/2309.03678v2; localization with ToF: https://arxiv.org/pdf/2212.00710
- Anchor self-calibration with lidar SLAM, two stages, Cauchy: https://arxiv.org/html/2510.05992v1
- VIRAL SLAM (camera, IMU, UWB, lidar): https://arxiv.org/pdf/2105.03296v1; mobile UWB autocalibration: https://arxiv.org/pdf/2004.06762
- LAMP 2.0, multi-robot underground, GNC against wrong loops: https://arxiv.org/html/2205.13135v2; NeBula: https://arxiv.org/pdf/2103.11470
- Switchable constraints: https://nikosuenderhauf.github.io/assets/papers/IROS12-switchableConstraints.pdf; adaptive GNC: https://arxiv.org/pdf/2308.11444
- Degeneracy-aware factors: https://www.cs.cmu.edu/%7Ekaess/pub/Hinduja19iros.html
- Zero angular rate updates: https://pmc.ncbi.nlm.nih.gov/articles/PMC7070454
- UWB accuracy (not read in full; the range figures in this document are assumptions, not quotes): https://arxiv.org/pdf/2303.11220, https://arxiv.org/pdf/2104.11042

## Open, to be written next

- Bill of materials and wiring for C1, once the frame of the first unit is chosen.
- Packet layout byte by byte, with the numbers for a real radio.
- Drone specifics: flow over a featureless floor, height over steps, ground effect.
- Results of C2 on real logs beside the simulated ones: the first proof of how far the sensor models can be trusted.
