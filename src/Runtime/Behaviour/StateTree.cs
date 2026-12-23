using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
namespace CSharpGameEngine.Runtime.Behaviour;
/// <summary>
/// 木の形の状態で、行動を選ぶ（状態木）。状態と移る条件は JSON のファイル（<c>Assets/…</c>）に書く。
/// ゲームの System は <see cref="StateTreeRuntime.Set"/> で値を渡し、<see cref="StateTreeRuntime.Current"/> の状態に合わせて動く。
/// <code>
/// {"states":[
///   {"name":"平時","children":[
///     {"name":"見回る","to":[{"state":"休む","after":6}]},
///     {"name":"休む","to":[{"state":"見回る","after":2}]}]},
///   {"name":"追う","enter":["距離 &lt; 5"],"to":[{"state":"平時","when":["距離 > 8"]}]}]}
/// </code>
/// 入るときは上から順に、<c>enter</c> の条件が全部そろう最初の子を選ぶ。移る先（<c>to</c>）は、いちばん下の状態から親へ順に調べる。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Gameplay,40)]
public struct StateTree() {
    public string Asset="";
    public bool Running=true;
}
public struct StateTreeRuntime:IRuntimeComponent<StateTree> {
    internal StateTreeAsset?Tree;
    internal string?Loaded;
    internal Dictionary<string,LogicalScalar>?Values;
    internal int State;
    /// <summary>今の状態に入ってからの時間（秒）。</summary>
    public LogicalScalar Seconds;
    /// <summary>このティックで状態が変わったか。</summary>
    public bool Entered;
    /// <summary>今の状態の仕事が終わったと System が知らせたか。<c>{"state":"次","done":true}</c> の移り先が使う。</summary>
    public bool Done;
    public string?Error;
    /// <summary>いちばん下の状態の名前。まだ無ければ空。</summary>
    public readonly string Current=>this.Tree?.NameOf(this.State)??string.Empty;
    /// <summary>今の状態か、その親のどれかが <paramref name="Name"/> か。</summary>
    public readonly bool IsIn(string Name)=>this.Tree?.IsIn(this.State,Name)??false;
    /// <summary>条件が読む値を渡す。</summary>
    public void Set(string Key,LogicalScalar Value)=>(this.Values??=[])[Key]=Value;
    public void Set(string Key,bool Value)=>this.Set(Key,Value?LogicalScalar.One:LogicalScalar.Zero);
}
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct StateTreeStep:ISystem {
    public void Update(in StateTree Tree,ref StateTreeRuntime Runtime,in State State){
        Runtime.Entered=false;
        if(!string.Equals(Runtime.Loaded,Tree.Asset,StringComparison.Ordinal)){
            Runtime.Loaded=Tree.Asset;
            Runtime.Tree=null;
            Runtime.Error=null;
            Runtime.State=StateTreeAsset.None;
            try{ Runtime.Tree=StateTreeAsset.Parse(File.ReadAllText(ContentRoot.Resolve(Tree.Asset))); }
            catch(Exception Failure) when(Failure is InvalidDataException or IOException or ArgumentException or UnauthorizedAccessException){
                Runtime.Error=Failure.Message;
                Console.Error.WriteLine($"CGE-STATETREE {Tree.Asset}: {Failure.Message}");
            }
        }
        if(!Tree.Running||Runtime.Tree is not { } Asset){ return; }
        var Values=Runtime.Values??=[];
        Runtime.Seconds+=LogicalScalar.One/LogicalScalar.FromInt64(State.FixedTickRate);
        int Found;bool Changed;
        if(Runtime.State==StateTreeAsset.None){ Found=Asset.Start(Values);Changed=Found!=StateTreeAsset.None; }
        else{ Found=Asset.Next(Runtime.State,Runtime.Seconds,Runtime.Done,Values,out Changed); }
        if(!Changed){ return; }
        Runtime.State=Found;
        Runtime.Seconds=LogicalScalar.Zero;
        Runtime.Done=false;
        Runtime.Entered=true;
    }
}
