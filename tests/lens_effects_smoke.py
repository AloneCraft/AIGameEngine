"""レンズの光・レンズの汚れ・色の表・色のずれ・色の補正・露出の割合・動きのぶれ（PostProcessVolume）と、灯りの弱まり方を、窓を出さずに描いた絵で検証する。

事前に tests/MaterialProgramProbe を同じ構成でビルドする。決まりから計算した明るさで一面を塗った絵を別に描き、効果を掛けた絵の同じ場所と比べる。
"""
import argparse
import os
from pathlib import Path
import tempfile

from instancing_smoke import ROOT
from material_program_smoke import run, write_measure

# lens-ambient の、粗い箱と鏡の箱の、カメラを向いた面の場所。
ROUGH, MIRROR = (0.35, 0.08), (0.645, 0.08)


def mask(x):
    """画面の中心から x（端が 1）離れた所の、円い覆い。"""
    return max(1 - x * x, 0) ** 2


def grade(color):
    """lens-grade の補正（全体・暗い所・中間・明るい所）を掛けた、線形の色。"""
    wide = [max(sum(a * b for a, b in zip(row, color)), 1e-7) for row in (
        (0.613097, 0.339523, 0.047379), (0.070194, 0.916354, 0.013452), (0.020616, 0.109570, 0.869815))]
    luminance = sum(a * b for a, b in zip((0.272229, 0.674082, 0.053689), wide))

    def smooth(low, high):
        t = min(max((luminance - low) / (high - low), 0), 1)
        return t * t * (3 - 2 * t)

    def area(gains):
        result = []
        for value, saturation, contrast, gamma, gain, own, add in zip(
                wide, (0.6, 0.8, 1.1), (1.2, 1.1, 0.9), (1, 1.1, 0.9), (1.2, 1, 0.8), gains, (0.02, 0, 0.01)):
            value = max(luminance + (value - luminance) * saturation, 0)
            result.append((0.18 * (value / 0.18) ** contrast) ** (1 / gamma) * gain * own + add)
        return result

    dark, bright = 1 - smooth(0, 0.09), smooth(0.5, 1)
    parts = zip(area((1, 1, 2)), area((1, 2, 1)), area((2, 1, 1)))
    mixed = [a * dark + b * (1 - dark - bright) + c * bright for a, b, c in parts]
    return [max(sum(a * b for a, b in zip(row, mixed)), 0) for row in (
        (1.704859, -0.621715, -0.083299), (-0.130078, 1.140734, -0.010560), (-0.023964, -0.128975, 1.153013))]


def edges(still, moving, row):
    """赤い箱ごとの、(横の側面も含む幅, 左の外へはみ出したぶれの画素の数, 右の外へはみ出した数)。左の箱から順に返す。"""
    width, height, a = still
    b, start = moving[2], int(row * height) * width * 3
    red = [a[start + x * 3] > 150 and a[start + x * 3 + 1] < 100 for x in range(width)]
    moved = [not red[x] and any(abs(a[start + x * 3 + c] - b[start + x * 3 + c]) > 6 for c in range(3)) for x in range(width)]
    result = []
    for left, right in ((0, width // 2), (width // 2, width)):
        inside = [x for x in range(left, right) if red[x]]
        middle = (inside[0] + inside[-1]) // 2
        result.append((inside[-1] - inside[0] + 1, sum(moved[left:middle]), sum(moved[middle:right])))
    return result


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--configuration", default="Release")
    parser.add_argument("--measure", help="合格したことを書く JSON の場所")
    arguments = parser.parse_args()
    program = next((ROOT / "tests/MaterialProgramProbe/bin" / arguments.configuration).rglob("MaterialProgramProbe.exe"))
    with tempfile.TemporaryDirectory() as folder:
        folder = Path(folder)

        def draw(mode):
            return run(program, folder, mode, 40)

        def color(picture, u, v):
            width, height, pixels = picture
            start = (int(v * height) * width + int(u * width)) * 3
            return tuple(pixels[start:start + 3])

        def expect(name, picture, u, v, light, limit):
            """picture の場所 (u, v) が、明るさ light（赤, 緑, 青）で塗った絵と同じ色か。"""
            want = color(draw("lens-flat_" + "_".join(f"{value:.5f}" for value in light)), 0.5, 0.5)
            got = color(picture, u, v)
            assert all(abs(a - b) <= limit for a, b in zip(got, want)), f"{name}：{got}。計算した明るさ {light} の色は {want}"

        # 明るさ 10、幅 2 % の正方形が、画面の左（中心から -0.5）にある。1 点の光は、幅の 6 % の丸に広がる。
        flare = draw("lens-flare")
        level = 10 * mask(0.25) * (0.02 / 0.06) ** 2 * 0.675
        for place, tint in ((0.39, (0.5, 1, 0.4)), (0.31, (0.5, 0.8, 1)), (0.6, (1, 0.8, 0.4))):
            at = -0.5 * (place * 7 - 3.5)
            expect(f"レンズの光（{place}）", flare, at / 2 + 0.5, 0.5, [level * mask(at) * mask(at * 0.8) * value for value in tint], 8)
        expect("レンズの光の外", flare, 0.75, 0.9, (0, 0, 0), 1)

        # 一面が同じ明るさなら、にじみも一面で同じ。6 枚のぼけの濃さの合計を 6 で割った分だけ足される。
        dirt = draw("lens-dirt_0.3_0.3_0.3")
        gain = (0.3465 + 0.138 + 0.1176 + 0.066 + 0.066 + 0.061) / 6
        expect("汚れの無い側のにじみ", dirt, 0.2, 0.5, [0.3 * (1 + gain * 0.5)] * 3, 2)
        expect("汚れた側のにじみ", dirt, 0.8, 0.5, [0.3 * (1 + gain * (0.5 + 4 * tint)) for tint in (1, 0.5, 0)], 2)

        # 形の画像で広げるにじみ。光の合計は変わらないので、一面が同じ明るさなら何も変わらない。
        expect("形で広げても変わらない明るさ", draw("lens-kernel_0.3_0.3_0.3"), 0.5, 0.5, [0.3] * 3, 3)
        # 形は 64x64 で、5x5 と 4x4 の四角（明るさ 0.2159）と、中心の点（明るさ 1）から成る。広がる光の割合に、にじみの強さ 0.5 が掛かる。
        # 明るさ 10 は、7 を超えた分が 15 倍になって広がる。幅 2 % の正方形が、右へ 15.5/64 ずれた所で、幅 4/64 の四角になる。
        glow = 41 * 0.2159
        share = glow * 0.5 / (glow + 1 - 0.2159)
        spot = draw("lens-kernel-spot")
        expect("右へ写った光", spot, 0.25 + 15.5 / 64, 0.5, [(7 + 3 * 15) * share * 16 / 41 * (0.02 / (4 / 64)) ** 2] * 3, 8)
        expect("左へは写らない光", spot, 0.25 - 15.5 / 64, 0.5, [0] * 3, 2)

        # 色を逆にする表が、半分だけ効く。どの色も、まん中の灰色になる。
        before, after = draw("lens-ramp"), draw("lens-table")
        assert max(color(before, 0.9, 0.5)) - min(color(before, 0.9, 0.5)) > 100, "色の表を掛ける前の絵に、色の差が無い"
        for u, v in ((0.1, 0.1), (0.5, 0.5), (0.9, 0.2), (0.7, 0.9)):
            assert all(abs(value - 127.5) <= 3 for value in color(after, u, v)), f"色の表（{u}, {v}）：{color(before, u, v)} が {color(after, u, v)} になった"

        # 幅 2 % の白い正方形（まん中は、中心から -0.5）の、赤と緑だけが外へずれる。左の端には赤だけ、右の端には青だけが残る。
        fringe = draw("lens-fringe")
        for u, light in ((0.229, (10, 0, 0)), (0.2575, (0, 0, 10)), (0.222, (0, 0, 0)), (0.264, (0, 0, 0))):
            expect(f"色のずれ（{u}）", fringe, u, 0.5, light, 2)

        # 暗い色・中くらいの色・明るい色のそれぞれに、決まりから計算した補正が掛かる。
        for light in ((0.03, 0.02, 0.05), (0.3, 0.2, 0.1), (0.7, 0.8, 0.6)):
            expect("色の補正", draw("lens-grade_" + "_".join(str(value) for value in light)), 0.5, 0.5, grade(light), 3)

        # 場面の色には色を掛け、にじみ（ここでは半分の量）には掛けない。
        expect("にじみには掛からない色", draw("lens-tint_0.4_0.4_0.4"), 0.5, 0.5, [0.4 * 1.5, 0.4 * 1.0, 0.4 * 0.5], 3)

        # 灰色（0.5）の壁を、2 m 離れた光度 4π の灯りで照らす。範囲は 5 m。既定は距離の 2 乗、もう一方は (1-(2/5)^2) の 8 乗で弱まる。
        expect("距離の 2 乗で弱まる灯り", draw("lens-near"), 0.5, 0.5, [0.5 * 4 * (1 - (2 / 5) ** 4) ** 2 / 2 ** 2] * 3, 6)
        expect("範囲の端までなだらかに弱まる灯り", draw("lens-soft"), 0.5, 0.5, [0.5 * 4 * (1 - (2 / 5) ** 2) ** 8] * 3, 6)

        # 奥行き 2 m の箱が、30 m/秒と 9 m/秒で横へ動く。ぶれの長さは 1/30 秒に動いた量の半分で、そのまた半分が箱の外へはみ出す。描く速さ（1 コマの刻みの数）には依らない。
        for ticks in ("1", "2"):
            os.environ["CGE_AUTOMATION_TICKS"] = ticks
            # 箱ごと動かしても、止めた箱の頂点だけを動かしても、同じぶれになる。
            kinds = {name: edges(draw(f"lens-{kind}still"), draw(f"lens-{kind}motion"), 0.2) for name, kind in (("箱", ""), ("頂点", "vertex-"))}
            del os.environ["CGE_AUTOMATION_TICKS"]
            for name, boxes in kinds.items():
                print("動きのぶれ", name, ticks, boxes)
                for speed, (size, *blurred) in zip((30, 9), boxes):
                    want = size / 2 * speed / 30 * 0.5 / 2
                    assert all(want * 0.6 - 0.5 <= value <= want + 1 for value in blurred), f"{speed} m/秒の{name}のぶれが {blurred} 画素。計算では {want:.1f} 画素（刻み {ticks}）"

        # 平均する範囲に幅が無ければ、測らずに輝度 1 とみなすので、倍率は 0.18。幅があれば、一面の明るさ 5 が 0.18 になる。
        expect("測らない露出", draw("lens-unmeasured_5_5_5"), 0.5, 0.5, [5 * 0.18] * 3, 3)
        expect("測る露出", draw("lens-measured_5_5_5"), 0.5, 0.5, [0.18] * 3, 12)  # 明るさの区切りは 0.5 段なので、最大で 0.25 段ずれる。

        # 景色の画像は、右半分（カメラの側）だけが白い。カメラを向いた面には、白い半球が全部見える。
        ambient = draw("lens-ambient")
        expect("景色の光を受けた粗い面", ambient, *ROUGH, [0.5] * 3, 12)
        expect("景色を映した鏡の面", ambient, *MIRROR, [0.5] * 3, 12)
        exposed = draw("lens-ambient-exposed")
        expect("露出の後に足す景色の光を受けた粗い面", exposed, *ROUGH, [0.5] * 3, 12)
        expect("露出の後に足す景色を映した鏡の面", exposed, *MIRROR, [0.5] * 3, 12)

        # 膜の下の金属は、膜のくっきりした反射ではなく、粗い反射で照らされる。膜が跳ね返す数 % だけ、膜の無い金属より暗い。
        coat = draw("lens-coat")
        bare, coated = color(coat, *ROUGH), color(coat, *MIRROR)
        print("膜の無い金属と、膜の付いた金属", bare, coated)
        assert 60 < bare[1] < 240, f"膜の無い金属の明るさが、比べられる範囲に無い：{bare}"
        assert all(a * 0.8 <= b <= a * 1.05 for a, b in zip(bare, coated)), f"膜の付いた金属 {coated} が、膜の無い金属 {bare} と違う"
    print("LENS EFFECTS SMOKE PASS")
    write_measure(arguments.measure)


if __name__ == "__main__":
    main()
