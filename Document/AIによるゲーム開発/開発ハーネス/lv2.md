# 専用スキルとゲーム開発ハーネス（Lv2）

[AI によるゲーム開発へ](../lv1.md) ・ [制作と検証の流れ](../制作と検証/lv2.md)

ゲーム作者は「TopDown の歩行速度を少し落として。クリックで目的地へ向かうことも確認して」と依頼できる。AI は対象の版を調べ、変更案を作り、採用した版で同じ操作を試す。作者はシーンを開き直したり、試遊のためにゲーム画面へフォーカスを移したりする必要がない。

## 三つの入口

| 入口 | 用途 |
| --- | --- |
| [専用スキル `$aige-game-dev`](../../../.agents/skills/aige-game-dev/SKILL.md) | 依頼の解釈、確認のタイミング、追加指示の順序、変更と検証の進め方。Claude Code は `CLAUDE.md` から `AGENTS.md` を経て同じ手順を参照する |
| [GameHarness](../../../tools/GameHarness/Program.cs) | ターミナルや自動テストで、コマンドごとに JSON を一つ返す |
| [MCP](../../../Mcp/Program.cs) | Studio のチャットや外部 AI から、同じ編集と試遊を呼び出す。Studio のレビュー中は作業コピーだけを変更し、作者が選んだファイルを Studio が実体に反映する |

CLI と MCP は [Authoring の共通処理](../../../Authoring/GameHarness/GameDevelopment.cs) を使う。シーンの ID、文書の版、保存時のロック、ビルド、試遊は既存の Authoring の処理に従う。CLI の JSON ファイルは MCP では `plan` または `scenario` のオブジェクトとして渡す。MCP にローカルのファイル名を読ませる必要はない。

## 最初の試遊

エンジンのルートから PowerShell で実行する。.NET SDK と [テンプレート素材](../../../README.md) が必要。ゲームを作成する前に、現在のエンジンと対応する SDK パッケージを用意する。

```powershell
dotnet pack packaging/Sdk/Sdk.csproj -c Release
dotnet build Studio.Desktop/Studio.Desktop.csproj
$h = 'Studio.Desktop/bin/Debug/Studio.Desktop.dll'
dotnet $h --game-harness list
dotnet $h --game-harness new Walk TopDown
dotnet $h --game-harness context Walk
dotnet $h --game-harness play Walk src/Engine/Tools/GameHarness/examples/topdown.json
```

既存のゲームには `new` を実行せずに `context` から始める。既定の保存先は `Games`。各コマンドの末尾に `--games PATH`、`--engine PATH`、`--assets PATH` を指定できる。`--assets` はテンプレート名のフォルダーを含む親を指し、新規作成時にゲームのローカル設定へ記録する。既存ゲームの素材登録を変更する場合は Studio または MCP の `bind_assets` を使う。

### モデルの取り込み設定が合わないとき

素材の `.glb.meta` または `.gltf.meta` が `aige.gltf` を指定し、ビルドで `IMP002` が出る場合は、次の手順で互換用のコピーを作れる。

```powershell
$copy = dotnet $h --game-harness stage-assets TopDown | ConvertFrom-Json
if (!$copy.ok) { throw $copy.message }
dotnet $h --game-harness new WalkCopy TopDown --assets $copy.result.assets
dotnet $h --game-harness play WalkCopy src/Engine/Tools/GameHarness/examples/topdown.json
```

`stage-assets` は対象テンプレートの `Assets` をゲーム保存先の新しい `.assets-…` フォルダーに複製し、上記に該当するコピーの `importer` だけを `cge.gltf` に合わせる。`updated` で対象を確認できる。元のライブラリ、アセット ID、利用条件、他の設定は保持する。コピーはゲームが参照するため、使用中は保存しておく。

## 変更案を作って反映する

1. `context Walk` から対象シーンのパスと Entity の ID を得る。`node` でそのノードのコンポーネントと値を読む。
2. 取得した `revision` と `before` を含む変更案を作る。次の例は TopDown の歩行速度を 6 から 5 に変える。テンプレートを変更済みの場合は現在値を確かめる。
3. 差分を確認し、[自律レベル](../自律レベル/lv2.md) に応じて同じ案を反映する。

```powershell
$scene = 'Scenes/TopDownCharacter.json'
$id = '79f4cf3b-c080-4c9e-97e7-48e462655d08'
$node = dotnet $h --game-harness node Walk $scene $id | ConvertFrom-Json
if (!$node.ok) { throw $node.message }
$plan = @{
    game = 'Walk'
    changes = @(@{
        path = $scene
        revision = $node.result.revision
        members = @(@{
            id = $id
            component = 'AIGameEngine.Runtime.Character.CharacterMotion'
            member = 'WalkSpeed'
            before = 6
            after = 5
        })
    })
}
$plan | ConvertTo-Json -Depth 8 | Set-Content -Encoding utf8 -Path .artifacts/walk-plan.json
dotnet $h --game-harness review Walk .artifacts/walk-plan.json
```

```powershell
dotnet $h --game-harness apply Walk .artifacts/walk-plan.json
dotnet $h --game-harness check Walk
dotnet $h --game-harness play Walk src/Engine/Tools/GameHarness/examples/topdown.json
```

- 1 ファイルの変更は 1 件にまとめる。`members` は既存シーンの複数ノードを扱える。複合値を変えるときは残す成分も含めて値を渡す。
- C# とシーン全文には `members` の代わりに `text` を使う。`read Walk Gameplay/ClickToMove.cs` で現在の全文と版を取得できる。新規ファイルには `revision` に `"new"` を指定する。
- 企画書はゲームの `企画` フォルダーに Markdown で置く。下の階層も使える。`context` に版が出て、`read` で読み、`text` で変える。例：`企画/物語/長老.md`。ほかの場所の Markdown（`README.md` など）は扱わない。
- `review` は保存しない。`apply` では版と変更前の値を照合し、書き込み時にもう一度対象ファイルの版を確認する。競合時は変更案を残して現在の版を読み直す。人間の作業を保持して統合し、差分を再確認する。自動ブランチと履歴全体の保存は[別の仕様](../../変更履歴と復元/lv1.md)で扱う。
- `check` は対象文書の読み込みと各シーン内の Entity ID の欠落・重複を検査する。コンパイルや値の意味の検証はビルドとゲーム固有の試験で行う。

## 合わせ直しを見つける

`trace` は、企画書の上位や実装が変わったあと、まだ合わせていない関係を、上の文書から順に返す。ファイルは変えない。書き方は[仕様の階層](../仕様の階層/lv2.md#依存の書き方)を参照。

```powershell
dotnet $h --game-harness trace Walk
```

| 結果 | 意味と次の作業 |
| --- | --- |
| `mismatches` の `stale` | 相手が変わった。`relation` が `upper` なら上位、`implementation` なら実装、`body` ならこの文書の本文である。影響を調べ、直すか、合っていると確かめてから `current` の版を書く |
| `mismatches` の `unrecorded` | 版を書いていない。合っていることを確かめてから `current` を書く |
| `mismatches` の `missing` | 参照先がない。場所を直すか、関係を消す |
| `cycles` | 上位が回っている。どれが上位かを決め直す |
| `problems` | 読めない書き方の場所と理由 |
| `isolated` | どこにもつながらない文書。知らせるだけで、不合格にはしない |
| `versions` | 文書と、参照している実装の今の版 |

1 回に挙がるのは直接の下位だけである。直して版を書いたら、もう一度実行して次の下位を調べる。すべて合っていれば `consistent` が `true` になり、終了コードは 0、それ以外は 1 になる。

調べられるのは企画書、C#、`Scenes` の JSON で、ファイル単位で比べる。`Assets` の地図や素材、試遊の条件は調べない。版が合っていることは、内容が正しいことの証明ではない。

## 標準ルールに合わせる

`lint` は、ゲームの C# が[標準ルール](../リファクタリング/lv2.md#標準ルール)に合わない場所を返す。ファイルは変えない。直すときは、変更案を書き出すファイルを付け、ほかの変更と同じように確認して反映する。

```powershell
dotnet $h --game-harness lint Walk .artifacts/walk-lint.json
dotnet $h --game-harness review Walk .artifacts/walk-lint.json
dotnet $h --game-harness apply Walk .artifacts/walk-lint.json
```

| `rule` | 見つけるもの | 直し方 |
| --- | --- | --- |
| `space` | 識別子や記号の間の余分な空白、2 つ以上続く空白 | 自動 |
| `trailing-space` | 行の終わりの空白 | 自動 |
| `blank-line` | 余分な空行 | 自動 |
| `final-newline` | 末尾の改行の不足 | 自動 |
| `tab` | 字下げのタブ | 自動 |
| `this` | `this.` のないインスタンスメンバー | 自動 |
| `syntax` | 構文の誤り。そのファイルのほかの規則は調べない | 手で直す |

- 同じ行の同じ規則は 1 件と数える。`violations` は先頭の 200 件で、残りの数は `omitted`、規則ごとの全体の数は `counts` に入る。
- 変更案のファイルが既にあるときは、上書きせずに止まる。自動で直せるものがなければ、ファイルを作らない。
- 合わない場所が残っていれば終了コードは 1、なければ 0。
- 空白の修正では、直した後の C# が元と同じ構文になることを毎回確かめる。
- `this` は、ゲームのソースにあるメンバーだけを見つける。エンジンの型から継いだメンバーと、`#if` で無効になっている部分は調べない。
- 改行の位置と字下げの幅は調べない。

## 整理の前後で動きが同じかを比べる

動きを変えない整理（リファクタリング）では、コードを変える前に `refactor-start` で今の結果を記録し、変えた後に `refactor-check` で比べる。

```powershell
dotnet $h --game-harness refactor-start Walk .artifacts/walk-refactor.json
```

```powershell
dotnet $h --game-harness refactor-check Walk
```

条件のファイルの例は次のとおり。省くと、試験と、Windows ではビルドだけを比べる。

```json
{"build":"auto","scenarios":[{"frames":8,"input":"MouseLeft@1-2","expect":[{"path":"frames","value":8}]}]}
```

| 比べるもの | 違いとするもの |
| --- | --- |
| ビルド（`build`） | ビルドが通らない。ゲームの C# の警告が、種類ごとの数で増えた |
| 試験（`tests`） | ゲームのフォルダーにある `dotnet test` の試験で、結果が変わった、消えた、増えた |
| 試験の側（`test-files`） | 試験のフォルダーのファイルを、整理の間に変えた、足した、消した |
| 試遊（`playtest`） | `scenarios` の試遊で、レポートの値か最後の画像が変わった |

- `build` の `auto` は、Windows では `Windows` を作り、ほかでは作らない。`none`、`Windows`、`Android`、`Browser` も選べる。
- 整理の前から不合格の試験があるとき、合格した試験がないとき、比べるものが一つもないときは、`ready` が `false` になり、記録を残さない。
- 試遊は前後とも 2 回ずつ動かす。整理の前の 2 回で違った項目（時間など）は比べず、`unstable` に示す。
- 比べていないものは `unverified` に示す。`dotnet test` で動かない検査プログラムもここに入る。
- `changedSources` は、整理で変わった C# とシーン。`Assets` の素材の変更は調べない。
- 違いがあれば終了コードは 1、なければ 0。記録がないとき、比べる間にソースが変わったときは 2。
- 記録は `<ゲーム>/.cge/refactor/before.json` に一つだけ残り、次の `refactor-start` で置き換わる。

`same: true` は、**比べた範囲で同じ**という意味である。試験も試遊も通らないコードの変化は、結果の違いとしては見つからない。そこで、整理で変えた行のうち、試験が一度も通っていない行を `coverage` に示す。

```json
{"measured":true,"untested":[{"path":"ルール/データ.cs","line":15,"lastLine":15,"side":"after","text":"public static int 必要経験(int レベル)=>…"}],"omitted":0}
```

- `side` の `after` は整理の後の行、`before` は整理で消した行。消した行は、整理の前の試験が通っていなかったときに示す。
- 示した行があっても、`same` と終了コードは変えない。整理の前のコードに戻し、その行を通る試験を足してから、`refactor-start` でやり直す。
- 空白、空行、コメントだけの変更は示さない。続く行は一つにまとめ、先頭の 50 件だけを示して、残りの数を `omitted` に入れる。
- `measured` が `false` なら、行の記録が取れていない。`untested` が空でも、通っていない行がないとは言えない。試験のプロジェクトが一つもないときや、一つでも記録できないときにこうなる。
- 試遊だけが通る行も `untested` に入る。試遊が通った行は記録していない。
- 三項演算子と `switch` 式は各分岐のカバレッジを確認できる場合に使える。分岐のある行は Cobertura の `condition-coverage` で全経路を通った記録が必要。同じ分岐を繰り返した可能性があるため、複数の部分記録は足さない。分岐情報自体が出ない計測では行の実行しか分からないため、各処理を別の行に分けて確認する。定数など実行行として記録されない変更は示さない。
- 通った行でも、試験がその結果を確かめているとは限らない。

記録には、試験のプロジェクトが使っている `Microsoft.NET.Test.Sdk` に付いてくる道具を使うので、ゲームに参照を足す必要はない。

## 試遊を判定する

[TopDown の入力例](../../../tools/GameHarness/examples/topdown.json) は画面上の相対位置 (0.65, 0.55) を左クリックする。8 フレームでカメラの親が水平に 0.1 m 以上動くことを検査する。TopDown では親がプレイヤー。移動開始が分かっても、目的地への到達や指定した歩行速度の正確さは別途測定する。

| 設定 | 動作 |
| --- | --- |
| `frames` | 1～600。Windows のゲームをビルドし、GPU（D3D12）で非表示実行する |
| `adapter` | 省略時は `hardware`（GPU）。`warp` はソフト描画で、GPU のない環境や GPU による違いの切り分けに使う。指定と違う装置で動いたら失敗になる |
| `input` | 0 始まり、末尾を含まない区間。`MouseLeft@1-2` は 1 フレーム分の押下。複数は `;` で区切り、無入力は空文字列 |
| `cursorX`、`cursorY` | 0～1 の固定位置。省略時は中央。ホストのカーソルを移動しない |
| `expect` | 1 件以上の `{path, op, value}`。既定の `eq` は JSON の一致、数値の `ge` と `le` は以上・以下。欠落パスは不合格 |
| `path` | 例は `physicsPrecision.storageSelection` や `renderObjectCounts.0`。追加指標 `focusHorizontalDistance` は先頭と末尾の `focusPositions` の水平変位。親を観測できない場合は測定不能 |

試遊の前後で C# とシーンの版を照合する。企画書はゲームに入らないので照合しない。前後で異なる場合は `sourcesUnchanged` と `passed` がともに false になる。素材や SDK の同一性までは照合しない。完走時は `<ゲーム>/.cge/playtests/<実行ID>/` に `frame.png`、`report.json`、入力・版・判定をまとめた `result.json` が残る。

CLI は成功時に `ok: true` と終了コード 0 を返す。ビルドコマンドの失敗・試遊の判定不一致は 1、入力不備・競合・試遊前のビルド失敗や実行エラーは 2、中断は 130。MCP の試遊は応答の `passed` と各検査結果を読む。

## 速さを調べる

`profile` は、最適化した版を組み立て、同じ入力を 1 本と複数本で動かして比べる。どこに時間がかかり、なぜ 1 本でしか動かず、直すと全体が何倍になるかを、長い順に返す。条件のファイルは省ける。

```powershell
dotnet $h --game-harness profile Walk
```

条件の例は `{"frames":240,"input":"W@1-60","repeats":2}`。`workers` で本数を、`ticksPerFrame` で 1 フレームに進める固定ティックの数（1～8、既定は 1）を、`compare` を `false` にすると複数本だけを測る（並列化率は推定になる）。記録と全部の数値は `.cge/profiles` に残る。値の読み方は[測定の使い方](../../スケーラビリティ/測定と段階/lv2.md#プロファイラ)を参照。最適化は、この結果で長い処理から選ぶ。

## 対応範囲と再検証

- Windows ホストのビルド先は `build GAME Windows`、`build GAME Android`、`build GAME Browser` から選択する。`browser-kit GAME` は、[ブラウザー版 Studio の「実行」](../../エディタ/ブラウザー版/lv2.md)に要る束を作る。自動試遊は Windows 版。ブラウザーや実機の操作、音や遊び心地は別途確認する。
- MCP では `game_context`、`review_game_changes`、`apply_game_changes`、`play_game_scenario`、`profile_game` に対象の `name` を渡す。Studio における作業コピーの破棄後はコピー内の証拠も残らないため、採用版を再検証する。
- [共通ハーネス用の設定](../../../tools/GameHarness/accept.json) は `aih accept --project . --config tools/GameHarness/accept.json` でビルドと編集試験を行う。単独では Debug ビルド後に `python -B tests/game_harness_smoke.py` を実行する。
- 画像付きの回帰試験は `python -B tests/game_harness_smoke.py --play --assets <素材ライブラリ>`。専用のゲームを作り、無入力で移動条件だけが不合格になることと、クリック入力で合格することを確かめる。試験用のゲームと証拠は `.artifacts/verification` に残る。
