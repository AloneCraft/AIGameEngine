import sys
from pathlib import Path

import bpy

args = sys.argv[sys.argv.index("--") + 1:]
root = Path(args[0])
skin_size = float(args[1]) if len(args) > 1 else 1
root.mkdir(parents=True, exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)

bpy.ops.object.armature_add()
rig = bpy.context.object
rig.name = "FixtureRig"
bone = rig.pose.bones[0]
bone.location = (0, 0, 0)
bone.keyframe_insert("location", frame=1)
bone.location = (0, 0, 1)
bone.keyframe_insert("location", frame=20)
rig.animation_data.action.name = "Bounce"

bpy.ops.mesh.primitive_cube_add(size=skin_size)
skin = bpy.context.object
skin.name = "Skin"
skin.data.name = "SkinMesh"
skin.parent = rig
armature = skin.modifiers.new("Armature", "ARMATURE")
armature.object = rig
weights = skin.vertex_groups.new(name=bone.name)
weights.add(list(range(len(skin.data.vertices))), 1, "REPLACE")
material = bpy.data.materials.new("Fabric")
material.use_nodes = True
shader = material.node_tree.nodes.get("Principled BSDF")
image = bpy.data.images.new("Texture", 2, 2)
image.pixels = [1, .25, .1, 1] * 4
image.filepath_raw = str(root / "texture.png")
image.file_format = "PNG"
image.save()
image.pack()
texture = material.node_tree.nodes.new("ShaderNodeTexImage")
texture.image = image
material.node_tree.links.new(texture.outputs["Color"], shader.inputs["Base Color"])
skin.data.materials.append(material)

bpy.ops.object.select_all(action="DESELECT")
rig.select_set(True)
skin.select_set(True)
bpy.ops.export_scene.fbx(filepath=str(root / "fixture.fbx"), use_selection=True, path_mode="COPY",
                         embed_textures=True, add_leaf_bones=False, bake_anim=True)

bpy.ops.mesh.primitive_cube_add()
procedural = bpy.context.object
procedural.name = "Procedural"
procedural.data.name = "ProceduralMesh"
graph = bpy.data.node_groups.new("Box Geometry", "GeometryNodeTree")
graph.interface.new_socket(name="Geometry", in_out="OUTPUT", socket_type="NodeSocketGeometry")
detail = graph.interface.new_socket(name="Detail", in_out="INPUT", socket_type="NodeSocketFloat")
detail.default_value = 0.75
cube = graph.nodes.new("GeometryNodeMeshCube")
cube.inputs["Size"].default_value = (2, 4, 3)
output = graph.nodes.new("NodeGroupOutput")
graph.links.new(cube.outputs["Mesh"], output.inputs["Geometry"])
modifier = procedural.modifiers.new("Cube Generator", "NODES")
modifier.node_group = graph
if hasattr(modifier, "properties"):
    getattr(modifier.properties.inputs, detail.identifier).value = 2.5
else:
    modifier[detail.identifier] = 2.5
noise_material = bpy.data.materials.new("Noise Fabric")
noise_material.use_nodes = True
shader_tree = noise_material.node_tree
noise = shader_tree.nodes.new("ShaderNodeTexNoise")
shader_tree.links.new(noise.outputs["Fac"], shader_tree.nodes["Principled BSDF"].inputs["Base Color"])
procedural.data.materials.append(noise_material)
bpy.ops.mesh.primitive_cube_add(size=1)
pair = bpy.context.object
pair.name = "Shared Base"
pair.location = (64, 20, 8)
twin = pair.copy()
twin.data = pair.data
twin.name = "Shared Instance"
twin.location = (-84, -16, 4)
bpy.context.scene.collection.objects.link(twin)
bpy.ops.object.empty_add()
bpy.context.object.name = "Marker"
bpy.ops.object.camera_add()
bpy.context.object.name = "Source Camera"
bpy.ops.object.light_add(type="POINT")
bpy.context.object.name = "Source Light"
bpy.ops.wm.save_as_mainfile(filepath=str(root / "fixture.blend"))
