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
| 計算した画素を画像へ書く | `EngineHost.Canvases.Write（名前、幅、高さ、画素）`、`SurfaceMaterial（capture:名前）` |
| GPU の計算（大きな格子や、たくさんの粒の見た目） | `EngineHost.Compute（Program、Run、Copy、Picture、Read）`、計算の素材 `.cgecompute`。Windows だけ。機種で細かい桁が変わるので、遊びの結果には使わない |
| 煙や雲の中身を材質で決める | 材質の計算の `//@blend Volume`（`Extinction` が濃さ）。箱の中を進んで足し、影も落とす。Windows だけ |
| 材質から、近くの面までの距離を読む（物の近くの汚れ、水際の泡） | 材質の計算の [`Texture3D<float> 名前[4] : register(t0, space2)`](../../src/CodeAnalysis/Contracts/ShaderArtifacts/MaterialProgramDocument.cs)。シーンに `GlobalDistanceField` を置いたときだけ読める。遠さは、粗い段の升 4 個分で頭打ちになる。Windows だけ |
| 世界の中に置く画面（看板や操作盤） | `EngineHost.Panels.Open（名前、幅、高さ）、SurfaceMaterial（capture:名前）` |
| 画面 UI の後ろをぼかす箱と、材質で塗る絵 | `ScreenImage（BackdropBlur、Material）、ScreenSnapshot（capture:名前）` |
| 彫り込み（視差） | `SurfaceMaterial（HeightMap、HeightDepth）` |
| 光が中へ回り込む表面 | `SurfaceMaterial（Scattering）` |
| 透明な膜（クリアコート） | `SurfaceMaterial（ClearCoat）` |
| [アニメ調の段の影と輪郭線](../視覚効果/トゥーン/lv2.md)（Windows） | `SurfaceMaterial（Toon…、Outline…）` |
| 重ねる層 | `SurfaceMaterial（Layer…）` |
| ピントの合う距離（被写界深度） | `PostProcessVolume（FocusDistanceMeters、ApertureFStop）` |
| 動きのぶれ | `PostProcessVolume（MotionBlurAmount）`。物の移動のほか、骨・表情・布で動く頂点もぶれる。`MovingMesh` は `MovingShape（HasEarlier、Earlier）` に前の場所を書いた形だけ。`ModelCrowd` と、材質が動かす頂点はぶれない。Windows だけ |
| 画面全体に掛ける材質（色の反転、輪郭、段の付いた色など） | `PostProcessVolume（Materials）`、材質の計算の `//@blend Screen` と `//@screen`。Windows だけ |
| 広い光のにじみ | `PostProcessVolume（BloomSpread）` |
| [画像の形に広がるにじみ](#レンズと色の表) | `PostProcessVolume（BloomMethod=Convolution、BloomKernel…）`。Windows だけ |
| [レンズの光（明るい物の反対側に出る形）](#レンズと色の表) | `PostProcessVolume（LensFlare…）`。Windows だけ |
| [レンズの汚れ（にじみで浮かぶ模様）](#レンズと色の表) | `PostProcessVolume（BloomDirt…）`。Windows だけ |
| [色の表（LUT）](#レンズと色の表) | `PostProcessVolume（ColorTable、ColorTableIntensity）`。Windows だけ |
| [明るさの場所ごとの色の補正](#レンズと色の表) | `PostProcessVolume（ColorGrading）`。Windows だけ |
| [自動の露出が測る画素の範囲](#レンズと色の表) | `PostProcessVolume（AutoExposureLowPercent、AutoExposureHighPercent）`。Windows だけ |
| [周りの景色の画像から足す光](#レンズと色の表) | `PostProcessVolume（AmbientImage…）`。Windows だけ |
| 絵の仕上げ | `PostProcessVolume（Vignette、ChromaticAberration、FilmGrain、Saturation、Contrast、Tint）` |
| 光の筋（体積の霧） | `ExponentialHeightFog（Volumetric）` |
| 動きで進む体（ルートモーション） | `AnimationPlayer（RootMotion）` |
| 表情（モーフ） | `MorphWeight` |
| 体格の違う体へ動きを移す（リターゲット） | `AnimationPlayer（RetargetFrom、RetargetJoints）` |
| 目で追い、手を伸ばす（制御リグ） | `RigGoal、JointAttachment` |
| 動きを選んで歩く（モーションマッチング） | `MotionMatching` |
| 決めた時刻に動かす演出（シーケンサー） | `Sequence、SequenceRole、SequenceTarget` |
| [力が抜ける体（ラグドールと物理アニメ）](#ラグドールの強さ) | `Ragdoll（Active、Root、RootMoves、Joints、Weight、Strength）` |
| 揺れる髪（球から生やす形と、毛筋の素材 `.cgehair` の形） | `Hair` |
| 状態で行動を選ぶ（状態木） | `StateTree` |
| [線でつないだノードで行動を選ぶ（Behavior Graph）](行動のグラフ/lv1.md) | `IBehaviorGraph、IBehaviorAction` |
| よけ合う群衆（群衆の回避） | `CrowdAvoidance` |
| はねる火花（たくさんの粒子） | `GpuParticles（Collides）` |
| 動いた跡（リボン） | `Trail` |
| 花火（粒子から粒子へ） | `GpuParticles（Source、Handoff）` |
| 炎と煙（流れの計算） | `GasVolume、GasEmitter、SoftCollider` |
| 風になびく布（四角い旗や幕） | `Cloth、WindSource、SoftCollider` |
| [体に付いた布（服、マント）](#体に付いた布) | `SkinnedCloth、WindSource、SoftCollider` |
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
| [画面の部品](../ゲーム画面のUI/lv1.md) | `UiScreen、UiInput`、画面ファイル `.cgeui`、見た目ファイル `.cgeuitheme` |
| 計算で作る音 | `SynthSource` |
| 今鳴っている音の、高さごとの強さ（音に合わせて動く見た目） | `Audio.Decibels（左右、高さ、幅）` |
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

## 体に付いた布

`SkinnedCloth` は、`SkeletalMesh` を持つ物の子に、位置と向きのずれ無しで置きます。素材は `.cgecloth` です。

- 素材は、計算する粗い形と、見せる細かい形を持ちます。留めた点は体と一緒に動き、残りは重力と風で揺れます。
- 点ごとに、体から離れてよい距離、体の内側へ入れない深さ、体へ引き戻す強さを持てます。
- 素材の決めた体の形（丸い棒と箱）と、場面の `SoftCollider` に当たります。1 枚の布の中での当たりは、素材で入れます。
- 同じ体に布を重ねるときは、外側の布の `Layer` を大きくします。大きい番号の布は、小さい番号の布の表の外側を通ります。内側の布は、外側の布に押されません。同じ番号（初めの値は 0）の布どうしは当たりません。
- `Simulated` を切ると、その時の形のまま体と一緒に動きます。
- 見た目だけの動きです。ゲームの状態、保存、通信には入りません。

風は `WindSource` を場面に置きます。`Cloth`、`SkinnedCloth`、`Hair`、粒の効果が、同じ風を受けます。布と髪は、部品の置き場所の風を 1 つだけ読むので、大きな布の中で風の強さは変わりません。

## 歩ける床の面（ナビメッシュ）に入る物

ビルドは、`NavMeshBounds` の範囲にある動かない当たりから、歩ける床の面を作ります。物理で当たる物と同じ物を読みます。

- `StaticMeshCollider` を付けた `StaticMesh`、`PrimitiveMesh`、`PlacedMeshes`。並べた物は、1 つずつ避けます。`CollisionMeshPath` があれば、その形を使います。
- `RigidBody` の無い `Collider`。箱、球、カプセルと、`Assets/` のファイルに書いた凸の形です。
- 当たりの無い物、`RigidBody` のある物、`IsTrigger` の当たりは入りません。
- 地形（`TerrainCollider`）、絵のタイルの壁（`TileMapCollider`）、実行中に登録する形は、まだ読めません。ビルドが警告 `NAV015` か `NAV008` で知らせます。

## 離れた床をつなぐ近道

ナビメッシュの切れ目は、`NavLink` でつなぎます。`From` と `To` に、入口と出口の足の位置を書きます。

- 歩く者は、入口から出口へまっすぐ進みます。段差なら、そのまま落ちます。跳ぶ動きは付きません。
- `BothWays` を切ると、`From` から `To` へだけ通れます。
- 入口と出口のどちらかが歩ける床の近くに無い近道は、使われません。

## 画面に要る部品

`AppHost` と `Level` は、起動シーンの同じ物に付けます。どちらかが無いと、画面は出ません。Windows では、約 5 秒待っても画面が出なければ、足りない部品の名前を知らせて止まります。

## StateTree を保存するとき

- 今の状態、入ってからの時間、`Done`、`Set` で渡した値は、保存に入ります。読み直すと続きから動きます。
- 保存のために特別に書くことはありません。`Memory` はエンジンが使う値です。
- 保存した後に、JSON の状態の名前を変えると、その状態にいた物は始めからになります。[詳しい決まり](../スケーラビリティ/入出力/lv2.md#statetree-の続き)があります。

## 壊れる物の割れ方を読むとき

- 割れたか、破片がいくつ残るかは、`DestructibleState` を読みます。
- `DestructibleFracture`、`DestructionTouch`、`ForceFieldPush` は、エンジンが別の Entity に作る記録です。ゲームからは書き換えません。
- 割れた後に保存しても、読み直すと続きから割れます。[使う時の注意](../スケーラビリティ/入出力/lv2.md#エンジンが遊んでいる間に作る物)があります。

## レンズと色の表

どれも `PostProcessVolume` の値です。強さの既定は 0 で、画像が無いか読めないときは働きません。

にじみ（`BloomIntensity`、`BloomLayers`）は、光を増やしません。ぼけに回す分だけ元の絵を暗くするので、一様な面の明るさは変わりません。`BloomThreshold` を -1 より大きくしたときは、作品の表現として、にじみを上に足します。

- **画像の形に広がるにじみ**：`BloomMethod` を `Convolution` にすると、1 点の光が `BloomKernel` の画像の形に広がります。画像でいちばん明るい点が、元の点の場所になります。広がった分だけ元の点を暗くするので、光の合計は変わりません。広がる割合は、`BloomKernelScatter` とにじみの強さで決まります。画像が無ければ、`Spread` と同じにじみになります。ほかの方法より重い計算です。
- **レンズの光**：`LensFlareThreshold` より明るい所を、画面の中心をはさんだ反対側などへ 8 枚重ねます。`LensFlareSize` は 1 点の形の大きさで、画面の幅に対する % です。`LensFlareShape` に画像を書くと、その形になります。空なら丸です。
- **レンズの汚れ**：`BloomDirtMask` の明るい所だけ、にじみを強めます。にじみが無い場面では見えません。
- **色の補正**：`ColorGrading` に「全体|暗い所|中間|明るい所|境目」と書きます。1 つの場所は「鮮やかさ;明暗の差;ガンマ;掛ける色;足す色」で、どれも「赤,緑,青」です。書かない所は変わりません。例：`;1.2,1.2,1.2|;;;;0,0,0.02` は、全体の明暗の差を強め、暗い所に青を足します。
- **色の表**：`ColorTable` は、N×N の絵を横に N 枚並べた画像です（例は 256×16）。横が赤、縦が緑、枚数が青です。画面に出す色を、この表の色へ置き換えます。
- **測る画素の範囲**：自動の露出は、暗い方から `AutoExposureLowPercent`、明るい方は `AutoExposureHighPercent` までの画素の平均に合わせます。2 つが同じなら測る画素が無いので、平均を 1 cd/m² とみなします。
- **景色の画像の光**：`AmbientImage` は、横に経度、縦に緯度を取った 1 枚の絵です。値は輝度（cd/m²）です。`AmbientImageAfterExposure` を付けると、露出を掛けた後の明るさとして足し、露出が変わっても画面での明るさが変わりません。まん中が +R、右から 1/4 の所が -F の向きです。影は作りません。`GlobalIlluminationMethod.Lumen` のときだけ働き、つやには Lumen の反射もいります。

## 確かめ方（機能票の下書き）

次の機能票は下書きで、検査の固定と受け入れはまだです。描いた絵の検査は Windows と GPU が要ります。

| 機能票 | 確かめる内容 |
| --- | --- |
| [`rendering.bloom`](../../features/rendering.bloom/feature.json) | にじみが光を増やさないこと（部品の計算だけ。絵の検査は未作成） |
| [`rendering.lens-effects`](../../features/rendering.lens-effects/feature.json) | 色の補正と景色の光の計算、レンズと色の表を掛けた絵 |
| [`animation.cloth-garment`](../../features/animation.cloth-garment/feature.json) | 体に付いた布の動き（絵の検査は未作成） |
| [`navigation.nav-link`](../../features/navigation.nav-link/feature.json) | 離れた床をつなぐ近道の経路 |
| [`audio.sound-meter`](../../features/audio.sound-meter/feature.json) | 鳴っている音の、高さごとの強さ |
| [`rendering.hair`](../../features/rendering.hair/feature.json) | 毛筋の素材の読み書き（絵の検査は未作成） |
| [`rendering.gpu-compute`](../../features/rendering.gpu-compute/feature.json) | 計算の素材の読み取りと、計算した値が画像と CPU へ届くこと |
| [`rendering.screen-materials`](../../features/rendering.screen-materials/feature.json) | 画面全体に掛ける材質の設定と絵 |
| [`rendering.motion-blur`](../../features/rendering.motion-blur/feature.json) | 動く頂点のぶれ（絵の検査だけ） |

## ブラウザー版で動かない機能

2026-12-28 に、コードを読み、試しのゲーム 1 本をブラウザー用に書き出して画面の無いブラウザー（ソフト描画）で動かして調べました。ブラウザー版は、シーンに置いた基本の形とモデルを止まった形で描き、明かりは太陽のような平行の光だけです。Android も同じ作りですが、動かしては確かめていません。

| 機能 | ブラウザー版での動き |
| --- | --- |
| 体に付いた布、旗や幕の布、髪、`MovingMesh` | 描かれない |
| 材質の計算（画面全体の材質、煙の体積、近くの面までの距離を含む） | 働かない |
| GPU の計算、画像への描き込みと書き込み | 働かない（下の注意） |
| にじみ、動きのぶれ、レンズの光と汚れ、色の表、色の補正、景色の画像の光、ぎざぎざを減らす処理、隅の暗さ | 掛からない |
| 点とスポットの灯り（大きさと弱まる形を含む） | 描かれない |
| 画面の UI | `UiScreen` の画面と `ScreenText` は出る。後ろをぼかす箱は、ぼかしが掛からない（コードを読んだ結果） |
| 自動の露出が測る画素の範囲 | 指定を使わず、暗い方から 10～90% に固定 |
| 離れた床をつなぐ近道、鳴っている音の高さごとの強さ | ブラウザー向けの組み立てに入る。動かしては確かめていない |

**注意**：ブラウザー版と Android では、`EngineHost.Canvases` と `EngineHost.Compute` に頼んだ内容は、何もせずに捨てます。`Read` の結果は返らないので、結果を待って先へ進むゲームは止まります。`Compute.Program` は `null` を返すので、`Run` に渡す前に確かめてください。

## 明かりの選び方

- 画面の 16 画素の区画ごとに、使える明かりの数には上限があります。
- シーンに置いた光を、光る材質から作った光より先に選びます。
- 光る材質の形は、物ごとに最大 16 個の長方形の明かりに変えます。同じ平面でつながる三角形は 1 つにまとめ、明かりの面積の合計を元の形の面積に合わせます。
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
