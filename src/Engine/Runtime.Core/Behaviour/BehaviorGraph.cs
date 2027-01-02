using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
namespace AIGameEngine.Runtime.Behaviour;
/// <summary>
/// 線でつないだノードで、行動を選ぶ（Behavior Graph）。<c>partial struct</c> に付け、ノードを <see cref="BehaviorNodes"/> で書く。
/// 1 つの宣言が 1 つのノードで、かっこの中の名前が線になる。宣言の中身は実行しない。ソース生成が読み、System のコードにする。
/// <code>
/// using static AIGameEngine.Runtime.Behaviour.BehaviorNodes;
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
public interface IBehaviorGraph{
    /// <summary>始まりのノード。終わったら、次のティックに始めから行う。</summary>
    static abstract BehaviorNode Root{get;}
    /// <summary>ノードの名前。番号の順に並ぶ。ソース生成が書く。</summary>
    static virtual ReadOnlySpan<string>NodeNames=>[];
    /// <summary>保存した続きを今のノードに合わせるための、ノードの種類とつながり。番号の順に並ぶ。ソース生成が書く。</summary>
    public static virtual ReadOnlySpan<BehaviorNodeLink>NodeLinks=>[];
}
/// <summary>ノードの前の名前。名前を替えた後も、前の名前で保存した続きから動く。何度も替えたら、その数だけ付ける。</summary>
[AttributeUsage(AttributeTargets.Property,AllowMultiple=true)]
public sealed class FormerNameAttribute(string Name):Attribute{
    public string Name{get;}=Name;
}
/// <summary>
/// グラフの行動。部品と、それを受け取るゲームの System で作る。行っている間だけ部品が有効になるので、System は行っている物だけで動く。
/// 終わったら <see cref="Result"/> に <see cref="BehaviorResult.Success"/> か <see cref="BehaviorResult.Failure"/> を入れる。次のティックにグラフが先へ進む。
/// </summary>
public interface IBehaviorAction{
    BehaviorResult Result{get;set;}
}
/// <summary>ノードの様子。</summary>
public enum BehaviorResult:byte{
    /// <name ja="実行中" en="Running" es="En ejecución" zh="运行中" ko="실행 중"/>
    Running,
    /// <name ja="成功" en="Success" es="Éxito" zh="成功" ko="성공"/>
    Success,
    /// <name ja="失敗" en="Failure" es="Fallo" zh="失败" ko="실패"/>
    Failure,
}
/// <summary>条件が変わった時に、何をやめるか。</summary>
public enum BehaviorAbort:byte{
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
public enum BehaviorCount:byte{
    All,
    Any,
}
/// <summary>行動が終わる前にやめさせられた知らせ。<c>Update(in BehaviorStopped&lt;Chase> Stopped,…)</c> と書いた System へ、同じティックに 1 回だけ届く。</summary>
/// <param name="Entity">行動をしていた物。</param>
public readonly record struct BehaviorStopped<TAction>(Entity Entity):IEvent where TAction:struct,IBehaviorAction;
/// <summary>保存に入れる、グラフの続き。ノードを変えても、この形は変わらない。同じ続きからは同じ文字列になる。</summary>
public struct BehaviorGraphMemory{
    /// <summary>グラフが動いたティックの数。</summary>
    public long Tick;
    /// <summary>最後に動いたティックの、始まりのノードの様子。</summary>
    public BehaviorResult Result;
    /// <summary>ノードごとの続き。始めのままのノードは書かない。まだ動いていなければ <see langword="null"/>。</summary>
    public string?Nodes;
}
/// <summary>グラフの進み具合。グラフを付けた物へ自動で付く。</summary>
[EcsSnapshotOutsideCells]
public struct BehaviorGraphRuntime<TGraph>:IRuntimeComponent<TGraph> where TGraph:struct,IBehaviorGraph{
    private BehaviorNodeState[]?Nodes;
    private Entity Owner;
    /// <summary>グラフが動いたティックの数。止めている間は進まない。</summary>
    private long Tick;
    private BehaviorResult Last;
    /// <summary>読み直した続きのうち、今のグラフでは続けられないノードの名前。次に動くティックに知らせて、始めからにする。</summary>
    private string?Lost;
    /// <summary>読み直してから、まだ動いていない続き。もう一度保存したら、そのまま書く。</summary>
    private BehaviorGraphMemory?Unread;
    /// <summary>最後に動いたティックの、始まりのノードの様子。</summary>
    [JsonIgnore]public readonly BehaviorResult Result=>this.Last;
    /// <summary><see cref="IBehaviorGraph.NodeNames"/> の番号のノードが、動いている最中か。</summary>
    public readonly bool IsRunning(int Node)=>this.Nodes is {}Now&&(uint)Node<(uint)Now.Length&&Now[Node].Running;
    /// <summary>保存と読み直しに使う続き。ゲームからは使わない。</summary>
    public BehaviorGraphMemory Memory{
        readonly get=>this.Unread??new(){Tick=this.Tick,Result=this.Last,Nodes=BehaviorGraphText.Write(TGraph.NodeNames,TGraph.NodeLinks,this.Nodes)};
        set{
            this.Owner=default;
            this.Nodes=BehaviorGraphText.Read(TGraph.NodeNames,TGraph.NodeLinks,value.Nodes,out this.Lost);
            this.Unread=value;
            this.Tick=this.Lost is null?value.Tick:0;
            this.Last=this.Lost is null?value.Result:BehaviorResult.Running;
        }
    }
    public readonly bool IsLost=>this.Lost is not null;
    /// <summary>続けられないことを 1 回だけ知らせ、始めからにする。</summary>
    public void StartAgain(){
        Console.Error.WriteLine($"CGE-BEHAVIOR {typeof(TGraph).Name}: The saved node '{this.Lost}' is gone, does something else, or is connected elsewhere. The graph starts again.");
        this.Lost=null;
    }
    /// <summary>1 ティックを始める。生成したコードが呼ぶ。</summary>
    public Span<BehaviorNodeState>Begin(Entity Entity,int Count,out long Tick){
        if(this.Nodes is not {}Now||Now.Length!=Count){
            this.Nodes=new BehaviorNodeState[Count];
            this.Tick=0;
        }else if(this.Owner!=Entity){
            // 部品を写して作った物が、元の物の進み具合を書き換えないようにする。
            this.Nodes=[.. Now];
        }
        this.Owner=Entity;
        this.Unread=null;
        Tick=this.Tick++;
        return this.Nodes;
    }
    public void End(BehaviorResult Result){
        this.Last=Result;
        if(BehaviorGraphWatch.IsOn){BehaviorGraphWatch.Report(typeof(TGraph),this.Owner,TGraph.NodeNames,this.Nodes,Result,this.Tick);}
    }
}
// 書くのは生成したコードだけなので、グラフの無いゲームでは、だれも書かない。
#pragma warning disable CS0649
/// <summary>ノード 1 つの進み具合。生成したコードが使う。</summary>
public struct BehaviorNodeState{
    public bool Running;
    /// <summary>最後に調べた時に、条件が合っていたか。</summary>
    public bool Seen;
    public BehaviorResult Result;
    /// <summary>何番目の子か、何回繰り返したか。</summary>
    public int Step;
    /// <summary>待つ、時間切れ、休みが終わるティック。行動では、始めたティック。</summary>
    public long Until;
}
/// <summary>グラフが部品に何をしたか。生成したコードが使う。</summary>
public struct BehaviorSlot{
    /// <summary>このティックの前に、有効だったか。</summary>
    public bool Was;
    public bool Enabled;
    public bool Written;
}
#pragma warning restore CS0649
/// <summary>ノードの種類とつながり。</summary>
/// <param name="Kind">種類。行動は <c>Do 型の名前</c>。</param>
/// <param name="Parent">親の番号。始まりは -1。</param>
/// <param name="Position">親の何番目の子か。</param>
/// <param name="FormerNames">前の名前。</param>
public readonly struct BehaviorNodeLink(string Kind,int Parent,int Position,params string[]FormerNames){
    internal readonly string Kind=Kind;
    internal readonly int Parent=Parent;
    internal readonly int Position=Position;
    internal readonly string[]FormerNames=FormerNames;
}
/// <summary>
/// 保存に書く、ノードごとの続き。<c>名前,様子,結果,数,種類</c> を <c>;</c> で区切る。名前と種類に、この 2 つの記号は入らない。
/// 何番目の子かは書かない。読む時に、動いている子から決める。
/// </summary>
file static class BehaviorGraphText{
    private const char Runs='R';
    private const char Seen='S';
    internal static string?Write(ReadOnlySpan<string>Names,ReadOnlySpan<BehaviorNodeLink>Links,BehaviorNodeState[]?Nodes){
        if(Nodes is null){return null;}
        var Text=new StringBuilder();
        for(var Index=0;Index<Nodes.Length;Index++){
            ref readonly var Node=ref Nodes[Index];
            var Number=NumberOf(Links[Index].Kind,in Node);
            if(!Node.Running&&!Node.Seen&&Node.Result==BehaviorResult.Running&&Number==0){continue;}
            if(Text.Length>0){Text.Append(';');}
            Text.Append(Names[Index]).Append(',');
            if(Node.Running){Text.Append(Runs);}
            if(Node.Seen){Text.Append(Seen);}
            Text.Append(',').Append((int)Node.Result).Append(',').Append(Number.ToString(CultureInfo.InvariantCulture)).Append(',').Append(Links[Index].Kind);
        }
        return Text.ToString();
    }
    /// <summary>続きに要る数だけを返す。終わったノードに残っている古い数は、書かない。</summary>
    private static long NumberOf(string Kind,in BehaviorNodeState Node)=>Kind switch{
        "Repeat" when Node.Running=>Node.Step,
        "Wait" or "Timeout" when Node.Running=>Node.Until,
        "Cooldown" when!Node.Running=>Node.Until,
        _=>0,
    };
    /// <summary>今のノードに合わせる。続けられなければ <see langword="null"/> を返し、<paramref name="Lost"/> に、続けられないノードの名前を入れる。</summary>
    internal static BehaviorNodeState[]?Read(ReadOnlySpan<string>Names,ReadOnlySpan<BehaviorNodeLink>Links,string?Text,out string?Lost){
        Lost=null;
        if(Text is null){return null;}
        var Nodes=new BehaviorNodeState[Names.Length];
        foreach(var Part in Text.Split(';',StringSplitOptions.RemoveEmptyEntries)){
            var Fields=Part.Split(',',5);
            var Index=Find(Names,Links,Fields[0]);
            if(Fields.Length<5||!byte.TryParse(Fields[2],CultureInfo.InvariantCulture,out var Result)||Result>(byte)BehaviorResult.Failure
                ||!long.TryParse(Fields[3],CultureInfo.InvariantCulture,out var Number)){
                Lost=Fields[0];
                return null;
            }
            var Running=Fields[1].Contains(Runs,StringComparison.Ordinal);
            if(Index<0||!string.Equals(Links[Index].Kind,Fields[4],StringComparison.Ordinal)){
                if(!Running){continue;}
                Lost=Fields[0];
                return null;
            }
            // 行動を始めたティックは、必ず過ぎている。
            var IsAction=Fields[4].StartsWith("Do ",StringComparison.Ordinal);
            Nodes[Index]=new(){Running=Running,Seen=Fields[1].Contains(Seen,StringComparison.Ordinal),Result=(BehaviorResult)Result,Step=Fields[4]=="Repeat"?(int)Number:0,Until=IsAction?-1:Number};
        }
        var Children=new int[Nodes.Length];
        for(var Index=0;Index<Nodes.Length;Index++){
            if(!Nodes[Index].Running||Links[Index].Parent<0){continue;}
            var Parent=Links[Index].Parent;
            if(!Nodes[Parent].Running){
                Lost=Names[Index];
                return null;
            }
            Children[Parent]++;
            if(Links[Parent].Kind is "Sequence" or "Selector"){Nodes[Parent].Step=Links[Index].Position;}
        }
        for(var Index=0;Index<Nodes.Length;Index++){
            if(!Nodes[Index].Running){continue;}
            var Fits=Links[Index].Kind switch{
                "Sequence" or "Selector" or "Invert" or "Cooldown" or "Timeout" or "Graph"=>Children[Index]==1,
                "Parallel"=>Children[Index]>0,
                // 1 回終わって、次のティックを待っていることがある。
                "Repeat"=>Children[Index]<=1,
                _=>true,
            };
            if(!Fits){
                Lost=Names[Index];
                return null;
            }
        }
        return Nodes;
    }
    private static int Find(ReadOnlySpan<string>Names,ReadOnlySpan<BehaviorNodeLink>Links,string Name){
        var Index=Names.IndexOf(Name);
        for(var Other=0;Index<0&&Other<Links.Length;Other++){
            if(Links[Other].FormerNames.Contains(Name,StringComparer.Ordinal)){Index=Other;}
        }
        return Index;
    }
}
/// <summary>行動の部品の <c>Result</c> を読み書きする。生成したコードが使う。</summary>
public static class BehaviorActions{
    public static void Start<TAction>(ref TAction Action,ref BehaviorSlot Slot)where TAction:struct,IBehaviorAction{
        Action.Result=BehaviorResult.Running;
        Slot.Enabled=true;
        Slot.Written=true;
    }
    public static BehaviorResult ResultOf<TAction>(ref TAction Action)where TAction:struct,IBehaviorAction=>Action.Result;
}
public static class BehaviorTime{
    private const int Bits=20;
    /// <summary>
    /// 秒をティックの数に直す。0.1 秒のように 2 進数でちょうど書けない秒が 1 ティック延びないように、1/1024 ティックまでの端数は切る。
    /// 負の秒は 0、長すぎる秒は、いつまでも来ないティックになる。
    /// </summary>
    public static long ToTicks(LogicalScalar Seconds,int Rate){
        if(Seconds<=LogicalScalar.Zero){return 0;}
        if(!Seconds.TryToScaledInt64(Bits,out var Scaled)){return long.MaxValue/4;}
        var Ticks=((Int128)Scaled*Rate-(1<<Bits-10)+(1<<Bits)-1)>>Bits;
        return (long)Int128.Clamp(Ticks,0,long.MaxValue/4);
    }
}
/// <summary>グラフのノード。宣言を書くためだけの型で、実行しない。</summary>
public readonly struct BehaviorNode{
    /// <summary>条件が合う時だけ行う。</summary>
    public BehaviorNode When(bool Condition,BehaviorAbort Abort=BehaviorAbort.Both)=>throw BehaviorNodes.NotRun();
}
/// <summary>ノードの書き方。<c>using static</c> で使う。宣言を書くためだけの関数で、実行すると例外になる。</summary>
public static class BehaviorNodes{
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
