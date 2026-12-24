using System.Text.Json;
using CSharpGameEngine.Entities;
namespace CSharpGameEngine.Runtime.Behaviour;
/// <summary>
/// 動いているノードを、編集画面のためにファイルへ書く。環境変数 <c>CGE_BEHAVIOR_WATCH</c> にファイルの場所がある時だけ働く。
/// 見るだけで、グラフの動きは変えない。
/// </summary>
internal static class BehaviorGraphWatch {
    private const int Version=1;
    private const int IntervalMilliseconds=100;
    /// <summary>画面に出す物の数。これより多い物は書かない。</summary>
    private const int Limit=256;
    /// <summary>ほかの物が動いているのに、これだけ動いていない物は、消えたとみなす。</summary>
    private const long GoneMilliseconds=1000;
    private sealed class Entry(string Graph,string[]Names) {
        internal readonly string Graph=Graph;
        internal readonly string[]Names=Names;
        internal readonly bool[]Running=new bool[Names.Length];
        internal BehaviorResult Result;
        internal long Tick;
        internal long At;
    }
    private static readonly Dictionary<(Type Graph,Entity Entity),Entry>Entries=[];
    private static readonly string?Target=Environment.GetEnvironmentVariable("CGE_BEHAVIOR_WATCH") is { Length:>0 }Found?Found:null;
    private static readonly Timer?Writer=Start();
    private static bool Changed;
    internal static bool IsOn=>Target is not null;
    private static Timer?Start(){
        if(Target is null){ return null; }
        AppDomain.CurrentDomain.ProcessExit+=static(_,_)=>Write();
        return new Timer(static _=>Write(),null,IntervalMilliseconds,IntervalMilliseconds);
    }
    internal static void Report(Type Graph,Entity Entity,ReadOnlySpan<string>Names,ReadOnlySpan<BehaviorNodeState>Nodes,BehaviorResult Result,long Tick){
        lock(Entries){
            if(!Entries.TryGetValue((Graph,Entity),out var Entry)){
                if(Entries.Count>=Limit){ return; }
                Entries.Add((Graph,Entity),Entry=new(Graph.FullName??Graph.Name,Names.ToArray()));
            }
            for(var Index=0;Index<Entry.Running.Length;Index++){ Entry.Running[Index]=Nodes[Index].Running; }
            Entry.Result=Result;
            Entry.Tick=Tick;
            Entry.At=Environment.TickCount64;
            Changed=true;
        }
    }
    private static void Write(){
        using MemoryStream Text=new();
        lock(Entries){
            if(!Changed){ return; }
            var Newest=Entries.Values.Max(static Entry=>Entry.At);
            foreach(var Key in Entries.Where(Item=>Newest-Item.Value.At>GoneMilliseconds).Select(static Item=>Item.Key).ToArray()){ Entries.Remove(Key); }
            using Utf8JsonWriter To=new(Text);
            To.WriteStartObject();
            To.WriteNumber("version",Version);
            To.WriteStartArray("graphs");
            foreach(var (Key,Entry) in Entries.OrderBy(static Item=>Item.Value.Graph,StringComparer.Ordinal).ThenBy(static Item=>Item.Key.Entity.Index).ThenBy(static Item=>Item.Key.Entity.Generation)){
                To.WriteStartObject();
                To.WriteString("graph",Entry.Graph);
                To.WriteString("entity",$"{Key.Entity.Index}:{Key.Entity.Generation}");
                To.WriteNumber("tick",Entry.Tick);
                To.WriteString("result",Entry.Result switch{ BehaviorResult.Success=>"Success",BehaviorResult.Failure=>"Failure",_=>"Running" });
                To.WriteStartArray("running");
                for(var Index=0;Index<Entry.Names.Length;Index++){
                    if(Entry.Running[Index]){ To.WriteStringValue(Entry.Names[Index]); }
                }
                To.WriteEndArray();
                To.WriteEndObject();
            }
            To.WriteEndArray();
            To.WriteEndObject();
            To.Flush();
            Changed=false;
        }
        try{
            // 読む側が、書きかけを読まないようにする。
            var Temporary=Target+".new";
            File.WriteAllBytes(Temporary,Text.ToArray());
            File.Move(Temporary,Target!,overwrite:true);
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){
            // 読んでいる最中は置き換えられないことがある。次の回に書く。
            lock(Entries){ Changed=true; }
        }
    }
}
