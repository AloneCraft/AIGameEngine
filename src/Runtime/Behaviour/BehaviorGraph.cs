using System.Text.Json.Serialization;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
namespace CSharpGameEngine.Runtime.Behaviour;
/// <summary>
/// 線でつないだノードで、行動を選ぶ（Behavior Graph）。<c>partial struct</c> に付け、ノードを <see cref="BehaviorNodes"/> で書く。
/// 1 つの宣言が 1 つのノードで、かっこの中の名前が線になる。宣言の中身は実行しない。ソース生成が読み、System のコードにする。
/// <code>
/// using static CSharpGameEngine.Runtime.Behaviour.BehaviorNodes;
/// public partial struct Guard:IBehaviorGraph{
///     static ref readonly Sight S=>ref Read&lt;Sight>();
///     public static BehaviorNode Root=>Selector(Hunt,Patrol);
///     static BehaviorNode Hunt=>Do&lt;Chase>().When(S.Distance&lt;5);
///     static BehaviorNode Patrol=>Sequence(GoEast,Rest);
///     static BehaviorNode GoEast=>Do(new Walk{Goal=S.East});
///     static BehaviorNode Rest=>Wait(2);
/// }
/// </code>
/// グラフの struct はそれ自体が部品で、シーンの物に付けると動く。無効にすると止まり、有効に戻すと途中から動く。
/// </summary>
public interface IBehaviorGraph {
    /// <summary>始まりのノード。終わったら、次のティックに始めから行う。</summary>
    static abstract BehaviorNode Root{get;}
    /// <summary>ノードの名前。番号の順に並ぶ。ソース生成が書く。</summary>
    static virtual ReadOnlySpan<string>NodeNames=>[];
}
/// <summary>
/// グラフの行動。部品と、それを受け取るゲームの System で作る。行っている間だけ部品が有効になるので、System は行っている物だけで動く。
/// 終わったら <see cref="Result"/> に <see cref="BehaviorResult.Success"/> か <see cref="BehaviorResult.Failure"/> を入れる。次のティックにグラフが先へ進む。
/// </summary>
public interface IBehaviorAction {
    BehaviorResult Result{get;set;}
}
/// <summary>ノードの様子。</summary>
public enum BehaviorResult:byte {
    Running,
    Success,
    Failure,
}
/// <summary>条件が変わった時に、何をやめるか。</summary>
public enum BehaviorAbort:byte {
    /// <summary>やめない。条件は、始める時だけ調べる。</summary>
    None,
    /// <summary>条件が合わなくなったら、このノードをやめる。</summary>
    Self,
    /// <summary>条件が合うようになったら、<c>Selector</c> の中で後ろにあるノードをやめて、このノードへ移る。</summary>
    Lower,
    /// <summary>両方。</summary>
    Both,
}
/// <summary><c>Parallel</c> の子が、いくつそろえば終わるか。</summary>
public enum BehaviorCount:byte {
    All,
    Any,
}
/// <summary>行動が終わる前にやめさせられた知らせ。<c>Update(in BehaviorStopped&lt;Chase> Stopped,…)</c> と書いた System へ、同じティックに 1 回だけ届く。</summary>
/// <param name="Entity">行動をしていた物。</param>
public readonly record struct BehaviorStopped<TAction>(Entity Entity):IEvent where TAction:struct,IBehaviorAction;
/// <summary>グラフの進み具合。グラフを付けた物へ自動で付く。</summary>
public struct BehaviorGraphRuntime<TGraph>:IRuntimeComponent<TGraph> where TGraph:struct,IBehaviorGraph {
    private BehaviorNodeState[]?Nodes;
    private Entity Owner;
    /// <summary>グラフが動いたティックの数。止めている間は進まない。</summary>
    private long Tick;
    private BehaviorResult Last;
    /// <summary>最後に動いたティックの、始まりのノードの様子。</summary>
    [JsonIgnore]public readonly BehaviorResult Result=>this.Last;
    /// <summary><see cref="IBehaviorGraph.NodeNames"/> の番号のノードが、動いている最中か。</summary>
    public readonly bool IsRunning(int Node)=>this.Nodes is { }Now&&(uint)Node<(uint)Now.Length&&Now[Node].Running;
    /// <summary>1 ティックを始める。生成したコードが呼ぶ。</summary>
    internal Span<BehaviorNodeState>Begin(Entity Entity,int Count,out long Tick){
        if(this.Nodes is not { }Now||Now.Length!=Count){
            this.Nodes=new BehaviorNodeState[Count];
            this.Tick=0;
        }else if(this.Owner!=Entity){
            // 部品を写して作った物が、元の物の進み具合を書き換えないようにする。
            this.Nodes=[.. Now];
        }
        this.Owner=Entity;
        Tick=this.Tick++;
        return this.Nodes;
    }
    internal void End(BehaviorResult Result)=>this.Last=Result;
}
// 書くのは生成したコードだけなので、グラフの無いゲームでは、だれも書かない。
#pragma warning disable CS0649
/// <summary>ノード 1 つの進み具合。生成したコードが使う。</summary>
internal struct BehaviorNodeState {
    internal bool Running;
    /// <summary>最後に調べた時に、条件が合っていたか。</summary>
    internal bool Seen;
    internal BehaviorResult Result;
    /// <summary>何番目の子か、何回繰り返したか。</summary>
    internal int Step;
    /// <summary>待つ、時間切れ、休みが終わるティック。行動では、始めたティック。</summary>
    internal long Until;
}
/// <summary>グラフが部品に何をしたか。生成したコードが使う。</summary>
internal struct BehaviorSlot {
    internal bool Enabled;
    internal bool Written;
}
#pragma warning restore CS0649
/// <summary>行動の部品の <c>Result</c> を読み書きする。生成したコードが使う。</summary>
internal static class BehaviorActions {
    internal static void Start<TAction>(ref TAction Action,ref BehaviorSlot Slot)where TAction:struct,IBehaviorAction{
        Action.Result=BehaviorResult.Running;
        Slot.Enabled=true;
        Slot.Written=true;
    }
    internal static BehaviorResult ResultOf<TAction>(ref TAction Action)where TAction:struct,IBehaviorAction=>Action.Result;
}
internal static class BehaviorTime {
    private const int Bits=20;
    /// <summary>
    /// 秒をティックの数に直す。0.1 秒のように 2 進数でちょうど書けない秒が 1 ティック延びないように、1/1024 ティックまでの端数は切る。
    /// 負の秒は 0、長すぎる秒は、いつまでも来ないティックになる。
    /// </summary>
    internal static long ToTicks(LogicalScalar Seconds,int Rate){
        if(Seconds<=LogicalScalar.Zero){ return 0; }
        if(!Seconds.TryToScaledInt64(Bits,out var Scaled)){ return long.MaxValue/4; }
        var Ticks=((Int128)Scaled*Rate-(1<<Bits-10)+(1<<Bits)-1)>>Bits;
        return (long)Int128.Clamp(Ticks,0,long.MaxValue/4);
    }
}
/// <summary>グラフのノード。宣言を書くためだけの型で、実行しない。</summary>
public readonly struct BehaviorNode {
    /// <summary>条件が合う時だけ行う。</summary>
    public BehaviorNode When(bool Condition,BehaviorAbort Abort=BehaviorAbort.Both)=>throw BehaviorNodes.NotRun();
}
/// <summary>ノードの書き方。<c>using static</c> で使う。宣言を書くためだけの関数で、実行すると例外になる。</summary>
public static class BehaviorNodes {
    internal static NotSupportedException NotRun()=>new("A behavior graph is read by the source generator. Its declarations cannot be run.");
    /// <summary>条件や値の式で読む部品。<c>static ref readonly Sight S=>ref Read&lt;Sight>();</c> と書く。</summary>
    public static ref readonly T Read<T>()where T:struct=>throw NotRun();
    /// <summary><see cref="Set{T}"/> で書く部品。</summary>
    public static ref T Write<T>()where T:struct=>throw NotRun();
    /// <summary>順番に行う。1 つ失敗したら失敗し、残りは行わない。</summary>
    public static BehaviorNode Sequence(params ReadOnlySpan<BehaviorNode>Children)=>throw NotRun();
    /// <summary>上から試す。1 つ成功したら成功する。</summary>
    public static BehaviorNode Selector(params ReadOnlySpan<BehaviorNode>Children)=>throw NotRun();
    /// <summary>同時に行う。全部成功したら成功し、1 つ失敗したら残りをやめて失敗する。</summary>
    public static BehaviorNode Parallel(params ReadOnlySpan<BehaviorNode>Children)=>throw NotRun();
    /// <summary>同時に行う。成功と失敗がいくつそろえば終わるかを選ぶ。両方そろった時は失敗になる。</summary>
    public static BehaviorNode Parallel(BehaviorCount Success,BehaviorCount Failure,params ReadOnlySpan<BehaviorNode>Children)=>throw NotRun();
    /// <summary>繰り返す。1 回終わったら、次のティックに始めから行う。</summary>
    /// <param name="Child">繰り返すノード。</param>
    /// <param name="Times">回数。書かなければ終わらない。</param>
    /// <param name="Until">この結果になったら成功する。回数のうちにならなければ失敗する。</param>
    public static BehaviorNode Repeat(BehaviorNode Child,int Times=0,BehaviorResult Until=BehaviorResult.Running)=>throw NotRun();
    /// <summary>成功と失敗を逆にする。</summary>
    public static BehaviorNode Invert(BehaviorNode Child)=>throw NotRun();
    /// <summary>終わってから <paramref name="Seconds"/> 秒の間は、行わずに失敗する。</summary>
    public static BehaviorNode Cooldown(BehaviorNode Child,LogicalScalar Seconds)=>throw NotRun();
    /// <summary><paramref name="Seconds"/> 秒で終わらなければ、やめて失敗する。</summary>
    public static BehaviorNode Timeout(BehaviorNode Child,LogicalScalar Seconds)=>throw NotRun();
    /// <summary>条件が合えば成功、合わなければ失敗。すぐ終わる。</summary>
    public static BehaviorNode Condition(bool Condition)=>throw NotRun();
    /// <summary><paramref name="Seconds"/> 秒待つ。長さは始める時に決まる。</summary>
    public static BehaviorNode Wait(LogicalScalar Seconds)=>throw NotRun();
    /// <summary>値を書く。すぐ成功する。</summary>
    public static BehaviorNode Set<T>(ref T Target,T Value)=>throw NotRun();
    /// <summary>行動を行う。部品の値はそのまま使う。</summary>
    public static BehaviorNode Do<TAction>()where TAction:struct,IBehaviorAction=>throw NotRun();
    /// <summary>行動を行う。始める時に 1 回、部品へ <paramref name="Start"/> を書く。</summary>
    public static BehaviorNode Do<TAction>(TAction Start)where TAction:struct,IBehaviorAction=>throw NotRun();
    /// <summary>別のグラフを、ここへ入れる。</summary>
    public static BehaviorNode Graph<TGraph>()where TGraph:struct,IBehaviorGraph=>throw NotRun();
    /// <summary>条件の中で使う。<paramref name="Entity"/> がまだいるか。</summary>
    public static bool Exists(Entity Entity)=>throw NotRun();
}
