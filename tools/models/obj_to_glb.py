"""A part exported from CAD as .obj (millimetres, z up) into a .glb for the game (metres), with Blender in the background:

    blender --background --python tools/models/obj_to_glb.py -- assets-src/props/relay.obj game/assets/models/props/relay.glb

A number at the end scales it (0.3: the relay is drawn at 100 mm and is 30 mm in the game).
Every body (group) in the file stays an object of its own. The origin stays where it was in the CAD file, unless a part
turns about another point: head=0,0,36 puts the origin of the body "head" there [mm].
"""
import sys

import bpy
from mathutils import Matrix, Vector

given = sys.argv[sys.argv.index("--") + 1:]
source, target = given[:2]
scale = next((float(a) for a in given[2:] if "=" not in a), 1.0)
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.wm.obj_import(filepath=source, global_scale=0.001 * scale, forward_axis='Y', up_axis='Z', use_split_groups=True)
parts = [o for o in bpy.context.scene.objects if o.type == 'MESH']
for o in parts:
    o.select_set(True)
bpy.context.view_layer.objects.active = parts[0]
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
for word in given[2:]:
    if '=' not in word:
        continue
    name, at = word.split('=')
    o = next(o for o in parts if o.name == name)
    pivot = Vector([float(v) * 0.001 * scale for v in at.split(',')])
    o.data.transform(Matrix.Translation(-pivot))
    o.location = pivot
bpy.context.view_layer.update()
for o in parts:
    box = [o.matrix_world @ Vector(c) for c in o.bound_box]
    low, high = [[f(c[i] for c in box) for i in range(3)] for f in (min, max)]
    o.data.calc_loop_triangles()
    print(f"PART {o.name}: {len(o.data.loop_triangles)} triangles, from {[round(v, 4) for v in low]} to {[round(v, 4) for v in high]} m")
bpy.ops.export_scene.gltf(filepath=target, export_format='GLB')
