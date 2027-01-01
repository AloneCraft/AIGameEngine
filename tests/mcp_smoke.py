"""Exercise the shipped stdio server. The engine and SDK package must already be built."""
import argparse
import json
from pathlib import Path
import subprocess
import tempfile


def check_dcc_tools(call, value, field, folder, name):
    """道具がファイルを作り、変えた物の前後を Studio の履歴へ渡し、範囲の外の値を断ること。"""
    waiting = folder / ".cge/dcc-history/outside"
    made = value(call("dcc_generate_geometry", name=name, assetName="検証の柱", shapeKind="pillar", placeInScene=False))
    path = field(made, "relativePath")
    assert (folder / path).read_bytes()[:4] == b"glTF"
    record, = waiting.glob("*.json")
    changes = field(json.loads(record.read_text(encoding="utf-8")), "changes")
    assert path in {field(change, "path") for change in changes}, changes
    again = value(call("dcc_generate_geometry", name=name, assetName="検証の柱", shapeKind="pillar", placeInScene=False))
    assert field(again, "relativePath") != path
    before = sorted(item for item in (folder / "Assets").rglob("*") if item.is_file())
    refused = call("dcc_generate_geometry", expect_error=True, name=name, assetName="大きすぎ", scale=100)
    # 「失敗した」だけでは直せないので、理由も届くこと。
    assert "4 まで" in refused["content"][0]["text"], refused
    call("dcc_generate_world_terrain", expect_error=True, name=name, assetName="広すぎ", gridSize=5000)
    call("dcc_generate_dungeon_layout", expect_error=True, name=name, assetName="多すぎ", roomCount=99)
    assert before == sorted(item for item in (folder / "Assets").rglob("*") if item.is_file())
    assert len(list(waiting.glob("*.json"))) == 2


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--assets", type=Path, required=True)
    parser.add_argument("--build", action="store_true")
    parser.add_argument("--play", action="store_true")
    parser.add_argument("--resume", type=Path, help="Reuse a preceding smoke test's isolated games and build cache.")
    parser.add_argument("--template", choices=["ThirdPerson", "FirstPerson", "TopDown", "Vehicle"], action="append")
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    evidence = root / ".artifacts" / "verification"
    evidence.mkdir(parents=True, exist_ok=True)
    if args.resume:
        games = args.resume.resolve()
        if games.parent != evidence or not (games / ".smoke-workspace").is_file():
            parser.error("--resume requires a smoke test workspace under .artifacts/verification")
    else:
        games = Path(tempfile.mkdtemp(prefix="mcp-", dir=evidence))
        (games / ".smoke-workspace").touch()
    command = ["dotnet", str(root / "Studio.Desktop/bin/Debug/Studio.Desktop.dll"), "--mcp",
               "--engine", str(root), "--assets", str(args.assets), "--games", str(games)]
    with (games / "server.log").open("w", encoding="utf-8") as log, subprocess.Popen(
        command, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=log,
        encoding="utf-8", cwd=root,
    ) as child:
        serial = 0

        def send(message):
            child.stdin.write(json.dumps({"jsonrpc": "2.0", **message}) + "\n")
            child.stdin.flush()

        def request(method, params):
            nonlocal serial
            serial += 1
            send({"id": serial, "method": method, "params": params})
            for line in child.stdout:
                data = json.loads(line)
                if data.get("id") == serial:
                    assert "error" not in data, data
                    return data["result"]
            raise RuntimeError(f"server exited during {method}: see {log.name}")

        def call(tool, expect_error=False, **params):
            result = request("tools/call", {"name": tool, "arguments": params})
            assert bool(result.get("isError")) == expect_error, result
            return result

        def value(result):
            if "structuredContent" in result:
                return result["structuredContent"]
            return json.loads(result["content"][0]["text"])

        def field(obj, name):
            return next(val for key, val in obj.items() if key.casefold() == name.casefold())

        try:
            hello = request("initialize", {"protocolVersion": "2025-11-25", "capabilities": {},
                            "clientInfo": {"name": "engine-smoke", "version": "1"}})
            assert "tools" in hello["capabilities"]
            send({"method": "notifications/initialized"})
            tools = {item["name"] for item in request("tools/list", {})["tools"]}
            assert {"game_context", "review_game_changes", "apply_game_changes", "play_game_scenario"} <= tools
            assert {"scene_outline", "set_component_member", "save_document", "playtest_game", "add_floor", "add_box_collider"} <= tools
            for template in args.template or ["ThirdPerson", "FirstPerson", "TopDown", "Vehicle"]:
                name = "検証 " + template
                if args.resume and (games / name / "game.json").is_file():
                    result = value(call("inspect_game", name=name))
                else:
                    result = value(call("create_game", name=name, template=template))
                assert field(result, "assetsAvailable"), result
                call("create_game", expect_error=True, name=name, template=template)
                files = field(result, "files")
                path = next(p for p in files if p.endswith(".cs") and p.startswith("Gameplay/"))
                doc = value(call("read_document", name=name, path=path))
                revision = field(doc, "revision")
                text = field(doc, "text") + "\n// MCP smoke\n"
                if template == "TopDown":
                    context = value(call("game_context", name=name))
                    assert any(field(f, "path") == path and field(f, "revision") == revision
                               for f in field(context, "files"))
                    plan = {"game": name, "changes": [{"path": path, "revision": revision, "text": text}]}
                    assert not field(value(call("review_game_changes", name=name, plan=plan)), "applied")
                    assert field(value(call("apply_game_changes", name=name, plan=plan)), "applied")
                    call("apply_game_changes", name=name, plan=plan, expect_error=True)
                    revision = field(value(call("read_document", name=name, path=path)), "revision")
                    text += "// MCP save\n"
                    call("play_game_scenario", name=name, scenario={"frames": 1, "input": "", "expect": []},
                         expect_error=True)
                call("save_document", name=name, path=path, revision=revision, text=text)
                call("save_document", expect_error=True, name=name, path=path, revision=revision, text=text)
                call("read_document", expect_error=True, name=name, path="../outside.cs")
                scene = next(p for p in files if p.endswith("GameMode.json"))
                outline = value(call("scene_outline", name=name, path=scene))
                node_id = field(field(outline, "nodes")[0], "id")
                node = value(call("inspect_node", name=name, path=scene, id=node_id))
                host = next(c for c in field(node, "components") if c["type"].endswith(".AppHost"))
                call("set_component_member", name=name, path=scene, id=node_id, revision=field(node, "revision"),
                     component=host["type"], member="Title", value=name)
                node = value(call("inspect_node", name=name, path=scene, id=node_id))
                assert next(c for c in field(node, "components") if c["type"] == host["type"])["members"]["Title"] == name
                if template == "TopDown" and not args.resume:
                    character = "Scenes/TopDownCharacter.json"
                    outline = value(call("scene_outline", name=name, path=character))
                    player_id = field(field(outline, "nodes")[0], "id")
                    player = value(call("inspect_node", name=name, path=character, id=player_id))
                    settings = next(c for c in field(player, "components") if c["members"].get("WalkSpeed") == 6)
                    edit = dict(name=name, path=character, id=player_id, revision=field(player, "revision"),
                                component=settings["type"], member="WalkSpeed")
                    call("set_component_member", expect_error=True, value="7", **edit)
                    call("set_component_member", value=7, **edit)
                    player = value(call("inspect_node", name=name, path=character, id=player_id))
                    assert next(c for c in field(player, "components") if c["type"] == settings["type"])["members"]["WalkSpeed"] == 7
                    level = "Scenes/Lvl_TopDown.json"
                    outline = value(call("scene_outline", name=name, path=level))
                    floor = value(call("add_floor", name=name, path=level, revision=field(outline, "revision")))
                    floor_id = field(floor, "id")
                    call("add_box_collider", name=name, path=level, revision=field(floor, "revision"), id=floor_id)
                    node = value(call("inspect_node", name=name, path=level, id=floor_id))
                    assert {c["type"].split(".")[-1] for c in field(node, "components")} == {"Transform", "PrimitiveMesh", "Collider"}
                    call("add_box_collider", expect_error=True, name=name, path=level, revision=field(node, "revision"), id=floor_id)
                if template == "TopDown" and not args.resume:
                    check_dcc_tools(call, value, field, games / name, name)
                print(f"{template} - create/edit/conflict/inspect OK", flush=True)
                if args.build or args.play:
                    built = value(call("build_game", name=name))
                    (games / (template + ".log")).write_text(field(built, "output"), encoding="utf-8")
                    assert field(built, "exitCode") == 0, field(built, "output")[-5000:]
                    print(f"{template} - build OK", flush=True)
                if args.play:
                    played = call("playtest_game", name=name, frames=3)
                    run = value(played)
                    assert field(run, "report")["frames"] == 3
                    assert field(run, "report")["d3d12Errors"] == 0
                    assert Path(field(run, "screenshot")).read_bytes()[:8] == b"\x89PNG\r\n\x1a\n"
                    assert any(block["type"] == "image" and block["mimeType"] == "image/png" for block in played["content"])
                    print(f"{template} - playtest OK", flush=True)
        finally:
            child.stdin.close()
            try:
                child.wait(timeout=10)
            except subprocess.TimeoutExpired:
                child.kill()
                child.wait()
    print(games)


if __name__ == "__main__":
    main()
