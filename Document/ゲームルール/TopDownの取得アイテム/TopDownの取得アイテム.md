# TopDown の取得アイテム

既存の TopDown から作成する派生ゲームです。キャラクターを動かし、10 点と 25 点のアイテムを拾います。クリックやタップで目的地を指定でき、WASD・矢印キー・左スティックは共通の移動アクションでワールドの R・F 方向へ直接歩かせます。ポインターの押下中はそちらの操作を優先します。取得範囲は同じ基準フレーム内で、アイテム中心から各軸 1 論理単位です。取得後にアイテムが消え、画面左上の得点を更新して効果音を再生します。

ゲーム状態は生成 ECS のコンポーネントに保持します。アイテムの得点と取得済み状態はアイテムにあり、合計はレベルルートにあります。キャラクターが復活してもレベル内の合計が維持される配置です。固定ティックの物理処理後に論理座標を比較し、同じアイテムを再度処理する前に取得済みを記録します。画面表示は合計を参照します。効果音は TopDown に同梱の着地音を利用しています。

シーンに配置する NPC は `PickupNpcDestination` に設定した論理座標まで、Navigation とキャラクターモーターで移動します。取得時はアイテムと同じ基準フレームに `ParticleBurst` を生成し、8個の球形パーティクルが拡散しながら消えます。保存済みの取得情報を復元するときは、アイテムを消して進行状態だけを戻します。

シーンに直接置く場合は、デスクトップ版またはブラウザー版 Studio のシーン階層で「パーティクルを追加」を押します。シーンのルートの下に `Particle Burst` が作成され、初期位置は `R=0, U=1, F=0` です。移動や設定の変更後にシーンを保存します。デスクトップ版ではインスペクターの `ParticleBurst` を開いてプレビューの「再生」で動きを確認できます。ゲームでは、この Entity が生成されてから最初の固定ティックで一度だけ放出します。[追加処理](../../../Authoring/SceneEditing.cs)・[配置のテスト](../../../tests/AuthoringTests/SceneEditing.cs)

デスクトップのヘッドレス操作試験 `--component-forms` で、新規配置、選択、保存と、既存エミッターの44フレームのプレビューを確認しました。別の操作試験 `--topdown-particle-ui` では、新規 TopDown の起動レベルにシーン階層からエミッターを置いて保存し、Studio の「実行」から Windows 版を起動しました。無入力で120フレームを描画し、粒子の寿命後に描画オブジェクト数が65から57になりました。D3D12 デバッグ層のエラーは0件です。再現時は下のコマンドから入力再生を外し、`--topdown-particle-ui` を指定します。[プレビューの操作ログ](../../../.artifacts/verification/studio-particle-authoring-20261129-123859/studio-final-utf8.log)・[実行までの操作ログ](../../../.artifacts/verification/topdown-studio-burst-20261129-125112/studio-utf8.log)・[Windows の描画結果](../../../.artifacts/verification/topdown-studio-burst-20261129-125112/game.json)

ブラウザー版 Studio の Debug ビルドを隔離した Edge で起動し、TopDown のシーン階層で「パーティクルを追加」を押しました。追加直後の OPFS のリビジョンは変わらず、「保存」で新しいリビジョンになり、新しい Entity の ID、論理座標と粒子数8を読み取れました。[ブラウザーの保存結果](../../../.artifacts/verification/topdown-studio-burst-20261129-125112/browser-result.json)・[保存後の画面](../../../.artifacts/verification/topdown-studio-burst-20261129-125112/browser-saved.png)

ブラウザー版 Studio でエミッターを追加・保存し、「WebGPU で実行」から標準のローカル .NET SDK ビルドホストに渡しました。OPFS の保存、ビルド入力、発行済みのシーンは同じ SHA-256 でした。発行されたゲームを Edge の NVIDIA 実 GPU で起動すると、生成型 ECS が8個を放出し、8個すべてが移動して固定ティック42で消えました。WebGPU のメインパスでは65件から57件に描画数が戻りました。固定ティックの処理上限超過は1件ありました。[Studio からの統合試験](../../../.artifacts/verification/browser-studio-emitter-20261129-144738/result.json)

## 検証手順

リポジトリ直下の PowerShell で実行します。プローブは検証専用のゲームを作り、シーンを保存して Studio の実行ボタンから Windows 版を起動します。

```powershell
$env:CGE_GRAPHICS_ADAPTER = 'hardware'
$env:CGE_D3D12_DEBUG_LAYER = '1'
$env:CGE_AUTOMATION_FRAMES = '240'
$env:CGE_AUTOMATION_INPUT = 'VK_0D@2-3;MouseLeft@4-45'
$env:CGE_AUTOMATION_CURSOR = '0.27,0.54'
$run = '.artifacts/verification/topdown-pickup-' + [guid]::NewGuid()
$env:CGE_AUTOMATION_REPORT = Join-Path (Get-Location) ($run + '.json')
$env:CGE_AUTOMATION_CAPTURE = Join-Path (Get-Location) ($run + '.png')
dotnet run --project tests/StudioDesktopProbe -- --topdown-pickup-ui
```

壁と取得物を同じレベルで確かめる場合は、上のコードブロックの最後の dotnet run の直前に次を追加します。

```powershell
$env:STUDIO_TOPDOWN_WALL = '1'
$env:CGE_AUTOMATION_INPUT = 'VK_0D@2-3;D@10-29;W@33-50'
$env:TOPDOWN_PICKUP_SAVE = Join-Path (Get-Location) ($run + '.msgpack')
```

この手順は Studio のインスペクターで Box Collider 付きの壁を作り、端を回った先に再利用部品から取得物を二つ配置します。保存後に再読込し、壁と取得物の階層が復元されたことを確認してから Studio の実行ボタンで起動します。初回は取得済みデータのない保存先を指定します。

Windows D3D12 では、D の入力で R=2.079 m で止まり、W の入力で R を保ったまま壁の端を回り、取得物二つで結果画面に35点が表示されました。同じ DLL と入力で再起動すると、タイトルに35点と取得済み状態が戻り、得点の再加算や MessagePack の書き換えはありませんでした。音声の再生開始は取得時19回、取得済みでの同じ操作は17回でした。初回と再起動で各240フレームを描画し、D3D12 のデバッグ層のエラーは両方0件でした。[Windows の統合試験](../../../.artifacts/verification/topdown-wall-pickup-20261129-143151/result.json)・[結果画面](../../../.artifacts/verification/topdown-wall-pickup-20261129-143151/game.png)


同じ Windows レベルで、生成型 ECS のアニメーション状態と描画用の骨格を計測しました。移動前は速さ0の `Idle`、入力後は歩行・走行のブレンドを使う `Move`、入力解除後は速さ0の `Idle` に戻りました。89関節の描画用パレットは移動状態の21フレームでそれぞれ異なりました。このプレイでも結果は35点で、240フレームの D3D12 デバッグ層のエラーは0件でした。[アニメーションの実行結果](../../../.artifacts/verification/topdown-wall-pickup-20261129-143151/locomotion/result.json)

同じ保存済みレベルを .NET SDK で発行し、Edge の NVIDIA 実 GPU でプレイしました。D で R=2.079 m に止まり、W で同じ R を保って壁の端を越えました。取得音を2回再生し、結果画面と再読込後のタイトルに35点を表示しました。発行されたシーンは Studio の保存内容と同じ SHA-256 を持ち、ブラウザーの進行データを復号した MessagePack は Windows と同じ5バイトでした。この試験では固定ティックの処理上限超過が1件ありました。[WebGPU の統合試験](../../../.artifacts/verification/topdown-wall-pickup-20261129-143151/webgpu/result.json)

同じ WebGPU 発行物で、ブラウザーが送るタッチだけでも壁を回り込み、取得音2回、35点、再読込後の復元を確認しました。1280×720 では画面内の `(60.668%, 41.983%)`、`(26.043%, 29.036%)`、`(21.474%, 24.310%)` を順に2秒ずつ長押ししました。過去の Android 記録と同じ描画比率の1020×1540では、狭い視野に合わせ、画面内の経由点へタッチを動かしました。固定座標は1280×720の試験条件です。[横長と縦長のタッチ試験](../../../.artifacts/verification/topdown-wall-pickup-20261129-143151/webgpu/touch-route/result.json)

Android Vulkan でも同じシーンの署名付き Release APK を実機で起動しました。1200×1920 の画面で3回のタッチ長押しを再生すると、壁の先で取得物2つを回収して35点になりました。取得音の再生開始は2回で、再起動後に35点と取得済み状態を復元しました。再起動後の取得音の再生開始は0回で、試験後にインストールしたアプリの削除を確認しました。[実機試験の結果](../../../.artifacts/verification/topdown-wall-pickup-20261129-143151/android-progress/audio-current-20261129-220327/physical/receipt.json)

Windows では移動入力で各アイテムを 1 回ずつ取得し、ログの合計が 10 から 35 に増えました。撮影した画面に `Score 35` が表示され、描画オブジェクトは 2 個減りました。同じ成果物でマウス入力を外したときは取得がなく、描画オブジェクト数も維持されました。同じマウス入力に対するキャラクターの位置は、取得物がない TopDown と全フレームで一致しました。音声の再生開始は取得物なしの 5 件から 7 件に増えました。両条件の Direct3D 12 のエラーは 0 件でした。 Studio で新規作成する再現試験でも、保存したシーンを通常の「実行」から起動し、55 フレームとアイテム二つの消滅を確認しました。

新しい検証では、描画レポートに隣接する `.pickup.log` を読みます。`npc-route` と `npc-arrived` を照合し、途中の描画オブジェクト数の増加、`pickup-particles-active`、寿命終了後に取得物2個分だけ減少した状態を確認します。[NPC 座標でのナビメッシュ経路検索](../../../.artifacts/verification/topdown-npc-particles/route-query.json)

Studio で保存したゲームを実行ボタンから起動し、RTX 4060 Ti で240フレームを確認しました。完全な経路を取得した NPC が目的地で停止し、プレイヤーは2つのアイテムを取得して35点になりました。粒子が移動したことを ECS で記録し、描画オブジェクトは開始60、粒子の描画中67、終了時58でした。Direct3D 12 のエラーは0件です。この変更を含むゲームの Android 実機での再生は未確認です。[実行結果](../../../.artifacts/verification/topdown-npc-particles/result.json)・[パーティクルの画面](../../../.artifacts/verification/topdown-npc-particles/particles.png)・[最終画面](../../../.artifacts/verification/topdown-npc-particles/studio-game.png)

SDK dev.208 の WebGPU 版を Edge の NVIDIA ハードウェアアダプターで実行し、マウスで取得物を2個回収しました。NPC は完全経路を取得し、目的地の 0.25 m 以内で移動指示を終了しました。取得パーティクルは生成後に ECS 上の位置が変化しました。同じプレイで取得音の再生開始2回、結果画面の35点、再読込後の35点と同じ MessagePack データを確認しました。NPC と粒子の判定には検証時だけ有効にした ECS の診断を使用しました。[実行結果](../../../.artifacts/verification/webgpu-npc-pickup-20261129-105722/result.json)

Windows の入力再生では、ゲームパッド入力だけで設定を開き、取得音をオフにして開始し、左スティックで R 方向へ約7.1 m 移動しました。スティックを倒したまま Start でポーズすると、固定ティックと位置が止まり、再開後に移動が続きました。D キーの別試験でも同じ R 方向への移動を確認しました。[入力の回帰試験](../../../.artifacts/verification/topdown-gamepad/windows-final/result.json)・[ゲームパッドの位置記録](../../../.artifacts/verification/topdown-gamepad/windows-final/gamepad.json)・[D キーの位置記録](../../../.artifacts/verification/topdown-gamepad/windows-final/keyboard-move.json)

同じ移動アクションを含む WebGPU 版を Edge の実 GPU で実行し、タッチ設定と既存のクリック移動、35点の取得・復元を確認しました。Android Vulkan 版の署名付き APK も生成しました。実機は消灯してロック画面が出ているため、この APK の起動・操作は未確認です。[WebGPU の回帰試験](../../../.artifacts/verification/topdown-gamepad/webgpu-result.json)・[Android の APK 記録](../../../.artifacts/verification/topdown-gamepad/android-result.json)

[Studio のデバッグ](../Studioのデバッグ/Studioのデバッグ.md)、[ポーズ・進行保存](../TopDownの進行保存/TopDownの進行保存.md)、[対象環境での実行](../TopDownの対象環境/TopDownの対象環境.md) の確認結果は各機能の文書を参照してください。

- [ゲームコード](../../../tests/StudioDesktopProbe/Fixtures/TopDownPickup.cs.txt)
- [Studio の操作試験](../../../tests/StudioDesktopProbe/TopDownSceneProbe.cs)
- [取得時のログ](../../../.artifacts/verification/topdown-pickup/move.log)
- [取得後の画面](../../../.artifacts/verification/topdown-pickup/move.png)
- [静止時の対照データ](../../../.artifacts/verification/topdown-pickup/idle.json)
- [取得物なしで同じ入力を与えた対照データ](../../../.artifacts/verification/topdown-pickup/baseline-move.json)
- [Studio の実行ボタンから起動したゲームの計測](../../../.artifacts/verification/topdown-pickup/studio-source.json)
- [同じ試験の最終画面](../../../.artifacts/verification/topdown-pickup/studio-source.png)
