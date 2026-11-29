# TopDown の画面遷移と進行保存

TopDown Pickup は保存済みの得点をタイトルに表示します。Enter、ゲームパッドの A（南ボタン）、またはクリック・タップで開始できます。アイテムを2つ拾うと、粒子の再生後に結果と得点が表示されます。決定操作で探索に戻れます。タイトル、結果、設定とプレイ中の HUD は同じ `ScreenText` から描画されます。

Esc またはゲームパッドの Start でポーズと再開を切り替えます。F または X（西ボタン）で設定を開き、F、X、Esc、Start のいずれかで設定を開いた画面に戻ります。タイトル、ポーズ、設定、結果には固定ティックが進まない状態を使います。

マウスやタッチでも、タイトル・結果・ポーズで0.5秒以上押して離すと設定が開きます。設定では短いタップで取得音を切り替え、長押しで元の画面へ戻ります。画面をまたいだ押下はメニュー操作に使いません。

M または Y（北ボタン）で取得音をオン・オフにできます。アイテムを取得したときと音の設定を変更したときに、得点・どのアイテムを取得したか・取得音設定を同じ MessagePack ファイルに保存します。再起動すると得点が戻り、取得済みアイテムは再加算されません。各アイテムの `Slot` は同じレベルで重複しない 1～32 の番号にします。

Windows の標準保存先は `%LOCALAPPDATA%/AIGameEngine/TopDownPickup/progress.msgpack` です。検証時は `TOPDOWN_PICKUP_SAVE` で別の場所を指定できます。現行の保存形式は [バージョン, 総得点, 取得済みビット, 取得音をオフにするか] です。バージョン 1 の保存は得点と取得済み状態を読み込み、取得音を既定のオンにします。未対応バージョンや読めないファイルは上書きしません。

## 再現手順

[取得ゲームの作成手順](../TopDownの取得アイテム/TopDownの取得アイテム.md) で生成した Windows ゲームの DLL を指定し、新しい証跡ディレクトリに対して実行します。

```powershell
pwsh -NoProfile -File tests/StudioDesktopProbe/Test-TopDownProgress.ps1 -GameDll '<TopDown Pickup.dll のパス>' -Evidence '<新しい証跡ディレクトリ>'
```

- [ゲームコード](../../../tests/StudioDesktopProbe/Fixtures/TopDownPickup.cs.txt)
- [停止・再開と保存・復元の実行試験](../../../tests/StudioDesktopProbe/Test-TopDownProgress.ps1)

ゲームパッド操作と Android Vulkan の保存・復元は実機未確認です。WebGPU の保存と復元は [対象環境の検証結果](../TopDownの対象環境/TopDownの対象環境.md) を参照してください。

## 確認結果

Windows · D3D12 の実行試験では、タイトルから開始し、ポーズと再開の両時点で固定ティック 56 を確認しました。ポーズ中にはキャラクターの位置も変化しませんでした。再開後にアイテムを2つ拾うと、結果画面に35点が表示されました。プレイ中から押していたクリックを離しても結果画面は表示され続けます。

別プロセスで35点と取得済み状態を復元し、同じ経路での再加算は0回でした。タイトルから設定を開いて取得音をオフにすると、同じ操作に対する音声の再生開始が2回減りました。再起動後の設定でもオフが表示されました。バージョン1の互換読み込みと、未対応バージョンの元ファイルの保持も確認しました。

- [実行結果](../../../.artifacts/verification/topdown-menus/windows-settings/result.json)
- [タイトル](../../../.artifacts/verification/topdown-menus/windows-settings/title.png)・[結果](../../../.artifacts/verification/topdown-menus/windows-settings/played.png)・[再起動後の設定](../../../.artifacts/verification/topdown-menus/windows-settings/muted-restored.png)

WebGPU 版は Edge の実 GPU で、タイトル、設定、ブラウザーが送ったタッチでの開始、取得音の再生2回、35点の結果表示、探索への復帰、再読み込み後のタイトルでの35点の復元を確認しました。[WebGPU の実行結果](../../../.artifacts/verification/topdown-menus/webgpu-result.json)

マウス操作を再生した Windows 試験で、長押しで設定を開き、短いクリックで取得音をオフ、長押しでタイトルへ戻り、短いクリックで開始できました。プレイヤーの水平位置はこの操作中に変化しませんでした。Edge の WebGPU ではブラウザーが送ったタッチだけで取得音をオフにし、再読み込み後に設定へ入り直してオフの復元を確認しました。その後、タッチでオンに戻してゲームを開始し、取得音2回と35点を確認しました。[Windows のマウス試験](../../../.artifacts/verification/topdown-touch-menu/windows/result.json)・[WebGPU のタッチ試験](../../../.artifacts/verification/topdown-touch-menu/result.json)

タッチ設定を含む Android Vulkan 版は Release（AOT なし）の APK を生成し、署名を検証しました。端末は消灯していたため、タイトルのタップ開始、設定、プレイと復元の実機確認が残っています。[APK の記録](../../../.artifacts/verification/topdown-touch-menu/android-result.json)
