---
name: aige-engine-dev
description: AIGameEngine 本体の機能（物理、アニメーション、描画、音、外部ツールとの連携など）を AI が作るときに使う。機能票の作成、検査の固定、実装、わざと壊した実装による検査の確認、合格判定までを扱う。個別のゲームの制作は aige-game-dev を使う。
---

# AIGameEngine の機能を作る

[機能開発ハーネス](../../../Document/機能開発ハーネス/lv1.md) の考え方に従い、[機能票と検査](../../../Document/機能開発ハーネス/機能票と検査/lv2.md) のコマンドを使う。

```powershell
dotnet build Studio.Desktop/Studio.Desktop.csproj
$e = 'Studio.Desktop/bin/Debug/Studio.Desktop.dll'
dotnet $e --engine-harness list
```

## 進め方

1. `new FEATURE` で機能票を作る。既にある機能なら `context FEATURE` で、関係するファイル、未コミットの変更、前回の結果を読む。
2. 目的、範囲外、守ること、正しい答えの出し方、合格条件を書く。遊び方や見た目など、作者しか決められないことは `needsAuthor` に書き、答えをもらう。推測で `answer` を埋めない。
3. 入口になる型と、合格条件の試験だけを先に書く。`freeze FEATURE` で、試験が不合格になることを確かめて固定する。既にある機能を守る場合は `--existing` を付ける。
4. 実装する。`check FEATURE --stage 2` のように短い段から始める。
5. `mutants.json` に、実際に起こりそうな間違いを書く。段 2 以降の検査ごとに、見つけるべき壊し方を一つ以上用意する。
6. `accept FEATURE` で全部を行い直す。合格したら、文書と見本のゲームを更新する。

## 守ること

- 実装に合わせて検査を緩めない。検査の誤りを直すときは、理由を付けて固定し直し、変更前後を作者に見せる。
- `Blocked` と `NotRun` を合格と報告しない。必要なものと、確かめていない範囲を伝える。
- 作業ツリーにある他の変更を保護する。壊した実装は、ハーネスが作る複製だけで試す。
- 同じ検査が 3 回続けて不合格なら、原因の候補を区別する実験に切り替える。
- 測る処理は C# で `tests/Engine.Tests/EngineProbe` に加える。Python は、Blender のように相手のツールが求める場合だけに使う。
