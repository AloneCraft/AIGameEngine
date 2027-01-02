# 行動を選ぶグラフ（Behavior Graph）

敵や住人が「次に何をするか」を選ぶ仕組みです。小さなノードを線でつないで書きます。
正本は C# のコード 1 つだけです。ビルドの時に、ノードごとの関数を持つ System に変わります。実行時に名前で探すことはありません。

## 書き方

```csharp
using AIGameEngine.Runtime.Behaviour;
using static AIGameEngine.Runtime.Behaviour.BehaviorNodes;

public partial struct 見張り:IBehaviorGraph{
    static ref readonly 視界 B=>ref Read<視界>();   // 読む部品
    static ref 記憶 M=>ref Write<記憶>();           // 書く部品

    public static BehaviorNode Root=>Selector(追跡,巡回);
    static BehaviorNode 追跡=>Do<追う>().When(B.距離<5);
    static BehaviorNode 巡回=>Sequence(東へ,一息,数える);
    static BehaviorNode 東へ=>Do(new 歩く{行き先=B.東});
    static BehaviorNode 一息=>Wait(2);
    static BehaviorNode 数える=>Set(ref M.回数,M.回数+1);
}
```

- 1 つの宣言が 1 つのノードです。かっこの中に書いた名前が線になります。
- 始まりは `Root` です。終わったら、次のティックに始めから行います。
- 1 つのノードにつなげる親は 1 つだけです。同じことを 2 か所で行う時は、宣言を 2 つ書きます。
- グラフの struct は、それ自体が部品です。シーンの物に付けると動きます。進み具合の部品 `BehaviorGraphRuntime<見張り>` は自動で付きます。
- コードから物を作る時は、進み具合の部品も一緒に渡します。
- 宣言の中身は実行されません。実行しようとすると例外になります。

## 行動を作る

行動は、部品と、それを受け取る普通の System で作ります。

```csharp
public struct 歩く:IBehaviorAction{
    public Logical.Vector3 行き先;
    public BehaviorResult Result{get;set;}
}
[SystemPhase(SystemPhase.PostPhysics)]
public struct 歩くを行う:ISystem{
    public void Update(ref Transform Transform,ref 歩く Walk,in State State){
        if(着いた){ Walk.Result=BehaviorResult.Success; }
    }
}
```

- 行っている間だけ、行動の部品が有効になります。System は、行っている物だけで動きます。
- 終わったら `Result` に `Success` か `Failure` を入れます。次のティックにグラフが先へ進みます。
- 行動の部品は、グラフと同じ物に付けておきます。付け外しはしません。
- 有効と無効はグラフが決めます。ゲームから切り替えても、次のティックに戻ります。
- `Do(new 歩く{…})` は、始める時に 1 回だけ値を書きます。`Do<歩く>()` は、部品の値をそのまま使います。
- 同じフェーズの System は、書かなくてもグラフの後に動きます。前に動かす時は `[RunsBefore(typeof(見張り))]` を付けます。
- グラフにも `[SystemPhase]`、`[RunsAfter]`、`[RunsBefore]` を付けられます。フェーズは `FixedSimulation`（既定）、`PhysicsSimulation`、`PostPhysics` から選びます。

途中でやめさせられた時に片付けるには、知らせを受け取ります。同じティックに 1 回だけ届きます。

```csharp
public struct 歩くをやめた:ISystem{
    public void Update(in BehaviorStopped<歩く> Stopped,ref State State){ /* Stopped.Entity の片付け */ }
}
```

同じ行動へ移った時は、次の行動の値を書いた後に知らせが届きます。前の値は残っていません。

## ノードの種類

| 書き方 | すること |
| --- | --- |
| `Sequence(甲,乙)` | 順番に行う。1 つ失敗したら失敗 |
| `Selector(甲,乙)` | 上から試す。1 つ成功したら成功 |
| `Parallel(甲,乙)` | 同時に行う。全部成功で成功、1 つ失敗で失敗 |
| `Parallel(BehaviorCount.Any,BehaviorCount.All,甲,乙)` | 同時に行う。成功と失敗が、いくつそろえば終わるかを選ぶ |
| `Repeat(甲)`、`Repeat(甲,3)`、`Repeat(甲,Until:BehaviorResult.Success)` | 繰り返す。1 ティックに 1 回まで |
| `Invert(甲)` | 成功と失敗を逆にする |
| `Cooldown(甲,2)` | 終わるか、やめてから 2 秒の間は、行わずに失敗する |
| `Timeout(甲,2)` | 2 秒で終わらなければ、やめて失敗する |
| `Condition(B.距離<5)` | 合えば成功、合わなければ失敗 |
| `Wait(2)` | 2 秒待つ |
| `Set(ref M.回数,M.回数+1)` | 値を書く |
| `Do<歩く>()`、`Do(new 歩く{…})` | 行動を行う |
| `Graph<別のグラフ>()` | 別のグラフを、ここへ入れる |

- `Repeat` で `Until` を選ぶと、その結果になった時に成功します。回数のうちにならなければ失敗します。
- `Parallel` は、どの子も 1 回ずつ進めてから、終わるかを決めます。成功と失敗が両方そろったら失敗です。
- 秒は、固定ティックの数に直して数えます。`Wait` と `Timeout` の長さは、始める時に決まります。
- グラフが無効の間は時間も止まり、行動も休みます。有効に戻すと途中から続きます。

## 条件と割り込み

条件は `.When(条件)` でノードに付けます。変わった時に何をやめるかを、2 つ目で選べます。

| 選び方 | すること |
| --- | --- |
| `BehaviorAbort.Both`（既定） | 下の `Self` と `Lower` の両方 |
| `BehaviorAbort.Self` | 合わなくなったら、このノードをやめる |
| `BehaviorAbort.Lower` | 合うようになったら、`Selector` の中で後ろにあるノードをやめて、ここへ移る |
| `BehaviorAbort.None` | 始める時だけ調べる |

- 失敗した枝は、条件が一度崩れて、また合うまで試し直しません。
- 行動が終わったのと条件が崩れたのが同じティックなら、やめる方が先です。

## 式に書けるもの

`Read` と `Write` の部品のフィールド、定数、比較、計算、`Exists(相手)` です。`Logical.Vector3` などのエンジンの数値の計算も使えます。
`Exists` は、相手の Entity がまだいるかを調べます。

ほかの関数、書き換わる共有の値、配列、中で計算するプロパティは使えません。難しい計算は、普通の System で済ませて部品のフィールドに書き、それを読みます。

## 間違いの知らせ

書き方が決まりから外れると、その場所と理由がビルドエラーになります。

| 番号 | 理由 |
| --- | --- |
| BEHAVIOR001 | グラフの型が、名前空間に直接書いた `partial struct` でない |
| BEHAVIOR002 | ノードの書き方が違う（名前の無い子、選び分け、二重の `When` など） |
| BEHAVIOR003 | 2 か所からつないだノード、輪 |
| BEHAVIOR004 | 式に使えないもの |
| BEHAVIOR005 | 意味の無い設定（負の秒、0 回、子が無い、など） |
| BEHAVIOR006 | 同時に行う子が、同じ行動を使う |
| BEHAVIOR007 | グラフが自分を呼び続ける |
| BEHAVIOR008 | 固定ティックでないフェーズ |
| BEHAVIOR009 | どこにもつないでいないノード（警告） |
| BEHAVIOR010 | シーンか `Spawn` で作る物に、グラフが使う部品が足りない |
| BEHAVIOR011 | 同じ物に付けた 2 つのグラフが、同じ行動を使う |
| BEHAVIOR012 | `[FormerName]` の名前が、1 つのノードに決まらない |

BEHAVIOR010 は、`Update` の引数と同じ組で作った物までは調べません。`Update` の引数は、物の作り方を決めるものではないためです。

## 今どのノードにいるか

`BehaviorGraphRuntime<見張り>` の `IsRunning(番号)` で分かります。番号は `NodeNames` の並びです。別のグラフの中のノードは `呼ぶ/東へ` のような名前になります。

## 保存と、名前の引き継ぎ

ゲームの途中の保存には、今いるノードと、数えた時間や回数が入ります。読み直すと続きから動きます。終わった行動はやり直しません。

ノードは番号でなく名前で保存します。ノードを足しても、並べ替えても、前の保存を読めます。名前を変えた時は、前の名前を書いておきます。

```csharp
[FormerName("Wait1")]
static BehaviorNode 一息=>Wait(2);
```

- 前の名前は 2 つ以上付けられます。使わなくなった名前は、`[FormerName]` で引き継いだ後に、別のノードへ付け直さないでください。
- 実行中だったノードが無くなったか、種類やつなぎ先が変わった時は、`CGE-BEHAVIOR` で 1 回だけ知らせ、始めから動きます。していた行動には `BehaviorStopped` が届きます。
- 秒の値を変えた時、始めていた `Wait` と `Timeout` は、始めた時の長さで終わります。
- 区画の物の進み具合は保存しません。生き続けている物は今の値を残します。
- ゲームが使う部品の組が変わると、前の保存は読めません。これは、グラフに限らない決まりです。新しい種類の行動を足した時に起こります。
- ノードを変えたために `Update` の引数だけで決まる部品の組が変わっても、保存の全体が読めなくなることはありません。ただし、その組で作っていた物があれば断ります。シーンか `Spawn` で宣言した組なら読めます。

詳しい決まりは[入出力](../../スケーラビリティ/入出力/lv2.md#behavior-graph-の続き)にあります。

## Studio で図として直す

グラフを書いた C# のファイルを開くと、中央の上に「グラフ」のタブが出ます。新しく作る時は、「コード」のタブの「グラフを足す」を押します。
正本は C# のままです。図で直すと、その宣言だけが変わります。触っていない行、コメント、空白、改行の種類は変わりません。

| すること | 操作 |
| --- | --- |
| ノードを足す | 上の種類を押す。選んだノードの下につながる。`Wait1` のような名前が付く |
| 名前を変える | 選んで F2。または右の欄 |
| 値と条件を変える | 右の欄に C# の式で書く。読めない式は、書かずに理由を出す |
| つなぐ | 親の下の丸から、子まで引く。または右の欄の「親」 |
| 順番を変える | 右の欄の「先に行う」「後に行う」 |
| 外す | 右の欄の「親」で「（つながない）」を選ぶ |
| 動かす | カードを引く。下のノードも一緒に動く。Shift を押しながら引くと、そのノードだけ動く |
| 消す | Delete。子は残り、つないでいないノードになる |
| 元に戻す、やり直す | Ctrl+Z、Ctrl+Y。C# と場所の両方が戻る |
| 隣のノードを選ぶ | 矢印。上は親、下は最初の子、左右は同じ並び |

- 番号は使い回しません。`Wait1` を消してから足すと `Wait2` になります。前の保存にいるノードと取り違えないためです。
- 一度保存した名前を変えると、`[FormerName]` を自動で付けます。まだ保存していない名前には付けません。
- 間違いのあるノードには赤い印が付き、選ぶと右の欄に理由が出ます。式の中の型の間違いは、少し遅れて出ます。
- 場所と次の番号は、隣の `見張り.cs.graph.json` に書きます。無くても、壊れていても、ゲームの動きは変わりません。その時は、親の下に並べて見せます。
- ブラウザー版の Studio では使えません。

### 動いているノードを見る

Studio の「実行」でゲームを動かすと、動いているノードの枠が琥珀色になり、「実行中」と出ます。同じグラフを持つ物が 2 つ以上あれば、上の欄で選びます。Windows で動かしたときだけ出ます。ブラウザーで動かしたゲームの様子は出ません。
ゲームは、環境変数 `CGE_BEHAVIOR_WATCH` にファイルの場所がある時だけ、0.1 秒ごとに様子を書きます。Studio が自動で渡します。書くのは 256 個の物までで、グラフの動きは変わりません。

## 確かめ方

[機能票 `behaviour.graph`](../../../features/behaviour.graph/feature.json) が、[検査用のゲーム](../../../tests/BehaviorGraphProbe/Probe.cs)と[生成器の試験](../../../tests/Engine.Tests/CodeAnalysis/BehaviorGraphAnalyzerSpec.cs)で確かめます。
[見張りの見本](../../../tests/BehaviorGraphProbe/Graphs.cs)は、見回り、見つけたら追い、見失ったら戻ります。
保存は[機能票 `behaviour.graph-snapshot`](../../../features/behaviour.graph-snapshot/feature.json) が、[別の検査用のゲーム](../../../tests/BehaviorGraphSnapshotProbe/Probe.cs)で確かめます。
編集画面は[機能票 `studio.behaviour-graph`](../../../features/studio.behaviour-graph/feature.json) が、[編集の処理の試験](../../../tests/Engine.Tests/Authoring/BehaviorGraphEditing.cs)と、[画面をマウスとキーで操作する検査](../../../Studio.Desktop/Probe/BehaviorGraphPaneProbe.cs)で確かめます。
