using System.Diagnostics;
using AIGameEngine.Authoring;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Generated;
using CSharpGameEngine.Runtime.Behaviour;
using CSharpGameEngine.Runtime.Simulation;
using CSharpGameEngine.Runtime.Windows;
namespace BehaviorGraphWatchProbe;
/// <summary>
/// 自分をもう 1 つ起動し、動いているノードをファイルへ書かせる。書いた物が部品の様子と同じことと、書かせても動きが変わらないことを確かめる。
/// </summary>
internal static class Probe {
    private const string ChildArgument="--child";
    /// <summary>親は UTF-8 で読む。Console.Write は PC の文字コードで書くので、日本語が化ける。</summary>
    private static void Tell(Stream To,string Text){
        using(To){To.Write(System.Text.Encoding.UTF8.GetBytes(Text));}
    }
    private static int Main(string[]Arguments){
        if(Arguments is [ChildArgument]){
            try{
                Tell(Console.OpenStandardOutput(),Watched());
                return 0;
            }catch(Exception Failure){
                Tell(Console.OpenStandardError(),Failure.Message);
                return 1;
            }
        }
        var Passed=0;
        var Failed=0;
        var File_=Path.Combine(Path.GetTempPath(),"behavior-watch-"+Guid.NewGuid().ToString("N")+".json");
        try{
            var (Code,Trace,Error)=Child(File_);
            Case("動いているノードが、部品の様子と同じ",()=>Assert(Code==0,Error));
            Case("書かせても、動きは変わらない",()=>{
                using var Session=new Session();
                var Own=Steps(Session,out _);
                Assert(Own.Length>100&&Own==Trace,"動きが変わった");
            });
            Case("最後の様子が、終わった後も残る",()=>{
                var Last=BehaviorGraphWatchFile.Read(File_);
                Assert(Last.Count==1&&Last[0].Graph=="BehaviorGraphWatchProbe.仕事",string.Join(" / ",Last));
            });
            Case("頼まなければ書かない",()=>{
                File.Delete(File_);
                using var Session=new Session();
                Steps(Session,out _);
                Thread.Sleep(300);
                Assert(!BehaviorGraphWatch.IsOn&&!File.Exists(File_)&&Child(null).Code==1,"頼んでいないのに書いた");
            });
        }finally{
            File.Delete(File_);
        }
        if(Arguments.Length<1){ return Failed; }
        File.WriteAllText(Arguments[^1],"{\"measures\":{\"passed\":"+Passed+",\"failed\":"+Failed+"}}");
        return 0;
        void Case(string Name,Action Body){
            try{
                Body();
                Passed++;
                Console.WriteLine("ok   "+Name);
            }catch(Exception Failure){
                Failed++;
                Console.WriteLine($"FAIL {Name}：{Failure.Message}");
            }
        }
    }
    private static (int Code,string Trace,string Error)Child(string?Target){
        ProcessStartInfo Info=new(Environment.ProcessPath!){ RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=System.Text.Encoding.UTF8,StandardErrorEncoding=System.Text.Encoding.UTF8 };
        if(Path.GetFileNameWithoutExtension(Info.FileName).Equals("dotnet",StringComparison.OrdinalIgnoreCase)){ Info.ArgumentList.Add(typeof(Probe).Assembly.Location); }
        Info.ArgumentList.Add(ChildArgument);
        Info.Environment.Remove(BehaviorGraphWatchFile.Variable);
        if(Target is not null){ Info.Environment[BehaviorGraphWatchFile.Variable]=Target; }
        using var Process_=Process.Start(Info)!;
        var Error=Process_.StandardError.ReadToEndAsync();
        var Trace=Process_.StandardOutput.ReadToEnd();
        Process_.WaitForExit();
        return (Process_.ExitCode,Trace,Error.Result);
    }
    /// <summary>ファイルを見ながら動かす。</summary>
    private static string Watched(){
        var Target=Environment.GetEnvironmentVariable(BehaviorGraphWatchFile.Variable)??throw new InvalidOperationException("書く場所がない");
        using var Session=new Session();
        var Trace=Steps(Session,out var People,(Tick,Entities)=>{
            // 決めたティックで止めて、ファイルが追い付くのを待つ。
            if(Tick is not (2 or 6 or 14 or 21 or 33)){ return; }
            var Expected=string.Join("\n",Entities.Select(Entity=>Session.Look(Entity)));
            Until(()=>string.Join("\n",BehaviorGraphWatchFile.Read(Target).Where(static Item=>Item.Graph.EndsWith("仕事",StringComparison.Ordinal)).Select(Describe))==Expected,()=>$"{Tick} ティック目が「{Expected}」のはずが「{string.Join("\n",BehaviorGraphWatchFile.Read(Target).Select(Describe))}」");
        });
        var Broken=Session.World.Create(new 失敗(),new BehaviorGraphRuntime<失敗>());
        Session.Frame();
        Until(()=>BehaviorGraphWatchFile.Read(Target).Any(static Item=>Item.Graph=="BehaviorGraphWatchProbe.失敗"&&Item is { Result:"Failure",Tick:1,Running.Count:0 }),()=>"失敗したグラフが出ない");
        // 消えた物は、ほかの物が動いているうちに消える。
        Session.World.Destroy(Broken);
        Session.World.Destroy(People[1]);
        Until(()=>{
            Session.Frame();
            return BehaviorGraphWatchFile.Read(Target).Count==1;
        },()=>"消えた物が残る");
        return Trace;
    }
    private static string Describe(BehaviorWatched Item)=>$"{Item.Entity} {Item.Tick} {Item.Result} {string.Join(",",Item.Running)}";
    /// <summary>2 人を 40 ティック動かし、毎ティックの様子を返す。</summary>
    private static string Steps(Session Session,out Entity[]People,Action<int,Entity[]>?After=null){
        People=[Session.World.Create(new 仕事(),new BehaviorGraphRuntime<仕事>(),new 覚え(),new 働く()),Session.World.Create(new 仕事(),new BehaviorGraphRuntime<仕事>(),new 覚え{ 急ぐ=true },new 働く())];
        var Trace=new System.Text.StringBuilder();
        for(var Tick=1;Tick<=40;Tick++){
            if(Tick==20){ Session.World.TrySetComponent(People[1],new 覚え()); }
            Session.Frame();
            foreach(var Entity in People){ Trace.Append(Session.Look(Entity)).Append('\n'); }
            After?.Invoke(Tick,People);
        }
        return Trace.ToString();
    }
    private static void Until(Func<bool>Condition,Func<string>Message){
        for(var Clock=Stopwatch.StartNew();Clock.Elapsed<TimeSpan.FromSeconds(5);Thread.Sleep(20)){
            if(Condition()){ return; }
        }
        throw new InvalidDataException(Message());
    }
    private static void Assert(bool Condition,string Message){
        if(!Condition){ throw new InvalidDataException(Message); }
    }
    private sealed class Session:IDisposable {
        private readonly EngineHost Host=new();
        private State State;
        private GeneratedSystemSet Systems;
        private FixedTickScheduler Ticks;
        internal Session(){
            this.State=this.Host.CreateState();
            this.Ticks=this.Host.FixedTicks;
            this.State.Enabled=true;
            this.State.ExecutionMode=EngineExecutionMode.Runtime;
        }
        internal ref World World=>ref this.Host.World;
        internal void Frame()=>GeneratedGameLoop.RunFrame(ref this.State,ref this.Systems,ref this.Ticks,1000L,1000L*this.State.FixedTickRate,this.Host);
        private static string[]NamesOf<TGraph>()where TGraph:struct,IBehaviorGraph=>TGraph.NodeNames.ToArray();
        /// <summary>部品から直接読んだ様子。</summary>
        internal string Look(Entity Entity){
            Assert(this.World.TryGetComponent(Entity,out BehaviorGraphRuntime<仕事> Runtime),"物がない");
            var Names=NamesOf<仕事>();
            return $"{Entity.Index}:{Entity.Generation} {Runtime.Memory.Tick} {Runtime.Result} {string.Join(",",Names.Where((_,Index)=>Runtime.IsRunning(Index)))}";
        }
        public void Dispose(){
            GeneratedGameLoop.Shutdown(ref this.State,ref this.Systems,this.Host);
            this.Host.Dispose();
        }
    }
}
