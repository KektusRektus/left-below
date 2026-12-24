"""A part exported from CAD as .obj (millimetres, z up) into the plain triangles the simulated camera looks at:

    python tools/models/obj_to_look.py assets-src/LIDAR.obj sim/Looks/lidar.look

A number at the end scales it (10: a file drawn in centimetres).

Lines: "b name" a body, "m name" the material from here on, then one triangle a line (9 numbers in mm).
"""
import sys

source, target = sys.argv[1:3]
scale = float(sys.argv[3]) if len(sys.argv) > 3 else 1.0
v, out, n = [], [], 0
for line in open(source, encoding="utf8"):
    p = line.split()
    if not p:
        continue
    if p[0] == "v":
        v.append(" ".join(f"{scale * float(x):.2f}".rstrip("0").rstrip(".") for x in p[1:4]))
    elif p[0] == "g":
        out.append("b " + " ".join(p[1:]))
    elif p[0] == "usemtl":
        out.append("m " + " ".join(p[1:]))
    elif p[0] == "f":
        i = [int(x.split("/")[0]) - 1 for x in p[1:]]
        for k in range(1, len(i) - 1):
            out.append(" ".join((v[i[0]], v[i[k]], v[i[k + 1]])))
            n += 1
open(target, "w", encoding="utf8", newline="\n").write("\n".join(out) + "\n")
print(f"{n} triangles")
