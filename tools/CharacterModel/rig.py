"""Find the joints of a T-pose, build a skeleton with the UE mannequin's bone names, and bind the mesh.

Landmarks are pixels in views/front.png. Side joints are given once, on the character's left arm and leg
(the right half of the picture), and mirrored around "center".
"""
import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

import shape

SIDED = ["shoulder", "elbow", "wrist", "hand_tip", "hip", "knee", "ankle"]
MIDDLE = ["pelvis", "chest", "neck", "head", "head_top"]
BONES = [
    # name, parent, from, to
    ("pelvis", "root", "pelvis", "spine_01"),
    ("neck_01", "spine_05", "neck", "head"),
    ("head", "neck_01", "head", "head_top"),
    ("clavicle", "spine_05", "clavicle", "shoulder"),
    ("upperarm", "clavicle", "shoulder", "elbow"),
    ("lowerarm", "upperarm", "elbow", "wrist"),
    ("hand", "lowerarm", "wrist", "hand_tip"),
    ("thigh", "pelvis", "hip", "knee"),
    ("calf", "thigh", "knee", "ankle"),
    ("foot", "calf", "ankle", "ball"),
    ("ball", "foot", "ball", "toe"),
]


def run_through(line, at):
    """The filled run of a row or column that contains (or lies nearest to) an index."""
    edges = np.flatnonzero(np.diff(np.concatenate([[0], line.astype(np.int8), [0]]))).reshape(-1, 2)
    if not len(edges):
        return None
    away = np.maximum(np.maximum(edges[:, 0] - at, at - edges[:, 1] + 1), 0)
    return edges[away.argmin()]


def find_landmarks(front):
    """Guess from the front silhouette. Returns pixels and the guesses that need a look."""
    mask = front[..., 3] >= 0.5
    height, width = mask.shape
    center = width / 2
    doubts = []
    half = width / 2
    outer = [run_through(mask[:, int(center + half * t)], height * 0.3) for t in np.linspace(0.6, 0.85, 9)]
    outer = [run for run in outer if run is not None]
    thick = float(np.median([run[1] - run[0] for run in outer]))
    arm = float(np.median([(run[0] + run[1]) / 2 for run in outer]))
    if width < height * 0.6 or thick > height * 0.2:
        doubts.append("腕を横に広げた姿勢に見えない。肩、ひじ、手首を絵で決める。")
    armpit = center + half * 0.3
    for x in range(int(center + half * 0.8), int(center), -1):
        run = run_through(mask[:, x], arm)
        if run[1] - run[0] > thick * 1.9:
            armpit = x
            break
    else:
        doubts.append("腕と胴の境が分からない。肩を絵で決める。")
    tip = float(width - 1)
    shoulder = max(center + (armpit - center) * 0.88, center + height * 0.03)
    wrist = tip - (tip - shoulder) * 0.25
    elbow = shoulder + (wrist - shoulder) * 0.52

    column = mask[:, int(center)]
    filled = np.flatnonzero(column)
    crotch = int(filled.max())
    if not height * 0.4 < crotch < height * 0.93:
        crotch = int(height * 0.55)
        doubts.append("脚の分かれ目が見えない。股と膝を絵で決める。")
    leg = run_through(mask[min(crotch + int((height - crotch) * 0.25), height - 1)], center + half * 0.15)
    leg_x = (leg[0] + leg[1]) / 2
    if leg_x <= center + 2:
        leg_x = center + height * 0.05
        doubts.append("左脚の位置が分からない。股、膝、足首を絵で決める。")
    ankle = height - max((height - crotch) * 0.1, height * 0.025)
    low_leg = run_through(mask[int(ankle)], leg_x)
    ankle_x = (low_leg[0] + low_leg[1]) / 2 if low_leg[0] > center else leg_x
    hip = crotch - (height - crotch) * 0.06
    pelvis = crotch - (height - crotch) * 0.14

    top = int(np.flatnonzero(column).min())
    widths = []
    for y in range(top, int(arm)):
        run = run_through(mask[y], center)
        widths.append(run[1] - run[0])
    widths = np.array(widths, float)
    neck = None
    if len(widths) > 20:
        # The neck is the row that is narrowest compared with both the head above and the shoulders below.
        above = np.maximum.accumulate(widths)
        below = np.maximum.accumulate(widths[::-1])[::-1]
        ratio = widths / np.minimum(above, below)
        narrow = int(ratio.argmin())
        if ratio[narrow] < 0.8 and narrow > len(widths) * 0.3:
            neck = float(top + narrow)
    if neck is None:
        neck = arm - (arm - top) * 0.15
        doubts.append("首のくびれが見えない。首と頭の境を絵で決める。")
    base = neck + (arm - neck) * 0.45
    marks = {
        "center": center, "pelvis": pelvis, "chest": arm + (pelvis - arm) * 0.1,
        "neck": base, "head": neck - (neck - top) * 0.04, "head_top": float(top),
        "shoulder": [shoulder, arm], "elbow": [elbow, arm], "wrist": [wrist, arm], "hand_tip": [tip, arm],
        "hip": [leg_x, hip], "knee": [(leg_x + ankle_x) / 2, (hip + ankle) / 2], "ankle": [ankle_x, ankle],
    }
    return {name: np.round(value, 1).tolist() for name, value in marks.items()}, doubts


def joints(obj, view, marks):
    """Landmarks to model space. The depth is the middle of the body at that place."""
    points = shape.vertices(obj)
    corners, _ = shape.triangles(obj)
    tree = BVHTree.FromPolygons(points.tolist(), corners.tolist())
    height, width = view.image.shape[:2]
    middle = view.low + marks["center"] / width * view.size
    front, back = points[:, 1].min() - 1, points[:, 1].max() + 1
    outside = []

    def place(name, x, y):
        x = view.low + x / width * view.size
        z = view.bottom + (1 - y / height) * view.tall
        near = tree.ray_cast(Vector((x, front, z)), Vector((0, 1, 0)))[0]
        far = tree.ray_cast(Vector((x, back, z)), Vector((0, -1, 0)))[0]
        if near is None or far is None:
            hit = tree.find_nearest(Vector((x, 0, z)))[0]
            if (Vector((x, 0, z)) - hit).to_2d().length + abs(z - hit.z) > view.tall * 0.02:
                outside.append(name)
            return Vector((x, hit.y, z))
        return Vector((x, (near.y + far.y) / 2, z))

    found = {name: place(name, marks["center"], marks[name]) for name in MIDDLE}
    for name in SIDED:
        found[name] = place(name, *marks[name])
    # Trunk joints share one depth line, so that bumps on the chest do not bend the spine.
    spine = np.linspace(found["pelvis"], found["neck"], 7)
    for index in range(5):
        found[f"spine_0{index + 1}"] = Vector(spine[index + 1])
    found["clavicle"] = Vector(spine[5]).lerp(found["shoulder"], 0.15)
    arm = (found["shoulder"], found["elbow"], found["wrist"], found["hand_tip"])
    depth = float(np.median([point.y for point in arm]))
    for point in arm:
        point.y = depth
    for name in ("head", "head_top"):
        found[name].y = found["neck"].y
    # A slight bend tells every solver which way elbows and knees fold.
    found["elbow"].y += view.tall * 0.004
    found["knee"].y -= view.tall * 0.004
    foot = points[(points[:, 2] < found["ankle"].z) & ((points[:, 0] - middle) * (found["ankle"].x - middle) > 0)]
    toe = float(foot[:, 1].min()) if len(foot) else found["ankle"].y - view.tall * 0.08
    sole = view.bottom + view.tall * 0.012
    ankle = found["ankle"]
    found["ball"] = Vector((ankle.x, ankle.y + (toe - ankle.y) * 0.65, sole))
    found["toe"] = Vector((ankle.x, toe, sole))
    return found, middle, outside


def skeleton(name, found, middle, extra):
    data = bpy.data.armatures.new(name + "_Skeleton")
    rig = bpy.data.objects.new(name + "_Rig", data)
    bpy.context.scene.collection.objects.link(rig)
    shape.activate(rig)
    bpy.ops.object.mode_set(mode="EDIT")

    def add(label, parent, start, end, roll):
        bone = data.edit_bones.new(label)
        bone.head, bone.tail = start, end
        if bone.length < 1e-4:
            bone.tail = bone.head + Vector((0, 0, 0.01))
        bone.align_roll(roll)
        if parent:
            if parent not in data.edit_bones:
                raise ValueError(f"骨 {label} の親 {parent} がありません。")
            bone.parent = data.edit_bones[parent]
        return bone

    ahead, up = Vector((0, -1, 0)), Vector((0, 0, 1))
    tall = found["head_top"].z
    add("root", None, Vector((0, 0, 0)), Vector((0, 0, tall * 0.06)), ahead).use_deform = False
    add("pelvis", "root", found["pelvis"], found["spine_01"], ahead)
    for index in range(1, 6):
        after = found[f"spine_0{index + 1}"] if index < 5 else found["neck"]
        add(f"spine_0{index}", f"spine_0{index - 1}" if index > 1 else "pelvis", found[f"spine_0{index}"], after, ahead)
    sided = {"clavicle", "upperarm", "lowerarm", "hand", "thigh", "calf", "foot", "ball"}
    for label, parent, start, end in BONES[1:]:
        if label not in sided:
            add(label, parent, found[start], found[end], ahead)
            continue
        roll = up if label in {"foot", "ball", "clavicle", "upperarm", "lowerarm", "hand"} else ahead
        for suffix, mirror in (("_l", 1), ("_r", -1)):
            def reflect(point):
                return Vector((middle + (point.x - middle) * mirror, point.y, point.z))
            add(label + suffix, parent + suffix if parent in sided else parent,
                reflect(found[start]), reflect(found[end]), roll)
    for item in extra:
        add(item["name"], item["parent"], Vector(item["head"]), Vector(item["tail"]), ahead)
    bpy.ops.object.mode_set(mode="OBJECT")
    return rig


def nearest_bones(points, rig, soft):
    """Weights from the distance to each bone. Used where the heat method finds no answer."""
    bones = [bone for bone in rig.data.bones if bone.use_deform]
    distance = np.empty((len(points), len(bones)))
    for index, bone in enumerate(bones):
        start, end = np.array(bone.head_local), np.array(bone.tail_local)
        along = np.clip(((points - start) @ (end - start)) / max(((end - start) ** 2).sum(), 1e-12), 0, 1)
        distance[:, index] = np.linalg.norm(points - start - along[:, None] * (end - start), axis=1)
    weights = 1 / np.maximum(distance - distance.min(axis=1, keepdims=True) + soft, 1e-6) ** 4
    return [bone.name for bone in bones], weights / weights.sum(axis=1, keepdims=True)


def bind(obj, rig, height):
    """Returns how many vertices the heat method left without a weight."""
    obj.vertex_groups.clear()
    shape.activate(obj)
    rig.select_set(True)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.parent_set(type="ARMATURE_AUTO")
    names = {group.index: group.name for group in obj.vertex_groups}
    deform = {bone.name for bone in rig.data.bones if bone.use_deform}
    empty = [vertex.index for vertex in obj.data.vertices
             if sum(item.weight for item in vertex.groups if names[item.group] in deform) < 1e-4]
    if empty:
        labels, weights = nearest_bones(shape.vertices(obj)[empty], rig, height * 0.02)
        for label in labels:
            if label not in obj.vertex_groups:
                obj.vertex_groups.new(name=label)
        for index, row in zip(empty, weights):
            for label, weight in zip(labels, row):
                if weight > 0.01:
                    obj.vertex_groups[label].add([index], float(weight), "REPLACE")
    shape.activate(obj)
    bpy.ops.object.vertex_group_limit_total(group_select_mode="ALL", limit=4)
    bpy.ops.object.vertex_group_normalize_all(group_select_mode="ALL", lock_active=False)
    return len(empty)


def aim(rig, directions):
    """Turn bones so that they point along model-space directions, parents first."""
    for bone in rig.data.bones:
        if bone.name not in directions:
            continue
        pose = rig.pose.bones[bone.name]
        bpy.context.view_layer.update()
        current = (pose.tail - pose.head).normalized()
        turn = current.rotation_difference(directions[bone.name]).to_matrix().to_4x4()
        head = Matrix.Translation(pose.head)
        pose.matrix = head @ turn @ head.inverted() @ pose.matrix
    bpy.context.view_layer.update()


def clear_pose(rig):
    for pose in rig.pose.bones:
        pose.matrix_basis = Matrix.Identity(4)
    bpy.context.view_layer.update()


LIMBS = {"upperarm": "lowerarm", "lowerarm": "hand", "thigh": "calf", "calf": "foot"}


def reference_directions(path):
    """Limb directions at rest of another model that uses the same bone names."""
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=str(path))
    added = [obj for obj in bpy.data.objects if obj not in before]
    try:
        bpy.context.view_layer.update()
        source = max((obj for obj in added if obj.type == "ARMATURE"), key=lambda obj: len(obj.data.bones), default=None)
        if source is None:
            raise ValueError(f"骨がありません: {path}")
        heads = {bone.name: source.matrix_world @ bone.head_local for bone in source.data.bones}
        found = {}
        for suffix in ("_l", "_r"):
            for bone, child in LIMBS.items():
                if bone + suffix in heads and child + suffix in heads:
                    found[bone + suffix] = (heads[child + suffix] - heads[bone + suffix]).normalized()
            # Keep the hand in line with the forearm.
            if "lowerarm" + suffix in found:
                found["hand" + suffix] = found["lowerarm" + suffix]
        if "upperarm_l" not in found:
            raise ValueError(f"upperarm_l、lowerarm_l がありません: {path}")
        return found
    finally:
        for obj in added:
            bpy.data.objects.remove(obj, do_unlink=True)


def rest_like(obj, rig, directions):
    """Make another pose the rest pose, for the mesh and the skeleton together."""
    aim(rig, directions)
    modifier = next(item for item in obj.modifiers if item.type == "ARMATURE")
    shape.activate(obj)
    bpy.ops.object.modifier_apply(modifier=modifier.name)
    shape.activate(rig)
    bpy.ops.object.mode_set(mode="POSE")
    bpy.ops.pose.armature_apply(selected=False)
    bpy.ops.object.mode_set(mode="OBJECT")
    modifier = obj.modifiers.new("Armature", "ARMATURE")
    modifier.object = rig
