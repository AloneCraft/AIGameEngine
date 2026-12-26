"""Draw a small character, build it, and check that broken input is reported.

blender --background --factory-startup --python-exit-code 1 --python selftest.py -- [CASE ...]
"""
import json
import sys
import tempfile
from argparse import Namespace
from pathlib import Path

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))

import bpy
import numpy as np
from mathutils import Vector

import character
import pixels

INK, SKIN, SHIRT, TROUSERS, SHOE = (0.1, 0.08, 0.1), (1, 1, 1), (0.2, 0.4, 0.8), (0.3, 0.3, 0.35), (0.8, 0.2, 0.2)


def figure(view):
    """A white-skinned figure on white paper: only the outline separates them."""
    picture = np.ones((560, 520, 3), np.float32)
    rows, columns = np.mgrid[0:560, 0:520]
    x, z = columns - 260, 530 - rows

    def capsule(ax, az, bx, bz, radius, color):
        along = np.clip(((x - ax) * (bx - ax) + (z - az) * (bz - az)) / max((bx - ax) ** 2 + (bz - az) ** 2, 1), 0, 1)
        away = np.hypot(x - ax - along * (bx - ax), z - az - along * (bz - az))
        picture[away <= radius] = INK
        picture[away <= radius - 3] = color

    if view == "side":
        capsule(0, 30, 0, 250, 24, TROUSERS)
        capsule(-45, 16, 8, 16, 16, SHOE)
        capsule(0, 250, 0, 345, 40, SHIRT)
        capsule(0, 345, 0, 420, 14, SKIN)
        capsule(0, 445, 0, 450, 50, SKIN)
        capsule(0, 350, 0, 350, 17, SKIN)
    else:
        for side in (-1, 1):
            capsule(side * 36, 30, side * 36, 250, 24, TROUSERS)
            capsule(side * 36, 16, side * 38, 16, 16, SHOE)
            capsule(side * 60, 350, side * 180, 350, 19, SHIRT)
            capsule(side * 195, 350, side * 225, 350, 17, SKIN)
        for across in (-26, 0, 26):
            capsule(across, 250, across, 345, 40, SHIRT)
        picture[(abs(x) < 50) & (z > 225) & (z < 370)] = SHIRT
        capsule(0, 380, 0, 420, 14, SKIN)
        capsule(0, 445, 0, 450, 50, SKIN)
        if view == "front":
            for side in (-1, 1):
                capsule(side * 18, 450, side * 18, 455, 6, INK)
    return picture


def prepare(folder, **settings):
    source = folder / "三面図.png"
    pixels.save(source, np.concatenate([figure(view) for view in ("front", "side", "back")], axis=1))
    noted = character.make_sheet(Namespace(source=str(source), work=str(folder / "w"), name="試験", height=1.5,
                                           order="front,side,back", tolerance=0.06, replace=True))
    change(folder, **{"triangles": 6000, "texture_size": 512} | settings)
    return noted


def change(folder, **settings):
    path = folder / "w" / "character.json"
    path.write_text(json.dumps(json.loads(path.read_text(encoding="utf-8")) | settings), encoding="utf-8")


def make(folder):
    return character.build(Namespace(work=str(folder / "w")))


def expect(good, message):
    if not good:
        raise AssertionError(message)


def read_result(folder):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=str(folder / "w/out/試験.glb"))
    bpy.context.view_layer.update()
    rig = next(obj for obj in bpy.data.objects if obj.type == "ARMATURE")
    body = next(obj for obj in bpy.data.objects if obj.type == "MESH" and obj.vertex_groups)
    points = np.array([body.matrix_world @ vertex.co for vertex in body.data.vertices])
    return {bone.name: rig.matrix_world @ bone.head_local for bone in rig.data.bones}, points


def reference(path):
    """A skeleton standing with its arms down by 45 degrees."""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    data = bpy.data.armatures.new("Reference")
    rig = bpy.data.objects.new("Reference", data)
    bpy.context.scene.collection.objects.link(rig)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode="EDIT")
    for suffix, side in (("_l", 1), ("_r", -1)):
        parent = None
        for index, name in enumerate(("upperarm", "lowerarm", "hand")):
            bone = data.edit_bones.new(name + suffix)
            bone.head = (side * (0.2 + index * 0.2), 0, 1.4 - index * 0.2)
            bone.tail = (side * (0.4 + index * 0.2), 0, 1.2 - index * 0.2)
            bone.parent, parent = parent, bone
    bpy.ops.object.mode_set(mode="OBJECT")
    bpy.ops.export_scene.gltf(filepath=str(path), export_format="GLB")


def case_draft(folder):
    noted = prepare(folder)
    expect(noted["横の絵の向き"] == "left" and not noted["確認が必要"], f"切り出しの推定: {noted}")
    report = make(folder)
    expect(not report["直すところ"], f"正しい絵で問題が出た: {report['直すところ']}")
    bones, points = read_result(folder)
    expect(len(bones) == 25, f"骨の数: {len(bones)}")
    expect(abs(np.ptp(points[:, 2]) - 1.5) < 0.01 and abs(points[:, 2].min()) < 0.01, "身長か足元の高さが違う")
    expect(bones["upperarm_l"].x > 0.05 and bones["upperarm_r"].x < -0.05, "左右が逆")
    expect(bones["ball_l"].y < bones["foot_l"].y - 0.02, "前後が逆")
    texture = pixels.load(folder / "w/out/試験_BaseColor.png")[..., :3]
    for color in (SKIN, SHIRT, TROUSERS, SHOE):
        expect((np.abs(texture - color).max(axis=2) < 0.05).mean() > 0.01, f"絵の色がテクスチャにない: {color}")


def outside_mesh(folder, **settings):
    """A dense model from elsewhere, turned by 90 degrees and with floating specks."""
    prepare(folder, retopology="decimate", triangles=20000)
    make(folder)
    bpy.ops.wm.open_mainfile(filepath=str(folder / "w/out/試験.blend"))
    body = bpy.data.objects["試験"]
    data = body.data.copy()
    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    other = bpy.data.objects.new("Other", data)
    bpy.context.scene.collection.objects.link(other)
    other.rotation_euler.z, other.scale = np.pi / 2, (3, 3, 3)
    speck = bpy.data.meshes.new("Speck")
    speck.from_pydata([(0, 0, 9), (0.1, 0, 9), (0, 0.1, 9), (0, 0, 9.1)], [], [(0, 2, 1), (0, 1, 3), (1, 2, 3), (2, 0, 3)])
    if settings.pop("speck", False):
        bpy.context.scene.collection.objects.link(bpy.data.objects.new("Speck", speck))
    bpy.ops.export_scene.gltf(filepath=str(folder / "w/other.glb"), export_format="GLB")
    change(folder, mesh="other.glb", **settings)


def case_other_mesh(folder):
    outside_mesh(folder, speck=True, mesh_turn=-90, rest_from="reference.glb")
    reference(folder / "w/reference.glb")
    report = make(folder)
    expect(not report["直すところ"], f"外から入れた形で問題が出た: {report['直すところ']}")
    bones, points = read_result(folder)
    arm = (bones["lowerarm_l"] - bones["upperarm_l"]).normalized()
    expect(arm.angle(Vector((1, 0, -1))) < 0.02, f"静止姿勢の腕が 45 度でない: {arm}")
    hand = points[points[:, 0] > points[:, 0].max() - 0.03]
    expect(hand[:, 2].mean() < bones["upperarm_l"].z - 0.2, "体の形が静止姿勢についてきていない")


def case_wrong_turn(folder):
    outside_mesh(folder, mesh_turn=0)
    problems = " ".join(make(folder)["直すところ"])
    expect("輪郭" in problems and "幅と高さの比" in problems, f"横を向いた形を見逃した: {problems}")


def case_wrong_joint(folder):
    prepare(folder)
    marks = json.loads((folder / "w/character.json").read_text(encoding="utf-8"))["landmarks"]
    marks["knee"][0] += 200
    change(folder, landmarks=marks)
    problems = " ".join(make(folder)["直すところ"])
    expect("knee" in problems, f"体の外の膝を見逃した: {problems}")


def case_hole(folder):
    prepare(folder)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.mesh.primitive_cube_add()
    cube = bpy.context.object
    cube.data.transform(cube.matrix_world)
    points, faces = [tuple(vertex.co) for vertex in cube.data.vertices], [tuple(face.vertices) for face in cube.data.polygons]
    bpy.data.objects.remove(cube)
    data = bpy.data.meshes.new("Open")
    data.from_pydata(points, [], faces[1:])
    bpy.context.scene.collection.objects.link(bpy.data.objects.new("Open", data))
    bpy.ops.export_scene.gltf(filepath=str(folder / "w/open.glb"), export_format="GLB")
    change(folder, mesh="open.glb", retopology="keep")
    problems = " ".join(make(folder)["直すところ"])
    expect("穴" in problems, f"穴を見逃した: {problems}")


def case_wrong_sheet(folder):
    source = folder / "二体.png"
    pixels.save(source, np.concatenate([figure("front"), figure("side")], axis=1))
    try:
        character.make_sheet(Namespace(source=str(source), work=str(folder / "w"), name="試験", height=1.5,
                                       order="front,side,back", tolerance=0.06, replace=True))
    except ValueError as error:
        expect("2 体" in str(error), str(error))
    else:
        raise AssertionError("足りない絵を見逃した")


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    cases = {name[5:]: value for name, value in globals().items() if name.startswith("case_")}
    chosen = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    for name in chosen or cases:
        with tempfile.TemporaryDirectory() as folder:
            cases[name](Path(folder))
        print(f"合格 {name}", flush=True)


if __name__ == "__main__":
    main()
