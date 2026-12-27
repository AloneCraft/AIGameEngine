# ゲーム中の機能（音・材質・動き・粒子・世界）

`Games/機能別サンプル` の展示で使い方を確かめられる部品の一覧と、守る決まりです。部品はシーンの JSON に書いて使います。

## 部品の一覧

| 機能 | 使う部品・型 |
|---|---|
| 鳴り続ける音 | `AudioSource` |
| [壁ごしの音](#壁ごしの音) | `AudioSource、AudioOcclusion` |
| [ゲームパッドの振動](#ゲームパッドの振動) | System の引数 `Rumble` |
| [言語ごとの文と字幕](#言語ごとの文と字幕) | `ScreenText、LocalizedText、Subtitles、TextLanguage` |
| 遠近の無い写し方（正投影） | `Camera（Orthographic）` |
| 選んだ動きを流す | `AnimationPlayer` |
| 道をたどる | `Spline、SplineFollower` |
| 道に沿った形 | `SplineMesh` |
| 鎖でつなぐ | `Joint（球）、JointSocket` |
| 扉と戻るばね | `Joint（蝶番、範囲、ばね）` |
| モーターで回す | `Joint（モーター）` |
| ばねの台 | `Joint（直動）` |
| 外れるつなぎ目 | `Joint（固定、外れる力）` |
| 出し続ける粒子 | `ParticleEmitter` |
| 立体の文字 | `WorldText` |
| 場所ごとの写し方 | `PostProcessVolume（範囲）` |
| 透ける物 | `SurfaceMaterial（Blend、TwoSided、Refraction）` |
| 抜き | `SurfaceMaterial（Blend=Masked、MaskThreshold）` |
| 表面の取り替え | `SurfaceMaterial` |
| 流れる模様 | `SurfaceMaterial（Offset）` |
| 貼り絵（デカール） | `SurfaceMaterial（Blend=Decal）` |
| 画面に映るカメラ（描画先テクスチャ） | `SceneCapture、SurfaceMaterial（capture:名前）` |
| 材質で画像へ描き足す（波、汚れ、模様） | `EngineHost.Canvases.Draw（名前、幅、高さ、材質）`、材質の計算の `//@canvas`、`SurfaceMaterial（capture:名前）` |
| 世界の中に置く画面（看板や操作盤） | `EngineHost.Panels.Open（名前、幅、高さ）、SurfaceMaterial（capture:名前）` |
| 彫り込み（視差） | `SurfaceMaterial（HeightMap、HeightDepth）` |
| 光が中へ回り込む表面 | `SurfaceMaterial（Scattering）` |
| 透明な膜（クリアコート） | `SurfaceMaterial（ClearCoat）` |
| [アニメ調の段の影と輪郭線](../視覚効果/トゥーン/lv2.md)（Windows） | `SurfaceMaterial（Toon…、Outline…）` |
| 重ねる層 | `SurfaceMaterial（Layer…）` |
| ピントの合う距離（被写界深度） | `PostProcessVolume（FocusDistanceMeters、ApertureFStop）` |
| 動きのぶれ | `PostProcessVolume（MotionBlurAmount）` |
| 広い光のにじみ | `PostProcessVolume（BloomSpread）` |
| 絵の仕上げ | `PostProcessVolume（Vignette、ChromaticAberration、FilmGrain、Saturation、Contrast、Tint）` |
| 光の筋（体積の霧） | `ExponentialHeightFog（Volumetric）` |
| 動きで進む体（ルートモーション） | `AnimationPlayer（RootMotion）` |
| 表情（モーフ） | `MorphWeight` |
| 体格の違う体へ動きを移す（リターゲット） | `AnimationPlayer（RetargetFrom、RetargetJoints）` |
| 目で追い、手を伸ばす（制御リグ） | `RigGoal、JointAttachment` |
| 動きを選んで歩く（モーションマッチング） | `MotionMatching` |
| 決めた時刻に動かす演出（シーケンサー） | `Sequence、SequenceTarget` |
| [力が抜ける体（ラグドールと物理アニメ）](#ラグドールの強さ) | `Ragdoll（Active、Root、RootMoves、Joints、Weight、Strength）` |
| 揺れる髪 | `Hair` |
| 状態で行動を選ぶ（状態木） | `StateTree` |
| [線でつないだノードで行動を選ぶ（Behavior Graph）](行動のグラフ/lv1.md) | `IBehaviorGraph、IBehaviorAction` |
| よけ合う群衆（群衆の回避） | `CrowdAvoidance` |
| はねる火花（たくさんの粒子） | `GpuParticles（Collides）` |
| 動いた跡（リボン） | `Trail` |
| 花火（粒子から粒子へ） | `GpuParticles（Source、Handoff）` |
| 炎と煙（流れの計算） | `GasVolume、GasEmitter、SoftCollider` |
| 風になびく布 | `Cloth、SoftCollider` |
| 壊れた所から土けむり（壊れた知らせ） | `DestructibleState（BreakSerial、LastBreakPosition）` |
| 光を受ける煙 | `GpuParticles（Look=Smoke）` |
| 渦に集まる 20 万個 | `GpuParticles（Attraction、Vortex）` |
| 波が立つ水面と、浮く物 | `WaterSurface、SoftCollider` |
| 低い所へ流れ、たまり、あふれ、門や板でせき止められ、物を浮かせて流し、物が動くと波が立つ水。水際、さざ波、泡、滝、しぶきも出る（[流体](../物理演算/流体/lv2.md)。使った面は [水門の荷運び](../../Games/水門の荷運び/Scenes/Lvl_水門の荷運び.json)） | `WaterFlow、WaterSource、Waters` |
| 壊れる様子の記録と再生 | `DestructionReplay` |
| 規則で植える | `Scatter` |
| 近づくと読み込む区画 | `StreamedScene、SceneStreaming` |
| 層を切り替える | `DataLayer、StreamedScene` |
| 地形に筆を入れる | `TerrainBrush、TerrainCollider、Scatter（OnTerrain）` |
| 動く絵の板 | `Sprite` |
| 画面の部品（[作り直しの設計案](../ゲーム画面のUI/lv1.md)がある） | `UiPanel、UiElement、UiInput` |
| 計算で作る音 | `SynthSource` |
| 通信で動きを写す | `NetworkSession、Replicated` |
| 文字で並べる面 | `TileMap、TileMapCollider` |
| 場所の響き | `ReverbZone` |
| 計算で作る形（箱、曲がった板、帯。頂点の色も付けられる） | `ProceduralMesh`、`ProceduralShape` |
| 流れる煙と水（プラグイン `Smoke`、`Liquid`） | `Smoke`、`SmokeSource`、`Liquid`、`LiquidSource` |
| ビルドのときに C# から焼く形、動き、絵（[書き方](../視覚効果/流体と形の計算/lv2.md#形と動きを焼く事実)。プラグイン `Recipes`） | `ShapeMotion`、`StaticMesh`、`Sprite` |

## コードから部品の組を作るとき

- `CreateDeferred` で作る組は、System に `Spawn(ref A,ref B)` を宣言します。
- シーンの読み込みと違い、実行時の部品（`IRuntimeComponent<T>`。例 `SurfaceMaterialRuntime`、`SpotLightRuntime`）は自動で付きません。一緒に渡します。渡さないと、材質・文字・明かりが効きません。

## 剛体をコードから動かすとき

動いている剛体の場所、向き、速度は、物理が持ちます。`RigidBody` がある物の `Transform`、`PhysicsRotation`、`PhysicsVelocity` に書いても取り込まれず、次のティックで上書きされます。`Host.Physics.Commands(Transform.Frame)` の命令で動かします。

| したいこと | 命令 |
| --- | --- |
| 押す | `Impulse`、`Force`、`ForceAtPoint`、`Torque` |
| 速度を決める | `SetVelocity` |
| `Kinematic` の剛体を動かす | `SetKinematicTarget` |
| `Dynamic` の剛体を別の場所へ移す | `Teleport` |

命令は、送り元の番号（`SourceStableId`）の小さい順に効きます。番号 0 は、ラグドールが姿勢を追いかける命令に使います。ゲームは 1 以上を使うと、押した力が消えません。

## ラグドールの強さ

`Ragdoll` の `Strength` は、体が動きの姿勢を追いかける強さです。

| `Strength` | 体の動き |
| --- | --- |
| 0 | 力が抜けて落ちる |
| 0 と 1 の間 | 押されると動き、元の姿勢へ戻る。小さいほど、重さで姿勢が崩れ、戻りも遅い |
| 1 | 姿勢をほぼ保つ。60 ティック毎秒で、重さによるずれは約 8 mm。0.5 なら約 1.6 cm |

`Root` に関節の名前を書くと、その関節は動きのとおりに動き、そこから先だけが物理で動きます。例えば `spine` なら、上半身だけになります。

[機能票 `physics.ragdoll-follow`](../../features/physics.ragdoll-follow/feature.json) が、[検査用のゲーム](../../tests/RagdollProbe/Probe.cs)で確かめます。

## StateTree を保存するとき

- 今の状態、入ってからの時間、`Done`、`Set` で渡した値は、保存に入ります。読み直すと続きから動きます。
- 保存のために特別に書くことはありません。`Memory` はエンジンが使う値です。
- 保存した後に、JSON の状態の名前を変えると、その状態にいた物は始めからになります。[詳しい決まり](../スケーラビリティ/入出力/lv2.md#statetree-の続き)があります。

## 壊れる物の割れ方を読むとき

- 割れたか、破片がいくつ残るかは、`DestructibleState` を読みます。
- `DestructibleFracture`、`DestructionTouch`、`ForceFieldPush` は、エンジンが別の Entity に作る記録です。ゲームからは書き換えません。
- 割れた後に保存しても、読み直すと続きから割れます。[使う時の注意](../スケーラビリティ/入出力/lv2.md#エンジンが遊んでいる間に作る物)があります。

## 明かりの選び方

- 画面の 16 画素の区画ごとに、使える明かりの数には上限があります。
- シーンに置いた光を、光る材質から作った光より先に選びます。
- 光る面と面の光は、面積を掛けた明るさで比べます。
- 光る面の光が届く範囲は、0.005 lx まで弱まる距離に縮めます（下限 0.25 m、上限 `RangeMeters`）。小さな字や印が画面全体の枠を取らないためです。

## 壁ごしの音

`AudioSource` と同じ物に `AudioOcclusion` を付けると、耳との間に形（`Collider`）がある間、音が小さくこもって聞こえます。

| 値 | 意味 | 初めの値 |
| --- | --- | --- |
| `Layers` | 音を遮る物理の層 | すべて |
| `Volume` | 全部遮られた時の音量の倍率 | 0.35 |
| `CutoffHertz` | 全部遮られた時に、これより高い音を弱める。0 ならこもらせない | 900 |
| `Width` | 音源の左右に離して確かめる幅（m） | 0.5 |

- 耳から音源へ 3 本の光線を飛ばし、遮られた本数で決めます。角の近くでは途中の大きさになります。
- 音源と耳の物、その親の形と、通り抜けられる形（トリガー）は数えません。
- 調べるのは音源ごとに 0.1 秒おきで、音量は 0.15 秒ほどかけて変わります。
- こもった音は、高い音を弱めた音を 1 度作って使い回します。切り替わる時に、音を鳴らし直します。
- `Audio.Play` で位置を指定した効果音は、鳴らす時の遮られ方を使います。
- 壁を回り込んで届く音（回折）、壁の材質や厚さによる違いは計算しません。`CustomAudio` の音には効きません。

## ゲームパッドの振動

System の引数に `Rumble Rumble` と書き、`Rumble.Play(低い振動, 細かい振動, 秒)` で震わせます。強さは 0 から 1 です。重なる間は強い方を使い、同時に 16 個までです。`Rumble.Stop()` で止めます。

震えるのは Windows の XInput のコントローラー 1 台だけです。Android とブラウザーでは何も起きません。自動操作で動かしている間は、装置へ送りません。

## 言語ごとの文と字幕

文の表は JSON で書きます。1 つ目の言語が、文の無い時の代わりになります。

```json
{"ja":{"start":"始める","hello":"こんにちは"},"en":{"start":"Start","hello":"Hello"}}
```

- `ScreenText` と `LocalizedText`（`Table` は表の道、`Key` は文の名前）を付けると、今の言語の文が出ます。
- 言語は、場面に 1 つ置く `TextLanguage` の `Language`（`ja`、`en` など）で選びます。`en-GB` が表に無ければ `en` を使います。
- 字幕は、`AudioSource`、`ScreenText`、`Subtitles` を同じ物に付けます。`Cues` に `0-2.5=hello;3-5=bye` のように、開始秒-終了秒=文の名前 を並べます。音が鳴っている間、その位置の文を出し、区間の外では隠します。
- **日本語を出すには、日本語の字を焼いた字体（`.cgefont`）を `ScreenText.Font` に指定します。** エンジン付属の Roboto には日本語の字がありません。

画面ファイル（`.cgeui`）と `WorldText` の文は、この表を使いません。`Audio.Play` で鳴らした効果音には、字幕は付きません。音が遠くて聞こえなくても、字幕は出ます。端末の言語を自動で選ぶことはしません。

## 確かめた範囲

- 合格の基準は Windows です。
- 壁ごしの音、振動、言語と字幕は、窓を開かずに Linux で処理順と値を確かめました。**実際の音の聞こえ方、コントローラーの振動、画面の表示は確かめていません。**
- Android とブラウザーは、組み立てが通ることだけを確かめています。上の部品の表示と動作は確かめていません。[画面ファイル](../ゲーム画面のUI/lv1.md)を出す `UiScreen` だけは、PC の上のエミュレーターとブラウザーで、表示と操作を確かめています。ブラウザーでは、画面の字 `ScreenText` が出ることも確かめています。実機では確かめていません。
