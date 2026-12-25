"""Project the drawings onto the mesh as a flat (shadowless) color texture."""
import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

import pixels
import shape


class View:
    """Maps model space to one drawing. The silhouette's box is laid over the model's box."""

    def __init__(self, image, axis, sign, toward, points):
        self.image, self.axis, self.sign = image, axis, sign
        self.toward = np.array(toward, np.float32)
        values = points[:, axis] * sign
        self.low, self.size = float(values.min()), float(np.ptp(values))
        self.bottom, self.tall = float(points[:, 2].min()), float(np.ptp(points[:, 2]))

    def pixel(self, points):
        height, width = self.image.shape[:2]
        return ((points[..., self.axis] * self.sign - self.low) / self.size * width,
                (1 - (points[..., 2] - self.bottom) / self.tall) * height)


def make_views(images, facing, points):
    """Front is seen from -Y. A side view facing left shows the +Y side on its right."""
    side = 1 if facing == "left" else -1
    views = {"front": View(images["front"], 0, 1, (0, -1, 0), points),
             "side": View(images["side"], 1, side, (side, 0, 0), points)}
    if "back" in images:
        views["back"] = View(images["back"], 0, -1, (0, 1, 0), points)
    return views


def without_outline(image, line):
    """Drop the drawn contour, which would wrap around the body as a dark band, and extend the colors."""
    mask = image[..., 3] >= 0.5
    depth = pixels.depth_inside(mask)
    row, column, _ = pixels.nearest(depth > line)
    # Thin parts (fingers, hair tips) disappear when eroded. Keep their own middle color.
    thin = mask & (np.hypot(row - np.arange(mask.shape[0])[:, None], column - np.arange(mask.shape[1])) > line * 2.5)
    row, column, _ = pixels.nearest((depth > line) | thin)
    return image[row, column, :3]


def reduce(images, count):
    """Snap to a few flat colors, chosen from all the drawings together."""
    source = np.concatenate([image[::4, ::4].reshape(-1, 3) for image in images.values()])
    picks = [source[len(source) // 2]]
    distance = ((source - picks[0]) ** 2).sum(axis=1)
    for _ in range(count - 1):
        picks.append(source[distance.argmax()])
        distance = np.minimum(distance, ((source - picks[-1]) ** 2).sum(axis=1))
    centers = np.array(picks)
    for _ in range(12):
        nearest = ((source[:, None] - centers[None]) ** 2).sum(axis=2).argmin(axis=1)
        for index in range(count):
            if (nearest == index).any():
                centers[index] = np.median(source[nearest == index], axis=0)
    result = {}
    for name, image in images.items():
        best, chosen = np.full(image.shape[:2], np.inf), np.zeros(image.shape[:2], int)
        for index, center in enumerate(centers):
            distance = ((image - center) ** 2).sum(axis=2)
            chosen[distance < best] = index
            best = np.minimum(best, distance)
        result[name] = centers[chosen]
    return result


def project(obj, images, facing, size, line, colors, front_angle):
    points = shape.vertices(obj)
    corners, loops = shape.triangles(obj)
    views = make_views(images, facing, points)
    paints = {name: without_outline(view.image, line) for name, view in views.items()}
    if colors:
        paints = reduce(paints, colors)
    normals = np.empty(len(obj.data.vertices) * 3, np.float32)
    obj.data.vertices.foreach_get("normal", normals)
    normals = normals.reshape(-1, 3)

    tree = BVHTree.FromPolygons(points.tolist(), corners.tolist())
    height = float(np.ptp(points[:, 2]))
    directions = {name: [view.toward] for name, view in views.items()}
    directions["side"] = [views["side"].toward, -views["side"].toward]  # The drawing serves both sides.
    seen = {}
    for name, both in directions.items():
        for toward in both:
            facing_view = normals @ toward
            visible = np.zeros(len(points), np.float32)
            for index in np.flatnonzero(facing_view > 0.02):
                start = Vector(points[index] + normals[index] * height * 2e-3)
                visible[index] = tree.ray_cast(start, Vector(toward))[0] is None
            seen[name, tuple(toward)] = visible

    uv = shape.loop_uvs(obj)[loops] * [1, -1] + [0, 1]
    faces, bary, covers = pixels.raster(uv * size, size, size)
    painted = faces >= 0
    vertex = corners[faces[painted]]
    weight = bary[painted][..., None]
    position = (points[vertex] * weight).sum(axis=1)
    normal = (normals[vertex] * weight).sum(axis=1)
    normal /= np.maximum(np.linalg.norm(normal, axis=1, keepdims=True), 1e-8)
    total, color = np.zeros(len(position)), np.zeros((len(position), 3))
    known = np.zeros(len(position), bool)
    for (name, toward), visible in seen.items():
        view = views[name]
        cover = (visible[vertex] * weight[..., 0]).sum(axis=1)
        turned = np.maximum(normal @ np.array(toward), 0)
        # A high power keeps one drawing per area. The front drawing reaches further around than the
        # others, so that an eye in the side drawing is not painted next to the same eye from the front.
        reach = np.tan(np.radians(front_angle)) if name == "front" else 1
        share = (turned * reach) ** 24 * np.where(cover > 0.99, 1, 1e-9) + 1e-30
        x, y = view.pixel(position)
        color += pixels.sample(paints[name], x, y) * share[:, None]
        total += share
        known |= (cover > 0.99) & (turned > 0.17)
    texture = np.zeros((size, size, 3), np.float32)
    texture[painted] = color / total[:, None]
    guessed = float(1 - known.mean()) if len(known) else 1.0
    return pixels.bleed(texture, painted), {"推測で塗った割合": round(guessed, 4),
                                            "UV の重なり": round(float((covers > 1).sum() / max(painted.sum(), 1)), 5),
                                            "UV の使用率": round(float(painted.mean()), 3)}


def set_material(obj, name, path):
    material = bpy.data.materials.new("Toon_" + name)
    if not material.use_nodes:
        material.use_nodes = True
    tree = material.node_tree
    shader = next(node for node in tree.nodes if node.type == "BSDF_PRINCIPLED")
    texture = tree.nodes.new("ShaderNodeTexImage")
    texture.image = bpy.data.images.load(str(path))
    texture.image.pack()
    texture.location = (-340, 200)
    tree.links.new(texture.outputs["Color"], shader.inputs["Base Color"])
    # No gloss: toon shading takes its light and dark from the ramp, not from the surface.
    shader.inputs["Metallic"].default_value = 0
    shader.inputs["Roughness"].default_value = 1
    material.use_backface_culling = True
    obj.data.materials.clear()
    obj.data.materials.append(material)
    obj.data.polygons.foreach_set("material_index", [0] * len(obj.data.polygons))
