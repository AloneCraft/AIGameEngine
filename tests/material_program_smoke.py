"""材質の計算（.cgesurface）を、窓を出さずに動かした小さなゲームの絵で検証する。

事前に tests/MaterialProgramProbe を同じ構成でビルドする。計算で描いた絵は、同じ値を部品（SurfaceMaterial）に書いた絵と同じになるはず。
計算でしか作れない物（抜き、揺れる形、足し合わせ、屈折）は、描いた場所の絵が変わることと、揺れる形が時間で変わることを確かめる。
画像へ描いた絵は、描いた回数と画像の値がちょうど合うときだけ緑になる箱で確かめる。
"""
import argparse
import json
import os
from pathlib import Path
import subprocess
import tempfile

from instancing_smoke import ROOT, read_png


def run(program, folder, mode, frames):
    name = f"{mode}{frames}"
    picture, report = folder / f"{name}.png", folder / f"{name}.json"
    environment = dict(os.environ, MATERIAL_PROBE=mode, CGE_AUTOMATION_FRAMES=str(frames), CGE_AUTOMATION_CAPTURE=str(picture), CGE_AUTOMATION_REPORT=str(report))
    result = subprocess.run([program], cwd=program.parent, env=environment, capture_output=True, encoding="utf-8", errors="replace", timeout=300)
    assert result.returncode == 0 and picture.exists(), (mode, result.returncode, result.stdout, result.stderr)
    assert "PROBE " not in result.stdout, result.stdout
    assert json.loads(report.read_text(encoding="utf-8-sig"))["d3d12Errors"] == 0, report
    return read_png(picture)


def changed(left, right, limit, area=None):
    """左右の絵で、どれかの色が limit より大きく違う画素の数。area は (左, 上, 右, 下)。"""
    width, height, a = left
    assert (width, height) == right[:2]
    b = right[2]
    x0, y0, x1, y1 = area or (0, 0, width, height)
    return sum(any(abs(a[i + c] - b[i + c]) > limit for c in range(3)) for y in range(y0, y1) for i in range((y * width + x0) * 3, (y * width + x1) * 3, 3))


def green(picture, area):
    """範囲の中の、緑の画素と赤の画素の数。"""
    width, _, pixels = picture
    x0, y0, x1, y1 = area
    colors = [pixels[i:i + 3] for y in range(y0, y1) for i in range((y * width + x0) * 3, (y * width + x1) * 3, 3)]
    return sum(g > 150 and r < 90 and b < 90 for r, g, b in colors), sum(r > 150 and g < 90 and b < 90 for r, g, b in colors)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--configuration", default="Release")
    program = next((ROOT / "tests/MaterialProgramProbe/bin" / parser.parse_args().configuration).rglob("MaterialProgramProbe.exe"))
    with tempfile.TemporaryDirectory() as folder:
        folder = Path(folder)
        plain, same, first, later, canvas = (run(program, folder, *case) for case in (("plain", 90), ("program", 90), ("all", 90), ("all", 97), ("canvas", 90)))
    # 半透明の箱は比べない。部品の半透明は浅い角度ほど濃くするが、計算は書いた濃さをそのまま使う。
    glass = (365, 230, 475, 360)
    different = changed(plain, same, 6) - changed(plain, same, 6, glass)
    assert different < 200, f"部品の値で描いた絵と {different} 画素が違う"
    for name, area in {"抜き": (220, 170, 330, 240), "揺れる形": (375, 180, 465, 235), "足し合わせ": (515, 170, 610, 265), "屈折": (655, 175, 745, 235)}.items():
        assert changed(same, first, 2, area) > 1000, f"{name}が描かれていない"
    assert changed(first, later, 10, (375, 180, 465, 235)) > 300, "時間がたっても形が揺れていない"
    good, bad = green(canvas, (370, 0, 590, 230))
    assert good > 3000 and bad == 0, f"画像へ描いた値が合わない（合った画素 {good}、違う画素 {bad}）"
    print(f"MATERIAL PROGRAM SMOKE PASS (部品の値との違い {different} 画素)")


if __name__ == "__main__":
    main()
