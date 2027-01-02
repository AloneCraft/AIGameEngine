"""代表の場面で、1 フレームの CPU の時間と確保量を測って残す。直す前と後を比べるために使う。

使い方:
  python tests/frame_cost.py 名前 [--scenes 箱の山,水] [--repeats 3] [--frames 240] [--assets 素材のフォルダー]
  python tests/frame_cost.py --compare 前の名前 後の名前

- 先に dotnet build Studio.Desktop/Studio.Desktop.csproj で道具を組み立てる。
- 結果は .artifacts/frame-cost/名前.json に残る。同じ名前で測り直すと、測った場面だけを置き換える。
- 場面ごとに 1 つずつ動かす。窓は出さず、音も鳴らさない。初回は、場面ごとに最適化したビルドで数分かかる。
- 時間は、ほかの作業で PC が混んでいると長くなる。前と後を交互に測って比べる。確保量は混み具合で変わりにくい。
- テンプレートから作るゲームは .artifacts/frame-cost/games に置く。テンプレートを変えたら、そのフォルダーを消して作り直す。
"""
import argparse
import json
import os
from pathlib import Path
import subprocess

ROOT = Path(__file__).resolve().parents[1]
WORK = ROOT / ".artifacts/frame-cost"
MADE = WORK / "games"
TOOL = ROOT / "Studio.Desktop/bin/Debug/Studio.Desktop.dll"
RUN = "W@1-400"
# 場面の名前: (ゲームの置き場, ゲーム, テンプレート, 測る条件)
SCENES = {
    "一人称": (MADE, "CostFirstPerson", "FirstPerson", {"input": RUN}),
    "三人称": (MADE, "CostThirdPerson", "ThirdPerson", {"input": RUN}),
    "見下ろし": (MADE, "CostTopDown", "TopDown", {"input": "MouseLeft@5-400", "cursorX": 0.65, "cursorY": 0.45}),
    "車": (MADE, "CostVehicle", "Vehicle", {"input": RUN}),
    "灯守の旅": (ROOT / "Games", "灯守の旅", None, {}),
    "横スクロール": (ROOT / "Games", "横スクロール見本", None, {"input": "D@1-400"}),
    "水": (ROOT / "Games", "水門の荷運び", None, {}),
    "箱の山": (ROOT / "tests", "LoadProbe", None, {"level": "Lvl_BoxPile"}),
    "破壊": (ROOT / "tests", "LoadProbe", None, {"level": "Lvl_Breakage"}),
    "人の多い場面": (ROOT / "tests", "LoadProbe", None, {"level": "Lvl_Crowd"}),
}


def harness(games: Path, assets: str | None, *words: str) -> dict:
    command = ["dotnet", str(TOOL), "--game-harness", *words, "--engine", str(ROOT), "--games", str(games)]
    if assets:
        command += ["--assets", assets]
    result = subprocess.run(command, cwd=ROOT, capture_output=True, text=True, encoding="utf-8", errors="replace")
    answer = next((json.loads(line) for line in reversed(result.stdout.splitlines()) if line.startswith("{")), None)
    if answer is None or not answer["ok"]:
        raise RuntimeError((answer or {}).get("message") or (result.stdout + result.stderr)[-3000:])
    return answer["result"]


def measure(name: str, args: argparse.Namespace) -> dict:
    games, game, template, conditions = SCENES[name]
    if template and not (games / game).is_dir():
        games.mkdir(parents=True, exist_ok=True)
        harness(games, args.assets, "new", game, template)
    request = {"frames": args.frames, "repeats": args.repeats, "compare": False, **conditions}
    asked = WORK / "request.json"
    asked.write_text(json.dumps(request, ensure_ascii=False), encoding="utf-8")
    answer = harness(games, args.assets, "profile", game, str(asked))
    report = json.loads(Path(answer["evidence"]).read_text(encoding="utf-8"))["result"]["report"]
    return {
        "request": request, "workers": report["workers"], "frames": report["frames"], "ticks": report["ticks"],
        "milliseconds": report["milliseconds"], "waitMilliseconds": report["waitMilliseconds"], "allocatedBytes": report["allocatedBytes"],
        "slowest": [{"name": row["name"], "milliseconds": row["own"]} for row in sorted(
            (row for row in report["rows"] if not row["isLoop"] and not row["waits"]), key=lambda row: -row["own"])[:8]],
    }


def load(name: str) -> dict:
    return json.loads((WORK / f"{name}.json").read_text(encoding="utf-8"))["scenes"]


def show(before: dict, after: dict | None = None) -> None:
    for name, old in before.items():
        line = f"{name}\t{old['milliseconds']:.3f} ms\t{old['allocatedBytes'] / 1024:.1f} KB"
        new = (after or {}).get(name)
        if new:
            line += f"\t→\t{new['milliseconds']:.3f} ms（{new['milliseconds'] / old['milliseconds'] * 100:.0f}%）\t{new['allocatedBytes'] / 1024:.1f} KB"
            if new["request"] != old["request"] or new["workers"] != old["workers"]:
                line += "\t測った条件が違う"
        print(line)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("name", nargs="?")
    parser.add_argument("--compare", nargs=2, metavar=("前", "後"))
    parser.add_argument("--scenes", help="コンマで区切った場面の名前。省くと全部")
    parser.add_argument("--frames", type=int, default=240)
    parser.add_argument("--repeats", type=int, default=3)
    parser.add_argument("--assets", default=os.environ.get("AIGE_TEMPLATE_ASSETS"))
    args = parser.parse_args()
    if args.compare:
        show(*map(load, args.compare))
        return 0
    if not args.name:
        parser.error("結果の名前が必要です。")
    names = args.scenes.split(",") if args.scenes else list(SCENES)
    unknown = [name for name in names if name not in SCENES]
    if unknown:
        parser.error(f"ない場面です: {unknown}。ある場面: {list(SCENES)}")
    WORK.mkdir(parents=True, exist_ok=True)
    path = WORK / f"{args.name}.json"
    scenes = load(args.name) if path.exists() else {}
    failed = []
    for name in names:
        try:
            scenes[name] = measure(name, args)
        except (RuntimeError, OSError) as error:
            failed.append(name)
            print(f"{name}\t測れない: {error}", flush=True)
            continue
        commit = subprocess.run(["git", "rev-parse", "HEAD"], cwd=ROOT, capture_output=True, text=True).stdout.strip()
        path.write_text(json.dumps({"commit": commit, "scenes": scenes}, ensure_ascii=False, indent=1), encoding="utf-8")
        show({name: scenes[name]})
    return 1 if failed else 0


if __name__ == "__main__":
    raise SystemExit(main())
