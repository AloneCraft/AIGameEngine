# FirstPersonの再ビルドと再停止

Studio の C# 編集画面で `Course.` の位置にメンバー候補 `Finished` が表示されました。Windows の取得処理を NetCoreDbg で実行すると、`Gameplay/CheckpointCourse.cs` の 51 行で停止し、ウォッチに `Course.Count = 1`、`Parent.Entity.Id = 61` が表示されました。次に停止行の直前に `var ObservedCount=Course.Count+10;` を挿入して保存し、ブレークポイントを設定し直して SDK で再ビルドしました。再実行は 52 行で止まり、追加したローカル変数が 11、対象 Entity は 61 でした。各試験は独立した進行保存先を使います。[Studio の停止・式評価の記録](../../../.artifacts/verification/round2/debug/verified.log)・[編集と再実行の操作試験](../../../tests/StudioDesktopProbe/FirstPersonCourseDebuggerProbe.cs)

生成ゲームのソリューションを Visual Studio 18 で開いて「デバッグ開始」を実行し、VS Code 1.148 では C# Dev Kit から生成済みの FirstPerson 起動構成を実行しました。それぞれ RTX 4060 Ti で 30 フレームを描画し、D3D12 デバッグ層のエラーは 0 件でした。試験には開発版 SDK dev.209 と、元入力を照合済みの FirstPerson モデル 29 件の変換キャッシュを使用しました。モデル入力と各 IDE の出力は独立したコピーにします。[Visual Studio の実行結果](../../../.artifacts/verification/round2/visual-studio-final/result.json)・[VS Code の実行結果](../../../.artifacts/verification/round2/vs-code-final/result.json)・[VS Code のデバッグアダプター](../../../.artifacts/verification/round2/vs-code-final/extension.log)

[親機能の操作と仕様](../Studioのデバッグ/Studioのデバッグ.md)
