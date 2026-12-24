using System.Diagnostics;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Core;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Generated;
using CSharpGameEngine.Runtime.Behaviour;
using CSharpGameEngine.Runtime.Simulation;
using CSharpGameEngine.Runtime.Windows;
using CSharpGameEngine.World;
namespace BehaviorGraphSnapshotProbe;
/// <summary>
/// Behavior Graph で動く物を保存し、別に起動した世界と同じ世界へ読み直す。保存せずに進めた世界と、同じティックに同じノードへ進むことを確かめる。
/// グラフを書き換えた後の版では、書き換える前の版が書いた保存を読む。
/// 引数が無ければ、その版でできる確認を全部行い、合わない数を終了コードにする。組の名前とファイルを渡すと、数だけをそのファイルに書く。
/// </summary>
internal static partial class Probe {
    private const int SameGraphs=8;
    private const int LastSave=30;
    private const int LastTick=60;
    private static readonly string EventHash=new('0',64);
#if GRAPH_CHANGED
    private const bool Changed=true;
#else
    private const bool Changed=false;
#endif
    private static readonly (string Group,string Name,Action Body)[]Cases=[
        ("resume","毎ティックの保存から、続きが同じになる",ResumeEveryTick),
        ("resume","同じ世界で、前の保存へ戻す",ResumeRewound),
        ("resume","読み直した物を、進めずにもう一度保存する",ResumeTwice),
        ("resume","止めているグラフ",ResumePaused),
        ("cell","区画の物は、今の値のまま",KeptCell),
        ("precision","別の精度の世界の保存",Precision),
        ("changed","ノードの名前を替える",static()=>Continues("名前替え",0,LastSave,LastTick)),
        ("changed","呼ぶグラフと、中のノードの名前を替える",static()=>Continues("中の名前替え",0,LastSave,LastTick)),
        ("changed","順番の途中にノードを足す",static()=>Continues("前に足す",1,16,17)),
        ("changed","同時に行うノードを足す",static()=>Continues("同時に足す",0,17,LastTick)),
        ("changed","ノードを並べ替える",static()=>Continues("並べ替え",4,11,12)),
        ("changed","終わったノードを消す",static()=>Continues("済んだ所を消す",4,12,13)),
        ("changed","今いるノードを消す",static()=>Restarts("今の所を消す",Started:"乙",Stopped:null)),
        ("changed","今いるノードの行動を替える",static()=>Restarts("行動替え",Started:"乙",Stopped:"甲")),
        ("changed","今いるノードの種類を替える",static()=>Restarts("種類替え",Started:"甲",Stopped:null)),
        ("changed","今いるノードを、別の親へつなぐ",static()=>Restarts("つなぎ替え",Started:"乙",Stopped:"甲")),
    ];
    private static int Main(string[]Arguments){
        if(Arguments is ["write",var Folder]){
            Write(Folder);
            return 0;
        }
        var Passed=0;
        var Failed=0;
        foreach(var (Group,Name,Body) in Cases){
            if(Arguments.Length>0?Arguments[0]!=Group:Changed!=(Group=="changed")){ continue; }
            try{
                Body();
                Passed++;
                Console.WriteLine($"ok   {Group}：{Name}");
            }catch(Exception Failure){
                Failed++;
                Console.WriteLine($"FAIL {Group}：{Name}：{Failure.Message}");
            }
        }
        if(Arguments.Length<2){ return Failed; }
        File.WriteAllText(Arguments[1],"{\"measures\":{\"passed\":"+Passed+",\"failed\":"+Failed+"}}");
        return 0;
    }
    private static string[]NamesOf<TGraph>()where TGraph:struct,IBehaviorGraph=>[.. TGraph.NodeNames];
    private static string Progress<TGraph>(BehaviorGraphRuntime<TGraph>Runtime,string[]Names)where TGraph:struct,IBehaviorGraph=>
        string.Join(",",Names.Where((_,Index)=>Runtime.IsRunning(Index)))+" "+Runtime.Result;
    /// <summary>全部のグラフを 1 つずつ動かす世界。</summary>
    private static Session All(out Entity[]Entities){
        var Session=new Session();
        Entities=[.. Stands.Select(Stand=>Stand.Make(Session))];
        return Session;
    }
    private static 記録 RecordOf(Session Session,Entity Entity){
        Assert(Session.World.TryGetComponent(Entity,out 記録 Record),"物がない");
        return Record;
    }
    /// <summary>行動の様子。始めた数、動いた数、やめさせられた数と、有効かどうか。</summary>
    private static string Actions(Session Session,Entity Entity){
        var Record=RecordOf(Session,Entity);
        return Part("甲",Record.甲,EcsComponentType.甲)+Part("乙",Record.乙,EcsComponentType.乙)+Part("丙",Record.丙,EcsComponentType.丙);
        string Part(string Name,数え Count,EcsComponentType Component)=>$"{Name}{Count.始め}/{Count.動き}/{Count.やめ}{(Session.World.IsComponentEnabled(Entity,Component)?"!":"")} ";
    }
    private static string Look(Session Session,Entity Entity,int Stand){
        Session.World.TryGetComponent(Entity,out 値 Values);
        return $"{Stands[Stand].Graph}：{Actions(Session,Entity)}{Stands[Stand].Progress(Session,Entity)} 数={Values.数} 時={Values.時}";
    }
    private static string[]LookAll(Session Session,Entity[]Entities)=>[.. Entities.Select((Entity,Index)=>Look(Session,Entity,Index))];
    private static void Same(string[]Expected,string[]Actual,string When){
        for(var Index=0;Index<Expected.Length;Index++){ Assert(Expected[Index]==Actual[Index],$"{When}が「{Expected[Index]}」のはずが「{Actual[Index]}」"); }
    }
    private static Session Fresh(byte[]Saved){
        var Other=new Session();
        for(var Index=0;Index<7;Index++){ Other.Frame(); }
        Other.Restore(Saved);
        return Other;
    }
    private static string StateOf(byte[]Saved){
        Assert(EcsSnapshotArtifactCodec.TryRead(Saved,World.SnapshotSchemaFingerprint,out var Document,out _),"保存を読めない");
        return Document!.StateHash;
    }
    private static string Listen(Action Body){
        var Usual=Console.Error;
        using var Written=new StringWriter();
        Console.SetError(Written);
        try{ Body(); }
        finally{ Console.SetError(Usual); }
        return Written.ToString();
    }
    /// <summary>毎ティック保存しながら進めた世界。保存は、その世界の動きを変えないはず。</summary>
    private static (byte[][]Saves,string[][]Lines)Run(Session Session,Entity[]Entities){
        var Saves=new byte[LastTick+1][];
        var Lines=new string[LastTick+1][];
        for(var Tick=0;Tick<=LastTick;Tick++){
            if(Tick>0){ Session.Frame(); }
            Saves[Tick]=Session.Save();
            Lines[Tick]=LookAll(Session,Entities);
        }
        return (Saves,Lines);
    }
    private static void ResumeEveryTick(){
        using var Session=All(out var Entities);
        var (Saves,Lines)=Run(Session,Entities);
        using(var Plain=All(out var Same1)){
            for(var Tick=0;Tick<=LastTick;Tick++){
                if(Tick>0){ Plain.Frame(); }
                Same(Lines[Tick],LookAll(Plain,Same1),$"保存しない世界の {Tick} ティック目");
            }
        }
        // どのグラフも、行動を始めて、次へ進んでいる。
        for(var Index=0;Index<SameGraphs;Index++){ Assert(Lines.Select(Line=>Line[Index].Split('：')[1].Split(" 数=")[0].Split(' ')[3]).Distinct().Count()>1,Stands[Index].Graph+" が進まない"); }
        var Written=Listen(()=>{
            for(var Start=0;Start<LastTick;Start++){
                using var Other=Fresh(Saves[Start]);
                Same(Lines[Start],LookAll(Other,Entities),$"{Start} ティック目を読み直した直後");
                for(var Tick=Start+1;Tick<=LastTick;Tick++){
                    Other.Frame();
                    Same(Lines[Tick],LookAll(Other,Entities),$"{Start} ティック目から続けた {Tick} ティック目");
                }
            }
        });
        Assert(Written.Length==0,"要らない知らせが出た："+Written);
    }
    private static void ResumeRewound(){
        using var Session=All(out var Entities);
        var (Saves,Lines)=Run(Session,Entities);
        foreach(var Start in (ReadOnlySpan<int>)[40,3,3,17,0,25]){
            Session.Restore(Saves[Start]);
            Same(Lines[Start],LookAll(Session,Entities),$"{Start} ティック目へ戻した直後");
            for(var Tick=Start+1;Tick<=Math.Min(LastTick,Start+30);Tick++){
                Session.Frame();
                Same(Lines[Tick],LookAll(Session,Entities),$"{Start} ティック目へ戻した後の {Tick} ティック目");
            }
        }
    }
    private static void ResumeTwice(){
        using var Session=All(out var Entities);
        var (Saves,Lines)=Run(Session,Entities);
        foreach(var Start in (ReadOnlySpan<int>)[0,5,20]){
            using var Second=Fresh(Saves[Start]);
            var Again=Second.Save();
            Assert(StateOf(Again)==StateOf(Saves[Start]),$"{Start} ティック目を保存し直すと、状態の要約値が変わる");
            using var Third=Fresh(Again);
            for(var Tick=Start+1;Tick<=LastTick;Tick++){
                Third.Frame();
                Same(Lines[Tick],LookAll(Third,Entities),$"2 回目に読み直した {Tick} ティック目");
            }
        }
    }
    private static void ResumePaused(){
        // 止めたまま保存し、読み直してから動かすと、途中から続く。
        using var Session=All(out var Entities);
        var Guard=Entities[0];
        Session.Frames(7);
        Session.World.SetComponentEnabled(Guard,EcsComponentType.見回り,false);
        Session.Frames(5);
        var Before=Stands[0].Progress(Session,Guard);
        Assert(Before.StartsWith("Root,一息 ",StringComparison.Ordinal),"待っていない："+Before);
        using var Other=Fresh(Session.Save());
        Assert(Stands[0].Progress(Other,Guard)==Before,"止めた所を忘れた："+Stands[0].Progress(Other,Guard));
        for(var Index=0;Index<3;Index++){
            Session.Frame();
            Other.Frame();
            Same(LookAll(Session,Entities),LookAll(Other,Entities),"止めている間");
        }
        Session.World.SetComponentEnabled(Guard,EcsComponentType.見回り,true);
        Other.World.SetComponentEnabled(Guard,EcsComponentType.見回り,true);
        for(var Index=0;Index<10;Index++){
            Session.Frame();
            Other.Frame();
            Same(LookAll(Session,Entities),LookAll(Other,Entities),"動かした後");
        }
        Assert(RecordOf(Other,Guard).乙.始め==1,"続きへ進まない");
    }
    private static readonly WorldCellId Cell=new(StableId.New());
    private static readonly PersistentEntityId Ground=new(StableId.New());
    private static void KeptCell(){
        using var Session=All(out var Entities);
        Session.World.AttachToCell(Cell,Ground,Entities[0]);
        Session.Frames(3);
        var Saved=Session.Save();
        Session.Frames(5);
        var Before=Stands[0].Progress(Session,Entities[0]);
        Session.Restore(Saved);
        Assert(Stands[0].Progress(Session,Entities[0])==Before&&Before.StartsWith("Root,一息 ",StringComparison.Ordinal),"区画の物の、今のノードが変わった："+Stands[0].Progress(Session,Entities[0]));
    }
    /// <summary>毎ティックの保存と、行動の様子を書く。ほかの版の確認が読む。</summary>
    private static void Write(string Folder){
        using var Session=All(out var Entities);
        for(var Tick=0;Tick<=LastTick;Tick++){
            if(Tick>0){ Session.Frame(); }
            if(Tick<=LastSave){ File.WriteAllBytes(Path.Combine(Folder,Tick+".save"),Session.Save()); }
            File.WriteAllLines(Path.Combine(Folder,Tick+".txt"),Entities.Select(Entity=>Actions(Session,Entity)));
        }
    }
    private static string?Written;
    /// <summary>ほかの版のプログラムに、保存を書かせる。</summary>
    private static string WrittenBy(string Program){
        Assert(File.Exists(Program),"ほかの版の組み立てがない："+Program);
        var Folder=Directory.CreateTempSubdirectory("graph-probe-").FullName;
        AppDomain.CurrentDomain.ProcessExit+=(_,_)=>Directory.Delete(Folder,true);
        using var Other=Process.Start("dotnet",[Program,"write",Folder]);
        Other.WaitForExit();
        Assert(Other.ExitCode==0,"ほかの版で保存できない");
        return Folder;
    }
    private static string Here=>AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
    private static void Precision(){
        // 既定と 192 ビットの組み立ては、親子のフォルダーに並ぶ。
        const string Wide="fixed-192-96";
        var There=Path.Combine(Here,Wide);
        if(Path.GetFileName(Here)==Wide){ There=Path.GetDirectoryName(Here)!; }
        var Folder=WrittenBy(Path.Combine(There,"BehaviorGraphSnapshotProbe.dll"));
        for(var Index=0;Index<Stands.Length;Index++){ Follow(Folder,Index,5,LastSave,LastTick,Step:6); }
    }
    /// <summary>書き換える前の版が書いた保存。組み立ては、フォルダーの changed だけが違う。</summary>
    private static string Older=>Written??=WrittenBy(Path.Combine(Here.Replace(Path.DirectorySeparatorChar+"changed"+Path.DirectorySeparatorChar,Path.DirectorySeparatorChar.ToString(),StringComparison.Ordinal),"BehaviorGraphSnapshotProbe.dll"));
    private static int StandOf(string Graph)=>Array.FindIndex(Stands,Stand=>Stand.Graph==Graph);
    private static Entity EntityOf(int Stand){
        // 作る順番が同じなので、どの版でも同じ番号になる。
        using var Session=All(out var Entities);
        return Entities[Stand];
    }
    private static void Follow(string Folder,int Stand,int From,int To,int Until,int Step=1){
        var Entity=EntityOf(Stand);
        for(var Start=From;Start<=To;Start+=Step){
            using var Session=Fresh(File.ReadAllBytes(Path.Combine(Folder,Start+".save")));
            for(var Tick=Start;Tick<=Until;Tick++){
                if(Tick>Start){ Session.Frame(); }
                var Expected=File.ReadAllLines(Path.Combine(Folder,Tick+".txt"))[Stand];
                Assert(Actions(Session,Entity)==Expected,$"{Stands[Stand].Graph}：{Start} ティック目から続けた {Tick} ティック目が「{Expected}」のはずが「{Actions(Session,Entity)}」");
            }
        }
    }
    /// <summary>書き換えた後の版で読み直しても、書き換える前の版と同じ行動が続く。</summary>
    private static void Continues(string Graph,int From,int To,int Until){
        var Stand=StandOf(Graph);
        var Written=Listen(()=>Follow(Older,Stand,From,To,Until));
        Assert(!Written.Contains(Graph,StringComparison.Ordinal),"要らない知らせが出た："+Written);
        if(Graph=="前に足す"){
            // 足したノードを通る前の保存なら、通る。通った後の保存なら、戻って通ることはない。
            foreach(var (Start,Count) in (ReadOnlySpan<(int,int)>)[(3,100),(8,0)]){
                using var Session=Fresh(File.ReadAllBytes(Path.Combine(Older,Start+".save")));
                Session.Frames(17-Start);
                Session.World.TryGetComponent(EntityOf(Stand),out 値 Values);
                Assert(Values.数==Count,$"足したノードを通った回数が違う：{Values.数}");
            }
        }
    }
    /// <summary>続けられないので、1 回だけ知らせて、始めから動く。</summary>
    private static void Restarts(string Graph,string Started,string?Stopped){
        var Stand=StandOf(Graph);
        var Entity=EntityOf(Stand);
        var Saved=File.ReadAllBytes(Path.Combine(Older,"10.save"));
        for(var Time=0;Time<2;Time++){
            var Written=Listen(()=>{
                using var Session=Fresh(Saved);
                Assert(Stands[Stand].Progress(Session,Entity).StartsWith(' '),"続けられないのに、動いているノードがある："+Stands[Stand].Progress(Session,Entity));
                var Before=RecordOf(Session,Entity);
                // 1 ティックも進めずに保存し直しても、同じになる。
                Saved=Session.Save();
                Session.Frame();
                var After=RecordOf(Session,Entity);
                Check("甲",EcsComponentType.甲,Before.甲,After.甲);
                Check("乙",EcsComponentType.乙,Before.乙,After.乙);
                Check("丙",EcsComponentType.丙,Before.丙,After.丙);
                Session.Frames(10);
                var Later=RecordOf(Session,Entity);
                Assert(Later.甲.始め+Later.乙.始め+Later.丙.始め==After.甲.始め+After.乙.始め+After.丙.始め&&Later.甲.やめ==After.甲.やめ,"始めた後に、もう一度やり直した");
                void Check(string Name,EcsComponentType Component,数え Old,数え New){
                    Assert(New.始め-Old.始め==(Name==Started?1:0),$"{Name} を始めた数が違う：{New.始め-Old.始め}");
                    Assert(New.動き-Old.動き==(Name==Started?1:0),$"{Name} の動いた数が違う：{New.動き-Old.動き}");
                    Assert(New.やめ-Old.やめ==(Name==Stopped?1:0),$"{Name} をやめた知らせの数が違う：{New.やめ-Old.やめ}");
                    Assert(Session.World.IsComponentEnabled(Entity,Component)==(Name==Started),$"{Name} の有効が違う");
                }
            });
            string[]Mine=[.. Written.Split('\n').Where(Line=>Line.StartsWith("CGE-BEHAVIOR",StringComparison.Ordinal)&&Line.Contains(Graph+":",StringComparison.Ordinal))];
            Assert(Mine is [var Line]&&Line.Contains("'あ'",StringComparison.Ordinal),$"知らせが 1 回でないか、ノードの名前が無い：{Written}");
        }
    }
    private static void Assert(bool Condition,string Message){ if(!Condition){ throw new InvalidOperationException(Message); } }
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
        internal byte[]Save()=>this.World.CaptureSnapshot(1,EventHash);
        internal void Restore(byte[]Saved){
            var Result=this.World.RestoreSnapshot(Saved);
            Assert(Result.Succeeded,Result.Error.ToString());
        }
        internal void Frames(int Count){
            for(var Index=0;Index<Count;Index++){ this.Frame(); }
        }
        /// <summary>1 ティックの長さのフレームを 1 つ進める。</summary>
        internal void Frame()=>GeneratedGameLoop.RunFrame(ref this.State,ref this.Systems,ref this.Ticks,1000L,1000L*this.State.FixedTickRate,this.Host);
        public void Dispose(){
            GeneratedGameLoop.Shutdown(ref this.State,ref this.Systems,this.Host);
            this.Host.Dispose();
        }
    }
}
