# TopDown Pickup の実行先

TopDown Pickup はソース生成された ECS で取得、得点、取得音を処理します。HUD は同じ ScreenText コンポーネントを読み、Windows はエンジンの画面描画、Android はネイティブのテキスト表示、WebGPU ブラウザー版は DOM のオーバーレイを使います。Android とブラウザーではプラットフォームのフォントを使います。タップやクリックはゲーム画面へ届きます。

進行データは [ポーズと進行保存](../TopDownの進行保存/TopDownの進行保存.md) に記載した MessagePack 形式です。ブラウザーでは配信元とディレクトリ単位の localStorage に Base64 で格納します。Studio がプロジェクトを保存する OPFS とは別のデータです。

WebGPU 版は Gamepad API の標準配列を持つゲームパッド1台を読み取ります。スティック、トリガー、フェイスボタン、ショルダーボタン、Back と Start を C# の共通入力アクションへ渡します。接続が外れたときやブラウザーのフォーカスを失ったときは、そのゲームパッドの押下と軸を解除します。既存ゲームでは Studio の SDK 更新で新しい WebGPU ランタイムを取り込めます。

Edge の実 GPU 上で、ブラウザーに標準ゲームパッドの状態を供給し、設定と音の切り替え、開始、左スティック移動、ポーズと再開を確認しました。`--pickup --standard-gamepad` で再現できます。検証はブラウザーのフォーカスを再現した環境で行いました。物理コントローラーでの操作は未確認です。[実行結果](../../../.artifacts/verification/webgpu-gamepad/result.json)・[ローカル SDK dev.202](../../../.artifacts/verification/webgpu-gamepad/sdk-result.json)・[NuGet 参照の解決結果](../../../.artifacts/verification/webgpu-gamepad/sdk-restore-result.json)

ブラウザー版 Studio の「WebGPU で実行」で、OPFS に保存した部品付き TopDown をローカルの .NET SDK ビルドホストへ渡しました。ビルド用に展開されたシーンが保存済みシーンと一致し、部品ファイルも渡ることを確認しました。Studio の実行リンクから NVIDIA の実 GPU を使う Edge でプレイし、クリック移動で二つの取得物を回収して 0 点から 35 点になりました。同じプレビューを再読込すると、タイトル画面に 35 点が戻り、MessagePack の保存内容も一致しました。発行試験にはプロジェクトの衝突メッシュも含めています。

[試験結果](../../../.artifacts/verification/browser-part-play/result.json)・[結果画面](../../../.artifacts/verification/browser-part-play/result-35.png)・[進行復元後のタイトル画面](../../../.artifacts/verification/browser-part-play/restored-35.png)

ブラウザー版 Studio のローカル実行では、Studio のポート 5128 とゲームのポート 5129 を分けます。ゲームの URL はプロジェクト名から決まるため、同じプロジェクトの再ビルドでも進行の保存先が維持されます。従来の可変ポートに保存した進行は、当時のブラウザーオリジンにあります。

Edge の試験で、ブラウザー版 Studio の「WebGPU で実行」から同じ TopDown を二度発行しました。別々のビルド用フォルダーに展開されたシーンがどちらも OPFS の保存内容と一致し、Studio に表示された実行 URL は二度とも同じでした。1 回目で取得した 35 点を、2 回目の成果物のタイトル画面で復元し、MessagePack の保存データが一致することを確認しました。ゲームの保存データは Studio の配信元からは見えず、ゲームサーバーのルートも 404 を返しました。

[連続発行と保存の試験結果](../../../.artifacts/verification/studio-rebuild-save/result.json)・[再ビルド後のタイトル画面](../../../.artifacts/verification/studio-rebuild-save/restored-after-rebuild-35.png)

Windows 向けの発行は、実行環境とデータを入れた exe 1つになります。使い方と確認結果は [Windows の1ファイルの発行](Windowsの1ファイルの発行/Windowsの1ファイルの発行.md) にまとめました。

## 検証手順

- Android は Release の CgeBuildAndroidVulkan ターゲットで署名付き APK を作成します。端末で起動し、タップで取得・HUD・効果音を確認し、アプリの再起動で得点を確認します。検証後は検証アプリを削除します。
- [Android 実機確認スクリプト](../../../tests/StudioDesktopProbe/verify_topdown_android.py)は、ロック解除済みの ADB 端末で、指定 APK の Vulkan 起動と連続描画をログに残します。複数端末がある場合は `--serial` を指定します。指定した座標を長押しする場合は `--hold X Y` を追加します。各軸はピクセルまたは `0%`～`100%` の割合で指定できます。`receipt.json` に画面サイズと実際の入力座標を保存し、途中で画面サイズが変わった場合は残りの入力を中止します。Vulkan の起動判定では、描画開始と同じプロセスで 2 フレーム以上の連続描画を確認します。証跡には操作前、各長押し後、アプリ再起動後の画像を保存します。得点と復元は画像で判定し、効果音は別途確認します。既存の同一パッケージがあると中止し、この試験でインストールしたパッケージだけを最後に削除します。
- インストール応答が途中で切れた場合は、同じ端末でパッケージの有無を確認します。端末の APK と入力 APK の SHA-256 が一致した場合に削除します。端末に接続できない場合や APK を照合できない場合は、試験記録に削除を確認できなかったことを残します。インストールの失敗自体も記録に残ります。

- 音声診断を含む APK では、長押し座標に加えて `--pickup-sound Assets/Sounds/Land.wav` を指定すると、再生 API が成功した取得音を ADB ログから照合できます。プレイ中2回、再起動後の画面取得まで0回で合格です。取得音を差し替えたゲームでは、実際に設定した WAV のパスを指定します。得点・復元は画面で、音の聴感は実機の音で確認します。[音声の診断経路](../../../src/Runtime/Windows/Audio.cs)・[正常・欠落・再起動時の余分な再生の模擬試験](../../../.artifacts/verification/topdown-android-audio-20261129-135005/mock-results.json)
- 進行診断を含む TopDown APK では、移動先を `--hold X Y` で順に指定し、`--pickup-progress` を追加します。初回のタイトルで0点、2回の取得で10点から35点、結果画面の状態が35点、再起動後のタイトルと復元ログが35点かつ取得済みビットが3であることを照合します。結果画面と再起動後の画面も保存します。取得、復元、音声の不合格時も今回インストールした APK の削除を確認します。[検証スクリプト](../../../tests/StudioDesktopProbe/verify_topdown_android.py)・[進行・取得音・削除の模擬試験](../../../.artifacts/verification/topdown-wall-pickup-20261129-143151/android-progress/mock-results.json)
- 壁と取得物を配置した同じレベルから、進行診断を含む Android Vulkan の Release APK を生成し、署名を検証しました。実 ADB を使った端末確認は `Unavailable` で、インストール前に終了しました。[署名とビルドの記録](../../../.artifacts/verification/topdown-wall-pickup-20261129-143151/android-progress/result.json)・[実 ADB の確認結果](../../../.artifacts/verification/topdown-wall-pickup-20261129-143151/android-progress/device-check/receipt.json)
- 再開後は ADB のワイヤレス検出に現在の接続ポートが現れ、直接接続できました。1200×1920 の端末で Vulkan の表示、タッチによる2個の取得、結果画面の35点、再起動後の35点と取得済み状態、アプリ削除を確認しました。初回 APK の SDK dev.208 には取得音の診断ログを出すコードがなく、再生開始回数は判定できませんでした。[初回の実機記録](../../../.artifacts/verification/topdown-wall-pickup-20261129-143151/android-progress/physical-20261129-220120/receipt.json)・[35点の結果画面](../../../.artifacts/verification/topdown-wall-pickup-20261129-143151/android-progress/physical-20261129-220120/after-input-3.png)
- SDK dev.208 に現行の音声診断3ファイルを加えた検証用 APK で再試験しました。中央をタップして開始し、画面上の `(942, 806)`、`(123, 779)`、`(180, 652)` を順に2秒ずつ長押ししました。取得音の再生開始を2回、結果画面で35点、再起動後のタイトルで35点と取得済みビット3、再起動後の取得音の再生開始0回を確認しました。試験後は ADB のパッケージ一覧で削除を確認しました。[合格記録](../../../.artifacts/verification/topdown-wall-pickup-20261129-143151/android-progress/audio-current-20261129-220327/physical/receipt.json)・[結果画面](../../../.artifacts/verification/topdown-wall-pickup-20261129-143151/android-progress/audio-current-20261129-220327/physical/results.png)・[復元画面](../../../.artifacts/verification/topdown-wall-pickup-20261129-143151/android-progress/audio-current-20261129-220327/physical/after-restart.png)

~~~powershell
python -B tests/StudioDesktopProbe/verify_topdown_android.py --apk '<署名付き APK>' --evidence '<未作成の証跡ディレクトリ>' --adb '<adb.exe>' --aapt2 '<aapt2.exe>'
~~~

- WebGPU は Release で発行し、ブラウザーのアダプター、クリック長押しによる移動、取得、HUD、音声再生開始、保存内容、再読込後の HUD を確認します。

~~~powershell
node tests/browser_game_smoke.mjs '<発行先の wwwroot>' '<Chromium の実行ファイル>' '<証跡ディレクトリ>' topdown --hardware --pickup
~~~

- [Android の HUD 実装](../../../src/Runtime/Android/ScreenTextView.cs)
- [ブラウザーの HUD 実装](../../../src/Runtime/Browser/wwwroot/game.js)
- [ブラウザーの実行試験](../../../tests/browser_game_smoke.mjs)

## WebGPU の入力中のフレーム計測

WebGPU 版の発行に `-p:CgeBrowserEcsProfiling=true` を追加し、同じシーンを次のコマンドで実行します。発行時のプロファイル設定がない場合、この試験は前提不足をエラーとして報告します。

~~~powershell
node tests/browser_game_smoke.mjs '<発行先の wwwroot>' '<Chromium の実行ファイル>' '<証跡ディレクトリ>' topdown --hardware --frame-profile
~~~

`ecs-phases.json` は静止、長押し、短押し、クリック後の ECS と物理の内訳を保存します。`timing.json` はゲーム更新の呼び出しとブラウザー側の描画準備にかかった時間を保存します。GPU 上の実行時間を計る試験は別に必要です。

SDK dev.206 の FBX 付き TopDown を Edge の実 GPU で計測しました。クリック後のフレーム間隔は中央値 16.7 ms、95パーセンタイル 50 ms でした。この区間で床判定が92回あり、26回は二分探索まで実行されました。うち23回は、床の高さが水平面用の高速経路の安全範囲を外れる条件を記録しました。床の接触精度を維持するため、次の改善ではこの条件を緩める前に、二分探索中に繰り返す接触照会を確認します。[入力別の ECS 内訳](../../../.artifacts/verification/webgpu-frame-profile-20261129-074042/webgpu-b8rZBI/ecs-phases.json)・[フレームごとの計測](../../../.artifacts/verification/webgpu-frame-profile-20261129-074042/webgpu-b8rZBI/timing.json)

床の二分探索では各高さで既存の接触判定を使います。探索区間内の候補ボディと三角形 BVH の葉だけを再利用する比較では、1回あたりの探索時間が 5.56 ms から 5.80 ms となり、改善を確認できませんでした。[従来経路の測定](../../../.artifacts/verification/floor-interval-20261129-075012/webgpu-131yla/ecs-phases.json)・[候補再利用版の測定](../../../.artifacts/verification/floor-interval-20261129-075012/webgpu-5oJdjI/ecs-phases.json)

プロファイル用ビルドでは二分探索内の BVH 検索、カプセルの軸線と三角形の最近接点、接触結果の確定を分けて記録します。Edge の長押し移動で二分探索18回を採取し、探索の合計 262.7 ms のうち最近接点が 164.3 ms、BVH の検索が 4.1 ms、接触結果の確定が 21.4 ms でした。再試行のクリック後では86回を採取し、探索の合計 318.7 ms に対して、それぞれ 140.6 ms、10.4 ms、22.1 ms でした。最近接点計算の内訳を、端点と三角形の各辺に分けて調べるのが次の改善候補です。[長押しの内訳](../../../.artifacts/verification/floor-closest-profile-20261129-075900/webgpu-4EC5vu/ecs-phases.json)・[クリック後の内訳](../../../.artifacts/verification/floor-closest-profile-20261129-075900/webgpu-txhXnw/ecs-phases.json)


最近接点の内訳を追加計測した2回の試験では、クリック後の最近接点計算の合計 170.4 ms と 100.2 ms のうち、カプセルの軸線と三角形の辺との計算は 120.0 ms と 69.3 ms（70.4% と 69.2%）でした。軸線の端点を三角形に投影する計算は 9.7 ms と 4.7 ms でした。2回とも長押し区間では二分探索のサンプルを採取できなかったため、この内訳はクリック後の結果です。[1回目の内訳](../../../.artifacts/verification/floor-edge-profile-20261129-080522/webgpu-5mPYRi/ecs-phases.json)・[2回目の内訳](../../../.artifacts/verification/floor-edge-profile-20261129-080522/webgpu-HWSOQy/ecs-phases.json)

## 確認結果

標準のローカルビルドホストは、展開したプロジェクト内のパスから一時フォルダーの部分を取り除きます。ブラウザー版 Studio の「エラー箇所を開く」は、ログに行・列があり、開いているゲームのファイル一覧にある最初の C# エラーを開きます。実 .NET SDK の `RebuildProbe.cs(1,93)` の応答を隔離した Edge で相対パスにして再生し、別のシーンを開いた状態からそのファイルに移動しました。移動直後に入力した文字が、未定義名の直前に保存されることを確認しました。[エラー表示](../../../.artifacts/verification/studio-build-source-link-20261129-141304/failure.png)・[移動後の画面](../../../.artifacts/verification/studio-build-source-link-20261129-141304/jumped.png)・[行・列の確認結果](../../../.artifacts/verification/studio-build-source-link-20261129-141304/source-jump.json)

ブラウザー版 Studio で WebGPU の再ビルドを開始すると、前回のゲームリンクが消え、今回のビルドが成功すると表示されます。ビルドに失敗した場合は「WebGPU ビルドログ」で診断を確認し、修正したファイルで再実行できます。隔離した Edge でテスト用のビルドホストに正常応答、C# の `CS0103` エラー応答、再度の正常応答を順に返させ、エラーの表示、失敗後のリンク消去、成功後の再表示を確認しました。[修正前の失敗画面](../../../.artifacts/verification/studio-build-link-20261129-135537/after-failure.png)・[修正後の失敗画面](../../../.artifacts/verification/studio-build-link-fixed-20261129-135736/after-failure.png)・[再実行後の画面](../../../.artifacts/verification/studio-build-link-fixed-20261129-135736/recovered.png)

標準のローカル Studio ホストを使う実行試験では、未定義の名前を含む C# を開き、「WebGPU で実行」から .NET SDK が返した `CS0103` を確認しました。コード画面で修正し、保存後の OPFS のファイルとホストが展開したビルド入力が一致しました。再実行で発行が成功し、ゲームへのリンクと配信先の HTTP 200 を確認しました。同じ発行物を別の隔離した Edge プレイ試験で開き、NVIDIA 実 GPU でアイテム2個の取得、取得音2回、35点の表示と再読込後の復元を確認しました。ビルドログは、受け取った出力から重複を除いた先頭3件までのエラーを最初に表示し、その下に受け取ったログを表示します。先ほどの実 .NET SDK ログを隔離した Edge で再生し、スクロールせずに `CS0103`、対象行、未定義の名前を読めることを確認しました。[エラー優先表示の画面](../../../.artifacts/verification/studio-build-error-first-20261129-141010/failure.png)[ビルド結果と保存内容](../../../.artifacts/verification/studio-real-rebuild-20261129-140017/result.json)・[失敗時の表示](../../../.artifacts/verification/studio-real-rebuild-20261129-140017/compile-error.png)・[修正後の発行画面](../../../.artifacts/verification/studio-real-rebuild-20261129-140017/build-success.png)・[同じ発行物のプレイ結果](../../../.artifacts/verification/studio-real-rebuild-20261129-140017/play-result.json)

- SDK dev.208 の同じ WebGPU 発行物で `--pickup --touch-move` を実行しました。Edge のゲームキャンバスがタッチのポインターイベントを受け取り、タップで開始し、長押しで移動して取得物2個を回収しました。タップで結果画面から探索へ戻り、再読込後に35点と同じ MessagePack データを復元しました。取得音の再生開始は2回です。ブラウザーのタッチ入力を自動化した試験で、Android の実機試験とは別です。[タッチ操作ログ](../../../.artifacts/verification/topdown-touch-play-20261129-094837/play.log)・[進行復元後の画面](../../../.artifacts/verification/topdown-touch-play-20261129-094837/webgpu-niK4L2/frame.png)
- 一人称カメラの可視性修正を含む SDK dev.208 で、同じ Studio 保存シーンを WebGPU 向けに再発行しました。Edge の NVIDIA ハードウェアアダプターで、タイトルから開始し、クリック長押しで取得物2個を回収して 35 点となり、取得音が2回再生開始されました。再読込後のタイトルに 35 点が表示され、MessagePack の保存データも一致しました。発行構成は Release、AOT と静的アセットの事前圧縮は無効です。[dev.208 の実行ログ](../../../.artifacts/verification/topdown-pickup-dev208-20261129-090018/play.log)
- WebGPU とハッシュが一致する保存シーンを使い、SDK dev.208 で Android Vulkan の Release APK を生成しました。AOT は無効です。衝突素材の法線生成とローカルの Java バージョン判定の警告があり、ビルドエラーは 0 件でした。APK の v2・v3 署名を検証しました。実機試験は ADB の端末一覧が空のためインストール前に終了しました。[APK の署名検証](../../../.artifacts/verification/topdown-pickup-dev208-20261129-090018/android-signature.log)・[Android ビルドログ](../../../.artifacts/verification/topdown-pickup-dev208-20261129-090018/android-build.log)・[実機試験の結果](../../../.artifacts/verification/topdown-pickup-dev208-20261129-090018/android-device/receipt.json)
- Studio で取得部品を配置した TopDown Pickup の保存済みシーンを SDK dev.206 で WebGPU 向けに発行しました。Edge の実 GPU で、クリック移動による取得、得点 0→35、取得音の再生開始2回、再読込後の35点と同じ MessagePack データを確認しました。[実行ログ](../../../.artifacts/verification/floor-edge-profile-20261129-080522/pickup-run.log)
- WebGPU は、ソースモードで .NET 10 Release（AOT なし）として発行した成果物を Microsoft Edge で実行しました。NVIDIA のハードウェアアダプターで描画し、クリック長押しで二つのアイテムを取得して 0 点から 35 点になりました。プレイ中の Web Audio で取得音が2回再生開始されたことを観測し、再読込後に 35 点と同じ MessagePack データが残ることを確認しました。
- [ブラウザー実行記録](../../../.artifacts/verification/topdown-portable/browser-pickup-result.json)・[取得音の内訳](../../../.artifacts/verification/topdown-portable/browser-pickup-audio-control.json)
- Android Vulkan は、Release の署名付き APK がビルドに成功し、署名方式 v2・v3 と接続端末でのインストール、ランチャーの登録、アンインストールを確認しました。端末は消灯中だったため、ゲームの起動、タップ移動、取得、HUD、音声、再起動後の復元は未確認です。
- [Android のインストールと削除の記録](../../../.artifacts/verification/topdown-portable/android-install-result.json)
- ローカルの配布 SDK 検証版 0.1.0-dev.201.portableverify.1 だけを参照するプロジェクトでも WebGPU 向けに発行し、同じ 35 点、取得音2回、MessagePack の再読込を確認しました。候補の固定に使ったハッシュ、GPU アダプター、画像は [配布 SDK でのブラウザー実行記録](../../../.artifacts/verification/topdown-portable/package-browser-pickup-result.json) にあります。
- 同じローカル SDK 参照から Android Vulkan の Release APK を生成し、署名を検証しました。この検証版は AOT を無効にしてあります。画面消灯中の端末には配置していません。実機では起動後にタップ移動・取得・得点表示・音・再起動後の復元を続けて確認します。[配布 SDK の APK 記録](../../../.artifacts/verification/topdown-portable/package-android-result.json)

- Studio で取得部品を二つ配置した TopDown から、SDK dev.202 の Release Vulkan APK を発行しました。入力シーンのハッシュは Studio の保存内容と一致しました。APK の v2・v3 署名、ランチャー、衝突メッシュ 5 種を確認しました。APK の ARM64 と x86-64 のアセンブリを展開し、Vulkan 用 SPIR-V 11 個が両方に入っていることを照合しました。ADB に端末が表示されなかったため、インストールと実機プレイは未実施です。[APK の検証結果](../../../.artifacts/verification/scene-parts-android/result.json)

Android 実機試験の再開時に、上記の APK が存在し、SHA-256 がビルド記録と一致することを確認しました。Windows の Android SDK にある `platform-tools\adb.exe` で `devices -l` と `mdns services` を実行した時点では、端末とワイヤレスの接続先はどちらも表示されませんでした。再開条件は、ロック解除済みの端末が `adb devices -l` に `device` と表示されることです。既存の APK を使い、Vulkan 起動から得点の復元までを試し、検証用にインストールしたアプリを試験終了時に削除します。

取得音の診断を入れた TopDown を現行エンジンソースから `Release`、Vulkan 既定、AOT なしでビルドしました。エラーは0件で、APK の v2・v3 署名を確認しました。この APK で取得音の条件を指定して実機試験を起動しましたが、ADB に端末がなく、インストール前に終了しました。[ビルドログ](../../../.artifacts/verification/topdown-android-audio-20261129-135005/build.log)・[署名記録](../../../.artifacts/verification/topdown-android-audio-20261129-135005/signature.log)・[端末試験の結果](../../../.artifacts/verification/topdown-android-audio-20261129-135005/device/receipt.json)
