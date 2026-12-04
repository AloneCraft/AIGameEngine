# FirstPerson コースの対象環境

[Android の復帰後の視点操作](Androidの復帰後の視点操作/Androidの復帰後の視点操作.md)では、ホーム復帰後の HUD と進行を保ったまま、右側のタッチ入力で周囲を見回して出口へ進めることを確認します。

Studio の作成・編集・保存・再読込を通ったゲームをターゲットごとにコピーして Release ビルドします。最終レベルの SHA-256 は `684eba24c785711519999a57cb746d76f8e0264edd1da6312962d07c07c89ca5` です。タブ復帰時に移動入力が残る問題を修正したゲーム SDK dev.209 を使用しました。モデル変換の入力は既存 FirstPerson と29件すべて一致し、両ターゲットで同一のコンパイル済みモデル索引をパッケージへ組み込みました。

## Windows Direct3D 12

最終レベルを SDK dev.209 の Windows x64 Debug でビルドしました。モデル変換の29入力が対照ゲームと一致したため、dev.208 で変換済みの132ファイルを再利用し、シーン、ゲームコード、距離場とシェーダーを dev.209 で生成しました。実プレイでは専用のセーブフォルダーを使い、ウィンドウのゲーム入力にフレーム単位で WASD を渡しました。

| 操作 | Windows で観測した結果 |
|---|---|
| A を取得して終了し、別プロセスで再開 | HUD は `1/2`、MessagePack は `93 01 01 C2`。同じプロセスで N を押すと未取得、L を押すと再び取得済みの HUD に戻りました。[A 取得時の画面](../../../.artifacts/verification/round2/win-checkpoint-a.png)・[N と L の各フレーム](../../../.artifacts/verification/round2/win-resume-reset-resume.json) |
| 再開して B と出口へ進む | 出口通過の画面に `Checkpoints 2/2` と `Exit reached` が表示され、セーブは `93 01 03 C3` になりました。[出口通過の画面](../../../.artifacts/verification/round2/win-resume-finish.png) |
| 新規状態から A を迂回し、B → 閉じた出口 → A → 出口 | B だけのセーブは `93 01 02 C2`。扉に向けて W を押し続けたフレーム27～32で R は `8.459006` に留まり、振り返って A を取得した後に出口を通過しました。[B 先行](../../../.artifacts/verification/round2/win-checkpoint-b-narrow.json)・[扉の前後の座標](../../../.artifacts/verification/round2/win-ba-closed-open.json) |
| A に進んで接触し続け、取得済みのセーブから同じ動作を繰り返す | 28フレームすべてで位置が一致しました。初取得時の音声要求・再生開始は3件ずつ、取得済みの再進入では2件ずつでした。[初取得](../../../.artifacts/verification/round2/win-first-contact.json)・[再進入](../../../.artifacts/verification/round2/win-reenter.json) |

実行レポートは各試行で `d3d12Errors=0`、D3D12 デバッグレイヤーは無効でした。A の柱の中心付近に立ち止まった画面では、HUD は表示されますが目の前の形状が画面を覆います。

## WebGPU

最終版を NVIDIA のハードウェアアダプターを使う隔離 Edge で実行しました。W で地点 A を取得し、K で保存、N で新規、L で復元し、続けて地点 B と出口まで歩きました。HUD は `0/2 → 1/2 → 0/2 → 1/2 → 2/2 Exit open → 2/2 Exit reached` と変化し、ページ再読込後も完了状態を表示しました。WebAudio の再生開始時に PCM を専用 WAV と照合し、一致する再生を2回確認しました。タブ復帰後の計測区間で23フレームを描画し、継続移動は検出されませんでした。[最終版の発行ログ](../../../.artifacts/verification/round2/final-browser-build.log)・[プレイ結果と PCM 指紋](../../../.artifacts/verification/round2/final-browser-play.log)・[再読込後の画面](../../../.artifacts/verification/round2/webgpu-GFTo2b/frame.png)

再現コマンドは `node tests/browser_game_smoke.mjs <発行先のwwwroot> <Edge実行ファイル> <証跡フォルダー> game --hardware --keyboard-move --switch-tab --checkpoint-course --checkpoint-wav=<専用WAV>` です。プレイの検証範囲は地点 A → B の順序です。

タブ切り替えは W を押した状態で実際に別のタブを開き、戻った後にキーを離す前の描画パケットを比較します。復帰後の継続移動と、描画フレームの継続を個別に判定します。[不具合の比較結果](../../グラフィック/一人称カメラのメッシュ表示/一人称カメラのメッシュ表示.md)

## Android Vulkan

最終版の `CgeBuildAndroidVulkan` Release ビルドが成功しました。APK は 42.98 MiB、SHA-256 は `1e68fb7d25f7027a9722a7341b549b4f9ad0afb0c26b3e581115faf7c67d4a6e` で、v2・v3 署名を検証しました。ローカルの OpenJDK のバージョン判定で既知の XA0033 警告が出ています。[ビルドログ](../../../.artifacts/verification/round2/final-android-build.log)・[署名の結果](../../../.artifacts/verification/round2/final-android-signature.log)

無線 ADB で KFTUWI に接続し、最終 APK をインストールして Vulkan のフレーム提示を確認しました。タッチで左の仮想スティックを前に倒すと、2回目の移動後に HUD が「Checkpoints 1/2」、3回目には「Checkpoints 2/2」になりました。ホームへ移動して復帰した直後には「2/2」「Exit open」が表示されました。このキャプチャの3D領域は暗く、その後の移動でゲーム画面の描画と「Exit reached」を確認しました。強制終了後の新しいプロセスでも「2/2」「Exit reached」が復元されました。[HUD の比較](../../../.artifacts/verification/round2/course-android-02/hud-comparison.png)・[ホーム復帰直後](../../../.artifacts/verification/round2/course-android-02/course-after-resume.png)・[出口通過](../../../.artifacts/verification/round2/course-android-02/course-forward-8.png)・[再起動後](../../../.artifacts/verification/round2/course-android-02/after-restart.png)

Android の音声ログでは A の割当先と B の割当先の再生開始を各1回記録しました。終了後に検証アプリをアンインストールし、ADB のパッケージ一覧でも対象が消えたことを再確認しました。端末の試験範囲は A → B の順序です。[実機の署名済み APK・音声・削除の記録](../../../.artifacts/verification/round2/course-android-02/receipt.json)・[Android 試験](../../../tests/StudioDesktopProbe/verify_topdown_android.py)

## 三巡目の素材入りコース

Windows Direct3D 12 の実機 GPU（RTX 4060 Ti、デバッグレイヤー有効）でコースを起動し、アナログ入力を半分から最大へ変えてから離しました。165 フレームの観測で、歩行クリップの重みは最大 0.910、走行クリップの混合と停止後の待機への復帰を確認しました。取得・出口通過後のセーブは `93 01 03 C3`（2地点取得・出口通過）で、D3D12 のエラーは 0 件でした。[実行ログ](../../../.artifacts/verification/lv2-materials/20261130-050056/WindowsPlayback/runtime.json)・[クリップの重み](../../../.artifacts/verification/lv2-materials/20261130-050056/WindowsPlayback/locomotion.csv)

同じ保存済みコースの WebGPU 版を、隔離した Edge と NVIDIA のハードウェアアダプターでプレイしました。A を取得し、K で保存、N で新規、L で復元してから、B と出口へ進みました。終了状態は再読込後も `Checkpoints 2/2` と `Exit reached` でした。A の取得音を元の WAV の PCM と照合し、該当する再生開始は初回の1回でした。キーを押したまま別タブへ移動して復帰した区間では13フレームを描画し、復帰後に移動が残らないことを確認しました。[WebGPU の操作と音声の記録](../../../.artifacts/verification/lv2-materials/20261130-050056/browser-run.log)

Android Vulkan は同じコースを Release でビルドしました。初回は .NET Android のアーカイブ作成で一時ファイルのリネームが失敗しました。実機検証用の形式を `AndroidPackageFormats=apk` に指定したビルドで署名済み APK が生成され、v2・v3 署名を検証しました。[APK のビルドログ](../../../.artifacts/verification/lv2-materials/20261130-050056/android-apk.log)・[署名の検証](../../../.artifacts/verification/lv2-materials/20261130-050056/android-signature.log)

Android 実機の Vulkan ログで起動時と再起動後のフレーム提示を確認しました。画面の HUD は `0/2 → 1/2 → 2/2 / Exit open → Exit reached` と進み、ホーム画面からの復帰後も取得済み状態を維持しました。プロセスを再起動しても `2/2 / Exit reached` が復元されました。起動・復帰の一部のキャプチャでは 3D 領域が暗く、出口のキャプチャでは緑色の形状が画面を覆いました。今回の確認範囲は描画経路、進行、音声と後処理です。[Vulkan 起動ログ](../../../.artifacts/verification/lv2-materials/20261130-050056/AndroidFinal/first-vulkan.log)・[出口通過](../../../.artifacts/verification/lv2-materials/20261130-050056/AndroidFinal/course-forward-8.png)・[再起動後の HUD](../../../.artifacts/verification/lv2-materials/20261130-050056/AndroidFinal/after-restart.png)

初回の試験では終了時のログだけでは取得音の記録を拾えませんでした。同じ APK の診断再走では A・B の再生開始を各1回記録しました。検証スクリプトを操作直後のログを時刻付きで保持する方式に変更し、本試験でも A の取り込み WAV と B の既存 WAV の再生開始を各1回確認しました。試験終了後は検証アプリをアンインストールし、ADB のパッケージ一覧に表示されないことを再確認しました。[初回試験の記録](../../../.artifacts/verification/lv2-materials/20261130-050056/AndroidPlayback/receipt.json)・[音声ログ](../../../.artifacts/verification/lv2-materials/20261130-050056/AndroidFinal/course-audio-15081.log)・[最終試験の結果](../../../.artifacts/verification/lv2-materials/20261130-050056/AndroidFinal/receipt.json)

### 起動・復帰時の描画とコース完了

Android Vulkan は、各フレームのシーンが提供する大気色を対数 HDR で背景へ書きます。通常描画と単一フレームの診断で同じ変換を使います。ホーム画面への移行中はゲームの更新を停止し、復帰時には同じ ECS とカメラから Vulkan の描画を再開します。停止時間は復帰後の物理・移動時間に加えません。[Vulkan の背景処理](../../../src/Runtime/Android/AndroidVulkanSurfaceProbe.Draw.cs)・[Android のゲームループ](../../../src/Runtime/Android/AndroidGameHost.cs)

FirstPerson のチェックポイントコースは、出口を通過した時点で移動・ジャンプ入力を止め、視点操作を受け付けます。出口から直進を続けると、ステージ端の既存の緑色の円筒にカメラが接近して視界を覆うためです。「新規」「続きから」で再び移動できます。完了状態の MessagePack 保存形式は従来どおりです。[出口の判定](../../../Templates/FirstPerson/Gameplay/CheckpointCourse.cs)・[移動と視点の入力](../../../Templates/FirstPerson/Gameplay/PlayerControls.cs)

2026-12-02 に KFTUWI で同じ保存済みレベルとキャラクター設定を再検証しました。コース開始時とホーム復帰直後の画面上部の採取点で、黒の割合は各 100% から 0% になりました。出口通過後の8回目の前進入力では、画面の緑の割合が 77.6% から 32.3% になりました。修正後は4～8回目の前進入力で同じ出口の構図を保ちました。ホーム復帰の前後で `2/2 / Exit open` とカメラ位置を維持し、再起動後は `2/2 / Exit reached` を復元しました。取得音は割り当てた2ファイルを各1回再生しました。試験後の ADB パッケージ一覧から検証アプリが消えたことも確認しました。[前後の実機画像](../../../.artifacts/verification/android-firstperson-visibility-20261202/android-visual-comparison.jpg)・[画面の採取結果](../../../.artifacts/verification/android-firstperson-visibility-20261202/viewport-comparison.json)・[実機の記録](../../../.artifacts/verification/android-firstperson-visibility-20261202/AndroidVerified/receipt.json)

確認用 APK は同じモデルアーカイブを使い、ARM64 Release を AOT 無効でパッケージ化しました。.NET の APK 署名工程で Java が終了コード 1 を返したため、Android SDK の apksigner で署名し、v2・v3 を検証した APK を端末で実行しました。[ビルド結果](../../../.artifacts/verification/android-firstperson-visibility-20261202/build-final.log)・[署名の検証](../../../.artifacts/verification/android-firstperson-visibility-20261202/signature.log)
