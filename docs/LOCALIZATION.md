# Localization

How the base station and the robot know where the robot is, and how well. Design goal (DESIGN.md pillar 5, Patrik
2026-12-04): the dToF (and later other sensors) is the primary source of the pose; IMU dead reckoning only gives a
rough prior. The reference's matcher (`LeftBelow.Base.Mapping.Matcher`, golden-tested) is the baseline; every
improvement is a separate, measured step.

## Benchmark
`tests/Localization`: scripted missions in bunker 7 with the whole chain (robot, dToF, radio, base station,
correction downlink). After each step the robot stands for 1.5 s and its corrected estimate is compared with the
truth. Missions:
- **out-and-back**: scan spin, a short turn right and back to the start, then out through the north corridor into
  the next room and back (Patrik's report).
- **room-laps**: scan spin, two laps of the start room.
- **out-and-back-scans**: Patrik's path with a scan spin at every stop (what a careful operator does).
- **expeditions** / **expeditions-spin**: three trips out through the corridor into the next room and back to the
  start, without / with a scan spin each time back (Patrik: after several trips the error at home was 10-20 cm).
- **no-scan**: out into the corridor and back without a scan first.

Each variant (the reference matcher, then each improvement switched on) runs every mission. Run (32 seeds per
mission, about 2.5 min):
```powershell
$env:LEFTBELOW_BENCH=32; dotnet test tests -c Release --filter LocalizationBenchmark --logger "console;verbosity=detailed"
```
Without `LEFTBELOW_BENCH` the test runs two seeds as a smoke test.

## Results (median over 32 seeds of each run's value; worst z is the worst run)

Each variant includes the ones above it. The table is regenerated as a whole after each step (an earlier step's
numbers move a little when a later step changes something they share, like the stance floor fix).

| variant | mission | max xy cm | final xy cm | max abs z cm | max yaw deg | map p90 cm | worst z cm |
|---|---|---|---|---|---|---|---|
| reference matcher | out-and-back | 11.1 | 5.3 | 9.8 | 1.06 | 11.2 | 33.5 |
| reference matcher | room-laps | 7.8 | 6.4 | 11.1 | 1.43 | 8.8 | 49.9 |
| reference matcher | out-and-back-scans | 10.5 | 3.4 | 11.5 | 1.75 | 11.0 | 47.0 |
| reference matcher | expeditions | 15.0 | 8.0 | 23.0 | 1.67 | 16.0 | 61.2 |
| reference matcher | expeditions-spin | 13.4 | 2.5 | 16.0 | 1.43 | 16.0 | 55.6 |
| reference matcher | no-scan | 7.3 | 4.3 | 5.9 | 0.41 | 9.6 | 25.7 |
| + stance floor | out-and-back | 9.3 | 4.7 | 8.2 | 0.94 | 9.2 | 15.1 |
| + stance floor | room-laps | 8.2 | 7.0 | 6.2 | 1.54 | 6.6 | 10.7 |
| + stance floor | out-and-back-scans | 10.6 | 2.4 | 7.8 | 1.53 | 9.2 | 13.7 |
| + stance floor | expeditions | 15.0 | 10.3 | 6.9 | 1.67 | 11.8 | 16.1 |
| + stance floor | expeditions-spin | 13.1 | 1.8 | 6.9 | 1.49 | 11.4 | 15.3 |
| + stance floor | no-scan | 6.5 | 3.1 | 4.6 | 0.38 | 9.4 | 7.7 |
| + spin scan | out-and-back | 11.8 | 6.1 | 7.6 | 0.97 | 9.8 | 11.8 |
| + spin scan | room-laps | 7.3 | 6.3 | 4.6 | 1.48 | 6.8 | 13.0 |
| + spin scan | out-and-back-scans | 11.7 | 0.5 | 7.9 | 1.64 | 10.2 | 15.6 |
| + spin scan | expeditions | 17.1 | 11.7 | 5.5 | 1.46 | 12.0 | 10.7 |
| + spin scan | expeditions-spin | 13.3 | 0.4 | 5.6 | 1.45 | 11.4 | 9.5 |
| + spin scan | no-scan | 7.3 | 3.5 | 5.0 | 0.46 | 9.8 | 9.2 |
| + pose graph | out-and-back | 11.8 | 6.1 | 7.6 | 0.97 | 9.8 | 11.8 |
| + pose graph | room-laps | 7.3 | 6.3 | 4.6 | 1.48 | 6.8 | 13.0 |
| + pose graph | out-and-back-scans | 10.9 | 0.6 | 7.9 | 1.61 | 9.2 | 15.6 |
| + pose graph | expeditions | 17.1 | 11.7 | 5.5 | 1.46 | 12.0 | 10.7 |
| + pose graph | expeditions-spin | 13.0 | 0.6 | 5.5 | 1.38 | 11.2 | 13.1 |
| + pose graph | no-scan | 7.3 | 3.5 | 5.0 | 0.46 | 9.8 | 9.2 |
| + assist faces the target | out-and-back | 9.8 | 2.8 | 4.6 | 1.26 | 8.2 | 11.6 |
| + assist faces the target | room-laps | 6.4 | 2.0 | 3.8 | 1.14 | 4.0 | 12.0 |
| + assist faces the target | out-and-back-scans | 8.0 | 0.4 | 4.7 | 1.31 | 8.2 | 16.1 |
| + assist faces the target | expeditions | 13.9 | 7.1 | 6.1 | 1.64 | 11.4 | 12.2 |
| + assist faces the target | expeditions-spin | 12.4 | 0.9 | 7.5 | 1.64 | 11.2 | 15.8 |
| + assist faces the target | no-scan | 7.8 | 6.0 | 4.6 | 0.62 | 9.2 | 7.4 |

Differences of 1-2 cm between variants on missions they do not touch are noise (the medians of 16 and 32 seeds
differ by that much) (every change shifts the radio
timing and with it every run).

The reference matcher's worst runs lose the floor: the height estimate jumps by 20 cm or more in one bad landing,
outside the reach of the registration (30 cm search, 12 cm step limit), and the map is built on the wrong height from
then on. (The first baseline, measured on 8 seeds before the robot sent its foot, was similar: the extra 13 bytes per
stance frame change the radio timing, so every run differs a little.)

## Steps

### 1. Stance floor (2026-12-04)
While standing, the robot's foot rests on the floor. The robot sends where it thinks its foot is (relative to its own
position estimate); the base station looks up the floor the map shows around that foot (the densest height band of
occupied cells within 25 cm, up to 40 cm above or below) and moves the batch and the correction by the median gap.
A wall does not fool it (its cells spread over all heights), and since a revisited floor was mapped earlier at the
right height, a 25 cm jump is pulled back in one batch (`tests/Localization/StanceFloorTests.cs`). Switch:
`BaseStationParams.StanceFloor`. Effect: the height no longer gets lost (worst 8-12 cm instead of 26-50 cm), the map
is cleaner (p90 down 1-3 cm); xy is unchanged, which is the next step's job (scan-to-map submaps).

Left over: the floor estimate sits about 0.5 cm low on average; heights still wobble by up to ~6 cm in flight between
stances. Fixed later (with step 2): next to a crate the densest band was the crate's top 34 cm up, and the fix
lifted the robot onto it; a band's count is now weighted by a Gaussian (12 cm) of its distance from the estimate.

### 2. Spin scans and anchors (2026-12-04)
Where the xy error comes from (measured per step): standing still, a batch of frames sees one direction only (8x8
zones, 45 degrees); the smallest information of x, y and yaw is about 0-1 against a threshold of 20, so the
registration cannot move the pose along the wall it sees, and the error collected in flight stays. Registering a
whole stance as one scan does not help (still one direction: it slid 12-17 cm along corridors, so that was dropped).

A spin in place is different: a full turn sees the room. The base station holds the frames of a spin back (shown as
an orange preview), registers them as one rigid 360 degree scan in full, and only then inserts them. Registered to
the map, this still failed on the way back: a drifting robot redraws the map where it hops (misplaced rays carve the
old walls and draw new ones), so the map follows its error. Hence **anchors** (Patrik's "overlapping scans snap
together"): a separate map of trusted spins only, never overwritten. The first spin is the first anchor; a later spin
registers to the anchors (or, where it does not overlap them, to the map), and if its information is at least 100 in
every direction it corrects the pose and becomes an anchor itself. A spin in a corridor (information 3-17: nothing
pins the corridor's axis) is inserted as usual and corrects nothing.
Switch: `BaseStationParams.SpinScan` (with `SpinScanMinTurn` 300 degrees, `SpinScanMinInformation` 100).

Effect: back at a scanned place, a spin brings the error from 2-18 cm to under 1 cm (final xy 0.3 cm on
out-and-back-scans). It does not help where no anchor reaches (the corridor and the next room: max xy stays about
12 cm) or without spins. Also tried and dropped: registering ordinary batches to the anchors first (end error better
in room-laps, but no gain in max xy and one height loss of 22 cm).

### 3. Pose graph (2026-12-04)
`LeftBelow.Base.Mapping.PoseGraph`: robot poses (x, y, z, yaw) as nodes, measurements as edges, solved by
Gauss-Newton with preconditioned conjugate gradients (deterministic order). Every recorded batch is a node; the
edge to the previous node is the relative pose as placed (odometry plus the sequential scan matching), with a
standard deviation of 4 mm plus 3 % of the distance hopped (yaw: 0.1 degree, 0.5 degree per metre, 1 % of the angle
turned). The first node is fixed (the robot starts where it was placed). A spin registered to the anchors adds a prior
(1 cm, 0.3 degree) on its node, and its edge is set back to the pose before the spin began: the jump the anchors
made is new evidence, which the solve spreads back along the path since the last anchor, and the map is rebuilt
from the moved frames. A loop closure becomes an edge between the old keyframe's node and the current one instead
of the reference's spreading along the path. Other sensors can later add their own edges. Switch:
`BaseStationParams.PoseGraph`.

Effect: only where anchors are, which in the benchmark is the start room: on out-and-back-scans the map p90 goes
from 10.0 to 9.4 cm and the yaw error from 1.74 to 1.58 degrees; other missions have nothing to anchor and are
unchanged. In a test where the drift grows over 6 s between two spins, the frames in the middle of the drift end
up within 3 cm (`SpinScanTests`). Spreading is a guess at where the drift happened (evenly by the odometry
uncertainty), so single runs can get worse in places.

Two details found on the way: the edge must hold the pose from *before* the spin (not after its per-batch
registrations), or the graph agrees with the jump and moves nothing; and skipping per-batch registration during a
spin made the map better (p90 8.6 cm) but the robot's pose worse (max xy 14 cm), so it stays on.

Cost: solving is quick, rebuilding the map from every frame takes about 0.3 ms per frame (0.3 s for 1000 frames, a
minute of driving): the game stalls that long after an anchored spin, like after the reference's loop closures.
Open: rebuild in the background or only the chunks that moved.

Where the xy error is still left: in places no anchor reaches (corridors: nothing pins the corridor axis; the next
room until it has a trusted spin), max xy stays about 10-12 cm. Ideas for later: a wider sensor or a second one
(DESIGN: mixed sensor suites), spins at corridor ends, landing-foot constraints in the graph (the foot does not slide
while standing), and lower odometry drift.

### 4. Looking where it hops (2026-12-04)
After several trips the error at home was still 6-12 cm (expeditions). Findings:
- **Loop closures never closed.** The reference's `tryLoop` ran about 70 times per expedition mission and every fit
  was "ok" with information 0-4 and a correction of about 0: the recent frames and the old stretch both look in one
  direction, so even a 10 cm error is invisible to them (and anything under 12 cm is ignored on purpose). Making
  loop closures graph edges would not change that.
- **Registering ordinary batches to the anchors** instead of the map (x, y, yaw only) did not help either (end error
  10.0 vs 9.4 cm, yaw worse): the map following the drift is not the limit, a batch seeing too little is.
- **Turning during each hop** (the reference's `ScanSpin`, 90-360 degrees per hop) made the map better but the hops
  so much worse (end errors 19-63 cm, falls): dropped.
- **The go-to assist never turned the robot.** It hopped sideways or backwards with the heading it started with, so
  the forward-looking dToF watched a side wall while the drift built up along the hop direction, which nothing saw.

Change: with `HopperParams.AssistFacesTarget` the assist turns the robot towards the target (on the spot first when
more than 25 degrees off, at up to 1.5 rad/s), so the sensor looks where it hops: the wall ahead pins the hop
direction, and the way back looks at the other side. Robot behaviour, not in the reference; on in the game.

Found on the way: turning on the spot means more hops in place and more stance floor fixes, and next to a lower
floor (a room corner) the fix picked the lower floor and kept it (26 cm off). Cells now count less the farther
they are from the foot (`StanceFloorSpread`, Gaussian 10 cm): worst height errors are back under 16 cm.

Effect (32 seeds): room-laps end error 6.3 -> 2.0 cm and map p90 6.8 -> 4.0 cm; out-and-back end 6.1 -> 2.8 cm;
expeditions end 11.7 -> 7.1 cm, max xy 17 -> 14 cm. Worse: the mission without a first scan spin (end 3.5 -> 6.0
cm): turning on the spot into a room nobody has scanned. The far room is still where the error peaks.

Honest note: on expeditions without spins, the reference matcher ends at 8.0 cm and steps 1-3 made it worse (10-12
cm: they fix height and help whenever the robot spins, but do nothing for xy on the way); only this step brings it
back below the reference (7.1 cm). Without a scan spin at home, the end error is mostly luck of the last hops.

### 5. Spinning on every hop, again (2026-12-06, not adopted)
The prototype was used with a 360 or 720 degree spin in every flight (`scanSpin`). Checked again:
- The flight spin control in the port is the same as the reference's (smoothstep over the flight, same gains,
  same reset on a map correction, same 2000 deg/s gyro limit). At 720 degrees the gyro saturates in both.
- With a plain stick (4 seeds, 20 s) neither the reference nor the port falls at 720 degrees. With the go-to
  assist, the port falls on every seed at 720 degrees; at 360 degrees the map gets denser but the xy error on
  expeditions grows to 25-45 cm.
- In that stick sample the port's on-robot estimate was off by 5-28 cm at 720 degrees against 4-10 cm in the
  reference; not explained yet (candidates: ToF frames stamped during the fast turn, motion blur model).

Left open for after VS1. Meanwhile the operator should get manual tools to fix what the software cannot (a
misplaced scan, a doubled wall): see ROADMAP.md.

## 6. Long trips and loop closure (2026-12-06)
`LoopClosureBenchmarkTests` (opt-in: `LEFTBELOW_LOOPS=1 tools/t.sh LoopClosureBenchmark`) drives the unit along an
open-cell route to a room 6-16 m away and back the same way, with the game's settings (stance floor, spin scans,
pose graph, assist faces the target). Error back at the start (final xy, 2 seeds):

| trip | careful (stop every 1.2 m, spins) | quick (legs of 3 m, no spins) | quick, spin at start and back home |
|---|---|---|---|
| 10 m | 1.5 / 0.6 cm | 12.7 / 53.4 cm | 0.2 / 0.2 cm |
| 16 m | – | 51.9 / 11.0 cm | 0.9 cm / fell |

Loop closures are tried 10-20 times per trip but never apply: the matcher registers the last ~1.2 s of frames, and
on a quick trip those look one way down a corridor (information 0). Registering the last 2.5 m of path instead did
not help (corridor degeneracy) and was dropped. A scan spin back at a known place does it: it registers against the
anchor scans and the pose graph spreads the fix. So the base station now says when the unit is back near a place it
passed long ago (`BaseStation.SpinWanted`) and the terminal asks the operator for a scan spin (C).

## 7. The lidar holds the unit in place (2026-12-23)
Two packets (0.1 s, up to 250 points within 8 m) are fitted point to plane to `PlaneMap`, in x, y, z and heading; roll and
pitch come from gravity. Directions the walls do not pin down (along a plain corridor) are left to the odometry. The
quality counts walls only, as floor and ceiling fit wherever the unit is. Longer pieces do not work: when wheels spin, the
odometry smears the scan itself. While the lidar holds, the dToF matching, spin scans and loop closures are not needed.
Off by default (`BaseStationParams.LidarMatch`), so the golden tests stay the reference's; on in the game.

Share of the points more than 10 cm off, and what is left: units with a lidar 1-2 % of the lidar points; a unit may start with its
whole map 5-10 cm off if it skids in the first second; the drone (dToF only) 5-33 %. `MapFit` finds units that lost
their place altogether: coarse over shift and heading, then fine, accepted when found twice in the same place.

## 8. Relays as fixed points (2026-12-23)
A relay knows its own place, and a unit that sees one reports where it measured it (2 cm and 1.2 degrees). One sight says
nothing about the heading, several from different places, or two relays at once, do. Where the unit agrees with two relays
the search for its place on the master map is left out.

12 bunkers, a rover and a drone, a relay from each every 10 s, 60 s; at 24 s the drone's odometry is turned by 40 degrees and
shifted by 0.6 m. Drone's error at the end: 71-552 cm without, 1-14 cm with relays (median 227 -> 4.5 cm); points more than
10 cm off 18 -> 6 %. Without such a knock nothing much changes (lidar units are right to a few cm anyway).

Rover, walker, biped and drone for four minutes, a relay from each every minute, nobody knocked (seeds 3 / 5 / 7): points more than
10 cm off 15 / 27 / 15 -> 4 / 12 / 8 %, the worst unit at the end 19 / 729 / 212 -> 3 / 14 / 70 cm. What it took: an error of more than
35 cm or 8 degrees is put right at once (wheels that spin slide on faster than a solve every few seconds follows), and in height too
(the drone was 1.9 m off).

## The whole chain, looked over (2026-12-24)

IMU and legs, wheels or flow in the unit's Kalman filter -> packets -> the base matches them against the map (dToF planes, lidar,
relays, loops) -> a correction goes back to the unit.

Works well:
- The lidar hold: 1-2 % of the points are more than 10 cm off.
- Relays as marks: a knocked drone's error goes from a median of 227 cm to 4.5 cm.
- Standing feet as a speed measurement, and corrections over 30 cm taken at once instead of blended in.
- Since today height after blows: 1.3 and 2.4 m/s leave a few centimetres. A height lost by a metre is found again on the map's floor.
- Since today the unit knows when it slides, and tells the base how sure it is (below).

Weak, the most useful to mend first:
1. Blasts: of 8 runs each with 7 m/s, 2-5 are still more than 30 cm off 14 s later, bipeds the most; at 4 m/s 3 of 8 bipeds and 1 of 8 walkers. A wrong place that looks alike can be taken (one walker ended metres off).
2. A drone with dToF alone: 5-33 % of the points are more than 10 cm off.
3. Loops rarely close without a relay: one look one way does not tell two places apart.
4. Long smooth corridors leave the way along them to odometry.
5. Blasts beyond 16 g. Of 24 runs with blows of 4 and 7 m/s one walker stayed 2.5 m off in height after it fell.

### How sure the unit is, and looking for it after a blow
The filter was wrongly sure of itself: a rover slid 0.3-4 m and believed to be 5 cm off, because it trusted its standing wheels. Now:
- **Slides** (`WalkerEstimator.Slips`): after a blow at the end of the accelerometer's range, or when wheels or feet disagree with the
  filter, they are left out until the difference is steady for 0.15 s (4 s at most). A drone's optical flow is always believed.
- **`Wander`** goes with every lidar and dToF packet (2 bytes): the speed's standard deviation added up over time. The base takes the
  difference since it last knew the place.
- **The search** (`BaseStation.HoldByLidar`, `PlaneMap.Search`): from 20 cm of doubt on nothing is drawn and the scan is tried all
  around, up to three times the doubt (1-4 m). A place counts when 3 searches, and more than half of them, agree: places that only
  look alike change from scan to scan. Of places that fit about as well the one nearer to the reckoning is taken. After 4 s without one the slower search over the whole map helps. One search takes 7 ms at most.

Error 14 s after a blow, median of 8 runs [cm] and runs over 30 cm:

| unit | 2.4 m/s | 4 m/s | 7 m/s |
|---|---|---|---|
| Rover | 2 (0) | 3 (0) | 4 (3) |
| Walker | 2 (0) | 3 (1) | 4 (2) |
| Biped | 3 (0) | 5 (3) | 140 (5) |
| Scout | 5 (0) | 4 (0) | 22 (3) |

Before, rovers were 16-78 cm off after 2.4 m/s and up to 5 m after 7 m/s. Without blows nothing changes that can be measured: 12 bunkers,
four units, 8.4 % of the points over 10 cm off against 7.7 % (difference 0.7 +- 1.2). Asking for 4 agreeing searches lost more units than it saved.

## Put right by hand (2026-12-26, `base/HandFit.cs`)
For what the automatic search does not find: the operator draws a line along something that lies wrong and one where it belongs.
1. Every three graph nodes are asked how much of each line they show. Runs that show the first and not the second are candidates.
2. For each the drawn move is refined by `MapFit` against everything not in question (the other units, its own record from before), within 45 cm; the place
   nearest to the drawing wins unless another is clearly better, as along a plain wall many are as good. The candidate the move does most good wins.
3. Where it begins and ends is taken from which nodes agree better moved. If the unit had found itself again, what came after stays.
4. If the end of the piece lies a little otherwise than its beginning it is fitted once more alone. Without any map there: as it was drawn.

`HandFitTests`, a jump of 60 to 100 degrees and 64 cm, lines drawn 10 cm off: four of six cases end within 10 cm and 0.5 degrees with a map as good as before
the hit. A drone that saw little but one plain wall ends at 24 cm and 11 degrees in one case (map 29 % off, then 4 %), and at 78 cm along the wall
in the other, where the map had been poor before. A second pair of lines helps there.

Since 2026-12-29 the lines may also follow what the line laser drew. Such points lie along plain walls, where the fit used to slide up to 80 cm; it
now pays for every step away from the drawing (`Keep`, `Slide`, `Twist`), and points with nothing near them count half. Along a laser line: 0 to 4 cm
and up to 6 degrees off afterwards. The hard case with one plain wall: 78 -> 14 cm.

## Looks by what they are worth (2026-12-29, `base/Mapping/Certainty.cs`)
Patrik's idea: put the map together by how far the points of each look scatter. Measured (`CabinetTripTests.Spread`): a unit that stands 4 mm, a hopper in
the air 22 mm and 8 mm more for every rad/s it turns. A look counts `1 / (1 + (spread / 1 cm)^2)`: on the map, in what it clears away, and in the
matching. A certain wall holds, an uncertain copy of it beside it belongs to it and is no second wall.

## The line laser as the gauge (2026-12-29, `base/LaserGauge.cs`)
A unit stands for a sweep, so each piece of one is true to some millimetres. A finished sweep is cut into pieces of 24 frames (its heading wanders on the way
round), later sweeps are laid on earlier ones, and every piece of record that saw something of a sweep from within 3 m is tied to it in the
pose graph, the firmer the more certain its looks are. Floor alone ties nothing. Six trips with one sweep each: walker 13 ties, tracks 0 / 1 / 21, rover 0 / 0. A low
unit rarely sees the walls that were swept, so there the sweep helps least; sweeps from several places help more.

**The gyro's zero while standing** (`WalkerRobot.LearnGyro`). After 3 s of standing the unit takes what its gyro says for the gyro's error. A zero that is
0.4 deg/s wrong is known to 0.03 deg/s after 10 s. With 0.6 s instead of 3 every stop on the way counted as standing. That changed every drive a little and five
navigation tests ended elsewhere; on twelve other bunkers 64 of 67 goals were reached with it and 86 of 88 without, which chance explains. Only long looks need it, so
drives are left as they were.

## A fix from three relays (2026-12-29, `World.LookForMarks`, `BaseStation.Trilaterate`)
Up to 6 m a relay gives distance and direction (section 8). With a clear line the distance alone is measured up to 30 m (4 cm noise, 3 cm per pair of radios).
Three or more give x and y; the height is not solved for, as all relays lie on the floor. Two solutions that are about as good (relays in a row) give no fix.

**One or two distances are left out of the pose graph.** They leave a way to give in, and the heading gives in first: tracks in a corridor went from -3 to +13
degrees. Points more than 10 cm off over 20 trips, hopper / ground units: no distances 12.0 / 11.4 %, all of them 15.5 / 12.5 %, only as a fix 13.0 / 11.5 %.
So the fix does not make an undisturbed trip better, it catches a unit that is lost.

## Metres and the cabinet that went away (2026-12-29)
Both were counted from the map as it was at the moment, and the map moves with every correction. Now:
- floor is counted for each part of the map at the height it has there (a hopper loses height on a long way out);
- a scan counts where the unit thought the cabinet was, and what was scanned once stays scanned, in a save too;
- metres asked for by the job stay reached once they were.
`Metres_and_cabinet_are_still_there_on_the_way_back`, four trips: the metres fall back by 0 to 4 %, 90 to 100 % of the cabinet's points stay.

## The player's settings (2026-12-29, `MapTuning`, page MAP of F6)
Size of a piece (3, 6, 12 frames), pull (0.3, 0.6, 0.9), weighing, laser, distances to relays, moving pieces by itself. A change makes the map anew where it has to.
Points more than 10 cm off over 20 trips, hopper / ground units: small 13.9 / 9.5 %, normal 13.0 / 11.5 %, large 20.7 / 13.2 %. Large pieces are worse
everywhere, as Patrik suspected; small ones help on the ground only, so normal stays the default.

How all of it would be done on a real drone: [SLAM.md](SLAM.md).
