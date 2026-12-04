"""Verify a Windows publish, then add known old assets to an isolated copy."""
import argparse
from contextlib import contextmanager
import hashlib
import io
import json
import mmap
from pathlib import Path
import shutil
import subprocess
import struct
import tempfile
import zipfile


@contextmanager
def browser_model_archive(webcil):
    """Locate the unique length-prefixed CLR resource containing the compiled model index."""
    models = []
    with webcil.open("rb") as stream, mmap.mmap(stream.fileno(), 0, access=mmap.ACCESS_READ) as image:
        if image[:4] != b"\0asm":
            raise ValueError(f"WebAssembly header missing: {webcil}")
        offset = 0
        while (offset := image.find(b"PK\x03\x04", offset + 4)) >= 0:
            length, = struct.unpack_from("<I", image, offset - 4)
            end = offset + length
            if length < 22 or end > len(image) or image[end - 22:end - 18] != b"PK\x05\x06":
                continue
            try:
                with zipfile.ZipFile(io.BytesIO(image[offset:end])) as archive:
                    if "content-index.json" in archive.namelist():
                        models.append((offset, end))
            except zipfile.BadZipFile:
                continue
        if len(models) != 1:
            raise ValueError(f"Expected one embedded model archive, found {len(models)}: {webcil}")
        start, end = models[0]
        with zipfile.ZipFile(io.BytesIO(image[start:end])) as bundle:
            yield start, bundle


def verify_browser_archive(models, webcil):
    """Compare the archive actually loaded from WebCIL with the verified desktop model bundle."""
    sources = {f.relative_to(models).as_posix(): f for f in models.rglob("*") if f.is_file()}
    with browser_model_archive(webcil) as (offset, bundle):
        entries = [entry for entry in bundle.infolist() if not entry.is_dir()]
        paths = [entry.filename.replace("\\", "/") for entry in entries]
        if len(paths) != len(sources) or set(paths) != sources.keys():
            raise ValueError("The browser archive and desktop model bundle contain different files")
        for path, entry in zip(paths, entries):
            with sources[path].open("rb") as desktop, bundle.open(entry) as browser:
                if hashlib.file_digest(desktop, "sha256").digest() != hashlib.file_digest(browser, "sha256").digest():
                    raise ValueError(f"Published model bytes differ: {path}")
    return {"webcil": webcil.name, "embeddedOffset": offset, "modelFiles": len(sources)}


def check(cge, directory, source_uri, before, expected, sources, stale_path=None):
    result = subprocess.run(
        ["dotnet", cge, "content", "verify-mesh-replacement", directory, source_uri,
         before, expected, *sources], capture_output=True, encoding="utf-8",
    )
    if not result.stdout.strip():
        raise RuntimeError(result.stderr)
    report = json.loads(result.stdout)
    wanted = [] if stale_path is None else [str(stale_path.relative_to(directory))]
    if (result.returncode != int(bool(wanted)) or report["oldFiles"] != wanted
            or report["passed"] != (not wanted)
            or report["indexedShape"] != report["expectedShape"]):
        raise AssertionError(report)
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("cge", type=Path)
    parser.add_argument("publish", type=Path)
    parser.add_argument("source_uri")
    parser.add_argument("before_mesh", type=Path)
    parser.add_argument("expected_mesh", type=Path)
    parser.add_argument("before_sources", type=Path, nargs="+")
    parser.add_argument("--browser-archive", type=Path, metavar="GAME_WASM")
    args = parser.parse_args()
    references = args.source_uri, args.before_mesh, args.expected_mesh, args.before_sources
    results = {"clean": check(args.cge, args.publish, *references)}
    if args.browser_archive:
        results["browser"] = verify_browser_archive(args.publish / "Content" / "Models", args.browser_archive)
    # 元の配布物への書き込みは検証中も復旧中も不要。
    with tempfile.TemporaryDirectory(prefix="mesh-audit-", dir=args.publish.parent) as temp:
        duplicate = Path(temp) / "publish"
        shutil.copytree(args.publish, duplicate)
        with tempfile.TemporaryDirectory(dir=duplicate) as injected:
            controls = [("cooked", args.before_mesh)]
            controls.extend((f"source-{i}", source) for i, source in enumerate(args.before_sources))
            for label, origin in controls:
                extra = Path(injected) / f"{label}.bin"
                shutil.copyfile(origin, extra)
                results[label] = check(args.cge, duplicate, *references, stale_path=extra)
                extra.unlink()
    print(json.dumps(results, indent=2, ensure_ascii=False))


if __name__ == "__main__":
    main()
