"""A small kit for drawing machine parts in Python: chamfered boxes, turned and extruded parts, bent pipes, screws. Millimetres,
z up. One file has several bodies, each a separate object; colours are part of the material's name ("steel#8e9296").

`save` writes the .obj (with its .mtl, for looking at it in a CAD or Blender) and the .look with the plain triangles both the
simulated cameras and the game draw. See make_work.py for the parts and docs/ASSETS.md for how it fits together.
"""
import math
import os

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..")

COLOURS = {
    "steel": "8e9296", "alu": "b7bbbf", "dark": "2b2d30", "black": "151517", "rubber": "1e1e20", "worn": "6a6c66", "olive": "4e5342",
    "hazard": "c08a18", "yellow": "d2a319", "orange": "c4611a", "red": "b01c14", "blue": "2c4f86", "green": "2e6b3c", "gold": "c9a24a",
    "copper": "b5683a", "brass": "b08d48", "white": "d9d8d0", "paper": "e4dcc0", "manila": "c7a86a", "concrete": "a39f96", "mortar": "8b8780",
    "brick": "8c4a36", "brickdark": "743c2c", "brickpale": "a05c42", "rust": "6b3e26", "glass": "22424f", "cream": "cfc7ae", "grey": "7d8288",
    "greydark": "4a4e53", "ink": "2a2a35", "stamp": "7a2a2a", "soot": "1a1512", "bluegrey": "56636e", "lamp_red": "e0301c", "lamp_green": "38c85a", "lamp_amber": "e09a20", "lamp_orange": "ff8a1e", "fibre": "9ad8ff", "cable": "d8661c",
}


def sub(a, b): return tuple(x - y for x, y in zip(a, b))
def add(a, b): return tuple(x + y for x, y in zip(a, b))
def mul(a, k): return tuple(x * k for x in a)
def dot(a, b): return sum(x * y for x, y in zip(a, b))
def cross(a, b): return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])
def norm(a):
    l = math.sqrt(dot(a, a)) or 1.0
    return mul(a, 1 / l)


def frame(axis):
    """Two directions across an axis."""
    w = norm(axis)
    u = norm(cross((0, 0, 1) if abs(w[2]) < .9 else (1, 0, 0), w))
    return u, cross(w, u), w


def rot(p, axis, deg, about=(0, 0, 0)):
    a = math.radians(deg)
    c, s = math.cos(a), math.sin(a)
    x, y, z = sub(p, about)
    if axis == "x": r = (x, c * y - s * z, s * y + c * z)
    elif axis == "y": r = (c * x + s * z, y, -s * x + c * z)
    else: r = (c * x - s * y, s * x + c * y, z)
    return add(r, about)


class Body:
    """Faces of one object: (material, corners)."""

    def __init__(self):
        self.faces = []

    def face(self, mat, *pts):
        self.faces.append((mat, [tuple(map(float, p)) for p in pts]))
        return self

    def put(self, other, at=(0, 0, 0), turns=()):
        """Another body's faces, turned (axis, degrees) one after the other and moved."""
        for m, pts in other.faces:
            for ax, d in turns: pts = [rot(p, ax, d) for p in pts]
            self.faces.append((m, [add(p, at) for p in pts]))
        return self

    def mirrored(self, axis=1):
        b = Body()
        b.faces = [(m, [tuple(-v if i == axis else v for i, v in enumerate(p)) for p in pts]) for m, pts in self.faces]
        return b

    def box(self, mat, c, s, ch=0.0, but=""):
        """Middle, size, chamfer of all edges. but: sides left out ("-y+z")."""
        x, y, z = (v / 2 for v in s)
        ch = min(ch, .49 * min(s))
        def P(a, b, d): return add(c, (a, b, d))
        sides = {"+x": 0, "-x": 0, "+y": 1, "-y": 1, "+z": 2, "-z": 2}
        for k, ax in sides.items():
            if k in but: continue
            g = 1 if k[0] == "+" else -1
            h = [x, y, z]
            i, j = [q for q in range(3) if q != ax]
            pts = []
            for a, b in ((1, 1), (-1, 1), (-1, -1), (1, -1)):
                v = [0, 0, 0]
                v[ax], v[i], v[j] = g * h[ax], a * (h[i] - ch), b * (h[j] - ch)
                pts.append(P(*v))
            self.face(mat, *pts)
        if ch <= 0: return self
        h = (x, y, z)
        for ax in range(3):
            i, j = [q for q in range(3) if q != ax]
            for a in (1, -1):
                for b in (1, -1):
                    pts = []
                    for e, first in ((1, True), (1, False), (-1, False), (-1, True)):
                        v = [0, 0, 0]
                        v[ax] = e * (h[ax] - ch)
                        v[i], v[j] = (a * h[i], b * (h[j] - ch)) if first else (a * (h[i] - ch), b * h[j])
                        pts.append(P(*v))
                    self.face(mat, *pts)
        for a in (1, -1):
            for b in (1, -1):
                for d in (1, -1):
                    self.face(mat, P(a * x, b * (y - ch), d * (z - ch)), P(a * (x - ch), b * y, d * (z - ch)), P(a * (x - ch), b * (y - ch), d * z))
        return self

    def turned(self, mat, at, axis, profile, n=16, start=0.0, mats=None):
        """Turned on a lathe: (along the axis, radius) from one end to the other. mats: a colour for each step."""
        u, v, w = frame(axis)
        rings = []
        for h, r in profile:
            c = add(at, mul(w, h))
            rings.append([c] if r <= 1e-6 else [add(c, add(mul(u, r * math.cos(start + 2 * math.pi * k / n)), mul(v, r * math.sin(start + 2 * math.pi * k / n)))) for k in range(n)])
        for q in range(len(rings) - 1):
            a, b, m = rings[q], rings[q + 1], mats[q] if mats else mat
            for k in range(n):
                l = (k + 1) % n
                if len(a) == 1 and len(b) == 1: continue
                if len(a) == 1: self.face(m, a[0], b[k], b[l])
                elif len(b) == 1: self.face(m, a[k], a[l], b[0])
                else: self.face(m, a[k], a[l], b[l], b[k])
        return self

    def rod(self, mat, a, b, r, n=12, ch=0.0, r2=None):
        d = sub(b, a)
        l = math.sqrt(dot(d, d))
        r2 = r if r2 is None else r2
        p = [(0, 0), (0, r - ch), (ch, r), (l - ch, r2), (l, r2 - ch), (l, 0)] if ch else [(0, 0), (0, r), (l, r2), (l, 0)]
        return self.turned(mat, a, d, p, n)

    def tube(self, mat, a, b, r, inner, n=16):
        l = math.sqrt(dot(sub(b, a), sub(b, a)))
        return self.turned(mat, a, sub(b, a), [(0, inner), (0, r), (l, r), (l, inner), (0, inner)], n)

    def slab(self, mat, poly, at, u, v, w, thick):
        """An outline (convex, or a star seen from its first corner) in the plane of u and v, thick along w."""
        top = [add(at, add(mul(u, x), mul(v, y))) for x, y in poly]
        low = [add(p, mul(w, thick)) for p in top]
        self.face(mat, *top)
        self.face(mat, *low)
        for i in range(len(poly)):
            j = (i + 1) % len(poly)
            self.face(mat, top[i], top[j], low[j], low[i])
        return self

    def pipe(self, mat, pts, r, n=8, smooth=5):
        """A pipe or cable bent through points."""
        if smooth > 1 and len(pts) > 2:
            q = [pts[0]] + list(pts) + [pts[-1]]
            fine = []
            for i in range(1, len(q) - 2):
                a, b, c, d = q[i - 1], q[i], q[i + 1], q[i + 2]
                for k in range(smooth):
                    t = k / smooth
                    fine.append(tuple(.5 * (2 * b[m] + (c[m] - a[m]) * t + (2 * a[m] - 5 * b[m] + 4 * c[m] - d[m]) * t * t + (3 * b[m] - a[m] - 3 * c[m] + d[m]) * t ** 3) for m in range(3)))
            pts = fine + [pts[-1]]
        u, v, _ = frame(sub(pts[1], pts[0]))
        rings = []
        for i, p in enumerate(pts):
            w = norm(sub(pts[min(i + 1, len(pts) - 1)], pts[max(i - 1, 0)]))
            u = norm(sub(u, mul(w, dot(u, w))))
            v = cross(w, u)
            rings.append([add(p, add(mul(u, r * math.cos(2 * math.pi * k / n)), mul(v, r * math.sin(2 * math.pi * k / n)))) for k in range(n)])
        for a, b in zip(rings, rings[1:]):
            for k in range(n): self.face(mat, a[k], a[(k + 1) % n], b[(k + 1) % n], b[k])
        self.face(mat, *rings[0])
        self.face(mat, *rings[-1])
        return self

    # ---- standard parts

    def bolt(self, at, out, d=8.0, mat="steel", washer=True, turn=.3):
        """A hexagon head on its washer."""
        if washer: self.turned(mat, at, out, [(0, d * 1.05), (.16 * d, d * 1.05), (.16 * d, 0)], 12)
        return self.turned(mat, at, out, [(0, .86 * d), (.62 * d, .86 * d), (.74 * d, .7 * d), (.74 * d, 0)], 6, turn)

    def fins(self, mat, c, s, count, along=0, share=.45):
        """Cooling fins filling a box, standing along one of its axes."""
        for i in range(count):
            p, q = list(c), list(s)
            step = s[along] / count
            p[along] = c[along] - s[along] / 2 + (i + .5) * step
            q[along] = step * share
            self.box(mat, p, q)
        return self

    def plate(self, mat, x0, z0, x1, z1, y, thick, holes=(), ch=0.0):
        """A plate across y with rectangular holes: strips between them."""
        xs = sorted({x0, x1, *[h[0] for h in holes], *[h[2] for h in holes]})
        zs = sorted({z0, z1, *[h[1] for h in holes], *[h[3] for h in holes]})
        for i in range(len(xs) - 1):
            for j in range(len(zs) - 1):
                cx, cz = (xs[i] + xs[i + 1]) / 2, (zs[j] + zs[j + 1]) / 2
                if any(h[0] < cx < h[2] and h[1] < cz < h[3] for h in holes): continue
                self.box(mat, (cx, y + thick / 2, cz), (xs[i + 1] - xs[i], thick, zs[j + 1] - zs[j]))
        return self


def name(mat):
    return f"{mat}#{COLOURS[mat]}"


def save(part, bodies, quiet=False):
    """bodies: name -> Body."""
    src = os.path.join(ROOT, "assets-src", "work")
    os.makedirs(src, exist_ok=True)
    f3 = lambda x: f"{x:.2f}".rstrip("0").rstrip(".") if abs(x) >= .005 else "0"
    look, obj, used, base, total = [], [f"mtllib {part}.mtl"], [], 1, 0
    for b, body in bodies.items():
        look.append(f"b {b}")
        obj.append(f"o {b}")
        now, seen = None, {}
        verts, faces = [], []
        for m, pts in sorted(body.faces, key=lambda f: f[0]):
            if m not in used: used.append(m)
            if m != now:
                look.append("m " + name(m))
                faces.append("usemtl " + name(m))
                now = m
            txt = [" ".join(map(f3, p)) for p in pts]
            for k in range(1, len(txt) - 1):
                look.append(" ".join((txt[0], txt[k], txt[k + 1])))
                total += 1
            ids = []
            for t in txt:
                if t not in seen:
                    seen[t] = base + len(verts)
                    verts.append("v " + t)
                ids.append(seen[t])
            faces.append("f " + " ".join(map(str, ids)))
        base += len(verts)
        obj += verts + faces
    with open(os.path.join(ROOT, "sim", "Looks", part + ".look"), "w", encoding="utf8", newline="\n") as f: f.write("\n".join(look) + "\n")
    with open(os.path.join(src, part + ".obj"), "w", encoding="utf8", newline="\n") as f: f.write("\n".join(obj) + "\n")
    with open(os.path.join(src, part + ".mtl"), "w", encoding="utf8", newline="\n") as f:
        for m in used:
            c = COLOURS[m]
            f.write(f"newmtl {name(m)}\nKd " + " ".join(f"{int(c[i:i + 2], 16) / 255:.3f}" for i in (0, 2, 4)) + "\n")
    if not quiet: print(f"{part}: {total} triangles, {len(bodies)} bodies")
