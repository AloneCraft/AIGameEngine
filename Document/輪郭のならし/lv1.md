# 輪郭のならし（Lv1）

[全体仕様へ](../lv0.md)

斜めの線や細い物の階段状のぎざぎざを減らす。

## 使い方

場面の `PostProcessVolume` の `AntiAliasing` で選ぶ。既定は `Temporal`。

| 値 | 内容 |
| --- | --- |
| `Temporal` | 描く場所を 1 画素の中で毎コマずらし、続くコマを重ねる（TAA）。1 画素より細い線の途切れと、ちらつきも減らす |
| `Fxaa` | 完成した絵から輪郭を探して、なだらかにする |
| `None` | 何もしない |

## 決まり

- `Fxaa` は、完成した絵（トーンマッピングの後の表示用の値）に掛ける。`Temporal` は、トーンマッピングの前の色を重ねる。どちらも、深度と HDR 色を対数で持つ形は変えない。
- 色の表（`ColorTable`）と画面 UI より前に掛ける。画面 UI の文字はぼけない。
- 粗い画面（`PixelLook`）では掛けない。画素の角が絵の一部だからである。
- Windows だけで動く。Web と Android は何もしない。

[機能票 `rendering.antialias`](../../features/rendering.antialias/feature.json) は下書きです。合格の線（輪郭の画素が 15.5 dB 以上、全画素が 21 dB 以上）は、下の測定値から決めた案です。

## 限界

`Fxaa` では、1 画素より細い線が点線になる崩れと、動く物のちらつきは直らない。`Temporal` を使う。描画を小さくして拡大する機能（超解像）はない。

## 測り方と結果（2026-12-31、GeForce RTX 4060 Ti）

`tests/Engine.Tests/EngineProbe` の `antialias.pictures`。暗い壁の前に光る細い棒を並べた場面を `tests/AntiAliasingProbe` で描く。正解の絵は、1 画素に 16 点で描いて縮めた絵。

| 値 | 切 | `Fxaa` | `Temporal` |
| --- | --- | --- | --- |
| 輪郭の画素の PSNR（dB、大きいほど正解に近い） | 14.16 | 16.39 | 18.60 |
| 全画素の PSNR（dB） | 19.94 | 22.17 | 24.38 |
| 画面の効果と後処理の段の GPU 時間（1080p、ms） | 0.07 | 0.16 | 0.27〜0.41 |

時間は 3 回ずつ測った。Unity、Unreal Engine、Godot との実行比較はしていない。
