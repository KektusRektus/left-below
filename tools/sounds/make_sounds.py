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


@sound("robot", "turret_shot", variants=4, db=-1)
def turret_shot(s, v):
    n = .9
    out = heavy(s, explosion(s, n, 130, 8000, 1.8), 78, .14, 1.6)
    add(out, s.modes(.15, s.plate(2300, 5, 3, .012)), .05, .12)
    return fade_out(out, .2)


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


# ================================================================ what is still running down there
def motor(s, n, hz, load=.02):
    """A gearmotor whose speed follows hz(t): the poles, the teeth, the brushes."""
    N = int(n * SR)
    t = np.arange(N) / SR
    slip = 1 + load * s.noise(n, pink(3, 40))[:N]
    ph = np.cumsum(TAU * hz(t) * slip / SR)
    x = sum(a * np.sin(k * ph + s.rng.uniform(0, 6)) for k, a in ((1, .5), (2, .6), (3, .25), (7, .30), (14, .16), (21, .08)))
    return x + .10 * s.noise(n, band(1500, 8000))[:N] * (1 + .5 * np.sin(ph))


def hiss(s, n, at, long, lo=1800, hi=9500):
    """A valve lets air out."""
    N = int(n * SR)
    return s.noise(n, band(lo, hi))[:N] * env(N, [(0, 0), (at, 0), (at + .006, 1), (at + long * .4, .35), (at + long, 0), (n, 0)])


@sound("world", "thing_step", variants=5, db=-4)
def thing_step(s, v):
    """The walking mast sets a foot down: rubber over steel, an ankle that has lost its grease."""
    n = .5
    out = s.modes(n, [(s.rng.uniform(70, 86), 1, .035), (164, .5, .025)], .002) + .5 * s.modes(n, s.plate(s.rng.uniform(420, 560), 6, 5, .03, .6)) + .35 * s.burst(n, pink(300, 3000), .001, .014)
    N = len(out)
    f = s.rng.uniform(260, 330)
    servo = motor(s, n, lambda t: f + 180 * np.sin(np.pi * np.clip((t - .10) / .3, 0, 1)))[:N]
    return out + .13 * servo * env(N, [(0, 0), (.10, 0), (.16, 1), (.36, .8), (.42, 0), (.5, 0)])


@sound("world", "thing_idle", variants=4, db=-6)
def thing_idle(s, v):
    """It stands near: a fan with a bent blade spins up and runs down, a head turns a few degrees and stops."""
    n = 2.8
    N = int(n * SR)
    t = np.arange(N) / SR
    speed = 14 + 9 * np.sin(np.pi * t / n)
    ph = np.cumsum(TAU * speed / SR)
    fan = s.noise(n, lambda f: peak(520, 3)(f) + .5 * peak(1400, 5)(f))[:N] * (.6 + .4 * np.sin(ph)) * np.sin(np.pi * t / n)
    out = .8 * fan
    k = 0.0
    while k < n - .1: # the blade touches the cage once a turn
        add(out, s.modes(.03, [(2300, 1, .002), (3700, .5, .0015)]), k, .22 * np.sin(np.pi * k / n))
        k += 1 / float(np.interp(k, t, speed))
    at = s.rng.uniform(1.2, 1.9)
    turn = motor(s, .35, lambda t: 540 - 160 * t) * env(int(.35 * SR), [(0, 0), (.02, 1), (.28, 1), (.35, 0)])
    return add(out, turn, at, .22)


@sound("world", "thing_spool", variants=4, db=-3)
def thing_spool(s, v):
    """It has found something: relays close one after the other and a heavy drive comes up to speed."""
    n = 2.4
    N = int(n * SR)
    base = s.rng.uniform(46, 60)
    x = motor(s, n, lambda t: base * (1 + 2.4 * (1 - np.exp(-t / .8))), .05) * env(N, [(0, 0), (.2, .4), (1.3, 1), (2.4, 0)])
    out = drive(1.2 * x, 1.6)
    for i, at in enumerate((.0, .11, .19, .42)):
        add(out, s.modes(.1, [(900 + 130 * i, 1, .006), (2600, .6, .003), (240, .8, .012)]), at, 1.1)
    return out


@sound("world", "thing_charge", variants=3, db=-1)
def thing_charge(s, v):
    """All drives on full: a cutter runs up and screams on its own bearing."""
    n = 1.9
    N = int(n * SR)
    top = s.rng.uniform(900, 1150)
    a = motor(s, n, lambda t: 160 + (top - 160) * (1 - np.exp(-t / .16)) - 420 * np.clip((t - 1.1) / .8, 0, 1), .03)
    b = motor(s, n, lambda t: 62 + 50 * np.exp(-t / .3), .08)
    ring = shot_filter(s.noise(n, band(1200, 9000))[:N], lambda f: peak(2150, 25)(f) + .7 * peak(3480, 30)(f) + .5 * peak(5900, 30)(f))
    return fade_out(drive((a + .8 * b + 1.2 * ring) * env(N, [(0, 0), (.04, 1), (1.1, .9), (1.9, 0)]), 2.4), .1)


@sound("world", "thing_dies", db=-2)
def thing_dies(s, v):
    """A short in the drive, the motors run down, and it all comes to the floor."""
    n = 3.0
    N = int(n * SR)
    out = drive(motor(s, n, lambda t: 420 * np.exp(-t / .7) + 18, .15) * env(N, [(0, 0), (.02, 1), (.8, .7), (2.0, .15), (3, 0)]), 1.6)
    for i in range(16):
        add(out, s.burst(.05, band(1800, 11000), .0002, .004), s.rng.uniform(0, .9), s.rng.uniform(.4, 1.3))
    for i in range(5):
        add(out, s.modes(.6, s.plate(s.rng.uniform(140, 420), 9, 10, .06, .6)), 1.35 + .13 * i * s.rng.uniform(.7, 1.3), 1.3 * .7 ** i)
    return fade_out(add(out, thud_far(s, 0) * .6, 1.35, 1.0), .3)


@sound("world", "loader_step", variants=4, db=-2)
def loader_step(s, v):
    """Two hundred kilograms on a steel foot, and the hydraulics that lift the next one."""
    n = 1.0
    out = s.modes(n, [(s.rng.uniform(40, 50), 1, .10), (92, .6, .06)], .003) + .7 * s.modes(n, s.plate(s.rng.uniform(210, 300), 10, 9, .07, .6)) + .5 * s.burst(n, pink(120, 1800), .002, .04)
    N = len(out)
    pump = motor(s, n, lambda t: 96 + 26 * np.sin(np.pi * t / n), .04)[:N] * env(N, [(0, 0), (.25, 0), (.4, 1), (.85, .6), (1, 0)])
    return fade_out(out + .22 * pump + .10 * hiss(s, n, .28, .3)[:N], .1)


@sound("world", "loader_horn", variants=4, db=-3)
def loader_horn(s, v):
    """It still gives way signals: a buzzer with a dying membrane, or the beeper for going backwards."""
    n = 2.6
    N = int(n * SR)
    t = np.arange(N) / SR
    if v % 2 == 0:
        f = s.rng.uniform(172, 196) * (1 - .06 * t) * (1 + .02 * s.noise(n, pink(1, 12))[:N])
        ph = np.cumsum(TAU * f / SR)
        x = np.sign(np.sin(ph)) * .6 + np.sin(2.01 * ph) + .6 * np.sin(3 * ph)
        x = shot_filter(drive(x, 3), lambda f: peak(420, 3)(f) + .7 * peak(1250, 5)(f) + .3 * peak(2700, 6)(f))
        return x * s.wander(n, 14, .25, 1)[:N] * env(N, [(0, 0), (.03, 1), (1.7, .8), (1.9, 0), (2.6, 0)])
    on = ((t % .86) < .42).astype(float)
    on = shot_filter(on, band(0, 260, 1))
    ph = np.cumsum(TAU * (1010 - 90 * t / n - 160 * np.clip((t % .86) - .25, 0, 1)) / SR)
    return fade_out(drive((np.sin(ph) + .5 * np.sin(2 * ph) + .3 * np.sin(3 * ph)) * on, 2) * .8 + .1 * s.noise(n, band(900, 5000))[:N] * on, .06)


@sound("world", "ticks_loop", loop=True, db=-6)
def ticks_loop(s, v):
    """Magnet feet on concrete and steel, a hundred a second, over little motors that are never quite in tune."""
    T = 4.0
    out = .05 * s.noise(T, band(3500, 9500)) * s.wander(T, 6, .5, 1)
    out += .10 * s.hum(T, [(f, a) for f, a in ((612, 1), (655, .8), (701, .9), (1224, .5), (1311, .4), (2103, .3))], .01, 5)
    for i in range(520):
        k = s.rng.uniform(2600, 5200)
        add(out, s.modes(.014, [(k, 1, .0014), (1.7 * k, .6, .0009), (.4 * k, .5, .002)]) * s.rng.uniform(.1, 1) ** 2, s.rng.uniform(0, T), .6, wrap=True)
    return out


@sound("world", "ticks_dies", variants=2, db=-8)
def ticks_dies(s, v):
    out = s.modes(.3, s.plate(1500 + 500 * v, 5, 3, .012, .5)) + s.burst(.3, band(900, 7000), .0005, .012)
    return add(out, motor(s, .2, lambda t: 1300 * np.exp(-t / .07)) * env(int(.2 * SR), [(0, 1), (.2, 0)]), .02, .25)


@sound("world", "vent_rattle", variants=3, db=-5)
def vent_rattle(s, v):
    """Something small goes over sheet metal inside the wall."""
    n = 1.1
    out = np.zeros(int(n * SR))
    at = 0.0
    while at < .9:
        add(out, s.modes(.16, s.plate(s.rng.uniform(330, 760), 8, 7, .03, .7)) + .3 * s.burst(.16, band(1500, 8000), .0003, .004), at, s.rng.uniform(.25, 1))
        at += s.rng.uniform(.03, .11)
    return fade_out(out, .2)


@sound("world", "rigger_step", variants=4, db=-9)
def rigger_step(s, v):
    """Clamps let go and take hold again, one after another."""
    n = .34
    out = np.zeros(int(n * SR))
    for i in range(3):
        at = i * .08 * s.rng.uniform(.8, 1.2)
        add(out, s.modes(.08, [(1500 * s.rng.uniform(.9, 1.1), 1, .004), (3300, .6, .002), (520, .7, .008)]), at, s.rng.uniform(.6, 1))
    return out + .12 * hiss(s, n, .03, .10)


@sound("world", "rigger_run", variants=3, db=-5)
def rigger_run(s, v):
    n = .95
    out = .16 * motor(s, n, lambda t: 430 + 120 * np.sin(np.pi * t / n)) * env(int(n * SR), [(0, 0), (.05, 1), (.85, 1), (.95, 0)])
    for i in range(15):
        add(out, s.modes(.07, [(1500 * s.rng.uniform(.85, 1.2), 1, .004), (3400, .6, .002), (460, .8, .008)]), i * .06 * s.rng.uniform(.9, 1.1), s.rng.uniform(.5, 1))
    return out


@sound("world", "rigger_ratchet", variants=4, db=-9)
def rigger_ratchet(s, v):
    """All that is to be heard while it hangs there: a pawl on a wheel, slower and slower."""
    n = 1.2
    out = np.zeros(int(n * SR))
    at, gap = 0.0, s.rng.uniform(.03, .05)
    while at < .95:
        add(out, s.modes(.03, [(2900, 1, .002), (4700, .6, .0014), (1300, .5, .003)]), at, s.rng.uniform(.6, 1))
        at += gap
        gap *= 1.16
    return out


@sound("world", "rigger_drop", variants=2, db=-2)
def rigger_drop(s, v):
    """Eight clamps open at once, a cable runs off its drum."""
    n = 1.0
    N = int(n * SR)
    out = 1.2 * s.modes(n, s.plate(620, 9, 8, .03, .6)) + .8 * hiss(s, n, .0, .25)[:N]
    return fade_out(out + .7 * motor(s, n, lambda t: 300 + 900 * t, .06) * env(N, [(0, 0), (.03, 1), (.42, 1), (.5, 0), (1, 0)]), .2)


@sound("world", "rigger_dies", db=-3)
def rigger_dies(s, v):
    n = 1.8
    N = int(n * SR)
    out = .6 * motor(s, n, lambda t: 700 * np.exp(-t / .35) + 20, .12) * env(N, [(0, 1), (.8, .3), (1.8, 0)])
    out += hiss(s, n, .05, 1.1)[:N] * .5
    for i in range(8):
        add(out, s.modes(.3, s.plate(s.rng.uniform(500, 1100), 7, 6, .03, .6)), .1 + .1 * i * s.rng.uniform(.8, 1.4), .8 ** i)
    return fade_out(out, .3)


@sound("world", "sentry_challenge", variants=2, db=-2)
def sentry_challenge(s, v):
    """Two tones, then a request from a speech chip that nobody has cleaned for decades."""
    n = 2.4
    N = int(n * SR)
    t = np.arange(N) / SR
    tone = np.where(t < .16, 1180, np.where(t < .34, 1480, 0))
    out = .8 * np.sin(np.cumsum(TAU * tone / SR)) * (tone > 0) * env(N, [(0, 0), (.004, 1), (.33, 1), (.35, 0), (2.4, 0)])
    at = .5
    for a, b, d in ((420, 1900, .16), (300, 2300, .12), (650, 1100, .2), (500, 1700, .10), (360, 850, .22), (560, 1850, .14), (310, 2100, .26)):
        m = int(d * SR)
        u = np.arange(m) / SR
        buzz = np.sign(np.sin(TAU * 98 * u)) + .3 * s.noise(d, band(500, 6000))[:m]
        add(out, shot_filter(buzz, lambda f: peak(a, 9)(f) + .8 * peak(b, 12)(f) + .3 * peak(3200, 9)(f)) * np.hanning(m) ** .4, at, 1.1)
        at += d + s.rng.uniform(.015, .05)
    return drive(shot_filter(drive(out, 3), band(350, 3600, 2)), 1.6)


@sound("world", "sentry_shot", variants=4, db=-0.5)
def sentry_shot(s, v):
    """One round of an automatic gun in a concrete room."""
    n = .9
    return fade_out(heavy(s, explosion(s, n, 62, 6500, 1.6), 55, .28, 2.2) + .15 * s.modes(n, s.plate(900 + 60 * v, 6, 6, .03, .6)), .25)


@sound("world", "sentry_turn", variants=3, db=-9)
def sentry_turn(s, v):
    """The head goes from one end to the other."""
    n = 1.3
    N = int(n * SR)
    f = s.rng.uniform(300, 360)
    out = .5 * motor(s, n, lambda t: f * (1 - .5 * np.exp(-t / .06))) * env(N, [(0, 0), (.04, 1), (1.05, 1), (1.12, 0), (1.3, 0)])
    return add(out, s.modes(.1, [(980, 1, .006), (2700, .5, .003)]), 1.12, .5)


@sound("world", "sentry_dies", db=-2)
def sentry_dies(s, v):
    n = 2.2
    N = int(n * SR)
    out = .7 * motor(s, n, lambda t: 520 * np.exp(-t / .5) + 12, .1) * env(N, [(0, 1), (1.4, .4), (2.2, 0)])
    out += .5 * hiss(s, n, .1, 1.4, 900, 6000)[:N]
    for i in range(22):
        add(out, s.burst(.06, band(1500, 11000), .0002, .005), s.rng.exponential(.35), s.rng.uniform(.3, 1.2))
    return fade_out(add(out, s.modes(.7, s.plate(260, 10, 10, .07, .6)), .55, 1.0), .3)


@sound("world", "steam", variants=2, db=-3)
def steam(s, v):
    """A split pipe lets go for two and a half seconds."""
    n = 3.0
    N = int(n * SR)
    x = s.noise(n, lambda f: band(700, 11000, 1)(f) + 1.5 * peak(2600 + 300 * v, 14)(f))[:N]
    out = x * env(N, [(0, 0), (.05, 1), (2.0, .8), (2.5, .2), (3, 0)]) * s.wander(n, 9, .7, 1)[:N]
    for i in range(3):
        add(out, s.modes(.4, s.plate(s.rng.uniform(300, 500), 7, 8, .05, .6)), .07 * i, .8)
    return out


@sound("world", "zap", variants=3, db=-3)
def zap(s, v):
    """Mains through something that was not built for it."""
    n = .5
    N = int(n * SR)
    t = np.arange(N) / SR
    x = s.noise(n, band(900, 12000))[:N] * (np.abs(np.sin(TAU * 50 * t)) ** 6) + .4 * np.sign(np.sin(TAU * 100 * t))
    return fade_out(drive(x * env(N, [(0, 0), (.002, 1), (.12, .9), (.2, .15), (.3, .5), (.36, 0), (.5, 0)]), 2.5) + .8 * s.burst(n, band(1500, 12000), .0002, .006), .05)


@sound("world", "smoulder_loop", loop=True, db=-10)
def smoulder_loop(s, v):
    """Cable insulation, going slowly."""
    T = 6.0
    out = .10 * s.noise(T, pink(300, 4000)) * s.wander(T, 3, .4, 1)
    for i in range(110):
        add(out, s.burst(.02, band(1200, 9000), .0002, .0012), s.rng.uniform(0, T), s.rng.uniform(.05, .8) ** 2, wrap=True)
    return out


@sound("world", "bones", variants=4, db=-6)
def bones(s, v):
    """Somebody who has been here for a long time is moved."""
    n = .8
    out = .25 * s.noise(n, pink(400, 4500))[: int(n * SR)] * env(int(n * SR), [(0, 0), (.05, 1), (.35, .4), (.8, 0)]) # cloth
    at = 0.0
    for i in range(int(s.rng.integers(5, 9))):
        k = s.rng.uniform(620, 1500)
        add(out, s.modes(.09, [(k, 1, .010), (2.3 * k, .5, .005), (3.9 * k, .25, .003)], .0004), at, s.rng.uniform(.3, 1))
        at += s.rng.exponential(.06)
    return out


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


@sound("terminal", "alarm_sentry", db=-4)
def alarm_sentry(s, v):
    """Interrogation received: four hard pips and a long one, all on one note."""
    N = int(1.15 * SR)
    t = np.arange(N) / SR
    gate = np.zeros(N)
    for a, d in ((0, .07), (.13, .07), (.26, .07), (.39, .07), (.56, .5)):
        gate[int(a * SR):int((a + d) * SR)] = 1
    gate = shot_filter(gate, band(0, 400, 1))
    return fade_out(drive(np.sin(TAU * 1240 * t) + .5 * np.sin(TAU * 1860 * t), 2.5) * gate, .05)


@sound("terminal", "link_back", db=-9)
def link_back(s, v):
    N = int(.26 * SR)
    t = np.arange(N) / SR
    return np.sin(np.cumsum(TAU * np.where(t < .1, 660, 990) / SR)) * env(N, [(0, 0), (.004, 1), (.22, 1), (.26, 0)])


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

@sound("robot", "pickup", variants=2, db=-4)
def pickup(s, v):
    """Something with corners dropped into a wire basket."""
    n = .6
    out = s.modes(n, s.plate(640 + 130 * v, 9, 14, .05, .5))
    add(out, s.modes(.3, s.plate(980, 7, 12, .03, .5)), .085, .5)
    add(out, s.burst(.2, pink(200, 3000), .001, .012), 0, .6)
    return fade_out(out, .2)


@sound("robot", "paper", variants=2, db=-9)
def paper(s, v):
    """A stiff old sheet picked up and turned: many small creases, thick in two places."""
    n = .75
    out = np.zeros(int(n * SR))
    for at, m, loud in ((.02, 22, .6), (.30 + .05 * v, 40, 1.0)):
        for _ in range(m):
            t = at + abs(s.rng.normal(0, .075))
            add(out, s.burst(.03, pink(1200, 9000), .0008, .003 + .006 * s.rng.random()), t, loud * s.rng.uniform(.15, 1))
    return fade_out(out, .15)


@sound("robot", "snip", db=-5)
def snip(s, v):
    n = .5
    out = s.modes(n, [(3300, 1, .006), (5100, .7, .004), (1250, .6, .012)])
    add(out, s.modes(.35, [(705, .5, .07), (1420, .35, .05), (2210, .2, .03)]), .012, .7)  # the wire lets go
    return fade_out(out, .15)


# ================================================================ the strong arms: driver, grinder, saw, shears


def motor(s, seconds, base, whine, rough, dirt=(400, 7000)):
    """A small geared motor at full speed: its turns, the teeth of the gears over them, the brushes."""
    out = s.hum(seconds, [(base, .5), (2 * base, .35), (3 * base, .18), (whine, .30), (2 * whine, .12), (whine + base, .10), (whine - base, .10)], .006, 5)
    return out + rough * s.noise(seconds, pink(*dirt))


def around(seconds, count, make):
    """So many short sounds evenly in a loop; the last ones ring on into its beginning."""
    out = np.zeros(int(seconds * SR))
    for k in range(int(round(count))):
        x = make(k)
        at = int(k * len(out) / round(count))
        np.add.at(out, (at + np.arange(len(x))) % len(out), x)
    return out


def bite(s, x, seconds, rate, depth):
    """The load of a cut: it comes and goes unevenly, many times a second."""
    n = len(x)
    return x * (1 - depth + depth * np.resize(s.wander(seconds, rate), n))


@sound("robot", "driver_loop", loop=True, db=-7)
def driver_loop(s, v):
    """The screw head turns."""
    return motor(s, 2.0, 96, 1240, .10)


@sound("robot", "grinder_loop", loop=True, db=-6)
def grinder_loop(s, v):
    """A cutting disc at full speed, in the air."""
    T = 2.0
    return motor(s, T, 178, 2130, .16) + .22 * s.noise(T, band(2500, 9000))


@sound("robot", "grinder_cut_loop", loop=True, db=-3)
def grinder_cut_loop(s, v):
    """The disc in steel: a scream that wavers, and sparks."""
    T = 2.4
    scream = s.hum(T, [(2640, .5), (3890, .45), (5270, .3), (6810, .2), (1320, .2)], .02, 9)
    out = bite(s, scream + .8 * s.noise(T, band(2600, 11000)), T, 14, .6)
    return drive(out + .4 * s.hum(T, [(158, .7), (316, .5), (474, .3)], .015, 6), 1.6)


@sound("robot", "saw_loop", loop=True, db=-4)
def saw_loop(s, v):
    """The chain runs round its bar in the air: a hydraulic motor, links over the nose, the slap of a slack side."""
    T = 2.4
    out = motor(s, T, 88, 1180, .15, (150, 4000)) + .5 * s.hum(T, [(44, .7), (330, .45), (660, .30), (990, .18)], .012, 5)
    links = around(T, 40 * T, lambda k: s.modes(.05, [(1900 + 240 * (k % 3), 1, .004), (3700, .6, .003), (520, .5, .006)]) * s.rng.uniform(.35, 1))
    return out + .45 * links + .14 * s.noise(T, band(3000, 10000))


@sound("robot", "saw_cut_loop", loop=True, db=-1)
def saw_cut_loop(s, v):
    """A diamond chain in concrete: a roar with grit in it, every segment a blow, no note one could sing."""
    T = 3.0
    grit = bite(s, s.noise(T, pink(120, 5200)), T, 22, .55)
    low = s.hum(T, [(62, .8), (124, .6), (186, .4), (248, .3)], .03, 7)
    teeth = around(T, 40 * T, lambda k: s.modes(.05, [(s.rng.uniform(260, 420), 1, .010), (s.rng.uniform(900, 1700), .7, .005)]) * s.rng.uniform(.3, 1))
    return drive(1.0 * grit + .7 * teeth + .6 * low, 1.8)


@sound("robot", "saw_jam", variants=2, db=-1)
def saw_jam(s, v):
    """The chain catches on steel: a bang, the bar kicks, the motor stands against it and gives up."""
    n = 1.1
    N = int(n * SR)
    t = np.arange(N) / SR
    out = 1.2 * s.burst(n, band(250, 8000), .0002, .016) + s.modes(n, [(74, 1.1, .07), (260, .8, .05), (1050 + 90 * v, .6, .04)])
    for at, g in ((.06, .6), (.11, .4), (.15, .22)):
        add(out, s.modes(.25, s.plate(720 + 60 * v, 7, 8, .05, .5)), at, g)
    p = np.cumsum(TAU * (210 * np.exp(-t / .16) + 38) / SR)
    out += .5 * np.sign(np.sin(p)) * env(N, [(0, 0), (.02, .5), (.35, .35), (.6, 0), (n, 0)])
    return fade_out(drive(out, 1.5), .3)


@sound("robot", "hammer_loop", loop=True, db=-1)
def hammer_loop(s, v):
    """A breaker on concrete, fourteen blows a second: steel on steel, steel on stone, the wall under it."""
    T = 2.0
    blows = around(T, 14 * T, lambda k: (s.modes(.16, [(82, 1.2, .022), (190, .8, .016), (940 + 40 * (k % 3), .7, .008), (2350, .5, .005)]) + .7 * s.burst(.16, pink(250, 6500), .0003, .012)) * s.rng.uniform(.75, 1))
    return drive(blows + .16 * s.noise(T, pink(200, 5000)), 1.7)


@sound("world", "concrete_cracks", variants=3, db=-1)
def concrete_cracks(s, v):
    """A crack runs through a block that nothing holds: one dry report, and it runs on, and sand after it."""
    n = 1.5
    out = 1.3 * s.burst(n, band(180, 9000), .0001, .010) + s.modes(n, [(66 + 6 * v, 1.2, .08), (210, .9, .05), (720, .5, .02)])
    at = .03
    while at < .55:
        add(out, 1.0 * s.burst(.12, band(700, 9000), .0001, .004) + s.modes(.12, [(s.rng.uniform(500, 1800), .7, .006)]), at, s.rng.uniform(.15, .7) * (1 - at))
        at += s.rng.uniform(.02, .10)
    m = int(1.1 * SR)
    add(out, s.noise(1.1, band(2500, 9000))[:m] * env(m, [(0, 0), (.1, 1), (.5, .3), (1.1, 0)]), .2, .07)
    return fade_out(drive(out, 1.4), .5)


@sound("world", "mesh_falls", variants=2, db=-2)
def mesh_falls(s, v):
    """A mesh of bars goes over: a long loose ring, twice on the floor, and it shivers to a stop."""
    n = 2.2
    out = np.zeros(int(n * SR))
    for at, g in ((.02, 1), (.21, .5), (.31, .3), (.37, .18)):
        for hz in (180, 340, 610): add(out, s.modes(1.4, s.plate(hz + 14 * v, 7, 7, .30, .5)), at + s.rng.uniform(0, .02), .5 * g)
        add(out, s.burst(.3, band(300, 7000), .0003, .012), at, .7 * g)
    return fade_out(drive(out, 1.2), .8)


@sound("robot", "screw_out", variants=3, db=-8)
def screw_out(s, v):
    """The last turn of a screw: it lets go, and lands somewhere below."""
    n = .7
    out = np.zeros(int(n * SR))
    add(out, s.modes(.1, [(2400 + 180 * v, 1, .008), (4100, .5, .005)]), 0, .8)
    for at, g in ((.26, .7), (.34, .4), (.39, .25), (.42, .15)):
        add(out, s.modes(.15, s.plate(3900 + 300 * v, 5, 3, .018, .5)), at + .01 * v, g)
    return fade_out(out, .1)


@sound("robot", "cut_through", variants=2, db=-4)
def cut_through(s, v):
    """The cut is through: the load drops off, the piece settles a hair."""
    n = .9
    out = s.modes(n, s.plate(420 + 60 * v, 9, 9, .10, .5)) + .5 * s.burst(n, pink(200, 6000), .001, .05)
    add(out, s.modes(.4, [(118, 1, .05), (236, .5, .03)]), .10, .8)
    return fade_out(out, .3)


@sound("robot", "motor_trip", db=-5)
def motor_trip(s, v):
    """The motor protects itself: the relay drops, the disc runs down, one long low tone."""
    n = 1.3
    N = int(n * SR)
    t = np.arange(N) / SR
    out = s.modes(n, [(1700, 1, .006), (820, .8, .01)])
    p = np.cumsum(TAU * 900 * np.exp(-t / .5) / SR)
    out += .18 * np.sin(p) * np.exp(-t / .4)
    return fade_out(out + .35 * np.sign(np.sin(TAU * 310 * t)) * env(N, [(0, 0), (.30, 0), (.31, 1), (.85, 1), (.86, 0), (n, 0)]), .1)


@sound("robot", "shears_close", variants=2, db=-6)
def shears_close(s, v):
    """The pump of the shears leans on a bar: a hydraulic groan that climbs."""
    n = 1.0
    N = int(n * SR)
    t = np.arange(N) / SR
    p = np.cumsum(TAU * (150 + 95 * t / n + 6 * v) / SR)
    x = .5 * np.sin(p) + .35 * np.sin(2 * p + .6) + .22 * np.sin(5 * p) + .12 * np.sin(9 * p)
    return fade_out((x + .22 * s.noise(n, band(700, 5000))[:N]) * env(N, [(0, 0), (.06, .8), (.9, 1), (1, 0)]), .06)


@sound("robot", "bar_cut", variants=2, db=-1)
def bar_cut(s, v):
    """A reinforcing bar gives way all at once, and the whole wall hears it."""
    n = 1.4
    out = 1.2 * s.burst(n, band(300, 9000), .0002, .012) + s.modes(n, [(92, 1.0, .06), (310, .8, .05), (1240, .6, .03)])
    add(out, s.modes(1.2, s.plate(610 + 70 * v, 9, 9, .28, .5)), .004, .55)
    return fade_out(drive(out, 1.5), .5)


@sound("robot", "cable_tear", variants=2, db=-5)
def cable_tear(s, v):
    """A cable that was still in it is torn out by the strands."""
    n = .5
    out = np.zeros(int(n * SR))
    k = 0.0
    while k < .16:
        add(out, s.modes(.06, [(s.rng.uniform(1800, 5200), 1, .004), (900, .5, .006)]), k, s.rng.uniform(.3, 1))
        k += s.rng.uniform(.006, .022)
    return fade_out(out + .4 * s.burst(n, pink(300, 5000), .01, .07), .1)


@sound("robot", "part_out", variants=2, db=-5)
def part_out(s, v):
    """Something comes out of its seat: scrapes along, clicks free."""
    n = .55
    out = np.zeros(int(n * SR))
    m = int(.22 * SR)
    add(out, s.noise(.22, band(700, 4200))[:m] * env(m, [(0, 0), (.05, .5), (.18, 1), (.22, 0)]), 0, .3)
    add(out, s.modes(.3, s.plate(760 + 90 * v, 7, 8, .04, .5)), .21, .9)
    return fade_out(out, .15)


@sound("robot", "fuse_in", db=-5)
def fuse_in(s, v):
    """A knife fuse goes into its clips: two springs, a hum behind them."""
    n = .6
    out = np.zeros(int(n * SR))
    for at, hz in ((0, 1900), (.035, 2300)):
        add(out, s.modes(.2, [(hz, 1, .012), (2.7 * hz, .5, .006), (420, .6, .02)]), at, .9)
    t = np.arange(len(out)) / SR
    return fade_out(out + .10 * np.sin(TAU * 100 * t) * np.exp(-t / .2), .2)


@sound("robot", "isolator", db=-3)
def isolator(s, v):
    """A big rotary switch is pulled: spring, contacts, the hum behind it stops."""
    n = .7
    out = s.modes(n, [(240, 1, .04), (690, .7, .03), (1850, .8, .015), (3200, .5, .008)])
    add(out, s.modes(.4, s.plate(330, 8, 9, .06, .5)), .055, .9)
    return fade_out(out, .2)


@sound("world", "drawer", variants=2, db=-4)
def drawer(s, v):
    """A steel drawer that has not moved for years runs out on its rollers and hits the stop."""
    n = 1.0
    N = int(n * SR)
    out = .30 * s.noise(n, pink(180, 3600))[:N] * env(N, [(0, 0), (.04, 1), (.42, .8), (.5, 0), (n, 0)])
    k = .02
    while k < .46:
        add(out, s.modes(.08, s.plate(1300 + 200 * v, 5, 4, .010, .5)), k, .25)
        k += s.rng.uniform(.03, .055)
    add(out, s.modes(.5, s.plate(140 + 12 * v, 14, 16, .09, .6)), .48, 1.0)
    return fade_out(out, .2)


@sound("world", "clatter", variants=3, db=-4)
def clatter(s, v):
    """A sheet of steel or a loose part lands on concrete and rocks to a stop."""
    n = 1.1
    out = np.zeros(int(n * SR))
    at, step = 0.0, .17
    while step > .018:
        add(out, s.modes(.4, s.plate(420 + 110 * v, 11, 11, .06, .5)) + .3 * s.burst(.4, band(500, 8000), .0003, .006), at, .3 + 3.4 * step)
        at += step
        step *= .66
    return fade_out(out, .3)


@sound("world", "wall_gives", variants=2, db=-3)
def wall_gives(s, v):
    """The block has nothing to hold it: mortar cracks, brick grinds over brick."""
    n = 1.5
    N = int(n * SR)
    out = .5 * bite(s, s.noise(n, pink(50, 1500))[:N], n, 16, .8) * env(N, [(0, 0), (.1, .5), (.9, 1), (1.3, 0), (n, 0)])
    for k in range(9):
        add(out, s.modes(.12, [(s.rng.uniform(700, 2600), 1, .005), (s.rng.uniform(200, 420), .6, .02)]), .04 + 1.1 * (k / 9) ** 1.4, s.rng.uniform(.3, .9))
    return fade_out(out, .3)


@sound("world", "wall_falls", variants=2, db=-0.3)
def wall_falls(s, v):
    """Two hundred kilos of brick go over flat: one blow, then bricks and dust."""
    n = 3.0
    N = int(n * SR)
    t = np.arange(N) / SR
    out = 1.3 * np.sin(TAU * (34 * t + 26 * .05 * (1 - np.exp(-t / .05)))) * np.exp(-t / .16)
    out += 1.1 * s.burst(n, pink(30, 2600), .001, .10)
    for k in range(16):
        add(out, s.modes(.2, [(s.rng.uniform(380, 1500), 1, .012), (s.rng.uniform(150, 330), .8, .02)]), .08 + 1.5 * (k / 16) ** 1.7, s.rng.uniform(.15, .55))
    add(out, s.noise(2.2, pink(300, 5000))[:int(2.2 * SR)] * env(int(2.2 * SR), [(0, 0), (.1, 1), (.7, .4), (2.2, 0)]), .1, .12)
    return fade_out(drive(out, 1.5), .8)


@sound("world", "locker_falls", db=-0.5)
def locker_falls(s, v):
    """A steel locker behind the wall goes over with everything in it."""
    n = 2.6
    out = np.zeros(int(n * SR))
    add(out, s.modes(1.8, s.plate(64, 22, 40, .30, .55)) + .8 * s.burst(1.8, pink(40, 3000), .001, .08), .02, 1.0)
    add(out, s.modes(1.0, s.plate(97, 14, 26, .18, .6)), .27, .55)
    for at in (.12, .2, .33, .41, .55, .74): add(out, s.modes(.3, s.plate(s.rng.uniform(700, 1600), 6, 6, .04, .5)), at, s.rng.uniform(.15, .4))
    return fade_out(drive(out, 1.4), .8)


@sound("world", "door_power", db=-3)
def door_power(s, v):
    """Current comes back to a door: the contactor, a transformer takes a breath, the lock draws its bolts."""
    n = 1.6
    N = int(n * SR)
    t = np.arange(N) / SR
    out = s.modes(n, [(180, 1, .05), (520, .9, .03), (1500, .8, .012), (2900, .4, .006)])
    out += (.30 * np.sin(TAU * 100 * t) + .16 * np.sin(TAU * 200 * t + .5) + .08 * np.sin(TAU * 500 * t)) * env(N, [(0, 0), (.02, 1), (.3, .45), (1.2, .35), (n, 0)])
    add(out, s.modes(.6, s.plate(150, 12, 18, .10, .6)), .62, .9)
    return fade_out(out, .3)


@sound("robot", "charge_beep", db=-6)
def charge_beep(s, v):
    m = int(.09 * SR)
    t = np.arange(m) / SR
    return (np.sin(TAU * 2100 * t) + .3 * np.sin(TAU * 4200 * t)) * np.sin(np.pi * t / .09) ** .4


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
# ================================================================ the ceiling, stingers


def room(s, x, seconds, bright=2600, wet=.5, early=9):
    """A long bare concrete room round a sound: slaps from the walls, then a tail that gets duller as it fades."""
    N = int(seconds * SR)
    t = np.arange(N) / SR
    ir = np.zeros(N)
    for top, tau, g in ((bright, seconds / 9, 1.0), (bright / 3, seconds / 5, .9), (bright / 9, seconds / 3.4, .8)):
        ir += g * s.noise(seconds, pink(45, top))[:N] * np.exp(-t / tau) * np.minimum(1, t / .025)
    ir = shot_filter(ir, band(140, 9000, 1))  # (bass does not ring for seconds in a corridor)
    ir *= wet / np.sqrt(np.sum(ir ** 2))
    for i in range(early):
        ir[int(s.rng.uniform(.008, .11) * SR)] += s.rng.uniform(-.5, .5) * wet / (1 + .4 * i)
    n = len(x) + N
    y = np.fft.irfft(np.fft.rfft(x, n) * np.fft.rfft(ir, n), n)
    y[: len(x)] += x
    return y


@sound("world", "ceiling_crack", variants=3, db=-3)
def ceiling_crack(s, v):
    """Concrete under load tears: a few sharp ticks that come closer together, sand runs out of the crack."""
    n = 1.5
    out = np.zeros(int(n * SR))
    at = .01
    gap = .34
    while at < 1.2:
        f = s.rng.uniform(240, 620)
        add(out, s.modes(.22, [(f, 1, .02), (f * 2.7, .7, .009), (f * 5.3, .5, .004)]) + 1.1 * s.burst(.22, band(700, 9000), .0003, .007), at, s.rng.uniform(.45, 1))
        gap *= s.rng.uniform(.6, .95)
        at += max(.05, gap)
    out += .10 * s.noise(n, band(2500, 9000, 1))[: len(out)] * env(len(out), [(0, 0), (.3, .5), (1.1, 1), (1.5, 0)])
    return fade_out(room(s, out, 1.6, 3000, .45), .6)


@sound("world", "ceiling_fall", variants=3, db=-0.3)
def ceiling_fall(s, v):
    """Half a ton of concrete lands: the floor gives a thump, the slab breaks, lumps bounce, dust and crumbs after it;
    the whole bunker answers."""
    n = 2.4
    out = np.zeros(int(n * SR))
    hit = heavy(s, explosion(s, n, 40 + 4 * v, 3200, 1.3), 34, .5, 2.2)
    add(out, hit, 0, 1.0)
    add(out, 1.2 * s.burst(.5, pink(70, 3200), .001, .07), .055, .9)
    add(out, s.burst(1.1, band(260, 3400, 1), .004, .22), .05, .55)  # what the operator's speaker can still show
    at = .16
    for i in range(9):
        f = s.rng.uniform(75, 210)
        add(out, s.modes(.4, [(f, 1, .05), (f * 2.4, .6, .025), (f * 4.9, .35, .012)]) + .9 * s.burst(.4, pink(120, 4200), .0006, .03), at, s.rng.uniform(.25, .7) * .87 ** i)
        at += s.rng.uniform(.05, .2)
    add(out, rubble(Synth(210 + v), 0), .3, .55)
    add(out, rubble(Synth(220 + v), 0), .6, .4)
    return fade_out(drive(level(room(s, out, 4.2, 2600, .62), 0), 1.5), 1.4)


@sound("world", "duct_fall", variants=2, db=-0.5)
def duct_fall(s, v):
    """A length of air duct: brackets snap, thin sheet metal hits the floor on one corner, then flat, and booms."""
    n = 2.6
    out = np.zeros(int(n * SR))
    for at in (0, .07, .19):
        add(out, s.modes(.25, s.plate(900, 7, 6, .03, .5)), at, .35)
    for at, g in ((.34, 1.0), (.52, .85), (.71, .4), (.86, .22), (.97, .12)):
        sheet = s.modes(1.2, s.plate(s.rng.uniform(62, 80), 26, 40, .34, .45)) + 1.1 * s.burst(1.2, pink(80, 6000), .0008, .05)
        add(out, sheet, at, g)
    add(out, s.modes(1.4, s.plate(240, 14, 12, .3, .4)), .36, .35)
    return fade_out(drive(level(room(s, out, 3.6, 3600, .55), 0), 1.4), 1.2)


def strings(s, seconds, base, voices, spread, bright, shake=5.5):
    """Many bowed voices that do not agree: each saw-like, a little off, trembling on its own."""
    N = int(seconds * SR)
    t = np.arange(N) / SR
    out = np.zeros(N)
    for i in range(voices):
        f = base * 2 ** (s.rng.uniform(0, spread) / 12)
        f = f * (1 + .004 * np.sin(TAU * s.rng.uniform(.7, 1.3) * shake * t + s.rng.uniform(0, 6)) + .0025 * s.wander(seconds, 2, -1, 1)[:N])
        p = np.cumsum(TAU * f / SR)
        for k in range(1, 14):
            if base * k < 9000:
                out += np.sin(k * p + s.rng.uniform(0, 6)) / k * np.exp(-base * k / bright)
    return out / voices


@sound("world", "stinger_attack", variants=3, db=-1)
def stinger_attack(s, v):
    """Something has seen it: a short swell, a hit, and a screaming cluster over a drum the size of a room."""
    n = 3.0
    N = int(n * SR)
    t = np.arange(N) / SR
    base = (415, 466, 392)[v]
    scream = strings(s, n, base, 14, 7, 5200, 7) * env(N, [(0, 0), (.16, .25), (.2, 1), (.9, .7), (2.2, .2), (n, 0)])
    low = strings(s, n, base / 8, 7, 2, 900, 4) * env(N, [(0, 0), (.18, .2), (.22, 1), (1.6, .5), (n, 0)])
    out = 2.6 * scream + 1.5 * low
    p = np.cumsum(TAU * (38 + 60 * np.exp(-np.maximum(0, t - .2) / .05)) / SR)
    out += .55 * (t > .2) * np.sin(p) * np.exp(-np.maximum(0, t - .2) / .3)
    add(out, s.modes(1.6, s.plate(130 + 15 * v, 16, 24, .4, .5)) + .8 * s.burst(1.6, pink(60, 5000), .001, .05), .2, .5)
    return fade_out(drive(level(room(s, out, 3.6, 4200, .5), 0), 1.7), 1.6)


@sound("world", "stinger_sight", variants=4, db=-3)
def stinger_sight(s, v):
    """Something that should not be there: a high cluster comes up out of nothing, stops, and hangs in the walls."""
    n = 2.8
    N = int(n * SR)
    t = np.arange(N) / SR
    base = (880, 740, 988, 622)[v]
    e = env(N, [(0, 0), (.5, .08), (1.5, 1), (1.56, .12), (2.4, 0), (n, 0)])
    out = strings(s, n, base, 12, 4 + v, 6000, 6) * e
    out += .5 * strings(s, n, base / 2 * 1.06, 8, 2, 3000, 3) * e
    glass = s.modes(n, [(base * k * s.rng.uniform(.99, 1.01), .5 / k, .9 / k) for k in (1, 1.41, 2.76, 3.9)], .004)
    add(out, glass, 1.5, .5)
    add(out, np.sin(TAU * 41 * t) * np.exp(-t / .5), 1.5, .16)
    return fade_out(room(s, shot_filter(out, band(38, 12000, 1)), 5.0, 5200, .8), 2.0)


@sound("world", "stinger_low", variants=3, db=-3)
def stinger_low(s, v):
    """What is left of somebody: one low note bends down, breath in the pipes."""
    n = 3.6
    N = int(n * SR)
    t = np.arange(N) / SR
    base = (61.7, 55, 69.3)[v]
    p = np.cumsum(TAU * base * (1 - .07 * np.clip(t / n, 0, 1)) / SR)
    e = env(N, [(0, 0), (.06, 1), (1.4, .6), (n, 0)])
    out = e * (np.sin(p) + .5 * np.sin(2 * p + 1) + .3 * np.sin(3.02 * p) + .16 * np.sin(4.97 * p))
    out += .6 * strings(s, n, base * 4, 6, 1.6, 1600, 2.5) * env(N, [(0, 0), (.9, .8), (2, .6), (n, 0)])
    out += .16 * s.noise(n, band(300, 1100, 2))[:N] * env(N, [(0, 0), (1.2, 1), (n, 0)])
    return fade_out(room(s, out, 4.2, 2400, .6), 1.8)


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
            if not loop and name.startswith(("thing_", "loader_", "sentry_")):
                x[-400:] = x[-400:] * np.linspace(1, 0, 400)  # no click at the end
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
