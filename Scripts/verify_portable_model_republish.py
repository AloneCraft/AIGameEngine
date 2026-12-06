"""Publish a one-mesh browser game twice and inspect the archive embedded in both WebCILs."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import xml.etree.ElementTree as ET
from verify_mesh_replacement import browser_model_archive


def publish(project, target, evidence):
    with (evidence / f"{target}.log").open("w", encoding="utf-8") as log:
        subprocess.run(["dotnet", "publish", str(project), "-c", "Release", "-m:1",
                        "-p:UseSharedCompilation=false", "-p:NuGetAudit=false",
                        "-p:WasmBuildNative=false", "-p:PublishTrimmed=false",
                        "-o", str(evidence / target)], check=True, stdout=log, stderr=subprocess.STDOUT)
    image, = (evidence / target / "wwwroot" / "_framework").glob("MeshCourse*.wasm")
    with browser_model_archive(image) as (_, archive):
        index = json.loads(archive.read("content-index.json"))
        indexed = {f'objects/{entry["Address"][:2]}/{entry["Address"]}.cgea' for entry in index["Entries"]}
        files = {entry.filename.replace("\\", "/") for entry in archive.infolist() if not entry.is_dir()}
        mesh, = (entry["Address"] for entry in index["Entries"] if entry["Kind"] == 1)
        return {"mesh": mesh, "indexed": len(indexed), "extra": sorted(files - indexed - {"content-index.json"}),
                "missing": sorted(indexed - files)}


def main():
    p = argparse.ArgumentParser(description=__doc__)
    for name in ("targets", "tools", "cge", "old_glb", "new_glb", "output"):
        p.add_argument(name, type=Path)
    args = p.parse_args()
    out = args.output.resolve()
    out.mkdir(parents=True, exist_ok=False)
    game = out / "Game"
    assets = game / "Assets"
    assets.mkdir(parents=True)
    (game / "EmptyTemplate").mkdir()
    for name in ("Directory.Build.props", "Directory.Build.targets"):
        (game / name).write_text("<Project/>", encoding="utf-8")
    (game / "Program.cs").write_text('System.Console.WriteLine("MeshCourse");', encoding="utf-8")
    project = ET.Element("Project", Sdk="Microsoft.NET.Sdk.WebAssembly")
    props = ET.SubElement(project, "PropertyGroup")
    values = {
        "TargetFramework": "net10.0", "OutputType": "Exe", "CgeGameProject": "true",
        "CgePlatform": "Browser", "CgeEngineMode": "Package",
        "AigeTemplateDirectory": str(game / "EmptyTemplate"), "CgeModelCompiler": str(args.cge.resolve()),
        "CgeModelCookCli": str(args.tools.resolve() / "Cge" / "AIGameEngine.Cge.dll"),
        "CgeModelImportModule": str(args.tools.resolve() / "ModelImport" / "Import.dll"),
    }
    for name, value in values.items():
        ET.SubElement(props, name).text = value
    ET.SubElement(project, "Import", Project=str(args.targets.resolve()))
    project_file = game / "MeshCourse.csproj"
    ET.ElementTree(project).write(project_file, encoding="utf-8")
    source = assets / "Beacon.glb"
    shutil.copyfile(args.old_glb, source)
    before = publish(project_file, "before", out)
    index, = (game / "bin").glob("**/Content/Models/content-index.json")
    personal = index.parent / "artist-notes.txt"
    personal.write_text("Keep this local file.", encoding="utf-8")
    digest = hashlib.sha256(personal.read_bytes()).hexdigest()
    shutil.copyfile(args.new_glb, source)
    after = publish(project_file, "after", out)
    kept = personal.is_file() and hashlib.sha256(personal.read_bytes()).hexdigest() == digest
    clean = (before["mesh"] != after["mesh"] and not before["missing"] and not after["missing"]
             and not before["extra"] and not after["extra"] and kept)
    print(json.dumps({"passed": clean, "userFileRetained": kept, "before": before, "after": after}, indent=2))
    return 0 if clean else 1


if __name__ == "__main__":
    raise SystemExit(main())
