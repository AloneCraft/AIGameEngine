"""Get one clean mesh: read a model, or raise a draft from the silhouettes."""
from pathlib import Path

import bmesh
import bpy
import numpy as np
from mathutils import Matrix

import pixels


def activate(obj):
    if bpy.context.object and bpy.context.object.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj


def apply_modifier(obj, kind, **settings):
    modifier = obj.modifiers.new("aige", kind)
    for name, value in settings.items():
        setattr(modifier, name, value)
    activate(obj)
    bpy.ops.object.modifier_apply(modifier=modifier.name)


def vertices(obj):
    data = np.empty(len(obj.data.vertices) * 3, np.float32)
    obj.data.vertices.foreach_get("co", data)
    return data.reshape(-1, 3)


def triangles(obj):
    obj.data.calc_loop_triangles()
    count = len(obj.data.loop_triangles)
    corners, loops = np.empty(count * 3, np.int32), np.empty(count * 3, np.int32)
    obj.data.loop_triangles.foreach_get("vertices", corners)
    obj.data.loop_triangles.foreach_get("loops", loops)
    return corners.reshape(-1, 3), loops.reshape(-1, 3)


def read_model(path):
    path = Path(path)
    before = set(bpy.data.objects)
    kind = path.suffix.lower()
    if kind in {".glb", ".gltf"}:
        bpy.ops.import_scene.gltf(filepath=str(path))
    elif kind == ".fbx":
        bpy.ops.import_scene.fbx(filepath=str(path))
    elif kind == ".obj":
        bpy.ops.wm.obj_import(filepath=str(path))
    elif kind == ".ply":
        bpy.ops.wm.ply_import(filepath=str(path))
    elif kind == ".stl":
        bpy.ops.wm.stl_import(filepath=str(path))
    elif kind == ".blend":
        with bpy.data.libraries.load(str(path)) as (source, target):
            target.objects = source.objects
        for obj in target.objects:
            bpy.context.scene.collection.objects.link(obj)
    else:
        raise ValueError(f"対応していない形のファイルです: {path}")
    added = [obj for obj in bpy.data.objects if obj not in before]
    meshes = [obj for obj in added if obj.type == "MESH" and len(obj.data.polygons)
              and not obj.hide_render and not obj.name.startswith("Icosphere")]
    if not meshes:
        raise ValueError(f"形がありません: {path}")
    bpy.context.view_layer.update()
    depsgraph = bpy.context.evaluated_depsgraph_get()
    baked = []
    for obj in meshes:
        evaluated = obj.evaluated_get(depsgraph)
        mesh = bpy.data.meshes.new_from_object(evaluated, depsgraph=depsgraph)
        mesh.transform(obj.matrix_world)
        if obj.matrix_world.determinant() < 0:
            mesh.flip_normals()
        baked.append(bpy.data.objects.new("Body", mesh))
    for obj in added:
        bpy.data.objects.remove(obj, do_unlink=True)
    for obj in baked:
        bpy.context.scene.collection.objects.link(obj)
    activate(baked[0])
    for obj in baked:
        obj.select_set(True)
    if len(baked) > 1:
        bpy.ops.object.join()
    return bpy.context.object


def draft(front, side, facing, height):
    """Inflate the front silhouette: spheres along its middle line, stretched per row so that the depth
    matches the side silhouette. Beaks, noses and tails become ridges on the center line instead of
    pulling the whole row out. A starting point, not a finished face."""
    rows = 256
    flat = pixels.resize(front[..., 3:], rows, max(3, round(front.shape[1] * rows / front.shape[0])))[..., 0] >= 0.5
    profile = pixels.resize(side[..., 3:], rows, max(3, round(side.shape[1] * rows / side.shape[0])))[..., 0] >= 0.5
    if facing == "right":
        profile = profile[:, ::-1]
    flat = np.pad(flat, 1)
    profile = np.pad(profile, ((1, 1), (0, 0)))
    inside = pixels.depth_inside(flat)
    ridge = flat.copy()
    for dy, dx in ((0, 1), (1, 0), (1, 1), (1, -1)):
        ridge &= (inside >= np.roll(inside, (dy, dx), (0, 1))) | (inside >= np.roll(inside, (-dy, -dx), (0, 1)))
    bulge = np.zeros(flat.shape)
    for y, x in zip(*np.where(ridge)):
        radius = inside[y, x]
        reach = int(radius)
        window = (slice(max(0, y - reach), y + reach + 1), slice(max(0, x - reach), x + reach + 1))
        dy, dx = np.ogrid[window]
        bulge[window] = np.maximum(bulge[window], radius ** 2 - (dy - y) ** 2 - (dx - x) ** 2)
    bulge = np.sqrt(bulge) * flat
    # What a wide brush cannot reach in the side drawing sticks out of the trunk or the head.
    brush = rows * 0.07
    core = pixels.depth_inside(profile) > brush
    core = (pixels.nearest(core)[2] <= brush) & profile if core.any() else profile
    middle = profile.shape[1] / 2
    count = flat.shape[0]
    scale, center = np.ones(count), np.zeros(count)
    ridges = np.zeros((2, count))
    for y in range(count):
        whole = np.flatnonzero(profile[y])
        if not len(whole) or bulge[y].max() == 0:
            continue
        low, high = whole[0], whole[-1] + 1
        solid = np.flatnonzero(core[y])
        if flat[y, flat.shape[1] // 2] and len(solid):
            ridges[:, y] = solid[0] - low, high - solid[-1] - 1
            low, high = solid[0], solid[-1] + 1
        scale[y] = np.clip((high - low) / 2 / bulge[y].max(), 0.35, 3)
        center[y] = (high + low) / 2 - middle
    kernel = np.ones(7) / 7
    scale = np.convolve(np.pad(scale, 3, "edge"), kernel, "valid")
    center = np.convolve(np.pad(center, 3, "edge"), kernel, "valid")
    across = np.arange(flat.shape[1] + 1) - flat.shape[1] / 2
    ridge_depth = np.zeros((2, count, len(across)))
    for back in range(2):
        edges = np.flatnonzero(np.diff(np.concatenate([[0], (ridges[back] > 2).astype(int), [0]])))
        for start, end in edges.reshape(-1, 2):
            half = max((end - start) * 0.75, 2)
            ridge_depth[back, start:end] = (ridges[back, start:end, None]
                                            * np.sqrt(np.maximum(1 - (across / half) ** 2, 0)))
    # A solid of cells handles holes and thin parts that a height field would tear.
    unit = height / rows
    index = {}
    points, faces = [], []

    def point(y, x, back):
        key = (y, x, back)
        if key not in index:
            near = bulge[max(0, y - 1):y + 1, max(0, x - 1):x + 1]
            row = min(y, len(scale) - 1)
            depth = near.min() * scale[row] if near.size else 0
            depth += ridge_depth[int(back), row, x]
            index[key] = len(points)
            points.append(((x - flat.shape[1] / 2) * unit, (center[row] + (depth if back else -depth)) * unit,
                           (rows + 1 - y) * unit))
        return index[key]

    for y, x in zip(*np.where(flat)):
        ring = [(y, x), (y + 1, x), (y + 1, x + 1), (y, x + 1)]
        faces.append([point(*corner, False) for corner in ring])
        faces.append([point(*corner, True) for corner in reversed(ring)])
        for (dy, dx), (a, b) in {(0, -1): (0, 1), (1, 0): (1, 2), (0, 1): (2, 3), (-1, 0): (3, 0)}.items():
            if not flat[y + dy, x + dx]:
                faces.append([point(*ring[b], False), point(*ring[a], False),
                              point(*ring[a], True), point(*ring[b], True)])
    mesh = bpy.data.meshes.new("Body")
    mesh.from_pydata(points, [], faces)
    obj = bpy.data.objects.new("Body", mesh)
    bpy.context.scene.collection.objects.link(obj)
    apply_modifier(obj, "REMESH", mode="VOXEL", voxel_size=height / 200)
    apply_modifier(obj, "SMOOTH", factor=0.5, iterations=6)
    return obj


def place(obj, height, turn):
    """Face -Y, soles at zero, the given height, the trunk over the origin."""
    obj.data.transform(Matrix.Rotation(np.radians(turn), 4, "Z"))
    points = vertices(obj)
    size = float(np.ptp(points[:, 2]))
    if size <= 0:
        raise ValueError("高さのない形です。")
    obj.data.transform(Matrix.Scale(height / size, 4))
    points = vertices(obj)
    trunk = points[(points[:, 2] - points[:, 2].min() > height * 0.4) & (points[:, 2] - points[:, 2].min() < height * 0.6)]
    trunk = trunk if len(trunk) else points
    middle = (points[:, 0].min() + points[:, 0].max()) / 2
    depth = (trunk[:, 1].min() + trunk[:, 1].max()) / 2
    obj.data.transform(Matrix.Translation((-middle, -depth, -points[:, 2].min())))
    obj.data.update()


def clean(obj, method, budget, height):
    """keep: only repair. decimate: fewer triangles. quad: even quads around the form."""
    mesh = bmesh.new()
    mesh.from_mesh(obj.data)
    bmesh.ops.remove_doubles(mesh, verts=mesh.verts, dist=height * 1e-5)
    bmesh.ops.dissolve_degenerate(mesh, edges=mesh.edges, dist=height * 1e-6)
    bmesh.ops.delete(mesh, geom=[vertex for vertex in mesh.verts if not vertex.link_faces], context="VERTS")
    if method != "keep":
        # Specks that generators leave around the body.
        remaining, parts = set(mesh.verts), []
        while remaining:
            stack, part = [remaining.pop()], []
            while stack:
                vertex = stack.pop()
                part.append(vertex)
                for edge in vertex.link_edges:
                    other = edge.other_vert(vertex)
                    if other in remaining:
                        remaining.remove(other)
                        stack.append(other)
            parts.append(part)
        largest = max(len(part) for part in parts)
        specks = [vertex for part in parts if len(part) < largest * 0.002 for vertex in part]
        bmesh.ops.delete(mesh, geom=specks, context="VERTS")
    bmesh.ops.recalc_face_normals(mesh, faces=mesh.faces)
    mesh.to_mesh(obj.data)
    mesh.free()
    if method == "quad":
        apply_modifier(obj, "REMESH", mode="VOXEL", voxel_size=height / 250)
        # QuadriFlow refuses meshes with edges shorter than a fixed length, so work at a larger scale.
        obj.data.transform(Matrix.Scale(100, 4))
        activate(obj)
        done = bpy.ops.object.quadriflow_remesh(mode="FACES", target_faces=max(200, budget // 2), use_mesh_symmetry=False)
        obj.data.transform(Matrix.Scale(0.01, 4))
        if "FINISHED" not in done:
            raise RuntimeError("四角い面への並べ直しに失敗しました。retopology を decimate にしてください。")
    elif method == "decimate":
        count = len(triangles(obj)[0])
        if count > budget:
            apply_modifier(obj, "DECIMATE", ratio=budget / count, use_collapse_triangulate=True)
    elif method != "keep":
        raise ValueError(f"retopology は keep、decimate、quad のどれかです: {method}")
    obj.data.polygons.foreach_set("use_smooth", [True] * len(obj.data.polygons))
    obj.data.update()


def unwrap(obj):
    activate(obj)
    while obj.data.uv_layers:
        obj.data.uv_layers.remove(obj.data.uv_layers[0])
    obj.data.uv_layers.new(name="UVMap")
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=np.radians(66), island_margin=0.004)
    bpy.ops.object.mode_set(mode="OBJECT")


def loop_uvs(obj):
    data = np.empty(len(obj.data.loops) * 2, np.float32)
    obj.data.uv_layers.active.data.foreach_get("uv", data)
    return data.reshape(-1, 2)
