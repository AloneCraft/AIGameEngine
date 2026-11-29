# FirstPerson コースの対象環境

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
