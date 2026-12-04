# Unity Humanoid Avatar

Unity プロジェクトの `Assets/Editor` にエクスポーターを置きます。Project ビューで有効な Humanoid Avatar またはその Avatar を使う Animator 付きモデルを選び、`Assets → AIGameEngine → Export Humanoid Avatar…` を開きます。同じ骨格名を持つ GLB または glTF を指定すると、隣に `モデルのファイル名.unity-avatar.json` が生成されます。モデルと対応表を同じフォルダーに置き、Studio ではモデルを「取り込む」から指定してください。 [エクスポーター](../../../../tools/StudioAssets/Unity/ExportHumanoidAvatar.cs)・[Unity Avatar.humanDescription](https://docs.unity.com/en-us/engine/6000.0/script-reference/unityengine/avatar/humandescription)

Studio は Unity の人型役割に割り当てられた元の骨格名を、glTF のノードに解決します。必須ボーンの欠落、複数候補、同一ノードへの重複割り当ては取り込み時に通知します。有効な対応はアバター全体とクリップ素材に保存し、発行のモデル変換でも使います。体と衣装が同じ骨格の別スキンを参照する構成も取り込めます。対応表を編集した後は、元モデルの「再取り込み」を実行します。失敗した場合は前回の登録済みデータを保持します。 [衣装と体のスキン](衣装と体のスキン/衣装と体のスキン.md)・[Studio の取り込み処理](../../../../Authoring/AssetGltf.UnityAvatar.cs)・[発行時の取り込み処理](../../../../src/Import/Gltf/BuiltInGltfImporter.Vrm.cs)

元の Unity の基準姿勢と関節制限は対応表に保持します。現行のアニメーション評価は、GLB/glTF 側の骨格姿勢を参照します。Unity の関節制限、筋肉カーブ、Animator Controller の動作再現は検証対象として残っています。

Unity 6.6 の実エディターで生成した有効な Avatar から21件の役割と22件の基準姿勢を出力しました。Studio で固有名 `model_joint_Hips` を持つモデルを取り込み、発行用のモデル変換まで21件の対応、メッシュ1点、スキン1点を照合しました。Studio の画面を使った自動操作では、作者を入力して VRM 1.0 に書き出し、再取り込みできました。実ゲームでの足の接地、素材を多数含む既存 Unity キャラクター、VRoid Studio での実読み込みは未確認です。 [Unity の検証ログ](../../../../.artifacts/verification/android-vulkan-frame-budget-20261203/unity-humanoid/unity-export-final.log)・[モデル変換の結果](../../../../.artifacts/verification/android-vulkan-frame-budget-20261203/unity-humanoid/end-to-end-final.log)・[Studio の操作ログ](../../../../.artifacts/verification/android-vulkan-frame-budget-20261203/unity-humanoid/studio-unity.log)
