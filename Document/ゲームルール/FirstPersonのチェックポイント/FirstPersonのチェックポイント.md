# FirstPerson のチェックポイントコース

新規の FirstPerson ゲームで `Scenes/Lvl_FirstPerson.json` を開き、「階層」のシーン部品から **Checkpoint Course** を選び、「部品を配置」「保存」を押します。既定の開始位置から前方にチェックポイント A、B、出口が並びます。それぞれの位置は個別の Entity の Transform で変更できます。

各地点には番号と効果音のプロジェクト相対パスがあります。取得可能な範囲はその地点のボックス Collider の半径で、プレイヤーの中心を同じ参照フレームの論理座標で判定します。取得済みの番号を ECS のビットマスクに記録し、初回の取得で効果音を鳴らします。親の `RequiredCount` が出口を開くために必要な地点数です。既定値は 2 です。

進行は取得時と出口通過時に MessagePack で保存します。プレイ中は **K** で保存、**N** で新規、**L** で続きから再開できます。新規を選んだ直後は直前の保存スロットを維持し、次の取得または明示的な保存で更新します。ゲーム再起動時は保存済みの進行を読み込みます。

- [コース部品](../../../Templates/FirstPerson/Parts/CheckpointCourse.part.json)
- [取得・出口・HUD](../../../Templates/FirstPerson/Gameplay/CheckpointCourse.cs)
- [取得範囲と進行状態](../../../Templates/FirstPerson/Gameplay/CheckpointProgress.cs)
- [進行の保存形式](../../../Templates/FirstPerson/Gameplay/CourseProgressStore.cs)
- [チェックポイントの取得の試験](../../../AIGameEngine.Tests/FirstPerson/CheckpointCourse.cs)・[進行の保存の試験](../../../AIGameEngine.Tests/FirstPerson/CourseProgressStore.cs)・[部品の配置の試験](../../../AIGameEngine.Tests/Authoring/SceneEditing.Parts.cs)
- [Studio の制作手順を実行する試験](../../../AIGameEngine.Studio.Probe/FirstPersonCourseProbe.cs)

## 確認した範囲

Windows の Uno ヘッドレスホストで Studio の作成ボタンから `FirstPerson Course` を作り、「部品を配置」「保存」「再読込」を実行しました。再読込したシーンに Checkpoint Course と子の Checkpoint A、Checkpoint B、Exit があり、保存済みリビジョンが一致しました。

取得音はゲームに同梱するモノラル 24 kHz、0.21 秒の [Checkpoint.wav](../../../Templates/FirstPerson/Assets/Sounds/Checkpoint.wav) です。最終の制作試験では、このファイルを WAV インポーターに渡し、インスペクターで A の `SoundPath` を取り込み先に変更しました。編集直後の保存と再読込で参照が残り、取り込んだ WAV と原本のバイト列が一致しました。B は同梱した音を直接参照しています。

Windows の初期描画試験では、コース親に Transform が欠落すると、子のワールド変換を解決できず `NonInvertible` で停止しました。親に単位 Transform を追加した同条件で 160 フレームを描画し、出口通過を表す保存値 `93 01 03 C3` を確認しました。空間を持つ子を含むバージョン 2 の部品では、配置時にその祖先すべての Transform を検証します。

エンジンソース版のテンプレートと、SDK 0.1.0-dev.209 を参照する生成コースの C# を Windows ターゲットでコンパイルし、両方で警告・エラー 0 件でした。この確認ではモデルの再変換を省略しました。

取得・保存・部品配置の回帰試験は 4 件合格しました。A→B と B→A、同じ境界での連続接触、二つの範囲が重なるケース、範囲外からの接触、保存直後の MessagePack の値、進行再開、必要数を変更したゲームへの復元、不正な保存データの拒否を確認しました。階層部品を二つ配置したときの子 ID の独立性と、子に未解決の Entity 参照がある部品の拒否も確認しました。[回帰試験](../../../tests/AuthoringTests/FirstPersonCourse.cs)
