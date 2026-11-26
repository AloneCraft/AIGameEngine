"""Select exactly one object in an original .blend opened by Studio."""
import sys
import re

import bpy


def select_object(name):
    obj = next((item for item in bpy.data.objects if item.name == name and item.library is None), None)
    if obj is None:
        raise ValueError(f"Object no longer exists in the source .blend: {name}")
    window = bpy.context.window
    choices = [(scene, layer) for scene in obj.users_scene for layer in scene.view_layers
               if any(item == obj for item in layer.objects)]
    if not choices:
        raise ValueError(f"No view layer contains object: {name}")
    current = (window.scene, window.view_layer)
    scene, layer = current if current in choices else choices[0]
    if bpy.context.object and bpy.context.object.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    window.scene = scene
    window.view_layer = layer
    obj.hide_set(False, view_layer=layer)
    for item in layer.objects:
        if item.select_get(view_layer=layer):
            item.select_set(False, view_layer=layer)
    obj.select_set(True, view_layer=layer)
    layer.objects.active = obj
    if not obj.select_get(view_layer=layer):
        raise ValueError(f"Object is not selectable in its view layer: {name}")
    if not bpy.app.background:
        for area in window.screen.areas:
            region = next((item for item in area.regions if item.type == "WINDOW"), None)
            if area.type == "VIEW_3D" and region is not None:
                with bpy.context.temp_override(window=window, area=area, region=region):
                    if bpy.ops.view3d.view_selected.poll():
                        bpy.ops.view3d.view_selected()
    return obj


if __name__ == "__main__":
    name, *identity = sys.argv[sys.argv.index("--") + 1:]
    selected = select_object(name)
    if identity:
        if len(identity) != 1 or not re.fullmatch(r"[0-9a-f]{24}", identity[0]):
            raise ValueError("Invalid Studio object ID")
        selected["aige_studio_id"] = identity[0]
        selected["aige_studio_id_owner"] = name

        def preserve_selected_identity(_):
            # Blender copies custom properties when an object is duplicated.
            for obj in bpy.data.objects:
                if obj.library is None and obj != selected and obj.get("aige_studio_id") == identity[0]:
                    del obj["aige_studio_id"]
                    if "aige_studio_id_owner" in obj:
                        del obj["aige_studio_id_owner"]
            try:
                selected["aige_studio_id_owner"] = selected.name
            except ReferenceError:
                pass

        bpy.app.handlers.save_pre.append(preserve_selected_identity)
