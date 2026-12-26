"""Turn a T-pose reference sheet into a rigged, textured character inside Blender.

blender --background --factory-startup --python-exit-code 1 --python character.py -- sheet SOURCE --work DIR
blender --background --factory-startup --python-exit-code 1 --python character.py -- build --work DIR
"""
import argparse
import json
import re
import sys
from pathlib import Path

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))

import bpy
import numpy as np

import check
import paint
import pixels
import rig as rigging
import shape
import sheet

DEFAULTS = {
    "name": "Character", "height": 1.6, "side_facing": "left",
    "mesh": None, "mesh_turn": 0, "retopology": "quad", "triangles": 20000,
    "texture": "project", "texture_size": 2048, "outline_pixels": 6, "colors": 0, "front_angle": 60,
    "rest_from": None, "extra_bones": [], "landmarks": {},
}


def write(path, value):
    path.write_text(json.dumps(value, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def make_sheet(options):
    work = Path(options.work)
    if (work / "character.json").exists() and not options.replace:
        raise ValueError("character.json が既にあります。作り直すなら --replace を付けてください。")
    order = options.order.split(",")
    if set(order) - {"front", "side", "back"} or len(set(order)) != len(order):
        raise ValueError("--order には front、side、back を左から順に並べてください。")
    views, notes = sheet.read_sheet(options.source, order, options.tolerance)
    folder = work / "views"
    folder.mkdir(parents=True, exist_ok=True)
    for name in ("front", "side", "back"):
        (folder / f"{name}.png").unlink(missing_ok=True)
    for name, image in views.items():
        pixels.save(folder / f"{name}.png", image)
    facing, lean = sheet.side_facing(views["side"])
    marks, doubts = rigging.find_landmarks(views["front"])
    if lean < 0.01:
        doubts.append("横向きの絵がどちらを向いているか分からない。side_facing を絵で決める。")
    check.landmark_picture(work / "landmarks.png", views["front"], marks)
    write(work / "character.json", DEFAULTS | {
        "name": options.name, "height": options.height, "side_facing": facing, "landmarks": marks})
    return {"切り分け": notes, "横の絵の向き": facing, "確認が必要": doubts}


def read_settings(work):
    given = json.loads((work / "character.json").read_text(encoding="utf-8"))
    unknown = sorted(set(given) - set(DEFAULTS))
    if unknown:
        raise ValueError("character.json に知らない項目があります: " + "、".join(unknown))
    settings = DEFAULTS | given
    missing = [name for name in ["center", *rigging.MIDDLE, *rigging.SIDED] if name not in settings["landmarks"]]
    if missing:
        raise ValueError("landmarks が足りません: " + "、".join(missing))
    if not re.fullmatch(r"[^\\/:*?\"<>|]+", settings["name"]):
        raise ValueError("name にはファイル名に使える文字だけを書いてください。")
    if settings["side_facing"] not in {"left", "right"}:
        raise ValueError("side_facing は left か right です。")
    if settings["texture"] not in {"project", "keep"}:
        raise ValueError("texture は project か keep です。")
    if not 45 <= settings["front_angle"] <= 80:
        raise ValueError("front_angle は 45 から 80 です。")
    return settings


def resolve(work, path):
    path = Path(path)
    return path if path.is_absolute() else work / path


def build(options):
    work = Path(options.work).resolve()
    settings = read_settings(work)
    name, height = settings["name"], float(settings["height"])
    images = {item.stem: pixels.load(item) for item in sorted((work / "views").glob("*.png"))
              if item.stem in {"front", "side", "back"}}
    marks, facing = settings["landmarks"], settings["side_facing"]
    check.landmark_picture(work / "landmarks.png", images["front"], marks)
    out, pictures = work / "out", work / "check"
    for folder in (out, pictures):
        folder.mkdir(exist_ok=True)
    for old in pictures.glob("*.png"):
        old.unlink()

    bpy.ops.wm.read_factory_settings(use_empty=True)
    if settings["mesh"]:
        obj = shape.read_model(resolve(work, settings["mesh"]))
    else:
        obj = shape.draft(images["front"], images["side"], facing, height)
    shape.place(obj, height, settings["mesh_turn"])
    shape.clean(obj, settings["retopology"], settings["triangles"], height)
    shape.place(obj, height, 0)
    obj.name = obj.data.name = name
    report = {"形の元": settings["mesh"] or "三面図の輪郭から起こした下書き"}

    if settings["texture"] == "project":
        shape.unwrap(obj)
        texture, uv = paint.project(obj, images, facing, settings["texture_size"], settings["outline_pixels"],
                                    settings["colors"], settings["front_angle"])
        path = out / f"{name}_BaseColor.png"
        pixels.save(path, texture)
        paint.set_material(obj, name, path)
        report["テクスチャ"] = uv
    elif not obj.data.uv_layers:
        raise ValueError("texture を keep にするには、形に UV が必要です。")

    points, (corners, _) = shape.vertices(obj), shape.triangles(obj)
    views = paint.make_views(images, facing, points)
    found, middle, outside = rigging.joints(obj, views["front"], marks)
    rig = rigging.skeleton(name, found, middle, settings["extra_bones"])
    unsolved = rigging.bind(obj, rig, height)

    form = check.measure_mesh(obj) | {"三角形": len(corners), "身長": round(float(np.ptp(points[:, 2])), 4)}
    form["体積"] = round(form["体積"], 5)
    weights = check.measure_weights(obj, rig) | {"熱の計算で決まらず距離で決めた頂点": unsolved}
    match = {label: {"輪郭の一致": round(check.overlap(view, points, corners), 3),
                     "縦横比のずれ": round(check.proportion(view), 3)} for label, view in views.items()}
    camera = check.Camera(obj, pictures)
    for label, direction in {"正面": (0, 1, 0), "左側": (-1, 0, 0), "背面": (0, -1, 0), "斜め": (-0.7, 1, -0.25)}.items():
        camera.take(label, direction)
    poses = check.measure_poses(obj, rig, camera)
    camera.contact_sheet(work / "check.png")
    camera.close()
    report |= {"形": form, "絵との一致": match, "骨": {"数": len(rig.data.bones), "体の外に出た関節": outside},
               "重み": weights, "曲げたとき": poses}

    # The .blend keeps the drawn T-pose as the source. Only the exported copy changes its rest pose.
    bpy.ops.wm.save_as_mainfile(filepath=str(out / f"{name}.blend"), compress=True)
    if settings["rest_from"]:
        rigging.rest_like(obj, rig, rigging.reference_directions(resolve(work, settings["rest_from"])))
        report["静止姿勢"] = "rest_from のモデルに腕と脚の向きを合わせた"
    else:
        report["静止姿勢"] = "絵のまま（Tポーズ）"
    glb = out / f"{name}.glb"
    shape.activate(obj)
    rig.select_set(True)
    bpy.ops.export_scene.gltf(filepath=str(glb), export_format="GLB", use_selection=True, export_skins=True,
                              export_animations=False, export_yup=True)

    problems = judge(report, settings)
    report["直すところ"] = problems
    report["出力"] = [str(item.relative_to(work)) for item in (glb, out / f"{name}.blend")]
    write(work / "report.json", report)
    return report


def judge(report, settings):
    problems = []

    def need(good, message):
        if not good:
            problems.append(message)

    form, weights = report["形"], report["重み"]
    need(form["穴のふちの辺"] == 0, "形に穴がある。")
    need(form["3 面以上が集まる辺"] == 0, "1 本の辺に 3 面以上が集まる所がある。")
    need(form["体積"] > 0, "面が裏返っている。")
    need(form["三角形"] <= settings["triangles"] * 1.1, "三角形が上限を超えている。")
    need(weights["重みの合計が 1 でない頂点"] == 0, "骨の重みが足りない頂点がある。")
    # On a short trunk one of the five spine bones may hold no vertices. Its neighbors carry the skin.
    idle = [bone for bone in weights["何も動かさない骨"] if not bone.startswith("spine_")]
    need(not idle, "何も動かさない骨がある: " + "、".join(idle))
    need(not report["骨"]["体の外に出た関節"], "体の外に出た関節がある: " + "、".join(report["骨"]["体の外に出た関節"]))
    for label, values in report["絵との一致"].items():
        need(values["輪郭の一致"] >= 0.9, f"{label} の輪郭が絵と合わない（{values['輪郭の一致']}）。")
        need(0.9 <= values["縦横比のずれ"] <= 1.1, f"{label} の幅と高さの比が絵と違う（{values['縦横比のずれ']} 倍）。")
    if "テクスチャ" in report:
        need(report["テクスチャ"]["UV の重なり"] < 0.005, "UV が重なっている。")
        need(report["テクスチャ"]["推測で塗った割合"] < 0.25, "絵に写っていない面が多い。色を目で確かめる。")
    for label, values in report["曲げたとき"].items():
        need(values["伸びた辺の割合"] < 0.003, f"「{label}」で皮が大きく伸びる（{values['3 倍以上に伸びた辺']} 本）。")
    return problems


def main():
    parser = argparse.ArgumentParser(prog="character.py")
    commands = parser.add_subparsers(dest="command", required=True)
    first = commands.add_parser("sheet")
    first.add_argument("source")
    first.add_argument("--name", default="Character")
    first.add_argument("--height", type=float, default=1.6)
    first.add_argument("--order", default="front,side,back")
    first.add_argument("--tolerance", type=float, default=0.06)
    first.add_argument("--replace", action="store_true")
    second = commands.add_parser("build")
    for command in (first, second):
        command.add_argument("--work", required=True)
    options = parser.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:])
    # Windows consoles default to a legacy code page.
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8")
    result = make_sheet(options) if options.command == "sheet" else build(options)
    print(json.dumps(result, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
