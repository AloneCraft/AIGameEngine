# 握り密着と足滑り防止（Lv2・設計案）

[アニメーション Lv1 へ](../lv1.md) ・ [DCC 統合 Lv1 へ](../../DCC統合/lv1.md) ・ [2D と動きの統合 Lv2 へ](../../DCC統合/2Dと動きの統合/lv2.md) ・ [機能開発ハーネスへ](../../機能開発ハーネス/lv1.md)

キャラクターが **「ものを握ったときに手と指が物体表面へ密着する」** ことと、**「歩いた・走った・坂道を移動したときに接地中の足が一切滑らない」** ことを、ランタイム（ECS）と統合 DCC（Studio）の両輪で実現するための設計書である。

この文書では、既存コードで確かめたものを「事実」、今回採用する設計を「採用案」、実装前に詰める点を「未決事項」と書き分ける。

---

## 1. 全体像と既存の土台（事実）

ゼロから新設するのではなく、リポジトリにすでにある以下の基盤を拡張・接続する。

| 領域 | すでにある実装（事実） | 今回の設計での役割 |
| --- | --- | --- |
| 足の高さ合わせ | [`FootIk`](../../../src/Engine/Runtime.Core/Animation/FootIk.cs) / [`FootIkUpdate`](../../../src/Engine/Runtime.Core/Character/FootIkSystems.cs) | 骨盤下げ・両脚 2 ボーン IK の土台。ここへ **フットロッキング・足首の地面法線追従・ストライドワーピング** を統合する |
| 腕 IK・持ち物追従 | [`RigGoal`](../../../src/Engine/Runtime.Core/Animation/RigGoals.cs) / [`JointAttachment`](../../../src/Engine/Runtime.Core/Animation/RigGoals.cs) | 手首を握り点へ届かせる 2 ボーン IK と、握った物体を手首へ追従させる基盤 |
| 物体表面の距離場 | [`MeshDistanceField`](../../../src/Engine/Rendering/MeshDistanceField.cs) | 任意の点から「物体表面までの最短距離と法線」を高速に引ける。**指の自動密着（表面停止）**の判定源として使う |
| 移動と動きの同期 | [`RootMotion`](../../../src/Engine/Runtime.Core/Animation/RootMotion.cs) / [`MotionMatching`](../../../src/Engine/Runtime.Core/Animation/MotionMatching.cs) | 足滑りを根本から減らす移動同期の土台 |
| DCC 側の接地原型 | [`DccMotionDriven.cs`](../../../src/Engine/Authoring/Dcc/DccMotionDriven.cs)（`ApplyFootGrounding`） | クリップ単位での接地ロック原型。ランタイム側へリアルタイム版を持ち上げ、編集と実行を完全一致させる |
| 標準骨格・自動リグ | [`DccAutoRig.cs`](../../../src/Engine/Authoring/Dcc/DccAutoRig.cs) / [`SkeletonRetarget.cs`](../../../src/Engine/Runtime.Core/Animation/SkeletonRetarget.cs) | 全キャラでボーン名・指の曲がる軸・足裏の基準を揃える土台 |

---

## 2. 公開するデータ（正本・保存対象・採用案）

ユーザー（人間・AI）が編集し、シーンおよび完全内包プロジェクト ZIP に保存する正本データ。**「基本は自動計算、直したい箇所だけ非破壊の差分として書く」** 構造にする。

### 2.1 握り密着の公開データ

#### 物体側：`GraspAnchor`（持ち手コンポーネント）
握られる物体（剣、コップ、ドアノブ、ハンドル等）の Entity、またはその子 Entity に配置する。1 つの物体に複数置ける（両手持ちの主手・副手など）。

| フィールド | 型 | 既定値 | 役割 |
| --- | --- | --- | --- |
| `Name` | `string` | `"Primary"` | 持ち手の識別名（例：`"Primary"`, `"Sub"`, `"Handle"`） |
| `AllowedHand` | `GraspHand` (`Any` / `Left` / `Right`) | `Any` | 握れる手の指定 |
| `Mode` | `GraspMode` (`Wrap` / `Pinch` / `Flat`) | `Wrap` | 握り方（巻き付け握り／つまみ／平手押さえ） |
| `AnchorMode` | `GraspAnchorMode` (`Auto` / `SurfaceAttribute` / `Manual`) | `Auto` | 持ち手位置の決まり方。`Auto` は距離場から握りやすい細径部を自動推定、`SurfaceAttribute` はレシピの統一属性（例：`grip_axis`）に追従 |
| `LocalOffset` | `Logical.Vector3` | `Zero` | 自動位置に対する微調整オフセット（`Manual` 時はローカル基準位置） |
| `LocalRotation` | `LogicalQuaternion` | `Identity` | 手のひらを向ける基準回転 |
| `CarryMode` | `GraspCarryMode` (`AttachToHand` / `AnchorFixed` / `PhysicsJoint`) | `AttachToHand` | 握った後の挙動（手に付いて動く／ドアノブ等のように固定物に手が吸い付く／物理関節で繋ぐ） |
| `SurfaceSource` | `GraspSurfaceSource` (`Auto` / `DistanceField` / `Collider`) | `Auto` | 指の接触判定に使う形状。`Auto` は `MeshDistanceField` を優先し、無ければ物理コライダーを使う |

#### キャラクター側：`HandGrasp`（握りコンポーネント）
`SkeletalMesh` の直接の子 Entity に、左手用・右手用として配置する（既存の `RigGoal` や `MorphWeight` と同じ配置規則）。

| フィールド | 型 | 既定値 | 役割 |
| --- | --- | --- | --- |
| `Hand` | `GraspHand` (`Left` / `Right`) | `Right` | 制御する手 |
| `Target` | `Entity` | `Entity.None` | 握る対象の Entity |
| `AnchorName` | `string` | `"Primary"` | 対象側の `GraspAnchor.Name` |
| `Weight` | `float` (`0..1`) | `0f` | 握りの吸い付き強さ。ゲームロジックや統合シーケンサーから直接アニメーションできる |
| `BlendSeconds` | `float` | `0.12f` | 掴み・離し時の滑らか補間時間 |
| `FingerRadiusScale` | `float` | `1.0f` | 指の厚み余白の倍率（手袋着用時などに広げる） |
| `FingerBias` | `FingerPoseBias`（任意・差分層） | すべて `0` | ユーザーが特定の指だけ角度をずらしたときの非破壊オフセット（5 指の開閉・開き角差分） |

### 2.2 足滑り防止の公開データ

既存の [`FootIk`](../../../src/Engine/Runtime.Core/Animation/FootIk.cs) を後方互換を保ったまま拡張する（既定値のままでも既存シーンが壊れない）。

#### キャラクター側：`FootIk` 追加フィールド

| フィールド | 型 | 既定値 | 役割 |
| --- | --- | --- | --- |
| `LockEnabled` | `bool` | `true` | フットロッキング（接地中のワールド座標固定）を有効にする |
| `PlantSource` | `FootPlantSource` (`Auto` / `ClipTrack` / `Notify`) | `Auto` | 接地区間の判定元。`Auto` は足の高さと水平速度から自動判定しつつ、クリップ／シーケンサーの手動上書きがあればそれを優先する |
| `PlantSpeedThreshold` | `float` (m/s) | `0.35f` | `Auto` 判定で接地とみなす足首の水平速度上限 |
| `PlantHeightThreshold` | `float` (m) | `0.06f` | `Auto` 判定で接地とみなす地面からの高さ上限 |
| `ReleaseBlendSeconds` | `float` | `0.08f` | ロック解除後に元のアニメ姿勢へ滑らかに戻す時間 |
| `MaxStretchRatio` | `float` | `0.98f` | ロック中に脚がこの比率以上に伸び切ったら強制解除して不自然な引っ張りを防ぐ |
| `AlignToGroundNormal` | `bool` | `true` | 坂道・階段で地面の法線に合わせて足首を傾ける |
| `MaxAnkleSlopeRadians` | `float` | `0.6f` | 足首を傾けられる最大角度（極端な急斜面での破綻防止） |
| `ToeRollEnabled` | `bool` | `true` | かかと着地 → 足裏密着 → つま先蹴り離れのロール制御を有効にする |
| `StrideWarpStrength` | `float` (`0..1`) | `0.7f` | キャラの実移動速度とアニメ基準速度の差に応じて、歩幅（脚の開き）を自動伸縮する強さ |

#### クリップ／統合シーケンサー側の非破壊上書きデータ
- **`FootPlantOverrideTrack`**（任意）：タイムライン上でユーザーが手動修正した区間（`StartTick`, `EndTick`, `Side`, `Planted`）だけを差分として保存する。未指定の区間は常に自動判定が使われる。

---

## 3. 内部で計算するデータ（ランタイム状態・キャッシュ・採用案）

シーンファイルや ZIP には保存しない。起動時や変更検知時に自動生成され、破棄・再生成しても常に同じ結果になる。

### 3.1 握り密着の内部データ（`HandGraspRuntime`）

| 内部データ | 型・内容 | 役割と寿命 |
| --- | --- | --- |
| `ArmChain` | `(UpperArm, Forearm, Hand)` のジョイント番号 | スケルトンから解決してキャッシュ。`SkeletonRevision` 変化時に再構築 |
| `FingerChains` | 5 本 × 最大 3 関節のジョイント番号・ローカル屈曲軸・可動角上限・推定指半径 | 標準骨格／自動リグの統一属性から自動解決。外部モデルで未設定時はボーンの向きとメッシュ幅から自動推定 |
| `SurfaceHandle` | 対象 Entity の `MeshDistanceField` または物理コライダー参照と `GeometryRevision` | 対象の形状が変わったことを `Revision` 比較で O(1) 検知する |
| `ResolvedAnchorLocal` | 自動推定＋ユーザーオフセット合成済みの握り位置・向き | `GeometryRevision` または `GraspAnchor` 変更時のみ再計算 |
| `SolvedFingerAngles` | `float[15]`（5 指 × 3 関節の計算済み曲げ角） | 毎フレーム（または相対姿勢・形状変化時のみ）更新 |
| `ContactDiagnostics` | 指ごとの接触距離（mm）・貫通フラグ・届かない距離（mm） | Studio の密着インジケーター表示および機能開発ハーネスの合否判定に使用 |
| `CurrentWeight` | `float` | `BlendSeconds` に沿って平滑化された現在の吸い付き強さ |

### 3.2 足滑り防止の内部データ（`FootIkRuntime` 拡張）

| 内部データ | 型・内容 | 役割と寿命 |
| --- | --- | --- |
| `FootLockState[2]` | 左右それぞれの `IsLocked`, `LockAlpha`, `LockedWorldPos` (**`Logical.Vector3`**), `SupportEntity`, `LockedSupportLocalPos` (**`Logical.Vector3`**) | 接地した瞬間の座標を `Logical` で保持。**動く床（エレベーター・船等）の上では `SupportEntity` のローカル座標を保持**し、床の移動・回転に足が完全追従する |
| `GroundSample[2]` | 地面高さ、**地面法線**、接地した物理 Entity、接触点の表面材質タグ | 毎フレームの物理レイキャスト結果（既存の `FootIkUpdate.GroundHeight` を拡張して法線と Entity も返す） |
| `PlantDetector[2]` | 前フレームの足モデル位置・水平速度・ヒステリシス（チャタリング防止カウンタ） | `Auto` 判定時の瞬間的な誤ロック／誤解除を防ぐ |
| `StrideWarpScale` | `float` | 実移動速度 ÷ アニメのクリップ移動速度から求めた歩幅伸縮倍率（平滑化済み） |
| `FootSlipMetrics` | 直近フレームの接地中水平移動量（mm）・足裏法線誤差（度） | Studio の赤警告表示とハーネス検査に使用 |

### 3.3 ECS の実行フェーズと処理順序

```mermaid
flowchart TD
    subgraph Fixed["FixedUpdate（Logical 固定ティック・ゲーム結果の正本）"]
        F1["キャラ移動 / RootMotion / MotionMatching"]
        F2["物理シミュレーション（剛体・動く床・PhysicsJoint）"]
        F3["HandGraspLogic（掴み開始・終了、CarryMode=PhysicsJoint の拘束更新）"]
        F1 --> F2 --> F3
    end

    subgraph Pres["Presentation（描画前・見た目姿勢の仕上げ）"]
        P1["AnimationPlayer / Locomotion / MotionMatching 姿勢生成"]
        P2["AnimationLayers（上書き・足し込み）"]
        P3["FootIkUpdate（歩幅伸縮 → 地面トレース → フットロック → 骨盤下げ → 2ボーンIK → 足首法線＆つま先ロール）"]
        P4["HandGraspUpdate（腕2ボーンIK → 距離場/コライダーで5指を表面停止 → ユーザー差分バイアス加算）"]
        P5["RigGoalApply（視線・その他制御リグ）"]
        P6["JointAttachmentUpdate（手に持った物体の追従・両手持ち副手追従）"]
        P7["MorphApply（表情）→ スキニングパレット確定"]
        P1 --> P2 --> P3 --> P4 --> P5 --> P6 --> P7
    end

    Fixed --> Pres
```

### 3.4 `Logical` 固定小数点との境界（[AGENTS.md](../../../AGENTS.md) との整合）

- **ロック中の足座標・動く床の相対座標・持ち手の基準位置・物理拘束**：`Logical.Vector3` / `LogicalQuaternion` で保持する。これにより、惑星規模の遠方座標でも単精度の丸め誤差による「足のブルブル震え」が起きない。
- **IK の関節角度計算・指の距離場探索・足首の傾き**：`Presentation` フェーズでキャラクター原点基準の相対単精度 `Vector3` へ変換してから高速計算する（ゲーム結果に影響しない見た目の仕上げ）。
- **掴んだ物体のゲーム判定**（重さ、当たり判定、所有状態）：`FixedUpdate` の固定ティックと `Logical` で管理し、描画 FPS やスレッド並列数で結果が変わらないことを保証する。

### 3.5 指の自動密着アルゴリズム（距離場ベース）

1. 手首を `ResolvedAnchorLocal` へ腕 2 ボーン IK で配置する（`Weight` で補間）。
2. 各指の付け根から順に、第一関節 → 第二関節 → 第三関節を `0`（開き）から `MaxAngle`（握り上限）へ**二分探索（6〜8 反復）**する。
3. 各反復で指の腹・指先の判定点（数点）を物体のローカル空間へ変換し、`MeshDistanceField.Sample(point)` で表面までの符号付き距離 $d$ を取得する。
4. $d \le r_{\text{finger}} \times \text{FingerRadiusScale}$ となる最小の曲げ角で停止する（貫通せず、表面から指の半径分だけ離れた位置＝皮膚がちょうど触れる位置で止まる）。
5. 最後にユーザーの `FingerBias`（非破壊差分）を加算し、可動域内にクランプする。

---

## 4. Studio UI の設計（最小タブ＋選択連動・採用案）

[DCC 統合の UI 方針](../../DCC統合/lv1.md#L32) に従い、専用ウィンドウや多重モードは作らず、**シーン／タイムライン／インスペクタの選択連動**だけで完結させる。

### 4.1 シーンビューポート（その場直接操作）

- **握り密着の操作**
  - **1 クリック自動配置**：物体を選択して「持ち手を追加」を押すと、距離場から握りやすい箇所（細径部）へ自動で `GraspAnchor` ギズモ（手のひらシルエット＋向き矢印）が配置される。
  - **リアルタイム密着プレビュー**：ギズモを移動・回転すると、対象のキャラがプレビュー上で手を伸ばし、**全 5 本の指が物体表面に吸い付く結果を見ながら**微調整できる。
  - **指 1 本だけの直接微調整**：密着プレビュー中の特定の指をクリックして軽くドラッグすると、自動フィットの結果を壊さずに `FingerBias`（差分層）だけが更新される。
  - **密着診断オーバーレイ**（トグル表示・対数 HDR の自動露出には混ぜない）：
    - 緑ドット：表面密着（誤差 2 mm 以内）
    - 黄ドット：浮きあり（表面まで未到達）
    - 赤ドット：貫通または腕が届かない

- **足滑り防止の操作**
  - **接地ピン表示**：タイムライン再生中・試遊中に、ロック中の足裏へ床面のピン留めマークを表示する（青＝ロック中、白＝空中、赤＝滑り検出）。
  - **シンプル既定インスペクタ**：初期表示は「足滑り防止（ON/OFF）」「坂道フィット（ON/OFF）」「歩幅の自動伸縮（スライダー）」の 3 項目のみ。しきい値などの詳細パラメータは折りたたみ内に収める。

### 4.2 タイムライン（統合シーケンサー）

- **握りクリップ**：`HandGrasp.Weight` の `0→1`（掴み）〜保持〜`1→0`（離し）を 1 本のバーとして表示。左右の端をドラッグするだけで、掴むタイミングと吸い付き時間を直感的に調整できる。
- **接地帯（左足／右足）**：自動判定された接地区間を薄い色の帯で表示する。自動判定が意図と違う区間だけ帯の端をドラッグすると「手動上書き（濃い帯＝`FootPlantOverrideTrack`）」へ切り替わり、モーションを再調整しても手動修正が消えない。

### 4.3 AI チャット・`StudioCli` 連携

- 「剣の柄をもう少し下側で握らせて」「階段で左足が滑っているのを直して」といった自然言語指示に対し、AI が `GraspAnchor` / `FingerBias` / `FootPlantOverrideTrack` を直接編集し、内部の診断指標（`ContactDiagnostics`・`FootSlipMetrics`）を数値で検証して報告する。

---

## 5. ユーザーの変更に追従する仕組み（リアクティブ・非破壊パイプライン・採用案）

DCC 統合の最大の強みである **「どこを直しても他の箇所が自動で追従し、人間の微調整が消えない」** 仕組みを、バージョン番号（`Revision`）と非破壊差分層の組み合わせで実現する。

### 5.1 依存グラフと自動再計算の流れ

```mermaid
flowchart LR
    U1["物体形状の変更（レシピ・粘土・スケール）"] --> R1["GeometryRevision++"]
    R1 --> B1["MeshDistanceField / コライダー差分再ベイク"]
    B1 --> A1["GraspAnchor 自動位置再解決（SurfaceAttribute / Auto）"]
    A1 --> S1["HandGraspUpdate：指角度を自動再求解 ＋ FingerBias 維持"]

    U2["キャラ体形・手の大きさ変更"] --> R2["SkeletonRevision++"]
    R2 --> B2["自動リグ再フィット（骨長・指半径更新）"]
    B2 --> S1
    B2 --> S2["FootIkUpdate：脚長・歩幅・ロック再構築"]

    U3["地形・坂道・動く床の変更"] --> P1["物理ワールド更新"]
    P1 --> S2

    U4["モーション差替・カメラ再収録・移動速度変更"] --> M1["接地自動再検出（手動上書き区間は維持）"]
    M1 --> S2
```

### 5.2 変更パターン別の追従ルール

| ユーザーが行う変更 | 検知の仕組み | 自動追従する内容 | 人間の編集（差分層）の扱い |
| --- | --- | --- | --- |
| **物体の太さ・形・大きさを変える**（レシピ編集、粘土スカルプト、拡大縮小） | `GeometryRevision` の変化 | `MeshDistanceField` を自動再ベイクし、`GraspAnchor` が `Auto`／`SurfaceAttribute` なら持ち手位置も追従。次フレームで全 5 指の接触角を再計算 | `LocalOffset` と `FingerBias` はそのまま維持され、新しい太さの上に非破壊で乗る |
| **キャラの身長・体形・手の大きさを変える** | `SkeletonRevision` の変化 | 自動リグが標準骨格と各指の半径を再計算し、`HandGraspRuntime` と `FootIkRuntime` のキャッシュを自動再構築 | キャラを変えただけで新しい手の大きさ・脚長に合わせて即座に密着・接地する |
| **モーションを差し替える／カメラ撮影を取り込み直す** | `ClipRevision` の変化 | `PlantSource = Auto` の区間は新クリップから接地区間を再検出し、フットロックがノイズを自動吸収 | `FootPlantOverrideTrack` に手動上書きがある区間はそのまま優先（クリップ自体を別物に替えた場合は UI でリセット可） |
| **キャラの歩き速度・走り速度を変える** | 毎フレームの実速度計測 | `StrideWarpStrength` が歩幅を自動伸縮し、`FootLock` が接地中の足をワールド固定するため滑らない | アニメーションクリップの作り直し不要 |
| **地形・階段・坂道・動く床を編集する** | 毎フレームの物理レイキャスト＋`SupportEntity` 追跡 | 足高さと足首法線角度が即座に追従。動く床では床ローカル座標でロックするため床と一緒に動く | 地形を動かしても手動キーの打ち直し不要 |
| **Undo / Redo・自動ブランチ切替・マルチバース比較** | 公開データのみ復元し、各 `Revision` 不一致でランタイムキャッシュを自動無効化 | どの履歴位置へ戻っても内部キャッシュの不整合が起きず、決定論的に同一の姿勢が再現される | すべての公開データと差分層が単一 Undo 履歴に乗る |

---

## 6. 段階的な実装計画と合格条件（機能開発ハーネス・事実）

以下の 2 本の機能票について、ランタイムコア実装および [機能開発ハーネス](../../機能開発ハーネス/lv1.md) での受入検査・全ミュータント検出（`accept`）が完了・合格済みである。Studio XAML ビューポート上のギズモ描画・タイムライン UI 結合は次段階の未検証範囲として残っている。

| 順番 | 機能票 | 実装範囲 | 主な合格条件（自動検査） | 結果 |
| --- | --- | --- | --- | --- |
| 1 | [`animation.foot-locking`](../../../features/animation.foot-locking/feature.json) | [`FootIk.cs`](../../../src/Engine/Runtime.Core/Animation/FootIk.cs) / [`FootIkSystems.cs`](../../../src/Engine/Runtime.Core/Character/FootIkSystems.cs) への **フットロッキング（`Logical` 座標・動く床対応・骨盤自動沈み込み）・地面法線への足首回転・ストライドワーピング・手動接地上書き・つま先ロール** | ・平地／動く床／100 km 遠方座標での接地足滑り < 2 mm<br>・坂道で足裏法線誤差 < 0.02 rad、急斜面で上限クランプ<br>・速度比に応じた歩幅伸縮、手動上書きと動的設定追従、つま先ロール（[`FootLockingSpec.cs`](../../../tests/Engine.Tests/Ecs/FootLockingSpec.cs)） | **合格**（7/7 テスト合格・5/5 ミュータント検出） |
| 2 | [`animation.hand-grasp`](../../../features/animation.hand-grasp/feature.json) | [`HandGrasp.cs`](../../../src/Engine/Runtime.Core/Animation/HandGrasp.cs)（`GraspAnchor` / `HandGrasp` / `HandGraspPose`：腕 2 ボーン IK ＋ `MeshDistanceField` に対する同時巻き込み＋逐次接触ロック二分探索 ＋ `FingerBias` 差分層 ＋ `GeometryRevision` 追従） | ・細太円柱・実 `MeshDistanceField` 箱メッシュで貫通 0〜2 mm 未満・表面密着<br>・実行中の `GeometryRevision` 変更で自動再求解し `FingerBias` を維持<br>・滑らか補間・両手持ち（[`HandGraspSpec.cs`](../../../tests/Engine.Tests/Ecs/HandGraspSpec.cs)） | **合格**（6/6 テスト合格・5/5 ミュータント検出） |

---

## 7. 未決事項

- 距離場（`MeshDistanceField`）の解像度が粗い非常に細い物体（針金・紙など）では、距離場サンプルに加えて物理の最小形状（カプセル／ボックス）へ自動フォールバックするしきい値を何 mm にするか。
- 複数人が同時に同じ物体（大きな箱など）を運ぶケースで、`CarryMode = PhysicsJoint` と `AttachToHand` の優先権をどう調停するか。
- Studio のビューポート上で指の密着インジケーターを常時表示するか、握り調整中のみ自動表示するか（既定は「`GraspAnchor` または `HandGrasp` 選択中のみ自動表示」を第 1 候補とする）。
