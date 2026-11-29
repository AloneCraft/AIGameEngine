# TopDown の変更レビューと取り消し

Studio の AI チャットで `Gold Pickup の取得点を 25 から 40 に変更して` と依頼すると、変更が提案された場合は差分画面で対象ファイルと変更前後の値を確認できます。「選択したファイルに適用」で、選んだファイルを保存します。「AI 変更を元に戻す」で、現在のゲームで最後に承認した既存ファイルの一括変更を取り消せます。

取り消し時には保存済みのリビジョンを照合します。後からファイルが変更されていた場合は、競合を表示して取り消しを中止します。新規ファイルを含む承認はこの取り消しの対象外です。取り消し履歴は Studio の実行中に保持します。

## FirstPerson の出口条件とデスクトップの競合検出

[FirstPersonの出口条件と競合検出](../FirstPersonの出口条件と競合検出/FirstPersonの出口条件と競合検出.md)

## ブラウザー版 Studio

単一ファイルの提案は「作業中の内容に反映」を選び、「保存」で確定します。複数ファイルの提案は差分画面の「選択した変更を保存」で確定します。AI パネルの「AI 変更を元に戻す」で、プロジェクトごとに最後に保存した一件を OPFS に書き戻します。履歴は現在の Studio セッションで保持します。

取り消し時に開いているファイルに未保存の編集がある場合は、先に保存または破棄します。対象ファイルが最後の AI 保存後に変わっていた場合は、リビジョンの競合を表示し、変更セット全体の取り消しを中止します。

- [ブラウザー版の変更レビューと取り消し](../../../Studio.Desktop/BrowserFilesPane.Ai.cs)

## 外部 MCP から提案する

1. Studio で対象シーンを開き、外部 MCP の `studio_inspect_scene` でシーンの現在リビジョンとノード ID を得ます。
2. `studio_propose_scene` にリビジョンと編集一覧を渡します。取得点の例は `kind: set_member`、対象の `id`、`component: TopDown_Pickup.Pickup`、`member: Points`、数値の `value` を指定します。
3. Studio で差分を確認して承認します。承認すると開いているシーンの下書きだけが更新されます。「保存」で確定してからゲームを実行します。
4. 「編集を元に戻す」で MCP 編集を取り消し、もう一度保存します。または、外部 MCP から `studio_undo_scene` と `studio_save_scene` を新しいリビジョンで順に呼びます。

提案ツールはレビューを表示した時点で、変更前のシーンを返します。承認を待って MCP 呼び出しを開き続ける必要はありません。レビュー中は `studio_inspect_scene` で読み取ることができます。別の更新要求はレビュー後に送ってください。既存の `studio_edit_scene` は、承認画面を経由せず下書きを直接変更する操作です。

- [Studio の差分レビューと AI 取り消し](../../../Studio.Desktop/StudioPage.Review.cs)
- [Studio の MCP 提案と取り消し](../../../Studio.Desktop/StudioPage.StudioConnection.cs)
- [外部 MCP のツール](../../../Mcp/StudioTools.cs)
- [取得点を対象にした Studio と外部 MCP の検証](../../../tests/StudioDesktopProbe/TopDownScoreReviewProbe.cs)

## 確認結果

ブラウザー版の Release 発行物で、ローカルの定型提案を使い、TopDown のシーンと C# の変更を承認しました。取り消し後の両方のテキストが提案前と完全に一致し、そのプロジェクトの ZIP が WebGPU 実行受付に渡ることを確認しました。保存後の別編集と競合した場合は Studio のステータス欄にエラーが表示されました。検証用の受付が受け取った ZIP を SDK で発行し、実 GPU のブラウザーで起動しました。通常クリックと長押しで同じキャラクターが移動し、目的地のマーカーが描画されました。取り消した変更が含まれないことは、発行前のシーンと C# のリビジョン、および実行時の検証マーカーで確認しました。

単一ファイルでは、差分を作業中のシーンに反映した時点で OPFS のリビジョンが変わらず、保存で変更され、取り消しで元のリビジョンとテキストの両方に戻ることを確認しました。

- [単一ファイルの取り消し前後のリビジョン](../../../.artifacts/verification/browser-ai-undo-20261129-102705/single/single-result.json)
- [複数ファイルの取り消し後の画面](../../../.artifacts/verification/browser-ai-undo-20261129-102705/restored.png)
- [取り消し時の競合表示](../../../.artifacts/verification/browser-ai-undo-20261129-102705/undo-conflict-observed.png)
- [WebGPU での再プレイログ](../../../.artifacts/verification/browser-ai-undo-20261129-102705/restored-runtime.log)


Studio のチャット送信ボタンからローカルの定型応答を受け取り、Gold Pickup の取得点を 25 から 40 にする差分を表示しました。承認前と取り消し後の保存済みシーンは元の値でした。推論サービスへの送信は今回の試験に含まれません。

外部 MCP の別プロセスから提案を送って却下と承認を試しました。却下と承認直後にはディスク上のシーンが変わらず、保存で 35 点になり、取り消して再保存すると 25 点に戻りました。チャットと MCP で得たシーンをそれぞれ .NET SDK でビルドし、同じ Windows 入力を再生しました。合計は AI 案で 50 点、MCP 案で 45 点、取り消し後で 35 点でした。三条件とも 55 フレームを描画し、D3D12 デバッグレイヤーのエラーは 0 件でした。

- [チャット操作と外部 MCP の試験記録](../../../.artifacts/verification/topdown-score-review/chat-review.log)
- [AI 案のプレイ画面](../../../.artifacts/verification/topdown-score-review/roundtrip/ai-applied-play.png)
- [MCP 案のプレイ画面](../../../.artifacts/verification/topdown-score-review/roundtrip/mcp-applied-play.png)
- [取り消し後のプレイ画面](../../../.artifacts/verification/topdown-score-review/roundtrip/restored-play.png)
