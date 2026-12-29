"""Measure the finished model and take pictures of it."""
import bmesh
import bpy
import numpy as np
from mathutils import Vector

import pixels
import rig as rigging
import shape

POSES = {
    "腕を下ろす": {"upperarm_l": (0.25, 0, -1), "lowerarm_l": (0.15, -0.1, -1), "hand_l": (0.15, -0.1, -1),
               "upperarm_r": (-0.25, 0, -1), "lowerarm_r": (-0.15, -0.1, -1), "hand_r": (-0.15, -0.1, -1)},
    "ひじと膝を曲げる": {"upperarm_l": (1, 0, -0.3), "lowerarm_l": (0.1, -1, 0.1), "hand_l": (0.1, -1, 0.1),
                 "upperarm_r": (-1, 0, -0.3), "lowerarm_r": (-0.1, -1, 0.1), "hand_r": (-0.1, -1, 0.1),
                 "thigh_l": (0.05, -1, -0.4), "calf_l": (0, 0, -1), "foot_l": (0, -1, -0.5),
                 "thigh_r": (-0.05, 0, -1), "calf_r": (0, 0.9, -0.5)},
}


def overlap(view, points, corners):
    """Share of the drawn and modelled silhouettes that agree (intersection over union)."""
    x, y = view.pixel(points)
    height, width = view.image.shape[:2]
    small = 0.5
    faces, _, _ = pixels.raster(np.stack([x, y], axis=1)[corners] * small, int(height * small), int(width * small))
    drawn = view.image[1::2, 1::2, 3][:faces.shape[0], :faces.shape[1]] >= 0.5
    model = (faces >= 0)[:drawn.shape[0], :drawn.shape[1]]
    return float((drawn & model).sum() / max((drawn | model).sum(), 1))


def proportion(view):
    """Width over height, model against drawing. 1 means the same proportions."""
    height, width = view.image.shape[:2]
    return (view.size / view.tall) / (width / height)


def measure_mesh(obj):
    mesh = bmesh.new()
    mesh.from_mesh(obj.data)
    open_edges = sum(edge.is_boundary for edge in mesh.edges)
    crossed = sum(len(edge.link_faces) > 2 for edge in mesh.edges)
    volume = mesh.calc_volume(signed=True)
    remaining, parts = set(mesh.verts), 0
    while remaining:
        parts += 1
        stack = [remaining.pop()]
        while stack:
            for edge in stack.pop().link_edges:
                for vertex in edge.verts:
                    if vertex in remaining:
                        remaining.remove(vertex)
                        stack.append(vertex)
    mesh.free()
    return {"穴のふちの辺": open_edges, "3 面以上が集まる辺": crossed, "離れた部品": parts, "体積": volume}


def measure_weights(obj, rig):
    names = {group.index: group.name for group in obj.vertex_groups}
    deform = {bone.name for bone in rig.data.bones if bone.use_deform}
    lost, most, used = 0, 0, set()
    for vertex in obj.data.vertices:
        held = [item for item in vertex.groups if item.weight > 1e-5 and names[item.group] in deform]
        lost += abs(sum(item.weight for item in held) - 1) > 1e-3
        most = max(most, len(held))
        used.update(names[item.group] for item in held)
    return {"重みの合計が 1 でない頂点": int(lost), "1 頂点の骨の最大数": most, "何も動かさない骨": sorted(deform - used)}


def posed_points(obj):
    depsgraph = bpy.context.evaluated_depsgraph_get()
    mesh = obj.evaluated_get(depsgraph)
    points = np.empty(len(mesh.data.vertices) * 3, np.float32)
    mesh.data.vertices.foreach_get("co", points)
    return points.reshape(-1, 3)


def measure_poses(obj, rig, camera):
    """Bend the limbs and look for edges torn far beyond their length."""
    edges = np.empty(len(obj.data.edges) * 2, np.int32)
    obj.data.edges.foreach_get("vertices", edges)
    edges = edges.reshape(-1, 2)
    rest = shape.vertices(obj)
    length = np.linalg.norm(rest[edges[:, 0]] - rest[edges[:, 1]], axis=1)
    height = float(np.ptp(rest[:, 2]))
    result = {}
    for name, directions in POSES.items():
        rigging.aim(rig, {bone: Vector(value).normalized() for bone, value in directions.items()})
        points = posed_points(obj)
        after = np.linalg.norm(points[edges[:, 0]] - points[edges[:, 1]], axis=1)
        torn = (after > np.maximum(length * 3, height * 0.02))
        result[name] = {"3 倍以上に伸びた辺": int(torn.sum()), "伸びた辺の割合": round(float(torn.mean()), 5),
                        "最大の伸び": round(float((after / np.maximum(length, height * 1e-4)).max()), 2)}
        camera(name)
        rigging.clear_pose(rig)
    return result


class Camera:
    """Cycles on the CPU, so that it also runs without a display or a GPU."""

    def __init__(self, obj, folder, size=640):
        self.scene, self.folder, self.files = bpy.context.scene, folder, []
        self.scene.render.engine = "CYCLES"
        self.scene.cycles.device = "CPU"
        self.scene.cycles.samples = 12
        self.scene.cycles.use_denoising = False
        self.scene.render.resolution_x = self.scene.render.resolution_y = size
        self.scene.render.resolution_percentage = 100
        self.scene.render.image_settings.file_format = "PNG"
        self.scene.view_settings.view_transform = "Standard"
        points = shape.vertices(obj)
        self.middle = Vector(((points.max(axis=0) + points.min(axis=0)) / 2).tolist())
        self.reach = float(np.ptp(points, axis=0).max())
        data = bpy.data.cameras.new("aige_check")
        data.type = "ORTHO"
        data.ortho_scale = self.reach * 1.12
        self.camera = bpy.data.objects.new("aige_check", data)
        light = bpy.data.lights.new("aige_check", "SUN")
        light.energy, light.angle = 2.6, 0.01
        self.light = bpy.data.objects.new("aige_check_light", light)
        self.light.rotation_euler = (0.85, 0, -0.55)
        self.world, self.before = bpy.data.worlds.new("aige_check"), self.scene.world
        if not self.world.use_nodes:
            self.world.use_nodes = True
        background = next(node for node in self.world.node_tree.nodes if node.type == "BACKGROUND")
        background.inputs["Color"].default_value = (0.55, 0.55, 0.6, 1)
        self.scene.world = self.world
        for item in (self.camera, self.light):
            self.scene.collection.objects.link(item)
        self.scene.camera = self.camera

    def take(self, name, direction):
        direction = Vector(direction).normalized()
        self.camera.location = self.middle - direction * self.reach * 3
        self.camera.data.clip_end = self.reach * 10
        self.camera.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
        path = self.folder / f"{name}.png"
        self.scene.render.filepath = str(path)
        bpy.ops.render.render(write_still=True)
        self.files.append(path)

    def __call__(self, name):
        self.take(f"姿勢_{name}", (-0.6, 1, -0.15))

    def contact_sheet(self, path):
        pictures = [pixels.load(item)[..., :3] for item in self.files]
        columns = 3
        while len(pictures) % columns:
            pictures.append(np.ones_like(pictures[0]))
        rows = [np.concatenate(pictures[at:at + columns], axis=1) for at in range(0, len(pictures), columns)]
        pixels.save(path, np.concatenate(rows))

    def close(self):
        self.scene.world = self.before
        bpy.data.worlds.remove(self.world)
        for item in (self.camera, self.light):
            data = item.data
            bpy.data.objects.remove(item, do_unlink=True)
            (bpy.data.cameras if isinstance(data, bpy.types.Camera) else bpy.data.lights).remove(data)


def landmark_picture(path, front, marks):
    picture = front.copy()
    picture[..., :3] = picture[..., :3] * picture[..., 3:] * 0.6 + 0.4
    picture[..., 3] = 1
    center = marks["center"]
    spots = {name: (center, marks[name]) for name in rigging.MIDDLE}
    spots |= {name: tuple(marks[name]) for name in rigging.SIDED}
    for chain in (["pelvis", "chest", "neck", "head", "head_top"], ["chest", "shoulder", "elbow", "wrist", "hand_tip"],
                  ["pelvis", "hip", "knee", "ankle"]):
        for start, end in zip(chain, chain[1:]):
            pixels.draw_line(picture, spots[start], spots[end], 2, (0.1, 0.45, 1))
    for x, y in spots.values():
        pixels.draw_dot(picture, x, y, 7, (1, 0.1, 0.1))
    pixels.save(path, picture)
