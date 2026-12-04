"""Read source datablocks and export the evaluated scene for Studio."""
import json
import math
import re
import sys
from pathlib import Path

import bpy


def asset(kind, item, detail, key=None):
    import hashlib

    name = item.name if hasattr(item, "name") else str(item)
    identity = hashlib.sha256(f"{kind}:{key or name}".encode("utf-8")).hexdigest()[:24]
    return {"Id": identity, "Kind": kind, "Name": name, "Detail": detail}


def value(socket):
    if not hasattr(socket, "default_value"):
        return None
    item = socket.default_value
    if isinstance(item, bpy.types.ID):
        return item.name
    if isinstance(item, (str, int, float, bool)) or item is None:
        return item
    try:
        return list(item)
    except TypeError:
        return str(item)


def graph(tree):
    return {
        "name": tree.name,
        "nodes": [
            {"id": node.name, "type": node.bl_idname,
             "inputs": {socket.identifier: value(socket) for socket in node.inputs},
             "group": node.node_tree.name if getattr(node, "node_tree", None) else None}
            for node in tree.nodes
        ],
        "links": [
            {"from": [link.from_node.name, link.from_socket.identifier],
             "to": [link.to_node.name, link.to_socket.identifier]}
            for link in tree.links
        ]
    }


def direct_cube(tree):
    cubes = [node for node in tree.nodes if node.bl_idname == "GeometryNodeMeshCube"]
    outputs = [node for node in tree.nodes
               if node.bl_idname == "NodeGroupOutput" and node.is_active_output]
    if len(cubes) != 1 or len(outputs) != 1:
        return None
    cube, output = cubes[0], outputs[0]
    if any(node.bl_idname not in {"GeometryNodeMeshCube", "NodeGroupOutput", "NodeGroupInput"}
           for node in tree.nodes):
        return None
    if len(tree.links) != 1 or not any(link.from_node == cube and link.to_node == output
                                       and link.from_socket.name == "Mesh" for link in tree.links):
        return None
    if any(cube.inputs[name].default_value != 2
           for name in ("Vertices X", "Vertices Y", "Vertices Z")):
        return None
    x, y, z = cube.inputs["Size"].default_value
    if not all(math.isfinite(item) and 0 < item <= 1e6 for item in (x, y, z)):
        return None
    return {"R": x, "U": z, "F": y}


def main():
    source, output, details = sys.argv[sys.argv.index("--") + 1:]
    is_blend = Path(source).suffix.lower() == ".blend"
    if is_blend:
        bpy.ops.wm.open_mainfile(filepath=source, load_ui=False, use_scripts=False)
    else:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.ops.import_scene.fbx(filepath=source)
    entries = []
    if is_blend:
        owners = {}
        for obj in bpy.data.objects:
            saved_id = obj.get("aige_studio_id") if not obj.library else None
            if isinstance(saved_id, str) and re.fullmatch(r"[0-9a-f]{24}", saved_id):
                previous = owners.get(saved_id)
                if previous is None or obj.name == obj.get("aige_studio_id_owner"):
                    owners[saved_id] = obj
        used_ids = set(owners)
        for obj in bpy.data.objects:
            library = obj.library.filepath if obj.library else None
            scenes = sorted(scene.name for scene in obj.users_scene)
            message = obj.type + " · " + (", ".join(scenes) or "シーンに未配置")
            if library:
                message += " · リンク元: " + library
            editable = not library and not obj.hide_select and not obj.hide_viewport and any(
                layer.objects.get(obj.name) == obj for scene in obj.users_scene for layer in scene.view_layers)
            if not editable:
                message += " · このファイルのビュー層から直接編集できません"
            key = (library or "") + "\n" + obj.name
            entry = asset("オブジェクト", obj, message, key)
            saved_id = obj.get("aige_studio_id") if not library else None
            if isinstance(saved_id, str) and owners.get(saved_id) == obj:
                entry["Id"] = saved_id
            else:
                attempt = 1
                while entry["Id"] in used_ids:
                    entry = asset("オブジェクト", obj, message, key + f"\n{attempt}")
                    attempt += 1
                used_ids.add(entry["Id"])
            entry["BlenderObject"] = {"Name": obj.name, "Type": obj.type, "Library": library,
                                      "Editable": editable}
            if not library:
                obj["aige_studio_object"] = entry["Id"]
                for metadata in ("aige_studio_id", "aige_studio_id_owner"):
                    if metadata in obj:
                        del obj[metadata]
            entries.append(entry)
    for tree in bpy.data.node_groups:
        if tree.bl_idname != "GeometryNodeTree":
            continue
        data = graph(tree)
        data["instances"] = [
            {"object": obj.name, "modifier": modifier.name,
             "parameters": modifier_parameters(modifier, tree)}
            for obj in bpy.data.objects for modifier in obj.modifiers
            if modifier.type == "NODES" and modifier.node_group == tree
        ]
        rule = direct_cube(tree)
        message = ("C# ボックス生成に対応。R / U / F の寸法を変更できます。" if rule
                   else "この結線またはノードは C# 生成に未対応です。評価済みメッシュを使用できます。")
        entry = asset("Geometry Nodes", tree, message + "\n" + json.dumps(data, ensure_ascii=False, indent=2))
        if rule:
            entry["Box"] = rule
        entries.append(entry)
    for material in bpy.data.materials:
        if material.use_nodes and material.node_tree:
            entries.append(asset("マテリアルグラフ", material,
                                 "glTF PBR で表現できる部分を出力します。グラフのシェーダー変換は未対応です。\n"
                                 + json.dumps(graph(material.node_tree), ensure_ascii=False, indent=2)))
    for armature in bpy.data.armatures:
        entries.append(asset("アーマチュア", armature, f"{len(armature.bones)} ボーン"))
        for bone in armature.bones:
            parent = bone.parent.name if bone.parent else "ルート"
            entries.append(asset("ボーン", bone, f"{armature.name} · 親: {parent}",
                                 f"{armature.name}/{bone.name}"))
    for image in bpy.data.images:
        if image.source in {"FILE", "GENERATED", "TILED", "SEQUENCE", "MOVIE"}:
            ref = ("パック済み" if image.packed_file else (image.filepath or image.source))
            entries.append(asset("元画像", image, ref))
    for action in bpy.data.actions:
        a, b = action.frame_range
        entries.append(asset("元アニメーション", action, f"フレーム {a:g}–{b:g}"))
    bpy.ops.export_scene.gltf(filepath=output, export_format="GLB", export_apply=True, export_extras=is_blend,
                             export_animations=True, export_skins=True, export_cameras=False)
    Path(details).write_text(json.dumps(entries, ensure_ascii=False), encoding="utf-8")


def modifier_parameters(modifier, tree):
    # Blender 5.2 stores per-modifier values in RNA, older versions in IDProperties.
    properties = getattr(modifier, "properties", None)
    if properties is None:
        return {key: value_property(modifier[key]) for key in modifier.keys()}
    result = {}
    for socket in tree.interface.items_tree:
        if socket.item_type != "SOCKET" or socket.in_out not in {"INPUT", "BOTH"}:
            continue
        setting = getattr(properties.inputs, socket.identifier, None)
        if hasattr(setting, "value"):
            result[socket.identifier] = value_property(setting.value)
        if getattr(setting, "type", None) == "ATTRIBUTE":
            result[socket.identifier + "_use_attribute"] = True
            result[socket.identifier + "_attribute_name"] = setting.attribute_name
    return result

def value_property(item):
    if isinstance(item, bpy.types.ID):
        return item.name
    if isinstance(item, (str, int, float, bool)):
        return item
    try:
        return list(item)
    except TypeError:
        return str(item)


main()
