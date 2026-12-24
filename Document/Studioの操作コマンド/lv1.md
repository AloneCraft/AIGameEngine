# Studio の操作コマンド（Lv1）

`tools/StudioCli` は、起動中の Studio をコマンドだけで動かします。マウスやキーの入力は使いません。AI が画面を確かめるときや、同じ操作を繰り返すときに使います。

## 使い方

先に 2 つをビルドします。

```powershell
dotnet build Studio.Desktop/Studio.Desktop.csproj
```

```powershell
dotnet build tools/StudioCli/StudioCli.csproj
```

起動中の MCP が DLL をつかんでいて Studio のビルドが失敗するときは、`-p:StudioSkipMcp=true` を足します。MCP は作り直されません。

```powershell
$s = 'tools/StudioCli/bin/Debug/net10.0/StudioCli.dll'
dotnet $s start
dotnet $s run 地図を編集
dotnet $s click 塗りつぶす
dotnet $s click 'タイル 道'
dotnet $s click 塗りつぶす
dotnet $s cell 1 1
dotnet $s shot shot.png
dotnet $s stop --discard
```

| 命令 | 動作 |
| --- | --- |
| `start [--games フォルダー]` | 受け口を開いて Studio を起動し、`pid=番号` を返す |
| `list [--all]` | 触れる部品を「番号、種類、名前、値」で返す。`--all` は画面の文も返す |
| `commands` | 「探す」画面に出る操作の一覧 |
| `run 操作名` | その操作を実行する |
| `click 名前` | ボタンや切り替えを押し、一覧の行を選ぶ。同じ名前が複数あるときは `#番号` |
| `set 名前 値` | 入力欄、数、選択肢、切り替えに値を入れる |
| `cell x y [x2 y2]` | 地図のマスを今の道具で押す。4 つ指定するとドラッグ |
| `key 名前 [--ctrl]` | 地図エディタにキーを送る |
| `status` | 状態の文 |
| `shot ファイル.png` | 画面を画像にする |
| `stop [--discard]` | 閉じる。地図に保存していない変更があるときは `--discard` が要る |

地図に保存していない変更があるままゲームを切り替えようとすると、Studio は切り替えずに「保存して切り替える」「破棄して切り替える」「やめる」を出します。窓を閉じようとしたとき（`run 終了` も同じ）は、「保存して閉じる」「破棄して閉じる」「やめる」になります。`click` でどれかを選ぶまで、`run` は失敗します。保存できないときは理由を返し、選ぶ画面を出したままにします。`stop --discard` は尋ねずに閉じます。

シート（開始画面、地図エディタなど）が開いている間、`list` と `click` はシートの中だけを対象にします。Studio が複数あるときは `--pid` で指定します。成功は終了コード 0、失敗は 1 で、理由を標準エラーに出します。

## 守ること

- 受け口は `--control` を付けて起動したとき（`start` が付けます）だけ開きます。
- 接続できるのは、この PC の同じ利用者だけです（名前付きパイプ `aigameengine-studio-<PID>`）。
- 同じ利用者の権限で動くプログラムは、受け口を通して Studio を操作できます。

## できないこと

- 3D の画面を指す操作、ドラッグによる物の移動。
- ブラウザー版。
- `shot` は画面の部品を描き直した画像です。GPU で直接描く 3D の画面は写らないことがあります。

## 検査

`features/studio.cli`。測定は `tests/EngineProbe` の `studio.cli` で、小さなゲームを作り、CLI だけで地図を編集してファイルを読み直します。リポジトリの直下で実行します。
