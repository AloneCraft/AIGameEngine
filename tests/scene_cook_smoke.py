"""場面の中に置いた場面が、経路の地図と割れた形にも入ることを確かめる。

入れ子で書いた場面と、同じ中身を平らに書いた場面から、同じ出力ができれば合格とする。
使い方: python tests/scene_cook_smoke.py [--no-build]
"""

import json
import os
import pathlib
import subprocess
import sys
import tempfile

ROOT = pathlib.Path(__file__).resolve().parents[1]
CLI = ROOT / "tools/Cook.Cli/Cook.Cli.csproj"
MODULES = {name: ROOT / f"plugins/{name}/Cook/{name}.Cook.csproj" for name in ("Navigation", "Destruction")}
TRANSFORM = "CSharpGameEngine.Entities.Transform"
COLLIDER = "CSharpGameEngine.Runtime.Physics.Collider"
BOUNDS = "CSharpGameEngine.Navigation.NavMeshBounds"
DESTRUCTIBLE = "CSharpGameEngine.Destruction.Destructible"
FOLDERS = {"Navigation": "Assets/Navigation", "Destruction": "Assets/Destruction"}


def vector(r: float, u: float, f: float) -> dict:
    return {"R": r, "U": u, "F": f}


def part(kind: str, **members: object) -> dict:
    return {"type": kind, "members": members}


def node(name: str, *components: dict, children: tuple = (), **extra: object) -> dict:
    return {"id": name, "name": name, "components": list(components), "children": list(children), **extra}


def box(name: str, at: tuple, half: tuple) -> dict:
    return node(name, part(TRANSFORM, Position=vector(*at)), part(COLLIDER, HalfExtents=vector(*half)))


def scene(name: str, root: dict, startup: bool = True) -> dict:
    document = {"schemaVersion": 3, "namespace": "Rooms", "className": name}
    if startup:
        document["startupOrder"] = 0
    return {**document, "root": root}


def output(project: subprocess.CompletedProcess) -> str:
    return project.stdout + project.stderr


def run(*command: object) -> subprocess.CompletedProcess:
    return subprocess.run([str(item) for item in command], cwd=ROOT, capture_output=True, text=True, encoding="utf-8", errors="replace")


def target(project: pathlib.Path) -> pathlib.Path:
    return pathlib.Path(run("dotnet", "msbuild", project, "-getProperty:TargetPath", "-p:Configuration=Release").stdout.strip())


def main() -> None:
    projects = [CLI, *MODULES.values()]
    if "--no-build" not in sys.argv:
        for project in projects:
            built = run("dotnet", "build", project, "-c", "Release", "-m:1", "-nologo", "-v:q")
            assert built.returncode == 0, output(built)[-4000:]
    cli, *modules = [target(project) for project in projects]
    dll = dict(zip(MODULES, modules))

    with tempfile.TemporaryDirectory(prefix="scene-cook-") as folder:
        def cook(case: str, plugin: str, name: str, scenes: dict) -> tuple:
            project = pathlib.Path(folder, case)
            for file, document in scenes.items():
                path = project / file
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text(json.dumps(document, ensure_ascii=False), encoding="utf-8")
            out = project / f"out-{plugin}-{name}"
            out.mkdir(parents=True)
            result = run("dotnet", cli, "cook", dll[plugin], project / f"Scenes/{name}.json", out, "--project", project)
            files = {path.name: path.read_bytes() for path in (out / FOLDERS[plugin]).glob("*")} if (out / FOLDERS[plugin]).is_dir() else {}
            return result, files

        floor = box("floor", (0, -0.5, 0), (6, 0.5, 6))
        bounds = node("bounds", part(TRANSFORM, Position=vector(0, 1, 0)), part(BOUNDS, Id="Room", HalfExtents=vector(6, 3, 6)))

        def wall_part(**members: object) -> dict:
            return scene("Wall", node("wall", part(TRANSFORM), part(COLLIDER, HalfExtents=vector(0.5, 2, 3)), **members), startup=False)

        # 置いた壁が、平らに書いた壁と同じ地図になる。壁の有る無しで地図が変わることも見る。
        flat = scene("Room", node("room", children=(floor, bounds, box("wall", (2, 1, 0), (0.5, 2, 3)))))
        bare = scene("Room", node("room", children=(floor, bounds)))
        placed = {"id": "w", "scene": "Rooms.Wall", "components": [part(TRANSFORM, Position=vector(2, 1, 0))]}
        nested = scene("Room", node("room", children=(floor, bounds, placed)))
        expected = cook("flat", "Navigation", "Room", {"Scenes/Room.json": flat})
        assert expected[0].returncode == 0 and expected[1], output(expected[0])
        without = cook("bare", "Navigation", "Room", {"Scenes/Room.json": bare})
        assert without[1] != expected[1], "壁の有る無しで、地図が変わらない"
        for case, where in (("nested", "Scenes/Wall.json"), ("plugin", "Plugins/Kit/Scenes/Wall.json")):
            result = cook(case, "Navigation", "Room", {"Scenes/Room.json": nested, where: wall_part()})
            assert result[0].returncode == 0, output(result[0])
            assert result[1] == expected[1], f"{case}: 置いた壁の地図が、平らに書いた地図と違う"

        # 領域ごと部品にした場面は、置いた側だけが書く。領域を外して置けば、置いた側は何も書かずに成功する。
        kit = scene("Kit", node("kit", children=(floor, bounds)), startup=False)
        user = scene("Room", {"id": "room", "scene": "Rooms.Kit", "children": [box("wall", (2, 1, 0), (0.5, 2, 3))]})
        files = {"Scenes/Room.json": user, "Scenes/Kit.json": kit}
        result = cook("kit", "Navigation", "Room", files)
        assert result[0].returncode == 0 and result[1] == expected[1], output(result[0])
        result = cook("kit", "Navigation", "Kit", files)
        assert result[0].returncode == 0 and not result[1], "部品の場面が、置いた側と同じ名前の地図を書いた"
        removed = scene("Room", {"id": "room", "scene": "Rooms.Kit", "overrides": [{"node": "bounds", "removeComponents": [BOUNDS]}]})
        files = {"Scenes/Room.json": removed, "Scenes/Kit.json": kit}
        result = cook("removed", "Navigation", "Room", files)
        assert result[0].returncode == 0 and not result[1], output(result[0])
        result = cook("removed", "Navigation", "Kit", files)
        assert result[0].returncode == 0 and result[1], "置いた側が書かない地図を、部品の場面も書かなかった"

        # 見つからない場面は、ビルドの誤りになる。地図では抜けたことを知らせる。
        result = cook("missing", "Navigation", "Room", {"Scenes/Room.json": nested})
        assert result[0].returncode == 0 and "NAV014" in output(result[0]), output(result[0])

        def crate(count: int, name: str) -> dict:
            return node("crate", part(TRANSFORM), part(COLLIDER, HalfExtents=vector(0.5, 0.5, 0.5)), part(DESTRUCTIBLE, FractureAsset=name, FragmentCount=count, Seed=3))

        # 置いた側で変えた割り方が、平らに書いた物と同じになる。
        expected = cook("cut", "Destruction", "Yard", {"Scenes/Yard.json": scene("Yard", node("yard", children=(crate(9, "Big"),)))})
        assert expected[0].returncode == 0 and expected[1], output(expected[0])
        changed = {"id": "c", "scene": "Rooms.Crate", "components": [part(DESTRUCTIBLE, FractureAsset="Big", FragmentCount=9)]}
        files = {"Scenes/Yard.json": scene("Yard", node("yard", children=(changed,))), "Scenes/Crate.json": scene("Crate", crate(4, "Small"), startup=False)}
        result = cook("change", "Destruction", "Yard", files)
        assert result[0].returncode == 0 and result[1] == expected[1], output(result[0])
        result = cook("change", "Destruction", "Crate", files)
        assert result[0].returncode == 0 and list(result[1]) == ["Small.cgefracture"], output(result[0])
        solid = {"id": "c", "scene": "Rooms.Crate", "removeComponents": [DESTRUCTIBLE]}
        files["Scenes/Yard.json"] = scene("Yard", node("yard", children=(solid,)))
        result = cook("solid", "Destruction", "Yard", files)
        assert result[0].returncode == 0 and not result[1], output(result[0])

        # 一覧で渡した入力は、1 つずつ渡したときと同じ物を書く。失敗した入力は最後に失敗として返し、ほかの入力は書き終える。
        project = pathlib.Path(folder, "change")
        broken = scene("Broken", node("broken"))
        (project / "Scenes/Broken.json").write_text(json.dumps(broken), encoding="utf-8")
        for names, code in ((("Crate", "Yard"), 0), (("Broken", "Crate", "Yard"), 1)):
            listed = project / "list.txt"
            listed.write_text("".join(f"{project / 'Scenes' / name}.json\n" for name in names), encoding="utf-8")
            out = project / f"out-list-{code}"
            result = run("dotnet", cli, "cook", dll["Destruction"], f"@{listed}", out, "--project", project)
            assert result.returncode == code and ("DST009" in output(result)) == bool(code), output(result)
            written = {path.name: path.read_bytes() for path in (out / FOLDERS["Destruction"]).glob("*")}
            alone = {path.name: path.read_bytes() for name in ("Crate", "Yard") for path in (project / f"out-Destruction-{name}" / FOLDERS["Destruction"]).glob("*")}
            assert written == alone and written, f"一覧で渡した結果が違う: {sorted(written)} / {sorted(alone)}"
    print("scene cook ok")


if __name__ == "__main__":
    main()
