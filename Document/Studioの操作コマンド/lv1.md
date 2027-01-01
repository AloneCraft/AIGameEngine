# Studio の操作コマンド（Lv1）

`tools/StudioCli` は、起動中の Studio をコマンドだけで動かします。マウスやキーの入力は使いません。AI が画面を確かめるときや、同じ操作を繰り返すときに使います。

## 使い方

先に 2 つをビルドします。

```powershell
dotnet build Studio.Desktop/Studio.Desktop.csproj
```

```powershell
dotnet build Studio.Desktop/Studio.Desktop.csproj
```

起動中の MCP が DLL をつかんでいて Studio のビルドが失敗するときは、`-p:StudioSkipMcp=true` を足します。MCP は作り直されません。

```powershell
$s = 'Studio.Desktop/bin/Debug/Studio.Desktop.dll'
dotnet $s --studio-cli start
dotnet $s --studio-cli run 地図を編集
dotnet $s --studio-cli click 塗りつぶす
dotnet $s --studio-cli click 'タイル 道'
dotnet $s --studio-cli click 塗りつぶす
dotnet $s --studio-cli cell 1 1
dotnet $s --studio-cli shot shot.png
dotnet $s --studio-cli stop --discard
```

| 命令 | 動作 |
| --- | --- |
| `start [--games フォルダー]` | 受け口を開いて Studio を起動し、`pid=番号` を返す |
| `list [--all]` | 触れる部品を「番号、種類、名前、値」で返す。`--all` は画面の文も返す |
| `commands` | 「探す」画面に出る操作の一覧 |
| `run 操作名` | その操作を実行する。今は使えない操作なら失敗する |
| `click 名前` | ボタンや切り替えを押し、一覧の行を選ぶ。同じ名前が複数あるときは `#番号` |
| `set 名前 値` | 入力欄、数、選択肢、切り替えに値を入れる |
| `cell x y [x2 y2]` | 地図のマスを今の道具で押す。4 つ指定するとドラッグ |
| `key 名前 [--ctrl]` | 地図エディタにキーを送る |
| `status` | 状態の文 |
| `size 幅 高さ` | 窓の大きさを変える。広い画面で画像を撮るときに使う |
| `shot ファイル.png` | 画面を画像にする |
| `stop [--discard]` | 閉じる。地図に保存していない変更があるときは `--discard` が要る |

地図に保存していない変更があるままゲームを切り替えようとすると、Studio は切り替えずに「保存して切り替える」「破棄して切り替える」「やめる」を出します。窓を閉じようとしたとき（`run 終了` も同じ）は、「保存して閉じる」「破棄して閉じる」「やめる」になります。`click` でどれかを選ぶまで、`run` は失敗します。保存できないときは理由を返し、選ぶ画面を出したままにします。`stop --discard` は尋ねずに閉じます。

AI への依頼や測定など、画面を操作できない作業の間も、`run 終了` と `stop` で閉じられます。作業は途中で止まります。

「ホーム」を見ている間、`list` と `click` はホームと上段・下段を対象にします。レベルに移るには `click` でレベルのタブを押すか、`open-game`・`open-file` を使います。閉じている窓の部品は出ないので、先に `run` で窓を開きます。

「探す」か、答えを待つ確認が出ている間、`list` と `click` はその中だけを対象にします。開いている小窓と、一覧で選んでいる行の中の部品も対象です。ほかのときは、Studio の外へ出した窓の中も対象にします。同じ名前の部品が複数の窓にあるときは、最後に `run` で開いた窓の物を指します。地図を閉じるには `click 地図を閉じる` を使います。Studio が複数あるときは `--pid` で指定します。成功は終了コード 0、失敗は 1 で、理由を標準エラーに出します。

## Linux で使う

Windows と同じ命令を使えます。画面の無いクラウドの計算機でも動きます。Ubuntu 24.04 と .NET SDK 10.0.302 で確かめました。

.NET SDK が無いときは、公式の導入スクリプトで入れます。

```bash
curl -sSL -o dotnet-install.sh https://dot.net/v1/dotnet-install.sh
```

```bash
bash dotnet-install.sh --version 10.0.302
```

```bash
export PATH="$HOME/.dotnet:$PATH"
```

仮の画面（Xvfb）と、GPU が無くても動く Vulkan のドライバーを入れます。

```bash
sudo apt-get update
```

```bash
sudo apt-get install -y xvfb mesa-vulkan-drivers libegl1
```

2 つをビルドして、画面を画像にします。

```bash
dotnet build Studio.Desktop/Studio.Desktop.csproj
```

```bash
dotnet build Studio.Desktop/Studio.Desktop.csproj
```

```bash
s=Studio.Desktop/bin/Debug/Studio.Desktop.dll
```

```bash
dotnet $s --studio-cli start
```

```bash
dotnet $s --studio-cli size 1600 960
```

```bash
dotnet $s --studio-cli shot shot.png
```

```bash
dotnet $s --studio-cli stop
```

- `DISPLAY` が無いときは、`start` が仮の画面を開きます。Studio を閉じると、約 10 秒後に仮の画面も終わります。`DISPLAY` があるときは、その画面に出します。
- 受け口は、一時フォルダーの `CoreFxPipe_aigameengine-studio-<PID>` というソケットです。`TMPDIR` を変えるときは、`start` とほかの命令で同じ値にします。
- Studio の出力は `.artifacts/studio-cli/<PID>.log` に残ります。起動に失敗したときは、`start` が最後の数行を出します。
- Vulkan のドライバーが無いと、Studio は起動の途中で異常終了します。`start` が足りない物を知らせます。

Linux の Studio でできないことは次のとおりです。

- ゲームのビルドと実行、「ゲームと同じ表示」、「別ウィンドウで開く」、「物理精度を調べる」、「速さを調べる」。3D の画面は「軽い表示」だけです。
- ビルドしていないゲームで、部品を追加することと、C# にあるすべての値を詳細の欄に出すこと。

使えない操作を `run` に渡すと、理由を返して失敗します。

## 守ること

- 受け口は `--control` を付けて起動したとき（`start` が付けます）だけ開きます。
- AI に頼んでいる間だけ、Studio が起動した AI のための別の受け口が開きます。名前は毎回変わります。できるのは、視点と選択を動かすことと、作業コピーを作ることだけです。
- 接続できるのは、この PC の同じ利用者だけです（名前付きパイプ `aigameengine-studio-<PID>`。Linux ではソケット）。
- 同じ利用者の権限で動くプログラムは、受け口を通して Studio を操作できます。

## できないこと

- 3D の画面を指す操作、ドラッグによる物の移動。
- ブラウザー版。
- 「新しい場面」などで開く小さな窓。`list` と `shot` には出ません。
- `shot` は画面の部品を描き直した画像です。GPU で直接描く 3D の画面は写らないことがあります。

## 検査

`features/studio.cli`。測定は `tests/Engine.Tests/EngineProbe` の `studio.cli` で、小さなゲームを作り、CLI だけで地図を編集してファイルを読み直します。保存していない地図があるときに × と「終了」で尋ねることと、`stop --discard` で尋ねずに閉じることも測ります。`studio.cli-unsaved` は、地図に保存していない変更があるままゲームを切り替えるときに、変更が黙って消えないかを測ります。`studio.cli-busy` は、AI の作業中に「終了」で閉じられること、AI のプロセスと作業コピーが残らないこと、使えない操作を断ることを測ります。本物の `codex` は起動せず、終わらない代わりのプロセスを使います。どれもリポジトリの直下で実行します。Linux では、検査が `start` を使わずに Studio を起動する場面もあるので、全体を仮の画面の中で動かします。同じ理由で、.NET を導入スクリプトで入れたときは `DOTNET_ROOT` も要ります。

```bash
export DOTNET_ROOT="$HOME/.dotnet"
```

```bash
dotnet build tests/Engine.Tests/Engine.Tests.csproj
```

```bash
xvfb-run -a dotnet tests/Engine.Tests/bin/Debug/net10.0-windows10.0.19041.0/Engine.Tests.dll --engine-probe studio.cli studio-cli.json
```

```bash
xvfb-run -a dotnet tests/Engine.Tests/bin/Debug/net10.0-windows10.0.19041.0/Engine.Tests.dll --engine-probe studio.cli-unsaved studio-unsaved.json
```

```bash
xvfb-run -a dotnet tests/Engine.Tests/bin/Debug/net10.0-windows10.0.19041.0/Engine.Tests.dll --engine-probe studio.cli-busy studio-busy.json
```
