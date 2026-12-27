"""UE のプロジェクトの素材・Blueprint・マップを、エンジンの取り込みが読める形で書き出す。

UE のエディターでしか読めないため Python で書く。プロジェクトの素材は変えない。
使い方: UnrealEditor-Cmd <uproject> -run=pythonscript -script=<このファイルの絶対パス> -AllowCommandletRendering
環境変数:
  AIGE_UNREAL_OUT    書き出し先。素材の場所（/Game/...）と同じ並びでフォルダーを作る。
  AIGE_UNREAL_KINDS  書き出す種類（コンマ区切り）。text, parts, timeline, template, level, view, ground, stream, material, map, mesh, skeletal, anim, texture, sound, collision, collection, animinfo, morph, rig
  AIGE_UNREAL_ONLY   この文字で始まる場所だけを書き出す（省略すると全部）。
  AIGE_UNREAL_LIST   パッケージ名を 1 行ずつ書いたファイル。/Game の外にある、使っている素材だけを書き出すときに使う。
途中で落ちても、もう一度動かせば続きから進む。落ちた素材は failed.txt に残して飛ばす。
"""
import hashlib
import json
import os
import re
import shutil
import traceback

import unreal

OUT = os.environ["AIGE_UNREAL_OUT"]
KINDS = os.environ["AIGE_UNREAL_KINDS"].split(",")
ONLY = os.environ.get("AIGE_UNREAL_ONLY", "/Game")
LIST = os.environ.get("AIGE_UNREAL_LIST")
MARK = os.path.join(OUT, "_working_" + "_".join(KINDS) + ".txt")
FAILED = os.path.join(OUT, "failed.txt")

# text は、中身を UE の文字の形（T3D）で書き出す種類。Blueprint のノードとつながり、材質の式、粒子の設定などが入る。
MODELS = {"mesh": {"StaticMesh"}, "skeletal": {"SkeletalMesh"}, "anim": {"AnimSequence"}}
MATERIALS = {"Material", "MaterialInstanceConstant"}
# 図を持ち、ほかの図から使われる種類。
GRAPHS = MATERIALS | {"MaterialFunction", "MaterialFunctionInstance", "MaterialParameterCollection"}
IMAGES = {"Texture2D", "TextureCube", "Texture2DArray", "VolumeTexture"}
BLUEPRINTS = {"Blueprint", "WidgetBlueprint", "AnimBlueprint", "ControlRigBlueprint"}
SKIP_TEXT = set().union(*MODELS.values()) | IMAGES | {"World", "SoundWave", "MapBuildDataRegistry", "ObjectRedirector", "GeometryCollection",
                                                       "GroomAsset", "GroomBindingAsset", "VolumeTexture", "Texture2DArray", "FontFace", "ChaosCacheCollection"}


def note(path, text):
    with open(path, "a", encoding="utf-8") as file:
        file.write(text + "\n")


def failed_before():
    if not os.path.exists(FAILED):
        return set()
    with open(FAILED, encoding="utf-8") as file:
        return {line.split("\t")[0] for line in file if line.strip()}


def target(package, extension):
    path = os.path.join(OUT, *package.strip("/").split("/")) + extension
    os.makedirs(os.path.dirname(path), exist_ok=True)
    return path


def run_task(asset, path, exporter=None, options=None):
    task = unreal.AssetExportTask()
    task.object = asset
    task.filename = path
    task.automated = True
    task.prompt = False
    task.replace_identical = True
    task.selected = False
    if exporter is not None:
        task.exporter = exporter
    if options is not None:
        task.options = options
    if not unreal.Exporter.run_asset_export_task(task):
        raise RuntimeError("; ".join(str(error) for error in task.errors) or "書き出せない")


def model_options(bake=False):
    options = unreal.GLTFExportOptions()
    options.set_editor_property("export_uniform_scale", 0.01)
    options.set_editor_property("bake_material_inputs", unreal.GLTFMaterialBakeMode.SIMPLE if bake else unreal.GLTFMaterialBakeMode.DISABLED)
    options.set_editor_property("export_vertex_colors", True)
    options.set_editor_property("export_preview_mesh", False)
    # 材質は別に書き出す。形のファイルには、どの面がどの材質の番かだけを残す。
    options.set_editor_property("default_level_of_detail", 0)
    return options


def build_full_detail(mesh):
    """細かい形のまま描く決まり（Nanite）の形は、ふつうに書き出すと、粗い代用品になる。決まりを切って、元の細かさの形を作り直す。素材は保存しない。"""
    if not isinstance(mesh, unreal.StaticMesh):
        return
    editor = unreal.get_editor_subsystem(unreal.StaticMeshEditorSubsystem)
    settings = editor.get_nanite_settings(mesh)
    if settings.get_editor_property("enabled"):
        settings.set_editor_property("enabled", False)
        editor.set_nanite_settings(mesh, settings, True)


def export_model(mesh, path):
    """形と、面の組ごとの材質の番号、元の材質。面の組は、書き出した形の primitives と同じ順。"""
    build_full_detail(mesh)
    run_task(mesh, path, options=model_options())
    if isinstance(mesh, unreal.StaticMesh):
        slots = mesh.get_editor_property("static_materials")
        editor = unreal.get_editor_subsystem(unreal.StaticMeshEditorSubsystem)
        sections = [editor.get_lod_material_slot(mesh, 0, index) for index in range(mesh.get_num_sections(0))]
    else:
        slots = mesh.get_editor_property("materials")
        editor = unreal.get_editor_subsystem(unreal.SkeletalMeshEditorSubsystem)
        sections = [editor.get_lod_material_slot(mesh, 0, index) for index in range(editor.get_num_sections(mesh, 0))]
    row = {"slots": [{"name": str(slot.get_editor_property("material_slot_name")), "material": path_of(slot.get_editor_property("material_interface"))} for slot in slots], "sections": sections}
    if isinstance(mesh, unreal.SkeletalMesh):
        row["skeleton"] = path_of(mesh.get_editor_property("skeleton"))
    with open(path[:-len(".glb")] + ".mesh.json", "w", encoding="utf-8") as file:
        json.dump(row, file, ensure_ascii=False)


def export_material(material, path):
    """材質を、色・粗さと金属・法線・光る色の画像と値に焼く。元の材質の種類（半透明など）も残す。"""
    run_task(material, path, options=model_options(bake=True))
    base = material.get_base_material()
    row = {"path": path_of(material), "base": path_of(base), "blend": str(material.get_blend_mode()) if hasattr(material, "get_blend_mode") else str(base.get_editor_property("blend_mode")),
           "domain": str(base.get_editor_property("material_domain")), "shading": str(base.get_editor_property("shading_model")), "twoSided": base.get_editor_property("two_sided")}
    row["parameters"] = parameters_of(material)
    with open(path[:-len(".gltf")] + ".material.json", "w", encoding="utf-8") as file:
        json.dump(row, file, ensure_ascii=False)


def parameters_of(material):
    library = unreal.MaterialEditingLibrary
    row = {"scalar": {}, "vector": {}, "texture": {}}
    dynamic = isinstance(material, unreal.MaterialInstanceDynamic)
    constant = isinstance(material, unreal.MaterialInstanceConstant)
    for name in library.get_scalar_parameter_names(material):
        value = material.get_scalar_parameter_value(name) if dynamic else library.get_material_instance_scalar_parameter_value(material, name) if constant else library.get_material_default_scalar_parameter_value(material, name)
        row["scalar"][str(name)] = value
    for name in library.get_vector_parameter_names(material):
        value = material.get_vector_parameter_value(name) if dynamic else library.get_material_instance_vector_parameter_value(material, name) if constant else library.get_material_default_vector_parameter_value(material, name)
        row["vector"][str(name)] = [value.r, value.g, value.b, value.a]
    for name in library.get_texture_parameter_names(material):
        value = material.get_texture_parameter_value(name) if dynamic else library.get_material_instance_texture_parameter_value(material, name) if constant else library.get_material_default_texture_parameter_value(material, name)
        row["texture"][str(name)] = path_of(value)
    return row


def material_name(material):
    """素材の材質は、その場所。動いている間に作られた材質は、親と値から決めた名前にし、初めて見た値なら焼く。"""
    if material is None:
        return None
    if not isinstance(material, unreal.MaterialInstanceDynamic):
        return path_of(material)
    parent = material.get_editor_property("parent")
    if isinstance(parent, unreal.MaterialInstanceDynamic):
        return material_name(parent)
    values = parameters_of(material)
    key = hashlib.sha1((str(path_of(parent)) + json.dumps(values, sort_keys=True)).encode("utf-8")).hexdigest()[:12]
    package = "/Dynamic/" + str(parent.get_name()) + "_" + key
    path = target(package, ".gltf")
    if not os.path.exists(path):
        try:
            export_material(material, path)
        except Exception as error:
            note(FAILED, package + "\t" + str(error).replace("\n", " ")[:300])
            return path_of(parent)
    return package + "." + str(parent.get_name())


def vector(value):
    return [value.x, value.y, value.z]


def transform(value):
    rotation = value.rotation
    return {"location": vector(value.translation), "rotation": [rotation.x, rotation.y, rotation.z, rotation.w], "scale": vector(value.scale3d)}


def path_of(value):
    return value.get_path_name() if value is not None else None


def component_row(component):
    row = {"name": component.get_name(), "class": path_of(component.get_class())}
    if isinstance(component, unreal.SceneComponent):
        row["world"] = transform(component.get_world_transform())
        row["visible"] = component.is_visible()
        parent = component.get_attach_parent()
        row["parent"] = parent.get_name() if parent is not None else None
    if isinstance(component, unreal.StaticMeshComponent):
        row["mesh"] = path_of(component.get_editor_property("static_mesh"))
        row["collision"] = str(component.get_collision_enabled())
    if isinstance(component, unreal.InstancedStaticMeshComponent):
        row["instances"] = [transform(component.get_instance_transform(index, True)) for index in range(component.get_instance_count())]
    if isinstance(component, unreal.SkeletalMeshComponent):
        row["mesh"] = path_of(component.get_skeletal_mesh_asset())
    if isinstance(component, unreal.MeshComponent):
        row["materials"] = [material_name(material) for material in component.get_materials()]
    if isinstance(component, unreal.LightComponent):
        color = component.get_light_color()
        row["light"] = {"intensity": component.get_editor_property("intensity"), "color": [color.r, color.g, color.b],
                        "shadows": component.get_editor_property("cast_shadows")}
        for name in ("attenuation_radius", "inner_cone_angle", "outer_cone_angle", "source_width", "source_height", "source_radius", "soft_source_radius", "source_length", "intensity_units", "temperature", "use_temperature"):
            try:
                value = component.get_editor_property(name)
                row["light"][name] = value if isinstance(value, (int, float, bool)) else str(value)
            except Exception:
                pass
    if isinstance(component, unreal.TextRenderComponent):
        color = component.get_editor_property("text_render_color")
        row["text"] = {"value": str(component.get_editor_property("text")), "size": component.get_editor_property("world_size"), "color": [color.r, color.g, color.b, color.a]}
    return row


def export_map(package):
    if not unreal.EditorLoadingAndSavingUtils.load_map(package):
        raise RuntimeError("マップを開けない")
    actors = unreal.get_editor_subsystem(unreal.EditorActorSubsystem).get_all_level_actors()
    rows = []
    for actor in actors:
        parent = actor.get_attach_parent_actor()
        rows.append({"name": actor.get_name(), "label": actor.get_actor_label(), "class": path_of(actor.get_class()), "level": actor.get_outer().get_path_name(),
                     "world": transform(actor.get_actor_transform()), "parent": parent.get_name() if parent is not None else None,
                     "components": [component_row(component) for component in actor.get_components_by_class(unreal.ActorComponent)]})
    world = unreal.get_editor_subsystem(unreal.UnrealEditorSubsystem).get_editor_world()
    run_task(world, target(package, ".t3d"), unreal.LevelExporterT3D())
    with open(target(package, ".map.json"), "w", encoding="utf-8") as file:
        json.dump(rows, file, ensure_ascii=False)
    mode = world.get_world_settings().get_editor_property("default_game_mode")
    with open(target(package, ".world.json"), "w", encoding="utf-8") as file:
        json.dump({"gameMode": path_of(mode) if mode is not None else ""}, file, ensure_ascii=False)
    return len(rows)


def text_of(value):
    path = os.path.join(OUT, "_part.t3d")
    run_task(value, path, unreal.ObjectExporterT3D())
    with open(path, "rb") as file:
        data = file.read()
    os.remove(path)
    return data.decode("utf-16") if data[:2] in (b"\xff\xfe", b"\xfe\xff") else data.decode("utf-8")


def export_parts(blueprint, path):
    """Blueprint が持つ部品の木と、既定値。部品の値は、既定と違う物だけが文字で入る。"""
    system = unreal.get_engine_subsystem(unreal.SubobjectDataSubsystem)
    library = unreal.SubobjectDataBlueprintFunctionLibrary
    rows = []
    names = {}
    for handle in system.k2_gather_subobject_data_for_blueprint(blueprint):
        data = library.get_data(handle)
        value = library.get_object_for_blueprint(data, blueprint)
        if value is None or not isinstance(value, unreal.ActorComponent) or str(value.get_name()) in names:
            continue
        name = str(library.get_variable_name(data))
        names[str(value.get_name())] = name
        parent = library.get_object_for_blueprint(library.get_data(library.get_parent_handle(data)), blueprint) if library.is_handle_valid(library.get_parent_handle(data)) else None
        row = {"name": name, "object": str(value.get_name()), "class": path_of(value.get_class()),
               "parent": names.get(str(parent.get_name())) if isinstance(parent, unreal.ActorComponent) else None,
               "inherited": library.is_inherited_component(data), "native": library.is_native_component(data)}
        if isinstance(value, unreal.SceneComponent):
            row["relative"] = {"location": vector(value.get_editor_property("relative_location")),
                               "rotation": [getattr(value.get_editor_property("relative_rotation").quaternion(), axis) for axis in "xyzw"],
                               "scale": vector(value.get_editor_property("relative_scale3d"))}
            row["socket"] = str(value.get_attach_socket_name())
        # 値の読み方は、マップの部品と同じにする。
        for key, item in component_row(value).items():
            if key not in ("name", "class", "world", "parent"):
                row[key] = item
        row["values"] = text_of(value)
        rows.append(row)
    defaults = unreal.get_default_object(blueprint.generated_class())
    with open(path, "w", encoding="utf-8") as file:
        json.dump({"parent": path_of(unreal.BlueprintEditorLibrary.get_blueprint_parent_class(blueprint)) if hasattr(unreal.BlueprintEditorLibrary, "get_blueprint_parent_class") else None,
                   "components": rows, "defaults": text_of(defaults)}, file, ensure_ascii=False)


def export_director(sequence, path):
    """時間割の中に書いた図の、変数の既定値。図が無ければ、既定値も空にする。"""
    package = str(sequence.get_outermost().get_name())
    name = package.rsplit("/", 1)[-1]
    kind = unreal.load_object(None, "%s.%s_DirectorBP_C" % (package, name))
    values = "" if kind is None else text_of(unreal.get_default_object(kind))
    with open(path, "w", encoding="utf-8") as file:
        json.dump({"components": [], "defaults": values}, file, ensure_ascii=False)


def export_timelines(blueprint, path):
    """時間軸の設定と曲線。Blueprint の文字の書き出しには、名前だけが入っている。"""
    with open(path[:-len(".timelines.json")] + ".t3d", "rb") as file:
        data = file.read()
    text = data.decode("utf-16") if data[:2] == b"\xff\xfe" else data.decode("utf-8", "replace")
    write_timelines(text, str(blueprint.get_outermost().get_name()), path)


def write_timelines(text, package, path):
    rows = []
    for name in re.findall(r"^ *Timelines\(\d+\)=\"[^']*'([^']*)'\"", text, re.M):
        holder, inner = name.split(":", 1)
        holder = package + "." + holder.split(".")[-1]
        # 名前に「/」があると、場所の文字からは読めない。持ち主を読んでから、その中を名前で探す。
        template = unreal.find_object(unreal.load_object(None, holder), inner) if "/" in inner else unreal.load_object(None, holder + ":" + inner)
        if template is None:
            raise RuntimeError("時間軸が無い：" + name)
        row = {"name": inner, "text": text_of(template), "curves": {}}
        for curve in set(re.findall(r"Curve(?:Float|Vector|LinearColor)?='?\"?(?:/Script/Engine\.Curve\w+')?([^'\",)]+)", row["text"])):
            found = unreal.load_object(None, curve if curve.startswith("/") else package + "." + curve)
            if found is not None:
                row["curves"][curve] = text_of(found)
        rows.append(row)
    if rows or not path.endswith(".level.timelines.json"):
        with open(path, "w", encoding="utf-8") as file:
            json.dump(rows, file, ensure_ascii=False)


def export_templates(blueprint, path):
    """図の中の「部品を足す」が使う、部品のひな形。マップの書き出しには、ひな形と違う値しか入っていない。"""
    with open(path[:-len(".templates.json")] + ".t3d", "rb") as file:
        data = file.read()
    text = data.decode("utf-16") if data[:2] == b"\xff\xfe" else data.decode("utf-8", "replace")
    package = str(blueprint.get_outermost().get_name())
    rows = {}
    for holder, name in re.findall(r"^   ComponentTemplates\(\d+\)=\"[^']*'([^':]*):([^']*)'\"", text, re.M):
        template = unreal.load_object(None, package + "." + holder.split(".")[-1] + ":" + name)
        if template is None:
            raise RuntimeError("ひな形が無い：" + name)
        rows[name] = text_of(template)
    if rows:
        with open(path, "w", encoding="utf-8") as file:
            json.dump(rows, file, ensure_ascii=False)


def export_level(package, path):
    """マップに直に書かれた Blueprint。"""
    if not unreal.EditorLoadingAndSavingUtils.load_map(package):
        raise RuntimeError("マップを開けない")
    name = package.split("/")[-1]
    blueprint = unreal.find_object(None, f"{package}.{name}:PersistentLevel.{name}")
    text = "" if blueprint is None else text_of(blueprint)
    with open(path, "w", encoding="utf-8") as file:
        file.write(text)
    write_timelines(text.replace("\r", ""), package, path[:-len(".t3d")] + ".timelines.json")


def read_flag(value):
    """同じ名前の項目と関数がある物は、版によって、値か関数のどちらかが返る。"""
    return bool(value() if callable(value) else value)


def export_streams(package, path):
    """マップが出し入れする、ほかのマップ。始めから要る物と、置き方も書く。"""
    if not unreal.EditorLoadingAndSavingUtils.load_map(package):
        raise RuntimeError("マップを開けない")
    rows = []
    for stream in unreal.ObjectIterator(unreal.LevelStreaming):
        if not stream.get_path_name().startswith(package + "."):
            continue
        always = isinstance(stream, unreal.LevelStreamingAlwaysLoaded)
        rows.append({"map": str(stream.get_editor_property("world_asset").get_path_name()).split(".")[0], "always": always, "world": transform(stream.get_editor_property("level_transform")),
                     "loaded": always or read_flag(stream.should_be_loaded), "visible": always or read_flag(stream.should_be_visible)})
    with open(path, "w", encoding="utf-8") as file:
        json.dump(rows, file, ensure_ascii=False)


def export_ground(package, path):
    """分けて読み込む地形の区画。UE は、マップの文字の書き出しからこの区画だけを除くので、1 つずつ書く。"""
    if not unreal.EditorLoadingAndSavingUtils.load_map(package):
        raise RuntimeError("マップを開けない")
    actors = unreal.get_editor_subsystem(unreal.EditorActorSubsystem).get_all_level_actors()
    texts = [text_of(actor) for actor in actors if actor.get_class().get_name() == "LandscapeStreamingProxy"]
    with open(path, "w", encoding="utf-8") as file:
        file.write("\n".join(texts))


def export_animation_facts(asset, path):
    """動き 1 つの、形の素材に入らない情報。足し合わせ用の動きか、その元の姿勢、速さ、途中の知らせ、曲線。"""
    library = unreal.AnimationLibrary
    row = {"length": library.get_sequence_length(asset)}
    for name in ("additive_anim_type", "ref_pose_type", "ref_frame_index", "ref_pose_seq", "rate_scale", "loop", "enable_root_motion", "force_root_lock"):
        try:
            value = asset.get_editor_property(name)
        except Exception:
            continue
        if isinstance(value, unreal.Object):
            value = value.get_path_name()
        row[name] = value if value is None or isinstance(value, (bool, int, float, str)) else str(value)
    row["notifies"] = []
    for event in library.get_animation_notify_events(asset):
        row["notifies"].append({
            "name": str(event.get_editor_property("notify_name")), "time": library.get_anim_notify_event_trigger_time(event),
            "text": event.export_text(),
        })
    row["curves"] = {}
    for name in library.get_animation_curve_names(asset, unreal.RawCurveTrackTypes.RCT_FLOAT):
        times, values = library.get_float_keys(asset, name)
        row["curves"][str(name)] = [[times[index], values[index]] for index in range(len(times))]
    with open(path, "w", encoding="utf-8") as file:
        json.dump(row, file, ensure_ascii=False)


def export_view(package, path):
    """始めの場所から見た絵。取り込んだ場面と見比べるために使う。AIGE_UNREAL_EYE に「X,Y,Z,Pitch,Yaw」（cm と度）を書くと、その場所から撮る。"""
    if not unreal.EditorLoadingAndSavingUtils.load_map(package):
        raise RuntimeError("マップを開けない")
    editor = unreal.get_editor_subsystem(unreal.EditorActorSubsystem)
    eye = os.environ.get("AIGE_UNREAL_EYE")
    if eye:
        x, y, z, pitch, yaw = (float(value) for value in eye.split(","))
        place, turn = unreal.Vector(x, y, z), unreal.Rotator(roll=0, pitch=pitch, yaw=yaw)
    else:
        start = next((actor for actor in editor.get_all_level_actors() if isinstance(actor, unreal.PlayerStart)), None)
        place = start.get_actor_location() if start else unreal.Vector(0, 0, 200)
        turn = unreal.Rotator(roll=0, pitch=0, yaw=start.get_actor_rotation().yaw if start else 0)
    world = unreal.get_editor_subsystem(unreal.UnrealEditorSubsystem).get_editor_world()
    capture = editor.spawn_actor_from_class(unreal.SceneCapture2D, place, turn)
    component = capture.capture_component2d
    image = unreal.RenderingLibrary.create_render_target2d(world, 1600, 900, unreal.TextureRenderTargetFormat.RTF_RGBA8_SRGB)
    component.set_editor_property("texture_target", image)
    component.set_editor_property("capture_source", unreal.SceneCaptureSource.SCS_FINAL_COLOR_LDR)
    component.set_editor_property("fov_angle", 90)
    component.set_editor_property("capture_every_frame", False)
    component.set_editor_property("always_persist_rendering_state", True)
    # 形と材質の準備が終わる前に撮ると、何も写らない。
    unreal.SystemLibrary.execute_console_command(world, "r.Nanite 0")
    unreal.AutomationLibrary.finish_loading_before_screenshot()
    # 影や間接光は、何枚か重ねて落ち着く。
    for _ in range(48):
        component.capture_scene()
    unreal.RenderingLibrary.export_render_target(world, image, os.path.dirname(path), os.path.basename(path))
    editor.destroy_actor(capture)


def export_morphs(mesh, path):
    """形の差分（モーフ）の名前。形のファイルには名前が入らないので、同じ並びで残す。"""
    with open(path, "w", encoding="utf-8") as file:
        json.dump([str(name) for name in mesh.get_all_morph_target_names()], file, ensure_ascii=False)


def export_rig(blueprint, path):
    """骨を操る図（ControlRig）の、骨・つまみ・空の節・曲線の並び。文字の書き出しに入らないので、別に書く。"""
    hierarchy = blueprint.get_editor_property("hierarchy")
    rows = []
    for key in hierarchy.get_all_keys(True):
        kind = str(key.type).split(".")[-1].split(":")[0]
        row = {"type": kind, "name": str(key.name)}
        if kind != "CURVE":
            row["local"] = transform(hierarchy.get_local_transform(key, True))
            row["global"] = transform(hierarchy.get_global_transform(key, True))
            row["parents"] = [{"type": str(parent.type).split(".")[-1].split(":")[0], "name": str(parent.name)} for parent in hierarchy.get_parents(key, False)]
            if len(row["parents"]) > 1:
                row["weights"] = [weight.export_text() for weight in hierarchy.get_parent_weight_array(key, True)]
        if kind == "CONTROL":
            row["offset"] = transform(hierarchy.get_global_control_offset_transform(key, True))
            row["settings"] = hierarchy.get_control_settings(key).export_text()
            row["value"] = hierarchy.get_control_value(key, unreal.RigControlValueType.INITIAL).export_text()
            row["shape"] = transform(hierarchy.get_local_control_shape_transform(key, True))
        rows.append(row)
    # つまみの形の一覧。後ろの物ほど優先される。
    for library in blueprint.get_editor_property("shape_libraries"):
        rows.append({"type": "LIBRARY", "name": path_of(library)})
    with open(path, "w", encoding="utf-8") as file:
        json.dump(rows, file, ensure_ascii=False)


def export_collision(mesh, path):
    """形に付いた、当たりの簡単な形（箱・球・カプセル・凸の形）。物理で動く物と、歩く人が当たる物に使う。"""
    setup = mesh.get_editor_property("body_setup")
    with open(path, "w", encoding="utf-8") as file:
        json.dump({"text": text_of(setup) if setup is not None else ""}, file, ensure_ascii=False)


def export_collection(asset, path):
    """砕ける物（GeometryCollection）。破片をたがいに離して並べた 1 つの形として書き出し、離した量を残す。取り込む道具が、破片ごとに分けて戻す。"""
    editor = unreal.get_editor_subsystem(unreal.EditorActorSubsystem)
    actor = editor.spawn_actor_from_class(unreal.GeometryCollectionActor, unreal.Vector(0, 0, 0))
    try:
        component = actor.get_component_by_class(unreal.GeometryCollectionComponent)
        component.set_rest_collection(asset, True)
        rest = list(component.get_initial_local_rest_transforms())
        bounds = component.get_local_bounds()
        spacing = max(100.0, 4 * max(abs(value) for value in vector(bounds.min) + vector(bounds.max)))
        side = 1
        while side ** 3 < len(rest):
            side += 1
        moved = []
        for index, item in enumerate(rest):
            offset = unreal.Vector(index % side * spacing, index // side % side * spacing, index // side // side * spacing)
            moved.append(unreal.Transform(location=item.translation + offset, rotation=item.rotation.rotator(), scale=item.scale3d))
        component.set_local_rest_transforms(moved, True)
        mesh = unreal.DynamicMesh()
        options = unreal.GeometryScriptCopyMeshFromComponentOptions()
        result = unreal.GeometryScript_SceneUtils.copy_mesh_from_component(component, mesh, options, False)
        print("AIGE_COLLECTION", path_of(asset), len(rest), result)
        extents = [component.get_mass_and_extents(index) for index in range(len(rest))]
        # 作った形は、保存しない。
        package = "/Game/_aige/" + asset.get_name() + "_" + hashlib.sha1(path.encode("utf-8")).hexdigest()[:8]
        made = unreal.GeometryScript_NewAssetUtils.create_new_static_mesh_asset_from_mesh(mesh, package, unreal.GeometryScriptCreateNewStaticMeshAssetOptions())
        made = made[0] if isinstance(made, tuple) else made
        run_task(made, path, options=model_options())
        row = {"rest": [transform(item) for item in rest], "side": side, "spacing": spacing, "levels": [component.get_initial_level(index) for index in range(len(rest))],
               "root": component.get_root_index(), "mass": [item[0] for item in extents],
               "boxes": [[vector(item[1].min), vector(item[1].max)] for item in extents],
               "materials": [path_of(item) for item in asset.get_editor_property("materials")]}
        for name in ("damage_threshold", "damage_model", "enable_clustering", "max_cluster_level", "mass", "mass_as_density", "minimum_mass_clamp", "size_specific_data", "enable_nanite"):
            try:
                row[name] = str(asset.get_editor_property(name))
            except Exception:
                pass
        with open(path[:-len(".glb")] + ".collection.json", "w", encoding="utf-8") as file:
            json.dump(row, file, ensure_ascii=False)
        unreal.EditorAssetLibrary.delete_loaded_asset(made)
    finally:
        editor.destroy_actor(actor)


def listed():
    registry = unreal.AssetRegistryHelpers.get_asset_registry()
    registry.search_all_assets(True)
    if LIST is None:
        yield from registry.get_assets_by_path("/Game", recursive=True)
        return
    with open(LIST, encoding="utf-8") as file:
        for line in file:
            if line.strip().endswith("+"):
                yield from with_parts(registry, line.strip()[:-1])
            elif line.strip():
                yield from registry.get_assets_by_package_name(line.strip())


def with_parts(registry, package):
    """材質 1 つと、その図が使う親の材質・関数・値の集まり。一覧の行の終わりに + を付けると、こちらになる。"""
    waiting, seen = [package], set()
    while waiting:
        now = waiting.pop()
        if now in seen or now.startswith("/Script/"):
            continue
        seen.add(now)
        found = list(registry.get_assets_by_package_name(now))
        if any(str(data.asset_class_path.asset_name) in GRAPHS for data in found):
            yield from found
            waiting += [str(name) for name in registry.get_dependencies(now, unreal.AssetRegistryDependencyOptions()) or []]


def export_texture(asset, path):
    base = path[:-len(".dds")]
    if asset.get_editor_property("srgb") is False:
        with open(base + ".image.json", "w", encoding="utf-8") as output:
            json.dump({"srgb": False}, output)
    for extension in (".png", ".hdr", ".dds", ".jpg", ".tga"):
        try:
            return run_task(asset, base + extension)
        except RuntimeError:
            pass
    draw_texture(asset, base + ".png")


def draw_texture(asset, path):
    """元の絵をファイルに直せない画像（成分の数や精度が特別な物）は、画像へ描いてから書き出す。"""
    world = unreal.get_editor_subsystem(unreal.UnrealEditorSubsystem).get_editor_world()
    formats, size = unreal.TextureRenderTargetFormat, (asset.blueprint_get_size_x(), asset.blueprint_get_size_y())
    kind = formats.RTF_RGBA8_SRGB if asset.get_editor_property("srgb") else formats.RTF_RGBA8
    target = unreal.RenderingLibrary.create_render_target2d(world, size[0], size[1], kind)
    unreal.AutomationLibrary.finish_loading_before_screenshot()
    canvas, _, context = unreal.RenderingLibrary.begin_draw_canvas_to_render_target(world, target)
    canvas.draw_texture(asset, unreal.Vector2D(0, 0), unreal.Vector2D(*size), unreal.Vector2D(0, 0), unreal.Vector2D(1, 1), unreal.LinearColor(1, 1, 1, 1), unreal.BlendMode.BLEND_OPAQUE)
    unreal.RenderingLibrary.end_draw_canvas_to_render_target(world, context)
    unreal.RenderingLibrary.export_render_target(world, target, os.path.dirname(path), os.path.basename(path))
    if not os.path.exists(path):
        raise RuntimeError("画像へ描いても書き出せない：" + path)


def run_model(asset, path):
    run_task(asset, path, options=model_options())


def jobs():
    for data in listed():
        package, kind = str(data.package_name), str(data.asset_class_path.asset_name)
        if LIST is None and not package.startswith(ONLY) or "/__External" in package:
            continue
        for name, classes in MODELS.items():
            if name in KINDS and kind in classes:
                yield package, data, ".glb", run_model if name == "anim" else export_model
        if "material" in KINDS and kind in MATERIALS:
            yield package, data, ".gltf", export_material
        if "texture" in KINDS and kind in IMAGES:
            extension = ".png" if kind == "Texture2D" else ".hdr"
            if not os.path.exists(target(package, extension)):
                # 小数の画像などは PNG にできない。元の値のまま残せる形式で書き、取り込む道具が直す。
                yield package, data, ".dds", export_texture
        if "animinfo" in KINDS and kind == "AnimSequence":
            yield package, data, ".anim.json", export_animation_facts
        if "morph" in KINDS and kind == "SkeletalMesh":
            yield package, data, ".morph.json", export_morphs
        if "rig" in KINDS and kind == "ControlRigBlueprint":
            yield package, data, ".rig.json", export_rig
        if "collision" in KINDS and kind == "StaticMesh":
            yield package, data, ".collision.json", export_collision
        if "collection" in KINDS and kind == "GeometryCollection":
            yield package, data, ".glb", export_collection
        if "sound" in KINDS and kind == "SoundWave":
            yield package, data, ".wav", lambda asset, path: run_task(asset, path)
        if "parts" in KINDS and kind in BLUEPRINTS:
            yield package, data, ".parts.json", export_parts
        if "parts" in KINDS and kind == "LevelSequence":
            yield package, data, ".director.json", export_director
        if "template" in KINDS and kind == "Blueprint":
            yield package, data, ".templates.json", export_templates
        if "timeline" in KINDS and kind == "Blueprint":
            yield package, data, ".timelines.json", export_timelines
        if "level" in KINDS and kind == "World":
            yield package, None, ".level.t3d", export_level
        if "ground" in KINDS and kind == "World":
            yield package, None, ".ground.t3d", export_ground
        if "stream" in KINDS and kind == "World":
            yield package, None, ".stream.json", export_streams
        if "view" in KINDS and kind == "World":
            yield package, None, ".view.png", export_view
        if "map" in KINDS and kind == "World":
            yield package, None, ".map.json", lambda name, path: export_map(name)
        if "text" in KINDS and kind not in SKIP_TEXT:
            yield package, data, ".t3d", lambda asset, path: run_task(asset, path, unreal.ObjectExporterT3D())


def main():
    os.makedirs(os.path.join(OUT, "Config"), exist_ok=True)
    # 取り込みは、値の単位を決めるプロジェクトの設定（露出の単位など）も読む。
    shutil.copy(os.path.join(unreal.Paths.project_config_dir(), "DefaultEngine.ini"), os.path.join(OUT, "Config"))
    if os.path.exists(MARK):
        with open(MARK, encoding="utf-8") as file:
            note(FAILED, file.read().strip() + "\tUE が途中で落ちた")
        os.remove(MARK)
    broken = failed_before()
    done = failed = 0
    for package, data, extension, action in list(jobs()):
        path = target(package, extension)
        key = package + extension
        if key in broken or os.path.exists(path):
            continue
        with open(MARK, "w", encoding="utf-8") as file:
            file.write(key)
        try:
            action(package if data is None else data.get_asset(), path)
            done += 1
        except Exception as error:
            failed += 1
            note(FAILED, key + "\t" + str(error).replace("\n", " ")[:300])
            traceback.print_exc()
        if (done + failed) % 50 == 0:
            unreal.SystemLibrary.collect_garbage()
            unreal.log(f"AIGE_PROGRESS {done} {failed}")
    if os.path.exists(MARK):
        os.remove(MARK)
    unreal.log(f"AIGE_DONE {done} {failed}")


main()
