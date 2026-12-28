"""材質の計算（.cgesurface）を、窓を出さずに動かした小さなゲームの絵で検証する。

事前に tests/MaterialProgramProbe を同じ構成でビルドする。計算で描いた絵は、同じ値を部品（SurfaceMaterial）に書いた絵と同じになるはず。
計算でしか作れない物（抜き、揺れる形、足し合わせ、屈折）は、描いた場所の絵が変わることと、揺れる形が時間で変わることを確かめる。
画像へ描いた絵は、描いた回数と画像の値がちょうど合うときだけ緑になる箱で確かめる。1 個ごとの値は、毎フレーム動かす板と模型の群れで、頂点と値が同じフレームの物かを同じように確かめる。
GPU の計算（.cgecompute）は、前のフレームの値に足した数が、画像と CPU の両方へ届くかを確かめる。煙の体積は、同じだけ光を通す板と比べる。
画面全体に掛ける材質は、掛ける順と、値の混ぜ方と、前の絵と、床の場所が合うときだけ緑になる画面で確かめる。
近くの面までの距離は、床から決まった高さの点で読んだ値が、その高さと合うときだけ緑になる床で確かめる。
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


def write_measure(path):
    """台本の全部の確認を通ったことを、機能開発ハーネスが読む形で書く。"""
    if path:
        Path(path).write_text(json.dumps({"measures": {"passed": 1}}), encoding="utf-8")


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
    parser.add_argument("--measure", help="合格したことを書く JSON の場所")
    arguments = parser.parse_args()
    program = next((ROOT / "tests/MaterialProgramProbe/bin" / arguments.configuration).rglob("MaterialProgramProbe.exe"))
    with tempfile.TemporaryDirectory() as folder:
        folder = Path(folder)
        plain, same, first, later, canvas, pixels, compute, pieces, more, volume, plate, cloud, soot, cover, focus, near = (run(program, folder, *case) for case in (("plain", 90), ("program", 90), ("all", 90), ("all", 97), ("canvas", 90), ("pixels", 90), ("compute", 90), ("pieces", 85), ("more", 85), ("volume", 90), ("plate", 90), ("cloud", 90), ("soot", 90), ("cover", 90), ("cover-focus", 90), ("near", 90)))
    # 半透明の箱は比べない。部品の半透明は浅い角度ほど濃くするが、計算は書いた濃さをそのまま使う。
    glass = (365, 230, 475, 360)
    different = changed(plain, same, 6) - changed(plain, same, 6, glass)
    assert different < 200, f"部品の値で描いた絵と {different} 画素が違う"
    for name, area in {"抜き": (220, 170, 330, 240), "揺れる形": (375, 180, 465, 235), "足し合わせ": (515, 170, 610, 265), "屈折": (655, 175, 745, 235)}.items():
        assert changed(same, first, 2, area) > 1000, f"{name}が描かれていない"
    assert changed(first, later, 10, (375, 180, 465, 235)) > 300, "時間がたっても形が揺れていない"
    good, bad = green(canvas, (370, 0, 590, 230))
    assert good > 3000 and bad == 0, f"画像へ描いた値が合わない（合った画素 {good}、違う画素 {bad}）"
    good, bad = green(pixels, (370, 0, 590, 230))
    assert good > 3000 and bad == 0, f"CPU で書いた画像の値が合わない（合った画素 {good}、違う画素 {bad}）"
    good, bad = green(compute, (370, 0, 590, 230))
    assert good > 3000 and bad == 0, f"GPU で計算した画像の値が合わない（合った画素 {good}、違う画素 {bad}）"
    for name, picture in {"1 組目": pieces, "2～4 組目": more}.items():
        good, bad = green(picture, (370, 0, 590, 230))
        assert good > 6000 and bad == 0, f"1 個ごとの値の{name}が合わない（合った画素 {good}、違う画素 {bad}）"
    for name, picture in {"": cover, "（焦点のぼけあり）": focus}.items():
        # にじみと、残した絵との境目の分だけ、端を外す。
        width, height, _ = picture
        area = (20, 20, width * 7 // 10, height - 20)
        good, bad = green(picture, area)
        assert good > (area[2] - area[0]) * (area[3] - area[1]) * 0.99 and bad == 0, f"画面全体の材質{name}が合わない（合った画素 {good}、違う画素 {bad}）"
    good, bad = green(near, (0, 0, near[0], near[1]))
    assert good > 20000 and bad < good // 200, f"材質から読んだ、近くの面までの距離が合わない（合った画素 {good}、違う画素 {bad}）"
    # 箱の縁は、横の面の厚みが見えるので比べない。
    middle = (430, 45, 530, 145)
    assert changed(plain, plate, 20, middle) > 9000, "比べる板が描かれていない"
    assert (wrong := changed(volume, plate, 6, middle)) < 100, f"煙の体積が、同じだけ光を通す板と {wrong} 画素違う"
    assert changed(cloud, soot, 10, middle) > 9000, "煙に日の光が当たっていない"
    print(f"MATERIAL PROGRAM SMOKE PASS (部品の値との違い {different} 画素)")
    write_measure(arguments.measure)


if __name__ == "__main__":
    main()
