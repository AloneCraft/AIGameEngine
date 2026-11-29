# Studio のデバッグ

Windows · D3D12 のゲームは、コード画面の「デバッグ」からデバッグ起動できます。Windows x64 の [NetCoreDbg](https://github.com/Samsung/netcoredbg/releases) を展開し、`netcoredbg.exe` の絶対パスを環境変数 `AIGE_NETCOREDBG` に設定した状態で Studio を起動します。

1. C# ファイルの対象行にカーソルを置き、「ブレークポイント」を押します。同じ行で押すと解除します。
2. 「デバッグ」を押します。Studio が保存と .NET SDK のビルドを行い、NetCoreDbg からゲームを起動します。
3. 停止したら、ウォッチ式に `Score.Points` などを入力し、「評価」を押します。「続行」で再開し、「終了」で Studio が起動したデバッグ実行を止めます。

ブレークポイントは Studio を開いている間、ゲームとファイルごとに保持されます。現在の対応範囲は Windows の C# ソース行、停止したスレッドの先頭フレーム、手動評価と続行です。

## Visual Studio と VS Code から起動する

- Visual Studio では生成された `.slnx` を開き、対象ゲームをスタートアップ プロジェクトに設定します。`Debug` と `Any CPU` を選び、起動対象から `ゲーム名 (Windows)` を選んで F5 を押します。既存の `launchSettings.json` がある場合は、そのプロファイル名を選びます。
- VS Code では生成されたゲームのフォルダーを開き、C# Dev Kit を使います。「実行とデバッグ」の一覧からゲーム名を選び、F5 を押します。生成設定はワークスペース相対の `.csproj` を参照します。[C# Dev Kit のデバッグ設定](https://code.visualstudio.com/docs/csharp/debugger-settings)

テンプレート作成と SDK 更新では、`Properties/launchSettings.json` がない場合に Windows 用プロファイルを作ります。既存の起動プロファイルと IDE 側の設定はそのまま利用できます。

## 取得ゲームでの再現

[取得ゲームの作成手順](../TopDownの取得アイテム/TopDownの取得アイテム.md) で生成した `TopDown Pickup` の親にある `Games` ディレクトリを指定します。取得処理の `Pickup.Collected=true;` で停止し、`Score.Points` が 10、続行後の停止で 35 になることを確認します。

```powershell
$env:AIGE_NETCOREDBG = 'G:\Tools\netcoredbg\netcoredbg.exe'
$env:CGE_GRAPHICS_ADAPTER = 'hardware'
$env:CGE_AUTOMATION_FRAMES = '55'
$env:CGE_AUTOMATION_INPUT = 'VK_0D@2-3;MouseLeft@4-45'
$env:CGE_AUTOMATION_CURSOR = '0.27,0.54'
dotnet run --project tests/StudioDesktopProbe -- --topdown-debug-ui --games '<生成された Games フォルダー>'
```

## 確認結果

Windows の Studio を Uno のヘッドレスホストで起動し、コード画面で `this.` の直後に `Count` が補完候補に出ることを確認しました。同じ画面で未保存の参照を `this.MissingMember` に変え、「検査」を押すと、そのメンバーが見つからない診断が一覧に出ました。検査後もディスク上には元のソースが残っていました。リポジトリ直下で `dotnet run --project tests/StudioDesktopProbe -- --language-ui` を実行して再現できます。[コード画面の操作ログ](../../../.artifacts/verification/studio-csharp-ui-20261129-133201/language-utf8.log)・[試験コード](../../../tests/StudioDesktopProbe/Program.cs)

NetCoreDbg 3.2.0-1092 と Windows · D3D12 で、Studio がビルドした実ゲームを起動しました。取得処理の対象行がコード画面で選択され、ウォッチ式は一つ目の取得で 10、続行後の二つ目で 35 を返しました。コード画面で取得点を各 1 点増やして保存し、再度デバッグすると 11 と 37 になりました。試験後に元の C# ソースへ戻しました。編集を試すには、生成した検証用プロジェクトに対して上の試験コマンドに `--edit-score` を付けます。

新規作成時のランチ設定、SDK 更新での欠落復元、およびカスタムプロファイルの保持は自動テストで確認しました。生成した FirstPerson は `dotnet run --launch-profile "FirstPerson IDE Game (Windows)"` で起動し、RTX 4060 Ti で30フレームを描画しました。W 入力で移動し、D3D12 デバッグ層のエラーは0件でした。[プロファイルのテスト](../../../.artifacts/verification/ide-launch-profile-20261129-094340/tests.log)・[ゲームの実行結果](../../../.artifacts/verification/ide-launch-profile-20261129-094340/windows-report.json)

Visual Studio 18.12 で、生成された FirstPerson のソリューションを `Debug | Any CPU` でビルドし、別インスタンスでデバッグ開始コマンド `Debug.Start` を実行しました。Visual Studio のデバッグ対象にゲームの実行ファイルが登録され、RTX 4060 Ti で30フレームを描画し、D3D12 デバッグ層のエラーは0件でした。複製した Windows 起動プロファイルに非表示実行と計測用の環境変数を設定して検証しました。[IDE ビルド](../../../.artifacts/verification/visual-studio-launch-verify/vs-build-detail.log)・[デバッグ起動結果](../../../.artifacts/verification/visual-studio-launch-verify/result.json)・[描画画像](../../../.artifacts/verification/visual-studio-launch-verify/vs-frame.png)

VS Code 1.148.0 と C# Dev Kit 3.40.215 で、生成された `.vscode/launch.json` の FirstPerson を選んでデバッグ開始を実行しました。C# Dev Kit がプロジェクトを読み込んだ後、VS Code の `workbench.action.debug.start` を呼び出し、`coreclr` アダプターの起動応答、ゲームの実行ファイル、セッション終了を記録しました。RTX 4060 Ti で30フレームを描画し、D3D12 デバッグ層のエラーは0件でした。生成した `.vscode/launch.json` は保存元と一致し、Windows 起動プロファイルの複製に非表示実行と計測の環境変数だけを追加しました。[デバッグアダプターの記録](../../../.artifacts/verification/vs-code-launch-verify/extension.log)・[実行結果](../../../.artifacts/verification/vs-code-launch-verify/result.json)・[描画画像](../../../.artifacts/verification/vs-code-launch-verify/game-frame.png)

SDK dev.208 の TopDown Pickup では、取得処理のブレークポイント中に Studio の「終了」を押し、ゲームが記録した PID の終了と「続行」「評価」「終了」ボタンの無効化を確認しました。再現するには PID 出力を含む現在の取得ゲームの試験用ソースを使い、`CGE_AUTOMATION_REPORT` を指定して `--topdown-debug-ui` に `--stop-at-breakpoint` を加えます。[終了試験](../../../.artifacts/verification/studio-debug-stop-20261129-095211/pid-probe.log)

同じ SDK で `Score.Points` の評価が返らなかった試験は、Studio の操作が可能になり、入力欄に式を反映させてから評価を押すように更新しました。NetCoreDbg への直接評価で10が返り、Studio からの再試験でも取得ごとに 10 と 35 を表示しました。`--edit-score` で得点式を変更して保存・再ビルドすると 11 と 37 を表示し、試験終了時に得点式を復元しました。どちらも D3D12 デバッグ層のエラーは0件でした。[直接評価](../../../.artifacts/verification/studio-debug-stop-20261129-095211/dap-watch.log)・[Studio の再試験](../../../.artifacts/verification/studio-debug-stop-20261129-095211/watch-ui-probe.log)・[編集後の再試験](../../../.artifacts/verification/studio-debug-stop-20261129-095211/watch-edit-probe.log)

- [元の取得点で停止・ウォッチした記録](../../../.artifacts/verification/studio-debugger/selection.log)
- [編集と再ビルド後の記録](../../../.artifacts/verification/studio-debugger/edited.log)

- [Studio のデバッグ操作](../../../Studio.Desktop/StudioPage.Debugger.cs)
- [デバッガーへの接続](../../../Studio.Desktop/StudioPage.DebugAdapter.cs)
- [取得処理の停止とウォッチの操作試験](../../../tests/StudioDesktopProbe/TopDownDebuggerProbe.cs)

## FirstPerson のチェックポイントで編集後に再停止する

[FirstPersonの再ビルドと再停止](../FirstPersonの再ビルドと再停止/FirstPersonの再ビルドと再停止.md)
