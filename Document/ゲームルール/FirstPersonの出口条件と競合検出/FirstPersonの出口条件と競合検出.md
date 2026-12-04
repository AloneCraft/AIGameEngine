# FirstPersonの出口条件と競合検出

デスクトップの外部 MCP で提案を承認するときは、Studio の下書きと保存先ファイルの両方のリビジョンを確認します。確認中に別のエディターで同じシーンを保存した場合は、古い提案の承認時に競合を表示します。シーンを再読込して、新しい内容から提案を作り直してください。

保存先で競合が起きたときの画面案内、再読込後の出口条件の差分、取り消しの戻り先は、[競合後の再提案](競合後の再提案/競合後の再提案.md)に記載します。

FirstPerson の出口条件では、必要数を 2 から 1 に変える提案をチャットと外部 MCP から個別に試せます。次の試験は隔離した `FirstPerson Course` の親フォルダーを `--games` に指定します。チャットの応答はローカルの定型プロセスで生成し、外部 MCP は stdio で実際に起動します。適用、取り消し、MCP 提案の却下、確認中に必要数を 3 に手編集した際の競合を検証します。[操作試験](../../../tests/StudioDesktopProbe/TopDownScoreReviewProbe.cs)・[必要数を持つ隔離シーンでの再試験](../../../.artifacts/verification/round2/review-contract/after.log)

```powershell
dotnet run --project tests/StudioDesktopProbe -- --firstperson-course-review-ui --games '<検証用の Games>' --evidence '<試験結果の出力先>'
```

Studio で制作した FirstPerson コースのコピーで、接続済みの Codex CLI に「出口の必要数を2から1にする変更を提案して」と一度送信しました。Studio が表示した差分を適用すると必要数が 1 になり、Undo で 2 に戻りました。外部 MCP は別プロセスから同じ変更を提案し、却下、適用、保存、取り消しを通しました。レビュー中に手編集した値 3 は両経路で保持しました。チャットの競合試験には定型応答を使いました。[Studio と実 AI・外部 MCP の記録](../../../.artifacts/verification/round2/review-live.log)

実 AI と MCP の適用後のシーンは、どちらも Windows D3D12 でプレイしたファイルと SHA-256 が一致しました（`FDD1B8D7…`）。同じ前進入力で、必要数 1 のときは最初の地点で出口が開き、取り消し後（`684EBA24…`）は最初の地点で閉じたまま、2 番目で開きました。各条件で 160 フレームを描画しました。[プレイ記録](../../../.artifacts/verification/round2/review-real/plays.log)・[実行と出口判定の照合](../../../tests/StudioDesktopProbe/verify_firstperson_review_play.py)

[親機能の操作と仕様](../AIとMCPの変更レビュー/AIとMCPの変更レビュー.md)
