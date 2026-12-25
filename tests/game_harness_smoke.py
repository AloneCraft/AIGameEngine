"""専用 CLI の外部契約を隔離したゲームで検証する。事前に Debug ビルドする。"""
import argparse
import json
from pathlib import Path
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
DLL = ROOT / "tools/GameHarness/bin/Debug/net10.0/GameHarness.dll"
SCENARIO = ROOT / "tools/GameHarness/examples/topdown.json"


def write(path, content):
    path.write_text(json.dumps(content, ensure_ascii=False), encoding="utf-8")
    return path


def run(games, *args, code=0):
    result = subprocess.run(["dotnet", DLL, *args, "--games", games], cwd=ROOT,
                            capture_output=True, encoding="utf-8", timeout=600)
    assert result.returncode == code, (args, result.returncode, result.stdout, result.stderr)
    data = json.loads(result.stdout)
    assert data["ok"] == (code == 0), data
    return data.get("result", data)


def editing(games):
    assets = games / "library"
    folder = assets / "TopDown/Assets"
    folder.mkdir(parents=True)
    meta = {"importer": "aige.gltf", "assetId": "door", "options": {"credit": "作者"}}
    original = write(folder / "door.glb.meta", meta)
    staged = run(games, "stage-assets", "TopDown", "--assets", assets)
    assert json.loads(original.read_bytes()) == meta
    assert json.loads((Path(staged["assets"]) / "TopDown/Assets/door.glb.meta").read_bytes()) == dict(
        meta, importer="cge.gltf")
    game = games / "Demo"
    (game / "Scenes").mkdir(parents=True)
    write(game / "game.json", {"template": "TopDown"})
    scene = "Scenes/Room.json"
    root = {"name": "扉", "id": "door", "components": [
        {"type": "Door", "members": {"Locked": True, "Title": "入口"}}]}
    write(game / scene, {"root": root})
    source = game / "Logic.cs"
    source.write_text("// before", encoding="utf-8")
    context = run(games, "context", "Demo")
    assert context["files"][-1]["entities"][0]["id"] == "door"
    node = run(games, "node", "Demo", scene, "door")
    assert node["node"]["name"] == "扉"
    change = {"path": scene, "revision": node["revision"], "members": [
        {"id": "door", "component": "Door", "member": "Locked", "before": True, "after": False}]}
    script = {"path": "Logic.cs", "revision": run(games, "read", "Demo", "Logic.cs")["revision"],
              "text": "// AI"}
    plan = {"game": "Demo", "changes": [change, script, {"path": "New.cs", "revision": "new", "text": "// new"}]}
    request = write(games / "plan.json", plan)
    before = (game / scene).read_bytes()
    diff = run(games, "review", "Demo", request)
    assert not diff["applied"] and len(diff["changes"]) == 3 and "Locked" in diff["changes"][0]["diff"]
    assert (game / scene).read_bytes() == before and not (game / "New.cs").exists()

    source.write_text("// author", encoding="utf-8")
    run(games, "apply", "Demo", request, code=2)
    assert (game / scene).read_bytes() == before and source.read_text() == "// author"
    assert not (game / "New.cs").exists()
    script["revision"] = run(games, "read", "Demo", "Logic.cs")["revision"]
    script["text"] = "// author\n// AI"
    invalid = [
        {"game": "Another", "changes": [change]},
        {"game": "Demo", "changes": [change, change]},
        {"game": "Demo", "changes": [dict(change, members=[dict(change["members"][0], before=False)])]},
        {"game": "Demo", "changes": [dict(change, members=[dict(change["members"][0], typo=1)])]},
        {"game": "Demo", "changes": [dict(script, path="../Outside.cs", revision="new")]},
        {"game": "Demo", "changes": [script, {"path": scene, "revision": node["revision"],
            "text": json.dumps({"root": dict(root, children=[root])})}]},
    ]
    for bad in invalid:
        run(games, "apply", "Demo", write(request, bad), code=2)
    assert not (games / "Outside.cs").exists() and source.read_text() == "// author"
    assert (game / scene).read_bytes() == before
    assert run(games, "apply", "Demo", write(request, plan))["applied"]
    assert source.read_text() == script["text"] and (game / "New.cs").read_text() == "// new"
    assert json.loads((game / scene).read_bytes())["root"]["components"][0]["members"] == {
        "Locked": False, "Title": "入口"}
    run(games, "apply", "Demo", request, code=2)
    run(games, "check", "Demo")
    (game / "企画").mkdir()
    (game / "企画/概要.md").write_text("# 概要\n", encoding="utf-8")
    talk = game / "企画/会話.md"
    talk.write_text("---\n上位:\n  - 企画/概要.md\n---\n", encoding="utf-8")
    current = run(games, "trace", "Demo", code=1)["mismatches"][0]["current"]
    talk.write_text(f"---\n上位:\n  - 企画/概要.md @ {current}\n---\n", encoding="utf-8")
    assert run(games, "trace", "Demo")["consistent"]
    source.write_text("class  Lamp {\n}\n", encoding="utf-8")
    fixes = games / "lint.json"
    lint = run(games, "lint", "Demo", fixes, code=1)
    assert "Logic.cs" in lint["fixable"] and source.read_text() == "class  Lamp {\n}\n"
    run(games, "lint", "Demo", fixes, code=2)
    assert run(games, "apply", "Demo", fixes)["applied"]
    assert source.read_text() == "class Lamp{\n}\n" and run(games, "lint", "Demo")["clean"]
    bad_scenario = {"frames": 2, "input": "MouseLeft@1-3", "expect": [{"path": "frames", "value": 2}]}
    run(games, "play", "Demo", write(request, bad_scenario), code=2)
    assert not (game / ".cge/playtests").exists()
    print("GAME_HARNESS_EDIT_OK")


def play(games, assets):
    options = ["--assets", assets] if assets else []
    run(games, "new", "Walk", "TopDown", *options)
    run(games, "check", "Walk")
    sample = json.loads(SCENARIO.read_bytes())
    idle = dict(sample, input="")
    # 同じ成功条件が無入力でも通ってしまう誤検出を防ぐ。
    control = run(games, "play", "Walk", write(games / "idle.json", idle), code=1)
    assert control["sourcesUnchanged"] and all(c["passed"] for c in control["checks"][:-1])
    assert control["checks"][-1]["actual"] < 0.1 and not control["checks"][-1]["passed"]
    clicked = run(games, "play", "Walk", SCENARIO)
    assert clicked["checks"][-1]["actual"] >= 0.1
    for result in [control, clicked]:
        evidence = Path(result["evidence"])
        assert json.loads(evidence.read_bytes())["result"] == result
        assert Path(result["screenshot"]).read_bytes().startswith(b"\x89PNG\r\n\x1a\n")
        assert json.loads(evidence.with_name("report.json").read_bytes())["d3d12Errors"] == 0
        print(evidence)
    print("GAME_HARNESS_PLAY_OK")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--play", action="store_true")
    parser.add_argument("--assets", type=Path)
    args = parser.parse_args()
    if args.play:
        evidence = ROOT / ".artifacts/verification"
        evidence.mkdir(parents=True, exist_ok=True)
        play(Path(tempfile.mkdtemp(prefix="game-harness-", dir=evidence)), args.assets)
    else:
        with tempfile.TemporaryDirectory(prefix="game-harness-") as path:
            editing(Path(path))
