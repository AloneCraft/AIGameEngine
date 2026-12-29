#!/bin/bash
# 1960 年と 1955 年の本を読み、1970 年の境界の、1960 年、1955 年、1950 年の人口を作る。先に 1965 年と 1970 年の本を読んでおく。
set -eu
PY=${PY:-python3}; HERE=$(cd "$(dirname "$0")" && pwd); cd "$READING_ROOT/ocr"
cut_book(){ mkdir -p "$1"; for f in $3; do CLOSE=$2 "$PY" -I "$HERE/seg.py" "g/$f" "$1/$f.pkl" >/dev/null; done; }
cut_book seg 1,1 "000007914891 000007914892"
"$PY" -I "$HERE/read.py" k60 学ぶ; "$PY" -I "$HERE/read.py" k60 学ぶ; "$PY" -I "$HERE/read.py" k60
# 1955 年の本は字がかすれているので、切れ目をつなぐ強さを 4 通りで読み、行ごとに一番計算が合う物を選ぶ。
cut_book seg 1,1 "000007914623 000007914624 000007914625"
"$PY" -I "$HERE/read.py" k55 学ぶ; "$PY" -I "$HERE/read.py" k55 学ぶ
for c in 1,1 3,3 4,3 5,3; do
    n=_${c%,*}; cut_book "seg_$c" $c "000007914623 000007914624 000007914625"; cp k55_fit.npz "k55${n}_fit.npz"
    SEG=seg_$c NAME=$n "$PY" -I "$HERE/read.py" k55 学ぶ; SEG=seg_$c NAME=$n "$PY" -I "$HERE/read.py" k55
done
"$PY" -I "$HERE/mix.py" k55 _1 _3 _4 _5
"$PY" -I "$HERE/l60.py"; "$PY" -I "$HERE/l55.py"; "$PY" -I "$HERE/out55.py"
