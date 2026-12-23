"""Called by Trellis Studio: blender -b --factory-startup -P blender_bridge.py -- job.json

mode "convert": any model Blender can read -> GLB
mode "export":  LOD GLBs -> FBX (one per LOD, or one file with _LOD0.._LODn for Unity) or GLB
"""
import json, os, sys

import bpy
from mathutils import Matrix

job = json.load(open(sys.argv[sys.argv.index("--") + 1], encoding="utf-8"))


def clear():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def load(path):
    before = set(bpy.data.objects)
    ext = os.path.splitext(path)[1].lower()
    if ext in (".glb", ".gltf"):
        bpy.ops.import_scene.gltf(filepath=path)
    elif ext == ".fbx":
        bpy.ops.import_scene.fbx(filepath=path)
    elif ext == ".obj":
        bpy.ops.wm.obj_import(filepath=path)
    elif ext == ".stl":
        bpy.ops.wm.stl_import(filepath=path)
    elif ext == ".ply":
        bpy.ops.wm.ply_import(filepath=path)
    elif ext == ".blend":
        with bpy.data.libraries.load(path) as (src, dst):
            dst.objects = src.objects
        for o in dst.objects:
            if o and o.type == "MESH":
                bpy.context.scene.collection.objects.link(o)
    else:
        sys.exit(f"Format {ext} wird nicht unterstuetzt (moeglich: glb, gltf, fbx, obj, stl, ply, blend).")
    meshes = [o for o in bpy.data.objects if o not in before and o.type == "MESH" and o.name in bpy.context.scene.objects]
    if not meshes:
        sys.exit("In der Datei ist kein Netz enthalten.")
    return meshes


def join(objects, name):
    """One object with its transform applied."""
    for o in bpy.context.scene.objects:
        o.select_set(o in objects)
    bpy.context.view_layer.objects.active = objects[0]
    if len(objects) > 1:
        bpy.ops.object.join()
    o = bpy.context.view_layer.objects.active
    world = o.matrix_world.copy()
    o.parent = None
    o.matrix_world = Matrix.Identity(4)
    o.data.transform(world)
    o.name = o.data.name = name
    return o


def write(path, objects, z_up):
    for o in bpy.context.scene.objects:
        o.select_set(o in objects)
    if path.endswith(".glb"):
        bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", use_selection=True)
    else:
        axes = dict(axis_forward="Y", axis_up="Z") if z_up else dict(axis_forward="-Z", axis_up="Y")
        bpy.ops.export_scene.fbx(filepath=path, use_selection=True, object_types={"MESH"}, path_mode="COPY", embed_textures=True,
                                 apply_scale_options="FBX_SCALE_UNITS", mesh_smooth_type="FACE", bake_space_transform=not z_up, **axes)


if job["mode"] == "convert":
    clear()
    load(job["input"])
    bpy.ops.export_scene.gltf(filepath=job["output"], export_format="GLB", export_apply=True)
else:
    m = job["matrix"]
    app = Matrix([m[0:4], m[4:8], m[8:12], m[12:16]]).transposed()   # row vectors -> column vectors, glTF axes (Y up)
    to_blender = Matrix(((1, 0, 0, 0), (0, 0, -1, 0), (0, 1, 0, 0), (0, 0, 0, 1)))
    transform = to_blender @ app @ to_blender.inverted()             # the importer already turned the model to Z up
    clear()
    unity, all_lods = job["format"] == "fbx-unity", []
    for i, lod in enumerate(job["lods"]):
        if not unity:
            clear()
        o = join(load(lod["file"]), f"{job['name']}_LOD{i}" if unity else f"{job['name']}_{lod['lod']}")
        o.data.transform(transform)
        o.data.update()
        all_lods.append(o)
        if not unity:
            write(os.path.join(job["folder"], f"{job['name']}_{lod['lod']}.{'glb' if job['format'] == 'glb' else 'fbx'}"), [o], job["zUp"])
    if unity:
        write(os.path.join(job["folder"], job["name"] + ".fbx"), all_lods, False)
print("BRIDGE_OK")
