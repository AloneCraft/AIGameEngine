# VRM の書き出し

デスクトップ版 Studio のアセット一覧で、取り込んだファイルを展開して「アバター全体」を選び、「VRM 1.0 に書き出す…」を押します。素材詳細の出力先を確認し、「書き出す」を押します。既定の出力先はゲームフォルダーの `Exports` です。出力先に同名ファイルがある場合は、別名を指定してから実行します。

取り込み済みの VRM 1.0 は、登録時に保存したアバター全体から、骨格、スキン、素材、テクスチャ、表情、メタデータおよび既存拡張を保持して書き出します。元ファイルの更新を反映させる場合は、Studio で再取り込みが完了した後に書き出します。

GLB/glTF からの生成には、アクティブなシーンのスキンで VRM の必須ボーンを対応付けられる、Y 軸が上のモデルを使います。VRM の役割名、UE5 Manny/Quinn の関節名、または登録済みの Unity Humanoid Avatar の対応表から骨格を特定します。左右へ伸びた既存の T ポーズを使い、腕が外向きの A ポーズは書き出し用モデルの上腕と前腕の初期回転を補正します。元の素材と登録済みのデータを保ち、出力にもメッシュ、ウェイト、逆バインド行列を引き継ぎます。腕が交差しているなど補正方向を特定できない場合は、対象のボーンを示します。アバター名と作者は書き出し時に指定し、クリップは Studio で引き続き利用できます。 [VRM の初期姿勢](https://vrm.dev/vrm/vrm_features/)

自動テストでは、メッシュ2点を持つモデルの書き出し、再取り込み、元ファイル削除後の登録済みスナップショットからの再出力、同名の出力保護、行列と TRS それぞれで記録した A ポーズの補正、腕を交差させたモデルの拒否を確認しました。 [ワークスペースの書き出し処理](../../../../AIGameEngine.Authoring/GameWorkspace.AssetVrmExport.cs)・[自動テスト](../../../../tests/AuthoringTests/VrmExportSpec.cs)

VRoid Studio では「着せ替え機能 → 新規作成 → 素体を追加」で、書き出した VRM ファイルを選びます。VRoid 編集機能の編集プロジェクトには `.vroid` 形式が必要です。 [VRoid 公式の素体インポート手順](https://vroid.pixiv.help/hc/ja/articles/38722733769241)・[VRoid Studio のファイル形式](https://vroid.pixiv.help/hc/en-us/articles/23731198070809)

デスクトップ版の共通画面を Uno ヘッドレスで起動し、公式サンプルの子メッシュには書き出しが表示されず、アバター全体を選ぶと操作できることを確認しました。ボタンから出力したファイルを再取り込みし、元と同じメッシュ3点、スキン3点、テクスチャ18点を確認しました。元ファイルとの比較では、人型ボーン54件、プリセット表情18件、ノード制約14件を含む構成と、バイナリチャンク全体が一致しました。書き出したファイルを VRoid Studio の着せ替え機能で読み込む実機試験は未確認です。 [Studio の操作試験](../../../../.artifacts/verification/android-vulkan-frame-budget-20261203/vrm-export/studio-probe-final.log)・[出力データの比較](../../../../.artifacts/verification/android-vulkan-frame-budget-20261203/vrm-export/official-content-comparison.json)

CSharpGameEngine のテンプレートから Quinn と Manny を取り込み、同じ書き出し経路で比較しました。修正前はどちらも A ポーズで停止し、修正後は両腕を水平にした VRM を生成できました。両モデルとも89関節、52個の人型ボーンの割り当て、メッシュ・ウェイト・逆バインドのバイナリを確認しました。独立したスキニング計算では、腕の影響が最も大きい頂点が移動し、足の影響が最も大きい頂点は元の位置を維持しました。Studio のアセット処理で再取り込みして再出力するとバイト単位で一致し、ゲーム向け変換も成功しました。 [骨格と変形の比較](../../../../.artifacts/verification/android-vulkan-frame-budget-20261203/vrm-arm-rest/rig-comparison.json)・[Manny の変換ログ](../../../../.artifacts/verification/android-vulkan-frame-budget-20261203/vrm-arm-rest/cook-manny.log)・[Quinn の変換ログ](../../../../.artifacts/verification/android-vulkan-frame-budget-20261203/vrm-arm-rest/cook-quinn.log)・[自動テスト結果](../../../../.artifacts/verification/android-vulkan-frame-budget-20261203/vrm-arm-rest/authoring.trx)

出力時に向きの補正が不要な場合は、元のシーンルートを保持します。Manny と Quinn で再書き出しした結果、Khronos の glTF 検証で両方ともエラーは0件でした。補正用の親ノードによるスキンメッシュの警告が解消し、元のウェイトとメッシュのバイナリを保持しました。ゼロウェイトの関節インデックスに関する元データ由来の警告は、入力と同数でした。Khronos の検証対象は glTF 部分です。 [Manny の検証](../../../../.artifacts/verification/android-vulkan-frame-budget-20261203/vrm-arm-rest/khronos-validation/after-orientation/manny-gltf.json)・[Quinn の検証](../../../../.artifacts/verification/android-vulkan-frame-budget-20261203/vrm-arm-rest/khronos-validation/after-orientation/quinn-gltf.json)
