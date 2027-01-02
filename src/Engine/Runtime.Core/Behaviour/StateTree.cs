using System.Text;
using System.Text.Json.Serialization;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
namespace AIGameEngine.Runtime.Behaviour;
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
/// <name ja="状態木" en="State tree" es="Árbol de estados" zh="状态树" ko="스테이트 트리"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,40)]
public struct StateTree(){
    /// <name ja="アセット" en="Asset" es="Asset" zh="资产" ko="애셋"/>
    public string Asset="";
    /// <name ja="実行中" en="Running" es="En ejecución" zh="运行中" ko="실행 중"/>
    public bool Running=true;
}
/// <summary>保存に入れる、状態木の続き。書き方を決めてあるので、同じ続きからは同じ文字列になる。並びは <c>;</c> で区切り、中の <c>;</c> と <c>\</c> の前には <c>\</c> を置く。</summary>
public struct StateTreeMemory{
    /// <summary>読み込んだファイル。まだ読んでいなければ <see langword="null"/>。</summary>
    public string?Asset;
    /// <summary>根から今の状態までの名前。</summary>
    public string?State;
    /// <summary>渡された値。名前と値を、名前の順に並べる。</summary>
    public string?Values;
}
[EcsSnapshotOutsideCells]
public struct StateTreeRuntime:IRuntimeComponent<StateTree>{
    internal StateTreeAsset?Tree;
    internal string?Loaded;
    internal Dictionary<string,LogicalScalar>?Values;
    internal int State;
    /// <summary>読み直してから、まだファイルと合わせていない続き。</summary>
    private StateTreeMemory Saved;
    /// <summary>今の状態に入ってからの時間（秒）。</summary>
    public LogicalScalar Seconds;
    /// <summary>このティックで状態が変わったか。</summary>
    public bool Entered;
    /// <summary>今の状態の仕事が終わったと System が知らせたか。<c>{"state":"次","done":true}</c> の移り先が使う。</summary>
    public bool Done;
    public string?Error;
    /// <summary>いちばん下の状態の名前。まだ無ければ空。</summary>
    [JsonIgnore]public readonly string Current=>this.Tree?.NameOf(this.State)??(StateTreeText.Split(this.Saved.State) is [..,var Name]?Name:string.Empty);
    /// <summary>保存と読み直しに使う続き。ゲームからは使わない。木のファイルは、次のティックに読む。</summary>
    public StateTreeMemory Memory{
        readonly get=>new(){
            Asset=this.Saved.Asset??this.Loaded,
            State=this.Saved.State??StateTreeText.Join(this.Tree?.PathOf(this.State)??[]),
            Values=this.Saved.Values??StateTreeText.Join((this.Values??[]).OrderBy(static Pair=>Pair.Key,StringComparer.Ordinal).SelectMany(static Pair=>(string[])[Pair.Key,Pair.Value.ToStringInvariant()])),
        };
        set{
            this.Saved=value;
            this.Tree=null;
            this.Loaded=null;
            this.Values=null;
        }
    }
    /// <summary>今の状態か、その親のどれかが <paramref name="Name"/> か。</summary>
    public readonly bool IsIn(string Name)=>this.Tree?.IsIn(this.State,Name)??StateTreeText.Split(this.Saved.State).Contains(Name);
    /// <summary>条件が読む値を渡す。</summary>
    public void Set(string Key,LogicalScalar Value)=>this.TakeValues()[Key]=Value;
    public void Set(string Key,bool Value)=>this.Set(Key,Value?LogicalScalar.One:LogicalScalar.Zero);
    /// <summary>条件が読む値。読み直した値は、ここで初めて数にする。</summary>
    internal Dictionary<string,LogicalScalar>TakeValues(){
        if(this.Saved.Values is {}Text){
            this.Saved.Values=null;
            this.Values=[];
            var Parts=StateTreeText.Split(Text);
            for(var Index=0;Index+1<Parts.Count;Index+=2){
                if(LogicalScalar.TryParseInvariant(Parts[Index+1],out var Value)){this.Values[Parts[Index]]=Value;}
            }
        }
        return this.Values??=[];
    }
    /// <summary>ファイルを読む前に、同じファイルの続きを取り出す。続きが無ければ <see langword="null"/>。</summary>
    internal string?TakeState(string Asset){
        string?State=null;
        if(string.Equals(this.Saved.Asset,Asset,StringComparison.Ordinal)&&StateTreeText.Split(this.Saved.State) is [..,var Name]){State=Name;}
        this.Saved.Asset=null;
        this.Saved.State=null;
        return State;
    }
}
file static class StateTreeText{
    internal static string Join(IEnumerable<string>Parts)=>string.Join(';',Parts.Select(static Part=>Part.Replace("\\","\\\\",StringComparison.Ordinal).Replace(";","\\;",StringComparison.Ordinal)));
    internal static List<string>Split(string?Text){
        List<string>Parts=[];
        if(string.IsNullOrEmpty(Text)){return Parts;}
        var Part=new StringBuilder();
        for(var Index=0;Index<Text.Length;Index++){
            if(Text[Index]==';'){
                Parts.Add(Part.ToString());
                Part.Clear();
                continue;
            }
            if(Text[Index]=='\\'&&Index+1<Text.Length){Index++;}
            Part.Append(Text[Index]);
        }
        Parts.Add(Part.ToString());
        return Parts;
    }
}
[SystemPhase(SystemPhase.FixedSimulation)]
public struct StateTreeStep:ISystem{
    public void Update(in StateTree Tree,ref StateTreeRuntime Runtime,in State State){
        Runtime.Entered=false;
        if(!string.Equals(Runtime.Loaded,Tree.Asset,StringComparison.Ordinal)){
            var Kept=Runtime.TakeState(Tree.Asset);
            Runtime.Loaded=Tree.Asset;
            Runtime.Tree=null;
            Runtime.Error=null;
            Runtime.State=StateTreeAsset.None;
            try{Runtime.Tree=StateTreeAsset.Parse(File.ReadAllText(ContentRoot.Resolve(Tree.Asset)));}
            catch(Exception Failure) when(Failure is InvalidDataException or IOException or ArgumentException or UnauthorizedAccessException){
                Runtime.Error=Failure.Message;
                Console.Error.WriteLine($"CGE-STATETREE {Tree.Asset}: {Failure.Message}");
            }
            if(Kept is not null&&Runtime.Tree is {}Read){
                Runtime.State=Read.LeafOf(Kept);
                if(Runtime.State==StateTreeAsset.None){
                    // 保存した後にファイルが変わり、続きの状態が無い。始めから選び直す。
                    Runtime.Seconds=LogicalScalar.Zero;
                    Runtime.Done=false;
                    Console.Error.WriteLine($"CGE-STATETREE {Tree.Asset}: The saved state '{Kept}' is no longer a state to stay in. The tree starts again.");
                }
            }
        }
        if(!Tree.Running||Runtime.Tree is not {} Asset){return;}
        var Values=Runtime.TakeValues();
        Runtime.Seconds+=LogicalScalar.One/LogicalScalar.FromInt64(State.FixedTickRate);
        int Found;bool Changed;
        if(Runtime.State==StateTreeAsset.None){Found=Asset.Start(Values);Changed=Found!=StateTreeAsset.None;}
        else{Found=Asset.Next(Runtime.State,Runtime.Seconds,Runtime.Done,Values,out Changed);}
        if(!Changed){return;}
        Runtime.State=Found;
        Runtime.Seconds=LogicalScalar.Zero;
        Runtime.Done=false;
        Runtime.Entered=true;
    }
}
