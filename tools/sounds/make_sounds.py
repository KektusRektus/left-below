"""Makes the game's sounds (robots, weapons, bunker, creature, terminal) into game/assets/audio/.

    python tools/sounds/make_sounds.py [name filter]

Everything is synthesised here, so it is ours to license. Same seed, same file. Effects are mono .wav, loops .ogg
(needs ffmpeg). Afterwards every file is measured: peak, DC, silence at the start, the seam of a loop.
Outdoor weather and the APC's engine come from another generator (docs/AUDIO.md).
"""
import os
import subprocess
import sys
import tempfile
import wave
import zlib

import numpy as np

from synth import SR, TAU, Synth, add, band, drive, env, fade_out, level, peak, pink, ring_filter, shot_filter

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "game", "assets", "audio")
MAKERS = {}


def sound(folder, name, variants=1, loop=False, db=-1.0):
    def deco(fn):
        MAKERS[name] = (folder, variants, loop, db, fn)
        return fn
    return deco


# ================================================================ robots: drives (loops; the game bends the pitch)
@sound("robot", "drive_wheels_loop", loop=True, db=-3)
def wheels(s, v):
    """Four small geared motors: brush whine, gear mesh, tyres on gritty concrete."""
    T = 4.0
    out = np.zeros(int(T * SR))
    for k in range(4):
        f = 212 * (1 + 0.012 * (k - 1.5))
        out += s.hum(T, [(f, .5), (2 * f, .35), (3 * f, .5), (6 * f, .30), (9 * f, .16), (12 * f, .10)], 0.006, 5) * s.wander(T, 3, .6, 1)
    grit = s.noise(T, pink(300, 5200)) * s.wander(T, 9, .3, 1) ** 2
    return .22 * out + .30 * grit + .10 * s.noise(T, peak(1900, 8))


@sound("robot", "drive_tracks_loop", loop=True, db=-3)
def tracks(s, v):
    """Two bigger motors, and links slapping over the sprockets."""
    T = 4.0
    out = .20 * s.hum(T, [(96, .8), (192, .6), (288, .5), (576, .35), (864, .2), (101, .7), (202, .5), (606, .3)], 0.008, 4)
    for side in range(2):
        n = 52 + side  # links a loop
        for i in range(n):
            link = s.modes(.09, s.plate(620 * s.rng.uniform(.93, 1.07), 7, 7, .011, .5)) * s.rng.uniform(.5, 1)
            link += .7 * s.burst(.09, band(200, 3000), .0008, .010)
            add(out, link, (i + s.rng.uniform(-.07, .07)) % n * T / n, .30, wrap=True)
    return out + .13 * s.noise(T, pink(120, 3500)) * s.wander(T, 6, .5, 1)


@sound("robot", "drive_servos_loop", loop=True, db=-4)
def servos(s, v):
    """Leg servos working: thin whines that come and go, a holding buzz under them."""
    T = 5.0
    out = .10 * s.hum(T, [(333, .5), (666, .3), (999, .3), (1665, .1)], 0.002)
    for k in range(9):
        f = s.rng.uniform(520, 980)
        out += .22 * s.hum(T, [(f, 1), (2 * f, .5), (3 * f, .28), (5 * f, .12)], 0.05, 6) * s.wander(T, 5) ** 4
    return out + .05 * s.noise(T, band(1500, 7000)) * s.wander(T, 6) ** 2


@sound("robot", "drive_rotors_loop", loop=True, db=-3)
def rotors(s, v):
    """A tinywhoop: four fast little rotors beating against each other, and a lot of air."""
    T = 4.0
    out = np.zeros(int(T * SR))
    for k in range(4):
        f = 455 * (1 + 0.016 * (k - 1.5) + s.rng.uniform(-.004, .004))
        out += s.hum(T, [(f / 2, .15), (f, .9), (2 * f, .6), (3 * f, .4), (4 * f, .25), (6 * f, .12), (8 * f, .06)], 0.007, 7)
    air = s.noise(T, band(700, 7500, 1)) * (1 + .35 * out / np.abs(out).max())
    return .30 * out + .45 * air


@sound("robot", "lidar_loop", loop=True, db=-9)
def lidar(s, v):
    T = 3.0
    return .4 * s.hum(T, [(10, .1), (170, .5), (340, .4), (1020, .35), (2040, .12)], 0.002) + .12 * s.noise(T, band(2000, 9000)) * (1 + .5 * s.hum(T, [(10, 1)]))


@sound("robot", "ratchet_loop", loop=True, db=-4)
def ratchet(s, v):
    """The hopper winds its spring: a small gearmotor under load and the pawl on its wheel."""
    T = 2.0
    out = .25 * s.hum(T, [(305, .8), (610, .6), (915, .45), (1830, .25), (2745, .1)], 0.012, 6)
    n = 46
    for i in range(n):
        add(out, s.modes(.03, [(3100, 1, .002), (4900, .7, .0016), (7400, .4, .001), (1450, .5, .003)]) * s.rng.uniform(.6, 1), i * T / n, .7, wrap=True)
    return out


# ================================================================ robots: single sounds
@sound("robot", "step", variants=6, db=-3)
def step(s, v):
    """A rubber foot on dusty concrete."""
    n = .16
    thud = s.modes(n, [(s.rng.uniform(150, 190), 1, .016), (s.rng.uniform(300, 380), .5, .010), (820, .2, .005)], .001)
    return thud + .55 * s.burst(n, pink(900, 6500), .0008, .012) + .18 * s.burst(n, band(2500, 9000), .01, .03)


@sound("robot", "step_heavy", variants=4, db=-2)
def step_heavy(s, v):
    n = .28
    thud = s.modes(n, [(s.rng.uniform(82, 96), 1, .035), (175, .7, .022), (410, .25, .010)], .001)
    return thud + .4 * s.burst(n, pink(500, 5000), .001, .018) + .25 * s.modes(n, s.plate(900, 5, 5, .02))


@sound("robot", "hop_land", variants=5, db=-2)
def hop_land(s, v):
    """A 60 g hopper comes down on its foot: tick of the tip, spring, plastic body."""
    n = .32
    out = s.modes(n, [(230, .9, .014), (1250, .6, .006), (2900, .5, .004)], .0004)
    out += .5 * s.burst(n, pink(700, 8000), .0005, .008)
    spring = s.modes(n, [(f * s.rng.uniform(.97, 1.03), .22, .05) for f in (640, 1180, 1790, 2480)])
    return out + spring + .2 * s.burst(n, band(3000, 9000), .02, .05)


@sound("robot", "hop_jump", variants=4, db=-2)
def hop_jump(s, v):
    """The spring lets go and four props kick in for the flight."""
    n = .55
    N = int(n * SR)
    t = np.arange(N) / SR
    out = 1.1 * s.modes(n, [(1700, 1, .004), (3300, .6, .003), (520, .8, .02), (260, .6, .02)])
    f = 420 + 240 * (1 - np.exp(-t / .05)) - 260 * np.clip((t - .3) / .25, 0, 1)
    p = np.cumsum(TAU * f / SR)
    whirr = sum(a * np.sin(k * p + s.rng.uniform(0, 6)) for k, a in ((1, .6), (2, .5), (3, .3), (4, .2), (6, .1)))
    e = env(N, [(0, 0), (.02, .3), (.06, 1), (.3, .8), (.55, 0)])
    return out + e * (.30 * whirr + .22 * s.noise(n, band(900, 8000, 1))[:N])


@sound("robot", "fall", variants=4, db=-1)
def fall(s, v):
    """The body hits the floor and everything on it rattles."""
    n = .9
    out = np.zeros(int(n * SR))
    at = 0.0
    for i in range(5):
        hit = s.modes(.3, s.plate(210 * s.rng.uniform(.85, 1.2), 9, 14, .03, .7)) + .8 * s.burst(.3, pink(200, 6000), .0006, .014)
        add(out, hit, at, .55 ** i * s.rng.uniform(.8, 1.1))
        at += s.rng.uniform(.05, .13)
    return fade_out(out, .2)


@sound("robot", "hit", variants=3, db=-1)
def hit(s, v):
    """Something strikes the unit: crushed plastic, a bang through the frame."""
    n = 1.0
    out = 1.3 * s.modes(n, s.plate(130, 12, 24, .06, .5)) + s.burst(n, pink(80, 9000), .0004, .03)
    for i in range(14):
        add(out, s.burst(.05, band(1800, 9000), .0003, .004), s.rng.exponential(.09), s.rng.uniform(.2, .7))
    return fade_out(drive(out, 2.2), .3)


@sound("robot", "servo_strain", variants=3, db=-5)
def servo_strain(s, v):
    n = .7
    N = int(n * SR)
    t = np.arange(N) / SR
    f = 430 + 130 * np.sin(TAU * 1.3 * t + v) - 170 * t
    p = np.cumsum(TAU * f / SR)
    return drive(sum(np.sin(k * p) / k ** .8 for k in (1, 2, 3, 5)), 1.5) * env(N, [(0, 0), (.04, 1), (.5, .8), (.7, 0)])


@sound("robot", "relay_drop", db=-2)
def relay_drop(s, v):
    n = .5
    out = s.modes(n, [(980, .8, .006), (2400, .5, .004)])
    add(out, s.modes(.3, s.plate(520, 6, 8, .018)) + .5 * s.burst(.3, pink(300, 6000), .0005, .01), .13, 1.0)
    add(out, s.modes(.2, s.plate(640, 5, 8, .012)), .22, .4)
    return fade_out(out, .1)


@sound("robot", "servo_move", variants=2, db=-6)
def servo_move(s, v):
    n = .35
    N = int(n * SR)
    f = env(N, [(0, 300), (.05, 760 + 90 * v), (.28, 740 + 90 * v), (.35, 350)])
    p = np.cumsum(TAU * f / SR)
    return sum(np.sin(k * p) / k for k in (1, 2, 3, 5)) * env(N, [(0, 0), (.03, 1), (.3, 1), (.35, 0)])


# ================================================================ payloads and weapons
def explosion(s, n, base, bright, crack=1.0):
    N = int(n * SR)
    t = np.arange(N) / SR
    p = np.cumsum(TAU * (base + base * 1.6 * np.exp(-t / .06)) / SR)
    boom = np.sin(p) * np.exp(-t / (.18 * n)) * np.minimum(1, t / .002)
    body = s.burst(n, pink(35, bright), .0008, .11 * n) + .5 * s.burst(n, pink(30, bright / 5), .02, .25 * n)
    return drive(1.2 * boom + 1.3 * body + crack * s.burst(n, band(1500, 11000), .0002, .009), 2.6)


def heavy(s, x, sub, tail, dirt=1.6):
    """Weight for a gun or a mine: a low thump under it, the walls slapping back, a rumble that rolls away, and a
    microphone that cannot take it."""
    N = len(x)
    t = np.arange(N) / SR
    x = x / np.abs(x).max()
    out = x.copy()
    p = np.cumsum(TAU * (sub + sub * 1.2 * np.exp(-t / .035)) / SR)
    out += .9 * np.sin(p) * np.exp(-t / .16) * np.minimum(1, t / .003)
    for at, g in ((.019, .45), (.034, .38), (.058, .30), (.091, .22), (.137, .15)):
        add(out, x[: int(.5 * SR)] * np.linspace(1, 0, int(.5 * SR)), at * s.rng.uniform(.9, 1.1), g)
    out += .55 * s.burst(N / SR, pink(30, 700), .03, tail)[:N]
    return drive(out, dirt)


@sound("world", "blast", variants=3, db=-0.5)
def blast(s, v):
    """A mine: crack, pressure, then bits of concrete coming down."""
    n = 3.4
    out = heavy(s, explosion(s, n, 42, 4200), 36, .75, 2.4)
    for i in range(45):
        add(out, s.modes(.06, s.plate(s.rng.uniform(700, 3000), 4, 4, .006)), .25 + s.rng.gamma(2, .28), s.rng.uniform(.02, .16))
    return fade_out(out, .5)


@sound("world", "breach", variants=2, db=-0.4)
def breach(s, v):
    """A breaching charge: sharper and drier than a mine, then the door: sheet metal that bends, rings and lands."""
    n = 3.6
    out = heavy(s, explosion(s, n, 54, 7500, 1.8), 40, .6, 2.6)
    add(out, s.modes(1.6, s.plate(150 + 20 * v, 11, 9, .22, .5)), .05, .55)
    for at, g in ((.62, .5), (.78, .32), (.97, .2), (1.21, .1)):
        add(out, s.modes(.7, s.plate(210 + 30 * v, 9, 9, .10, .5)) + .6 * s.burst(.7, pink(120, 4000), .001, .03), at + .05 * v, g)
    return fade_out(drive(out, 1.2), .6)


@sound("world", "blast_far", variants=2, db=-3)
def blast_far(s, v):
    n = 3.0
    return fade_out(shot_filter(explosion(s, n, 38, 500, 0), band(25, 260, 2)), .8)


@sound("world", "shot", variants=3, db=-0.5)
def shot(s, v):
    n = 2.2
    out = heavy(s, explosion(s, n, 70, 6500, 1.6), 52, .42, 2.0)
    add(out, s.modes(.3, s.plate(1500, 6, 5, .03)), .03, .12)
    return fade_out(out, .4)


@sound("robot", "gun_reload", db=-3)
def gun_reload(s, v):
    n = 1.3
    N = int(n * SR)
    out = .16 * servo_move(s, 0)
    out = np.concatenate([out, np.zeros(N - len(out))])
    for at, base, g in ((.30, 900, 1.0), (.44, 1500, .5), (.95, 700, 1.1), (1.02, 2100, .4)):
        add(out, s.modes(.22, s.plate(base, 8, 7, .018, .4)) + .5 * s.burst(.22, band(800, 8000), .0004, .006), at, g)
    return out


@sound("robot", "turret_shot", variants=4, db=-1)
def turret_shot(s, v):
    n = .9
    out = heavy(s, explosion(s, n, 130, 8000, 1.8), 78, .14, 1.6)
    add(out, s.modes(.15, s.plate(2300, 5, 3, .012)), .05, .12)
    return fade_out(out, .2)


@sound("robot", "turret_loop", loop=True, db=-9)
def turret_loop(s, v):
    T = 3.0
    return s.hum(T, [(120, .5), (240, .3), (1880, .12)], .003) + .15 * s.noise(T, band(900, 5000))


@sound("robot", "flame_loop", loop=True, db=-2)
def flame(s, v):
    """Pressurised fuel burning: a roar that flaps."""
    T = 3.0
    flap = s.wander(T, 14, .35, 1) * s.wander(T, 4, .7, 1)
    return drive(1.0 * s.noise(T, pink(60, 1500)) * flap + .35 * s.noise(T, band(2500, 9000)) * s.wander(T, 25, .4, 1), 1.3)


@sound("robot", "siren_loop", loop=True, db=-2)
def siren(s, v):
    T = 2.0
    N = int(T * SR)
    t = np.arange(N) / SR
    p = TAU * (1150 * t - 350 / (TAU * 1.5) * np.cos(TAU * 1.5 * t))
    return drive(np.sin(p) + .5 * np.sin(2 * p) + .4 * np.sin(3 * p), 2.5)


@sound("robot", "decoy_chirp", variants=2, db=-3)
def decoy(s, v):
    """The lure: three wet little calls, near enough to something alive."""
    n = .75
    N = int(n * SR)
    out = np.zeros(N)
    for i, at in enumerate((0, .19, .36)):
        m = int(.15 * SR)
        t = np.arange(m) / SR
        f = 700 + 90 * i + 120 * v + 900 * np.exp(-((t - .05) / .03) ** 2) + 60 * np.sin(TAU * 43 * t)
        p = np.cumsum(TAU * f / SR)
        add(out, (np.sin(p) + .4 * np.sin(2.01 * p)) * np.sin(np.pi * t / .15) ** 1.5, at, .8 + .1 * i)
    return out


@sound("robot", "chirp", db=-1)
def chirp(s, v):
    """The sounder: a short falling sweep, then the room answering."""
    n = 1.4
    out = np.zeros(int(n * SR))
    m = int(.045 * SR)
    t = np.arange(m) / SR
    p = np.cumsum(TAU * (7800 * np.exp(-t / .03) + 1500) / SR)
    c = np.sin(p) * np.sin(np.pi * t / .045) ** .4
    add(out, c, 0, 1.0)
    for i in range(40):
        at = .03 + s.rng.gamma(1.6, .12)
        if at < n - .05:
            add(out, c, at, .22 * np.exp(-at / .28) * s.rng.uniform(.3, 1))
    return fade_out(out, .3)


@sound("robot", "launch", variants=2, db=-2)
def launch(s, v):
    """A low hollow thump out of a tube."""
    n = 1.0
    out = 1.0 * s.modes(n, [(118 + 6 * v, 1, .05), (236, .5, .03), (410, .3, .02)]) + .6 * s.burst(n, pink(80, 1800), .001, .03)
    out = heavy(s, out, 60, .18, 1.5)
    add(out, s.modes(.2, s.plate(1300, 5, 4, .015)), .05, .12)
    return fade_out(out, .3)


@sound("robot", "flashbang", db=-0.3)
def flashbang(s, v):
    """A crack, then ears that ring."""
    n = 3.2
    N = int(n * SR)
    t = np.arange(N) / SR
    out = heavy(s, explosion(s, n, 95, 12000, 2.2), 66, .28, 2.2)
    return fade_out(out + .16 * np.sin(TAU * 4100 * t) * np.exp(-t / .9) * (1 - np.exp(-t / .02)), 1.0)


@sound("robot", "throw", variants=2, db=-4)
def throw(s, v):
    """The pin comes out, the lever flies off, the arm of the launcher swings."""
    n = .55
    out = s.modes(n, s.plate(3100 + 300 * v, 6, 4, .02, .5)) * .6
    add(out, s.modes(.2, s.plate(2100, 6, 4, .012)), .09, .8)
    add(out, s.noise(.3, band(500, 3500))[: int(.3 * SR)] * env(int(.3 * SR), [(0, 0), (.09, 1), (.3, 0)]), .14, .7)
    return fade_out(out, .1)


@sound("robot", "clank", variants=3, db=-5)
def clank(s, v):
    return s.modes(.25, s.plate(1700 + 260 * v, 6, 6, .02, .4)) + .4 * s.burst(.25, band(900, 9000), .0003, .004)


@sound("robot", "strobe_fire", db=-1)
def strobe(s, v):
    n = 1.1
    N = int(n * SR)
    out = 1.2 * s.burst(n, band(600, 12000), .0002, .010) + s.modes(n, [(140, .8, .02), (2600, .5, .01)])
    t = np.arange(N) / SR
    p = np.cumsum(TAU * (900 + 5200 * (1 - np.exp(-t / .7))) / SR)
    return out + .07 * np.sin(p) * env(N, [(0, 0), (.1, 1), (.9, .7), (1.1, 0)])


@sound("robot", "mine_armed", db=-6)
def mine_armed(s, v):
    out = np.zeros(int(.5 * SR))
    for at in (0, .13, .26):
        m = int(.07 * SR)
        t = np.arange(m) / SR
        add(out, np.sin(TAU * 2950 * t) * np.sin(np.pi * t / .07) ** .5, at)
    return out


@sound("world", "tripwire", db=-3)
def tripwire(s, v):
    """The wire twangs, the striker is released. A third of a second later it does not matter."""
    n = .35
    out = s.modes(n, [(f, a, d) for f, a, d in ((410, .9, .06), (823, .6, .045), (1241, .5, .03), (1660, .3, .02), (2490, .2, .012))], .0003)
    add(out, s.modes(.12, [(3800, 1, .003), (5600, .7, .002), (1900, .8, .005)]), .09, 1.2)
    return fade_out(out, .05)


# ================================================================ bunker
@sound("world", "bunker_loop", loop=True, db=-8)
def bunker(s, v):
    """The place itself: air moving far away, a low standing wave, something electric that should be dead."""
    T = 24.0
    out = 1.0 * s.noise(T, pink(28, 160, 2)) * s.wander(T, .25, .5, 1)
    out += .30 * s.noise(T, lambda f: peak(73, 14)(f) + .7 * peak(118, 18)(f) + .3 * peak(231, 25)(f)) * s.wander(T, .2, .1, 1)
    out += .10 * s.noise(T, pink(300, 2600)) * s.wander(T, .35, .1, 1) ** 2
    out += .025 * s.hum(T, [(50, .5), (100, 1), (150, .4), (200, .5), (300, .35), (400, .2)], .0006, 1) * s.wander(T, .15, 0, 1) ** 2
    return out


@sound("world", "vent_loop", loop=True, db=-8)
def vent(s, v):
    T = 12.0
    moan = s.noise(T, lambda f: peak(196, 28)(f) + .6 * peak(293, 34)(f) + .25 * peak(587, 40)(f)) * s.wander(T, .4, 0, 1) ** 2
    return .8 * moan + .35 * s.noise(T, pink(150, 1800)) * s.wander(T, .5, .4, 1)


@sound("world", "drip", variants=6, db=-6)
def drip(s, v):
    """A drop into a puddle: the bubble it traps rings and rises."""
    n = .30
    N = int(n * SR)
    t = np.arange(N) / SR
    f0 = s.rng.uniform(750, 1900)
    p = np.cumsum(TAU * f0 * (1 + 1.1 * t / .06 * (t < .06) + 1.1 * (t >= .06)) / SR)
    late = np.maximum(0, t - .012)
    return .25 * s.burst(n, band(2000, 9000), .0003, .003) + np.sin(p) * np.exp(-late / .018) * np.minimum(1, t / .012) ** 2


@sound("world", "groan", variants=5, db=-3)
def groan(s, v):
    """Steel under load gives a little: stick and slip through a long resonant beam."""
    n = s.rng.uniform(2.2, 3.8)
    N = int(n * SR)
    base = s.rng.uniform(52, 105)
    f = base * (1 + .35 * np.interp(np.arange(N) / N, np.linspace(0, 1, 6), s.rng.uniform(-1, 1, 6)))
    ph = np.cumsum(f / SR) + .03 * np.cumsum(s.noise(n, pink(20, 90))[:N]) / SR * 60
    saw = 2 * (ph % 1) - 1
    e = np.interp(np.arange(N) / N, [0, .15, .4, .7, 1], [0, .8, .5, 1, 0]) ** 1.5
    res = lambda q: peak(q, 9)
    r = [s.rng.uniform(160, 240), s.rng.uniform(330, 520), s.rng.uniform(700, 1100), s.rng.uniform(1500, 2200)]
    return shot_filter(saw * e, lambda x: res(r[0])(x) + .8 * res(r[1])(x) + .5 * res(r[2])(x) + .2 * res(r[3])(x))


@sound("world", "pipe_knock", variants=4, db=-4)
def pipe_knock(s, v):
    """Something knocks on a pipe, a few rooms away. Not evenly enough to be a machine."""
    n = 2.6
    out = np.zeros(int(n * SR))
    f = s.rng.uniform(240, 420)
    pipe = [(f * k ** 1.7 * s.rng.uniform(.98, 1.02), 1 / k ** .7, .32 / k ** .8) for k in range(1, 8)]
    at = .02
    for i in range(int(s.rng.integers(2, 5))):
        add(out, s.modes(1.2, pipe) + .3 * s.burst(1.2, pink(200, 3000), .001, .01), at, s.rng.uniform(.5, 1))
        at += s.rng.uniform(.28, .62)
    return fade_out(shot_filter(out, band(120, 1800, 1)), .6)


@sound("world", "thud_far", variants=4, db=-4)
def thud_far(s, v):
    n = 2.0
    out = s.modes(n, [(s.rng.uniform(38, 55), 1, .22), (88, .5, .12), (140, .2, .06)], .006) + .6 * s.burst(n, pink(30, 220), .004, .16)
    return fade_out(out, .8)


@sound("world", "rubble", variants=4, db=-5)
def rubble(s, v):
    """Crumbs of concrete let go somewhere."""
    n = 2.0
    out = np.zeros(int(n * SR))
    for i in range(int(s.rng.integers(12, 35))):
        f = s.rng.uniform(500, 3500)
        add(out, s.modes(.07, [(f, 1, .004), (f * 2.3, .5, .002)]) + .5 * s.burst(.07, band(800, 8000), .0004, .004), s.rng.gamma(2, .22), (900 / f) ** .7 * s.rng.uniform(.2, 1))
    return fade_out(out, .3)


@sound("world", "gas_loop", loop=True, db=-8)
def gas(s, v):
    T = 5.0
    return s.noise(T, band(2600, 9500, 1)) * s.wander(T, 6, .7, 1) + .25 * s.noise(T, peak(3400, 14)) * s.wander(T, 2, .3, 1)


@sound("world", "anomaly_loop", loop=True, db=-6)
def anomaly(s, v):
    """Close to a magnetic place: beating tones that crawl under the skin of the radio."""
    T = 16.0
    out = np.zeros(int(T * SR))
    for f in (55, 55.4, 82.7, 110.6, 146.3, 147.1, 233.4, 311.2):
        out += s.hum(T, [(f, 1)], .01, .5) * s.wander(T, .3) ** 2 * (80 / f) ** .4
    return out + .25 * s.noise(T, peak(1250, 30)) * s.wander(T, 1.5) ** 4


@sound("world", "whisper", variants=6, db=-6)
def whisper(s, v):
    """Speech with nobody in it: breath through moving formants, syllables, no words."""
    n = s.rng.uniform(1.3, 2.4)
    N = int(n * SR)
    out = np.zeros(N)
    vowels = [(730, 1090, 2440), (270, 2290, 3010), (300, 870, 2240), (530, 1840, 2480), (570, 840, 2410)]
    at = .02
    while at < n - .25:
        d = s.rng.uniform(.09, .22)
        a, b, c = vowels[s.rng.integers(len(vowels))]
        syl = s.noise(d, lambda f: peak(a, 7)(f) + .8 * peak(b, 10)(f) + .5 * peak(c, 12)(f))
        m = len(syl)
        add(out, syl * np.sin(np.pi * np.arange(m) / m) ** .8, at, s.rng.uniform(.4, 1))
        if s.rng.uniform() < .5:
            sib = s.noise(.07, band(4200, 9500))
            add(out, sib * np.hanning(len(sib)), at + d, .4)
        at += d * s.rng.uniform(.8, 1.5)
    return fade_out(out, .15)


# ================================================================ the creature
@sound("world", "thing_step", variants=5, db=-4)
def thing_step(s, v):
    """Bare weight on wet concrete: a soft low slap, and something that drags."""
    n = .5
    out = s.modes(n, [(s.rng.uniform(62, 80), 1, .045), (130, .5, .03)], .003) + .45 * s.burst(n, pink(250, 2400), .002, .022)
    drag = s.noise(n, pink(500, 3200))[: len(out)] * env(len(out), [(0, 0), (.09, 0), (.2, 1), (.42, .2), (.5, 0)])
    return out + .16 * drag


@sound("world", "thing_breath", variants=4, db=-5)
def thing_breath(s, v):
    """In through something too narrow, out through something torn."""
    n = 2.8
    N = int(n * SR)
    a = s.noise(n, lambda f: peak(620, 5)(f) + .6 * peak(1500, 8)(f) + .2 * peak(3100, 6)(f))[:N] * env(N, [(0, 0), (.6, .7), (1.0, 0), (2.8, 0)])
    b = s.noise(n, lambda f: peak(330, 4)(f) + .5 * peak(900, 6)(f))[:N] * env(N, [(0, 0), (1.15, 0), (1.5, 1), (2.5, .25), (2.8, 0)])
    t = np.arange(N) / SR
    rattle = .5 + .5 * np.sign(np.sin(TAU * (23 + 4 * np.sin(TAU * .9 * t)) * t))
    rattle = shot_filter(rattle, band(1, 300, 1))
    return .7 * a + b * (.45 + .75 * rattle)


def voice(s, n, pitch, rough, formants):
    """A throat: pulses at pitch(t) with rough timing, through formants."""
    N = int(n * SR)
    t = np.arange(N) / SR
    jitter = s.noise(n, pink(15, 140))[:N]
    ph = np.cumsum(TAU * pitch(t) * (1 + rough * jitter) / SR)
    src = np.sin(ph) + .7 * np.sin(2 * ph + .4) + .5 * np.sin(3 * ph) + .6 * np.sin(.5 * ph) + .35 * s.noise(n, band(300, 6000))[:N]
    src = drive(src, 3)
    return shot_filter(src, lambda f: sum(a * peak(hz, q)(f) for hz, q, a in formants) + .03)


@sound("world", "thing_growl", variants=4, db=-3)
def thing_growl(s, v):
    n = 2.4
    N = int(n * SR)
    base = s.rng.uniform(44, 62)
    x = voice(s, n, lambda t: base * (1 + .25 * np.sin(np.pi * t / n)), .22, [(240, 3, 1), (560, 5, .7), (1150, 7, .35), (2300, 8, .12)])
    return x * env(N, [(0, 0), (.5, .7), (1.3, 1), (2.4, 0)])


@sound("world", "thing_shriek", variants=3, db=-1)
def thing_shriek(s, v):
    """It has decided."""
    n = 1.9
    N = int(n * SR)
    top = s.rng.uniform(620, 820)
    a = voice(s, n, lambda t: 180 + (top - 180) * (1 - np.exp(-t / .12)) - 320 * np.clip((t - .9) / 1.0, 0, 1), .10, [(900, 3, 1), (1900, 4, .9), (3300, 5, .6), (5200, 5, .25)])
    b = voice(s, n, lambda t: 95 + 60 * np.exp(-t), .3, [(300, 3, 1), (700, 4, .6)])
    return drive((a + .6 * b) * env(N, [(0, 0), (.05, 1), (1.0, .9), (1.9, 0)]), 1.8)


@sound("world", "thing_dies", db=-2)
def thing_dies(s, v):
    n = 3.0
    N = int(n * SR)
    x = voice(s, n, lambda t: 300 * np.exp(-t / .9) + 38, .25, [(420, 3, 1), (1100, 5, .6), (2400, 6, .3)])
    out = x * env(N, [(0, 0), (.04, 1), (.9, .7), (2.2, .2), (3, 0)])
    return add(out, thud_far(s, 0) * .5, 1.5, 1.0)


@sound("world", "husk_step", variants=4, db=-2)
def husk_step(s, v):
    """Too much weight, not enough legs: a thud, wet, and metal that comes along."""
    n = .9
    out = s.modes(n, [(s.rng.uniform(44, 54), 1, .09), (96, .5, .05)], .004) + .5 * s.burst(n, pink(120, 1400), .004, .05)
    add(out, s.modes(.4, s.plate(s.rng.uniform(380, 700), 7, 6, .05, .6)), .16, .16)
    drag = s.noise(n, pink(250, 2600))[: len(out)] * env(len(out), [(0, 0), (.25, 0), (.45, 1), (.8, .2), (.9, 0)])
    return fade_out(out + .20 * drag, .1)


@sound("world", "husk_wail", variants=4, db=-3)
def husk_wail(s, v):
    """Several throats, none of them alone."""
    n = 3.0
    N = int(n * SR)
    out = np.zeros(N)
    for k in range(3):
        f = s.rng.uniform(70, 210)
        w = s.rng.uniform(.5, 1.3)
        x = voice(s, n, lambda t: f * (1 + .10 * np.sin(TAU * w * t) - .12 * t / n), .16, [(320 * (1 + .2 * k), 4, 1), (850, 6, .7), (2100, 7, .25)])
        a = s.rng.uniform(.1, .9)
        out += x * env(N, [(0, 0), (a, .2), (a + .5, 1), (2.4, .5), (3, 0)]) * (1 - .2 * k)
    return drive(out, 1.3)


@sound("world", "swarm_loop", loop=True, db=-6)
def swarm_loop(s, v):
    """Hundreds of hard little feet on concrete, and shells rubbing."""
    T = 4.0
    out = .06 * s.noise(T, band(3500, 9500)) * s.wander(T, 6, .5, 1)
    for i in range(900):
        add(out, s.burst(.012, band(2200, 9000), .0002, .0016) * s.rng.uniform(.1, 1) ** 2, s.rng.uniform(0, T), .5, wrap=True)
    return out


@sound("world", "swarm_dies", variants=2, db=-8)
def swarm_dies(s, v):
    return s.modes(.18, s.plate(1500 + 500 * v, 5, 3, .008, .5)) + 1.0 * s.burst(.18, band(900, 7000), .0005, .012)


@sound("world", "spider_step", variants=5, db=-8)
def spider_step(s, v):
    """One hooked foot finds its hold; a grain of plaster falls."""
    out = s.modes(.3, s.plate(s.rng.uniform(1900, 2900), 5, 3, .006, .5)) + .6 * s.burst(.3, band(1800, 9000), .0003, .003)
    add(out, s.burst(.03, band(3000, 9000), .0002, .002), s.rng.uniform(.08, .2), .25)
    return out


@sound("world", "spider_drop", variants=2, db=-1)
def spider_drop(s, v):
    """All eight let go: a rattle, a hiss, the weight."""
    n = 1.5
    N = int(n * SR)
    out = np.zeros(N)
    for i in range(16):
        add(out, spider_step(s, 0), .015 * i + s.rng.uniform(0, .01), .5)
    out += .8 * s.noise(n, band(2600, 8500))[:N] * env(N, [(0, 0), (.05, 0), (.14, 1), (.6, .5), (1.4, 0), (1.5, 0)])
    add(out, s.modes(.4, [(88, 1, .05), (170, .5, .03)]), .34, .9)
    return fade_out(out, .2)


# ================================================================ the operator's side
@sound("ui", "ui_move", variants=3, db=-9)
def ui_move(s, v):
    return s.modes(.05, [(2300 + 160 * v, .8, .003), (4700, .5, .0018), (900, .5, .004)], .0003)


@sound("ui", "ui_confirm", db=-5)
def ui_confirm(s, v):
    out = s.modes(.3, [(420, 1, .016), (1300, .7, .008), (3100, .4, .004)], .0004)
    return add(out, s.modes(.2, [(610, .8, .012), (1900, .6, .006), (4200, .3, .003)]), .055, .8)


@sound("ui", "ui_deny", db=-8)
def ui_deny(s, v):
    N = int(.22 * SR)
    t = np.arange(N) / SR
    return drive(np.sin(TAU * 155 * t) + .5 * np.sin(TAU * 232 * t), 3) * env(N, [(0, 0), (.005, 1), (.16, 1), (.22, 0)])


@sound("terminal", "screen_on", db=-4)
def screen_on(s, v):
    """A tube warms up: relay, thump of the degauss coil, the line whistle settling."""
    n = 1.8
    N = int(n * SR)
    t = np.arange(N) / SR
    out = s.modes(n, [(700, 1, .006), (2400, .6, .004)])
    out += .8 * np.sin(TAU * 50 * t) * np.exp(-t / .22) * np.minimum(1, t / .01) + .3 * np.sin(TAU * 100 * t) * np.exp(-t / .3)
    p = np.cumsum(TAU * (4000 + 5800 * (1 - np.exp(-t / .25))) / SR)
    return fade_out(out + .035 * np.sin(p) * np.minimum(1, t / .2) + .06 * s.noise(n, band(1000, 9000))[:N] * np.exp(-t / .4), .5)


@sound("terminal", "terminal_loop", loop=True, db=-14)
def terminal_hum(s, v):
    T = 10.0
    return s.hum(T, [(50, .5), (100, 1), (200, .35), (300, .2), (400, .1)], .0004) + .35 * s.noise(T, pink(200, 3000)) + .04 * s.hum(T, [(7800, 1)])


@sound("terminal", "static_loop", loop=True, db=-6)
def static(s, v):
    """The link going bad: hiss with holes and spits in it."""
    T = 8.0
    out = s.noise(T, band(500, 4200, 1)) * s.wander(T, 9, .25, 1) ** 2
    for i in range(70):
        add(out, s.burst(.03, band(700, 5000), .0003, .004), s.rng.uniform(0, T), s.rng.uniform(1, 4), wrap=True)
    return drive(out / 3, 1.5)


@sound("terminal", "link_lost", db=-7)
def link_lost(s, v):
    N = int(.55 * SR)
    t = np.arange(N) / SR
    f = np.where(t < .18, 880, np.where(t < .36, 660, 440))
    return drive(np.sin(np.cumsum(TAU * f / SR)), 1.6) * env(N, [(0, 0), (.004, 1), (.5, 1), (.55, 0)]) + .2 * s.burst(.55, band(800, 4000), .001, .2)


@sound("terminal", "link_back", db=-9)
def link_back(s, v):
    N = int(.26 * SR)
    t = np.arange(N) / SR
    return np.sin(np.cumsum(TAU * np.where(t < .1, 660, 990) / SR)) * env(N, [(0, 0), (.004, 1), (.22, 1), (.26, 0)])


@sound("terminal", "warning", db=-6)
def warning(s, v):
    out = np.zeros(int(.5 * SR))
    m = int(.13 * SR)
    t = np.arange(m) / SR
    b = drive(np.sin(TAU * 1480 * t) + .3 * np.sin(TAU * 2960 * t), 1.5) * env(m, [(0, 0), (.003, 1), (.12, 1), (.13, 0)])
    add(out, b, 0)
    return add(out, b, .2)


@sound("terminal", "still_in", variants=2, db=-14)
def still_in(s, v):
    """A still arrives: the head seeks, two ticks."""
    out = s.modes(.12, [(1700, 1, .003), (3900, .5, .002)])
    return add(out, s.modes(.06, [(1500 + 150 * v, 1, .003), (3600, .5, .002)]), .045, .7)


@sound("terminal", "geiger", variants=4, db=-6)
def geiger(s, v):
    return s.modes(.02, [(s.rng.uniform(2600, 3300), 1, .0009), (6100, .6, .0005), (1100, .4, .0012)], .0001)


@sound("terminal", "glitch", variants=3, db=-7)
def glitch(s, v):
    """The unit's memory takes a hit: the audio channel stutters."""
    n = .5
    out = np.zeros(int(n * SR))
    at = 0.0
    while at < n - .06:
        d = s.rng.uniform(.012, .05)
        m = int(d * SR)
        t = np.arange(m) / SR
        g = np.sign(np.sin(TAU * s.rng.uniform(120, 2600) * t)) if s.rng.uniform() < .6 else s.noise(d, band(300, 8000))[:m] * .7
        add(out, g, at, s.rng.uniform(.2, 1))
        at += d * s.rng.uniform(1, 1.8)
    return out


# ================================================================ intro
@sound("world", "wind_loop", loop=True, db=-6)
def wind(s, v):
    T = 20.0
    gust = s.wander(T, .22, .2, 1)
    out = s.noise(T, pink(40, 420)) * gust
    out += .5 * s.noise(T, lambda f: peak(410, 6)(f) + .6 * peak(660, 8)(f)) * gust ** 3
    return out + .12 * s.noise(T, pink(900, 5000)) * gust ** 2


@sound("world", "hatch_open", db=-2)
def hatch_open(s, v):
    n = 1.9
    out = np.zeros(int(n * SR))
    add(out, s.modes(.5, s.plate(320, 10, 10, .05, .5)), 0, .8)  # the latch
    g = groan(Synth(77), 0)
    add(out, shot_filter(g, band(200, 4000, 1))[: int(1.2 * SR)], .25, .55)
    add(out, s.modes(.7, s.plate(95, 12, 25, .16, .6)) + .4 * s.burst(.7, pink(60, 2500), .001, .05), 1.25, 1.1)
    return fade_out(out, .4)


@sound("world", "hatch_close", db=-1)
def hatch_close(s, v):
    n = 1.8
    out = s.modes(n, s.plate(68, 16, 30, .30, .6)) + .9 * s.burst(n, pink(40, 3000), .0008, .06)
    add(out, s.modes(.4, s.plate(420, 9, 9, .04, .4)), .33, .5)
    return fade_out(drive(out, 1.6), .5)


@sound("world", "door_creak", variants=2, db=-4)
def door_creak(s, v):
    """A rusted hinge: quick stick and slip, the pitch follows how fast the door swings."""
    n = 2.0
    N = int(n * SR)
    t = np.arange(N) / SR
    f = 95 + 330 * np.sin(np.pi * np.clip(t / n, 0, 1)) ** 2 * (1 + .3 * np.sin(TAU * 1.7 * t + v))
    ph = np.cumsum(f * (1 + .06 * s.noise(n, pink(10, 60))[:N]) / SR)
    k = np.diff(np.floor(ph), prepend=0) > 0
    x = shot_filter(k * s.rng.uniform(.5, 1, N), lambda q: peak(780, 10)(q) + .9 * peak(1420, 14)(q) + .6 * peak(2650, 16)(q) + .3 * peak(4100, 14)(q))
    return x * env(N, [(0, 0), (.15, 1), (1.6, .8), (2, 0)])


# ================================================================ doors, arm, charge
@sound("robot", "arm_loop", loop=True, db=-8)
def arm(s, v):
    """Two small gearmotors working against each other, never quite steady."""
    T = 4.0
    out = s.noise(T, lambda f: peak(610, 22)(f) + .7 * peak(915, 26)(f) + .4 * peak(1830, 30)(f)) * s.wander(T, 3, .4, 1)
    return out + .25 * s.noise(T, band(1500, 7000, 1)) * s.wander(T, 5, .2, 1) ** 2


@sound("robot", "pickup", variants=2, db=-4)
def pickup(s, v):
    """Something with corners dropped into a wire basket."""
    n = .6
    out = s.modes(n, s.plate(640 + 130 * v, 9, 14, .05, .5))
    add(out, s.modes(.3, s.plate(980, 7, 12, .03, .5)), .085, .5)
    add(out, s.burst(.2, pink(200, 3000), .001, .012), 0, .6)
    return fade_out(out, .2)


@sound("robot", "snip", db=-5)
def snip(s, v):
    n = .5
    out = s.modes(n, [(3300, 1, .006), (5100, .7, .004), (1250, .6, .012)])
    add(out, s.modes(.35, [(705, .5, .07), (1420, .35, .05), (2210, .2, .03)]), .012, .7)  # the wire lets go
    return fade_out(out, .15)


@sound("robot", "charge_beep", db=-6)
def charge_beep(s, v):
    m = int(.09 * SR)
    t = np.arange(m) / SR
    return (np.sin(TAU * 2100 * t) + .3 * np.sin(TAU * 4200 * t)) * np.sin(np.pi * t / .09) ** .4


@sound("world", "door_open", variants=2, db=-2)
def door_open(s, v):
    """The wheel's bolts draw back, the leaf swings on a dry hinge and knocks against the wall."""
    n = 2.2
    out = np.zeros(int(n * SR))
    add(out, s.modes(.5, s.plate(260 + 40 * v, 10, 12, .06, .5)), 0, .9)
    add(out, s.modes(.3, s.plate(380, 8, 10, .04, .5)), .16, .6)
    add(out, shot_filter(door_creak(Synth(90 + v), v), band(150, 3500, 1))[: int(1.0 * SR)], .25, .35)
    add(out, s.modes(.9, s.plate(74, 14, 28, .22, .6)) + .4 * s.burst(.9, pink(50, 1800), .001, .05), 1.15, 1.0)
    return fade_out(out, .5)


@sound("world", "collapse", variants=2, db=-1)
def collapse(s, v):
    """A steel leaf goes over, broken concrete after it."""
    n = 2.8
    out = np.zeros(int(n * SR))
    add(out, s.modes(1.6, s.plate(58, 18, 34, .35, .7)) + .8 * s.burst(1.6, pink(35, 2200), .001, .10), .05, 1.0)
    add(out, s.modes(.9, s.plate(83, 14, 30, .2, .6)), .38, .5)
    add(out, rubble(Synth(140 + v), 0), .2, .5)
    add(out, rubble(Synth(150 + v), 0), .5, .4)
    return fade_out(drive(out, 1.4), .7)


@sound("world", "lift", db=-2)
def lift(s, v):
    """A freight lift: the brake lets go, a motor under load, chain links over a sprocket, the stop."""
    n = 5.2
    N = int(n * SR)
    t = np.arange(N) / SR
    run = env(N, [(0, 0), (.35, 0), (1.0, 1), (4.3, 1), (4.7, 0), (n, 0)])
    out = np.zeros(N)
    add(out, s.modes(.8, s.plate(120, 12, 22, .12, .6)) + .4 * s.burst(.8, pink(60, 2500), .001, .04), 0, .9)
    p = np.cumsum(TAU * 47 * (.55 + .45 * run) / SR)
    out += run * (.35 * np.sin(p) + .22 * np.sin(2 * p + .4) + .15 * np.sin(5 * p) + .10 * np.sin(11 * p + 1))
    out += .22 * run * s.noise(n, pink(90, 1400))[:N]
    k = .5
    while k < 4.5:
        add(out, s.modes(.22, s.plate(s.rng.uniform(300, 420), 7, 10, .03, .5)), k, .28)
        k += .19 + .012 * s.rng.uniform(-1, 1)
    add(out, s.modes(.6, s.plate(82, 14, 26, .18, .6)) + .5 * s.burst(.6, pink(45, 2000), .001, .05), 4.55, 1.0)
    return fade_out(out, .15)


# ================================================================ writing and measuring
def write_wav(path, x):
    with wave.open(path, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes((np.clip(x, -1, 1) * 32767).astype("<i2").tobytes())


def write_ogg(path, x, rate=SR, channels=1):
    with tempfile.TemporaryDirectory() as d:
        tmp = os.path.join(d, "x.wav")
        write_wav(tmp, x)
        subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", tmp, "-c:a", "libvorbis", "-q:a", "4", "-map_metadata", "-1", "-bitexact", path], check=True)


def main():
    want = sys.argv[1] if len(sys.argv) > 1 else ""
    bad = 0
    for name, (folder, variants, loop, db, fn) in MAKERS.items():
        if want not in name:
            continue
        os.makedirs(os.path.join(ROOT, folder), exist_ok=True)
        for v in range(variants):
            x = fn(Synth(zlib.crc32(name.encode()) + v), v)
            if not loop:
                x = x[max(0, np.argmax(np.abs(x) > .02 * np.abs(x).max()) - 20):]  # no silence before it starts
            x = level(x, db)
            file = name if variants == 1 else f"{name}_{v + 1:02d}"
            notes = []
            if not np.all(np.isfinite(x)):
                notes.append("NOT FINITE")
            if loop:
                # the step over the seam against the steps inside
                jump, usual = abs(x[0] - x[-1]), np.percentile(np.abs(np.diff(x)), 99.9)
                if jump > 1.5 * usual:
                    notes.append(f"SEAM {jump / usual:.1f}")
                write_ogg(os.path.join(ROOT, folder, file + ".ogg"), x)
            else:
                if abs(x[-1]) > .02:
                    notes.append(f"ENDS AT {x[-1]:.2f}")
                first = np.argmax(np.abs(x) > .02 * np.abs(x).max()) / SR
                if first > .08:
                    notes.append(f"STARTS LATE {first:.2f} s")
                write_wav(os.path.join(ROOT, folder, file + ".wav"), x)
            spec = np.abs(np.fft.rfft(x)) ** 2
            f = np.fft.rfftfreq(len(x), 1 / SR)
            bad += len(notes) > 0
            print(f"{folder:9}{file:22}{len(x) / SR:6.2f} s  rms {20 * np.log10(np.sqrt(np.mean(x ** 2)) + 1e-9):6.1f} dB  centre {np.sum(f * spec) / np.sum(spec):6.0f} Hz  {' '.join(notes)}")
    print("problems:", bad)


if __name__ == "__main__":
    main()
