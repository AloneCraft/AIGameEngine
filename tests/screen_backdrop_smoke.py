"""画面 UI の、後ろをぼかす箱（ScreenImage.BackdropBlur）、画面の写し（ScreenSnapshot）、材質で塗る絵（ScreenImage.Material）を、実際に描いた絵の値で検証する。

事前に tests/MaterialProgramProbe を同じ構成でビルドする。期待する値は、場面（ScreenProbe.cs）の数から手で計算した物。
ぼかしは、標準偏差の REACH 倍で打ち切った正規分布の重みを使う。境目から標準偏差の k 倍離れた所の明るさは、その重みの k までの割合になる。
"""
import argparse
import math
from pathlib import Path
import tempfile

from instancing_smoke import ROOT
from material_program_smoke import run, write_measure

EDGE, BLUR, REACH = 960, 60, 1.5


def blurred(k):
    """黒と白の境目から、標準偏差の k 倍だけ白の側へ離れた所の明るさ。"""
    def below(x):
        return 0.5 * (1 + math.erf(x / math.sqrt(2)))
    return 255 * (below(max(-REACH, min(REACH, k))) - below(-REACH)) / (below(REACH) - below(-REACH))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--configuration", default="Release")
    parser.add_argument("--measure", help="合格したことを書く JSON の場所")
    arguments = parser.parse_args()
    program = next((ROOT / "tests/MaterialProgramProbe/bin" / arguments.configuration).rglob("MaterialProgramProbe.exe"))
    with tempfile.TemporaryDirectory() as folder:
        width, height, pixels = run(program, Path(folder), "screen", 60)
    scale = height / 1080

    def color(x, y):
        """画面の点（1920×1080 の場所）の色。"""
        start = (int(y * scale) * width + int(x * scale)) * 3
        return tuple(pixels[start:start + 3])

    def expect(name, x, y, want, limit):
        got = color(x, y)
        assert all(abs(a - b) <= limit for a, b in zip(got, want)), f"{name}（{x}, {y}）の色が {got} で、{tuple(want)} から {limit} より離れている"

    # ぼかす物どうしは、同じ形になる。1 画素のずれと端の打ち切りの分だけ許す。
    for name, y in (("ぼかした箱", 150), ("ぼかした写し", 960)):
        for step in (-2.5, -1.5, -1, -0.5, 0, 0.5, 1, 1.5, 2.5):
            expect(name, EDGE + step * BLUR, y, (blurred(step),) * 3, 5)
    expect("ぼかした箱の左の外", 470, 150, (0, 0, 0), 1)
    expect("ぼかした箱の右の外", 1450, 150, (255, 255, 255), 1)
    expect("ぼかした箱の上の赤", 530, 50, (255, 0, 0), 1)
    expect("赤のすぐ外", 570, 50, (0, 0, 0), 3)
    expect("明暗を逆にした黒", 150, 500, (255, 255, 255), 2)
    expect("明暗を逆にした緑", 300, 500, (255, 0, 255), 2)
    expect("写した後の青は入らない", 700, 500, (255, 255, 255), 2)
    expect("明暗を逆にした白", 1050, 500, (0, 0, 0), 2)
    expect("材質の外の白", 1150, 500, (255, 255, 255), 1)
    expect("色と濃さを掛けた材質", 200, 750, (127.5, 64, 0), 3)
    print("SCREEN BACKDROP SMOKE PASS")
    write_measure(arguments.measure)


if __name__ == "__main__":
    main()
