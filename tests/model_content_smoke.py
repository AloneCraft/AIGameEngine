"""モデルの変換（Cge content compile-project）の試験。

- 続けて変換すると、前の準備を使い回す（取り込んだ中身を読み直さない）。
- 保管庫から中身が消えていれば、作り直して同じ結果に戻る。
- 入力が変われば、その入力だけ作り直す。
- 読めない入力があっても、ほかの入力の結果と、知らせの順序は変わらない。

使い方: python tests/model_content_smoke.py（先に tools/Cge、tools/Cook.Cli、src/Import を Release で組み立てる）
"""
import json
import shutil
import subprocess
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
MODELS = ROOT / "tests" / "ColliderSyncProbe" / "Assets"
CGE = ROOT / "tools/Cge/bin/Release/net10.0/Cge.dll"
COOK = ROOT / "tools/Cook.Cli/bin/Release/net10.0/Cook.Cli.dll"
IMPORT = ROOT / "src/Import/bin/Release/net10.0/Import.dll"


def compile_models(project: Path) -> tuple[dict, list[str]]:
    inputs = project / "inputs.txt"
    inputs.write_text("\n".join(str(p) for p in sorted((project / "Assets").glob("*.glb"))), encoding="utf-8")
    result = subprocess.run(
        ["dotnet", str(CGE), "content", "compile-project", "--project", str(project), "--cook", str(COOK), "--module", str(IMPORT),
         "--resources-module", str(IMPORT), "--inputs", str(inputs), "--out", str(project / "out")],
        capture_output=True, text=True, encoding="utf-8", timeout=300)
    assert result.stdout.strip(), result.stderr
    errors = [line.split("(")[0] for line in result.stderr.splitlines() if "IMP902" in line]
    return json.loads(result.stdout.strip().splitlines()[-1]), errors


def main() -> None:
    with tempfile.TemporaryDirectory() as folder:
        project = Path(folder)
        assets = project / "Assets"
        assets.mkdir()
        for index in range(3):
            shutil.copy(MODELS / "High.glb", assets / f"High{index}.glb")
            shutil.copy(MODELS / "Low.glb", assets / f"Low{index}.glb")
        index_path = project / "out" / "content-index.json"

        first, errors = compile_models(project)
        assert first["Succeeded"] and first["Rebuilt"] == first["Entries"] > 6 and not errors, (first, errors)
        index = index_path.read_bytes()

        # 取り込んだ中身を隠しても、使い回しなら成功する。
        cache = project / "obj/cge-content/ir-cache"
        hidden = project / "hidden"
        hidden.mkdir()
        for item in cache.glob("*.cgex"):
            item.rename(hidden / item.name)
        second, errors = compile_models(project)
        assert second["Succeeded"] and second["Rebuilt"] == 0 and second["Reused"] == first["Entries"], (second, errors)
        assert index_path.read_bytes() == index
        for item in hidden.glob("*.cgex"):
            item.rename(cache / item.name)

        # 保管庫の中身が消えたら、作り直して戻す。
        lost = next((project / "out" / "objects").rglob("*.cgea"))
        lost.unlink()
        third, errors = compile_models(project)
        assert third["Succeeded"] and lost.exists() and index_path.read_bytes() == index, (third, errors)

        # 1 つの入力だけ変える。
        shutil.copy(MODELS / "Low.glb", assets / "High1.glb")
        fourth, errors = compile_models(project)
        assert fourth["Succeeded"] and 0 < fourth["Rebuilt"] < fourth["Entries"], (fourth, errors)

        # 読めない入力は、入力の順に知らせる。ほかは残る。
        (assets / "A.glb").write_bytes(b"broken")
        (assets / "Z.glb").write_bytes(b"broken")
        fifth, errors = compile_models(project)
        assert not fifth["Succeeded"] and fifth["Entries"] == fourth["Entries"], fifth
        assert errors == ["Assets/A.glb", "Assets/Z.glb"], errors
    print("モデルの変換: 合格")


if __name__ == "__main__":
    main()
