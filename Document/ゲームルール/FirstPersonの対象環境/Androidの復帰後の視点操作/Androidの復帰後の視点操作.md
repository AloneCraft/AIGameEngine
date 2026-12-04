# Android の復帰後の視点操作

FirstPerson では画面左側を前にドラッグすると歩き、右側を横にドラッグすると視点が回転します。ホーム画面から戻った際はゲームの進行を保ち、周囲を確認してから移動を続けられることが合格条件です。[タッチ入力](../../../../src/Runtime/Android/GameActivity.cs)・[コースの対象環境](../FirstPersonの対象環境.md)

## 2026-12-02 の実機確認

KFTUWI の Vulkan で、起動・復帰時の暗い画面を修正した際と同一の署名済み APK を使用しました。署名済みファイルの SHA-256 は `70255796beed425d0615b88a22a9f7e297bfb1987cb1889cdc0c03dd4c508480` です。自動操作でチェックポイントを2個取得し、ホームに切り替えて同じプロセスへ復帰しました。通常の入力経路に対して無入力、右側の横スワイプ、反対方向のスワイプの順に実行し、それぞれの画面を読み取りました。[実機試験の --firstperson-course と --resume-look](../../../../tests/StudioDesktopProbe/verify_topdown_android.py)

| 操作 | 見えたもの | 静止画から変化した採取点 |
| --- | --- | ---: |
| 復帰後に入力せず2回撮影 | 円筒が正面にあり、左右に壁が見える | 0.00% |
| 画面右側で (840, 960) から (1020, 960) へ400 ms スワイプ | 円筒が視界の端へ移り、斜面と壁が見える | 45.73% |
| 同じ区間を逆にスワイプ | 円筒が正面に戻り、左右の壁も見える | 2.91% |

実画面は1200×1920 px です。HUD とシステムバーを除く領域（100 ≤ x < 1100、350 ≤ y < 1450）を8 px 間隔で採取しました。17,250点のうち、静止画に対して RGB のいずれかで12階調を超えて変わった割合を示します。スワイプ前後の視界と、逆操作で円筒が正面に戻ったことを比較画像でも確認しました。[比較画像](../../../../.artifacts/verification/lv4-firstperson/android-resume-look/look-comparison.jpg)・[採取結果](../../../../.artifacts/verification/lv4-firstperson/android-resume-look/look-comparison.json)

HUD は復帰直後とスワイプ後の両方で `2/2 / Exit open` でした。その後、画面左側の操作で出口に到達し、再起動後も `2/2 / Exit reached` を確認しました。2地点の取得音は各1回で、試験終了後は検証アプリをアンインストールし、ADB で専用パッケージの消去を確認しました。[HUD の比較](../../../../.artifacts/verification/lv4-firstperson/android-resume-look/course-hud.png)・[APK・Vulkan・音声・削除の記録](../../../../.artifacts/verification/lv4-firstperson/android-resume-look/receipt.json)

タッチでの視点操作と進行を確認した範囲です。HUD の操作案内にはキーボードの N・L・K が表示され、右側のスワイプの説明はありません。初めて使う人が画面上の案内だけで操作に気付くかは未確認です。

## 公開用の標識に差し替えたコース

Studio で保存した FirstPerson のシーン（SHA-256 `32e06989fc46c7c9a423000954f354ec43328d67575e0d1bcddebf749ffd3d08`）を KFTUWI で実行しました。Android 用 SDK は現行ソースを隔離したフィードへ pack した `0.1.0-dev.209.lv4.1` です。Windows 発行物と同じ変換済みモデルを組み込み、Vulkan のシェーダーと既定起動を有効にした ARM64 Release を使いました。署名済み APK の SHA-256 は `b7e0fd7ce85f1eda2b1b1f6e3933bcab21bdea7fc5da23ed1c395c1774a8bff6` です。[入力シーンと SDK](../../../../.artifacts/verification/lv4-firstperson/android-final-input.json)・[発行ログ](../../../../.artifacts/verification/lv4-firstperson/android-vulkan-final-build.log)・[署名検証](../../../../.artifacts/verification/lv4-firstperson/android-vulkan-signature.log)

| 通した操作 | 観測結果 |
| --- | --- |
| 起動して前進 | 差し替え前の同じ視点で見えなかったアンバー色の尖った標識が、最終版では通路の左に見えました。 |
| 2地点を通り、ホーム画面から復帰 | HUD は `2/2 / Exit open`。無入力での差は 0%、右スワイプで採取点の 44.02% が変化し、円筒が右端へ移って左に斜面が見えました。逆スワイプで円筒は正面に戻り、復帰時との差は 1.31% でした。 |
| 出口を通り、終了・再起動してスタートから後退 | HUD は `2/2 / Exit reached` を復元しました。3回後退すると、原点の標識と通路沿いの標識が同じ画面に現れました。シーンでの R・U・F はそれぞれ `(0, 0, 0)` と `(4, 0, 1)` m です。 |

比較画像は上段が旧版、下段が最終版です。列は順に起動直後、最初の前進、ホーム復帰、出口到達、再起動後の後退1回・3回を示します。取得音は2ファイルの再生開始を各1回記録しました。検証アプリをアンインストールし、ADB のパッケージ一覧でも消去を確認しました。[実機の新旧比較](../../../../.artifacts/verification/lv4-firstperson/android-vulkan-device/level-comparison.jpg)・[視点の比較画像](../../../../.artifacts/verification/lv4-firstperson/android-vulkan-device/look-comparison.jpg)・[画素の採取結果](../../../../.artifacts/verification/lv4-firstperson/android-vulkan-device/look-comparison.json)・[HUD](../../../../.artifacts/verification/lv4-firstperson/android-vulkan-device/course-hud.png)・[実機と音声の記録](../../../../.artifacts/verification/lv4-firstperson/android-vulkan-device/receipt.json)・[消去確認](../../../../.artifacts/verification/lv4-firstperson/android-vulkan-device/package-absent.txt)

端末に配置した APK の116個のファイルを調べ、差し替え前の GLB・glTF・外部バッファと同じ内容のファイルは0件でした。さらに組み込みモデルの50メッシュを調べ、新しい標識の16三角形に一致し、旧形状は0件でした。[APK 内のファイル照合](../../../../.artifacts/verification/lv4-firstperson/android-vulkan-apk-raw.json)・[変換済み形状の検査](../../../../.artifacts/verification/lv4-firstperson/android-vulkan-audit.json)・[発行物への旧メッシュ混入の検出](../../../アセット/同梱アセット/公開用素材への差し替え/発行物への旧メッシュ混入の検出/発行物への旧メッシュ混入の検出.md)
