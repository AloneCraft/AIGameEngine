import argparse
import base64
from collections import Counter
import json
import os
from pathlib import Path
import re
import struct
import uuid


LEVEL = "/Game/TopDown/Lvl_TopDown"
STAGE = Path("Assets/Stage/Lvl_TopDown")
IDENTITY = ("Transform=(Rotation=(X=0.000000,Y=0.000000,Z=0.000000,W=1.000000),"
            "Translation=(X=0.000000,Y=0.000000,Z=0.000000),"
            "Scale3D=(X=1.000000,Y=1.000000,Z=1.000000))")


def read_unreal(output):
    import unreal

    levels = unreal.get_editor_subsystem(unreal.LevelEditorSubsystem)
    if not levels.load_level(LEVEL):
        raise RuntimeError(f"Could not load {LEVEL}")
    actors = unreal.get_editor_subsystem(unreal.EditorActorSubsystem)
    meshes = {}
    placements = []
    for actor in actors.get_all_level_actors():
        for component in actor.get_components_by_class(unreal.StaticMeshComponent):
            mesh = component.get_editor_property("static_mesh")
            if mesh is None:
                continue
            if component.get_collision_enabled() != unreal.CollisionEnabled.QUERY_AND_PHYSICS:
                continue
            if component.get_collision_response_to_channel(unreal.CollisionChannel.ECC_PAWN) != unreal.CollisionResponseType.ECR_BLOCK:
                continue
            path = mesh.get_path_name()
            if path not in meshes:
                body = mesh.get_editor_property("body_setup")
                geometry = body.get_editor_property("agg_geom")
                meshes[path] = {"name": mesh.get_name(), "body_trace": str(body.get_editor_property("collision_trace_flag")),
                                "shapes": {key: [{"export_text": shape.export_text()} for shape in geometry.get_editor_property(key)]
                                           for key in ("convex_elems", "box_elems", "sphere_elems", "sphyl_elems")}}
            placements.append({"actor": actor.get_actor_label(), "mesh": path,
                               "collision": str(component.get_collision_enabled()),
                               "pawn": str(component.get_collision_response_to_channel(unreal.CollisionChannel.ECC_PAWN))})
    output.write_text(json.dumps({"level": LEVEL, "meshes": meshes, "placements": placements}, indent=2), encoding="utf-8")


def shape_geometry(mesh):
    shapes = mesh["shapes"]
    if ("COMPLEX_AS_SIMPLE" in mesh["body_trace"] or len(shapes["convex_elems"]) != 1
            or any(shapes[key] for key in ("box_elems", "sphere_elems", "sphyl_elems"))):
        raise ValueError(f"Expected one simple convex shape for {mesh['name']}")
    text = shapes["convex_elems"][0]["export_text"]
    if IDENTITY not in text or "CollisionEnabled=QueryAndPhysics" not in text:
        raise ValueError(f"Unsupported convex transform or collision mode for {mesh['name']}")
    vertex_text, index_text = text.split(",IndexData=", 1)
    points = [(float(x)/100, float(z)/100, float(y)/100) for x, y, z in
              re.findall(r"\(X=([-\d.]+),Y=([-\d.]+),Z=([-\d.]+)\)", vertex_text)]
    indices = list(map(int, re.match(r"\(([0-9,]+)\)", index_text).group(1).split(",")))
    if not 4 <= len(points) <= 65535 or len(indices) % 3 or min(indices) < 0 or max(indices) >= len(points):
        raise ValueError(f"Invalid convex geometry for {mesh['name']}")
    faces = [tuple(indices[i:i+3]) for i in range(0, len(indices), 3)]
    edges = Counter(tuple(sorted((a, b))) for face in faces for a, b in zip(face, face[1:] + face[:1]))
    center = [sum(axis)/len(axis) for axis in zip(*points)]
    signs = set()
    for i, j, k in faces:
        a, b, c = points[i], points[j], points[k]
        u, v = ([end-start for start, end in zip(a, point)] for point in (b, c))
        normal = (u[1]*v[2]-u[2]*v[1], u[2]*v[0]-u[0]*v[2], u[0]*v[1]-u[1]*v[0])
        side = sum(n*(p-origin) for n, p, origin in zip(normal, a, center))
        if abs(side) <= 1e-12:
            raise ValueError(f"Degenerate convex face for {mesh['name']}")
        signs.add(side > 0)
    if set(edges.values()) != {2} or len(signs) != 1:
        raise ValueError(f"Expected a closed, consistently oriented hull for {mesh['name']}")
    return points, [index for i, j, k in faces for index in ((i, j, k) if True in signs else (i, k, j))]


def gltf(points, indices):
    vertices = b"".join(struct.pack("<fff", *point) for point in points)
    blob = vertices + struct.pack(f"<{len(indices)}H", *indices)
    axes = list(zip(*points))
    return {"asset": {"version": "2.0"}, "scene": 0, "scenes": [{"nodes": [0]}],
            "nodes": [{"mesh": 0, "name": "Collision"}],
            "meshes": [{"primitives": [{"attributes": {"POSITION": 0}, "indices": 1}]}],
            "buffers": [{"byteLength": len(blob), "uri": "data:application/octet-stream;base64," + base64.b64encode(blob).decode("ascii")}],
            "bufferViews": [{"buffer": 0, "byteLength": len(vertices), "target": 34962},
                            {"buffer": 0, "byteOffset": len(vertices), "byteLength": len(blob)-len(vertices), "target": 34963}],
            "accessors": [{"bufferView": 0, "componentType": 5126, "count": len(points), "type": "VEC3",
                           "min": [min(axis) for axis in axes], "max": [max(axis) for axis in axes]},
                          {"bufferView": 1, "componentType": 5123, "count": len(indices), "type": "SCALAR"}]}


def verify_render_bounds(path, hull):
    with path.open("rb") as stream:
        magic, version, _, length, chunk = struct.unpack("<5I", stream.read(20))
        if (magic, version, chunk) != (0x46546C67, 2, 0x4E4F534A):
            raise ValueError(f"Expected a glTF 2.0 binary mesh: {path}")
        render = json.loads(stream.read(length))
    if any(set(node) & {"matrix", "translation", "rotation", "scale"} for node in render["nodes"]):
        raise ValueError(f"Expected positions in local mesh coordinates: {path}")
    bounds = [render["accessors"][primitive["attributes"]["POSITION"]]
              for mesh in render["meshes"] for primitive in mesh["primitives"]]
    for key, extreme in (("min", min), ("max", max)):
        for axis in range(3):
            # The source's physics hull can extend slightly beyond its render counterpart.
            if abs(extreme(b[key][axis] for b in bounds) - hull[key][axis]) > .04:
                raise ValueError(f"Collision coordinates do not match the render mesh: {path}")


def write_template(report_file, template, render_template):
    record = json.loads(report_file.read_text(encoding="utf-8"))
    meshes = {p["mesh"] for p in record["placements"] if "QUERY_AND_PHYSICS" in p["collision"] and "ECR_BLOCK" in p["pawn"]}
    if record["level"] != LEVEL or not meshes:
        raise ValueError("The report has no blocking meshes from the TopDown template level")
    bindings, models = {}, {}
    for path in sorted(meshes):
        mesh = record["meshes"][path]
        name = mesh["name"]
        if not re.fullmatch(r"SM_[A-Za-z0-9_]+", name) or name in models:
            raise ValueError(f"Invalid or duplicate mesh name: {name}")
        variants = sorted((render_template / STAGE / "Meshes").glob(f"{name}_*.glb"))
        if not variants:
            raise ValueError(f"Missing render variants for {name}")
        points, indices = shape_geometry(mesh)
        model = gltf(points, indices)
        for variant in variants:
            verify_render_bounds(variant, model["accessors"][0])
            bindings[variant.relative_to(render_template).as_posix()] = name + ".gltf"
        metadata = Path(str(variants[0])+".meta").read_bytes()
        source_meta = json.loads(metadata)
        if (source_meta["schemaVersion"] != 1 or source_meta["importer"] != "cge.gltf"
                or source_meta["sourceUri"] != variants[0].relative_to(render_template).as_posix()
                or any(not key.startswith("license.") for key in source_meta["options"])):
            raise ValueError(f"Expected canonical glTF metadata with license options only: {variants[0]}")
        uri = (STAGE / "Collision" / (name + ".gltf")).as_posix()
        asset_id = str(uuid.uuid5(uuid.NAMESPACE_URL, "aigameengine:" + uri))
        # Preserve the canonical UTF-8 encoding and license escapes from the render asset.
        for field, value in (("assetId", asset_id), ("sourceUri", uri)):
            original = f'"{field}":"{source_meta[field]}"'.encode("ascii")
            if metadata.count(original) != 1:
                raise ValueError(f"Expected one canonical {field} field: {variants[0]}")
            metadata = metadata.replace(original, f'"{field}":"{value}"'.encode("ascii"), 1)
        models[name] = (model, metadata)
    target = template / STAGE / "Collision"
    target.mkdir(parents=True, exist_ok=True)
    for name, (model, metadata) in models.items():
        (target / (name + ".gltf")).write_text(json.dumps(model) + "\n", encoding="utf-8")
        (target / (name + ".gltf.meta")).write_bytes(metadata)
    (target / "bindings.json").write_text(json.dumps(bindings, indent=2) + "\n", encoding="utf-8")
    print(f"{len(models)} collision meshes, {len(bindings)} render variants")


if __name__ == "__main__":
    if output := os.environ.get("AIGE_COLLISION_REPORT"):
        read_unreal(Path(output))
    else:
        parser = argparse.ArgumentParser(description="Convert an Unreal TopDown collision report to Studio template assets")
        parser.add_argument("report", type=Path)
        parser.add_argument("template", type=Path)
        parser.add_argument("render_template", type=Path)
        args = parser.parse_args()
        write_template(args.report, args.template, args.render_template)
