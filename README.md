# AIGameEngine

C# とシーン JSON をゲームのソースとして扱うエンジンです。Uno Platform のデスクトップエディターは Windows・macOS・Linux（X11）を対象とし、ゲーム作成、シーンと C# の編集、AI チャットを共通化しています。ゲームのビルドホストは Windows、実行先は Windows x64、Android ネイティブ、WebGPU 対応ブラウザーです。D3D12 の 3D 編集と MCP の画像付きプレイテストは Windows x64 で行います。ECS はゲームをコンパイルするときに Roslyn がアーキタイプ、ストレージ、システムの実行コードを生成します。

## ビルドと起動

Visual Studio では `AIGameEngine.slnx` を開き、起動対象「AIGameEngine Studio」を選んで `F5` を押します。プロジェクト単位で起動する場合は、`Studio.Desktop` をスタートアッププロジェクトに指定します。

VS Code ではこのリポジトリのフォルダーを開き、実行構成「AIGameEngine Studio」を選んで `F5` を押します。Microsoft の C# 拡張機能がデバッガーを提供します。「ターミナル」→「タスクの実行」→「Studio を起動」からも実行できます。どちらも .NET 10 SDK でエディタープロジェクトを増分ビルドします。

Windows 版 TopDown をデバッグする場合は、Visual Studio で [TopDown.slnx](Templates/TopDown/TopDown.slnx) を開き、起動プロファイル「TopDown (Windows)」を選んで `F5` を押します。VS Code ではエンジンのリポジトリを開き、実行構成「TopDown (Windows)」を選びます。どちらもエンジンのソースと TopDown をデバッグ構成でビルドします。素材は隣の `AIGameEngine/Templates/TopDown/Assets` から読み込みます。別の場所に置いている場合は、IDE を起動する環境の `AIGE_TEMPLATE_ASSETS` に `TopDown` を含むテンプレート一覧のフォルダーを指定します。

.NET 10 SDK が入った環境で、ソリューションのルートから初回にエディターをビルドします。初回復元には NuGet が必要です。

```sh
dotnet build Studio.Desktop/Studio.Desktop.csproj -c Debug
```

以降はビルド済みエディターを直接起動します。次のコマンドは再コンパイルや復元を行いません。

```sh
Studio.Desktop/bin/Debug/Studio.Desktop.exe
```

### Linux とクラウドで Studio を動かす

画面の無い Linux でも、`tools/StudioCli` で Studio を起動して操作し、画面を画像にできます。Ubuntu では、仮の画面とソフトウェアの描画ドライバーを先に入れます。

```bash
sudo apt-get install -y xvfb mesa-vulkan-drivers libegl1
```

準備、命令の一覧、Linux でできない操作は [Studio の操作コマンド](Document/Studioの操作コマンド/lv1.md) にあります。

### 共通 WebGPU ビューポートの動作確認

Visual Studio では `Studio.Desktop` を起動プロジェクトに指定し、起動プロファイル「Studio · WebGPU ビューポート」を選びます。VS Code の実行とデバッグでも同名の構成を選べます。コマンドラインでは以下を使います。

```sh
dotnet run --project Studio.Desktop/Studio.Desktop.csproj -- --viewport-check
dotnet run --project Studio.Desktop/Studio.Desktop.csproj -p:StudioBrowser=true -f net10.0-browserwasm --launch-profile "Studio · WebAssembly"
```

WebAssembly 構成には .NET SDK の `wasm-tools` ワークロードが必要です。VS Code では「Studio · WebAssembly (Edge)」を選びます。Visual Studio では `StudioBrowser=true` を設定した環境でソリューションを開き、`net10.0-browserwasm` と起動プロファイル「Studio · WebAssembly」を選びます。WebGPU は localhost または HTTPS で利用します。

リポジトリ内の TopDown をブラウザー向けに直接発行する場合は、`Platform=Browser` と素材フォルダーを指定します。この構成では .NET の WebAssembly SDK がゲームとランタイムを発行します。出力の `wwwroot` を localhost または HTTPS で配信します。

```powershell
dotnet publish Templates/TopDown/TopDown.csproj -c Release -p:Platform=Browser "-p:AigeTemplateDirectory=<TopDown の素材フォルダー>" -o .artifacts/topdown-browser
```

ブラウザーでプレイ中の描画性能を確認する場合は、Studio の実行先「ブラウザー · WebGPU AOT」を選びます。コマンドラインからは発行コマンドに `-p:RunAOTCompilation=true` を追加できます。AOT の発行では、実行時に使うコードを事前にコンパイルします。

両方の起動構成が同じ Uno XAML と `WebGpuCanvasElement` を使用します。ビューポートをクリックして、WASD で前後左右、右ドラッグで視点、中ドラッグで平行移動、ホイールで前後、Q / E で下／上、Shift で加速します。「3D ビューポート」を閉じて再度開くと、描画領域へキーボードフォーカスが戻ります。Uno が WebGPU を初期化できない環境では Skia で画面を表示し、3D 描画の利用不可を通知します。Linux では、Vulkan のドライバーが 1 つも無いと Studio が起動の途中で終了するので、上のドライバーが要ります。

デスクトップ版の上段には「ホーム」のタブと、開いているレベルのタブがあります。レベルの画面では、中央にビューポート・タイムライン・コード、下にコンテンツブラウザと出力ログ、右にアウトライナー・詳細・AI の窓が並びます。窓はタブをつかんで動かせ、並びは次に開いたときも残ります。閉じた窓は「ウィンドウ」メニューから戻せます。コンテンツブラウザは `Ctrl+Space` で表示と非表示を切り替えます。ビューポートは選択したシーンの GLB とプリミティブを WebGPU で表示し、取り込み済みのワールドグリッドとシーンの指向性ライト・スカイライトをプレビューに使います。指向性ライトに `LightShadow` があると、シーンのメッシュを使って影を描画します。メッシュをクリックするかアウトライナーで選び、ビューポートの左上の「移動」「回転」「拡縮」を選んで、表示された軸をドラッグします。軸の操作とインスペクターの変更は保存前にも表示されます。空のあるシーンでは、最も明るい指向性ライトが太陽になります。太陽を選んで右下のギズモをドラッグするか、Ctrl+L を押し、Ctrl を押したままマウスを動かすと、太陽の向きと高さが変わります。ビューポートの右上では、カメラの向きと画角、カメラの速さ、ビューモード、表示する物、画面の数（1・2・4）を変えられます。AI チャットとビルドログは、下段の「AI」と「出力ログ」で開きます。Windows 版は、ビルドしたゲームの描画をシーンに出す「ゲームと同じ表示」が標準です。準備ができるまでとビルドに失敗したときは「軽い表示」になります。ビューポートの歯車で表示の種類を選び、目のメニューで間接光・霧・雲・ブルームを 1 つずつ切り替えられます。歯車にある「別ウィンドウで開く」は選択したシーンを Windows の 3D 編集ウィンドウで起動します。

ブラウザー版 Studio は、OPFS に作業ファイルを保存し、C#・JSON の編集、シーンの 3D 表示、インスペクター、ギズモを提供します。既定は .NET 10 です。`StudioDotNetVersion` で対象フレームワークを切り替えられます。`net11.0` でビルドする場合は .NET 11 SDK が選択される開発環境が必要です。

ブラウザー版の「実行」は、開発用サーバーを使わずに、同じ画面の中でゲームを動かします。先に Windows で `dotnet Studio.Desktop/bin/Debug/Studio.Desktop.dll --game-harness browser-kit ゲーム名` を実行し、そのゲームのフォルダーを「フォルダーを取り込む」で入れます。[できる変更と待ち時間](Document/エディタ/ブラウザー版/lv2.md)を参照してください。

ブラウザー版の「AI チャット」は、選択中のファイルと指示を配信元の AI エンドポイントに送ります。ローカルで使う場合は、配信プロセスに `OPENAI_API_KEY` と Structured Outputs 対応モデルを示す `AIGE_STUDIO_AI_MODEL` を設定し、ブラウザー版の発行済み `wwwroot` を指定して起動します。キーは配信プロセスが保持します。

```powershell
dotnet run --project Studio.Desktop/Studio.Desktop.csproj -- --serve-studio <wwwroot のパス>
```

`http://127.0.0.1:5128` で Studio を開きます。AI の提案は元のファイルと照合して差分を表示します。ブラウザー版とデスクトップ版のシーン差分では、Entity ID を照合し、同じノードの名前や親ノードの変更を要約に表示します。「作業中の内容に反映」で編集し、「保存」で OPFS に書き込みます。同じシーンの 3D プレビューを開いたことがある場合は、提案を反映するとプレビューも更新されます。ファイル画面から 3D ビューポートに切り替えると、更新したシーンを確認できます。ブラウザー版の AI は一度に開いている 1 ファイルを扱い、上限は UTF-8 で 256 KiB です。

ブラウザー版では「フォルダーを取り込む」でプロジェクトのソース、素材、設定を OPFS にコピーできます。プロジェクト内のファイルを開き、編集内容を保存してから「ZIP を保存」を押すと、そのプロジェクトを書き出します。ZIP はストリームで直接ファイルに書き込み、保存先の選択に対応したブラウザーが必要です。ビルド出力、Git 履歴、マシン固有の素材参照は ZIP から除外します。ブラウザー版の「実行」に使う束は ZIP に入れます。

エンジンに付いているデモは、「ホーム」の「サンプルプロジェクト」から開き、「実行」を押すと Windows で動きます。今あるのは、同じ形をまとめて描く機能と文字の入力のデモ（`tests/InstancingProbe`）です。箱と人形はゲームのコードが作るので、編集中の 3D 画面には床だけが出ます。`Probe` の `Crowd` に 65535 までの数を入れて実行すると、その数の小さな箱が波のように動きます。デモは写しを作らずに元の場所を開くため、保存した変更はエンジンの試験にも反映されます。`tests` の下のゲームのプロジェクトに `{ "template": "Demo", "title": "一覧に出す名前" }` と書いた `game.json` を置くと、一覧に増えます。フォルダーと `.csproj` は同じ名前にし、最初に開くレベルは `Scenes/Lvl_` で始まる名前にします。

デスクトップ版の「ホーム」で「ZIP からゲームを取り込む」を押し、信頼できるプロジェクト ZIP のパスを指定すると、設定中のゲームフォルダーに展開します。ZIP 内の `.csproj` の名前でゲームが追加されます。同名のゲームがある場合は別のゲームフォルダーを指定して Studio を起動してください。素材ライブラリを設定済みの場合は同じテンプレートの素材を再接続します。SDK の荷物を使う形で作ったゲームは、「ツール」メニューの「エンジンのソースを使う形にする」を押してから、実行先を選んでビルドします。

同じ相対パスにプロジェクトとテンプレートの両方のモデルがある場合は、プロジェクトのモデルを優先します。プロジェクト側に `.meta` がなければテンプレート側のメタデータを使い、シーンで使うアセット ID を引き継ぎます。

作ったゲームは、このエンジンのソースを直接読んで組み立てます。エンジンの場所はゲームの `.aige.local.props` に記録します。エンジンを直すと、すべてのゲームの次の組み立てに反映されます。組み立ての前に、次のコマンドで Studio を用意します。

```powershell
dotnet build Studio.Desktop/Studio.Desktop.csproj -c Debug
```

「ホーム」の「新規プロジェクト」で、一人称、三人称、見下ろし、乗り物からテンプレートを選び、ゲーム名を入力して「作成」を押します。ゲームは既定で `Games` 以下に生成されます。エディターの起動引数 `--games <フォルダー>` で変更できます。ビューポートの歯車にある「別ウィンドウで開く」は選択したシーンを別の Studio で開き、Windows の描画ホストを使う「ゲームと同じ表示」で編集できます。

作成したゲーム自体をデバッグするときは、Visual Studio でゲーム名の `.slnx` を開くか、VS Code でゲームのフォルダーを開きます。VS Code のゲーム用構成は C# Dev Kit を使います。ゲーム名を選んで `F5` を押すと、そのゲームが起動対象になります。

アウトライナーで選択した行は短いアニメーションの後も輪郭が残ります。操作受付、選択、保存成功、失敗に別々の音を使います。「表示」メニューの「動き」と「操作音」で個別に切り替えられます。Linux の効果音は `paplay` または `aplay` を使用します。

右下の「詳細」では、選択したオブジェクトの下に `Transform` などのコンポーネントが並びます。値の名前、順序、種類、既定値はゲームの C# から作ります。まだビルドしていないゲームでは、シーンに書かれた値だけが出ます。既定値と違う値は名前が明るくなり、横のボタンで既定値に戻せます。画面は既定値と同じ値を場面に書きません。書いておきたいときは、その欄を選ぶと出る「場面に書く」ボタンを押します。数値は計算式でも入力でき、左右へのドラッグでも変えられます。保存する値は丸めず、固定小数点の精度を保ちます。「保存」か `Ctrl+S` でシーンに反映します。

アウトライナーの下のボタンで、コードや JSON を書かずに場面を作れます。「新しい場面」は空の場面を `Scenes` に作ります。「追加」は選んでいる物の下に空の物を足し、「複製」は子ごと複製し、「削除」は子ごと取り除きます。「部品を追加」は、ゲームと有効なプラグインの部品を名前で絞り込んで選びます（部品の一覧は、ゲームを一度ビルドすると出ます）。「部品を外す」は選んだ部品を取り除きます。`説明`、`Text`、改行を含む値は、何行も書ける欄になります。値が一覧の部品には、要素を「追加」「削除」するボタンが付きます。「起動順」はゲームの開始時に読み込む順を指定します。

「素材」は、`Assets` の JSON（演出、動きの表、状態の木など）を欄とボタンだけで作ります。今ある素材を選ぶか、場所を入力して「組で作る」を押します。各段の「足す」で名前と種類（文字、数、真偽、組、一覧）を選んで項目を増やし、「消す」で取り除き、「保存」で書き込みます。時間軸や図で見ながら作る画面はまだありません。

ゲームに画面ファイル（`.cgeui`）があると、「コード・グラフ」に「画面の見た目」が出ます（Windows 版）。見た目ファイル（`.cgeuitheme`）の色、傾き、位置、多角形の点、動きを、絵を見ながら欄で直せます。変わるのは直した値の字だけです。絵に出る値は、ゲームの値の代わりの仮の物です。使い方は[段階 9](Document/ゲーム画面のUI/実装と段階/lv2.md)にあります。

キーボードでは、アウトライナーで `F2` を押すと名前を変え、`Tab` で詳細へ移ります。詳細の中は矢印で動き、`Enter` か `F2` で入力を始め、`Esc` でアウトライナーへ戻ります。`F6` で区画を移り、`F1` で操作・ファイル・物を探します。文字の大きさはメニューか `Ctrl` と `+`・`-`・`0` で 80〜200% に変えられます。

`Locomotion` はアニメーション割り当て表で編集します。待機、歩きと走りの8方向、ジャンプ、落下、着地の20欄が並び、シーンに書かれていない欄も表示します。各欄の候補は、同じ Entity の `SkeletalMesh` が取り込んだ骨格なら同じ元ファイルの、その骨格を動かすクリップです。設定済みのクリップファイルと同じフォルダーにある GLB も候補に出します。方向別の欄を空にすると、その歩き・走りの「前」のクリップを使います。必須の欄が空なら「（必須）」と表示します。`ParticleBurst` は項目ごとに日本語の名前と単位で編集します。シーンに書かれていない項目には実行側の既定値を薄く表示し、空欄のままなら書き込みません。個数の上限など範囲外の値は保存せず、理由を表示します。「別の値」は乱数シードを変えます。カード上部の「動きのプレビュー」は、粒子を横または上から描き、時刻のスライダーと「再生」で動きを確かめられます。欄を変えるとすぐ描き直します。放出方向・速さ・移動・大きさ・寿命の計算は `src/Runtime.Core/Windows/ParticleSimulation.cs` にまとめてあり、ゲームのシステムと Studio のプレビューが同じ固定小数点の計算を使います。プレビューは毎秒 60 回の固定ティックと既定の精度（128 ビット）で計算するため、ゲームで固定ティック数や精度を変えた場合は細かな値が異なることがあります。どちらも変えた項目だけをシーンに書き込みます。項目名と既定値は実行側の部品の写しで、`AuthoringTests` がソースと照合します。

TopDown を開くと最初に `Lvl_TopDown.json` を選択します。「追加」の「床を追加」で箱形の床を置き、選択された床のインスペクターで「ボックス Collider を追加」を押します。位置と大きさは Transform で編集し、「保存」でシーンに反映します。

### アセットをレベルに配置する

コンテンツブラウザの「インポート」で `.blend`、FBX、GLB、glTF のファイルを選びます。ファイルをコンテンツブラウザへドロップしても取り込めます。Fab でダウンロードした素材も、取得したファイルの形式をそのまま指定します。`.blend` と FBX には Blender が必要です。PATH の `blender` または `AIGE_BLENDER` で指定した実行ファイルを使います。

「取り込んだアセット」の中に元ファイルごとのフォルダーができ、含まれるメッシュ、スキン、アニメーション、マテリアル、画像などが並びます。選んだ子項目の ID と元ファイルを確認でき、対応するメッシュや画像は「プレビュー」で表示できます。メッシュをビューポートの地表にドラッグするか、「原点に配置」を押し、シーンを保存します。ゲーム内の配置は既存の ECS Transform とメッシュコンポーネントで管理します。

`.blend` のフォルダーには、形状の有無を問わず元ファイルのオブジェクトを1件ずつ表示します。編集可能なオブジェクトを選び「Blender で編集」を押すと、元のファイルを開いてそのオブジェクトだけを選択します。Blender は開いたままで構いません。元のパスに保存するたびに Studio が再取り込みします。編集したオブジェクトの Studio ID は Blender のカスタムプロパティとして一緒に保存され、名前を変えても配置済みの参照を引き継ぎます。表示形状のあるオブジェクトは個別に配置できます。静的メッシュはオブジェクトのローカル形状を取り出し、レベル上の位置は Studio で指定します。カメラ・ライト・エンプティは一覧から元データを編集できます。外部ライブラリからリンクされたオブジェクトや、元ファイルのビュー層から選択できないオブジェクトには、一覧で編集できない理由を表示します。

同じ元ファイルから取り込んだマテリアルを選び、シーンの Entity に適用すると、そのメッシュの素材を設定した GLB が作られます。アニメーションは同じ元ファイルの対応する骨格へ割り当てられます。設定済みの Locomotion がある場合は待機クリップを更新し、ない場合は選んだクリップを再生する設定を追加します。別の骨格への再割り当ては対象外です。

コンテンツブラウザのオブジェクトを配置したあと、レベルで該当する Entity を選ぶと、インスペクターの「Blender で元オブジェクトを編集」からも元ファイルを開けます。

Geometry Nodes では結線、入力値、モディファイアのパラメーターを確認できます。出力へ直接つないだ、各軸2頂点の Cube には「生成寸法を変更」があり、R・U・F の寸法を指定してプレビューまたは配置できます。配置後のシーンにはローカル寸法を持つボックスが保存されます。それ以外のグラフは評価済みメッシュを使用します。手続き型マテリアルは元のノードと結線を表示し、描画には Blender が glTF PBR に変換できた部分を使用します。

開いているゲームの元ファイルは、Studio から開いたかどうかに関係なく監視します。保存を検知すると、書き込みが落ち着いてから再取り込みします。続けて保存した場合は最後の内容を1回だけ取り込み、取り込み中に保存した場合は終了後にもう1回取り込みます。ゲームを開いたときは、Studio を閉じていた間に保存された元ファイルも取り込み直します。コンテンツブラウザの元ファイル名の横に「読み取り中」「最新」「失敗」を表示します。失敗した場合は前回の取り込み結果を使い続けます。フォルダーを監視できない場所（存在しないフォルダーなど）では「自動反映なし」と表示し、Blender を閉じたときに内容が変わっていれば取り込みます。glTF の外部 `.bin` や画像だけを変えた場合は検知しないため、「元ファイルから再取り込み」を使ってください。

「元ファイルから再取り込み」は、そのファイルの子メッシュを更新します。一意の名前を維持した子メッシュは既存の参照パスとアセット ID を再利用します。削除・改名された子メッシュの配置は、以前の GLB を参照し続けます。適用済みマテリアルの GLB も保存時点の内容を保持します。

再取り込みの後、シーンが参照するメッシュやクリップが新しい取り込み結果にない場合は、元ファイル名の横に「確認待ち」と件数を表示します。シーンは自動では書き換えません。元ファイルのフォルダーを開くと右に出る確認欄で、参照ごとに置き換え先を選んで適用します。名前を変えたなどで新しく現れた候補が1つだけなら、それを最初から選んでおきます。スケルタルメッシュとアニメーションの参照にはスキンのあるメッシュだけを候補に出し、クリップ名は引き継ぎます。「変更しない」を選ぶと以前の GLB を使い続け、その参照は Studio を開いている間は再表示しません。適用時は開いているシーンの編集内容を保存してから、各シーンを読み直して書き換えます。検出後に同じ値が別の編集で変わっていた場合は書き換えません。クリップの候補は名前で選ぶため、そのクリップが対象の骨格を動かすかは確かめません。glTF の外部ファイルは元ファイルと同じフォルダー以下に置いてください。

### 場面の中に場面を置く

場面とプレハブは同じ物です。`Scenes` の JSON に `"scene":"名前空間.場面の名前"` を書くと、ほかの場面をその場所に置けます。置いた物ごとに、値を変えたり、中の物を外したりできます。元の場面を直すと、置いた所すべてに効きます。書き方は[場面の入れ子](Document/場面の入れ子/lv1.md)を見てください。

### Android ネイティブとブラウザー

ゲームを作成して素材を接続し、Studio のビルド対象を選びます。Android は .NET for Android ワークロード、Android SDK、JDK が必要です。GLSurfaceView と OpenGL ES 3 で描画します。TopDown では地面をタップして移動します。一人称・三人称の操作では左側のドラッグで移動し、右側のドラッグで見回します。ブラウザー版は .NET WebAssembly で ECS を実行し、WebGPU と WGSL でフレームを描画します。TopDown では地面を左クリックし、見回しを使うゲームでは右クリックでマウスを捕捉します。

Android の内部描画解像度は、描画間隔に応じて縦横50%から100%の範囲で調整します。画面上の表示範囲とタップ操作には端末のビューポート寸法を使います。

Android と WebGPU のゲームでは、平行光の仮想シャドウマップに同じページ計画を使います。画面中央付近で実際にメッシュに当たった点を調べ、影の 1 テクセルが描画先の画素より粗いときには、その周辺に高密度のページを割り当てます。人物などの遮蔽物が動くと、移動前と移動後の両方で影のページを無効にします。細かいページを描き直す間は、現在の姿勢に対応する外側のページかステージ全体の影を表示します。Android では内部解像度が変わると、この密度を計算し直します。

Windows の Studio で「実行」を押すと、編集中の内容を保存してから選択した対象で起動します。Android では USB デバッグで接続済みの端末または起動済みのエミュレーターにインストールして起動します。ブラウザーでは発行済みファイルを一時的にループバックアドレスで配信し、既定のブラウザーで開きます。Studio を閉じるとローカル配信も終了します。「ビルド」は成果物を作成します。

ビルド対象で「Android · AOT」または「ブラウザー · WebGPU AOT」を選ぶと、ビルドと実行に Release AOT を使います。従来のビルドは各対象の「通常」から選べます。ブラウザーの AOT 発行には `wasm-tools` ワークロードが必要です。

Android のビルドでは、プロジェクト名から生成する既定のアセンブリ名の空白や非 ASCII 文字をアンダースコアに置き換えます。Windows で Android 版をビルドするときは、ゲームのフォルダーとプロジェクトの名前を英数字にします。日本語の名前があると、`APT2265` のエラーで止まります。`Assets` の中のファイルは、日本語の名前でも作れます。Android の仕組みで直接読む素材は、`Assets` ではなく `Platforms/Android/Assets` に置きます。

生成したゲームのディレクトリで次を実行できます。

```powershell
dotnet build -c Debug -p:Platform=Android
dotnet publish -c Debug -p:Platform=Browser
```

ブラウザー版と Android 版は Linux でもビルドできます。Windows 版のゲームのビルドには Windows が必要です。Linux で日本語の名前のゲームを Android 向けにビルドするときは、文字の設定を UTF-8 にします（例: `LC_ALL=C.UTF-8`）。UTF-8 でないと、`ManifestMerger` のエラーで止まります。

AOT でビルドする場合は次を実行します。ブラウザー版には .NET SDK の `wasm-tools` ワークロードが必要です。

```powershell
dotnet build -c Release -p:Platform=Android -p:RunAOTCompilation=true -p:AndroidEnableProfiledAot=false
dotnet publish -c Release -p:Platform=Browser -p:RunAOTCompilation=true
```

メモリ不足でブラウザー版の AOT 最適化が中断する場合は、並列度を抑え、ビットコードの最適化を `-O1` に指定して発行できます。

```powershell
dotnet publish -c Release -p:Platform=Browser -p:RunAOTCompilation=true -m:1 -p:BuildInParallel=false -p:DisableParallelAot=true -p:DisableParallelEmccCompile=true -p:WasmBitcodeCompileOptimizationFlag=-O1
```

Android の署名済み APK は通常ビルドでは `bin/Android/Debug`、AOT では `bin/Android/Release` 以下に生成されます。ブラウザー版は発行先の `wwwroot` 全体を HTTPS または localhost で配信します。両経路は論理座標からのカメラ相対変換、メッシュ、基本色、対数深度と対数 HDR カラーに対応します。スケルタルメッシュはバインドポーズで表示します。D3D12 固有の照明・影・ポストエフェクトの移植は未完了です。

固定シミュレーションの既定値は 60 Hz です。ゲームの `.csproj` の `PropertyGroup` に `<CgeSimulationTickRate>120</CgeSimulationTickRate>` を追加するか、ビルド時に `-p:CgeSimulationTickRate=120` を渡すと 120 Hz になります。ゲームと物理キャッシュのベイクは同じ設定を使います。周期を変更したら、対応するビルドで物理キャッシュをベイクし直してください。

剛体物理は `<CgePhysicsSubsteps>4</CgePhysicsSubsteps>` を指定すると、各固定ティックを4分割して解きます。指定できる値は 1、2、4、8、16、32、64 で、既定は 1 です。ECS の更新周期と物理イベントのティック番号は固定ティックのままです。分割数を変更した場合も、対応する設定で物理キャッシュを作り直します。

ゲームの計算に使うスレッドの数は、`<CgeWorkerThreads>Auto</CgeWorkerThreads>` で決めます。`Auto`（既定）は物理コアと同じ数を上限にし、処理ごとに何本に分けるかを自動で選びます。`1` にすると 1 本だけで動きます。1～1024 の数も指定できます。どの値でも計算の結果は同じです。環境変数 `CGE_WORKER_THREADS` があれば、起動時にそちらを使います。システムが 1 本で動く理由は、診断 SYSGEN046（情報）に出ます。

参照座標枠を登録したあと、`Host.Physics.ConfigureFrameSubsteps(frame, 4)` でその枠を追加の物理領域として進められます。別の枠は異なる分割数を選べます。剛体へのコマンドは `Host.Physics.Commands(frame)` から送り、結果は `Host.GetPhysicsWorld(frame)` で読み取ります。各領域は同じ ECS ティックの終端で書き戻され、衝突は領域内で解決します。物理キャッシュは選択中の領域を記録し、その座標枠と分割数を照合します。

固定された剛体座標枠の間で同じティックの状態を比較するときは、読み取った `PhysicsBodyState` を `TryExpressInFrame` で変換します。位置、姿勢、線速度・角速度、繰り越し中の力積を固定小数点のまま変換します。`Host.TryTransferRigidBody(entity, destination, out error)` は、ティックの合間に動的またはキネマティック剛体を同期済みの別領域へ移します。現在状態とリセット時の初期状態を変換し、ECS の座標枠も更新します。親子関係、接触中の拘束、予約済みコマンド、物理キャッシュ再生がある場合は、先にそれらの状態を解消する必要があります。重力を受ける剛体は両領域の上方向が一致する必要があります。

Android とブラウザーには `Assets` 配下の WAV 効果音と、画面用のファイル（`.cgeui`、`.cgeuitheme`、`.cgefont`、png、jpg）を同梱します。`Assets/Editor` は入れません。3D の素材に使う png と jpg も入るので、大きな絵を置くと、配るファイルも大きくなります。同じパスのファイルがプロジェクトにもある場合はプロジェクト側を使います。ブラウザーでは、ゲーム画面をクリックするかキーを押すと音声再生が有効になります。

Android とブラウザーのゲーム描画にも、TopDown の素材に保存されたワールドグリッドの間隔・線幅・色を使います。カメラの論理座標をセル内に縮めてから描画へ渡すため、視点を移動してもグリッドはワールドに固定されます。

両ターゲットはシーンの指向性ライトとスカイライトを使います。ライトの向きはシーン座標で解決するため、カメラを回してもステージ上で光が当たる向きは変わりません。

SDK の荷物を使う形で作った Windows のゲームは、Studio で開いて「ツール」メニューの「エンジンのソースを使う形にする」を押します。Android とブラウザーの構成も追加します。

素材の参照元は `--assets <フォルダー>` または環境変数 `AIGE_TEMPLATE_ASSETS` で指定します。設定ファイル Games/.asset-library にも素材の場所を記録できます。各テンプレートの `Assets` にある素材は元の場所から読み込み、モデル・シェーダー等のビルド出力は生成したゲーム側に置きます。別の PC では「素材」で参照先を選び直してください。出典は各テンプレートの `THIRD_PARTY_NOTICES.md` に記載しています。

TopDown の元レベルの衝突素材を用意するには、PythonScriptPlugin と EditorScriptingUtilities を有効にした UE の TopDown プロジェクトを `UnrealEditor-Cmd` で開きます。`AIGE_COLLISION_REPORT` に作業フォルダーの JSON パスを設定し、`-run=pythonscript` と `-script=<このリポジトリの tools/UnrealExport/export_topdown_collision.py の絶対パス>` で読み取ります。次に、その環境変数を解除してリポジトリのルートから実行します。

```text
python tools/UnrealExport/export_topdown_collision.py <衝突 JSON> Templates/TopDown <描画素材を接続している TopDown テンプレートフォルダー>
```

変換した素材は `Templates/TopDown/Assets` に保存されます。Studio の「作成」は衝突素材を新しいゲームにコピーし、`Lvl_TopDown` の該当コンポーネントに設定します。素材をまだ用意していない環境では既定の描画メッシュから衝突を生成します。

## AI でゲームを編集する

リポジトリ内の [ゲーム開発専用スキル](.agents/skills/aige-game-dev/SKILL.md) は、ゲームの企画、C# とシーンの変更、同じ入力での再試遊を扱います。Codex での呼び出し例は「`$aige-game-dev` で TopDown のクリック移動を確認して」です。Claude Code は `CLAUDE.md` が読み込む `AGENTS.md` から同じ手順を参照します。

コマンドから利用するときは `dotnet build Studio.Desktop/Studio.Desktop.csproj` を実行し、`dotnet Studio.Desktop/bin/Debug/Studio.Desktop.dll --game-harness help` で操作一覧を表示します。[変更案と試遊シナリオの書き方](Document/AIによるゲーム開発/開発ハーネス/lv2.md) に実行例があります。

エンジン本体の機能を AI に作らせるときは、`src/Engine/Tools/EngineHarness` を使います。目的と合格条件を機能票に書き、検査を固定してから実装します。わざと壊した実装を検査が見つけられるかも確かめます。使い方は [機能開発ハーネス](Document/機能開発ハーネス/lv1.md) にあります。

C# を開くとコード支援の操作が表示されます。入力中の補完と `Ctrl+Space`、引数ヒント、定義へ移動（`F12`）、使用箇所、リネーム（`F2`）、コード検査、修正候補を利用できます。候補は上下キーと Tab または Enter で選択します。リネームと修正は適用するファイルを表示し、取得時点から内容が変わった場合は変更を中止します。

C# は種類ごとに色分けします。補完の一覧、引数の説明、ポインターを重ねた場所の説明は、コードの上に表示します。「依存関係」をオンにすると、開いているファイルに関係するシステムが読み書きする部品と実行の順番を、ソースの宣言から読んでコードの下に表示します（エンジンに内蔵されたシステムは含みません）。

C# のツールバーで「制御フロー」をオンにすると、カーソル位置の条件と分岐先をコードの下に表示します。`if / else`、`for`、`foreach`、`while`、`do / while`、`switch` 文と式、条件演算子 `?:` に対応しています。入れ子ではカーソルを含む最も内側の分岐を表示します。ノードを選ぶと対応する箇所がコード上で選択されます。Roslyn が現在のテキストを構文解析するため、編集中の内容も保存前に確認できます。

コード支援は同梱の Roslyn ベースの `csharp-ls` を必要時に起動し、選んだゲームだけを解析します。初回はゲームの依存関係を復元します。未保存の入力はメモリ上で解析し、シーンに切り替えたとき、ゲームを閉じたとき、終了時に言語サーバーを解放します。ゲームのコンパイルは「ビルド」やプレイテストから実行します。

エディター内のチャットは、Codex、Claude、OpenAI、Anthropic、LM Studio から接続先を選びます。Codex と OpenAI には Codex CLI、ほかの 3 つには Claude Code が要ります（[接続先ごとの用意](Document/AIによるゲーム開発/AIの利用方法/lv2.md)）。ゲームを開き、右側の入力欄から送信します。送信ごとに現在の保存内容からレビュー用の作業コピーを作り、開いているファイル、シーン、選択中のノードを指示に添えます。AI が作った素材も、確認の画面に出ます。「AI の変更を確認」ではファイル行を選んで差分を表示し、適用するファイルにチェックを入れます。「選択したファイルに適用」で反映し、「却下」または Esc でレビューを閉じます。提案作成後に元ファイルのリビジョンが変わった場合は適用を中止します。選択したシーンに空または重複した Entity ID がある場合も、どのファイルにも書き込む前に適用を中止し、該当シーンのパスを表示します。

> ThirdPerson のキャラクターの WalkSpeed を調べて、現在の値の 1.5 倍にして。ビルド結果も確認して。

外部 MCP クライアントはローカル stdio サーバーへ接続します。プロジェクト単位の `.mcp.json` を読むクライアントでは、このリポジトリを作業ディレクトリとして開いてください。Codex CLI に登録する場合は、ソリューションのルートで次を実行します。

```powershell
codex mcp add aigameengine -- dotnet (Resolve-Path .\Studio.Desktop\bin\Debug\Studio.Desktop.dll).Path --mcp --engine (Get-Location).Path --games (Join-Path (Get-Location) Games)
```

任意の作業ディレクトリから起動するクライアント向けに、この開発機での絶対パスの設定例も示します。

```json
{
  "mcpServers": {
    "aigameengine": {
      "command": "dotnet",
      "args": [
        "G:\\GitHub\\AIGameEngine\\Studio.Desktop\\bin\\Debug\\Studio.Desktop.dll",
        "--mcp",
        "--engine", "G:\\GitHub\\AIGameEngine",
        "--games", "G:\\GitHub\\AIGameEngine\\Games",
        "--assets", "G:\\Assets\\Templates"
      ]
    }
  }
}
```

| 作業 | MCP ツール |
|---|---|
| テンプレートとゲームを探す | `list_templates`、`list_games` |
| ゲームを作成し、ファイルと素材の状態を取得する | `create_game`、`inspect_game`、`bind_assets` |
| シーンの全体像と編集可能ファイルの版をまとめて取得する | `game_context` |
| 複数の変更をまとめて確認し、版を照合して保存する | `review_game_changes`、`apply_game_changes` |
| 入力シナリオを再生し、期待値と実測値を比較する | `play_game_scenario` |
| 時間のかかる処理と、1 本でしか動かない理由を測る | `profile_game` |
| シーンを必要なノードだけ読み、コンポーネントの値を変える | `scene_outline`、`inspect_node`、`set_component_member` |
| C#、シーン JSON、企画書（`企画` フォルダーの Markdown）を編集する | `read_document`、`save_document` |
| 企画書の上位や実装との食い違いを調べる | `trace_game` |
| C# が標準ルールに合うかを調べ、直す案を作る | `lint_game` |
| 整理の前後で動きが同じかを比べる | `start_refactor`、`check_refactor` |
| .NET SDK でコンパイルする | `build_game` |
| 指定フレーム数だけゲームを非表示で実行し、描画画像と実行レポートを取得する | `playtest_game` |

既存ドキュメントの保存には読込時に得た `revision` を渡します。新しい C# ファイルを作成する場合は `new` を指定します。シーンの一部を変更する AI は `scene_outline` から安定 ID とリビジョンを取得し、`set_component_member` に型名・メンバー名・JSON 値を渡せます。競合時は新しい内容を読み、変更を統合してから再保存します。

`playtest_game` はゲーム自身の固定 tick、スクリプト入力、PC の GPU（D3D12）を使います。GPU のない環境では `adapter` に `warp` を指定するとソフト描画になります。指定と違う描画装置で動いた場合は失敗になります。結果の PNG と JSON は、ゲームの `.cge/playtests` 以下に実行ごとに保存されます。コンパイル診断は `build_game` の終了コードと出力から確認できます。

Windows デスクトップ版 Studio の AI チャットで「TopDown をプレイテストして物理精度と接触点を見せて」と依頼すると、実行レポートに `physicsPrecision` が含まれます。最終フレームで選択中の物理参照系、サブステップ数、ゲームが使う座標の保存形式と 1 m 地点の刻みを読み取れます。ボディの位置を1件と、ソルバーが保持する最大8組の非トリガー接触を採取し、参照系内の R・U・F と貫通量を十進文字列で保存します。キャラクターの接地探索のような単発の物理照会は、この接触数に含まれません。`positionMinusFloat32Metres` は元の座標から単精度へ往復した座標を引いた差で、往復できない軸は `null` です。接触のない物理領域では `contactSamples` は空です。個々の接触が使った演算形式とその選択理由は現行のマニフォールドに記録されないため、`contactKernelSelection` は `notRecorded` になります。

## 描画と物理座標

シーンの `Camera` の `Projection` を `Orthographic` にすると、遠近のない絵になります。`OrthographicSize` は画面の縦に入る長さ（メートル）で、横は画面の縦横比を掛けた長さです。Windows、Android、ブラウザーで同じ構図になり、画面を指す光線も平行になります。使えない長さを入れると、最後に使えた投影のまま描き、項目名を知らせます。

`Camera` の `PixelWidth` と `PixelHeight`（例：320×180）を指定すると、その大きさに描き、色を混ぜずに整数倍で拡大します。割り切れない画面では中央に置き、余りを黒くします。`PixelColorLevels` を指定すると、赤・緑・青をそれぞれその段階数にします。画面の文字と UI は、出力の解像度で重ねます。正投影では、描画に渡すカメラの位置だけを 1 点の幅にそろえ、動かない物の形がコマごとに変わらないようにします。ECS と物理の位置は変えません。指定しないゲームの絵は変わりません。

これらを使った横スクロールの見本は `Games/横スクロール見本` にあります。遊び方は [目標のゲーム](Document/AIによるゲーム開発/目標のゲーム/lv2.md)を参照してください。

透視カメラは視点からの距離を対数深度にします。正投影のカメラは、Windows では近平面からの距離、Android とブラウザーではカメラの向きに測った距離を使います。シーンの HDR カラーは RGB 各チャンネルを `log2(1 + 256 × radiance)` で符号化します。黒は 0、アルファと物理距離のバッファーは元の値です。照明の加算、ブルーム、トーンマッピングの入力は線形光に戻し、自動露出は物理輝度の log2 ヒストグラムで計算します。

Windows、Android、WebGPU のシャドウマップは、光源の投影深度 `z` を `log2(1 + z)` で保存します。Windows は深度バイアスを投影深度に適用した後で比較値を対数化し、半影の計算では保存済みの深度を復号します。

基本形状（`PrimitiveMesh`）の色や質感は、同じ Entity に `PrimitiveMaterial` を付けて決めます。色、粗さ、金属らしさ、発光を指定でき、同じ値の材質は共有されます。Studio のシーン表示は、まだこの材質を反映しません。物を完全に隠すときは、`MeshVisibility` の `VisibleToCamera` と `CastsShadow` を両方とも無効にします。片方だけでは、影や間接光が残ります。

ECS の位置と物理演算は固定小数点の論理座標を使います。ゲーム側の型名は `Logical.Vector3` です。既定の Q64.64 は `global using Logical = Logical128;`、`-p:CgeFixedBits=192` は `Logical192` を使います。SDK が数値プロファイルに合わせて別名と参照アセンブリを選びます。ゲームプロジェクトのビルドは `CgeNumericMode=Fixed` と `CgeDepthMapping=Logarithmic` を要求します。

`AIGameEngine.Numerics.Space<T>` は、Right、Up、Forward の論理座標を型 `T` で保持する値型の集合です。閉じた `Space<T>.Position` は `T` ごとに独立した ECS コンポーネントとして登録され、スナップショットにも型引数が記録されます。位置・回転・スケールをまとめて保存する場合は、`Space<T>.Transform` 一つを登録できます。`Engine<T>.TryGetPosition` はその Transform からも位置を読み出します。同じ型ファミリーの Transform と個別の位置・回転・スケールを同一のアーキタイプに登録すると、ビルド時に `SYSGEN045` が出ます。異なる座標精度の間では `Space<T>.ConvertTransform` などの明示変換を使います。変換結果は `Exact`、`Rounded`、`OutOfRange`、`NonFinite` のいずれかで、失敗時は構造体全体が `default` になります。既存のゲーム実行時の姿勢と物理は引き続き `Entities.Transform` と固定小数点プロファイルを使います。

ゲームの `Entities.Transform` を登録した独立シミュレーションでは、`Engine<LogicalScalar>.TryGetPosition` でゲームと同じ固定小数点の位置を取得できます。一つのエンティティに `Entities.Transform` と `Space<LogicalScalar>` の `Position`、`Rotation`、`Scale`、`Transform` のいずれかを併置すると、同じ姿勢に二つの正本ができるため `SYSGEN045` を報告します。

同じゲームの ECS スナップショットは、`Logical64`、`Logical128`、`Logical192` の間で復元できます。生成器がエンジンの `Logical.Vector3` を識別し、他のコンポーネント、保存メンバー、アーキタイプが一致するときに読み込みます。各座標は復元先で最近接偶数丸めし、ベクトルと四元数の長さの二乗は元の固定精度で照合してから再計算します。成功時の `EcsSnapshotRestoreResult.ValuesRounded` で、保留セルを含む保存済み数値が丸められたかを確認できます。保存値や再計算結果が範囲を超えた場合、対象ワールドへの変更を適用する前に失敗を返します。

スナップショットには、世界の区画の Entity に加えて、普通のシーンの Entity、ゲーム中に作った Entity、シーンのまとまりが入ります。別に起動したワールドへ復元でき、コンポーネントの中の `Entity` と `SceneInstance` は、復元後も同じ相手を指します。相手がいなければ無効な値になります。区画に属さない Entity は保存した状態に置き換わるので、起動時のシーンができた後に復元してください。保存する物、版の扱い、注意点は[状態の保存](Document/スケーラビリティ/入出力/lv2.md#状態の保存事実)を参照してください。

シーンの `StaticMeshCollider` に `CollisionMeshPath` を指定すると、描画とは別の GLB または glTF を衝突、ポインターのレイ照会、ナビメッシュ生成に使います。`Assets/` から始まるプロジェクト相対パスを指定し、描画モデルと同じローカル原点、軸、縮尺で作成します。項目が空のシーンと既存のシーンは、同じノードの `StaticMesh.AssetPath` を使います。

球の接触と連続衝突判定では、論理空間の変位から `Space<T>.TryLengthAndDirection<TMath>` で長さと方向を求めます。微小な変位は最大成分を単位にしてから二乗し、方向も同じ単位で計算します。零変位の方向はゼロで、長さが型の範囲を超えると計算は失敗します。

## テストの実行

```powershell
dotnet test tests/Engine.Tests/Engine.Tests.csproj
dotnet test tests/Engine.Tests/Engine.Tests.csproj -p:CgeFixedBits=192
dotnet run --project Studio.Desktop/Probe
dotnet run --project Studio.Desktop/Probe -- --language
dotnet run --project Studio.Desktop/Probe -- --asset-reimport
dotnet run --project Studio.Desktop/Probe -- --asset-references
dotnet run --project Studio.Desktop/Probe -- --component-forms
dotnet run --project Studio.Desktop/Probe -- --studio-ui
dotnet run --project Studio.Desktop/Probe -- --studio-demo
dotnet run --project Studio.Desktop/Probe -- --studio-window
dotnet build tests/InstancingProbe/InstancingProbe.csproj
python -B tests/instancing_smoke.py
python -B tests/mcp_smoke.py --assets G:\Assets\Templates
python -B tests/mcp_smoke.py --assets G:\Assets\Templates --build --play
python -B tests/mcp_watch_smoke.py
```

NVIDIA のドライバーでは、全部の試験を同時に流すと、画像処理の試験の途中で `testhost.exe` が落ちることがあります。出力の最後に `Test Run Aborted` と出たら、残りの試験は動いていません。次の 2 つに分けて流してください。

```powershell
dotnet test tests/Engine.Tests/Engine.Tests.csproj --filter "FullyQualifiedName!~Effects.Tests&FullyQualifiedName!~Kernels.Tests&FullyQualifiedName!~Drawing"
dotnet test tests/Engine.Tests/Engine.Tests.csproj --filter "FullyQualifiedName~Effects.Tests|FullyQualifiedName~Kernels.Tests|FullyQualifiedName~Drawing"
```

`AuthoringTests` は元ファイルの監視を、Blender と同じ一時ファイルからの置き換え保存で確かめます。`--asset-reimport` は Blender を使わずに glTF を書き換え、Studio を閉じていた間の保存と、開いている間の保存が自動で取り込まれることを画面から確かめます。`--asset-references` は配置済みのメッシュの名前を元ファイルで変え、確認待ちの表示、提案どおりの置き換え、「変更しない」の扱いを確かめます。`--component-forms` は割り当て表とパーティクルの欄で値を変え、変えた項目だけが保存されることと、範囲外の値を保存しないことを確かめます。プレビューの点が共通の計算と同じ時刻・並び順で描かれることも確かめます。`--studio-ui` は、キーボードだけでの選択・編集・名前の変更・保存、文字の大きさ、C# の型から作る詳細の欄、ビルドに失敗したときの表示を確かめます。`--studio-ui-games=<フォルダー>` にビルド済みのゲームが 1 つ入ったフォルダーを渡すと、全部の物の詳細を開いて確かめます。`--studio-demo` は、本物の窓を出し、エンジンのデモを一覧から開いて実行し、箱と人形が描かれることを確かめます。`--studio-window` は、窓の上段で、つかむ場所、最大化、最小化、閉じるが動くことを確かめます。`instancing_smoke.py` は同じデモを窓なしで動かし、まとめて描いた絵が、裏返した物も含めて 1 つずつ描いた絵と一致することを確かめます。`AuthoringTests` の `ParticleSimulation` は、共通にした計算が以前のゲーム側の式とビット単位で一致することを確かめます。

`--scene-authoring=<場面の JSON>` は、手本の場面をボタンと欄の操作だけで作り直し、物の名前、部品、値が同じかを比べます。手本のゲームは読むだけです。先にそのゲームをビルドしてください。`Assets` の JSON を指定すると、「素材」の画面で作り直して中身を比べます。作った場面は出力先の `scene-authoring-result` に残ります。

MCP 試験は独立した保存先でサーバーを起動します。4種それぞれで新規作成、ファイル編集、古いリビジョンでの保存拒否、シーンのメンバー変更を確認します。`--build --play` を指定すると各ゲームをコンパイルし、実行レポートのフレーム数と PNG を検査します。`mcp_watch_smoke.py` は、サーバーが動いている間も、起動した場所の下のフォルダーの名前を変えられることを確かめます。素材は要りません。先に `Mcp` をビルドし、`TEMP` はエンジンの外にしてください。
