# Android Vulkan の動的解像度

全体の描画解像度は画面サイズに従い、3D シーン用の内部解像度だけを 100%、85%、70%、60%、50% の段階で調整します。HDR を再利用して画面へ提示するだけのフレームは、3D 描画の負荷を判定するサンプルに含めません。完了した 3D フレームには描画・キュー完了待ち・提示要求の経過時間を使い、250 ms を超える描画も遅かったサンプルとして扱います。

## 実機確認

KFTUWI の Android 11 端末を Wi-Fi ADB で接続し、現行ソースから作成した Release 版を使用しました。画面は 1200 × 1920、ゲームの描画領域は 1200 × 1812 です。影を有効にし、各区間を約 20 秒計測しました。フレーム間隔は SurfaceFlinger の提示時刻によります。

| 条件 | 平均 FPS 前 → 後 | 中央値 ms 前 → 後 | 95パーセンタイル ms 前 → 後 |
| --- | ---: | ---: | ---: |
| TopDown 静止 | 29.94 → 29.97 | 33.31 → 33.31 | 33.77 → 33.69 |
| TopDown タップ移動 | 4.96 → 9.43 | 233.18 → 99.97 | 283.23 → 183.24 |
| ThirdPerson 静止 | 9.92 → 9.91 | 99.93 → 99.95 | 116.79 → 116.61 |
| ThirdPerson タッチ移動 | 13.36 → 13.47 | 66.71 → 66.69 | 116.50 → 100.15 |

TopDown では静止中に HDR を再利用し、移動と影の更新が始まると修正前は内部解像度 100% のままでした。修正後は移動区間に 50% まで下がり、キュー完了待ちを含む区間は後半に約 80〜97 ms となりました。この比較での位置変化は撮影画像と描画姿勢の更新数で照合しました。その後の ECS 座標を使った再計測を下に記載します。

ThirdPerson の修正前は計測開始後にも解像度が変わったため、上の行は参考比較です。別試験で内部解像度を 50% に固定すると、影あり 9.91 FPS、仮想シャドウのみ無効 12.84 FPS、平行光の影を無効 14.86 FPS でした。対照用の設定であり、製品の影設定には適用していません。この端末の Vulkan キューは GPU タイムスタンプに非対応で、GPU 内の個別時間は未計測です。

- [集計](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/comparison.json)
- [修正前の TopDown 移動](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/baseline/topdown-touch/result.json)
- [修正後の TopDown 移動](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/after-adaptive/topdown-touch-retry/result.json)
- [解像度制御](../../../src/Runtime/Android/AdaptiveRenderResolution.cs)・[Vulkan が計測値を渡す箇所](../../../src/Runtime/Android/AndroidVulkanSurfaceProbe.Live.cs)

## ECS 座標で移動を確認した実機結果

同じ KFTUWI で Vulkan 版を再発行し、`aige-ecs-position` を有効にしました。アクティブカメラの親がキャラクターであることを ECS コンポーネントで確認し、親の `Logical.Vector3` と Entity・基準座標系を採取します。横方向の更新は R・F を固定小数点のまま比較し、再計測では静止中に 0 回、移動中に TopDown で 882 回、ThirdPerson で 703 回でした。撮影画像でもキャラクターとステージの相対位置が変わることを確認しました。

旧解像度制御だけに戻した隔離ビルドでも、同じタッチ入力、同じ計測手順、同じシーンと影・雲の設定で取り直しました。表の回数は現行版の測定値です。

| 条件 | 表示 FPS 旧 → 現行 | 中央値 ms 旧 → 現行 | 95パーセンタイル ms 旧 → 現行 | 提示 | 新規 3D 描画 | HDR 再利用 | ECS 水平位置更新 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| TopDown 静止 | 29.95 → 29.97 | 33.31 → 33.31 | 33.70 → 33.70 | 597 | 0 | 583 | 0 |
| TopDown タップ移動 | 10.92 → 10.84 | 83.27 → 99.67 | 183.16 → 149.87 | 219 | 196 | 0 | 882 |
| ThirdPerson 静止 | 10.00 → 10.07 | 99.95 → 99.93 | 116.60 → 116.65 | 203 | 201 | 0 | 0 |
| ThirdPerson タッチ移動 | 13.02 → 13.27 | 81.81 → 66.71 | 109.52 → 116.54 | 265 | 261 | 0 | 703 |

TopDown の移動では内部解像度 50% に達する時刻が計測開始から 8.99 秒から 6.71 秒へ早まり、95パーセンタイルが 33.29 ms 短くなりました。中央値と平均 FPS は改善していません。ThirdPerson の移動では中央値が 15.10 ms 短くなり、95パーセンタイルは 7.02 ms 長くなりました。各条件一組の測定で、持続的なスループット改善は確認できていません。

提示数は SurfaceFlinger の約20秒の区間、3D 描画と HDR 再利用の回数は区間に完全に含まれる Vulkan の報告窓、ECS 更新数は前後の座標ログがそろう約19.15秒から求めています。`queue_us` は `vkQueueSubmit` から `vkQueueWaitIdle` が戻るまでの区間です。3D 描画が続いた条件では各報告窓の平均値の中央値が 62.14〜79.69 ms で、同じ方法で集計した準備・画像取得・コマンド記録・提示要求の個々の区間を上回りました。

ThirdPerson を静止させて内部解像度 600 × 906 に固定し、同じ APK で仮想シャドウの有無だけを切り替えました。仮想シャドウありの計測区間は、20個の報告窓すべてで更新ページがゼロでした。平行光の基本シャドウを保ち、仮想シャドウを無効にすると 9.95 → 12.62 FPS、キュー区間の中央値は 76.97 → 59.35 ms でした。更新が発生しない条件にも仮想シャドウ経路の負荷差があります。

TopDown の移動では内部解像度を 600 × 906 に固定し、HDR 再利用を止め、ページの計画・参照は継続したまま GPU への書き込みを省く隔離ビルドと比較しました。通常は 2,731 ページを書き込み、隔離ビルドは書き込みゼロで 2,462 ページを省きました。表示は 12.30 → 10.72 FPS、キュー区間の中央値は 65.35 → 79.03 ms でした。書き込み停止による改善はこの一組で観測できませんでした。隔離ビルドでは移動後のシャドウ深度が古くなるため、この数値から書き込み単体の GPU 時間は求められません。どちらの対照設定も製品へ適用していません。

- [TopDown の移動結果](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/ecs-position-20261203/topdown-touch/result.json)・[ThirdPerson の移動結果](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/ecs-position-20261203/thirdperson-touch-window/result.json)
- [旧版と現行版の比較データ](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/comparison-ecs.json)・[旧版の隔離ビルド設定](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/legacy-adaptive.targets)
- [ThirdPerson の仮想シャドウ切り替え比較](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/ecs-position-20261203/thirdperson-shadow-read-control.json)
- [TopDown のシャドウページ書き込み比較](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/topdown-shadow-write-control.json)・[端末条件](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/device-profile.json)
- [ECS 座標の採取](../../../src/Runtime/Windows/RuntimeSystems.cs)・[Android の座標カウンター](../../../src/Runtime/Android/AndroidGameHost.cs)・[観測窓の集計](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/measure.py)
- [TopDown 検証アプリの削除](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/ecs-position-20261203/topdown-cleanup.txt)・[ThirdPerson 検証アプリの削除](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/ecs-position-20261203/thirdperson-cleanup.txt)

## 骨格アニメーション描画を追加した後の負荷

Android のキャラクターが描画時に変形し、影も姿勢に同期するようになりました。KFTUWI の同じ操作・既定の影設定で取り直した結果を示します。旧版のキャラクターメッシュの姿勢は固定です。

| 条件 | 平均表示 FPS 旧 → 骨格描画あり | 95パーセンタイル ms 旧 → 骨格描画あり |
| --- | ---: | ---: |
| TopDown 静止 | 29.97 → 5.52 | 33.70 → 249.91 |
| TopDown タップ移動 | 10.84 → 8.38 | 149.87 → 166.53 |
| ThirdPerson 静止 | 10.07 → 6.48 | 116.65 → 183.29 |
| ThirdPerson タッチ移動 | 13.27 → 9.05 | 116.54 → 150.04 |

TopDown の静止時は、Vulkan の集計窓で旧版は HDR を583回再利用し、新版は新規3D描画が103回で再利用がゼロでした。ThirdPerson の静止時は描画準備の中央値が 2.31 → 55.80 ms、キュー区間が 76.99 → 92.28 ms でした。新版と旧版は描画している姿勢・影が異なり、この比較にはその処理の差が含まれます。[全区間の比較](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/android-skinning/comparison.json)・[骨格描画の仕様と実機証拠](../../アセット/取り込みと参照/取り込みと参照.md)

同じ骨格描画対応版 ThirdPerson で解像度を 600 × 906 に固定し、静止時の仮想シャドウだけを切り替えました。あり → なしで表示 6.47 → 9.58 FPS、描画準備 54.98 → 38.00 ms、キュー区間 98.20 → 58.03 ms でした。ありの試験では計測中に2,304ページの更新を記録しました。再描画とシェーダー参照を含む仮想シャドウ経路全体の比較で、各 GPU パスの時間は測れていません。通常の計測では既定の影設定を使用します。[骨格描画対応版の対照試験](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/android-skinning/shadow-control-skinning.json)

## 現行ソースの再計測用ビルド

SDK バージョン `0.1.0-dev.223` の開発ツリーから、TopDown と ThirdPerson を Release、Android Vulkan 既定、AOT 無効の同じ条件で発行しました。両 APK の ARM64 対応、起動 Activity、署名と SHA-256 を確認しました。ビルド中と完了後に採取したソース一覧680件のハッシュは一致しました。 [入力と構成](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/current-223-20261203/build-inputs.json)・[TopDown の APK 検査](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/current-223-20261203/TopDown-apk-verified.txt)・[ThirdPerson の APK 検査](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/current-223-20261203/ThirdPerson-apk-verified.txt)

計測前に APK のハッシュと端末の状態を確認します。SurfaceFlinger では開始前に取得した最後の提示時刻までを除き、観測窓を十分に覆う提示データと Vulkan の実行記録を照合します。静止では水平座標の更新がないこと、移動では同一の ECS Entity が実際に水平移動したことを確かめます。採用しない計測には理由を残します。以前の端末ログ4区間で再集計を行い、過去に採用した提示数と水平更新数が一致することを確認しました。 [計測判定の再試験](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/current-223-20261203/capture-guard-replay.json)・[両テンプレートの計測入口](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/measure-pair.ps1)

今回の署名済み APK は端末がロック中のため起動していません。Wi-Fi ADB で端末を認識し、性能検証用パッケージが残っていないことを確認しました。UE5.8 版の比較は Android 向けエンジン部品の導入後に行います。 [端末の確認記録](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/current-223-20261203/device-readiness.txt)・[UE のビルド記録](../../../.artifacts/verification/ue-vs-aige-android-20261202/ue-android/ue-android-platform-missing.log)

## 仮想シャドウの4点読み取り候補

仮想シャドウの対照試験では、骨格描画対応版で影を無効にしたときに表示と描画準備の時間が改善しました。どの処理を減らせるかを確認するため、仮想シャドウの2×2テクセルを4回の個別命令から1回の Gather 命令へ置き換えた ThirdPerson の比較用 APK を作りました。4点それぞれの対数深度比較と補間重みは維持しています。

通常の仮想シャドウを使うフラグメントシェーダーでは、SPIR-V の個別読み取り命令が12から4になり、4点をまとめる命令が2つ入りました。タイル境界を含む19,072組のCPU計算で従来と同じテクセルを参照することを確認しました。Windows の RTX 4060 Ti の Vulkan では、D16 のアトラスから取得した1,600組の4点が従来の読み取りとビット単位で一致しました。Android ARM64 ビルドでコンパイルした仮想シャドウの SPIR-V は、命令を比較した候補と同じ SHA-256 でした。検証した範囲は命令と深度の読み取り結果です。 [SPIR-V の比較](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/shadow-gather-src/spirv-compare.json)・[テクセルの照合](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/shadow-gather-src/pcf-address-check.json)・[Vulkan の照合](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/shadow-gather-src/desktop-vulkan-gather-check.json)・[比較用 APK の検査](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/shadow-gather-223-20261203/ThirdPerson-apk-verified.txt)

同じ KFTUWI、ThirdPerson の静止、内部解像度 600 × 906、仮想シャドウ有効、アトラス 1040 × 1040 で、署名済みの比較用 APK を各20秒計測した。個別読み取りは6.51 FPS、p95 183.38 ms、Gather は6.53 FPS、p95 183.14 msだった。差は0.02 FPS、0.24 msにとどまり、この候補の製品への採用は見送った。検証アプリは終了後に削除した。 [2条件の比較](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/gather-idle-ab1.json)・[比較の実行手順](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/measure-shadow-gather.ps1)

## テクスチャと人型素材の変更後の再計測

現行ソースから TopDown と ThirdPerson を Android Vulkan 既定、Release、AOT 無効の同じ構成で発行しました。ビルド前後に照合した815件のソースハッシュは一致し、両方の APK の署名、起動 Activity、ARM64 対応を確認しました。計測用のパッケージを使用します。 [ビルド入力](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/current-source-cut-and-avatar-223/build-inputs.json)・[発行物の検査](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/current-source-cut-and-avatar-223/build-verification.json)・[両テンプレートの計測入口](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/measure-pair.ps1)

移動試験は、ECS の固定小数点座標の約1秒ごとの観測区間に、毎回水平移動があり、観測間隔が2秒以内の場合に採用します。入力を計測終了近くまで続け、最後の入力処理の完了待ちを座標の観測窓から外します。過去のログで再試験すると、両作品の静止と TopDown の移動を採用できました。ThirdPerson の過去の移動ログは、全体に位置変化がありましたが、移動18区間と静止1区間が混在していたため、新しい合格条件では除外します。最初だけ移動したログ、カウンターのリセット、観測の欠落も除外できることを確認しました。 [移動判定の再試験](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/current-source-cut-and-avatar-223/movement-gate-replay.json)

検証端末 KFTUWI の Android API レベルは30です。Perfetto の利用可能なデータソースと Vulkan キューのタイムスタンプ有効ビットを確認しました。描画パス単独の GPU 時間は未計測です。CPU 側の処理区間と、SurfaceFlinger の実提示時刻を使用しました。 [端末の計測機能](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/current-source-cut-and-avatar-223/device-perf-counter-capabilities.json)・[Perfetto の GPU 計測仕様](https://perfetto.dev/docs/data-sources/gpu)

同じ端末に Wi-Fi ADB で接続し、上記の APK で静止と実際の移動を各20秒計測しました。平行光の影と仮想シャドウは既定のまま有効です。提示数は SurfaceFlinger、描画回数は計測区間に完全に含まれる Vulkan の報告窓によります。

| 対象と操作 | 秒 | 提示 | 平均 FPS | 中央値 ms | p95 ms | 新規 3D 描画 | HDR 再利用 | ECS 水平更新 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| TopDown 静止 | 20.04 | 116 | 5.86 | 183.05 | 233.32 | 109 | 0 | 0 |
| TopDown タップ移動 | 20.07 | 164 | 8.28 | 116.60 | 166.62 | 147 | 0 | 784 |
| ThirdPerson 静止 | 20.28 | 134 | 6.68 | 149.98 | 183.31 | 129 | 0 | 0 |
| ThirdPerson タッチ移動 | 20.42 | 177 | 8.75 | 116.60 | 166.47 | 175 | 0 | 735 |

移動中のすべての有効な ECS 観測区間で水平移動があり、キャラクターと背景の相対位置が変化しました。内部解像度は各区間で 600 × 906 に達しました。キュー投入から完了待ちが戻るまでの区間は、TopDown の静止・移動で112.93・80.77 ms、ThirdPerson で87.13・78.50 msでした。各報告窓の平均の中央値で、いずれも計測した他の処理区間より長くなっています。測定後、今回の2パッケージが残っていないことを ADB で確認しました。 [4区間の集計](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/current-source-cut-and-avatar-223/measured-pair-summary.json)・[TopDown の移動中の画像](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/current-source-cut-and-avatar-223/topdown-touch/during.png)・[ThirdPerson の移動中の画像](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/current-source-cut-and-avatar-223/thirdperson-touch/during.png)・[端末のクリーンアップ](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/current-source-cut-and-avatar-223/paired-cleanup.txt)

## 詳細ページの書き込みを止めた対照試験

現行ソースの ThirdPerson で、同じ KFTUWI、静止、内部解像度 600 × 906、仮想シャドウ有効、アトラス 1040 × 1040 で各20秒計測した。署名済み2版のコンパイル済みシェーダー39件を SHA-256 で照合した。隔離版ではアトラスの初期描画後もページ計画とシェーダー参照を続け、追加の書き込みを止めた。

| 指標 | 通常 | 書き込み停止 |
| --- | ---: | ---: |
| 詳細ページの書き込み | 1,560 | 0 |
| 省いたページの書き込み | 0 | 1,596 |
| 平均表示 FPS | 6.67 | 6.54 |
| フレーム間隔 p95 ms | 183.21 | 183.19 |
| キュー区間の中央値 ms | 88.48 | 90.18 |

この静止条件では、書き込みを止めてもキュー待ちと表示 FPS は改善しなかった。隔離版では古い深度が残るため、この方法は診断専用とする。GPU パス単独の時間は取得できていない。画素評価の寄与は次の対照で測定した。[比較の集計](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/animated-shadow-writes-223/shadow-write-comparison.json)・[シェーダーの SHA-256 照合](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/animated-shadow-writes-223/matching-spirv-sha256.txt)・[検証アプリの削除](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/animated-shadow-writes-223/thirdperson-cleanup.txt)

## 画素シェーダーでの仮想シャドウ評価を切り替えた対照試験

KFTUWI の ThirdPerson で、通常版、対照版、通常版の順に静止を各20秒計測した。内部解像度は 600 × 906、仮想シャドウアトラスは 1040 × 1040 とした。対照版はページ計画と書き込みを続け、画素シェーダーから基本シャドウを参照した。コンパイル済みシェーダー39件のうち33件が一致し、差分は仮想シャドウを評価する2種類のフラグメントシェーダーの6件だった。基本シャドウ、深度の書き込み、空のシェーダーは一致した。

| 指標 | 通常 | 基本シャドウ参照の対照 | 通常の再計測 |
| --- | ---: | ---: | ---: |
| 平均表示 FPS | 6.67 | 7.70 | 6.58 |
| フレーム間隔 p95 ms | 183.21 | 166.58 | 183.30 |
| キュー区間の中央値 ms | 88.48 | 72.16 | 88.60 |
| 詳細ページの書き込み数 | 1,560 | 1,848 | 1,596 |

対照版では詳細ページを書き込み続けながら、キュー区間が通常版2回に対して16.32〜16.44 ms短くなった。これはこの場面での画素評価の寄与を示す。GPU パス単独の時間は取得できておらず、対照版でもキュー区間は72.16 ms残った。対照版は影の参照先が異なるため性能診断に使う。検証アプリは削除済み。[対照結果](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/virtual-shadow-receiver-223/receiver-comparison.json)・[シェーダーの照合](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/virtual-shadow-receiver-223/spirv-comparison.json)・[実機画面](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/virtual-shadow-receiver-223/thirdperson-idle-vsm-receiver-ab1/before.png)・[削除記録](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/virtual-shadow-receiver-223/thirdperson-cleanup.txt)

## サンプルする投影だけで微分を変換した候補

仮想シャドウの4点サンプルと基本シャドウを維持し、必要な投影だけで視空間の微分を変換する候補を、ThirdPerson の同じ固定解像度・静止条件で20秒計測した。6.83 FPS、p95 183.14 ms、キュー区間の中央値86.87 msだった。通常版の2回に対して0.16〜0.25 FPS増え、キュー区間は1.61〜1.73 ms短くなった。画面で人物と床の影は確認できたが、遅いフレームの間隔はほぼ同じで、投影面をかすめる合成入力には大きな丸め差があった。この候補の採用は見送った。[比較結果](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/virtual-shadow-lazy-projection-223/lazy-projection-comparison.json)・[合成検査](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/virtual-shadow-lazy-projection-223/projection-check.json)・[実機画面](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/virtual-shadow-lazy-projection-223/thirdperson-idle-vsm-lazy-ab1/before.png)・[削除記録](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/virtual-shadow-lazy-projection-223/thirdperson-cleanup.txt)

## 影の投影を頂点シェーダーに移した候補

基本シャドウと仮想シャドウの3つの投影座標を頂点側で求め、透視補間で画素側に渡した。合成入力16,000件で投影後の座標を比較し、SPIR-V では両方の仮想シャドウ用フラグメントシェーダーから行列・ベクトル積が各3回減った。対数深度の出力と影の4点サンプルは維持した。

実機の同じ静止条件で20.20秒計測し、6.59 FPS、p95 183.31 ms、キュー区間の中央値91.54 msだった。通常版2回は6.58〜6.67 FPS、p95 183.21〜183.30 ms、キュー区間88.48〜88.60 msだった。人物と床の影は実機画面で確認できた。この条件で短縮が見られなかったため採用は見送った。計測後に検証アプリを削除した。[比較結果](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/virtual-shadow-vertex-projection-223/vertex-projection-comparison.json)・[座標と SPIR-V の検査](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/virtual-shadow-vertex-projection-223/vertex-projection-check.json)・[実機画面](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/virtual-shadow-vertex-projection-223/thirdperson-idle-vsm-vertex-ab1-r3/before.png)・[削除記録](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/virtual-shadow-vertex-projection-223/thirdperson-cleanup.txt)

最初の2回は端末のログが上書きされ、内部解像度の実測値を取得できなかったため比較から除外した。起動前から解像度だけを別に採取し、同じアプリプロセスの初期値 600 × 906 と、測定中に解像度変更がないことを3回目で確認した。[起動時の解像度](../../../.artifacts/verification/android-vulkan-frame-budget-20261203/virtual-shadow-vertex-projection-223/thirdperson-idle-vsm-vertex-ab1-r3/renderer-startup.log)
