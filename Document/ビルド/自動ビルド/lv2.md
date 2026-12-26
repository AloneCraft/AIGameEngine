# 自動ビルド（Lv2）

[ビルドへ](../lv1.md)

GitHub が、main への反映とプルリクエストのたびに、エンジン、Studio、見本ゲームをビルドして試験する。設定は [`.github/workflows/build.yml`](../../../.github/workflows/build.yml) にある。

## 確かめること

| 仕事 | 内容 |
| --- | --- |
| エンジンと Studio（Windows） | ソリューション全体のビルド、試験、SDK のパッケージ、Studio の発行 |
| Studio と試験（Linux） | Studio のビルドと試験。ECS の試験は 128 ビットと 192 ビットの両方 |
| 見本ゲーム | 横スクロール見本（Windows、Web、Android）と灯守の旅（Windows）のビルド |

ひな形（`Templates`）は、素材がリポジトリに無いためビルドしない。画面と描画の試験は、GPU と窓が要るため行わない。

## できた物の受け取り方

[Actions](https://github.com/AloneCraft/AIGameEngine/actions) で実行を選び、下の Artifacts から取り出す。14 日で消える。

- `SDK` は、エンジンのフォルダーの `.artifacts/packages` に置く。
- `Studio-Windows` は、エンジンのフォルダーを指定して起動する: `Studio.Desktop.exe --engine <エンジンのフォルダー>`
- Web 版は、localhost か HTTPS で配信して開く。
- Android 版は、試すための署名を付けた Debug 版である。

## 手で動かす

Actions の「ビルドと試験」で「Run workflow」を押し、枝を選ぶ。main に入った後から使える。
