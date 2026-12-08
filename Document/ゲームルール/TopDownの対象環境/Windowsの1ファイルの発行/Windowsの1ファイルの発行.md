# Windows の1ファイルの発行

Windows 向けのゲームを発行すると、実行に要るものをすべて入れた exe 1つができます。遊ぶ PC に .NET を入れておく必要はありません。

## 使い方

```powershell
dotnet publish <ゲーム>.csproj -p:Platform=x64 -o <発行先>
```

発行先には `<ゲームのアセンブリ名>.exe` だけができます。この exe を別の場所に写しても、そのまま起動できます。

今までの形（DLL とデータのフォルダーを並べる形）で発行したいときは、`-p:CgeSingleFilePublish=false` を付けます。

## 仕様

- 対象は Windows 向けの `dotnet publish` だけです。ふだんのビルド（`dotnet build`）、Android、ブラウザーは変わりません。
- exe に入るもの: .NET の実行環境、エンジンとゲームのアセンブリ、発行するデータのすべて（`Assets`・`Content`（モデル）・`Fonts`・`Shaders`）。
- ゲームのデバッグ用の情報は exe の中に埋め込みます。エンジンの `.pdb` は発行先に写しません。
- 初めて起動したとき、exe の中のデータを一時フォルダーへ展開してから読みます。そのため、初回の起動は2回目以降より遅くなります。エンジンはデータを `AppContext.BaseDirectory` を起点に読み、1ファイルの exe ではこれが展開先を指します。
- 設定はゲームのビルド規約（`build/CSharpGameEngine.Game.props`）にあり、`CgeSingleFilePublish` が `true` のとき `PublishSingleFile`・`SelfContained`・`IncludeAllContentForSelfExtract`・`IncludeNativeLibrariesForSelfExtract` を有効にします。

## 実装した内容

- [ゲームのビルド規約](../../../../build/CSharpGameEngine.Game.props): Windows の発行で `CgeSingleFilePublish` を既定で有効にし、1ファイルの設定をまとめた。
- [モデルの発行](../../../../build/CSharpGameEngine.ModelContent.targets)・[シェーダーの発行](../../../../build/CSharpGameEngine.ShaderGraph.targets): 発行するファイルの一覧へ足すタイミングを、`ComputeFilesToPublish` の前後から `ComputeResolvedFilesToPublishList` の直後に移した。1ファイルにまとめる処理（`GenerateSingleFileBundle`）は `ComputeFilesToPublish` の依存の中で動くので、前後で足すとモデルとシェーダーが exe の外に残っていた。

## 確認結果（2026-12-08）

- リポジトリの TopDown を発行すると、出力は `CgeTopDown.exe`（約 193 MB）だけになった。その exe だけを置いた別のフォルダーで、WARP の自動実行（12 コマ）が D3D12 の誤り 0 で動いた。
- Debug の設定で1ファイルに発行した exe の画像は、今までのビルド（`dotnet CgeTopDown.dll`）の画像とハッシュが一致した（データの入れ損ねが無い）。Release の設定の画像は、見た目は同じで、ハッシュだけが Debug と違う（最適化による細かな値の差。1ファイルにしたこととは関係しない）。
- `-p:CgeSingleFilePublish=false` の発行は、今までどおり DLL とデータのフォルダー（`Content`・`Shaders` を含む）が並ぶ形になった。
- ふだんのビルドの出力は、今までどおり実行環境を持たず、`.pdb` と実行の設定ファイルが別のまま。
- ブラウザー向けの発行と、ブラウザーでの動作確認（Edge、画面なし）は今までどおり通った。
- SDK `0.1.0-dev.240` のパッケージから MCP で作った TopDown のゲームも、発行すると exe 1つになり、その exe だけで動いた。

## 未確認

- Studio には Windows 向けに発行する操作がまだ無い（発行はコマンドラインから行う）。
- Release の設定での画像の照合の基準は、まだ持っていない。
