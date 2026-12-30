"""Draws the arms with their tools and everything they work on (see forge.py):

    python tools/models/make_work.py [part ...]

Arms: x ahead, y left, z up, each body from the joint it turns about. What is worked on: x across, y out of its front, z up, from
the middle of its foot. The numbers the simulation needs of them are in sim/Work and sim/Looks/RigModel.cs.
"""
import math
import random
import sys

from forge import Body, add, mul, norm, rot, save

PARTS = {}


def part(fn):
    PARTS[fn.__name__.strip("_")] = fn
    return fn


def ring_of_bolts(b, at, axis, r, n, d, start=0.0, mat="steel"):
    from forge import frame
    u, v, w = frame(axis)
    for k in range(n):
        a = start + 2 * math.pi * k / n
        b.bolt(add(at, add(mul(u, r * math.cos(a)), mul(v, r * math.sin(a)))), axis, d, mat, washer=False, turn=a)


# ================================================================ the dismantling arm

NOSE = 35.0  # the nose piece leans this far down, and its tools stand this far from its axis [deg]


def about(b, axis, deg):
    """Turned about any axis through the origin."""
    x, y, z = norm(axis)
    c, s = math.cos(math.radians(deg)), math.sin(math.radians(deg))
    def t(p):
        d = (x * p[0] + y * p[1] + z * p[2]) * (1 - c)
        q = (y * p[2] - z * p[1], z * p[0] - x * p[2], x * p[1] - y * p[0])
        return (p[0] * c + q[0] * s + x * d, p[1] * c + q[1] * s + y * d, p[2] * c + q[2] * s + z * d)
    o = Body()
    o.faces = [(m, [t(p) for p in pts]) for m, pts in b.faces]
    return o


def link(length, width, height, skin, cyl):
    """A box-section link with bearings at both ends, a lightening pocket, an actuator over it and hoses."""
    b = Body()
    b.rod("dark", (0, -width / 2 - 5, 0), (0, width / 2 + 5, 0), height * .62, 20, 2)
    ring_of_bolts(b, (0, width / 2 + 5, 0), (0, 1, 0), height * .40, 6, 2.4)
    ring_of_bolts(b, (0, -width / 2 - 5, 0), (0, -1, 0), height * .40, 6, 2.4)
    b.box(skin, (length / 2, width / 2 - 2.5, 0), (length - height * .9, 5, height), 1.5)
    b.box(skin, (length / 2, -width / 2 + 2.5, 0), (length - height * .9, 5, height), 1.5)
    b.box("dark", (length / 2, 0, -height / 2 + 3), (length - height, width - 10, 4))
    b.box("dark", (length * .32, 0, height * .1), (length * .3, width - 12, height * .55), 2)
    for x in (.22, .5, .78):
        for s in (1, -1): b.rod("black", (length * x, s * (width / 2 - .2), 0), (length * x, s * (width / 2 + .3), 0), height * .22, 10)
    # the actuator: a cylinder with a bright rod, on two pins
    b.rod("greydark", (length * .16, 0, height * .72), (length * .60, 0, height * .72), cyl, 14, 1.5)
    b.rod("alu", (length * .60, 0, height * .72), (length * .86, 0, height * .66), cyl * .45, 10)
    b.rod("steel", (length * .16, -width * .36, height * .66), (length * .16, width * .36, height * .66), cyl * .55, 10)
    b.rod("steel", (length * .87, -width * .36, height * .62), (length * .87, width * .36, height * .62), cyl * .55, 10)
    for s in (1, -1): b.box(skin, (length * .87, s * width * .27, height * .5), (cyl * 2, 3, height * .5), .6)
    for k, s in enumerate((1, -1)):
        b.pipe("rubber" if k else "black", [(length * .05, s * width * .2, height * .75), (length * .22, s * width * .62, height * .5), (length * .55, s * width * .66, height * .28), (length * .92, s * width * .5, height * .55)], cyl * .24, 6)
    return b


@part
def rig():
    out = {}
    b = out["base"] = Body()
    b.turned("dark", (0, 0, 0), (0, 0, 1), [(0, 0), (0, 40), (5, 40), (6, 38), (6, 34), (12, 34)], 24, mats=["dark", "dark", "alu", "alu", "black"])
    ring_of_bolts(b, (0, 0, 5), (0, 0, 1), 36.5, 8, 2.6)
    b.turned("yellow", (0, 0, 12), (0, 0, 1), [(0, 33), (12, 33), (15, 30), (15, 0)], 24)
    for s in (1, -1):
        b.slab("yellow", [(-17, 0), (17, 0), (13, 24), (7, 31), (-7, 31), (-13, 24)], (0, s * 18, 24), (1, 0, 0), (0, 0, 1), (0, s, 0), 6)
        ring_of_bolts(b, (0, s * 24, 45), (0, s, 0), 9, 5, 2.2)
        b.box("dark", (-14, s * 20, 28), (8, 10, 6), 1)
    b.rod("greydark", (-24, -9, 27), (-24, 9, 27), 9, 14, 1)
    b.fins("greydark", (-24, 0, 27), (22, 16, 20), 5, along=1)
    b.pipe("rubber", [(-30, 5, 30), (-38, 8, 18), (-34, 12, 6), (-24, 22, 3)], 2.2, 6)
    out["upper"] = link(180, 28, 30, "yellow", 6.5)
    out["fore"] = link(170, 23, 24, "yellow", 5)
    w = out["wrist"] = Body()
    w.rod("dark", (0, -15, 0), (0, 15, 0), 14, 18, 1.5)
    ring_of_bolts(w, (0, 15, 0), (0, 1, 0), 9, 5, 2)
    ring_of_bolts(w, (0, -15, 0), (0, -1, 0), 9, 5, 2)
    w.rod("yellow", (4, 0, 0), (19, 0, 0), 12.5, 18, 2)
    w.box("dark", (8, 0, 13), (14, 12, 8), 1.5)          # the camera's housing over it
    w.rod("black", (14, 0, 14), (18, 0, 14), 3.6, 12, .6)
    w.rod("glass", (18, 0, 14), (18.6, 0, 14), 2.6, 12)
    for s in (1, -1): w.rod("white", (14, s * 4.6, 15), (16, s * 4.6, 15), 1.3, 8)
    d = (math.cos(math.radians(NOSE)), 0, -math.sin(math.radians(NOSE)))
    n = out["nose"] = Body()
    n.turned("alu", mul(d, -13), d, [(0, 0), (0, 12), (7, 17), (17, 19), (24, 16), (29, 8), (29, 0)], 20, mats=["dark", "dark", "alu", "alu", "greydark", "dark"])
    ring_of_bolts(n, mul(d, 15), d, 5, 4, 1.8)
    tools = []
    t = Body()                                             # 0: the gripper
    t.rod("greydark", (6, 0, 0), (30, 0, 0), 9.5, 14, 1.5)
    t.box("orange", (36, 0, 0), (14, 20, 17), 2)
    t.box("dark", (44, 0, 0), (4, 13, 27), 1)
    for s in (1, -1): t.bolt((36, 10 * s, 0), (0, s, 0), 2.6, washer=False)
    tools.append(t)
    t = Body()                                             # 1: the driver
    t.rod("orange", (6, 0, 0), (36, 0, 0), 10.5, 16, 2)
    t.fins("dark", (18, 0, 0), (16, 22, 6), 5)
    t.turned("black", (36, 0, 0), (1, 0, 0), [(0, 9), (2, 9.6), (4, 9), (6, 9.6), (8, 9), (10, 9.6), (11, 7), (11, 0)], 14)
    tools.append(t)
    t = Body()                                             # 2: the grinder
    t.rod("yellow", (6, 0, 0), (28, 0, 0), 10.5, 16, 2)
    t.fins("dark", (14, 0, 0), (10, 22, 6), 4)
    t.box("alu", (38, 6.5, 0), (24, 12, 17), 2.5)
    t.rod("alu", (47, 0, 0), (47, 13, 0), 8, 14, 1)
    for k in range(-1, 10):                               # its guard
        a, c = math.radians(80 + 20 * k), math.radians(100 + 20 * k)
        if k > 7: break
        p = [(47 + 28 * math.cos(q), y, 28 * math.sin(q)) for q in (a, c) for y in (-5, 5)]
        t.face("greydark", p[0], p[1], p[3], p[2])
        t.face("greydark", (47, 5, 0), p[1], p[3])
    tools.append(t)
    t = Body()                                             # 3: the cutters
    t.rod("greydark", (6, 0, 0), (32, 0, 0), 9.5, 14, 1.5)
    t.rod("red", (14, 0, 0), (24, 0, 0), 10.3, 14, 1)
    for s in (1, -1): t.box("dark", (39, 4.5 * s, 0), (18, 3, 19), 1)
    t.rod("steel", (45, -7, 0), (45, 7, 0), 3.4, 12, .6)
    tools.append(t)
    for k, t in enumerate(tools): n.put(about(t, d, -90 * k))
    f = out["finger"] = Body()                             # up; the lower one is it mirrored
    f.box("steel", (50, 0, 3.2), (10, 8, 5), .8)
    f.slab("steel", [(54, .8), (54, 6.4), (68, 4.4), (76, 2.6), (76, .4)], (0, -3.5, 0), (1, 0, 0), (0, 0, 1), (0, 1, 0), 7)
    for k in range(5): f.box("rubber", (58 + 4 * k, 0, .3), (2.6, 7.6, 1.2))
    s = out["bit"] = Body()
    s.rod("dark", (45, 0, 0), (54, 0, 0), 5.6, 6, .6)
    s.rod("steel", (54, 0, 0), (66, 0, 0), 3, 6)
    s.box("steel", (69, 0, 0), (6, 5.2, 1.5))
    s.box("steel", (69, 0, 0), (6, 1.5, 5.2))
    c = out["disc"] = Body()                               # about y, from its middle
    c.turned("greydark", (0, -.9, 0), (0, 1, 0), [(0, 0), (0, 25), (1.8, 25), (1.8, 0)], 28)
    c.turned("steel", (0, -2.4, 0), (0, 1, 0), [(0, 0), (0, 5), (1.5, 6.5), (3.3, 6.5), (4.4, 0)], 12)
    c.turned("orange", (0, -1.1, 0), (0, 1, 0), [(0, 9), (0, 14), (.1, 14)], 20)
    for k in range(7):
        a = 2 * math.pi * k / 7
        c.box("black", (19 * math.cos(a), 0, 19 * math.sin(a)), (3, 2.1, 3))
    j = out["jaw"] = Body()                                # about y at its pin; the lower one is it mirrored
    j.slab("steel", [(-10, 1), (-10, 7), (2, 8), (14, 7), (27, 1.4), (28, 0), (10, 0), (4, 2)], (0, -2.6, 0), (1, 0, 0), (0, 0, 1), (0, 1, 0), 5.2)
    j.slab("alu", [(9, 0), (9, 2.2), (27.5, .9), (28.4, 0)], (0, -3.1, 0), (1, 0, 0), (0, 0, 1), (0, 1, 0), 6.2)
    save("rig", out)


# ================================================================ the small arm: the same build, with a gripper and nothing else


@part
def hand():
    out = {}
    b = out["base"] = Body()
    b.turned("dark", (0, 0, 0), (0, 0, 1), [(0, 0), (0, 26), (3.5, 26), (4.5, 24.5), (4.5, 21), (8, 21)], 22, mats=["dark", "dark", "alu", "alu", "black"])
    ring_of_bolts(b, (0, 0, 3.5), (0, 0, 1), 23.4, 6, 2)
    b.turned("yellow", (0, 0, 8), (0, 0, 1), [(0, 20.5), (7, 20.5), (9.5, 18), (9.5, 0)], 22)
    for s in (1, -1):
        b.slab("yellow", [(-11, 0), (11, 0), (9, 17), (5, 22), (-5, 22), (-9, 17)], (0, s * 11.5, 16), (1, 0, 0), (0, 0, 1), (0, s, 0), 4)
        ring_of_bolts(b, (0, s * 15.5, 32), (0, s, 0), 5.6, 5, 1.6)
    b.rod("greydark", (-15, -6, 18), (-15, 6, 18), 6, 14, .8)
    b.fins("greydark", (-15, 0, 18), (14.5, 10, 13), 4, along=1)
    b.pipe("rubber", [(-19, 3, 20), (-24, 5, 12), (-21, 8, 4), (-15, 14, 2)], 1.4, 6)
    out["upper"] = link(155, 18, 19, "yellow", 4.2)
    out["fore"] = link(145, 15, 15.5, "yellow", 3.3)
    w = out["wrist"] = Body()
    w.rod("dark", (0, -10, 0), (0, 10, 0), 9, 18, 1)
    ring_of_bolts(w, (0, 10, 0), (0, 1, 0), 5.8, 5, 1.5)
    ring_of_bolts(w, (0, -10, 0), (0, -1, 0), 5.8, 5, 1.5)
    w.rod("yellow", (3, 0, 0), (13, 0, 0), 8, 16, 1.2)
    w.rod("alu", (13, 0, 0), (15.5, 0, 0), 8.6, 18, .6)
    w.box("dark", (5, 0, 9), (10, 9, 6), 1)              # the camera's housing over it
    w.rod("black", (9, 0, 9.6), (12, 0, 9.6), 2.6, 12, .4)
    w.rod("glass", (12, 0, 9.6), (12.5, 0, 9.6), 1.9, 12)
    for s in (1, -1): w.rod("white", (9.6, s * 3.4, 10.4), (11, s * 3.4, 10.4), .9, 8)
    n = out["nose"] = Body()                               # from where the wrist ends
    n.rod("greydark", (0, 0, 0), (9, 0, 0), 6.6, 16, .8)
    n.fins("greydark", (4.5, 0, 0), (6, 14.5, 5), 3)
    n.box("orange", (14, 0, 0), (11, 15, 13), 1.5)
    n.box("dark", (20.5, 0, 0), (3.4, 10, 34), .8)
    n.box("alu", (22.4, 0, 0), (.9, 4, 31), .2)
    for s in (1, -1):
        n.bolt((14, 7.5 * s, 0), (0, s, 0), 2, washer=False)
        n.rod("steel", (20.5, 5, 13 * s), (20.5, 6, 13 * s), 1.7, 8)
    f = out["finger"] = Body()                             # up; the lower one is it mirrored
    f.box("steel", (24, 0, 3), (5, 7, 5.4), .6)
    f.slab("steel", [(25.5, .8), (25.5, 5.8), (33, 4), (38.5, 2.2), (38.5, .4)], (0, -3, 0), (1, 0, 0), (0, 0, 1), (0, 1, 0), 6)
    for k in range(4): f.box("rubber", (28 + 3 * k, 0, .3), (2, 6.4, 1))
    save("hand", out)


# ================================================================ the concrete saw with the shears


@part
def saw():
    out = {}
    b = out["base"] = Body()
    b.turned("dark", (0, 0, 0), (0, 0, 1), [(0, 0), (0, 62), (8, 62), (10, 59), (10, 54), (20, 54)], 28, mats=["dark", "dark", "alu", "alu", "black"])
    ring_of_bolts(b, (0, 0, 8), (0, 0, 1), 57.5, 12, 3.6)
    b.turned("orange", (0, 0, 20), (0, 0, 1), [(0, 52), (16, 52), (21, 47), (21, 0)], 28)
    for s in (1, -1):
        b.slab("orange", [(-28, 0), (28, 0), (21, 38), (11, 49), (-11, 49), (-21, 38)], (0, s * 27, 41), (1, 0, 0), (0, 0, 1), (0, s, 0), 9)
        ring_of_bolts(b, (0, s * 36, 72), (0, s, 0), 14, 6, 3.2)
    b.box("greydark", (-40, 0, 52), (26, 46, 34), 3)       # the pump
    b.fins("greydark", (-54, 0, 52), (6, 40, 28), 6, along=1)
    b.rod("hazard", (-40, -31, 52), (-40, -23, 52), 11, 16, 2)
    for s in (1, -1): b.pipe("rubber", [(-36, 14 * s, 68), (-26, 20 * s, 88), (-8, 24 * s, 92), (6, 22 * s, 82)], 4, 8)
    out["upper"] = link(275, 40, 44, "orange", 10)
    out["fore"] = link(265, 34, 36, "orange", 8)
    w = out["wrist"] = Body()
    w.rod("dark", (0, -23, 0), (0, 23, 0), 21, 22, 2)
    for s in (1, -1):
        ring_of_bolts(w, (0, s * 23, 0), (0, s, 0), 14, 6, 3)
        w.slab("orange", [(-6, -14), (12, -14), (30, 24), (30, 46), (10, 46), (-6, 18)], (0, s * 17, 0), (1, 0, 0), (0, 0, 1), (0, s, 0), 6)
        w.box("greydark", (4, s * 29, 35), (30, 15, 16), 2)     # the bearings the head's slide runs in
        ring_of_bolts(w, (20, s * 23, 35), (0, s, 0), 6, 4, 2.4)
    w.box("dark", (-6, 0, 46), (20, 18, 12), 2)
    w.rod("black", (4, 0, 47), (9, 0, 47), 5, 14, 1)
    w.rod("glass", (9, 0, 47), (9.8, 0, 47), 3.6, 14)
    # the head turns over about y at (20, 0, 35): the saw hangs under it, the shears lie over it upside down
    h = out["head"] = Body()
    h.rod("greydark", (0, -17, 0), (0, 17, 0), 15, 18, 1.5)
    h.box("orange", (12, 14, -24), (54, 20, 40), 4)       # motor of the chain
    h.rod("greydark", (6, 14, -26), (6, 40, -26), 19, 18, 3)
    h.fins("dark", (6, 29, -26), (30, 16, 42), 1)
    h.box("alu", (50, 0, -35), (52, 17, 80), 3)            # what the bar comes out of, with the sprocket in it
    h.rod("alu", (50, 8, -35), (50, 15, -35), 24, 22, 2)
    ring_of_bolts(h, (50, 15, -35), (0, 1, 0), 17, 6, 2.8)
    for z in (-70, 0): h.box("dark", (74, 0, z), (8, 19, 7), 1)
    # the drum the links of the bar are rolled up in
    h.rod("greydark", (34, -8, -8), (34, -34, -8), 40, 30, 3)
    h.rod("orange", (34, -34, -8), (34, -37, -8), 33, 30, 1)
    ring_of_bolts(h, (34, -37, -8), (0, -1, 0), 27, 8, 2.8)
    h.rod("dark", (34, -37, -8), (34, -40, -8), 9, 16, 1)
    for k in range(3):
        a = 2 * math.pi * k / 3 + .4
        h.rod("black", (34 + 17 * math.cos(a), -36.8, -8 + 17 * math.sin(a)), (34 + 17 * math.cos(a), -37.3, -8 + 17 * math.sin(a)), 6, 12)
    h.box("hazard", (62, 0, 7), (20, 17.6, 4), .8)
    # the shears: they look back while the saw looks ahead
    h.rod("greydark", (-18, 0, 35), (-143, 0, 35), 20, 20, 3)
    h.rod("alu", (-40, 0, 35), (-46, 0, 35), 21, 20, 1)
    h.rod("alu", (-84, 0, 35), (-90, 0, 35), 21, 20, 1)
    h.rod("alu", (-129, 0, 35), (-135, 0, 35), 21, 20, 1)
    h.box("red", (-65, 0, 56), (26, 14, 5), 1.5)
    for s in (1, -1):
        h.box("steel", (-155, 9 * s, 35), (34, 6, 40), 2)
        h.bolt((-163, 12 * s, 35), (0, s, 0), 7)
        h.pipe("rubber", [(-20, 16 * s, 44), (-40, 24 * s, 52), (-88, 25 * s, 46), (-118, 19 * s, 36)], 3, 7)
    h.box("greydark", (-8, 0, 20), (26, 30, 26), 3)
    # the hammer: it looks up while the saw looks ahead
    h.box("greydark", (22, 0, 34), (34, 26, 12), 2)
    h.rod("orange", (35, 0, 36), (35, 0, 92), 21, 20, 3)
    h.fins("dark", (35, 0, 62), (45, 45, 22), 1)
    h.rod("greydark", (35, 0, 92), (35, 0, 122), 16, 18, 3)
    h.rod("alu", (35, 0, 118), (35, 0, 126), 13, 16, 1)
    h.box("hazard", (35, 0, 84), (30, 43.5, 5), .8)
    for s in (1, -1): h.pipe("rubber", [(8, 12 * s, 24), (14, 24 * s, 36), (24, 24 * s, 48), (33, 20 * s, 52)], 3, 7)
    # the bar: about the middle of its nose, back along -x. It is made of links that lock into one straight bar as they leave the drum
    d = out["bar"] = Body()
    rim = [(30 * math.sin(math.pi * k / 14), 30 * math.cos(math.pi * k / 14)) for k in range(15)]
    d.slab("alu", [(-110, 30)] + rim + [(-110, -30)], (0, -3.6, 0), (1, 0, 0), (0, 0, 1), (0, 1, 0), 7.2)
    for s in (1, -1):
        d.rod("dark", (0, 3.6 * s, 0), (0, 4.4 * s, 0), 12, 20)
        for k in range(5): d.rod("steel", (7.5 * math.cos(k * 1.2566), 4.4 * s, 7.5 * math.sin(k * 1.2566)), (7.5 * math.cos(k * 1.2566), 4.9 * s, 7.5 * math.sin(k * 1.2566)), 1.6, 8)
        for x in (-36, -72): d.rod("black", (x, 3.5 * s, 0), (x, 3.8 * s, 0), 11, 16)
        d.box("greydark", (-55, 3.8 * s, 24), (96, .6, 2.4))
        d.box("greydark", (-55, 3.8 * s, -24), (96, .6, 2.4))
    r = out["rail"] = Body()
    r.box("alu", (-55, 0, 0), (109, 6.6, 59), .8)
    for s in (1, -1):
        r.rod("black", (-55, 3.2 * s, 0), (-55, 3.5 * s, 0), 13, 16)
        r.box("dark", (-1.5, 3.3 * s, 0), (2, .4, 52))
        for z in (18, -18): r.bolt((-10, 3.3 * s, z), (0, s, 0), 3, washer=False)
    # the chain: a wheel of teeth round the nose, and a straight run that slides on by one tooth and starts again
    def tooth(o, at, along, up, k):
        def q(a, y, u): return (at[0] + a * along[0] + u * up[0], y, at[2] + a * along[2] + u * up[2])
        for y0, y1 in ((-4.6, 4.6),):
            top, foot = [(-3.5, 5.2), (4.5, 6.6)], [(-6, 0), (6, 0)]
            o.face("gold" if k % 3 == 0 else "steel", q(top[0][0], y0, top[0][1]), q(top[1][0], y0, top[1][1]), q(top[1][0], y1, top[1][1]), q(top[0][0], y1, top[0][1]))
            for (a, u), (c, v) in ((foot[0], top[0]), (foot[1], top[1])): o.face("greydark", q(a, y0, u), q(c, y0, v), q(c, y1, v), q(a, y1, u))
            for y in (y0, y1): o.face("dark", q(foot[0][0], y, 0), q(top[0][0], y, top[0][1]), q(top[1][0], y, top[1][1]), q(foot[1][0], y, 0))
    c = out["nose"] = Body()
    c.turned("dark", (0, -3.4, 0), (0, 1, 0), [(0, 0), (0, 31), (6.8, 31), (6.8, 0)], 30)
    for k in range(11):
        a = 2 * math.pi * k / 11
        tooth(c, (30 * math.cos(a), 0, 30 * math.sin(a)), (math.sin(a), 0, -math.cos(a)), (math.cos(a), 0, math.sin(a)), k)
    c = out["run"] = Body()
    c.box("dark", (-62, 0, 30.6), (124, 7.6, 2))
    for k in range(7): tooth(c, (-9 - 18 * k, 0, 30), (1, 0, 0), (0, 0, 1), k)
    c = out["chisel"] = Body()                             # about its point, back along -x
    c.turned("steel", (0, 0, 0), (-1, 0, 0), [(0, 0), (0, 1.5), (16, 7), (92, 7), (92, 9), (100, 9), (100, 0)], 12)
    c = out["slide"] = Body()                              # what the head runs out on, about its pin
    for s in (1, -1):
        c.rod("alu", (-140, 29 * s, 0), (4, 29 * s, 0), 4.5, 12)
        c.rod("dark", (-144, 29 * s, 0), (-138, 29 * s, 0), 6.5, 12, 1)
        c.box("greydark", (0, 24 * s, 0), (22, 14, 22), 2)
    j = out["jaw"] = Body()                                # about y at its pin, ahead along x; the lower one is it mirrored
    j.slab("steel", [(6, 5), (-16, 6), (-18, 14), (-6, 22), (20, 25), (46, 21), (66, 9), (70, -3), (62, -5), (56, 3), (40, 10), (22, 10)], (0, -6.5, 0), (1, 0, 0), (0, 0, 1), (0, 1, 0), 13)
    j.slab("alu", [(24, 9), (24, 12.5), (42, 12.5), (57, 5.5), (62, -3.5), (56, 2.6), (40, 9.4)], (0, -7.2, 0), (1, 0, 0), (0, 0, 1), (0, 1, 0), 14.4)
    j.bolt((14, 6.5, 16), (0, 1, 0), 4.5, washer=False)
    j.bolt((14, -6.5, 16), (0, -1, 0), 4.5, washer=False)
    save("saw", out)


# ================================================================ housings one opens

# the opening in the front of a housing: 200 x 130, so deep [mm]
OW, OH, OD = 200.0, 130.0, 110.0


def cavity(b, zc, y, kind, mat="dark", back="greydark"):
    """The inside of the opening, seen from the front (at y), and what is bolted to its back: every kind of machine has something else there."""
    x, h, d = OW / 2, OH / 2, y - OD
    for s in (1, -1):
        b.face(mat, (s * x, y, zc - h), (s * x, y, zc + h), (s * x, d, zc + h), (s * x, d, zc - h))
        b.face(mat, (-x, y, zc + s * h), (x, y, zc + s * h), (x, d, zc + s * h), (-x, d, zc + s * h))
    b.face(back, (-x, d, zc - h), (x, d, zc - h), (x, d, zc + h), (-x, d, zc + h))
    if kind == "loader":                                   # terminals and thick leads
        b.box("cream", (0, d + 6, zc + 48), (180, 12, 16), 1)
        for k in range(6): b.bolt((-75 + 30 * k, d + 12, zc + 48), (0, 1, 0), 4, "brass")
        for k in range(3): b.pipe("red" if k == 1 else "black", [(-60 + 46 * k, d + 14, zc + 44), (-66 + 46 * k, d + 20, zc + 10), (-50 + 40 * k, d + 10, zc - 62)], 5, 7)
        b.fins("alu", (0, d + 5, zc - 20), (150, 10, 50), 14)
    elif kind == "stalker":                                # small boards, thin coaxial lines
        for a, c, w, t in ((-52, 24, 70, 50), (40, 30, 80, 40), (30, -28, 96, 52), (-62, -34, 50, 40)):
            b.box("green", (a, d + 4, zc + c), (w, 2, t))
            for k in range(3): b.box("black", (a - w * .3 + w * .3 * k, d + 6.5, zc + c + (6 if k % 2 else -6)), (12, 3, 12), .6)
            b.rod("gold", (a + w * .38, d + 5, zc + c), (a + w * .38, d + 10, zc + c), 3, 8)
        for k in range(4): b.pipe("gold" if k % 2 else "white", [(-26, d + 9, zc + 24 - 6 * k), (6, d + 18, zc + 6 - 8 * k), (62, d + 9, zc + 30 - 16 * k)], 1.4, 6)
    elif kind == "rigger":                                 # the gear of the drum in its grease
        for r, m, at in ((56, "worn", (-24, 0)), (26, "steel", (54, 16))):
            cx, cz = at
            n = int(r * .5)
            b.turned(m, (cx, d + 1, zc + cz), (0, 1, 0), [(0, r), (12, r), (12, r * .72), (8, r * .7), (8, 14), (15, 14), (15, 0)], 28)
            for k in range(n):
                a = 2 * math.pi * k / n
                b.box(m, (cx + (r + 2) * math.cos(a), d + 7, zc + cz + (r + 2) * math.sin(a)), (5, 12, 5))
            ring_of_bolts(b, (cx, d + 9, zc + cz), (0, 1, 0), r * .5, 5, 3.4)
        for a, c in ((-70, -44), (30, -50), (70, -30)): b.turned("soot", (a, d + .5, zc + c), (0, 1, 0), [(0, 15), (1.4, 10), (1.4, 0)], 9)
    elif kind == "sentry":                                 # the guide of the belt, a recoil spring, the trigger coil
        for s in (1, -1): b.box("steel", (0, d + 14, zc + 44 + s * 13), (190, 28, 3))
        for k in range(22): b.tube("steel", (-84 + 6 * k, d + 22, zc - 4), (-81 + 6 * k, d + 22, zc - 4), 12, 9.5, 12)
        b.rod("alu", (-92, d + 22, zc - 4), (60, d + 22, zc - 4), 6, 10)
        b.rod("copper", (62, d + 20, zc - 4), (92, d + 20, zc - 4), 17, 16, 1)
        b.box("olive", (-40, d + 8, zc - 46), (90, 16, 26), 2)
    elif kind == "pump":                                   # pipework
        for c, r, m in ((40, 11, "rust"), (4, 14, "bluegrey"), (-40, 9, "copper")):
            b.rod(m, (-x, d + r + 3, zc + c), (x, d + r + 3, zc + c), r, 14)
            for a in (-54, 52): b.rod("worn", (a - 5, d + r + 3, zc + c), (a + 5, d + r + 3, zc + c), r + 6, 14, 1)
        b.rod("bluegrey", (8, d + 17, zc + 44), (8, d + 17, zc - 44), 8, 12)
    else:                                                  # a backplane with its rows of sockets
        b.box("green", (0, d + 2, zc), (194, 3, 124))
        for k in range(9):
            b.box("cream" if k % 3 else "black", (-80 + 20 * k, d + 7, zc + 4), (8, 8, 96), 1)
            for q in range(5): b.box("gold", (-80 + 20 * k, d + 11.3, zc - 36 + 20 * q), (3, .8, 10))
        b.pipe("black", [(-96, d + 14, zc - 54), (0, d + 20, zc - 58), (96, d + 14, zc - 54)], 4, 7)


def front(b, mat, zc, y, w, z0, z1, thick=6):
    """The front plate with the opening, a raised rim round it and four bushes for the screws."""
    x, h = OW / 2, OH / 2
    b.plate(mat, -w / 2, z0, w / 2, z1, y - thick, thick, holes=[(-x, zc - h, x, zc + h)])
    for s in (1, -1):
        b.box("dark", (s * (x + 4), y + 1.5, zc), (8, 3, OH + 16))
        b.box("dark", (0, y + 1.5, zc + s * (h + 4)), (OW, 3, 8))


def lid(kind):
    """A cover over the opening: 232 x 158, four holes, a handle in the middle. From the middle of the opening, its back at y = 3."""
    b = Body()
    skin = {"loader": "hazard", "stalker": "olive", "rigger": "worn", "sentry": "olive", "pump": "blue", "rack": "greydark"}[kind]
    b.box(skin, (0, 6, 0), (232, 6, 158), 2)
    if kind in ("loader", "pump"):
        for z in (-52, 52): b.box(skin, (0, 11, z), (150, 5, 7), 1.5)
        for x in (-88, 88): b.box(skin, (x, 11, 0), (7, 5, 74), 1.5)
        if kind == "loader":
            for k in range(5): b.slab("black", [(0, 0), (12, 0), (24, 12), (12, 12)], (-58 + 24 * k, 9.2, -72), (1, 0, 0), (0, 0, 1), (0, 1, 0), .4)
    elif kind in ("rack", "sentry"):
        for k in range(6): b.box("black", (0, 9.2, 30 + 5.5 * k), (130, .6, 2.6))
        for k in range(6): b.box(skin, (0, 10.4, 32.7 + 5.5 * k), (132, 3, 1.4))
    else:
        for k in range(7): b.box(skin, (0, 11.5, -48 + 11 * k), (152, 5, 4), 1)
    for s in (1, -1):
        b.box("steel", (s * 34, 16, 4), (8, 20, 12), 2)
        for z in (57, -57): b.turned("steel", (s * 102, 9, z), (0, 1, 0), [(0, 10), (1.6, 9.4), (1.6, 0)], 14)
    b.rod("dark", (-34, 25, 4), (34, 25, 4), 5, 12, 1)
    b.box("white", (66, 9.3, -34), (36, .6, 20))
    b.box("red", (66, 9.7, -28), (36, .4, 6))
    for k in range(3): b.box("ink", (64, 9.7, -34 - 3.6 * k), (26, .4, 1.2))
    return b


@part
def housings():
    out = {}
    rnd = random.Random(5)
    # the power unit of a loader: a yellow box on skids, ribs, an exhaust
    b = out["loader"] = Body()
    y = 120.0
    front(b, "hazard", 150, y, 300, 30, 260)
    cavity(b, 150, y - 6, "loader")
    b.box("hazard", (0, -3, 145), (300, 234, 230), 10, but="+y")
    b.box("dark", (0, 0, 22), (270, 210, 16))
    for s in (1, -1):
        b.box("dark", (s * 110, 0, 8), (36, 236, 16), 3)
        for q in (1, -1): b.bolt((s * 110, q * 104, 16), (0, 0, 1), 7)
        b.fins("worn", (s * 153, -10, 150), (8, 180, 150), 9, along=1)
        b.box("dark", (s * 130, y - 6, 45), (22, 5, 20), 1)
    b.rod("rust", (-90, -60, 258), (-90, -60, 300), 16, 14, 1)
    b.tube("black", (-90, -60, 298), (-90, -60, 312), 18, 14, 14)
    b.box("worn", (60, -20, 264), (110, 130, 10), 3)
    for k in range(6): b.box("black", (60, -70 + 20 * k, 269.6), (90, 8, 1))
    b.pipe("rubber", [(130, -100, 240), (165, -70, 220), (170, 0, 120), (150, 60, 40)], 7, 8)
    for k in range(9):
        x, z = rnd.uniform(-140, 140), rnd.choice((rnd.uniform(34, 70), rnd.uniform(228, 256)))
        b.slab("rust", [(0, 0), (rnd.uniform(8, 26), rnd.uniform(-3, 3)), (rnd.uniform(4, 16), rnd.uniform(6, 14))], (x, y + .2, z), (1, 0, 0), (0, 0, 1), (0, 1, 0), .3)
    # the head of a stalker, off its mast: a narrow olive case, a dead lens beside the cover
    b = out["stalker"] = Body()
    y = 95.0
    front(b, "olive", 130, y, 280, 40, 215)
    cavity(b, 130, y - 6, "stalker")
    b.box("olive", (0, -3, 127), (280, 184, 175), 22, but="+y")
    b.box("dark", (0, -4, 34), (190, 120, 16), 3)
    b.box("dark", (0, -4, 13), (150, 90, 26), 5)
    for s in (1, -1):
        b.rod("worn", (s * 140, -10, 120), (s * 158, -10, 120), 34, 18, 4)
        ring_of_bolts(b, (s * 158, -10, 120), (s, 0, 0), 22, 6, 4)
    b.rod("black", (118, y - 4, 196), (118, y + 22, 196), 17, 18, 2)
    b.rod("glass", (118, y + 22, 196), (118, y + 24, 196), 13, 16, 1)
    b.rod("steel", (-112, -40, 210), (-128, -52, 330), 2.4, 6)
    b.pipe("rubber", [(-60, -92, 170), (-70, -130, 140), (-40, -150, 60), (-20, -120, 10)], 6, 8)
    b.pipe("rust", [(-20, -92, 150), (-10, -124, 110), (10, -140, 40), (20, -150, 8)], 4, 7)
    # the drum of a rigger: cable on a reel between two cheeks, the drive before it
    b = out["rigger"] = Body()
    y = 95.0
    front(b, "worn", 125, y, 270, 42, 206)
    cavity(b, 125, y - 6, "rigger")
    b.box("worn", (0, 26, 124), (270, 126, 164), 6, but="+y")
    b.rod("rust", (-104, -100, 104), (104, -100, 104), 58, 22)
    for k in range(13): b.tube("dark" if k % 2 else "soot", (-100 + 16 * k, -100, 104), (-92 + 16 * k, -100, 104), 64 + (k * 7 % 5), 50, 18)
    for s in (1, -1):
        b.turned("olive", (s * 106, -100, 104), (s, 0, 0), [(0, 0), (0, 92), (6, 92), (8, 86), (8, 0)], 26)
        ring_of_bolts(b, (s * 114, -100, 104), (s, 0, 0), 60, 8, 4.5)
        b.rod("steel", (s * 114, -100, 104), (s * 126, -100, 104), 18, 16, 2)
        b.box("dark", (s * 100, 40, 21), (30, 110, 42), 4)
    b.pipe("soot", [(40, -160, 130), (80, -200, 80), (60, -220, 20), (-30, -240, 8), (-120, -220, 8)], 5, 8)
    # the post of a sentry: a cylinder in an armoured collar, the box with its electronics in front
    b = out["sentry"] = Body()
    y = 85.0
    front(b, "olive", 145, y, 262, 62, 226)
    cavity(b, 145, y - 6, "sentry")
    b.box("olive", (0, 20, 144), (262, 124, 164), 5, but="+y")
    b.rod("dark", (0, -90, 0), (0, -90, 14), 128, 28, 3)
    ring_of_bolts(b, (0, -90, 14), (0, 0, 1), 108, 8, 8)
    b.rod("olive", (0, -90, 14), (0, -90, 300), 46, 22, 3)
    b.tube("dark", (0, -90, 236), (0, -90, 262), 62, 46, 22)
    ring_of_bolts(b, (0, -90, 262), (0, 0, 1), 54, 6, 4.5)
    b.box("worn", (0, 26, 238), (120, 90, 24), 4)
    for s in (1, -1): b.slab("olive", [(0, 0), (90, 0), (0, 66)], (s * 124, 60, 62), (0, -1, 0), (0, 0, -1), (s, 0, 0), 6)
    b.pipe("rubber", [(70, -20, 220), (100, -60, 200), (90, -120, 100), (60, -170, 10)], 6, 8)
    # a pump set: a motor and a volute on one bed, flanges, a gauge
    b = out["pump"] = Body()
    y = 130.0
    front(b, "blue", 150, y, 300, 34, 262)
    cavity(b, 150, y - 6, "pump")
    b.box("blue", (0, 58, 148), (300, 132, 228), 8, but="+y")
    b.box("greydark", (40, 0, 17), (470, 290, 34), 5)
    b.rod("blue", (-60, -60, 170), (120, -60, 170), 78, 26, 6)
    b.fins("blue", (30, -60, 170), (150, 172, 90), 9, along=0, share=.3)
    b.fins("blue", (30, -60, 170), (150, 90, 172), 9, along=0, share=.3)
    b.rod("greydark", (120, -60, 170), (150, -60, 170), 70, 24, 5)
    b.turned("bluegrey", (185, -60, 160), (1, 0, 0), [(0, 40), (6, 96), (44, 96), (54, 60), (54, 0)], 26, mats=["dark", "bluegrey", "bluegrey", "bluegrey"])
    ring_of_bolts(b, (239, -60, 160), (1, 0, 0), 48, 8, 6)
    b.rod("bluegrey", (210, -60, 250), (210, -60, 400), 38, 20)
    for z in (330, 346): b.rod("rust", (210, -60, z), (210, -60, z + 12), 62, 22, 2)
    ring_of_bolts(b, (210, -60, 358), (0, 0, 1), 50, 8, 6.5)
    b.rod("bluegrey", (239, -60, 160), (300, -60, 160), 36, 20)
    b.rod("rust", (288, -60, 160), (300, -60, 160), 60, 22, 2)
    b.rod("brass", (120, 30, 262), (120, 30, 290), 6, 10)
    b.rod("brass", (120, 14, 306), (120, 34, 306), 24, 20, 2)
    b.rod("white", (120, 34, 306), (120, 35, 306), 20, 20)
    b.box("red", (126, 35.6, 311), (14, .8, 2))
    for s in (-150, 230):
        for q in (120, -120): b.bolt((s, q, 34), (0, 0, 1), 9)
    # a rack of electronics: a steel cabinet, drawers over the opening, lamps that are out
    b = out["rack"] = Body()
    y = 200.0
    front(b, "greydark", 170, y, 440, 50, 880)
    cavity(b, 170, y - 6, "rack")
    b.box("greydark", (0, -3, 465), (440, 394, 830), 6, but="+y")
    b.box("black", (0, 0, 25), (400, 360, 50), 4)
    for k in range(5):
        z = 300 + 112 * k
        b.box("grey", (0, y + 4, z + 48), (400, 8, 100), 2)
        for s in (1, -1):
            b.tube("steel", (s * 176, y + 8, z + 20), (s * 176, y + 20, z + 20), 5, 0, 10)
            b.rod("steel", (s * 176, y + 20, z + 20), (s * 176, y + 20, z + 76), 5, 10)
            b.tube("steel", (s * 176, y + 8, z + 76), (s * 176, y + 20, z + 76), 5, 0, 10)
        if k % 2:
            for i in range(10): b.box("black", (-110 + 24 * i, y + 8.3, z + 48), (12, .8, 70))
        else:
            for i in range(3):
                b.rod("white", (-100 + 74 * i, y + 8, z + 58), (-100 + 74 * i, y + 11, z + 58), 26, 20, 1)
                b.box("ink", (-100 + 74 * i + 5, y + 11.4, z + 62), (20, .6, 1.6))
            for i in range(6): b.rod("soot" if i % 3 else "red", (-104 + 30 * i, y + 8, z + 18), (-104 + 30 * i, y + 12, z + 18), 5, 10)
    for s in (1, -1):
        for k in range(9): b.box("black", (s * 220.4, -110 + 27 * k, 700), (.8, 10, 220))
    b.pipe("black", [(-120, -200, 860), (-150, -230, 780), (-160, -235, 300), (-140, -215, 20)], 14, 10)
    for k in ("loader", "stalker", "rigger", "sentry", "pump", "rack"): out["lid_" + k] = lid(k)
    save("housings", out)


@part
def fittings():
    """What holds things together, once, to be put many times."""
    out = {}
    b = out["screw"] = Body()                              # its head stands out along y from 0
    b.turned("steel", (0, 0, 0), (0, 1, 0), [(0, 8.6), (6, 8.6), (7.4, 6.8), (7.4, 5.2)], 14)
    b.face("dark", *[(5.2 * math.cos(math.pi * k / 7), 3.6, 5.2 * math.sin(math.pi * k / 7)) for k in range(14)])
    for a in (0, 90):
        w = Body().box("black", (0, 5.6, 0), (12.5, 3.9, 2.5))
        b.put(w, turns=(("y", a),))
    b.rod("greydark", (0, 0, 0), (0, -16, 0), 4.2, 8, .6)
    for k in range(6): b.tube("dark", (0, -3 - 2.2 * k, 0), (0, -4 - 2.2 * k, 0), 4.9, 4, 8)
    b = out["weld"] = Body()                               # 60 long, up and down from its middle, on the plane y = 0
    rnd = random.Random(3)
    for k in range(12):
        z = -27.5 + 5 * k
        b.turned("worn" if k % 3 else "steel", (rnd.uniform(-.6, .6), 0, z), (0, 1, 0), [(0, 6.4 + rnd.uniform(-.8, .8)), (2.4, 5), (3.8, 2.6), (4.2, 0)], 8, start=.4 * k)
    b.box("soot", (0, .2, 0), (22, .4, 70))
    b = out["fuse"] = Body()                               # along z, 60 long
    for s in (1, -1):
        b.rod("brass", (0, 0, s * 30), (0, 0, s * 17), 8.4, 14, 1)
    b.rod("white", (0, 0, -17), (0, 0, 17), 7.4, 14)
    b.box("blue", (0, 7.3, 0), (8, 1, 16))
    b.box("dark", (0, 14, 0), (5, 14, 14), 1)              # what fingers take hold of
    b.box("dark", (0, 22, 0), (16, 5, 12), 1.5)
    b = out["fuse_burnt"] = Body()
    for s in (1, -1): b.rod("rust", (0, 0, s * 30), (0, 0, s * 17), 8.4, 14, 1)
    b.rod("soot", (0, 0, -17), (0, 0, 17), 7.4, 14)
    b.box("black", (0, 7.3, 3), (9, 1, 12))
    b.box("dark", (0, 14, 0), (5, 14, 14), 1)
    b.box("dark", (0, 22, 0), (16, 5, 12), 1.5)
    b = out["clip"] = Body()                               # a holder of a fuse on the plane y = 0
    b.box("cream", (0, -6, 0), (24, 4, 78), 1)
    for s in (1, -1):
        for q in (1, -1): b.box("copper", (q * 9.4, 0, s * 23.5), (1.6, 14, 9))
        b.box("copper", (0, -3.4, s * 23.5), (20, 1.6, 9))
        b.bolt((0, -4, s * 35), (0, 1, 0), 2.2, "brass", washer=False)
    b = out["plug"] = Body()                               # its pins look back along y
    b.box("orange", (0, 12, 0), (34, 24, 26), 4)
    b.box("orange", (0, 30, 0), (18, 16, 18), 3)
    for k in range(4): b.box("black", (0, 24.6 + 3.6 * k, 0), (20, 1.6, 20))
    for s in (1, -1): b.rod("brass", (s * 8, 0, 0), (s * 8, -13, 0), 2.6, 8, .5)
    b = out["socket"] = Body()
    b.box("dark", (0, -1, 0), (46, 10, 36), 2)
    b.box("black", (0, 4.4, 0), (36, 1, 28))
    for s in (1, -1): b.tube("brass", (s * 8, 3, 0), (s * 8, 5.4, 0), 4.4, 2.8, 10)
    b = out["pull"] = Body()                               # a T handle on a bright rod, out along y
    b.rod("alu", (0, -44, 0), (0, 26, 0), 5, 12)
    b.rod("red", (-30, 30, 0), (30, 30, 0), 7, 14, 2)
    b.rod("red", (0, 22, 0), (0, 30, 0), 8, 12, 1)
    b.tube("steel", (0, -2, 0), (0, 5, 0), 12, 5.6, 16)
    save("fittings", out)


def t_handle(b, y0, y1, half=17, mat="red", z=0.0, x=0.0):
    """Something fingers take hold of: a cross bar in front of what is pulled."""
    b.rod("alu", (x, y0, z), (x, y1, z), 3.4, 10)
    b.rod(mat, (x - half, y1, z), (x + half, y1, z), 5, 12, 1.5)


@part
def service():
    """The tray a unit holds out to be looked after, and what is on it (sim/Work/ServiceKinds.cs). New things on x < 0."""
    out = {}
    b = out["tray"] = Body()
    b.box("greydark", (0, 0, 4), (260, 120, 8), 2)
    b.box("grey", (0, -57, 94), (260, 6, 188), 2)
    for s in (1, -1):
        b.box("steel", (s * 127, -10, 16), (6, 100, 24), 1)
        b.box("steel", (s * 70, 0, -3), (16, 116, 6), 1)
        b.box("dark", (s * 44, -52, 94), (4, 5, 176))
        for z in (18, 172): b.bolt((s * 118, -54, z), (0, 1, 0), 5)
    for k in range(9):
        b.box("yellow" if k % 2 else "black", (-104 + 26 * k, 60.4, 4), (26, 1.2, 6))
    b.box("dark", (0, -50, 180), (120, 8, 10), 2)
    for x, m in ((-44, "lamp_green"), (0, "lamp_amber"), (44, "lamp_green")): b.box(m, (x, -45.6, 180), (20, 1.4, 4))
    b = out["bin"] = Body()                                # where old things go: a box open to the front
    b.box("olive", (88, -48, 80), (74, 6, 130), 1)
    for s in (1, -1): b.box("olive", (88 + s * 36, -14, 70), (5, 66, 112), 1)
    b.box("olive", (88, 18, 26), (74, 5, 34), 1)
    b.box("olive", (88, -14, 11), (74, 66, 6), 1)
    b.box("soot", (88, -44, 70), (64, 1, 100))
    b.box("yellow", (88, 21, 28), (44, 1, 14))
    for k in range(3): b.box("black", (74 + 14 * k, 21.8, 28), (5, .6, 14))

    # ---------------------------------------------------------------- a battery
    b = out["bay"] = Body()
    for x in (0, 88):
        for s in (1, -1): b.box("steel", (x + s * 38, -8, 40), (3, 56, 64), 1)
        b.box("dark", (x, -6, 12), (74, 60, 8), 1)
    b.box("dark", (0, -40, 150), (84, 26, 34), 3)          # what the contact block slides on
    for s in (1, -1): b.rod("steel", (s * 26, -28, 150), (s * 26, 24, 150), 3.6, 10)
    b.box("white", (88, -53, 150), (46, 1, 20))
    for k in range(2): b.box("ink", (88, -52.2, 154 - 8 * k), (34, .4, 2.4))
    b = out["contacts"] = Body()                           # over the pack, on two rods
    b.box("orange", (0, 0, 0), (76, 34, 24), 3)
    b.box("black", (0, 17.6, 5), (56, 1, 6))
    for s in (1, -1):
        b.box("copper", (s * 18, 0, -16), (10, 22, 10), 1)
        b.tube("dark", (s * 26, 15, 0), (s * 26, 20, 0), 6, 3.8, 12)
        b.pipe("red" if s > 0 else "black", [(s * 30, -14, 6), (s * 34, -30, 18), (s * 30, -46, 22)], 3, 8)
    t_handle(b, 16, 40)
    for size, w, d, h in (("s", 44, 30, 60), ("m", 60, 45, 92), ("l", 70, 55, 112)):
        for old in (True, False):
            b = out[("pack_old_" if old else "pack_new_") + size] = Body()
            skin, trim = ("bluegrey", "rust") if old else ("blue", "steel")
            b.box(skin, (0, 0, 0), (w, d, h), 4)
            for s in (1, -1): b.box("dark", (0, 0, s * (h / 2 - 5)), (w + 3, d + 3, 7), 1.5)
            for s in (1, -1): b.box("brass" if not old else "worn", (s * w * .26, 0, h / 2 + 1.5), (9, d * .5, 4), .5)
            for k in range(3): b.box("dark", (0, -d / 2 - .4, -h * .25 + k * h * .25), (w * .8, 1, 3))
            b.box("white" if not old else "cream", (0, d / 2 + .3, -h * .28), (w * .72, .8, h * .22))
            for k in range(2): b.box("ink", (-w * .05, d / 2 + .9, -h * .25 - 5 * k), (w * .5, .4, 2))
            for k in range(4): b.box(("lamp_red" if k == 0 else "soot") if old else "lamp_green", (-w * .27 + w * .18 * k, d / 2 + .6, h * .30), (w * .11, 1.2, 4))
            t_handle(b, d / 2, d / 2 + 18, 15, trim if old else "red")

    # ---------------------------------------------------------------- a repair
    b = out["hull"] = Body()                               # a piece of the unit's side with a hole in it
    for s in (1, -1): b.box("olive", (s * 40, 4, 100), (10, 34, 116), 2)
    for s in (1, -1): b.box("olive", (0, 4, 100 + s * 52), (90, 34, 12), 2)
    b.box("black", (0, -46, 100), (74, 6, 94))
    for s in (1, -1):
        for z in (1, -1): b.bolt((s * 40, 21, 100 + z * 52), (0, 1, 0), 5)
    b.box("dark", (0, -44, 100), (54, 6, 78))
    b.box("green", (0, -40.6, 58), (50, 1, 8))
    for k in range(6): b.box("gold", (-20 + 8 * k, -39.8, 58), (4, 1, 6))
    b.box("steel", (0, -34, 26), (24, 40, 20), 2)          # the plug is parked on it
    for y0, z0 in ((-30, 50),): b.box("dark", (-88, y0 - 10, 8 + 4), (66, 24, 8), 1)
    b.box("dark", (-88, -20, 98), (74, 44, 5), 1)
    for s in (1, -1): b.box("steel", (-88 + s * 36, -34, 70), (3, 30, 120), .5)
    for burnt in (True, False):
        b = out["board_burnt" if burnt else "board"] = Body()
        b.box("soot" if burnt else "green", (0, 0, 0), (54, 3, 74))
        b.box("black", (-10, 4, -20), (20, 6, 20), .6)
        b.box("dark", (15, 4, -22), (12, 5, 12), .6)
        for k in range(5): b.box("steel" if not burnt else "rust", (-20 + 5 * k, 2.4, -32), (2, 1, 4))
        for k in range(3): b.rod("rust" if burnt else "alu", (-18 + 9 * k, 1, 4), (-18 + 9 * k, 9, 4), 3.4, 10, .6)
        b.box("cream" if not burnt else "worn", (0, 5, -13), (17, 9, 9), .8)
        for q in (1, -1): b.rod("brass", (q * 4, 9, -13), (q * 4, 10, -13), 1.6, 8)
        for s in (1, -1):
            for z in (1, -1): b.tube("gold", (s * 23, 1.5, z * 33), (s * 23, 2.2, z * 33), 3, 1.6, 8)
        if burnt:
            b.slab("black", [(16, 10), (4, 22), (-12, 16), (-16, 2), (-2, -8), (14, -2)], (6, 2, 0), (1, 0, 0), (0, 0, 1), (0, 1, 0), .6)
            b.box("rust", (8, 4, 10), (12, 5, 10), 1)
        b.rod("alu", (-10, 1, 20), (-10, 26, 20), 2.4, 8)
        b.rod("alu", (10, 1, 20), (10, 26, 20), 2.4, 8)
        b.rod("rust" if burnt else "red", (-15, 26, 20), (15, 26, 20), 4.6, 12, 1.4)
    b = out["plug"] = Body()
    b.box("orange", (0, 6, 0), (20, 12, 12), 2)
    b.box("orange", (0, 14, 0), (12, 8, 10), 1.6)
    for k in range(2): b.box("black", (0, 12 + 3.6 * k, 0), (13, 1.4, 11))
    for q in (1, -1): b.rod("brass", (q * 4, 0, 0), (q * 4, -7, 0), 1.4, 8)
    for torn in (True, False):
        b = out["plate_torn" if torn else "plate"] = Body()
        m = "worn" if torn else "olive"
        if torn:                                           # a hole with its edges bent out
            b.slab(m, [(-36, -44), (36, -44), (36, 10), (18, -6), (6, -20), (-14, -14), (-36, -22)], (0, 0, 0), (1, 0, 0), (0, 0, 1), (0, 1, 0), 3)
            b.slab(m, [(36, 10), (36, 44), (-36, 44), (-36, -22), (-14, -14), (-20, 8), (-8, 24), (12, 22), (18, -6)], (0, 0, 0), (1, 0, 0), (0, 0, 1), (0, 1, 0), 3)
            for a, c, d in (((-14, 0, -14), (-20, 0, 8), (-24, 14, -4)), ((-8, 0, 24), (12, 0, 22), (2, 15, 30)), ((12, 0, 22), (18, 0, -6), (26, 13, 10)), ((18, 0, -6), (6, 0, -20), (16, 12, -20))):
                b.face("steel", add(a, (0, 3, 0)), add(c, (0, 3, 0)), d)
                b.face("soot", add(c, (0, 2.6, 0)), add(a, (0, 2.6, 0)), d)
            b.rod("alu", (-15, 2, 0), (-15, 18, 0), 2.4, 8)
            b.rod("alu", (15, 2, 0), (15, 18, 0), 2.4, 8)
        else:
            b.box(m, (0, 1.5, 0), (74, 3, 86), 1)
            b.box("yellow", (0, 3.4, -24), (44, .5, 8))
            b.rod("alu", (-15, 2, 0), (-15, 18, 0), 2.4, 8)
            b.rod("alu", (15, 2, 0), (15, 18, 0), 2.4, 8)
        for s in (1, -1):
            for z in (1, -1): b.bolt((s * 30, 3, z * 38), (0, 1, 0), 5, "rust" if torn else "steel")
        b.rod("rust" if torn else "red", (-19, 18, 0), (19, 18, 0), 4.6, 12, 1.4)

    # ---------------------------------------------------------------- shells and grenades stand in it
    b = out["shell_rack"] = Body()
    for s in (1, -1): b.box("dark", (-88 + s * 27, -22, 96), (4, 40, 172), 1)
    b.box("dark", (-88, -40, 96), (54, 4, 172), 1)

    # ---------------------------------------------------------------- a shotgun
    b = out["gate"] = Body()
    b.box("dark", (0, -28, 90), (52, 44, 96), 4)           # the receiver, its gate to the front
    b.tube("steel", (0, -8, 85), (0, 1, 85), 17, 11.5, 20)
    b.rod("black", (0, -8, 85), (0, -5, 85), 11.6, 20)
    b.slab("steel", [(-9, -3), (9, -3), (9, 3), (-9, 3)], (0, -4, 80), (1, 0, 0), (0, .5, .87), (0, .87, -.5), 1.2)
    b.rod("steel", (0, -28, 138), (0, -28, 176), 12, 18, 1.5)
    b.rod("black", (0, -28, 174), (0, -28, 176.6), 9, 16)
    b.box("worn", (0, -5.4, 122), (34, 1, 14))
    for s in (1, -1): b.bolt((s * 20, -6, 52), (0, 1, 0), 5)
    for s in (1, -1): b.rod("steel", (70 + s * 9, -50, 85), (70 + s * 9, 18, 85), 3.2, 10)
    b.box("dark", (70, -46, 85), (44, 14, 34), 3)
    b.box("steel", (48, -42, 85), (30, 8, 14), 1)
    b = out["shell"] = Body()                              # along y, its brass to the fingers
    b.rod("red", (0, -30, 0), (0, 14, 0), 9.4, 16, 1.2)
    b.turned("red", (0, -30, 0), (0, -1, 0), [(0, 8), (1.4, 5), (.4, 0)], 14)
    b.rod("brass", (0, 14, 0), (0, 25, 0), 9.8, 16, .6)
    b.rod("brass", (0, 25, 0), (0, 27.4, 0), 11, 16, .6)
    b.rod("copper", (0, 27.4, 0), (0, 28, 0), 3, 10)
    b = out["pump"] = Body()
    b.box("black", (0, 0, 0), (34, 44, 26), 5)
    for k in range(5): b.box("dark", (0, -16 + 8 * k, 0), (36, 3, 28), 1)
    t_handle(b, 20, 40)

    # ---------------------------------------------------------------- a turret and its belt
    b = out["feed"] = Body()
    for s in (1, -1): b.box("steel", (s * 38, -10, 44), (3, 56, 72), 1)
    b.box("dark", (0, -8, 12), (76, 62, 8), 1)
    b.box("greydark", (0, -34, 118), (84, 40, 44), 3)      # the breech
    b.box("black", (0, -13.6, 112), (44, 1, 20))
    b.box("steel", (0, -2, 101), (52, 26, 4), 1)           # the feed tray
    for s in (1, -1): b.box("steel", (s * 24, -2, 107), (3, 26, 12), .6)
    b.rod("steel", (-60, -34, 124), (-104, -34, 124), 8, 14, 1)
    b.tube("dark", (-60, -34, 124), (-46, -34, 124), 12, 7, 14)
    for s in (1, -1): b.rod("steel", (s * 30, -26, 138), (s * 30, -26, 172), 3, 8)
    b.box("dark", (-88, -8, 12), (74, 60, 8), 1)
    b = out["cover"] = Body()                              # goes up on two rods
    b.box("greydark", (0, -6, 6), (76, 52, 10), 3)
    b.box("hazard", (0, -6, 11.4), (50, 26, .8))
    for s in (1, -1): b.tube("steel", (s * 30, -26, 0), (s * 30, -26, 16), 6, 3.2, 12)
    b.box("greydark", (0, 22, 4), (40, 6, 14), 1.5)
    for s in (1, -1): b.rod("alu", (s * 12, 24, 4), (s * 12, 46, 4), 2.6, 8)
    b.rod("red", (-17, 46, 4), (17, 46, 4), 5, 12, 1.5)
    for full in (True, False):
        b = out["box_full" if full else "box_empty"] = Body()
        m = "olive" if full else "worn"
        b.box(m, (0, 0, -4), (66, 48, 60), 3)
        for s in (1, -1): b.box(m, (0, s * 22, 28), (66, 4, 8), 1)
        for s in (1, -1): b.box(m, (s * 31, 0, 28), (4, 48, 8), 1)
        b.box("black", (0, 0, 26.4), (58, 40, 1))
        b.box("yellow", (0, 24.4, -18), (46, .8, 10))
        for k in range(3): b.box("black", (-14 + 14 * k, 25, -18), (8, .5, 5))
        if full:
            for k in range(6):
                b.rod("brass", (-24 + 9.6 * k, -14, 29), (-24 + 9.6 * k, 10, 29), 3.8, 10, .5)
                b.rod("copper", (-24 + 9.6 * k, -14, 29), (-24 + 9.6 * k, -20, 29), 2.6, 10, .4, r2=.8)
        else:
            for k in range(2): b.rod("dark", (-10 + 18 * k, -12, 27), (-2 + 18 * k, 8, 27), 2.4, 8)
        t_handle(b, 24, 40, 15, "red" if full else "rust")
    b = out["belt"] = Body()                               # its first rounds, points to the back
    for k in range(4):
        x = -15 + 10 * k
        b.rod("brass", (x, -10, 0), (x, 8, 0), 3.8, 10, .5)
        b.rod("copper", (x, -10, 0), (x, -18, 0), 2.6, 10, .4, r2=.8)
        b.box("dark", (x, 0, 0), (9.4, 5, 8.6), .8)
    b.box("orange", (0, 14, 0), (22, 10, 6), 1.5)

    # ---------------------------------------------------------------- a grenade launcher
    b = out["drum"] = Body()
    b.tube("greydark", (0, -50, 90), (0, -6, 90), 62, 57, 32)
    b.rod("dark", (0, -50, 90), (0, -44, 90), 57, 32)
    for k in range(3):
        a = math.pi / 2 + 2 * math.pi * k / 3
        c = (34 * math.cos(a), 90 + 34 * math.sin(a))
        b.tube("steel", (c[0], -46, c[1]), (c[0], -4, c[1]), 22, 19.4, 20)
        b.rod("black", (c[0], -46, c[1]), (c[0], -40, c[1]), 19.4, 20)
        q = a + math.pi / 3
        b.bolt((46 * math.cos(q), -44, 90 + 46 * math.sin(q)), (0, 1, 0), 6)
    b.rod("steel", (0, -46, 90), (0, 0, 90), 7, 14, 2)
    b.box("dark", (88, -44, 90), (42, 22, 34), 3)
    b.box("steel", (68, -40, 90), (24, 8, 12), 1)
    b = out["grenade"] = Body()
    b.turned("olive", (0, -34, 0), (0, 1, 0), [(0, 0), (1, 8), (8, 15), (16, 17.5), (42, 17.5)], 20)
    b.rod("yellow", (0, -8, 0), (0, -4, 0), 17.9, 20)
    b.rod("alu", (0, 8, 0), (0, 18, 0), 15, 20, 1.5)
    b.rod("dark", (0, 18, 0), (0, 25, 0), 9, 16, 1)
    b.box("red", (0, 30, 0), (18, 10, 7), 2)
    b = out["lock"] = Body()                               # a pin on a bar
    b.rod("steel", (0, -34, 0), (0, 16, 0), 4.6, 12, 1)
    b.box("hazard", (0, 16, 0), (26, 6, 22), 2)
    t_handle(b, 18, 40)

    # ---------------------------------------------------------------- a flamethrower
    b = out["cradle"] = Body()
    for s in (0, -88):
        b.box("dark", (s, -14, 11), (62, 58, 6), 1)
        for z in (40, 92): b.tube("steel", (s, -10, z), (s, -10, z + 6), 27.5, 24.6, 24)
        b.box("dark", (s, -42, 66), (30, 14, 70), 2)
    b.box("dark", (24, -46, 160), (96, 12, 24), 2)         # the manifold with its valve
    b.tube("brass", (50, -40, 158), (50, -24, 158), 11, 6, 16)
    b.box("steel", (-45, -34, 165), (18, 40, 18), 2)
    b.pipe("copper", [(-20, -46, 160), (-34, -48, 150), (-40, -48, 110), (-40, -50, 20)], 4, 8)
    b = out["valve"] = Body()
    b.rod("brass", (0, -16, 0), (0, 22, 0), 5.4, 12)
    b.rod("red", (0, 22, 0), (0, 28, 0), 8, 12, 1)
    b.tube("red", (0, 32, 0), (0, 40, 0), 17, 12, 20)
    for a in (0, 60, 120): b.box("red", (0, 36, 0), (28, 4, 4))
    for full in (True, False):
        b = out["tank_full" if full else "tank_empty"] = Body()
        m = "red" if full else "rust"
        b.turned(m, (0, 0, -46), (0, 0, 1), [(0, 0), (0, 16), (5, 22), (74, 22), (84, 16), (90, 8), (90, 0)], 22)
        b.rod("brass", (0, 0, 42), (0, 0, 54), 6, 14, 1)
        b.rod("yellow" if full else "worn", (0, 0, -6), (0, 0, 8), 22.4, 22)
        b.box("dark", (0, 23, 0), (14, 8, 14), 1.5)
        t_handle(b, 24, 40, 15, "red" if full else "rust")
    b = out["coupling"] = Body()                           # goes on the neck of a bottle
    b.tube("steel", (0, -10, -9), (0, -10, 9), 10, 6.2, 16)
    b.rod("steel", (0, -10, 9), (0, -10, 13), 10, 16, 1)
    b.box("orange", (0, 8, 0), (13, 20, 13), 2)
    b.box("orange", (0, 22, 0), (24, 8, 12), 2)

    # ---------------------------------------------------------------- what is only put into a holder
    b = out["holder"] = Body()
    for s in (1, -1): b.box("steel", (s * 34, -14, 90), (4, 50, 160), 1)
    b.box("dark", (0, -42, 90), (68, 6, 160), 1)
    for k in range(4): b.box("steel", (0, -18, 11 + 50 * k), (66, 44, 3), .5)
    b.box("dark", (80, -44, 90), (42, 22, 34), 3)
    b.box("steel", (56, -40, 90), (40, 8, 12), 1)
    def knob(b, y=20):
        b.box("dark", (0, y + 4, 0), (10, 10, 8), 1)
        b.box("red", (0, y + 11, 0), (24, 7, 9), 2)
    b = out["mine"] = Body()
    b.box("olive", (0, -4, 0), (54, 44, 30), 6)
    b.box("dark", (0, 18.4, 0), (40, 1, 18))
    b.box("lamp_amber", (-17, 19.4, 8), (6, 1.4, 4))
    knob(b)
    b = out["charge"] = Body()
    for s in (1, 0, -1): b.box("cream", (s * 17, -4, 0), (16, 44, 32), 2)
    for y in (-16, 8): b.box("black", (0, y, 0), (53, 6, 33.4))
    b.box("greydark", (0, 17, 2), (30, 6, 18), 1)
    b.box("lamp_red", (9, 20.6, 6), (6, 1.2, 4))
    knob(b)
    b = out["decoy"] = Body()
    b.rod("grey", (0, -4, -13), (0, -4, 13), 20, 20, 2)
    b.rod("orange", (0, -4, -4), (0, -4, 4), 20.6, 20)
    for k in range(3): b.box("black", (-8 + 8 * k, 14, 9), (4, 4, 5))
    knob(b, 14)
    b = out["flashbang"] = Body()
    b.rod("dark", (0, -26, 0), (0, 14, 0), 15, 18, 2)
    for k in range(4): b.rod("grey", (0, -20 + 9 * k, 0), (0, -16 + 9 * k, 0), 15.6, 18)
    b.rod("steel", (0, 14, 0), (0, 20, 0), 8, 12, 1)
    knob(b, 18)
    save("service", out)


@part
def insides():
    """What stands between the cover and the find, and is different in every machine. From where it is fixed; out along y."""
    out = {}
    b = out["knife"] = Body()                              # the main switch of a power unit: a blade between copper jaws
    b.box("cream", (0, -34, 0), (40, 8, 46), 2)
    for s in (1, -1): b.box("copper", (0, -22, s * 14), (14, 18, 3))
    b.box("copper", (0, -10, 0), (12, 34, 4))
    b.box("black", (0, 14, 0), (16, 16, 12), 2)
    b.rod("red", (-26, 28, 0), (26, 28, 0), 7, 12, 2)
    b.rod("black", (0, 18, 0), (0, 28, 0), 6, 10)
    b = out["busbar"] = Body()                             # a copper bar on two studs, tabs down to what it feeds
    b.box("copper", (0, 0, 0), (172, 4, 17), 1)
    for s in (1, -1):
        b.box("copper", (s * 26, 0, -20), (15, 3, 26), .8)
        b.rod("cream", (s * 75, -26, 0), (s * 75, -2, 0), 9, 12, 1)
        b.box("red", (s * 50, 0, 0), (18, 5, 18), .6)
    b.box("cream", (0, 9, 0), (52, 14, 9), 2)
    b = out["board"] = Body()                              # the camera's board, across the opening
    b.box("green", (0, 0, 0), (168, 2, 92))
    for a, c, w, t in ((-50, 18, 30, 30), (6, 22, 22, 22), (52, 14, 26, 38), (-54, -26, 24, 16), (44, -28, 40, 14)):
        b.box("black", (a, 3, c), (w, 4, t), .8)
        b.box("white", (a, 5.2, c - t * .2), (w * .5, .3, 1.4))
    for k in range(9): b.box("gold", (-36 + 9 * k, 1.6, -41), (5, 1, 7))
    for k in range(5): b.rod("alu", (-30 + 12 * k, 1, 2), (-30 + 12 * k, 8, 2), 4, 10, .6)
    for s in (1, -1):
        for q in (1, -1): b.rod("gold", (s * 78, -9, q * 40), (s * 78, 2.4, q * 40), 3.4, 8)
    b.box("cream", (0, 8, -18), (46, 13, 7), 1.5)
    b = out["brake"] = Body()                              # the brake of a cable drum: a lever on a spring
    b.box("worn", (0, -34, 0), (44, 10, 30), 2)
    for k in range(6): b.tube("steel", (0, -28 + 7 * k, 0), (0, -25 + 7 * k, 0), 10, 7.6, 12)
    b.rod("alu", (0, -40, 0), (0, 22, 0), 5, 10)
    b.box("hazard", (0, 29, 0), (58, 13, 13), 3)
    for s in (1, -1): b.box("black", (s * 14, 29.2, 0), (8, 13.4, 13.4), 3)
    for n, open_ in (("strap", False), ("strap_cut", True)):   # a steel band across the opening
        b = out[n] = Body()
        for s in (1, -1):
            b.box("dark", (s * 91, -3, 0), (15, 10, 26), 2)
            b.bolt((s * 91, 2, 0), (0, 1, 0), 4.5)
            if open_:
                b.pipe("steel", [(s * 84, 0, 0), (s * 62, 4, 0), (s * 52, 16, 2)], 1.6, 6)
                b.slab("steel", [(0, -9), (30, -9), (30, 9), (0, 9)], (s * 84, 0, 0), norm((-s * 1, .4, 0)), (0, 0, 1), norm((s * .4, 1, 0)), 1.4)
            else: b.box("steel", (s * 42, 0, 0), (84, 1.6, 18))
        if not open_: b.box("rust", (34, 1, 0), (20, .6, 18))
    b = out["pin"] = Body()                                # the safety pin of a gun: a ring and a red ribbon
    b.box("dark", (0, -30, 0), (34, 18, 34), 2)
    b.rod("alu", (0, -44, 0), (0, 14, 0), 4, 10)
    for k in range(18):
        a, c = 2 * math.pi * k / 18, 2 * math.pi * (k + 1) / 18
        b.rod("steel", (18 * math.cos(a), 30 + 16 * math.sin(a), 0), (18 * math.cos(c), 30 + 16 * math.sin(c), 0), 2.6, 7)
    b.box("red", (0, 12, -20), (16, 1.2, 38))
    b.box("white", (0, 12.8, -16), (12, .4, 5))
    b = out["belt"] = Body()                               # nine rounds in their links
    for k in range(9):
        x = -72 + 18 * k
        b.turned("brass", (x, -26, 0), (0, 1, 0), [(0, 0), (0, 7), (2, 7), (2.6, 6), (3.6, 6), (4.4, 7), (32, 7), (36, 5.4), (40, 5.4)], 12)
        b.turned("copper", (x, 14, 0), (0, 1, 0), [(0, 5), (8, 4.4), (15, 2), (17, 0)], 12)
        for q in (-12, 4): b.tube("dark", (x, q, 0), (x, q + 6, 0), 8.6, 7.2, 12)
        if k: b.box("dark", (x - 9, -4, 0), (6, 20, 3))
    b.box("dark", (0, 30, 6), (44, 10, 4), 1)
    b = out["valve"] = Body()                              # a cock with a yellow lever
    b.rod("brass", (0, -44, 0), (0, -14, 0), 13, 6)
    b.rod("brass", (0, -14, 0), (0, 4, 0), 8, 12, 1)
    b.rod("steel", (0, 0, 0), (0, 26, 0), 5, 10)
    b.box("yellow", (0, 30, 0), (60, 8, 12), 2.5)
    b.bolt((0, 34, 0), (0, 1, 0), 3.4, washer=False)
    b = out["filter"] = Body()                             # a cartridge that is pulled out by its bail
    b.rod("white", (0, -44, 0), (0, 28, 0), 21, 18, 2)
    for k in range(12): b.rod("grey", (21.3 * math.cos(math.pi * k / 6), -40, 21.3 * math.sin(math.pi * k / 6)), (21.3 * math.cos(math.pi * k / 6), 22, 21.3 * math.sin(math.pi * k / 6)), 1.3, 5)
    b.rod("blue", (0, 24, 0), (0, 31, 0), 23.5, 18, 1.5)
    b.pipe("steel", [(-15, 31, 0), (-13, 42, 0), (0, 47, 0), (13, 42, 0), (15, 31, 0)], 2.6, 7)
    b.box("rust", (4, 31.4, -12), (14, .6, 8))
    for n, seed in (("card_a", 1), ("card_b", 2), ("card_c", 3)):   # boards on edge, in their rails
        rnd = random.Random(seed)
        b = out[n] = Body()
        b.box("green" if seed != 2 else "blue", (0, 0, 0), (2, 92, 108))
        for s in (1, -1): b.box("alu", (0, 0, s * 57), (8, 96, 4))
        for k in range(8): b.box("black", (3 if seed != 3 else -3, rnd.uniform(-34, 30), -44 + 12.5 * k), (4, rnd.uniform(10, 26), 8), .6)
        b.box("alu", (0, 45, 0), (13, 3, 112), .8)
        for s in (1, -1): b.box("red" if s > 0 else "cream", (0, 48, s * 46), (10, 6, 14), 1.5)
        b.box("cream", (0, 52, 0), (7, 14, 44), 2)
        for k in range(3): b.rod("lamp_green" if seed == 1 and k == 0 else "soot", (0, 46, 26 + 5 * k), (0, 48.5, 26 + 5 * k), 1.6, 6)
    save("insides", out)


# ================================================================ what comes out: every kind of find


def windings(b, x0, x1, r, inner, n, mat="copper"):
    for k in range(n):
        x = x0 + (x1 - x0) * (k + .5) / n
        b.tube(mat, (x - .45 * (x1 - x0) / n, 0, r + 4), (x + .45 * (x1 - x0) / n, 0, r + 4), r, inner, 14)


@part
def finds():
    """Each from the middle of its underside, x along its length."""
    out = {}
    b = out["copper wire"] = Body()
    for k in range(5):
        for r in (32, 38, 44, 50):
            pts = [(r * math.cos(2 * math.pi * i / 22), r * math.sin(2 * math.pi * i / 22), 5 + 9.4 * k + (1.6 if (i + k + r) % 5 == 0 else 0)) for i in range(23)]
            if r in (32, 50) or k in (0, 4): b.pipe("copper" if (k + r) % 3 else "rust", pts, 3.6, 5, 1)
    for a in (20, 140, 260): b.put(Body().box("black", (41, 0, 25), (30, 7, 52), 2), turns=(("z", a),))
    b.pipe("copper", [(50, 0, 40), (58, 14, 34), (54, 30, 20), (44, 40, 6)], 3.4, 6)
    b = out["motor"] = Body()
    b.rod("greydark", (-52, 0, 35), (30, 0, 35), 32, 22, 3)
    for k in range(14):
        a = 2 * math.pi * k / 14
        if not -.8 < math.sin(a + 1.57) - 1.75 < 0: b.put(Body().box("bluegrey", (-12, 0, 33), (64, 3, 6)), at=(0, 0, 35), turns=(("x", math.degrees(a)),))
    b.rod("alu", (30, 0, 35), (42, 0, 35), 34, 22, 3)
    ring_of_bolts(b, (42, 0, 35), (1, 0, 0), 26, 4, 3.4, .8)
    b.rod("steel", (42, 0, 35), (62, 0, 35), 6, 12, 1)
    b.box("steel", (54, 0, 41), (12, 2.6, 3))
    b.rod("dark", (-60, 0, 35), (-52, 0, 35), 30, 20, 3)
    b.box("dark", (-14, 0, 66), (32, 24, 14), 3)
    b.pipe("red", [(-14, 8, 72), (0, 18, 74), (16, 24, 60)], 2, 6)
    b.pipe("black", [(-14, 4, 72), (4, 10, 78), (24, 22, 66)], 2, 6)
    for s in (1, -1): b.box("greydark", (-12, 22 * s, 3), (50, 16, 6), 1)
    b = out["circuit boards"] = Body()
    for k in range(3):
        z = 4 + 9 * k
        b.box("green", (1.5 * k, 1.5 * (k % 2), z), (124, 84, 2))
        rnd = random.Random(11 + k)
        for _ in range(9 if k < 2 else 16):
            w, h = rnd.choice(((9, 9), (16, 7), (22, 10), (6, 4)))
            b.box("black", (rnd.uniform(-48, 48), rnd.uniform(-30, 30), z + 2.6), (w, h, 3.2), .5)
        for i in range(6): b.rod(rnd.choice(("alu", "blue", "gold")), (-50 + 18 * i, 34, z + 1), (-50 + 18 * i, 34, z + 7), 3, 8)
        for i in range(18): b.box("gold", (-51 + 6 * i, -40.5, z + 1.2), (3.4, 5, .6))
        for x in (-56, 56):
            for y in (-36, 36): b.rod("steel", (x, y, z - 4), (x, y, z + 4), 2.2, 6)
    b.box("alu", (22, 4, 27), (26, 26, 5))
    b.fins("alu", (22, 4, 31), (26, 26, 8), 6)
    b = out["battery pack"] = Body()
    for i in range(4):
        for j in range(3): b.rod("blue", (-48, -21 + 21 * j, 12 + 0), (48, -21 + 21 * j, 12), 10, 12, 1) if i == 0 else None
    for j in range(3): b.rod("blue", (-48, -21 + 21 * j, 33), (48, -21 + 21 * j, 33), 10, 12, 1)
    for s in (1, -1):
        b.box("dark", (s * 44, 0, 24), (10, 68, 47), 3)
        for j in range(3): b.box("alu", (s * 49.4, -21 + 21 * j, 23), (1, 9, 32))
    b.box("yellow", (0, 0, 45), (60, 46, 2))
    b.box("black", (0, 8, 46.2), (44, 8, .6))
    b.box("red", (36, 18, 48), (12, 12, 6), 1)
    b.box("black", (36, -18, 48), (12, 12, 6), 1)
    b = out["valve set"] = Body()
    b.box("brass", (0, 0, 24), (92, 34, 34), 5)
    for s in (1, -1):
        b.rod("brass", (s * 46, 0, 24), (s * 50, 0, 24), 15, 6)
        b.tube("rust", (s * 24, 17, 24), (s * 24, 38, 24), 12, 8, 14)
        b.rod("rust", (s * 24, 28, 24), (s * 24, 33, 24), 17, 14, 1)
        b.rod("steel", (s * 26, 0, 41), (s * 26, 0, 52), 4, 10)
        b.tube("red", (s * 26, 0, 52), (s * 26, 0, 57), 19, 15, 18)
        for a in (0, 60, 120): b.put(Body().box("red", (0, 0, 0), (32, 4, 3.4)), at=(s * 26, 0, 54), turns=(("z", a),))
    b.rod("steel", (0, -17, 24), (0, -34, 24), 9, 12, 1.5)
    b.box("greydark", (0, 0, 4), (78, 26, 8), 1.5)
    b = out["lens block"] = Body()
    b.box("dark", (-10, 0, 25), (56, 50, 48), 5)
    b.rod("greydark", (18, 0, 26), (36, 0, 26), 22, 22, 2)
    b.tube("black", (34, 0, 26), (42, 0, 26), 23, 18, 22)
    b.turned("glass", (36, 0, 26), (1, 0, 0), [(0, 18), (3, 14), (4.6, 8), (5, 0)], 20)
    for k in range(10): b.put(Body().box("steel", (26, 0, 22.4), (8, 3, 1.6)), at=(0, 0, 26), turns=(("x", 36 * k),))
    b.box("alu", (-12, 0, 50.4), (34, 26, 2.4), .6)
    for x in (-32, 10):
        for y in (-20, 20): b.bolt((x, y, 49), (0, 0, 1), 2.6, washer=False)
    b.box("gold", (-38.6, 0, 20), (2, 30, 8))
    b = out["gyroscope"] = Body()
    b.rod("dark", (0, 0, 0), (0, 0, 8), 42, 24, 2)
    b.tube("alu", (0, 0, 8), (0, 0, 14), 40, 30, 24)
    for s in (1, -1): b.box("alu", (0, s * 38, 42), (12, 6, 66), 2)
    for ax, r, m in (("x", 35, "brass"), ("y", 30, "steel")):
        ring = Body().tube(m, (0, -4, 0), (0, 4, 0), r, r - 4, 26)
        b.put(ring, at=(0, 0, 44), turns=(("z", 90),) if ax == "x" else (("x", 24),))
    b.put(Body().turned("steel", (0, 0, -9), (0, 0, 1), [(0, 0), (0, 14), (3, 22), (15, 22), (18, 14), (18, 0)], 24), at=(0, 0, 44), turns=(("x", 24),))
    b.put(Body().rod("brass", (0, 0, -26), (0, 0, 26), 3, 10), at=(0, 0, 44), turns=(("x", 24),))
    for s in (1, -1): b.rod("brass", (0, s * 41, 44), (0, s * 30, 44), 4, 10)
    b = out["platinum contacts"] = Body()
    b.box("cream", (0, 0, 5), (68, 46, 10), 2)
    for i in range(3):
        x = -21 + 21 * i
        for s in (1, -1):
            b.box("copper", (x, s * 13, 12), (11, 18, 3))
            b.rod("white", (x, s * 7, 13), (x, s * 7, 18), 4.6, 12, 1)
            b.bolt((x, s * 18, 13.5), (0, 0, 1), 2.8, "brass")
        b.box("copper", (x, 0, 22), (9, 26, 2.4))
        b.rod("greydark", (x, 0, 23), (x, 0, 29), 5, 12, 1)
    b = out["data core"] = Body()
    b.turned("dark", (0, 0, 0), (0, 0, 1), [(0, 0), (0, 46), (6, 50), (14, 50), (18, 44), (52, 44), (56, 50), (62, 50), (66, 44), (66, 0)], 8, .39, mats=["black", "greydark", "greydark", "dark", "dark", "dark", "greydark", "greydark", "black"])
    for k in range(8):
        a = math.pi / 4 * k
        b.put(Body().box("gold" if k % 2 else "glass", (42, 0, 35), (2, 16, 28), .5), turns=(("z", 45 * k),))
    b.rod("steel", (0, 0, 66), (0, 0, 70), 16, 16, 1)
    b.box("black", (0, 0, 70.4), (20, 4, 1))
    b = out["black sample"] = Body()
    for z0, z1 in ((0, 12), (88, 100)): b.rod("steel", (0, 0, z0), (0, 0, z1), 38, 20, 2)
    for k in range(4):
        a = math.pi / 2 * k + .78
        b.rod("steel", (32 * math.cos(a), 32 * math.sin(a), 12), (32 * math.cos(a), 32 * math.sin(a), 88), 3.4, 8)
    b.rod("glass", (0, 0, 12), (0, 0, 88), 26, 18)
    rnd = random.Random(8)
    for k in range(9): b.turned("black", (rnd.uniform(-8, 8), rnd.uniform(-8, 8), 14 + 7 * k), (rnd.uniform(-1, 1), rnd.uniform(-1, 1), 1), [(0, 0), (4, 19), (11, 20), (16, 0)], 7)
    b.box("yellow", (0, -26.6, 50), (22, 1, 22))
    b.box("black", (0, -27.3, 50), (12, .6, 12))
    b.tube("dark", (0, 0, 100), (0, 0, 104), 14, 9, 14)
    b = out["recorder"] = Body()
    b.box("orange", (0, 0, 80), (292, 192, 140), 14)
    for x in (-90, 90): b.box("dark", (x, 0, 80), (16, 198, 148), 6)
    for s in (1, -1):
        b.box("steel", (s * 60, -100, 90), (12, 12, 20), 3)
        b.box("dark", (s * 110, 0, 5), (40, 170, 10), 3)
    b.rod("steel", (-60, -106, 90), (60, -106, 90), 6, 12, 1)
    b.box("white", (0, -96.6, 40), (110, 1, 30))
    for k in range(3): b.box("ink", (-4, -97.4, 48 - 8 * k), (86, .6, 3))
    b.rod("steel", (90, 60, 150), (90, 60, 158), 16, 14, 2)
    b = out["letter"] = Body()                             # flat
    b.box("paper", (0, 0, 1.6), (112, 78, 2.6))
    b.face("manila", (-56, 39, 3.2), (56, 39, 3.2), (0, -6, 3.6))
    b.rod("stamp", (0, -5, 3), (0, -5, 5), 8, 12, 1)
    b = out["original files"] = Body()
    b.box("manila", (0, 0, 3), (232, 166, 5), 1)
    b.box("paper", (4, 2, 8), (222, 158, 6))
    b.box("manila", (0, 0, 12.5), (232, 166, 3), 1)
    b.box("white", (40, 40, 14.4), (90, 34, .8))
    for k in range(3): b.box("ink", (36, 48 - 8 * k, 15), (64, 2.4, .5))
    b.box("stamp", (-60, -30, 14.6), (70, 22, .7))
    b.pipe("red", [(-118, 0, 4), (-60, 2, 16), (60, -2, 16), (118, 0, 4)], 1.6, 5)
    save("finds", out)


# ================================================================ papers, circuits, walls


@part
def papers():
    out = {}
    b = out["cabinet"] = Body()                            # 460 x 400 x 660, three drawers high; open at the front
    b.box("bluegrey", (0, 0, 652), (460, 400, 16), 3)
    b.box("bluegrey", (0, 0, 15), (460, 400, 30), 3)
    for s in (1, -1):
        b.box("bluegrey", (s * 226, 0, 330), (8, 400, 640), 2)
        b.box("dark", (s * 214, 190, 330), (16, 12, 620))
        for z in (128, 332, 536): b.box("steel", (s * 212, -4, z - 30), (8, 370, 6))
    b.box("bluegrey", (0, -196, 330), (460, 8, 640))
    for z in (236, 440): b.box("dark", (0, 192, z), (440, 10, 14))
    b.box("rust", (120, 200.4, 20), (70, .6, 14))
    b = out["drawer"] = Body()                             # from the middle of its front plate; its tray goes back
    b.box("bluegrey", (0, 4, 0), (424, 10, 186), 3)
    b.box("dark", (0, 9.4, 40), (110, 1, 34))
    b.box("paper", (0, 10.2, 40), (96, .8, 24))
    b.box("ink", (-6, 10.8, 43), (62, .4, 3))
    b.box("ink", (-14, 10.8, 36), (46, .4, 3))
    for s in (1, -1): b.box("steel", (s * 52, 16, -22), (8, 16, 12), 2)
    b.rod("steel", (-58, 25, -22), (58, 25, -22), 6, 12, 1.5)
    b.rod("steel", (168, 9, 60), (168, 13, 60), 9, 14, 1)
    b.box("black", (168, 13.4, 60), (2, .6, 9))
    for s in (1, -1): b.box("bluegrey", (s * 200, -176, -38), (4, 350, 100))
    b.box("bluegrey", (0, -176, -87), (402, 350, 4))
    b.box("bluegrey", (0, -350, -38), (402, 4, 100))
    rnd = random.Random(4)
    y = -20
    while y > -335:
        t = rnd.uniform(4, 11)
        m = rnd.choice(("manila", "manila", "paper", "cream", "brickpale"))
        b.box(m, (rnd.uniform(-3, 3), y - t / 2, -10 + rnd.uniform(-4, 5)), (376, t, 148))
        b.box(m, (rnd.choice((-120, -40, 40, 120)), y - t / 2, 70), (62, 2, 18))
        y -= t + rnd.uniform(1, 9)
    b = out["folder"] = Body()                             # stands on its long edge, a tab to take hold of
    b.box("manila", (0, 0, 80), (330, 7, 160), 1)
    b.box("paper", (0, .4, 84), (322, 8.4, 158))
    b.box("red", (0, 0, 176), (80, 6, 26), 1.5)
    b.box("white", (0, 3.6, 177), (62, .8, 14))
    b.box("ink", (0, 4.2, 177), (46, .4, 3))
    b.box("stamp", (70, 4.9, 96), (90, .6, 28))
    for k in range(5): b.box("ink", (-70, 4.9, 116 - 9 * k), (110 - 14 * (k % 3), .5, 2.4))
    b = out["envelope"] = Body()                           # its near end sticks out along y; it lies flat
    b.box("paper", (0, -40, 0), (82, 116, 2.6))
    b.face("cream", (-41, 18, 1.7), (41, 18, 1.7), (0, -24, 2.2))
    b.rod("stamp", (0, -20, 1.4), (0, -20, 3.4), 8, 12, 1)
    b.box("ink", (0, -60, 1.7), (52, 2.4, .5))
    b.box("ink", (-6, -68, 1.7), (40, 2.4, .5))
    save("papers", out)


@part
def circuit():
    """The box beside a locked door, 240 x 110 x 300, its back on the wall at y = -55."""
    out = {}
    b = out["box"] = Body()
    for s in (1, -1):
        b.box("grey", (s * 116, 0, 150), (8, 110, 300), 2)
        b.box("grey", (0, 0, 150 + s * 146), (240, 110, 8), 2)
    b.box("greydark", (0, -52, 150), (232, 6, 292))
    b.box("cream", (0, -46, 150), (212, 4, 272))
    for s in (1, -1):
        b.box("steel", (s * 126, -48, 262), (14, 6, 24), 1)
        b.box("steel", (s * 126, -48, 38), (14, 6, 24), 1)
        b.bolt((s * 127, -45, 262), (0, 1, 0), 4)
    for k in range(3): b.tube("dark", (-60 + 60 * k, 0, 300), (-60 + 60 * k, 0, 316), 13, 9, 14)
    b.pipe("black", [(-60, 0, 310), (-60, -6, 420), (-58, -30, 700), (-58, -46, 1500)], 7, 8)
    b.pipe("rust", [(0, 0, 310), (2, -10, 460), (4, -40, 800), (4, -46, 1500)], 6, 8)
    b.box("greydark", (0, -40, 90), (200, 8, 26), 1)
    for i in range(9): b.bolt((-80 + 20 * i, -36, 90), (0, 1, 0), 3.2, "brass", washer=False)
    for i, m in enumerate(("red", "black", "blue", "yellow", "red", "black")):
        x = -80 + 32 * i
        b.pipe(m, [(x, -36, 94), (x - 6, -30, 120), (x + (18 if i % 2 else -10), -34, 150), (-70 + 46 * (i % 4), -40, 178)], 2.2, 6)
    b.box("black", (78, -40, 40), (40, 8, 26), 2)
    b.rod("lamp_red", (70, -36, 40), (70, -31, 40), 5, 12, 1)
    b.rod("soot", (88, -36, 40), (88, -31, 40), 5, 12, 1)
    b.box("soot", (-52, -43.6, 214), (46, .6, 80))
    b = out["cover"] = Body()                              # its back at y = 0, from the middle
    b.box("grey", (0, 3, 0), (236, 6, 296), 2)
    b.box("yellow", (0, 6.4, 70), (74, .6, 66))
    b.slab("black", [(4, 26), (-12, -2), (0, -2), (-6, -26), (14, 6), (2, 6)], (0, 6.8, 70), (1, 0, 0), (0, 0, 1), (0, 1, 0), .5)
    for s in (1, -1):
        b.box("steel", (s * 36, 14, -40), (8, 18, 12), 2)
        for z in (1, -1): b.rod("steel", (s * 104, 6, z * 134), (s * 104, 9, z * 134), 5, 10, 1)
    b.rod("dark", (-40, 23, -40), (40, 23, -40), 6, 12, 1)
    b.box("white", (0, 6.3, -92), (120, .6, 34))
    for k in range(3): b.box("ink", (-6, 6.8, -83 - 8 * k), (94, .4, 2.6))
    save("circuit", out)


BW, BH, BM = 240.0, 71.0, 10.0  # a brick and its joint


def bricks(b, holes, x0, x1, z0, z1, y, out, rnd, seen=True):
    """The face of a wall of bricks at y, looking along y * out. Those that a hole cuts are cut."""
    row, z = 0, z0
    b_ = Body()
    while z < z1 - 1:
        top = min(z + BH, z1)
        x = x0 - (BW + BM) / 2 * (row % 2)
        while x < x1:
            a, c = max(x, x0), min(x + BW, x1)
            spans = [(a, c)]
            for h in holes:
                if z >= h[3] - 1 or top <= h[1] + 1: continue
                spans = [q for s in spans for q in ((s[0], min(s[1], h[0])), (max(s[0], h[2]), s[1])) if q[1] - q[0] > 6]
            for a, c in spans:
                if c - a < 6: continue
                d = rnd.uniform(2, 5.5)
                m = rnd.choice(("brick", "brick", "brickdark", "brickpale"))
                b.box(m, ((a + c) / 2, y + out * d / 2, (z + top) / 2), (c - a, d, top - z), 1.4, but="-y" if out > 0 else "+y")
            x += BW + BM
        z += BH + BM
        row += 1


@part
def brickwork():
    """A bricked-up doorway, 1000 x 2000 x 120, from the middle of its foot; the block is what the saw takes out of it, from the middle of
    its lower edge."""
    W, H, T, w, h = 1000.0, 2000.0, 120.0, 800.0, 648.0
    out = {}
    hole = (-w / 2, 0, w / 2, h)
    b = out["wall"] = Body()
    for s in (1, -1):
        b.plate("mortar", -W / 2, 0, W / 2, H, s * T / 2 - (1 if s > 0 else 0), 1, holes=[hole])
        bricks(b, [hole], -W / 2, W / 2, 0, H, s * T / 2, s, random.Random(20 + s))
    for s in (1, -1): b.face("mortar", (s * w / 2, -T / 2, 0), (s * w / 2, T / 2, 0), (s * w / 2, T / 2, h), (s * w / 2, -T / 2, h))
    b.face("mortar", (-w / 2, -T / 2, h), (w / 2, -T / 2, h), (w / 2, T / 2, h), (-w / 2, T / 2, h))
    b = out["block"] = Body()
    g = 4
    for s in (1, -1):
        b.plate("mortar", -w / 2 + g, 0, w / 2 - g, h - g, s * T / 2 - (1 if s > 0 else 0), 1)
        bricks(b, [], -w / 2 + g, w / 2 - g, 0, h - g, s * T / 2, s, random.Random(30 + s))
    x = w / 2 - g
    for s in (1, -1): b.face("mortar", (s * x, -T / 2, 0), (s * x, T / 2, 0), (s * x, T / 2, h - g), (s * x, -T / 2, h - g))
    for z in (0, h - g): b.face("mortar", (-x, -T / 2, z), (x, -T / 2, z), (x, T / 2, z), (-x, T / 2, z))
    rnd = random.Random(9)
    for k in range(9):                                     # the broken course at its top
        b.box("brickpale", (-x + 40 + 88 * k, rnd.uniform(-20, 20), h - g), (70, 70, 3), 1)
    b = out["rubble"] = Body()                             # what is left of the block once it has fallen: flat, 900 x 800
    rnd = random.Random(12)
    for k in range(46):
        r, a = 380 * math.sqrt(rnd.random()), rnd.uniform(0, 2 * math.pi)
        l = rnd.choice((60, 90, 120, 200))
        p = Body().box(rnd.choice(("brick", "brickdark", "brickpale", "mortar")), (0, 0, 0), (l, rnd.uniform(50, 100), rnd.uniform(22, 40)), 4)
        b.put(p, at=(1.15 * r * math.cos(a), r * math.sin(a), rnd.uniform(9, 18)), turns=(("x", rnd.uniform(-14, 14)), ("y", rnd.uniform(-10, 10)), ("z", rnd.uniform(0, 180))))
    for k in range(5):
        a = rnd.uniform(0, 3)
        b.pipe("rust", [(-200 * math.cos(a), 90 * k - 180, 16), (0, 90 * k - 170, 34), (200 * math.cos(a), 90 * k - 200 + 60 * math.sin(a), 14)], 6, 6)
    b = out["stub"] = Body()                               # a cut bar, out along z
    b.rod("rust", (0, 0, 0), (0, 0, 30), 6, 8)
    for k in range(4): b.tube("rust", (0, 0, 4 + 7 * k), (0, 0, 6 + 7 * k), 7.2, 5.8, 8)
    b.rod("steel", (0, 0, 30), (0, 0, 30.6), 5.6, 8)
    b = out["locker"] = Body()                             # 380 x 300 x 1050, from the middle of its foot
    b.box("olive", (0, 0, 535), (380, 300, 1010), 5)
    b.box("dark", (0, 0, 15), (360, 280, 30))
    b.box("olive", (0, 152, 540), (360, 8, 980), 3)
    for k in range(4):
        b.box("black", (0, 156.6, 880 - 16 * k), (150, .8, 7))
        b.box("black", (0, 156.6, 180 - 16 * k), (150, .8, 7))
    b.box("steel", (140, 162, 560), (18, 14, 60), 3)
    b.box("white", (-60, 156.6, 720), (90, .8, 44))
    for z in (200, 540, 880): b.rod("steel", (-184, 150, z - 24), (-184, 150, z + 24), 6, 10)
    save("brickwork", out)


@part
def wallcut():
    """What is left of 400 mm of a block of concrete that went to pieces, 780 wide, from the middle of the floor under it: high at the
    sides, low in the middle where one goes through. The big lumps are solids of the level (WorldCuts.Litter)."""
    b = Body()
    rnd = random.Random(5)
    def piece(x, y, l, high, lean):
        p = Body().box(rnd.choice(("concrete", "concrete", "mortar", "grey")), (0, 0, 0), (l, rnd.uniform(0.55, 0.95) * l, rnd.uniform(0.35, 0.7) * l), l * .12)
        b.put(p, at=(x, y, high), turns=(("x", rnd.uniform(-lean, lean)), ("y", rnd.uniform(-lean, lean)), ("z", rnd.uniform(0, 180))))
    for k in range(64):                                    # against the sides
        s, u = rnd.choice((1, -1)), rnd.random()
        l = rnd.choice((34, 46, 60, 80, 105)) * (1 - .4 * u)
        piece(s * (365 - 165 * u), rnd.uniform(-200, 200), l, (1 - u) * rnd.uniform(5, 70) + l * .16, 38)
    for k in range(46):                                    # crumbs in the way
        l = rnd.choice((14, 20, 26, 36, 48))
        piece(rnd.uniform(-230, 230), rnd.uniform(-200, 200), l, l * .17, 20)
    for k in range(5):
        x, y = rnd.uniform(-330, 180), rnd.uniform(-150, 150)
        b.pipe("rust", [(x, y, 14), (x + 70, y + 12, rnd.uniform(24, 60)), (x + 150, y - 25, 12)], 5, 6)
    save("wallcut", {"rubble": b})


@part
def wallscan():
    """The wall scanner: a flat antenna box with a wheel, the front along -y as with every small part."""
    b = Body()
    b.box("yellow", (0, 2, 10), (28, 12, 16), 2)
    b.box("black", (0, -5, 10), (30, 4, 18), 1)
    for k in range(4): b.box("copper", (-9 + 6 * k, -7.2, 10), (3.4, .6, 12))
    b.rod("rubber", (14, -2, 5), (17, -2, 5), 5, 14, .6)
    b.box("dark", (0, 7, 19), (16, 6, 3), .6)
    b.pipe("black", [(6, 8, 12), (7, 13, 9), (4, 14, 2)], 1.2, 6)
    save("wallscan", {"wallscan": b})


@part
def riser():
    """A frame that lifts the saw off a low deck, so that it gets to the top of what it cuts: its top at the origin, 130 high."""
    b = Body()
    b.box("dark", (0, 0, -127), (118, 104, 6), 1)
    b.box("dark", (0, 0, -3), (112, 98, 6), 1)
    for x in (-46, 46):
        for y in (-40, 40):
            b.box("greydark", (x, y, -65), (11, 11, 118), 1)
            b.bolt((x * .72, y, -124), (0, 0, 1), 5, "steel", washer=False)
    for y in (-40, 40):
        b.rod("alu", (-42, y, -118), (42, y, -12), 3.4, 10)
        b.rod("alu", (42, y, -118), (-42, y, -12), 3.4, 10)
    b.box("hazard", (52.5, 0, -14), (2, 80, 12), .5)
    b.pipe("black", [(-20, 12, -124), (-24, 16, -80), (-12, 10, -40), (-16, 8, -6)], 4, 8)
    save("riser", {"riser": b})



def wound(b, mat, half, core, full, thread, n=24):
    """What is wound on a spool with its axle along x: a turn of thread beside the other."""
    turns = max(2, round(2 * half / thread))
    step, p = 2 * half / turns, [(0, core)]
    for k in range(turns): p += [(k * step + .12 * step, full - .45 * step), (k * step + .5 * step, full), (k * step + .88 * step, full - .45 * step)]
    b.turned(mat, (-half, 0, 0), (1, 0, 0), p + [(2 * half, core)], n)
    return b


@part
def fibre():
    """The spool of fibre, 50 wide, 70 long and high: an open reel in a bent frame, the front along -y, the thread runs out behind."""
    b, r = Body(), Body()
    wound(r, "fibre", 14, 11, 25, 2.6, 28)
    for s in (-1, 1):
        r.turned("black", (s * 14.2, 0, 0), (s, 0, 0), [(0, 8), (0, 31), (.8, 32), (1.8, 32), (2.4, 31), (2.4, 8)], 28)
        for k in range(5): r.rod("dark", (s * 17.2, 17 * math.cos(1.257 * k), 17 * math.sin(1.257 * k)), (s * 16.4, 17 * math.cos(1.257 * k), 17 * math.sin(1.257 * k)), 5.2, 12)
    r.rod("steel", (-23, 0, 0), (23, 0, 0), 3, 12, .6)
    b.put(r, (0, 0, 37.5))
    b.box("alu", (0, 0, 1.5), (44, 62, 3), .8)
    for s in (-1, 1):
        b.slab("alu", [(-9, 0), (9, 0), (5, 42), (-5, 42)], (s * 21, 0, 0), (0, 1, 0), (0, 0, 1), (1, 0, 0), 1.8)
        b.bolt((s * 22.6, 0, 37.5), (s, 0, 0), 2.8, "steel", washer=False)
        b.bolt((s * 15, -25, 3), (0, 0, 1), 3, "steel", washer=False)
    # the brake, and the eye it runs out through
    b.box("red", (0, -30, 9), (12, 5, 12), 1)
    b.rod("steel", (0, 30, 3), (0, 30, 12), 1.4, 8)
    b.turned("steel", (0, 28.8, 15), (0, 1, 0), [(0, 2), (0, 4), (2.4, 4), (2.4, 2), (0, 2)], 14)
    b.pipe("fibre", [(3, 21, 24), (1, 27, 17), (0, 31, 15), (0, 34.5, 8)], .8, 6)
    b.box("white", (0, 4.5, 71 - 3), (18, 8, .8))
    save("fibre", {"fibre": b})


@part
def cable():
    """The spool of power cable, 100 wide, 140 long and high: thick orange cable with a light in it each metre, in a tube frame."""
    b, r = Body(), Body()
    wound(r, "cable", 29, 24, 49, 8.5, 28)
    for k, (x, a) in enumerate([(-20, .4), (-4, 2.3), (12, 4.1), (21, 5.6), (-12, 5.2)]):
        r.rod("lamp_orange", (x - 2.6, 47 * math.cos(a), 47 * math.sin(a)), (x + 2.6, 47 * math.cos(a), 47 * math.sin(a)), 3.2, 8)
    for s in (-1, 1):
        r.turned("greydark", (s * 29.5, 0, 0), (s, 0, 0), [(0, 14), (0, 57), (1.4, 59), (3.4, 59), (4.2, 57), (4.2, 14)], 30)
        for k in range(6):
            a = math.pi * k / 3
            r.rod("black", (s * 32, 36 * math.cos(a), 36 * math.sin(a)), (s * 34.4, 36 * math.cos(a), 36 * math.sin(a)), 9.5, 14)
        r.turned("steel", (s * 33, 0, 0), (s, 0, 0), [(0, 15), (3, 15), (4, 13), (4, 5)], 18)
    r.rod("steel", (-44, 0, 0), (44, 0, 0), 5, 14, 1)
    b.put(r, (0, 0, 70))
    for s in (-1, 1):
        x = s * 44
        b.pipe("hazard", [(x, -56, 5), (x, 56, 5), (x, 63, 12), (x, 40, 120), (x, 30, 134), (x, -30, 134), (x, -40, 120), (x, -63, 12), (x, -56, 5)], 4.2, 10, 4)
        b.box("dark", (x, 0, 66), (7, 14, 22), 1.5)
        b.rod("hazard", (x, 0, 9), (x, 0, 58), 3.4, 10)
    for y, z in ((-57, 6), (57, 6), (29, 134.5), (-29, 134.5)): b.rod("hazard", (-44, y, z), (44, y, z), 4, 10)
    # the crank, the plug in its clip and the rollers the cable runs out between
    b.rod("steel", (44, 0, 70), (47.5, 0, 70), 6, 12)
    b.box("steel", (48, 0, 58), (3, 8, 30), .8)
    b.rod("black", (40, 0, 46), (49.5, 0, 46), 4.5, 12, .8)
    b.rod("blue", (-16, -62, 24), (16, -62, 24), 7.5, 16, 1)
    b.rod("black", (16, -62, 24), (24, -62, 24), 5.5, 14, 1)
    b.pipe("cable", [(24, -62, 24), (33, -60, 28), (30, -48, 44), (24, -40, 50)], 3.4, 8)
    for z in (12, 22): b.rod("steel", (-14, 63, z), (14, 63, z), 3.4, 12)
    b.pipe("cable", [(8, 42, 46), (4, 54, 26), (0, 62, 17), (0, 68, 6)], 3.4, 8)
    b.box("lamp_amber", (-30, -29, 139), (8, 5, 2), .5)
    save("cable", {"cable": b})


if __name__ == "__main__":
    for n, fn in PARTS.items():
        if len(sys.argv) < 2 or n in sys.argv[1:]: fn()
