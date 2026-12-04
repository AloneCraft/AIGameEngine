# Undo 後の保存状態

保存済みのシーンに部品を一つ配置した後で Undo すると、元の内容が画面に戻り、「未保存」の表示が消えます。Redo すると再び「未保存」を表示します。

四巡目の確認では、初回の表示変更だけでは Undo しても「未保存」が消えませんでした。編集欄が 51,982 文字、保存済みファイルが 53,570 文字で、改行を揃えると本文は完全に一致しました。下書きの表示時にファイルの生テキストを変更判定の基準に代入していたためです。修正後は、保存時に編集欄で使っていた改行表現の基準を引き継いで履歴を再生します。同じ配置・Undo・Redo を通して各状態の表示と保存前のディスクの保全を確認しました。[原因を切り分けた記録](../../../../../.artifacts/verification/lv4-firstperson/SaveState/diagnostic/studio.log)・[修正後](../../../../../.artifacts/verification/lv4-firstperson/SaveState/verified/studio.log)・[下書きの表示](../../../../../Studio.Desktop/StudioPage.Inspector.cs)・[回帰試験](../../../../../tests/StudioDesktopProbe/FirstPersonCourseProbe.cs)
