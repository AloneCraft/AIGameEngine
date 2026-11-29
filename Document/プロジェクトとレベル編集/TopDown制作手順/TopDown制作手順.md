# TopDown の最初の制作手順

Studio の名前付きコントロールから、テンプレート作成、起動レベル選択、プリミティブと Box Collider の追加、インスペクターでの R 軸の位置変更、保存、再読込、Windows ゲーム実行を順に実行します。初回検証では隔離プロジェクト `TopDown Pickup` を使います。

```powershell
$env:CGE_GRAPHICS_ADAPTER = 'hardware'
$env:CGE_D3D12_DEBUG_LAYER = '1'
$env:CGE_AUTOMATION_FRAMES = '60'
$env:CGE_AUTOMATION_INPUT = 'MouseLeft@4-45'
$env:CGE_AUTOMATION_CURSOR = '0.27,0.54'
$env:CGE_AUTOMATION_REPORT = Join-Path (Get-Location) ('.artifacts/verification/topdown-creation-' + [guid]::NewGuid() + '.json')
dotnet run --project tests/StudioDesktopProbe -- --topdown-creation-ui
```

自動プレイでは指定したフレーム範囲にマウス入力を渡し、追従カメラの対象が水平移動したことを実行結果から確認します。

プロジェクト作成時はテンプレート内の `bin`、`obj`、`.vs`、`.cge` を探索から除きます。Windows 版 Studio の隔離試験では、TopDown の作成用フォルダーができてから最初のファイルが書かれるまで、変更前は約3分を要し、変更後は同じ秒内に書き込みが始まりました。両方の生成先の34ファイルが、相対パスと SHA-256 で一致しました。[テンプレート生成](../../../tools/ProjectTemplates/GameProjectGenerator.cs)・[修正後の Studio ログ](../../../.artifacts/verification/topdown-camera-light-20261129-091843/fixed-studio.log)

- [操作試験](../../../tests/StudioDesktopProbe/TopDownSceneProbe.cs)
- [Studio の作成・保存・再読込](../../../Studio.Desktop/StudioPage.xaml.cs)
- [Studio の実行ボタン](../../../Studio.Desktop/StudioPage.Run.cs)

## 保存直後の再読込

Uno がインスペクターのテキスト欄の初期値を遅れて通知すると、保存直後にも破棄確認が開いていました。テキスト欄では前回の通知時の値と現在値を比較し、値が変わった場合に未保存扱いにします。回帰試験では位置を変更して保存し、破棄確認なしで再読込できること、保存した位置と Box Collider がシーンに残ることを確認します。

- [インスペクターの入力変更検出](../../../Studio.Desktop/StudioPage.Inspector.cs)

## 確認結果

TopDown の通路をふさぐ壁は「床を追加」でボックスを作り、「ボックス Collider を追加」してから、インスペクターで位置、描画スケール、`Collider.HalfExtents` を編集します。静的なボックスの `HalfExtents` は衝突形状の半寸法なので、表示と同じ大きさの壁には描画スケールの半分を入力します。保存後は Studio の「実行」で、壁へ向かう操作と壁に沿う操作を試せます。

`--topdown-creation-ui` に環境変数 `STUDIO_TOPDOWN_WALL=1` を加えると、配置した箱を `R=3, U=2, F=0`、寸法 `1 × 4 × 6 m` の壁に編集します。Windows D3D12 で `CGE_AUTOMATION_INPUT='D@10-29;W@33-45'` を50フレームずつ再生しました。壁が移動経路にある場合、D を押して `R=2.079 m` で止まり、W に切り替えると R を保ったまま壁の端 `F=3 m` を越えました。比較条件では追加物を離れた位置に置き、同じ D 入力で `R=14.15 m` まで進みました。両条件で D3D12 デバッグ層のエラーは0件です。[比較結果](../../../.artifacts/verification/topdown-authored-wall-20261129-132518/result.json)・[Studio の操作ログ](../../../.artifacts/verification/topdown-authored-wall-20261129-132518/wall-utf8.log)

同じ保存済みシーンを .NET SDK で WebGPU 向けに発行し、Edge の NVIDIA 実 GPU で確認しました。D と W をそれぞれ 72 固定ティック入力すると、D で Windows 試験と同じ R=2.079 m で止まり、W で R を保ったまま壁の端を越えて F=5.25 m まで進みました。壁の R 座標だけを 128 m に変えた比較条件では、同じ D 入力で R=4.95 m まで進みました。壁ありの実行では固定ティックの処理上限を超えた診断が1件あったため、この試験の判定は衝突と移動に限ります。[WebGPU の比較結果](../../../.artifacts/verification/topdown-webgpu-wall-20261129-141900/result.json)

Studio の設定パネルから新規 TopDown を作り、起動レベルにプリミティブと Box Collider を追加しました。R 軸の位置変更を保存し、破棄確認なしで再読込したあと、上部の「実行」から Windows 版を起動しました。RTX 4060 Ti で 60 フレームを表示し、キャラクターの論理位置がマウス入力で変化しました。Direct3D 12 のデバッグレイヤーでエラーは 0 件でした。WARP を指定した初回試行は自動プレイの時間内に描画結果を取得できず、ハードウェア描画による一連の試験で確認しました。

`dotnet run --project tests/StudioDesktopProbe -- --topdown-camera-light-ui` では、起動レベルの `DirectionalLight` の `Lux` を 6 から 9 に、キャラクターシーンの `TopDownCamera` の `FovY` を 0.09067 から 0.12 に変更しました。保存前にディスクのシーンが変わらず、保存後に別のシーンを開いて戻ると、同じ Entity の入力欄と保存ファイルに変更値が残りました。[カメラとライトの編集ログ](../../../.artifacts/verification/topdown-camera-light-20261129-091843/nested-studio.log)

Studio の編集前後のプロジェクトを別々にビルドし、RTX 4060 Ti の Direct3D 12 でどちらも30フレームを描画しました。デバッグ層のエラーは両方とも0件でした。生成された ECS シーンは、照度 6 と 9 lx、垂直画角約 32.64° と 43.20° を持っていました。1280×720 の画面で中央の青い台座の幅は 590 px から 436 px となり、変更した画角から求めた投影比と一致しました。TopDown の自動露出を使ったため、この比較で照度単独の画面輝度の変化は判定していません。[ビルド入力の照合](../../../.artifacts/verification/topdown-light-camera-play-20261129-093331/inputs.json)・[投影比の測定](../../../.artifacts/verification/topdown-light-camera-play-20261129-093331/comparison.json)・[編集前](../../../.artifacts/verification/topdown-light-camera-play-20261129-093331/before.png)・[編集後](../../../.artifacts/verification/topdown-light-camera-play-20261129-093331/after.png)

- [Windows ゲームの結果](../../../.artifacts/verification/topdown-first-production-loop/studio-game-hardware.json)
- [Windows ゲームの最終フレーム](../../../.artifacts/verification/topdown-first-production-loop/studio-game-hardware.png)
