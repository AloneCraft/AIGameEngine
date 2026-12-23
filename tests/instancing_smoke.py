"""まとめて描く機能と文字の入力を、窓を出さずに動かした小さなゲームの絵で検証する。

事前に tests/InstancingProbe を同じ構成でビルドする。絵は 1 つずつ別のメッシュで描いたものを正解とする。
"""
import argparse
import os
from pathlib import Path
import struct
import subprocess
import tempfile
import zlib

ROOT = Path(__file__).resolve().parents[1]
FRAMES = 60


def read_png(path):
    data = path.read_bytes()
    at, packed, width, height, channels = 8, b"", 0, 0, 0
    while at < len(data):
        size, kind = struct.unpack(">I4s", data[at:at + 8])
        body = data[at + 8:at + 8 + size]
        at += size + 12
        if kind == b"IHDR":
            width, height, depth, color = struct.unpack(">IIBB", body[:10])
            assert depth == 8 and color in (2, 6), (depth, color)
            channels = 3 if color == 2 else 4
        elif kind == b"IDAT":
            packed += body
    raw, stride = zlib.decompress(packed), width * channels
    rows, previous = [], bytearray(stride)
    for y in range(height):
        kind, row = raw[y * (stride + 1)], bytearray(raw[y * (stride + 1) + 1:(y + 1) * (stride + 1)])
        for x in range(stride if kind else 0):
            left = row[x - channels] if x >= channels else 0
            up, corner = previous[x], previous[x - channels] if x >= channels else 0
            guess = left + up - corner
            paeth = min((abs(guess - left), 0, left), (abs(guess - up), 1, up), (abs(guess - corner), 2, corner))[2]
            row[x] = (row[x] + (0, left, up, (left + up) // 2, paeth)[kind]) & 255
        rows.append(bytes(row[i] for i in range(stride) if i % channels < 3))
        previous = row
    return width, height, b"".join(rows)


def run(program, folder, mode):
    picture = folder / f"{mode}.png"
    environment = dict(os.environ, INSTANCING_PROBE=mode, CGE_AUTOMATION_FRAMES=str(FRAMES), CGE_AUTOMATION_CAPTURE=str(picture),
                       CGE_AUTOMATION_REPORT=str(folder / f"{mode}.json"),
                       CGE_AUTOMATION_TEXT="3:届かない\n20:駅前に\\b広場\\{Shift+Left}\\{Shift+Left}\\{Ctrl+X}\\{Home}\\{Ctrl+V}\n30:\\r\n40:もう届かない")
    result = subprocess.run([program], cwd=program.parent, env=environment, capture_output=True, encoding="utf-8", errors="replace", timeout=300)
    assert result.returncode == 0 and picture.exists(), (mode, result.returncode, result.stdout, result.stderr)
    texts = [line[len("PROBE text "):] for line in result.stdout.splitlines() if line.startswith("PROBE text ")]
    expected = [" ".join(f"{ord(c):04X}" for c in text) for text in ("駅前に\b広場\x18\x16", "\r")]
    assert texts == expected, (texts, expected)
    field = " ".join(f"{ord(c):04X}" for c in "広場駅前")
    assert f"PROBE field {field}" in result.stdout.splitlines(), result.stdout
    if mode != "separate":
        assert "PROBE rejections ok" in result.stdout, result.stdout
    return read_png(picture)


def difference(first, second):
    """どれかの色が 8 段階より多く違う画素の割合と、違いの平均。"""
    assert first[:2] == second[:2]
    a, b = first[2], second[2]
    wrong = sum(max(abs(a[i + c] - b[i + c]) for c in range(3)) > 8 for i in range(0, len(a), 3))
    return wrong / (len(a) // 3), sum(abs(x - y) for x, y in zip(a, b)) / len(a)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--configuration", default="Debug")
    parser.add_argument("--keep", type=Path, help="絵を残すフォルダー")
    options = parser.parse_args()
    program = next((ROOT / "tests/InstancingProbe/bin").glob(f"**/{options.configuration}/**/InstancingProbe.exe"))
    with tempfile.TemporaryDirectory() as temporary:
        folder = options.keep or Path(temporary)
        folder.mkdir(parents=True, exist_ok=True)
        separate = run(program, folder, "separate")
        for mode in ("instanced", "recovered"):
            wrong, average = difference(separate, run(program, folder, mode))
            print(f"{mode}: 違う画素 {wrong:.4%}、違いの平均 {average:.4f}")
            assert wrong < 0.002 and average < 0.1, "まとめて描いた絵が、1 つずつ描いた絵と違う。"
        wrong, _ = difference(separate, run(program, folder, "empty"))
        print(f"empty: 違う画素 {wrong:.4%}（0 個にすると消えるので、大きく違うはず）")
        assert wrong > 0.05
        wrong, _ = difference(separate, run(program, folder, "crowd"))
        print(f"crowd: 違う画素 {wrong:.4%}（上限の数の箱を足すので、大きく違うはず）")
        assert wrong > 0.05
    print("合格")
