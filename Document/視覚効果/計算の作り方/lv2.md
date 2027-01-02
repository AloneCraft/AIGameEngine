# 計算の作り方（Lv2・段階 8 まで実装済み）

[視覚効果へ](../lv1.md) ・ [流体と形の計算](../流体と形の計算/lv2.md) ・ [機能票と検査](../../機能開発ハーネス/機能票と検査/lv2.md)

**1 つの C# の宣言から、値の置き場、GPU の計算、CPU の答え合わせ、Studio の画面を作る。**

C# を 3 つの言語に直す所、[Windows で粒を動かして描く所](#段階-2-で作ったもの事実)、[曲線の値と Studio の画面](#段階-3-と-3b-で作ったもの事実)、[ブラウザーと Android で動かす所](#段階-4-で作ったもの事実)、[場面を読む値と帯と形](#段階-5-で作ったもの事実)を実装した。

## 段階 1 で作ったもの（事実）

| 置き場所 | 中身 |
| --- | --- |
| `src/Kernels` | 変換器。入口は `KernelTranslator.Translate`。.NET Standard 2.0 で動き、エンジンを参照しない |
| `src/Engine/Core/Effects` | C# に書く印。`[Effect]`、`[EffectCells]`、`EffectGrid<T>` |
| `tests/計算の変換のテスト` | 同じ C# を CPU と GPU で動かして比べる試験 |
| [`features/vfx.kernel`](../../../features/vfx.kernel/feature.json) | 機能票、壊した実装 |

### 段の引数

| 引数 | 意味 |
| --- | --- |
| `ref` の粒 | 粒を動かす |
| `in` の粒と、返す値 | 粒を描く。1 つの段で 1 回の計算になる |
| `in` の粒と、`ref EffectGrid<T>` | 粒から格子へ足す |
| `in EffectGrid<T>` | 足し終わった格子を読む |
| `in` のほかの `struct` | 全部の粒に同じ値 |
| `uint` を 1 つ | 粒の番号 |

粒の型は、効果の中で宣言した `struct` である。粒が生まれる段は[段階 2](#粒が生まれて消えるまで)で足した。

### エラーの番号

| 番号 | 止める物 |
| --- | --- |
| `KERNEL001` | GPU で動かない文と式。`while`、`switch`、例外、`checked`、`ref` の変数、NaN と無限大の定数 |
| `KERNEL002` | 使えない型。`double`、`string`、`class`、配列、総称の `struct` |
| `KERNEL003` | 翻訳の決まりがない関数。総称のメソッドと、ソースのないメソッド |
| `KERNEL004` | 自分を呼ぶ関数 |
| `KERNEL005` | 回数の上限が分からない `for`。1 つの `for` は 65,536 回まで |
| `KERNEL006` | 1 回の呼び出しで、同じ値を 2 つの参照へ渡す |
| `KERNEL007` | 段の引数の形の間違い |
| `KERNEL008` | 格子の使い方の間違い。足す段で読む、読む段で足す |
| `KERNEL009` | `const` でない `static` の値 |

`for` の終わりは定数でなくてもよい。`Math.Min(Count,32)` のように、上限が分かれば使える。

### 使える関数

- `MathF`：`Abs`、`Min`、`Max`、`Clamp`（`Math`）、`Sign`、`Floor`、`Ceiling`、`Truncate`、`Round`、`Sqrt`、`Pow`、`Exp`、`Log`、`Log2`、`Sin`、`Cos`、`Tan`、`Asin`、`Acos`、`Atan`、`Atan2`。
- `Vector2`～`Vector4`：`Dot`、`Length`、`LengthSquared`、`Distance`、`DistanceSquared`、`Normalize`、`Lerp`、`Min`、`Max`、`Clamp`、`Abs`、`SquareRoot`。`Reflect` は 2 と 3、`Cross` は 3 だけ。
- `float.Lerp` と、`BitConverter` の `float` と整数のビットの読み替え。
- ソースのあるメソッド、演算子、コンストラクター、プロパティ。

### 言語の違いをそろえた所

| C# の決まり | GPU の言語での問題 | 直し方 |
| --- | --- | --- |
| 引数は左から計算する | HLSL と GLSL は順番を決めていない | 書き換える呼び出しの前に、左の値を変数へ移す |
| ずらす幅は下の 5 ビットだけを使う | GLSL と HLSL の答えが決まっていない所がある | 幅を 31 で切り取る |
| 範囲の外の小数は、端の整数になる | 言語ごとに違う | 端で止めてから直す。NaN の答えは決めない |
| `in` の値とプロパティは、写しに対して書き換える | 元を書き換えるか、エラーになる | 写しを作る |
| 格子の外 | 別の場所を壊すおそれがある | 足した物は捨て、読むと 0 にする |

## 段階 2 で作ったもの（事実）

`[Effect]` の付いた部品をシーンに置くだけで、粒が出る。ゲームの側に System は要らない。見本は [`tests/EffectProbe/Effects.cs`](../../../tests/EffectProbe/Effects.cs) にある。

```csharp
[Effect(Capacity=4096)]
public struct Sparks(){
    public float Rate=300f;
    public uint Seed;           // 0 なら、置いた物ごとに自動で決まる
    public float Importance;    // 置き場が足りないとき、大きい物から生まれる
    public struct Spark{
        public Vector3 Position;
        public Vector3 Velocity;
        public float Age;       // エンジンが 1 刻みずつ足す
        public float Life;      // Age がこれに届くと消える
    }
    [EffectBirth(PerSecond=nameof(Rate))]
    public static void Spray(ref Spark Spark,in EffectFrame Frame,ref EffectRandom Random){
        Spark.Position=Frame.Origin;
        Spark.Velocity=Frame.Turn(Random.OnSphere())*3f;
        Spark.Life=Random.Range(1f,2f);
    }
    public static void Move(ref Spark Spark,in EffectFrame Frame){
        Motion.Fall(ref Spark.Velocity,9.8f,Frame.Step);
        Motion.Move(ref Spark.Position,Spark.Velocity,Frame.Step);
    }
    public static EffectSprite Draw(in Spark Spark)=>new(Spark.Position,0.03f,new(4000f,2000f,600f));
}
```

| 置き場所 | 中身 |
| --- | --- |
| `src/Engine/Rendering/Effects` | 環境によらない、計算の順番と置き場の並び |
| `src/Effects` | `EffectFrame`、`EffectRandom`、`EffectSprite`、部品 `Motion`、ECS から値を集める所 |
| `src/CodeAnalysis/EffectSystemEmitter.cs` | 効果ごとの System と、送る値の書き方を作る生成器 |
| `src/Windows/Graphics/StageEffects.cs` | Direct3D 12 の実行役 |
| `build/AIGameEngine.Effects.targets` | ビルドの後に、計算を `Shaders/Effects` へ翻訳する。中身が同じ計算は作り直さない |
| `tests/粒のテスト`、`tests/EffectProbe` | CPU の答えとの比較と、Windows の絵と時間の比較 |
| [`features/vfx.points`](../../../features/vfx.points/feature.json) | 機能票、壊した実装 |

### 粒が生まれて消えるまで

| 書き方 | いつ生まれるか |
| --- | --- |
| `[EffectBirth(PerSecond=nameof(Rate))]` | 1 秒に `Rate` 個。1 個に満たない分は次の刻みへ回す |
| `[EffectBirth(Count=nameof(First))]` | 置いたときに 1 度だけ `First` 個 |
| 引数に `in` の `IEvent` | 出来事 1 件につき `Count` 個（書かなければ 1 個）。置いた物の全部が、同じ出来事を受ける |

- `in` で受けられるのは、効果そのもの、`EffectFrame`、同じ Entity に付いたほかの部品である。
- 粒の場所は、置いた物の固定点からの差（m、世界の向き）で持つ。世界の場所は `Frame.Local(場所)` で直す。
- 置いた物を動かすと、出ていた粒はその場に残る。置いた物を消すと、粒も消える。
- 煙は `[EffectDraw(Look=EffectLook.Smoke)]` で描く。奥から並べて、後ろを隠す。

### 上限

| 物 | 上限 | 超えたとき |
| --- | --- | --- |
| 効果 1 種類の粒 | 1,048,576 個。煙は 65,536 個 | `KERNEL007` で止める |
| 粒が生まれる段 | 16 個 | `KERNEL007` で止める |
| 1 フレームに進める刻み | 8 | 古い刻みを捨てて数える |
| 光る粒とガラスの前後 | 効果 1 種類を 1 回で描くので、置いた所の平均の距離で並ぶ | 離して置いた効果の間にガラスがあると、前後が合わないことがある |

## 段階 3 と 3b で作ったもの（事実）

### 寿命の間に変わる値

効果の値を `OverLife`（数 1 つ）か `OverLife3`（数 3 つ）にすると、寿命の間の曲線と、粒ごとの範囲を持てる。

```csharp
public OverLife Size=0.05f;                                             // 一定
public OverLife3 Color=new Vector3(4000f,2000f,600f);
…
Fx.Size.At(Spark.Age/Spark.Life,Spark.Share)                            // Share は、生まれるときに決めた 0～1 の乱数
```

シーンの JSON と Studio の詳細の欄には、点を文字で書く。

```json
"Size":{ "Keys":"0 0.02, 0.3 0.12, 1 0", "High":"0 0.04, 0.3 0.2, 1 0" }
```

- 点は「寿命の割合 値」で、間は直線で結ぶ。`High` は範囲の上の端で、書かなければばらつかない。
- CPU と GPU は、寿命を 64 等分した同じ表を読む。**これより細かい形は残らない。** 段の付いた曲線は、1/64 の間だけ斜めになる。
- 表の大きさは点の数によらないので、点を足しても GPU の計算は変わらない。同じ曲線は、置いた物がいくつあっても 1 度だけ送る。
- 粒の `struct` の中と、生まれる段のない効果では使えない（`KERNEL007`）。書き間違えた文字は、理由を付けた例外になる。

### UE の Niagara からの移し先

`tools/UnrealImport` を環境変数 `UE_PARTICLES=effect` を付けて動かすと、粒の素材を `GpuParticles` ではなく `UnrealGlow`（光る粒）と `UnrealSmoke`（煙）へ移す。大きさ、色、濃さは途中の曲線ごと移る。2 つの C# はゲームへ写すので、書き換えてよい。もう一度取り込んでも、書き換えたファイルは上書きしない。

直線、一定、3 次の結び方を読む。重み付きの傾きは、重みを使わずに読む。帯、当たり、光の描き方は、まだ移せない。

### Studio のブロックとノード

`[Effect]` のある C# を開くと、コード欄の上に「ブロック」が出る。左端の列が効果の値、その右に段の列が書いた順に並ぶ。

| 場所 | できること |
| --- | --- |
| 値の列、ブロックの入力 | 式を書き換える。式として読めなければ、理由を見せて何も書かない |
| ブロックの見出し | 前後の入れ替え、消す、コードの行へ移る |
| 「部品を足す」 | `Motion` の部品を段の最後に足す。一覧はエンジンのソースから作る |
| 入力の右のボタン | ノードの図を開く。ノードを選び、値の書き換え、後ろへの差し込み、別の値との入れ替え、消去ができる |

- 正本は C# だけで、図は開くたびに作る。書き換えは文字の範囲の置き換えなので、触っていない行は 1 文字も変わらない。
- ブロックに分けられない文と、ノードに分けられない式は、C# の文字のまま見せる。
- 読む側は `Authoring/EffectBlocks.cs` と `Authoring/EffectNodes.cs`、画面は `Studio.Desktop/StudioPage.Blocks.cs` と `StudioPage.EffectNodes.cs` にある。
- 線をマウスでつなぎ直す操作と、ブラウザー版の Studio の画面は、まだない。

## 段階 4 で作ったもの（事実）

同じ C# の効果を、Windows、ブラウザー、Android で動かす。ゲームの側は何も書き分けない。

| 環境 | 計算 | 描画 | 作った所 |
| --- | --- | --- | --- |
| Windows | HLSL | D3D12 の混ぜる表面 | `src/Windows/Graphics/StageEffects.cs` |
| ブラウザー | WGSL | WebGPU。`effects.wgsl` | `src/Runtime.Browser/BrowserEffects.cs`、`wwwroot/effects.js` |
| Android | GLSL ES 3.1 | GL ES 3.0 | `tests/Engine.Tests/AndroidEffectsProbe/AndroidEffects.cs`（Android 版も同じファイルをコンパイルする） |
| 計算機能のない Android | 頂点の計算（GLSL ES 3.0） | GL ES 3.0 | 同上 |

- 計算の順番は `EffectSchedule` の 1 か所だけにある。ブラウザーと Android は `PortableEffects` を共有し、命令の出し方だけが違う。
- 場面の色は対数で書いてあり、直接は足せない。粒は別の画像に集め、最後に 1 度だけ線形へ直して合わせる。粒がない画素は 1 ビットも変えない。
- ブラウザーと Android では、煙を置いた物で分けず、全部まとめて奥から並べる。ほかに透ける物を描かないからである。
- **描く側はフレームを飛ばすことがある。** 進めなかった刻みは、次のフレームの仕事が引き継ぐ（`EffectBatch`）。8 刻みを超えた古い分は捨てるが、置いたときに 1 度だけ生まれる粒は、残った先頭の刻みで生まれる。

### 番号と時刻だけで決まる粒

`[EffectLoop]` の段を書くと、粒の値を GPU に残さない。描くたびに、番号と経過時間から作る。刻みの計算がなく、GPU の計算機能がない機材でも出る。

```csharp
[EffectLoop(Count=nameof(Count),Life=nameof(Life))]
public static Fly Wander(float Age,uint Serial,in Fireflies Fx,in EffectFrame Frame,ref EffectRandom Random){ … }
[EffectDraw]
public static EffectSprite Draw(in Fly Fly)=>…;
```

- `Count` 個が、寿命を数で割った間隔で順に出始め、寿命が来ると次の番号で始め直す。寿命は 1～4095 刻み。
- 段は、この段と描く段だけにする。ほかの粒を読めず、出来事からも生まれない。
- 足りないときは、大切な物の粒を先に出す。

Windows の試験は、GPU のドライバーが出す OpenGL ES 3.1 で `AndroidEffects` を直接動かす（[`AndroidDevice.cs`](../../../tests/Engine.Tests/AndroidGl/AndroidDevice.cs)）。NVIDIA の GPU で確かめた（2026-12-26）。このとき、煙と水の箱が消える不具合が 1 つ見つかった。平行投影かどうかを条件の式で選ぶと、ドライバーが最初の翻訳だけ間違える。同じ意味の `mix` に替えて直した。

Android の実機では、まだ動かしていない。`GameSurface.cs` への組み込みは、この環境でコンパイルできず、確かめていない。

## 段階 5 で作ったもの（事実）

段が `in` で受けるだけで、粒が場面を読む。System を書いたり、つないだりする必要はない。見本は [`tests/EffectSourcesProbe/Effects.cs`](../../../tests/EffectSourcesProbe/Effects.cs) にある。

```csharp
[Effect(Capacity=1024)]
public struct Chips(){
    public float Reach=4f;      // 置いた物から何 m までを読むか
    …
    public static void Move(ref Chip Chip,in SceneSurface Scene,in Wind Wind,in EffectFrame Frame){
        Motion.Fall(ref Chip.Velocity,9.8f,Frame.Step);
        Motion.Drag(ref Chip.Velocity,Wind.At(Chip.Position),0.6f,Frame.Step);
        Motion.Move(ref Chip.Position,Chip.Velocity,Frame.Step);
        Motion.Collide(ref Chip.Position,ref Chip.Velocity,Scene,0.05f,0.4f,0.5f);
    }
    [EffectDraw(Mesh="Cube")]
    public static EffectMesh Draw(in Chip Chip)=>new(Chip.Position,0.1f,new(0.9f,0.25f,0.05f));
}
```

### 場面から読む値

| 引数 | 読める物 | 集め方 |
| --- | --- | --- |
| `SceneSurface` | いちばん近い表面までの長さ、向き、動く速さ | 物理の当たりと地形。見えるかどうかによらない |
| `Wind` | その場所の空気の速さ | 場面の `WindSource`。全体、丸い範囲、外向き、つむじの 4 種類 |
| `MeshSurface` | 物の表面の 1 か所と、外への向き | 効果を付けた物か、その親の形。広い面ほど多く選ぶ |
| `WaterField` | 水面の高さ、深さ、流れ。水が落ちて打つ所 | 場面へ `EffectScene.Add(EffectWater)` で渡した水 |

- **画面の深度は使わない。** カメラの外でも、物の裏でも、同じようにぶつかる。
- 集めるのは CPU で、1 刻みに 1 度。前と同じなら GPU へ送り直さない。
- ぶつかる形は、箱、球、カプセル、三角形。近い 1,024 個までで、置いた物のまわりを 8×8×8 のますに分けて調べる。
- 1 刻みに、ますの半分（`Reach` の 8 分の 1）より長く動く粒は、薄い形を通り抜けることがある。
- `IEffectSource` を実装すれば、ゲームやプラグインも読む値を足せる。書くのは、集めるメソッドと読むメソッドだけである。

### 帯と形

| 返す値 | 描く物 |
| --- | --- |
| `EffectRibbon` | 同じ物から生まれた粒を、生まれた順につなぐ光の帯。`Line` で何本にも分けられる |
| `EffectMesh` | 粒ごとに置く形。光を受け、奥を隠す。`[EffectDraw(Mesh=…)]` に `Cube`、`Sphere`、モデルの場所を書く |

### まだできないこと

- 流体の計算の水面は、まだ `EffectWater` へ渡していない。今は、ゲームが水の高さと速さを渡したときだけ、しぶきが出る。
- 粒ごとに置く形は、影を落とさず、材質の絵柄も持たない。
- 骨で動く物の表面は、動かす前の形になる。
- 計算機能のない Android では、帯を出さない。理由を診断に出す。

## 段階 6 と 7 で作ったもの（事実）

粒と同じ書き方で、立体の格子を計算する。段が目を 1 つずつ受け取り、隣の目は `in EffectVolume<T>` で読む。

```csharp
[EffectVolume(Size=nameof(Size),Resolution=nameof(Resolution),Cells=520_000,Boxes=2)]
public struct Air { public Vector3 Flow; public float Density; … }

public static void Curl(ref Air Cell,in EffectVolume<Air> Around,in EffectCell Here,…){ … }
[EffectRepeat(40,Checkerboard=true)]     // 市松の片方ずつを、くり返しならす
public static void Relax(ref Air Cell,in EffectVolume<Air> Around,in EffectCell Here){ … }
[EffectDraw]                             // EffectFog は煙と炎、EffectLiquid は水面
public static EffectFog Shown(in Air Cell,…)=>…;
```

- 粒の段から格子を読み、格子へ足せる。足し算は整数で行うので、足す順番が変わっても合計は同じになる。
- `Cells` と `Boxes` が上限である。箱が多すぎるときは、大切な物を残す。
- 煙と水は、エンジンの本体ではなくプラグインにした。使うゲームが `<CgePlugins>Smoke;Liquid</CgePlugins>` と書く。

| プラグイン | 部品 | できること |
| --- | --- | --- |
| [`Smoke`](../../../src/Engine/Plugins/Smoke.Runtime/Smoke.cs) | `Smoke`、`SmokeSource` | 流れる煙と炎。物をよけ、風に流れる。火の粉が流れに乗り、煙を残す |
| [`Liquid`](../../../src/Engine/Plugins/Liquid.Runtime/Liquid.cs) | `Liquid`、`LiquidSource` | 器にためる水、注ぐ水。物の当たりにぶつかる |

できないこと：

- 水は見た目だけで、物を押したり浮かせたりしない。
- ブラウザーと Android では、煙に場面の影が入らず、水の奥の絵が曲がって見えない。

## 段階 8 で作ったもの（事実）

効果と同じ物に `EffectClock` を付けると、時刻をほかから決められる。

| 部品の値 | 意味 |
| --- | --- |
| `Time` | 効果が始まってからの秒。止めておけば、絵も止まる |
| `Take` | 変えると、通った時刻の記録を捨てて、始めから進め直す |

- シーケンサーでは、`SequenceTarget` を付けた物に [`effect` のトラック](../../シーケンサー/編集状態と評価/lv2.md#効果の時刻事実)を書く。
- 1 度通った時刻へ戻ると、初めに通ったときと 1 画素も違わない絵になる。そのときの風や物の場所も、記録した値を使う。
- 16 刻みごとに、GPU の置き場を写しておく。戻るときは、手前の写しから進め直す。写しは最大 32 個、合わせて 256 MB までで、いっぱいになったら間隔を 2 倍にする。
- 1 フレームに進めるのは 64 刻みまで。遠くへ飛んだときは、何フレームかに分けて追い付く。
- **時計を付けた物は、1 つごとに自分の置き場と写しを持つ。** たくさんの物に付けると、GPU のメモリーが足りなくなる。
- 番号と時刻だけで決まる粒は、記録を使わず、今の値で描く。

時刻は、部品の値か、Studio のタイムラインの「効果の時刻」の行で決める。シーケンサーのファイルに書いてもよい。

## 書き方（採用案）

名前は仮である。効果はシーンに置く部品の 1 つで、中に粒の値と計算を書く。

```csharp
/// <summary>打ち付けた所から出る火花。</summary>
[Effect(Capacity=4096)]
public partial struct HitSparks(){
    public float Speed=5f;
    public OverLife Size=new(){ Keys="0 0.03, 1 0" };
    public OverLife3 Glow=new(){ Keys="0 1 0.6 0.2, 1 1 0.1 0" };
    public struct Spark{
        public Vector3 Position;
        public Vector3 Velocity;
        public float Age;
        public float Life;
    }
    // 出来事と ref の粒：出来事 1 件につき、粒が生まれる
    public static void Born(in HitSparks Fx,in HitEvent Hit,ref Spark Spark,ref EffectRandom Random){
        Spark.Velocity=(Hit.Normal+Random.OnSphere()*0.6f)*Fx.Speed;
        Spark.Life=Random.Range(0.3f,0.8f);
    }
    // ref の粒：毎刻み、動かす
    public static void Fly(ref Spark Spark,in EffectFrame Frame,in Wind Wind,in SceneSurface Scene){
        Motion.Fall(ref Spark.Velocity,9.8f,Frame.Step);
        Motion.Drag(ref Spark.Velocity,Wind.At(Spark.Position),0.6f,Frame.Step);
        Motion.Move(ref Spark.Position,Spark.Velocity,Frame.Step);
        Motion.Collide(ref Spark.Position,ref Spark.Velocity,Scene,0.02f,0.3f,0.2f);
    }
    // 描く物を返す：板、帯、メッシュ、光、デカール
    public static EffectSprite Draw(in HitSparks Fx,in Spark Spark)=>
        new(Spark.Position,Fx.Size.At(Spark.Age/Spark.Life),Fx.Glow.At(Spark.Age/Spark.Life)*4000f);
}
```

- **役割は引数の形で決まる。** 今の System と同じ考え方である。段は、書いた順に動く。
- `Motion.Fall` のような部品は、ただの静的メソッドである。エンジン、プラグイン、ゲームのどれに置いても使える。
- 描き方の材質には、今の `.cgesurface` を使える。

### ブロックとノード

作者の案をもとにした。Studio の画面と C# を、次のように 1 対 1 で対応させる。

| 画面 | C# | 例 |
| --- | --- | --- |
| ブロックの列 | 段のメソッド 1 つ | `Fly` |
| ブロック | 文 1 つ（部品の呼び出し） | `Motion.Drag(…);` |
| ブロックの入力 | 引数 | 風、抵抗の強さ |
| つながったノード | 引数の式 | `Wind.At(Spark.Position)` |
| 複数の入力へ分けた線 | 途中の変数 | `var Air=…;` |

```text
[落ちる]     重さ 9.8
[空気の抵抗] 強さ 0.6   風 ←─ 風を読む ←─ 粒の場所
[進む]
[ぶつかる]   はね返り 0.3
```

- **列そのものが、くり返しの中身である。** 「生きている粒ごと、刻みごと」のくり返しはエンジンが行うので、画面にループは要らない。
- **分岐は「もし」のブロックで表す。** 条件が入力になり、中のブロックが C# の `if` の中身になる。長い分岐が要れば、C# で新しいブロックを作る。
- ブロックは値を書き換えてよい。ノードは読むだけで、何も書き換えない。
- **ノードは、つながったブロックの直前の値で計算する。** 上のブロックが場所を動かした後なら、動いた後の場所を読む。同じ値を何度も使うときは、途中の変数にする。画面では「Part とおく」のブロックになる。
- ブロックの中のループ（近くの粒を調べる、圧力を何度も解く）は、C# の中に隠す。
- この形に合わない C# は、中身を変えずに「コードのブロック」として表示する。

### 値の入れ物

Houdini の「点、面、全体が値を持つ」形を、型の付いた 4 種類に絞る。

| 入れ物 | 1 つが持つ値の例 | 使う場面 |
| --- | --- | --- |
| 粒 | 場所、速さ、経過時間 | 火花、煙、しぶき |
| 帯 | 粒と、つながる順番 | 剣の軌跡、稲妻 |
| 格子（2D、3D） | 速さ、濃さ、熱 | 煙、炎、水 |
| 全体 | 合計、最大、数 | 明るさや数の調整 |

メッシュは、読むだけの元（`MeshSurface`）として扱う。

### GPU の計算で使える C#

| 使える | 使えない（翻訳のエラーにする） |
| --- | --- |
| `float`、`int`、`uint`、`bool`、ベクトル、値だけの `struct` | `class`、文字列、配列の作成、`LogicalScalar` |
| 四則、比較、ビット演算、`MathF` のうち決めた物 | 例外、`dynamic`、反射 |
| `if`、上限のある `for`、静的メソッドの呼び出し | 再帰、デリゲート、終わる回数の分からない `while` |

エラーは、Studio と Visual Studio で C# の行に出す。知らない書き方を黙って飛ばさない。

### 値の渡し方

調整する値は、全部を次の 1 つの形で渡す。

```text
値(寿命の割合 T, 粒ごとの乱数 R) = 下の曲線(T) から 上の曲線(T) の間を、R で選ぶ
```

- 一定の値、範囲、曲線、曲線の範囲は、どれもこの形になる。種類を変えても、GPU の計算を作り直さない。
- [Niagara の取り込み](../../../src/Engine/Tools/UnrealImport/Niagara.cs)も値を T と R の関数で読み、同じ形へ移す（事実）。
- T と R で表せない動きは、C# の式で書く。

## 変換（採用案）

| 順 | すること | 理由 |
| --- | --- | --- |
| 1 | 段ごとに、読む値と書く値を調べる | 待ち合わせと、置き場の使い回しを自動で決める |
| 2 | どこからも読まれない値を外す | メモリと転送を減らす |
| 3 | 粒ごとに独立した段を、1 回の計算にまとめる | GPU を呼ぶ回数と、読み書きを減らす |
| 4 | 値を種類ごとに並べ、1 本の置き場にまとめる | 必要な値だけを読める。環境ごとの、置き場の数の上限にも当たりにくい |
| 5 | HLSL、WGSL、GLSL ES を書き出す | 3 つの環境で動かす |
| 6 | 実行の順番を、環境によらない表として書き出す | 環境ごとの実行役を小さく保つ |

次の所では、3 のまとめを切る。隣の粒や格子を読む前、格子に足した値を読む前、並べ替えの前後。

**置き場所**　変換器 `src/Kernels` は .NET Standard 2.0 の共通ライブラリなので、ソース生成器と `tools/SdkTool` の両方から使える。HLSL は、今の材質の計算と同じ道具で翻訳する。WGSL と GLSL は文字のまま渡せるので、別の翻訳の道具が要らない。

### 環境ごとの実行

| 環境 | 渡す物 | 今の状態（事実） |
| --- | --- | --- |
| Windows | HLSL を翻訳した物 | GPU の計算を、粒子や煙などで使用中 |
| ブラウザー | WGSL | WebGPU で、露出の計算に使用中 |
| Android | GLSL ES 3.1 | 今の描画は `#version 300 es`。GPU の計算には 3.1 が要る |

Android で 3.1 を使えない機材では、下の「状態を持たない粒」だけを出し、ほかの効果は止めて診断に出す。別ブランチの Vulkan の描画が入る場合は、HLSL から作る経路に替えられる。

## 実行（採用案）

- **同じ種類の効果は、1 つの大きな置き場を分け合う。** 火花の効果が 100 か所にあっても、GPU の計算は 1 組で済む。置き場が足りないときは、大切でない物から出す数を減らす。
- 生きている粒だけを詰め、その数だけ計算して描く。
- 並べ替えは、数えて分ける方式（基数ソート）に替える。光を足すだけの粒は並べ替えない。
- 光を足すだけの粒は、置き場ごと 1 回で描く。煙のように奥を隠す粒は、置いた物ごとに分けて描き、ガラスなどほかの透ける物と奥から順に並べる。
- 効果の値は、描画の段で ECS から渡す。出来事は今の `IEvent` を使い、起きたティックの番号を付ける。

### 時刻と乱数

- 計算は 1/60 秒の一定の刻みで進め、描画では前後の刻みの間を補う。1 フレームに最大 8 刻みとし、超えた分は捨てて診断に数える。
- 生まれる数も刻みごとに決め、出来事の粒は、起きたティックに当たる刻みで生む。描画の間隔では、出る粒が変わらない。
- 乱数は、効果の種、粒の通し番号、使う場所の番号から直接求める。時刻や計算の順番を混ぜない。
- 同じ GPU では、同じ刻みを進めれば同じ絵になることを目標にする。**GPU の機種が違えば、小さな差が出る。**

### 状態を持たない粒

経過時間から場所を直接計算できる粒は、値を保存しない。段の代わりに `Spark At(uint Index,float Age,…)` を 1 つ書く。

- 描く時に計算するので、GPU の計算機能が無い機材でも動く。
- 時刻を戻すと、その場で正しい絵が出る。雨、雪、ほこり、火の粉に向く。

### 時刻を戻す

状態を持つ効果は、決めた間隔ごとに置き場を控え、戻すときは一番近い控えから計算し直す。[実装した形](#段階-8-で作ったもの事実)では、Studio の中だけでなく、ゲームの中でも使える。

## 試作で確かめたこと（測定）

一番危ない前提は「1 つの C# から 3 つの言語を作り、同じ答えになる」ことである。約 120 行の変換器を作り、火花 65,536 個を 120 刻み動かして比べた。

| 確かめたこと | 結果 |
| --- | --- |
| HLSL と GLSL ES 3.1 の文法 | `glslangValidator` 15.1 で合格。製品で使う DXC では試していない |
| WGSL の実行 | ヘッドレスの Chromium の WebGPU で動いた |
| 粒の通し番号（整数と乱数の決まり） | CPU と全部一致 |
| 粒の場所。CPU との差 | 中央値 0.007 mm、99 % が 0.22 mm 以下、最大 89 mm |
| 寿命が 1 刻みずれた粒 | 65,536 個中 2 個。上の最大の差は、こうした粒と、はね返りで開いたと見ている |
| 同じ計算を 2 回 | 1 ビットも違わない |
| 段をまとめた版と、分けた版 | 1 ビットも違わない |
| 粒から格子へ足した合計 | CPU と完全に一致（整数で足すため） |
| 使わない値 | 自動で外れ、1 個 52 バイトが 36 バイトになった |

GPU はソフトウェアで代わりに動かした物（SwiftShader）なので、**本物の GPU での速さと差は分かっていない。** まとめた版は 1 刻み 7.7～8.1 ms、分けた版は 9.1～10.1 ms だった。参考値として残す。

試作のコードはリポジトリに入れていない。段階 1 で作り直した。

### 段階 1 の実装で確かめたこと（測定）

HLSL と GLSL は Vulkan で、WGSL は WebGPU（Dawn）で動かした。HLSL は、製品で使う DXC で翻訳した。

| 確かめたこと | 結果 |
| --- | --- |
| 整数の式、文の順番、写し、参照、くり返し | 3 つの言語とも、CPU と完全に一致 |
| 乱数で作った 60 個の計算（整数） | 3 つの言語とも、CPU と完全に一致 |
| 小数の式と関数 | 関数ごとに、実装の前に決めた幅に収まった |
| 段をまとめた版と分けた版。値を外した版と外さない版 | 描く物と格子が 1 ビットも違わない |
| 火花 4,096 個を 30 刻み。場所の CPU との差 | 99 % が 1 mm 未満 |
| D3D12 用の DXIL への翻訳 | 通った。動かしてはいない |

動かした GPU は、どちらもソフトウェアの代わり（llvmpipe と SwiftShader）である。**本物の GPU、D3D12、Android の機材では動かしていない。** 速さも測っていない。

### 段階 2 の実装で確かめたこと（測定）

計算は 3 つの言語で動かして CPU の答えと比べた。絵と時間は、Direct3D 12 のゲームを Wine と llvmpipe（ソフトウェアの描画）で動かして測った。

| 確かめたこと | 結果 |
| --- | --- |
| 粒の数、通し番号、値 | 数と番号は CPU と完全に一致。値の差は 0.2 % 以下 |
| 30、60、120 fps | 同じ時刻の粒が 1 ビットも違わない |
| 原点から 1 兆 m 離した場面の絵 | 1 画素も違わない |
| 100 か所に置いた効果 | 1 か所ずつ動かした答えと一致し、混ざらない |
| `GpuParticles` と同じ動きを書いた絵 | 明るさの合計は 97～101 %。散らばりの差は、同じ粒の種だけを変えた差の 1.2～1.6 倍 |
| 同じ数の粒にかかる GPU の時間 | `GpuParticles` の 79～109 %（14 回の測定。粒のない場面の時間を引いた値）。同じ版でも、測るたびに 15 ポイントほど変わる |

**本物の GPU では測っていない。** 時間の比は、作者の PC で `EngineProbe effects.cost` を動かして確かめる必要がある。

### 段階 3 と 3b の実装で確かめたこと（測定）

| 確かめたこと | 結果 |
| --- | --- |
| 数、曲線の点の数と形、C# の始めの値を変えたビルド | 翻訳は 0 回（初めは 12 回）。絵は 518,400 画素のうち 30,455 画素が変わった |
| 段の計算を 1 か所変えたビルド | 翻訳は 1 回だけ |
| 曲線を使う粒の値 | 3 つの言語とも、CPU との差は 0.1 % 以下。動いている間に曲線を変えても同じ |
| 取り込んだ曲線（直線、一定、3 次）の 201 か所の値 | UE の式との差は、最大の値の 0.4 % 以下 |
| Studio の画面で直して保存したファイル | 直した行だけが変わった。開き直した図は、保存したときと同じ |

### 段階 4 の実装で確かめたこと（測定）

- 番号と時刻だけで決まる粒は、HLSL、WGSL、GLSL、ブラウザー、Android、計算機能のない Android の 6 つの道で、CPU の答えと合った。
- `tests/EffectPortableProbe` を Windows 版と Web 版で動かし、960×540 の絵を比べた。

| 効果 | 広さ（Web ÷ Windows） | 真ん中のずれ |
| --- | --- | --- |
| 赤い輪（番号と時刻だけ） | 88 % | 0.1 ドット |
| 緑の粒（値を残す） | 83 % | 2.0 ドット |
| 青い煙（奥から並べる） | 96 % | 0.8 ドット |

広さの差は、画面全体の明るさの違いで、淡い縁を数えるかどうかが変わるためである。どの環境も GPU はソフトウェアの代わりなので、速さは測っていない。

### 段階 5 の実装で確かめたこと（測定）

`tests/EffectSourcesProbe` を Windows 版と Web 版で動かし、960×540 の絵で測った。

| 確かめたこと | 結果 |
| --- | --- |
| 絵に出ない台の上に落とした破片 | 台の上（1.24 m）で止まる。台がなければ床（0.04 m）まで落ちる |
| 破片が落ちて止まるまで、カメラを後ろへ向けておく | ずっと見ていた絵と 1 画素も違わない |
| 秒速 4 m の風 | 球の表面から出た光が、風下へ 0.95 m ずれる |
| 段のある流れ | 段の下からしぶきが出る。水を渡さなければ 1 画素も出ない |
| 粒に置いた立方体と、同じ場所の普通の立方体 | 広さは同じ。色の差は平均 0.012（255 段階） |
| 原点から 1 兆 m 離した場面 | 1 画素も違わない |
| Web 版の広さ（Web ÷ Windows） | 破片 99 %、立方体 100 %、帯 74 %。帯の差は、淡い縁の数え方による |

### 段階 6 と 7 の実装で確かめたこと（測定）

格子の値は、3 つの言語とも CPU の答えと比べた。煙は `tests/EffectVolumeProbe`、水は `tests/EffectSplashProbe` の絵でも測った。

| 確かめたこと | 結果 |
| --- | --- |
| 同じ設定の `GasVolume` との絵の差 | 火の勢いを 1 割弱めただけの差の 43 %。濃さの合計は 98 % |
| 同じ箱での、煙にかかる GPU の時間 | `GasVolume` の 105 %（168 ms と 161 ms）。ソフトウェアの描画での値で、本物の GPU では測っていない |
| 器と、注ぐ水にかかる GPU の時間 | 137 ms（ソフトウェアの描画。比べる相手がないので、合格の条件にはしていない） |
| 秒速 3 m の風、煙の上に置いた台 | 煙が風下へ 36 ドット流れ、台をよけて 54 ドット上がる |
| 器に入れた水が静まった高さ | 体積の式との差が 5 % 未満。壁からも底からも漏れない |
| 粒が格子へ足した重さ | 粒の重さの合計と、完全に一致 |
| 原点から 1 兆 m 離した場面 | 煙も水も 1 画素も違わない |
| Web 版の広さ（Web ÷ Windows） | 水 100 %、炎 50 %。炎の差は、画面全体の明るさの違いで、淡い縁が数に入らないため |

### 段階 8 の実装で確かめたこと（測定）

| 確かめたこと | 結果 |
| --- | --- |
| 90 刻みまで流し、45 へ戻した絵 | 45 で止めた絵と 1 画素も違わない |
| そこから 60 へ進めた絵 | 続けて 60 まで流した絵と 1 画素も違わない |
| 粒、煙の格子、水の値 | 3 つの言語で、1 ビットも違わない |
| Web 版の火花の広さ（Web ÷ Windows）と、真ん中のずれ | 94 %、0.7 ドット |

## 検査

| 段階 | 確かめること | 比べる相手 | 合格の例 | わざと壊した実装 |
| --- | --- | --- | --- | --- |
| 1 | 式、文、数学関数の変換 | 同じ C# を CPU で動かした答え | 整数は完全に一致。小数は関数ごとに決めた幅 | 演算の優先順位のかっこを落とす |
| 1 | 使えない書き方 | 期待する診断 | 正しい行にエラーが出る | 知らない式を黙って飛ばす |
| 1 | 段をまとめる | 分けた版 | 完全に一致 | 格子を読む前でまとめを切らない |
| 1 | 使わない値を外す | 外さない版 | 描く値が一致 | 後の段が読む値も外す |
| 2 | 30、60、120 fps | 60 fps | 同じ時刻の粒が一致 | 経過秒をそのまま使う |
| 2 | 原点から遠い場所 | 原点の近く | 固定点からの差が完全に一致 | 世界の座標を `float` に直す |
| 2 | 同じ効果を 100 か所に置く | 1 か所ずつ動かした結果 | 粒が一致し、混ざらない | 効果の番号を見ない |
| 2 | 深度と HDR | 今の混ぜる表面 | 対数の符号化が一致 | 線形の深度を書く |
| 3 | 値を変えたビルド | 翻訳した成果物の名前と時刻 | 作り直した成果物が 0 個 | 毎回翻訳する |
| 3 | 取り込んだ曲線 | UE の曲線の式 | 途中の値の差が 0.4 % 以下 | 3 次の曲線を直線で読む |
| 3b | 画面で直して保存した C# | 直す前のファイル | 直した行だけが変わる | ファイル全体の空白を整える |
| 4 | 3 つの環境 | CPU の答え | 決めた幅に収まる | 乱数の桁あふれの扱いを変える |
| 5 | カメラの外での当たり | ずっと見ていた絵 | 1 画素も違わない | 物理の当たりを渡さない |
| 5 | 滝の所のしぶき | 滝を置いた場所 | 水がなければ 0 画素。あれば滝の下に出る | 段差を見ない |
| 5 | 粒に置く形の絵 | 同じ場所の普通の物 | 色の差が平均 1 以下（255 段階） | 太陽の光を当てない |
| 8 | 時刻を戻して進める | 続けて進めた結果 | 同じ GPU の上で完全に一致 | 生まれた数の控えを戻さない |

小数の動きは、はね返りの前後で差が大きく開く。最大の差だけで合否を決めず、99 % の値と、粒の総数を使う。

## 測ってから決めること

- 本物の GPU での速さ。`GpuParticles` と同じ数、同じ絵で比べる。
- C# を書き換えてから絵が変わるまでの時間。
- 1 本の置き場にまとめる形が、Android の GPU でも速いか。
