# AIGameEngine

[機能文書の入口](Document/README.md)

C# とシーン JSON をゲームのソースとして扱うエンジンです。Uno Platform のデスクトップエディターは Windows・macOS・Linux（X11）を対象とし、ゲーム作成、シーンと C# の編集、AI チャットを共通化しています。ゲームのビルドホストは Windows、実行先は Windows x64、Android ネイティブ、WebGPU 対応ブラウザーです。D3D12 の 3D 編集と MCP の画像付きプレイテストは Windows x64 で行います。ECS はゲームをコンパイルするときに Roslyn がアーキタイプ、ストレージ、システムの実行コードを生成します。

## ビルドと起動

Visual Studio では `AIGameEngine.slnx` を開き、起動対象「AIGameEngine Studio」を選んで `F5` を押します。プロジェクト単位で起動する場合は、`Studio.Desktop` をスタートアッププロジェクトに指定します。

VS Code ではこのリポジトリのフォルダーを開き、実行構成「AIGameEngine Studio」を選んで `F5` を押します。Microsoft の C# 拡張機能がデバッガーを提供します。「ターミナル」→「タスクの実行」→「Studio を起動」からも実行できます。どちらも .NET 10 SDK でエディタープロジェクトを増分ビルドします。

Windows 版 TopDown をデバッグする場合は、Visual Studio で [TopDown.slnx](Templates/TopDown/TopDown.slnx) を開き、起動プロファイル「TopDown (Windows)」を選んで `F5` を押します。VS Code ではエンジンのリポジトリを開き、実行構成「TopDown (Windows)」を選びます。どちらもエンジンのソースと TopDown をデバッグ構成でビルドします。素材は隣の `CSharpGameEngine/Templates/TopDown/Assets` から読み込みます。別の場所に置いている場合は、IDE を起動する環境の `AIGE_TEMPLATE_ASSETS` に `TopDown` を含むテンプレート一覧のフォルダーを指定します。

.NET 10 SDK が入った環境で、ソリューションのルートから初回にエディターをビルドします。初回復元には NuGet が必要です。

```sh
dotnet build Studio.Desktop/Studio.Desktop.csproj -c Debug
```

以降はビルド済みエディターを直接起動します。次のコマンドは再コンパイルや復元を行いません。

```sh
dotnet Studio.Desktop/bin/Debug/net10.0-desktop/Studio.Desktop.dll
```

### 共通 WebGPU ビューポートの動作確認

Visual Studio では `Studio.Desktop` を起動プロジェクトに指定し、起動プロファイル「Studio · WebGPU ビューポート」を選びます。VS Code の実行とデバッグでも同名の構成を選べます。コマンドラインでは以下を使います。

```sh
dotnet run --project Studio.Desktop/Studio.Desktop.csproj -- --viewport-check
dotnet run --project Studio.Desktop/Studio.Desktop.csproj -p:StudioBrowser=true -f net10.0-browserwasm --launch-profile "Studio · WebAssembly"
```

WebAssembly 構成には .NET SDK の `wasm-tools` ワークロードが必要です。VS Code では「Studio · WebAssembly (Edge)」を選びます。Visual Studio では `StudioBrowser=true` を設定した環境でソリューションを開き、`net10.0-browserwasm` と起動プロファイル「Studio · WebAssembly」を選びます。WebGPU は localhost または HTTPS で利用します。

リポジトリ内の TopDown または ThirdPerson をブラウザー向けに直接発行する場合は、`Platform=Browser` と素材フォルダーを指定します。この構成では .NET の WebAssembly SDK がゲームとランタイムを発行します。出力の `wwwroot` を localhost または HTTPS で配信します。

```powershell
dotnet publish Templates/TopDown/TopDown.csproj -c Release -p:Platform=Browser "-p:AigeTemplateDirectory=<TopDown の素材フォルダー>" -o .artifacts/topdown-browser
dotnet publish Templates/ThirdPerson/ThirdPerson.csproj -c Release -p:Platform=Browser "-p:AigeTemplateDirectory=<ThirdPerson の素材フォルダー>" -o .artifacts/thirdperson-browser
```

Windows 版 ThirdPerson のデバッグでは、Visual Studio または Visual Studio Code で「ThirdPerson (Windows)」を選び、F5 で実行します。テンプレート素材は `AIGE_TEMPLATE_ASSETS` から選ぶか、同じ親フォルダーにある `CSharpGameEngine/Templates/ThirdPerson` を利用します。

WebGPU ゲームの ECS を計測する場合は、発行コマンドに `-p:CgeBrowserEcsProfiling=true` を追加し、URL に `?profile=ecs` を付けます。ブラウザーコンソールで `aigeEcsProfile()` を呼ぶと、前回の呼び出し以降のフレーム数・固定ティック数、最後の未処理ティック数、各フェーズとシステムの累積時間（µs）が得られます。`physicsDetails` にはキャラクターの床探索、二分探索、接触照会の累積時間と呼び出し回数が入ります。`physicsEvents` は水平面向けの床探索を適用した回数と、二分探索に戻った理由を記録します。`floorContacts` には、水平面として扱えなかった支持接触のコライダー、三角形番号、論理座標の高さと面法線の例が入ります。フェーズとシステムの時間は内包する処理を含み、床探索と接触照会にも重複があります。通常の発行では WebGPU の計測コードをコンパイルしません。

`node tests/browser_game_smoke.mjs <wwwroot> <Edge 実行ファイル> <証跡ディレクトリ> topdown --hardware` では、長押し移動とクリック移動を実 GPU で確認します。起動、静止、入力、入力後の各区間で、描画ループがゲームへ渡した経過時間、`Frame` 呼び出しの所要時間、固定ティック超過警告を `timing.json` に記録します。フレーム間隔はゲームの描画ループで計測した値で、GPU が画面へ表示した回数は別途測定が必要です。

座標系をまたぐ球の衝突を組み込んだ TopDown 検証用ビルドには `--cross-frame-fixture` を追加します。この試験は、衝突後の速度が同じ固定ティックに二つの Entity の ECS へ書き戻されたことを確認します。

Android・WebGPU の発行でモデルのコンパイルを省略し、`CgeModelRuntimeDirectory` を指定する場合は、そのフォルダーに `content-index.json` と索引が参照するモデルファイルが必要です。索引が見つからなければ、モデルを埋め込む工程でビルドが停止します。

ブラウザーでプレイ中の描画性能を確認する場合は、Studio の実行先「ブラウザー · WebGPU AOT」を選びます。コマンドラインからは発行コマンドに `-p:RunAOTCompilation=true` を追加できます。AOT の発行では、実行時に使うコードを事前にコンパイルします。

デスクトップ版とブラウザー版のビューポートは Uno の `WebGpuCanvasElement` を使用します。ビューポートをクリックして、WASD で前後左右、右ドラッグで視点、Q / E で下／上、Shift で加速します。Uno が WebGPU を初期化できない環境では Skia で画面を表示し、3D 描画の利用不可を通知します。

Studio の左端で「3D制作」「コード」「仕様」「アセット」「AI管理」を選びます。左の「プロジェクト」でゲーム構造、ファイル、素材を切り替えて検索し、右の「詳細」「階層」「ECS」「AI」で選択対象や会話を確認します。左右のパネルは個別に開閉でき、「集中表示」で両方を一時的に隠せます。デスクトップ版ではパネル境界をドラッグして幅を調整できます。

デスクトップ版で Markdown を開き、「Mermaid プレビュー」を選ぶと、文書中の `mermaid` コードブロックを図として表示します。もう一度選ぶと原文の編集に戻ります。プレビューは同梱の Mermaid で描画し、ネットワーク接続は不要です。

デスクトップ版のビューポートは選択したシーンの GLB とプリミティブを WebGPU で表示し、取り込み済みのワールドグリッドとシーンの指向性ライト・スカイライトをプレビューに使います。指向性ライトに `LightShadow` があると、シーンのメッシュを使って影を描画します。メッシュをクリックするか「階層」で選択し、対象付近に現れる「移動」「回転」「拡縮」で軸を切り替え、ドラッグします。カメラを移動するには「対象に注目」または「全体」を使います。軸とインスペクターからの編集は保存前にプレビューへ反映されます。ビルドログは下端の「ログ」、ビルド先や文字サイズは右上の設定から操作できます。「ゲームシーンを開く」は選択したシーンを Windows の 3D 編集ウィンドウで起動します。

シーンプレビューの原点はシーンルートの位置です。ルートが遠方にあるシーンでも、子の配置は原点からの差で描画します。「原点に配置」はシーンルートに置きます。配置とギズモ編集は子のローカル座標に保存されます。

デスクトップ版とブラウザー版の「仕様」では、プロジェクト内の Markdown を編集できます。ブラウザー版 Studio は、OPFS に作業ファイルを保存し、C#・JSON の編集、シーンの 3D 表示、インスペクター、ギズモを提供します。既定は .NET 10 です。`StudioDotNetVersion` で対象フレームワークを切り替えられます。`net11.0` でビルドする場合は .NET 11 SDK が選択される開発環境が必要です。

静的配信用のブラウザー版 Studio を発行するには、次のコマンドを実行します。配信するファイルは `.artifacts/studio-web/wwwroot` に出力されます。

```powershell
dotnet publish Studio.Desktop/Studio.Desktop.csproj -c Release -p:StudioBrowser=true -f net10.0-browserwasm -o .artifacts/studio-web
```

デスクトップ版の設定または AI チャットの「AI 接続」で OpenAI API キーを貼り付け、「適用」を押します。キーは起動中のメモリに保持します。設定すると、AI チャットの「送信」は開いているファイルと指示を OpenAI に送ります。提案した変更は既存のレビュー画面で承認できます。「解除」を押すと Codex CLI に戻ります。

ブラウザー版の右側にある「AI」で指示を入力できます。「送信」を押すと配信元の `/.aige/studio/proposal` に本文なしの `HEAD` を送り、`204` を受け取ってから、開いているファイルと指示を送ります。静的配信で AI の接続設定がない場合は、送信時に案内を表示します。ローカルで使う場合は、配信プロセスに `OPENAI_API_KEY` を設定し、ブラウザー版の発行済み `wwwroot` を指定して起動します。キーは配信プロセスが保持します。両方の OpenAI 接続の既定モデルは `gpt-4.1-mini` です。必要に応じて `AIGE_STUDIO_AI_MODEL` で変更できます。

```powershell
dotnet run --project Studio.Desktop/Studio.Desktop.csproj -- --serve-studio <wwwroot のパス>
```

`http://127.0.0.1:5128` で Studio を開きます。ブラウザー版とデスクトップ版の OpenAI 接続では、開いているシーンで選択した Entity の ID を指示と一緒に渡します。AI の提案は元のファイルに照合して差分を表示し、シーンでは Entity ID を使って同じノードの名前や親の変更を要約します。

ブラウザー版では「対象ファイル」から、同じプロジェクトの C# や JSON を開いているファイルに追加できます。送信の上限は 8 ファイル、UTF-8 で各 256 KiB、合計 512 KiB です。複数ファイルの提案では、チェックした変更を「選択した変更を保存」で OPFS にまとめて反映します。選んだファイルのリビジョンが一つでも変わっていたら、書き込みを始める前に停止します。単一ファイルの提案では「作業中の内容に反映」で編集し、「保存」で OPFS に書き込みます。表示中のシーンの提案を反映すると、開いている 3D プレビューも更新されます。

Windows のローカル Studio ホストでは、プロジェクト内のファイルを開いて「WebGPU で実行」「Android · Vulkan」「Android で実行」を選べます。現在の編集を OPFS に保存し、プロジェクトを一時領域へ転送して .NET SDK でビルドします。WebGPU は成功後に「ゲームを開く」で別ポートのプレビューを起動します。Android は SDK ホストに必要な Android ワークロードと SDK を用意し、デバッグ接続済みの端末で起動します。「Android · Vulkan」には SDK 0.1.0-dev.184 以降のゲームプロジェクトを使います。「Android で実行」の描画は OpenGL ES です。ビルドは PC 上でプロジェクトの C# と MSBuild 設定を使うため、信頼できるプロジェクトを実行してください。AI 接続を使わないビルドには API キーは不要です。静的配信では実行の案内を表示します。

ブラウザー版では「フォルダーを取り込む」でプロジェクトのソース、素材、設定を OPFS にコピーできます。プロジェクト内のファイルを開いて「ZIP を保存」を押すと、そのプロジェクトを書き出します。開いているファイルに未保存の編集や反映済みの AI 提案がある場合、ZIP にはその編集中の内容が入ります。別タブで編集元が更新されていた場合は、書き出しを止めます。作業フォルダーに書き込む操作は「保存」です。フォルダー直下に `.csproj` 1つと `game.json` が必要です。不足している場合は、元のゲームフォルダー全体を「フォルダーを取り込む」から取り込みます。作業フォルダーにある同じパスのファイルは取り込み時に上書きされません。ZIP はストリームで直接ファイルに書き込み、保存先の選択に対応したブラウザーが必要です。ビルド出力、Git 履歴、マシン固有の素材参照は ZIP から除外します。

「設定とファイル操作 → ZIP を開く」では、Studio が書き出した ZIP や Deflate 圧縮の ZIP を OPFS の新しいプロジェクトへ取り込めます。ZIP の最上位にゲームのフォルダーを一つ置き、その直下に `.csproj` 一つと `game.json` を入れてください。同名のプロジェクトがある場合は ZIP 内のフォルダー名を変えてください。ファイルは順次展開され、進捗表示中は「ZIP 取り込みを中止」を使えます。

ブラウザー版の左側にある「素材」では、表示範囲に入った GLB、PNG、JPEG、WebP のサムネイルをファイル名の横に表示します。素材を選ぶと「詳細」タブでプレビューできます。「素材を取り込む」から単体でも追加できます。設定の「ファイルのパス」に保存先を入力する場合は、元の素材と同じ拡張子を指定します。単体取り込みの上限は 64 MiB、素材のプレビューは 16 MiB です。

スキン付きの GLB に対応するクリップが含まれている場合は、一覧のサムネイルで最初のクリップを再生します。設定の「一覧の動き」で一覧側の再生を止められます。選択した素材のプレビューでは、クリップの選択と一時停止を個別に操作できます。左パネルを閉じると素材の再生は停止します。

GLB をレベルに置くには、先に `Scenes` フォルダーのシーンを開き、「コンテンツ」で GLB を選びます。「シーンの原点に配置」を押すと、R・U・F がすべて 0 の位置に Entity が追加されます。そのプロジェクトの `Assets` 内にある GLB は元の相対パスを参照します。ほかの場所の GLB は配置時に `Assets/Imported` にコピーし、同じ内容を繰り返し配置してもコピーは共有します。「3D でプレビュー」で位置を調整し、「保存」でシーンへの配置を保存できます。

デスクトップ版で「ZIP を開く」を押し、信頼できるプロジェクト ZIP のパスを指定すると、設定中のゲームフォルダーに展開します。ZIP 内の `.csproj` の名前でゲームが追加されます。同名のゲームがある場合は別のゲームフォルダーを指定して Studio を起動してください。素材ライブラリを設定済みの場合は同じテンプレートの素材を再接続します。必要に応じて「SDK 更新」を押し、実行先を選んでビルドします。

Windows の Studio では、先に「ビルド対象」で Android またはブラウザーなどを選んでから「ZIP を開く」→「取り込んで実行」を押すと、取り込んだゲームをその対象で起動します。ビルドに失敗した場合は取り込んだゲームを開いた状態でビルドログを表示するので、設定を直して再実行できます。

同じ相対パスにプロジェクトとテンプレートの両方のモデルがある場合は、プロジェクトのモデルを優先します。プロジェクト側に `.meta` がなければテンプレート側のメタデータを使い、シーンで使うアセット ID を引き継ぎます。

ゲーム作成にはエンジンのローカル SDK が必要です。次のコマンドで SDK を用意できます。別の OS でゲームを作成する場合は、同じリビジョンから作成した `.artifacts/packages` をエンジンルートに配置してください。

```powershell
dotnet pack AIGameEngine.Sdk/AIGameEngine.Sdk.csproj -c Release
```

ThirdPerson、FirstPerson、TopDown、Vehicle からテンプレートを選び、ゲーム名を入力して「作成」を押します。ゲームは既定で `Games` 以下に生成されます。エディターの起動引数 `--games <フォルダー>` で変更できます。

作成したゲーム自体をデバッグするときは、Visual Studio でゲーム名の `.slnx` を開くか、VS Code でゲームのフォルダーを開きます。VS Code のゲーム用構成は C# Dev Kit を使います。ゲーム名を選んで `F5` を押すと、そのゲームが起動対象になります。

シーン階層で選択した行は短いアニメーションの後も選択表示が残ります。操作受付、選択、保存成功、失敗に別々の音を使います。右上の設定で「動き」と「操作音」を個別に切り替えられます。Linux の効果音は `paplay` または `aplay` を使用します。

インスペクターでは、選択したオブジェクトの下に `Transform` などのコンポーネントが並びます。各見出しを開いてプロパティを編集し、「保存」でシーンに反映します。位置の R・U・F は個別に編集でき、数値の入力は固定小数点の精度を保ちます。シーン JSON とインスペクターは同じ Entity、コンポーネント型、メンバーを編集します。

`Locomotion` はアニメーション割り当て表で編集します。待機、歩きと走りの8方向、ジャンプ、落下、着地の20欄が並び、シーンに書かれていない欄も表示します。各欄の候補は、同じ Entity の `SkeletalMesh` が取り込んだ骨格なら同じ元ファイルの、その骨格を動かすクリップです。設定済みのクリップファイルと同じフォルダーにある GLB も候補に出します。方向別の欄を空にすると、その歩き・走りの「前」のクリップを使います。必須の欄が空なら「（必須）」と表示します。`ParticleBurst` は項目ごとに日本語の名前と単位で編集します。シーンに書かれていない項目には実行側の既定値を薄く表示し、空欄のままなら書き込みません。個数の上限など範囲外の値は保存せず、理由を表示します。「別の値」は乱数シードを変えます。カード上部の「動きのプレビュー」は、粒子を横または上から描き、時刻のスライダーと「再生」で動きを確かめられます。欄を変えるとすぐ描き直します。放出方向・速さ・移動・大きさ・寿命の計算は `src/Runtime/Windows/ParticleSimulation.cs` にまとめてあり、ゲームのシステムと Studio のプレビューが同じ固定小数点の計算を使います。プレビューは毎秒 60 回の固定ティックと既定の精度（128 ビット）で計算するため、ゲームで固定ティック数や精度を変えた場合は細かな値が異なることがあります。どちらも変えた項目だけをシーンに書き込みます。項目名と既定値は実行側の部品の写しで、`AuthoringTests` がソースと照合します。

TopDown を開くと最初に `Lvl_TopDown.json` を選択します。シーン階層の「床を追加」で箱形の床を置き、選択された床のインスペクターで「ボックス Collider を追加」を押します。位置と大きさは Transform で編集し、「保存」でシーンに反映します。

静的メッシュの Entity は、デスクトップ版とブラウザー版のインスペクターに「衝突メッシュを選択」が表示されます。プロジェクトの `Assets` にある GLB または glTF を選んで適用し、「保存」でシーンに反映します。デスクトップ版では接続済みのテンプレート素材も候補になります。既存の StaticMeshCollider で「描画メッシュを使う」を選ぶと、衝突判定にその Entity の描画モデルを使用します。ボックスなどの Collider を持つ Entity には、衝突専用メッシュを追加できません。

距離ジョイントを作るには、インスペクターで「距離ジョイントを追加」を選び、同じシーンにある接続相手を名前で選びます。両端には衝突形状が必要で、片方には動的な `RigidBody` が必要です。接続先を変更するときは「ジョイントの接続先を変更」を使います。距離や両端のオフセットは `DistanceJoint` で編集し、「保存」でシーンに反映します。

シーンに置く動的剛体は、親を持たないノードか、`Transform` のないシーンルートの直下に配置します。例えば TopDown のルート直下では、シーン階層を保ちながら、剛体の位置を物理の参照座標枠で更新できます。

### アセットをレベルに配置する

デスクトップ版の左パネルで「素材」を開きます。「取り込む」で `.blend`、FBX、GLB、glTF のパスを指定できます。`.blend` と FBX には Blender が必要です。PATH の `blender` または `AIGE_BLENDER` で指定した実行ファイルを使います。

Epic Games Launcher の Fab から直接送るには、「素材」→「Fab」でポート番号を確認し、「受信を開始」を押します。Studio は Launcher の設定に保存されたソケットポートを初期表示します。設定を読み取れない場合の初期値は `31337` です。Launcher の Fab 設定で `Custom (socket port)` を選んで同じポート番号を指定し、商品ページで FBX、GLB、glTF などの対応形式を選んで `Export` を押します。Studio に届いたファイルから、プロジェクトに登録する元ファイルを選びます。ポートはこの PC 内でのみ、1 回の受信または中止まで開きます。`Custom (disk location)` で書き出した素材は「Fab」→「書き出しフォルダー」から取り込めます。 [Epic の Fab Launcher エクスポート手順](https://dev.epicgames.com/documentation/fab/exporting-assets-from-fab-in-launcher#custom-socket-export)

元ファイルを展開すると、含まれるメッシュ、スキン、アニメーション、マテリアル、画像などの子項目が表示されます。一覧では、表示範囲に入ったメッシュと画像のサムネイルを読み込みます。スキン付きモデルのクリップは、頂点ウェイトに合わせてサムネイルのメッシュを変形させます。対応する形状が見つからないクリップは、骨格を表示します。設定の「動き」で再生を止められます。選んだ子項目の ID と元ファイルを確認でき、対応するメッシュや画像は「拡大プレビュー」で表示できます。メッシュをビューポートの地表にドラッグするか、「原点に配置」を押し、シーンを保存します。ゲーム内の配置は既存の ECS Transform とメッシュコンポーネントで管理します。

`.blend` の「オブジェクト」には、形状の有無を問わず元ファイルのオブジェクトを1件ずつ表示します。編集可能なオブジェクトを選び「Blender で編集」を押すと、元のファイルを開いてそのオブジェクトだけを選択します。Blender は開いたままで構いません。元のパスに保存するたびに Studio が再取り込みします。編集したオブジェクトの Studio ID は Blender のカスタムプロパティとして一緒に保存され、名前を変えても配置済みの参照を引き継ぎます。表示形状のあるオブジェクトは個別に配置できます。静的メッシュはオブジェクトのローカル形状を取り出し、レベル上の位置は Studio で指定します。カメラ・ライト・エンプティは一覧から元データを編集できます。外部ライブラリからリンクされたオブジェクトや、元ファイルのビュー層から選択できないオブジェクトには、一覧で編集できない理由を表示します。

同じ元ファイルから取り込んだマテリアルを選び、シーンの Entity に適用すると、そのメッシュの素材を設定した GLB が作られます。アニメーションは同じ元ファイルの対応する骨格へ割り当てられます。設定済みの Locomotion がある場合は待機クリップを更新し、ない場合は選んだクリップを再生する設定を追加します。別の骨格への再割り当ては対象外です。

アセット一覧のオブジェクトを配置したあと、レベルで該当する Entity を選ぶと、インスペクターの「Blender で元オブジェクトを編集」からも元ファイルを開けます。

Geometry Nodes では結線、入力値、モディファイアのパラメーターを確認できます。出力へ直接つないだ、各軸2頂点の Cube には「生成寸法を変更」があり、R・U・F の寸法を指定してプレビューまたは配置できます。配置後のシーンにはローカル寸法を持つボックスが保存されます。それ以外のグラフは評価済みメッシュを使用します。手続き型マテリアルは元のノードと結線を表示し、描画には Blender が glTF PBR に変換できた部分を使用します。

開いているゲームの元ファイルは、Studio から開いたかどうかに関係なく監視します。保存を検知すると、書き込みが落ち着いてから再取り込みします。続けて保存した場合は最後の内容を1回だけ取り込み、取り込み中に保存した場合は終了後にもう1回取り込みます。ゲームを開いたときは、Studio を閉じていた間に保存された元ファイルも取り込み直します。アセット一覧の元ファイル名の横に「読み取り中」「最新」「失敗」を表示します。失敗した場合は前回の取り込み結果を使い続けます。フォルダーを監視できない場所（存在しないフォルダーなど）では「自動反映なし」と表示し、Blender を閉じたときに内容が変わっていれば取り込みます。glTF の外部 `.bin` や画像だけを変えた場合は検知しないため、「元ファイルから再取り込み」を使ってください。

「元ファイルから再取り込み」は、そのファイルの子メッシュを更新します。一意の名前を維持した子メッシュは既存の参照パスとアセット ID を再利用します。削除・改名された子メッシュの配置は、以前の GLB を参照し続けます。適用済みマテリアルの GLB も保存時点の内容を保持します。

再取り込みの後、シーンが参照するメッシュやクリップが新しい取り込み結果にない場合は、元ファイル名の横に「確認待ち」と件数を表示します。シーンは自動では書き換えません。アセット一覧の確認欄で、参照ごとに置き換え先を選んで適用します。名前を変えたなどで新しく現れた候補が1つだけなら、それを最初から選んでおきます。スケルタルメッシュとアニメーションの参照にはスキンのあるメッシュだけを候補に出し、クリップ名は引き継ぎます。「変更しない」を選ぶと以前の GLB を使い続け、その参照は Studio を開いている間は再表示しません。適用時は開いているシーンの編集内容を保存してから、各シーンを読み直して書き換えます。検出後に同じ値が別の編集で変わっていた場合は書き換えません。クリップの候補は名前で選ぶため、そのクリップが対象の骨格を動かすかは確かめません。glTF の外部ファイルは元ファイルと同じフォルダー以下に置いてください。

### Android ネイティブとブラウザー

ゲームを作成して素材を接続し、Studio のビルド対象を選びます。TopDown の新規作成時は、テンプレートに衝突素材の対応表がある場合、中央円柱などの `StaticMeshCollider.CollisionMeshPath` に対応する衝突メッシュを設定します。作成後のゲームではシーンに保存された参照が使われます。

Android は .NET for Android ワークロード、Android SDK、JDK が必要です。GLSurfaceView と OpenGL ES 3 で描画します。TopDown では地面をタップして移動します。一人称・三人称の操作では左側のドラッグで移動し、右側のドラッグで見回します。ブラウザー版は .NET WebAssembly で ECS を実行し、WebGPU と WGSL でフレームを描画します。TopDown では地面を左クリックし、見回しを使うゲームでは右クリックでマウスを捕捉します。

Android の内部描画解像度は、描画間隔に応じて縦横50%から100%の範囲で調整します。画面上の表示範囲とタップ操作には端末のビューポート寸法を使います。

シーンの `AmbientLight` は Windows、Android、WebGPU で環境光の色と強度を設定します。Android と WebGPU では、同じシーンに `SkyLight` があると両半球の環境光へ一様に加えます。`AmbientLight` 単独では既定の環境光を置き換えます。

WebGPU では `GlobalIlluminationVolume` 内に格子状のプローブを置きます。平行光を受けた拡散面からの一回の反射と、周囲の遮蔽物で環境光が減る方向を格子に取り込みます。`ProbesPerFrame` は更新数の上限で、シーンの描画数に応じて実際の更新数を抑えます。`Intensity=0` で無効になります。

WebGPU の `GlobalIlluminationVolume.SurfaceSkyOcclusionAsset` には、ベイク済みの天空遮蔽データを `Assets/Lighting/Example.cgesky` のように指定できます。データの原点はボリュームの中心で、軸はボリュームが属する参照座標枠の R・U・F です。上向きの面で高さの合うサンプルを補間し、環境光へ適用します。静的な形状やボリュームの配置を変更した場合は、対応するデータを再生成してください。

`.cgesky` は `SKY1` の4バイトに、リトルエンディアンの `float32` 配列が続きます。最初の4値は共通の水平原点、格子間隔、各水平軸の点数、各点の最大層数です。点は F、R の順に並べ、各層に中心からの高さ、天空可視率、予約値、使用フラグを保存します。可視率は 0〜1、使用フラグは 0 または 1 で、空き層は末尾に置きます。

Android でフレーム、ECS、GPU の計測を有効にすると、ゲームの Activity が前面にある間は画面を点灯したままにします。描画コンテキストの開始時に、実際の OpenGL ES バージョンと GPU レンダラーを `AigeGraphicsBackend` ログへ記録します。

Android の Vulkan による画面出力を調べるには、起動 Activity に `--ez aige-vulkan-probe true` を指定します。端末の Vulkan ローダーから実際の Android Surface に接続し、スワップチェーンの画像を緑色でクリアして表示します。画像番号とサーフェスのサイズは `AigeVulkanProbe` ログに記録します。ゲームシーンの表示は通常起動で確認できます。

Studio のデスクトップ版でビルド先を「Android · Vulkan」にすると、標準起動で Vulkan の連続描画を使う APK をビルド・実行できます。ゲームの SDK がこの対象を認識しない場合は、Studio の設定から SDK を更新します。「Android · 通常」と「Android · AOT」は従来の OpenGL ES を使います。

Android ビルドに `-p:CgeAndroidVulkanShaders=true` を指定すると、実メッシュ入力と対数深度・対数 HDR に対応するシェーダーを Vulkan 1.0 向けの SPIR-V にコンパイルして APK に含めます。この APK の Vulkan 検証モードは、同梱のモジュールから RGBA16F と D16 のシーン用パイプライン、および sRGB の表示用パイプラインを作成します。結果は `AigeVulkanShader` と `AigeVulkanPipeline` に記録します。Windows ホストは NuGet の DXC を使用します。手元の DXC を使用する場合は `CgeAndroidVulkanDxcPath` に実行ファイルのパスを指定します。

シェーダーを含む APK を `--ez aige-vulkan-scene true` で起動すると、ゲームループから取得した最初のシーンフレームを Vulkan でインデックス描画して表示し、GPU から読み戻した HDR と深度の範囲を `AigeVulkanDraw` に記録します。固定視点の描画診断では、線形の環境光と平行光を使います。

同じ APK を `--ez aige-vulkan-live true` で起動すると、タッチ入力をゲームループへ渡し、Vulkan でシーンを連続描画します。メッシュ・フレームバッファー・ディスクリプターを保持し、読み戻しを伴う診断は `aige-vulkan-scene` で行います。連続モードの送出数は `AigeVulkanLive` に記録します。

`AigeVulkanTiming` は、連続モードのフレームごとの計画、バッファー転送、画像取得、コマンド記録、キュー送出と同期待機、表示要求の平均時間をマイクロ秒で記録します。キューの時間には CPU 側から観測した待ちを含みます。

Android Vulkan の連続モードに `--ez aige-gpu-timing true` を指定すると、対応するキューで GPU タイムスタンプを記録します。`AigeVulkanGpuTiming` は影の描画、シーン描画、最終表示用の描画をパスごとの区間として集計します。

描画入力が同じで更新待ちの影ページがない場合は、前回の対数 HDR 画像から表示パスだけを実行します。`AigeVulkanTiming` の `hdr_reused` は、この経路で表示したフレーム数です。対照計測では `--ez aige-vulkan-reuse-hdr false` で HDR を毎回描画します。

連続モードでは、平行光の影を 1024 × 1024 の D16 画像へ対数深度で書き込みます。影のテクセルごとに受け面の深度を補正して比較し、投影と遮蔽物の姿勢が同じフレームでは影画像を再利用します。比較計測では `--ez aige-vulkan-shadows false` で影を無効にでき、影の更新数は `AigeVulkanShadow` に記録します。

平行光の仮想シャドウマップは、共通ページ計画が指定したタイルだけを Vulkan の D16 アトラスで更新します。詳細ページ、外側ページ、全体マップの順に利用できる深度を参照します。シーンの更新が止まった場合も、描画予算からあふれたページを直近のシーンで仕上げます。比較計測では `--ez aige-vulkan-virtual-shadows false` で全体マップだけに切り替えられます。更新数と割り当て数は `AigeVulkanVirtual` に記録します。

Vulkan の連続モードでは、ポイントライトのキューブ面とスポットライトの投影面にも仮想シャドウマップを使います。WebGPU・OpenGL ES と共用するページ計画が指定したタイルを Vulkan のローカルライト用 D16 アトラスに対数深度で描画します。ライト数と更新タイル数は `AigeVulkanLocal` に記録します。ローカル光とその影をまとめて無効にする比較には `--ez aige-vulkan-local-shadows false` を使います。`aige-vulkan-shadows` を無効にした診断モードでは、このローカル光経路も停止します。

ローカル光を点灯したまま影を比較するには `--ei aige-vulkan-local-occlusion 0` で両方の影をオフにします。`1` はポイントライトの影のみ、`2` はスポットライトの影のみ、既定の `3` は両方の影を有効にします。

Vulkan の連続モードは、端末への表示解像度を保ちながらフレーム時間に応じて内部の HDR・深度画像を調整します。比較計測では起動時に `--ei aige-vulkan-scale 100` や `--ei aige-vulkan-scale 50` を指定して内部解像度を固定できます。内部と表示の寸法は `AigeVulkanScale` に記録します。

Android と WebGPU のゲームでは、平行光の仮想シャドウマップに同じページ計画を使います。画面中央付近で実際にメッシュに当たった点を調べ、影の 1 テクセルが描画先の画素より粗いときには、その周辺に高密度のページを割り当てます。人物などの遮蔽物が動くと、移動前と移動後の両方で影のページを無効にします。全体マップを使える経路では、新規ページと再描画が必要なページで更新予算を共有し、細かい段のページから描画します。更新待ちの領域には、現在の姿勢に対応する利用可能なページかステージ全体の影を表示します。Android では内部解像度が変わると、この密度を計算し直します。

Windows の Studio で「実行」を押すと、編集中の内容を保存してから選択した対象で起動します。Android では ADB で接続済みの端末または起動済みのエミュレーターにインストールして起動します。ブラウザーでは発行済みファイルを一時的にループバックアドレスで配信し、既定のブラウザーで開きます。Studio を閉じるとローカル配信も終了します。「ビルド」は成果物を作成します。

ビルド対象で「Android · AOT」または「ブラウザー · WebGPU AOT」を選ぶと、ビルドと実行に Release AOT を使います。従来のビルドは各対象の「通常」から選べます。ブラウザーの AOT 発行には `wasm-tools` ワークロードが必要です。

Android のビルドでは、プロジェクト名から生成する既定のアセンブリ名の空白や非 ASCII 文字をアンダースコアに置き換えます。プロジェクト名には空白や日本語を使えます。

エンジンのソースを参照するゲームで Android ARM64 を指定しても、Roslyn のアナライザーとソース生成器はビルドホスト向けに読み込まれます。端末向けのランタイム識別子は、アナライザーのビルドには引き継ぎません。

生成したゲームのディレクトリで次を実行できます。

```powershell
dotnet build -c Debug -p:Platform=Android
dotnet publish -c Debug -p:Platform=Browser
```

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

参照座標枠を登録したあと、`Host.Physics.ConfigureFrameSubsteps(frame, 4)` でその枠を追加の物理領域として進められます。別の枠は異なる分割数を選べます。剛体へのコマンドは `Host.Physics.Commands(frame)` から送り、結果は `Host.GetPhysicsWorld(frame)` で読み取ります。各領域は同じ ECS ティックの終端で書き戻され、衝突は領域内で解決します。物理キャッシュは選択中の領域を記録し、その座標枠と分割数を照合します。

固定小数点の点変換と参照座標枠間の剛体移送では、共通の親までの経路が並進だけなら、中間位置が選択中の精度の範囲を超えても、移動先で表せる位置を取得できます。角速度のない移動枠では、相対速度にも同じ方法を使えます。並進と原点速度の和と差を広い固定小数点で計算し、結果を移動先の座標で表すときに値域を確認します。

別の物理領域を調べるレイは、`Host.Physics.RaycastInFrame` に現在の参照座標枠のスナップショット、レイの座標枠、照会先の座標枠を渡します。照会先のコライダーを調べ、ヒット位置と法線はレイの座標枠で返します。枠の間を剛体変換できない場合は `ReferenceFrameTransformFailed` を返します。

複数の物理領域は `Host.Physics.RaycastAcrossFrames` にまとめて渡せます。同じ領域は一度だけ調べ、ヒットにはコライダーの所属枠も付きます。結果は距離順で、同距離の場合は座標枠 ID、コライダーの安定 ID の順です。いずれかの領域で照会が失敗した場合、その呼び出しの結果は追加されません。

ゲームの `Picking.TryPick` は、カメラが別の座標枠にあっても、レイを選択中の物理領域へ変換して照会します。ヒット位置と法線はその物理領域の座標で返るため、クリック移動の目的地にそのまま使えます。

複数の物理領域を選択対象にする場合は `Picking.TryPickAcrossFrames` に参照枠の一覧と物理レイヤーマスクを渡します。最も近いヒットについて、コライダーの所属枠と、カメラの参照枠で表した論理座標・法線・距離を取得できます。

固定された剛体座標枠の間で同じティックの状態を比較するときは、読み取った `PhysicsBodyState` を `TryExpressInFrame` で変換します。位置、姿勢、線速度・角速度、繰り越し中の力積を固定小数点のまま変換します。`Host.TryTransferRigidBody(entity, destination, out error)` は、ティックの合間に動的またはキネマティック剛体を同期済みの別領域へ移します。現在状態とリセット時の初期状態を変換し、ECS の座標枠も更新します。親子関係、接触中の拘束、予約済みコマンド、物理キャッシュ再生がある場合は、先にそれらの状態を解消する必要があります。重力を受ける剛体は両領域の上方向が一致する必要があります。

Android とブラウザーには `Assets` 配下の WAV 効果音を同梱します。同じパスの WAV がプロジェクトにもある場合はプロジェクト側を使います。ブラウザーでは、ゲーム画面をクリックするかキーを押すと音声再生が有効になります。

Android とブラウザーのゲーム描画にも、TopDown の素材に保存されたワールドグリッドの間隔・線幅・色を使います。カメラの論理座標をセル内に縮めてから描画へ渡すため、視点を移動してもグリッドはワールドに固定されます。

両ターゲットはシーンの指向性ライトとスカイライトを使います。ライトの向きはシーン座標で解決するため、カメラを回してもステージ上で光が当たる向きは変わりません。

既存の生成済みゲームで TopDown のタップ・クリック移動を利用する場合は、更新済み SDK をパッケージ化し、Studio で対象ゲームを開いて「SDK 更新」を押します。旧テンプレートから作った Windows 用プロジェクトには Android とブラウザーの構成も追加します。バージョンは `build/CSharpGameEngine.Version.props` の `AigeSdkVersion` で確認できます。

素材の参照元は `--assets <フォルダー>` または環境変数 `AIGE_TEMPLATE_ASSETS` で指定します。初期候補は、このリポジトリの隣にある `CSharpGameEngine\Templates` です。各テンプレートの `Assets` にある素材は元の場所から読み込み、モデル・シェーダー等のビルド出力は生成したゲーム側に置きます。別の PC では「素材」で参照先を選び直してください。出典は各テンプレートの `THIRD_PARTY_NOTICES.md` に記載しています。

TopDown の元レベルの衝突素材を用意するには、PythonScriptPlugin と EditorScriptingUtilities を有効にした UE の TopDown プロジェクトを `UnrealEditor-Cmd` で開きます。`AIGE_COLLISION_REPORT` に作業フォルダーの JSON パスを設定し、`-run=pythonscript` と `-script=<このリポジトリの tools/UnrealExport/export_topdown_collision.py の絶対パス>` で読み取ります。次に、その環境変数を解除してリポジトリのルートから実行します。

```text
python tools/UnrealExport/export_topdown_collision.py <衝突 JSON> Templates/TopDown <描画素材を接続している TopDown テンプレートフォルダー>
```

変換した素材は `Templates/TopDown/Assets` に保存されます。Studio の「作成」は衝突素材を新しいゲームにコピーし、`Lvl_TopDown` の該当コンポーネントに設定します。素材をまだ用意していない環境では既定の描画メッシュから衝突を生成します。

## AI でゲームを編集する

C# を開くとコード支援の操作が表示されます。入力中の補完と `Ctrl+Space`、引数ヒント、定義へ移動（`F12`）、使用箇所、リネーム（`F2`）、コード検査、修正候補を利用できます。候補は上下キーと Tab または Enter で選択します。リネームと修正は適用するファイルを表示し、取得時点から内容が変わった場合は変更を中止します。

C# のツールバーで「制御フロー」をオンにすると、カーソル位置の条件と分岐先をコードの下に表示します。`if / else`、`for`、`foreach`、`while`、`do / while`、`switch` 文と式、条件演算子 `?:` に対応しています。入れ子ではカーソルを含む最も内側の分岐を表示します。ノードを選ぶと対応する箇所がコード上で選択されます。Roslyn が現在のテキストを構文解析するため、編集中の内容も保存前に確認できます。

コード支援は同梱の Roslyn ベースの `csharp-ls` を必要時に起動し、選んだゲームだけを解析します。初回はゲームの依存関係を復元します。未保存の入力はメモリ上で解析し、シーンに切り替えたとき、ゲームを閉じたとき、終了時に言語サーバーを解放します。ゲームのコンパイルは「ビルド」やプレイテストから実行します。

エディター内のチャットには、利用者がサインイン済みの Codex CLI を使います。`codex` が PATH から起動できる環境でゲームを開き、右側の入力欄から送信します。送信ごとに現在の保存内容からレビュー用の作業コピーを作り、開いているファイル、シーン、選択中のノードを指示に添えます。「AI の変更を確認」ではファイル行を選んで差分を表示し、適用するファイルにチェックを入れます。「選択したファイルに適用」で反映し、「却下」または Esc でレビューを閉じます。提案作成後に元ファイルのリビジョンが変わった場合は適用を中止します。選択したシーンに空または重複した Entity ID がある場合も、どのファイルにも書き込む前に適用を中止し、該当シーンのパスを表示します。

> ThirdPerson のキャラクターの WalkSpeed を調べて、現在の値の 1.5 倍にして。ビルド結果も確認して。

外部 MCP クライアントはローカル stdio サーバーへ接続します。サーバーは Studio の exe で、`--mcp` を付けて起動すると画面を開かずに MCP サーバーとして動きます。先に Studio をビルドしてください。サーバーが動いている間は Studio の DLL が使用中になるので、Studio をビルドし直すときはクライアントを止めます。プロジェクト単位の `.mcp.json` を読むクライアントでは、このリポジトリを作業ディレクトリとして開いてください。Codex CLI に登録する場合は、ソリューションのルートで次を実行します。

```powershell
codex mcp add aigameengine -- dotnet (Resolve-Path .\AIGameEngine.Studio\bin\Debug\net10.0-desktop\AIGameEngine.Studio.dll).Path --mcp --engine (Get-Location).Path --games (Join-Path (Get-Location) Games)
```

任意の作業ディレクトリから起動するクライアント向けに、この開発機での絶対パスの設定例も示します。

```json
{
  "mcpServers": {
    "aigameengine": {
      "command": "dotnet",
      "args": [
        "G:\\GitHub\\AIGameEngine\\AIGameEngine.Studio\\bin\\Debug\\net10.0-desktop\\AIGameEngine.Studio.dll",
        "--mcp",
        "--engine", "G:\\GitHub\\AIGameEngine",
        "--games", "G:\\GitHub\\AIGameEngine\\Games",
        "--assets", "G:\\GitHub\\CSharpGameEngine\\Templates"
      ]
    }
  }
}
```

| 作業 | MCP ツール |
|---|---|
| テンプレートとゲームを探す | `list_templates`、`list_games` |
| ゲームを作成し、ファイルと素材の状態を取得する | `create_game`、`inspect_game`、`bind_assets` |
| シーンを必要なノードだけ読み、コンポーネントの値を変える | `scene_outline`、`inspect_node`、`set_component_member` |
| C# またはシーン JSON を編集する | `read_document`、`save_document` |
| .NET SDK でコンパイルする | `build_game` |
| 指定フレーム数だけゲームを非表示で実行し、描画画像と実行レポートを取得する | `playtest_game` |
| 同じ PC の Studio を対象ゲームで開き、開いているシーンや選択を調べる | `studio_open`、`studio_inspect_scene` |
| Studio のシーンを一括編集し、取り消しや保存を行う | `studio_edit_scene`、`studio_undo_scene`、`studio_save_scene` |

既存ドキュメントの保存には読込時に得た `revision` を渡します。新しい C# ファイルを作成する場合は `new` を指定します。シーンの一部を変更する AI は `scene_outline` から安定 ID とリビジョンを取得し、`set_component_member` に型名・メンバー名・JSON 値を渡せます。競合時は新しい内容を読み、変更を統合してから再保存します。

デスクトップ版 Studio のライブ編集では、`studio_open` または `studio_inspect_scene` が返すリビジョンを使います。Studio が閉じている場合は、ビルド済みの Studio を起動します。別の場所に配置した Studio を使う場合は、MCP サーバーの起動引数 `--studio` に `Studio.Desktop.dll` の絶対パスを指定します。接続には同一ユーザーで使える名前付きパイプが必要です。

`studio_edit_scene` の `edits` は順番に適用します。たとえば `create` で `id` に UUID、`name` に名前を指定すると、同じ要求内の `add_component` や `set_member` でその ID を参照できます。移動先は `reparent` の `parent` に指定し、省略時はシーンのルートに移動します。一括編集に成功すると未保存のシーンに反映され、Studio の「編集を元に戻す」または `studio_undo_scene` で一括して取り消せます。文書を切り替えても編集中の内容は Studio に残ります。ビルドや実行をするには、Studio の「保存」または `studio_save_scene` で保存します。

Studio から外部 MCP サーバーを使うには、設定の「外部 MCP ツール」で名前、起動コマンド、引数の JSON 配列を保存します。登録はこの PC のユーザー設定に保存され、複数のプロジェクトで使えます。サーバーを選んで「接続」を押すと、stdio で起動してツール一覧を表示します。ツールを選び、表示された定義に沿って JSON オブジェクトで引数を入力し、「実行」を押すと結果が表示されます。

`playtest_game` はゲーム自身の固定 tick、スクリプト入力、D3D12 の WARP 描画経路を使います。結果の PNG と JSON は、ゲームの `.cge/playtests` 以下に実行ごとに保存されます。コンパイル診断は `build_game` の終了コードと出力から確認できます。

Windows デスクトップ版 Studio の AI チャットで「TopDown をプレイテストして物理精度と接触点を見せて」と依頼すると、実行レポートに `physicsPrecision` が含まれます。最終フレームで選択中の物理参照系、サブステップ数、ゲームが使う座標の保存形式と 1 m 地点の刻みを読み取れます。ボディの位置を1件と、ソルバーが保持する最大8組の非トリガー接触を採取し、参照系内の R・U・F と貫通量を十進文字列で保存します。キャラクターの接地探索のような単発の物理照会は、この接触数に含まれません。`positionMinusFloat32Metres` は元の座標から単精度へ往復した座標を引いた差で、往復できない軸は `null` です。接触のない物理領域では `contactSamples` は空です。球対球の狭域判定を記録した接触には、演算経路 `arithmetic` と選択理由 `precisionReason` が入ります。Studio の物理診断画面でも接触ごとに理由を表示します。演算経路を記録したサンプルがある場合、`contactKernelSelection` は `perContact` になります。

ブラウザー版 Studio の WebGPU プレビューを開いたら、ゲーム画面右上の「物理診断」で「現在の状態を取得」を押します。その時点の `physicsPrecision` を JSON で表示します。直接開いたゲームでも URL に `?physics=1` を付けると使えます。

球と箱、球と地形三角形の接触も `contactSamples` の演算経路・理由に表示されます。Q96.96 のワールドでは、最近点までの距離の計算と判定半径を厳密に扱える場合に Q64.64 の局所演算を使います。斜めの接触の法線は格納精度で正規化します。地形の判定半径には三角形の半厚を含めます。

Windows のプレイテストとブラウザーの物理診断では、選択中の物理領域について球接触の精度切り替えを `spherePrecisionTransitions` に直近16件まで記録します。ティック・接触 ID・切り替え前後の精度・理由を、古い順に表示します。物理ワールドのリセットや状態の読み込みで履歴は消去されます。

`PhysicsDomainRegistry.ConfigureContactWorkers` で、領域内と領域間の接触拘束を解くワーカー上限を指定できます。ブラウザーの上限は1です。診断の `localContactSolver` は選択領域の最終サブステップを示し、処理した接触拘束数、直列・並列の方式、指定上限を表示します。実行時に拘束をグループに分けた場合は、そのグループ数も記録します。

領域間の接触拘束を解いたティックでは、`crossFrameContactSolver` に全参加領域の拘束グループ数、ワーカー上限と実行方式、領域間の拘束数、同じグループに連成した領域内拘束数を記録します。領域間の実行がなかったティックにはこの欄は出ません。

Windows Studio の「物理精度」で軌道タイムラインを登録したゲームを計測すると、軌道の保存量も表示します。レポートの `physicsPrecision.orbitalConservation` に、最新の公開済み積分端点のティック、参照枠の公開ティック、慣性座標系と長さの単位換算、運動量・角運動量・エネルギーを記録します。両ティックは補間区間の途中では異なります。保存量は重力定数 G を掛けた値で、十進文字列として記録します。

## 描画と物理座標

透視カメラは視点からの距離、Windows の正投影プレビューは近平面からの距離を対数深度にします。シーンの HDR カラーは RGB 各チャンネルを `log2(1 + 256 × radiance)` で符号化します。黒は 0、アルファと物理距離のバッファーは元の値です。照明の加算、ブルーム、トーンマッピングの入力は線形光に戻し、自動露出は物理輝度の log2 ヒストグラムで計算します。

Windows、Android、WebGPU のシャドウマップは、光源の投影深度 `z` を `log2(1 + z)` で保存します。Windows は深度バイアスを投影深度に適用した後で比較値を対数化し、半影の計算では保存済みの深度を復号します。

ECS の位置と物理演算は固定小数点の論理座標を使います。ゲーム側の型名は `Logical.Vector3` です。既定の Q64.64 は `global using Logical = Logical128;`、`-p:CgeFixedBits=192` は `Logical192` を使います。SDK が数値プロファイルに合わせて別名と参照アセンブリを選びます。ゲームプロジェクトのビルドは `CgeNumericMode=Fixed` と `CgeDepthMapping=Logarithmic` を要求します。

`CSharpGameEngine.Numerics.Space<T>` は、Right、Up、Forward の論理座標を型 `T` で保持する値型の集合です。閉じた `Space<T>.Position` は `T` ごとに独立した ECS コンポーネントとして登録され、スナップショットにも型引数が記録されます。位置・回転・スケールをまとめて保存する場合は、`Space<T>.Transform` 一つを登録できます。`Engine<T>.TryGetPosition` はその Transform からも位置を読み出します。同じ型ファミリーの Transform と個別の位置・回転・スケールを同一のアーキタイプに登録すると、ビルド時に `SYSGEN045` が出ます。異なる座標精度の間では `Space<T>.ConvertTransform` などの明示変換を使います。変換結果は `Exact`、`Rounded`、`OutOfRange`、`NonFinite` のいずれかで、失敗時は構造体全体が `default` になります。既存のゲーム実行時の姿勢と物理は引き続き `Entities.Transform` と固定小数点プロファイルを使います。

ゲームの `Entities.Transform` を登録した独立シミュレーションでは、`Engine<LogicalScalar>.TryGetPosition` でゲームと同じ固定小数点の位置を取得できます。一つのエンティティに `Entities.Transform` と `Space<LogicalScalar>` の `Position`、`Rotation`、`Scale`、`Transform` のいずれかを併置すると、同じ姿勢に二つの正本ができるため `SYSGEN045` を報告します。

同じゲームの ECS スナップショットは、`Logical64`、`Logical128`、`Logical192` の間で復元できます。生成器がエンジンの `Logical.Vector3` を識別し、他のコンポーネント、保存メンバー、アーキタイプが一致するときに読み込みます。各座標は復元先で最近接偶数丸めし、ベクトルと四元数の長さの二乗は元の固定精度で照合してから再計算します。成功時の `EcsSnapshotRestoreResult.ValuesRounded` で、保留セルを含む保存済み数値が丸められたかを確認できます。保存値や再計算結果が範囲を超えた場合、対象ワールドへの変更を適用する前に失敗を返します。

新規の ECS スナップショットはバージョン 3 の MessagePack で保存します。コンポーネントのメンバーは MessagePack の値として記録し、128 ビット整数などの数値には精度を保つ拡張表現を使います。バージョン 2 のセーブも読み込めます。同じ状態を新形式で保存しても状態ハッシュは一致します。

### ECS から入力マップを切り替える

入力マップは `[InputActions]` の構造体で宣言します。たとえばメニュー用の構造体は `[InputActions(Priority = 100, InitiallyActive = false)]` とし、メニュー Entity に `CSharpGameEngine.Components.Input.InputContext` を付けて `Name` に入力構造体の完全修飾名、`Active` に `true` を設定します。複数のマップで同じキーを使うと、優先度が高いマップが入力を受けます。

同じマップを指定する有効な Entity が複数ある場合、いずれかの `Active` が `true` ならマップが有効になります。指定する Entity がなくなると宣言時の状態に戻ります。切り替えで無効になったアクションは、次の入力処理で `ContextChanged` としてキャンセルされます。すでに押されているキーから新しい押下イベントは生成しません。

ゲーム側の設定画面からキーを変更する場合は `EngineHost.TryRebindInput` を使います。最初のフレームで入力マップが初期化された後に `TryLoadInputBindings` で保存済みの MessagePack を適用でき、`SaveInputBindings` で設定をバイト列にできます。保存先はゲームが選びます。壊れたファイルや無効な割り当ては適用されません。保存された設定に含まれないアクションは宣言時の割り当てへ戻ります。

シーンの `StaticMeshCollider` に `CollisionMeshPath` を指定すると、描画とは別の GLB または glTF を衝突、ポインターのレイ照会、ナビメッシュ生成に使います。`Assets/` から始まるプロジェクト相対パスを指定し、描画モデルと同じローカル原点、軸、縮尺で作成します。項目が空のシーンと既存のシーンは、同じノードの `StaticMesh.AssetPath` を使います。

描画用の相対位置は `Engine<T>.TryProjectPositionRelativeTo<TMath>` で取得できます。原点には Entity の位置と同じ参照座標系にある座標を渡します。ECS に保存された位置から原点を引いてから単精度に丸めます。固定小数点の差が保存型からあふれる場合は、整数を拡張してから描画用の座標へ変換します。

`Engine<T>.TryGetTransform` と `TrySetTransform` で、ECS に登録済みの同じ型の姿勢を読み書きできます。読み取りは位置・回転・スケールと参照座標枠を返します。枠を持たない `Space<T>.Transform` はルート枠で扱い、`Entities.Transform` は保持している枠を返します。更新は既存の枠内で行い、位置コンポーネントだけの Entity に姿勢を追加する場合は通常の ECS 操作を使います。

`Space<T>.TryCreateAffineTransform<TMath>` は型付き姿勢を、点・方向の変換と合成に使えるアフィン変換にします。変換は拡縮、回転、並進の順です。方向には並進を適用しません。二つの変換を合成する `TryThen<TMath>` は、非一様な拡縮と回転の組み合わせで生じるせん断も保持します。従来のゲーム用 `LogicalAffineTransform` も同じ演算を使います。

`Rendering<T>.TryCreateCameraRelativeMatrix<TMath>` は、同じ参照座標枠にそろえたアフィン変換とカメラ原点から描画行列を作ります。位置差を元の精度で求めたあと、基底軸と相対位置を単精度で出力します。カメラの向きはビュー行列、対数深度と対数 HDR は後段の既存の描画経路で適用します。

並進だけの参照座標枠をまたぐ場合は、カメラ枠での物体の絶対位置が値域を超えても、枠の並進とカメラ原点をワイド固定小数点で差し引きます。描画ではその相対値を単精度へ直接変換するため、相対位置も `Logical` の値域を超える場合に、単精度で表せる値を描画へ渡せます。

球の接触と連続衝突判定では、論理空間の変位から `Space<T>.TryLengthAndDirection<TMath>` で長さと方向を求めます。微小な変位は最大成分を単位にしてから二乗し、方向も同じ単位で計算します。零変位の方向はゼロで、長さが型の範囲を超えると計算は失敗します。

## テストの実行

```powershell
dotnet test AIGameEngine.slnx --settings test.runsettings
dotnet test AIGameEngine.Tests --settings test.runsettings -p:CgeFixedBits=192
dotnet test AIGameEngine.Tests --settings test.runsettings --filter "Category=Unit"
dotnet run --project AIGameEngine.Studio.Probe
dotnet run --project AIGameEngine.Studio.Probe -- --language
dotnet run --project AIGameEngine.Studio.Probe -- --asset-reimport
dotnet run --project AIGameEngine.Studio.Probe -- --asset-references
dotnet run --project AIGameEngine.Studio.Probe -- --component-forms
python -B tests/mcp_smoke.py --assets G:\GitHub\CSharpGameEngine\Templates
python -B tests/mcp_smoke.py --assets G:\GitHub\CSharpGameEngine\Templates --build --play
```

`AuthoringTests` は元ファイルの監視を、Blender と同じ一時ファイルからの置き換え保存で確かめます。`--asset-reimport` は Blender を使わずに glTF を書き換え、Studio を閉じていた間の保存と、開いている間の保存が自動で取り込まれることを画面から確かめます。`--asset-references` は配置済みのメッシュの名前を元ファイルで変え、確認待ちの表示、提案どおりの置き換え、「変更しない」の扱いを確かめます。`--component-forms` は割り当て表とパーティクルの欄で値を変え、変えた項目だけが保存されることと、範囲外の値を保存しないことを確かめます。プレビューの点が共通の計算と同じ時刻・並び順で描かれることも確かめます。`AuthoringTests` の `ParticleSimulation` は、共通にした計算が以前のゲーム側の式とビット単位で一致することを確かめます。

MCP 試験は独立した保存先でサーバーを起動します。4種それぞれで新規作成、ファイル編集、古いリビジョンでの保存拒否、シーンのメンバー変更を確認します。`--build --play` を指定すると各ゲームをコンパイルし、実行レポートのフレーム数と PNG を検査します。
