# 輪郭のならし（Lv1）

[全体仕様へ](../lv0.md)

斜めの線や細い物の階段状のぎざぎざを減らす。

## 使い方

場面の `PostProcessVolume` の `AntiAliasing` を `Fxaa` にする。既定は `None`。

## 決まり

- 完成した絵（トーンマッピングの後の表示用の値）に掛ける。深度と HDR 色の対数の扱いには触れない。
- 色の表（`ColorTable`）と画面 UI より前に掛ける。画面 UI の文字はぼけない。
- 粗い画面（`PixelLook`）では掛けない。画素の角が絵の一部だからである。
- Windows だけで動く。Web と Android は何もしない。

[機能票 `rendering.antialias`](../../features/rendering.antialias/feature.json) は下書きです。合格の線（輪郭の画素が 15.5 dB 以上、全画素が 21 dB 以上）は、下の測定値から決めた案です。

## 限界

1 画素より細い線が点線になる崩れは直らない。動く物のちらつきも減らない。複数のフレームを重ねる方式（TAA）で扱う（未実装）。

## 測り方と結果（2026-12-27、GeForce RTX 4060 Ti）

`tests/Engine.Tests/EngineProbe` の `antialias.pictures`。暗い壁の前に光る細い棒を並べた場面を `tests/AntiAliasingProbe` で描く。正解の絵は、1 画素に 16 点で描いて縮めた絵。

| 値 | 切 | `Fxaa` |
| --- | --- | --- |
| 輪郭の画素の PSNR（dB、大きいほど正解に近い） | 14.16 | 16.39 |
| 全画素の PSNR（dB） | 19.94 | 22.17 |
| 後処理の段の GPU 時間（1080p、ms） | 0.07〜0.66 | 0.15〜0.17 |

時間は回によって揺れる。描画が軽いと GPU の動作周波数が下がるためで、安定した回では「切」が約 0.08 ms だった。増える分はおよそ 0.1 ms とみる。720p の時間は揺れが大きく、判断に使わない。Unity、Unreal Engine、Godot との実行比較はしていない。
