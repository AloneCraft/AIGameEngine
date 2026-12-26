using System.Diagnostics;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Core;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Generated;
using CSharpGameEngine.Runtime.Behaviour;
using CSharpGameEngine.Runtime.Simulation;
using CSharpGameEngine.Runtime.Windows;
using CSharpGameEngine.World;
namespace StateTreeProbe;
/// <summary>確認で作る物の部品の組を教える。</summary>
[SystemPhase(SystemPhase.FrameInput)]
internal struct Kinds:ISystem {
    public void Spawn(ref Transform Transform,ref StateTree Tree,ref StateTreeRuntime Runtime){}
}
/// <summary>
/// StateTree を使う物を保存し、別に起動した世界と同じ世界へ読み直す。今の状態の続きから動き、保存せずに進めた世界と同じティックに同じ状態へ移ることを確かめる。
/// 引数が無ければ全部を行い、合わない数を終了コードにする。組の名前とファイルを渡すと、数だけをそのファイルに書く。
/// </summary>
internal static class Probe {
    private static readonly string EventHash=new('0',64);
    private const string Guard="""
        {"states":[
          {"name":"追う","enter":["距離 < 5"],"children":[
            {"name":"走る","to":[{"state":"息をつく","done":true}]},
            {"name":"息をつく"}],"to":[{"state":"平時","when":["距離 > 8"]}]},
          {"name":"平時","children":[
            {"name":"見回る","to":[{"state":"座る","after":1}]},
            {"name":"座る","to":[{"state":"見回る","after":0.5}]}],"to":[{"state":"追う","when":["距離 < 5"]}]}]}
        """;
    private static readonly (string Group,string Name,Action<Session> Body)[]Cases=[
        ("resume","別の世界で、続きから動く",ResumeFresh),
        ("resume","同じ世界で、前の状態へ戻る",ResumeRewound),
        ("resume","渡した値を覚えている",ResumeValues),
        ("resume","仕事が終わった知らせを覚えている",ResumeDone),
        ("resume","状態に入ったティックの保存",ResumeEntered),
        ("resume","止めている物と、まだ動かしていない物",ResumePaused),
        ("resume","選べる状態がまだ無い物",ResumeNone),
        ("resume","記号の入った名前",ResumeSymbols),
        ("resume","使うファイルを替えた直後の保存",ResumeSwapped),
        ("changed","保存した状態が無くなったファイル",ChangedLost),
        ("changed","保存した状態に子ができたファイル",ChangedGroup),
        ("changed","状態の順番が変わったファイル",ChangedOrder),
        ("changed","読めなくなったファイル",ChangedBroken),
        ("precision","別の精度の世界の保存",Precision),
        ("kept","区画の物は、今の値のまま",KeptCell),
        ("kept","保存しない世界の動き",KeptPlain),
        ("kept","値を渡すだけでは、メモリを確保しない",KeptMemory),
    ];
    private static int Main(string[]Arguments){
        var Folder=Directory.CreateTempSubdirectory("statetree-probe-").FullName;
        ContentRoot.Use(Folder);
        try{ return Run(Arguments); }
        finally{ Directory.Delete(Folder,true); }
    }
    private static int Run(string[]Arguments){
        if(Arguments is ["write",var Target]){
            using var Session=new Session();
            Session.Write("Guard.json",Guard);
            WriteThirds(Session,out _);
            File.WriteAllBytes(Target,Session.Save());
            return 0;
        }
        var Passed=0;
        var Failed=0;
        foreach(var (Group,Name,Body) in Cases){
            if(Arguments.Length>0&&Arguments[0]!=Group){ continue; }
            using var Session=new Session();
            Session.Write("Guard.json",Guard);
            try{
                Body(Session);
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
    private static Entity Stand(Session Session,string Asset="Guard.json"){
        var Entity=Session.World.Create(new Transform(),new StateTree { Asset=Asset },new StateTreeRuntime());
        Set(Session,Entity,"距離",LogicalScalar.FromInt64(10));
        return Entity;
    }
    private static StateTreeRuntime Read(Session Session,Entity Entity){
        Assert(Session.World.TryGetComponent(Entity,out StateTreeRuntime Runtime),"物がない");
        return Runtime;
    }
    private static void Set(Session Session,Entity Entity,string Key,LogicalScalar Value){
        var Runtime=Read(Session,Entity);
        Runtime.Set(Key,Value);
        Session.World.TrySetComponent(Entity,in Runtime);
    }
    private static void Finish(Session Session,Entity Entity){
        var Runtime=Read(Session,Entity);
        Runtime.Done=true;
        Session.World.TrySetComponent(Entity,in Runtime);
    }
    /// <summary>ゲームから見える全部。</summary>
    private static string Look(Session Session,Entity Entity){
        var Runtime=Read(Session,Entity);
        return $"{Runtime.Current} {(Runtime.IsIn("追う")?"追":"")}{(Runtime.IsIn("平時")?"平":"")} {Runtime.Seconds.ToStringInvariant()} 入った={Runtime.Entered} 終わった={Runtime.Done} {Runtime.Error}";
    }
    private static string[]Trace(Session Session,Entity Entity,int Frames){
        var Result=new string[Frames+1];
        Result[0]=Look(Session,Entity);
        for(var Index=1;Index<=Frames;Index++){
            Session.Frame();
            Result[Index]=Look(Session,Entity);
        }
        return Result;
    }
    private static void Same(string[]Expected,string[]Actual){
        for(var Index=0;Index<Expected.Length;Index++){ Assert(Expected[Index]==Actual[Index],$"{Index} ティック後が「{Expected[Index]}」のはずが「{Actual[Index]}」"); }
    }
    private static Session Fresh(byte[]Saved){
        var Other=new Session();
        for(var Index=0;Index<7;Index++){ Other.Frame(); }
        Other.Restore(Saved);
        return Other;
    }
    /// <summary>今の世界の続きと、別の世界、同じ世界を戻した後の続きが、全部同じになることを確かめる。</summary>
    private static string[]Everywhere(Session Session,Entity Entity,int Frames){
        var Saved=Session.Save();
        var Expected=Trace(Session,Entity,Frames);
        using(var Other=Fresh(Saved)){
            Same(Expected,Trace(Other,Entity,Frames));
            Assert(StateOf(Other)==StateOf(Session),"別の世界の、状態の要約値が違う");
        }
        for(var Time=0;Time<2;Time++){
            Session.Restore(Saved);
            Same(Expected,Trace(Session,Entity,Frames));
        }
        return Expected;
    }
    private static string StateOf(Session Session){
        Assert(EcsSnapshotArtifactCodec.TryRead(Session.Save(),World.SnapshotSchemaFingerprint,out var Document,out _),"保存を読めない");
        return Document!.StateHash;
    }
    private static void ResumeFresh(Session Session){
        var Entity=Stand(Session);
        Session.Frames(75);
        Assert(Read(Session,Entity).Current=="座る","座っていない");
        var Saved=Session.Save();
        var Expected=Trace(Session,Entity,240);
        Assert(Expected.Any(static Line=>Line.StartsWith("見回る",StringComparison.Ordinal)),"状態が移らない");
        using var Other=Fresh(Saved);
        Same(Expected,Trace(Other,Entity,240));
        // 読み直した物を、もう一度保存しても同じになる。
        using var Third=Fresh(Saved);
        using var Fourth=Fresh(Third.Save());
        Same(Expected,Trace(Fourth,Entity,240));
    }
    private static void ResumeRewound(Session Session){
        var Entity=Stand(Session);
        Session.Frames(40);
        Assert(Read(Session,Entity).Current=="見回る","見回っていない");
        var Saved=Session.Save();
        var Expected=Trace(Session,Entity,50);
        Assert(Read(Session,Entity).Current=="座る","座っていない");
        Session.Restore(Saved);
        Same(Expected,Trace(Session,Entity,50));
    }
    private static void ResumeValues(Session Session){
        var Entity=Stand(Session);
        Session.Frames(10);
        // 渡した後、まだティックを進めていない値。
        Set(Session,Entity,"距離",LogicalScalar.FromRatio(13,3));
        Set(Session,Entity,"疲れ",LogicalScalar.FromInt64(-2));
        Assert(Everywhere(Session,Entity,5)[1].StartsWith("走る 追",StringComparison.Ordinal),"追わない");
        // 5 と 8 の間では、追い続ける。戻した後に渡した値が、前の保存に混ざらない。
        Set(Session,Entity,"距離",LogicalScalar.FromInt64(7));
        Session.Frames(3);
        var Saved=Session.Save();
        var Expected=Trace(Session,Entity,20);
        Assert(Expected[^1].StartsWith("走る",StringComparison.Ordinal),"追い続けない");
        for(var Time=0;Time<2;Time++){
            Set(Session,Entity,"距離",LogicalScalar.FromInt64(9));
            Session.Frames(2);
            Assert(Read(Session,Entity).IsIn("平時"),"平時に戻らない");
            Session.Restore(Saved);
            Same(Expected,Trace(Session,Entity,20));
        }
        // 読み直した後、ティックを進める前に渡した値も効き、ほかの値は残る。
        Session.Write("Two.json","""{"states":[{"name":"待つ","to":[{"state":"開く","when":["鍵","扉 == 2"]}]},{"name":"開く"}]}""");
        var Door=Stand(Session,"Two.json");
        Set(Session,Door,"扉",LogicalScalar.FromInt64(2));
        Session.Frames(3);
        Saved=Session.Save();
        using var Other=Fresh(Saved);
        Session.Restore(Saved);
        foreach(var Target in (ReadOnlySpan<Session>)[Session,Other]){
            Assert(Read(Target,Door).Current=="待つ","待っていない");
            Set(Target,Door,"鍵",LogicalScalar.One);
            Target.Frame();
            Assert(Read(Target,Door).Current=="開く","読み直した直後に渡した値か、前に渡した値を忘れた");
        }
    }
    private static void ResumeDone(Session Session){
        var Entity=Stand(Session);
        Set(Session,Entity,"距離",LogicalScalar.FromInt64(4));
        Session.Frames(5);
        Finish(Session,Entity);
        Assert(Everywhere(Session,Entity,3)[1].StartsWith("息をつく",StringComparison.Ordinal),"次へ移らない");
    }
    private static void ResumeEntered(Session Session){
        var Entity=Stand(Session);
        Session.Frames(1);
        var Expected=Everywhere(Session,Entity,3);
        Assert(Expected[0].Contains("入った=True",StringComparison.Ordinal)&&Expected[1].Contains("入った=False",StringComparison.Ordinal),"状態に入った知らせが違う");
    }
    private static void ResumePaused(Session Session){
        var Entity=Stand(Session);
        var Late=Stand(Session);
        Session.World.TrySetComponent(Late,new StateTree { Asset="Guard.json",Running=false });
        Everywhere(Session,Entity,5);
        Session.Frames(20);
        Session.World.TrySetComponent(Entity,new StateTree { Asset="Guard.json",Running=false });
        var Expected=Everywhere(Session,Entity,5);
        Assert(Expected[5]==Expected[1]&&Expected[5].StartsWith("見回る",StringComparison.Ordinal),"止めた物が動いた");
        var Saved=Session.Save();
        using var Other=Fresh(Saved);
        foreach(var Target in (ReadOnlySpan<Session>)[Session,Other]){
            foreach(var Each in (ReadOnlySpan<Entity>)[Entity,Late]){ Target.World.TrySetComponent(Each,new StateTree { Asset="Guard.json" }); }
        }
        Same([.. Trace(Session,Entity,90),Look(Session,Late)],[.. Trace(Other,Entity,90),Look(Other,Late)]);
    }
    private static void ResumeNone(Session Session){
        Session.Write("Wait.json","""{"states":[{"name":"起きる","enter":["合図"]}]}""");
        var Entity=Stand(Session,"Wait.json");
        Session.Frames(5);
        var Expected=Everywhere(Session,Entity,5);
        Assert(Expected[5].StartsWith(' '),"状態が選ばれた");
        Set(Session,Entity,"合図",LogicalScalar.One);
        Assert(Everywhere(Session,Entity,5)[1].StartsWith("起きる",StringComparison.Ordinal),"合図で起きない");
    }
    private static void ResumeSymbols(Session Session){
        Session.Write("Odd.json","""{"states":[{"name":"a;b\\","children":[{"name":"\"x\n,=:|","to":[{"state":"\\;","when":["k;\\=2,: > 3"]}]},{"name":"\\;"}]}]}""");
        var Entity=Stand(Session,"Odd.json");
        Set(Session,Entity,"k;\\=2,:",LogicalScalar.FromInt64(2));
        Set(Session,Entity,"",LogicalScalar.One);
        Session.Frames(5);
        Everywhere(Session,Entity,5);
        Assert(Read(Session,Entity).IsIn("a;b\\")&&Read(Session,Entity).Current=="\"x\n,=:|","名前が違う");
        Set(Session,Entity,"k;\\=2,:",LogicalScalar.FromInt64(4));
        Everywhere(Session,Entity,5);
        Assert(Read(Session,Entity).Current=="\\;","値で移らない");
    }
    private static void ResumeSwapped(Session Session){
        // 同じ名前の状態があっても、別のファイルなら始めからになる。
        Session.Write("Other.json","""{"states":[{"name":"始め","to":[{"state":"座る","after":1}]},{"name":"座る"}]}""");
        var Entity=Stand(Session);
        Session.Frames(75);
        Session.World.TrySetComponent(Entity,new StateTree { Asset="Other.json" });
        Assert(Everywhere(Session,Entity,70) is var Expected&&Expected[1].StartsWith("始め",StringComparison.Ordinal)&&Expected[^1].StartsWith("座る",StringComparison.Ordinal),"替えたファイルの始めからにならない");
    }
    private static string Listen(Action Body){
        var Usual=Console.Error;
        using var Written=new StringWriter();
        Console.SetError(Written);
        try{ Body(); }
        finally{ Console.SetError(Usual); }
        return Written.ToString();
    }
    private static void Restart(Session Session,string Json,string First){
        var Entity=Stand(Session);
        Set(Session,Entity,"数",LogicalScalar.FromInt64(3));
        Session.Frames(75);
        Assert(Read(Session,Entity).Current=="座る","座っていない");
        var Saved=Session.Save();
        Session.Write("Guard.json",Json);
        var Written=Listen(()=>{
            using var Other=Fresh(Saved);
            var Lines=Trace(Other,Entity,30);
            Assert(Lines[1].StartsWith(First,StringComparison.Ordinal)&&Lines[1].Contains("入った=True",StringComparison.Ordinal)&&Read(Other,Entity).Error is null,$"始めからにならない：{Lines[1]}");
            Assert(Lines[30].StartsWith("歌う",StringComparison.Ordinal),$"渡した値を忘れた：{Lines[30]}");
        });
        Assert(Written.Split("CGE-STATETREE").Length==2&&Written.Contains("座る",StringComparison.Ordinal)&&Written.Contains("Guard.json",StringComparison.Ordinal),$"知らせが 1 回でない：{Written}");
    }
    private static void ChangedLost(Session Session)=>
        Restart(Session,"""{"states":[{"name":"立つ","to":[{"state":"歌う","after":0.25,"when":["数 == 3"]}]},{"name":"歌う"}]}""","立つ");
    private static void ChangedGroup(Session Session)=>
        Restart(Session,"""{"states":[{"name":"立つ","to":[{"state":"歌う","after":0.25,"when":["数 == 3"]}]},{"name":"座る","children":[{"name":"歌う"}]}]}""","立つ");
    private static void ChangedOrder(Session Session){
        var Entity=Stand(Session);
        Session.Frames(75);
        var Saved=Session.Save();
        var Expected=Trace(Session,Entity,20);
        Session.Write("Guard.json","""
            {"states":[
              {"name":"新しい","enter":["無い"]},
              {"name":"平時","children":[
                {"name":"歩く","enter":["無い"]},
                {"name":"見回る","to":[{"state":"座る","after":1}]},
                {"name":"座る","to":[{"state":"見回る","after":0.5}]}]},
              {"name":"追う","enter":["無い"]}]}
            """);
        var Written=Listen(()=>{
            using var Other=Fresh(Saved);
            Same(Expected,Trace(Other,Entity,20));
        });
        Assert(Written.Length==0,$"要らない知らせが出た：{Written}");
    }
    private static void ChangedBroken(Session Session){
        var Entity=Stand(Session);
        Session.Frames(75);
        var Saved=Session.Save();
        Session.Write("Guard.json","{");
        var Written=Listen(()=>{
            using var Other=Fresh(Saved);
            Assert(Read(Other,Entity).Current=="座る","読み直した直後の状態が違う");
            Other.Frames(5);
            Assert(Read(Other,Entity) is { Current:"",Error:not null },"読めないことを知らせない");
        });
        Assert(Written.Split("CGE-STATETREE").Length==2,$"知らせが 1 回でない：{Written}");
    }
    /// <summary>どの精度でも割り切れない値を渡し、追っている途中の世界。</summary>
    private static void WriteThirds(Session Session,out Entity Entity){
        Entity=Stand(Session);
        Set(Session,Entity,"距離",LogicalScalar.FromRatio(13,3));
        Session.Frames(5);
        Finish(Session,Entity);
    }
    private static void Precision(Session Session){
        // 既定と 192 ビットの組み立ては、親子のフォルダーに並ぶ。
        const string Wide="fixed-192-96";
        var Here=AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        var There=Path.Combine(Here,Wide);
        if(Path.GetFileName(Here)==Wide){ There=Path.GetDirectoryName(Here)!; }
        var Program=Path.Combine(There,"StateTreeProbe.dll");
        Assert(File.Exists(Program),"別の精度の組み立てがない："+Program);
        var Target=ContentRoot.Resolve("other.save");
        using(var Other=Process.Start("dotnet",[Program,"write",Target])){
            Other.WaitForExit();
            Assert(Other.ExitCode==0,"別の精度で保存できない");
        }
        WriteThirds(Session,out var Entity);
        var Expected=Names(Trace(Session,Entity,5));
        Assert(Expected[1].StartsWith("息をつく",StringComparison.Ordinal),"次へ移らない");
        using var Read1=Fresh(File.ReadAllBytes(Target));
        var Again=Read1.Save();
        Same(Expected,Names(Trace(Read1,Entity,5)));
        // 読み直した精度で保存し直しても、続きから動く。
        using var Read2=Fresh(Again);
        Same(Expected,Names(Trace(Read2,Entity,5)));
        Everywhere(Read2,Entity,5);
        // 秒は精度ごとに端数が違うので、名前だけを比べる。
        static string[]Names(string[]Lines)=>[.. Lines.Select(static Line=>Line[..Line.IndexOf(' ')])];
    }
    private static readonly WorldCellId Cell=new(StableId.New());
    private static readonly PersistentEntityId Ground=new(StableId.New());
    private static void KeptCell(Session Session){
        var Entity=Stand(Session);
        Session.World.AttachToCell(Cell,Ground,Entity);
        Session.Frames(40);
        var Saved=Session.Save();
        Session.Frames(30);
        var Before=Look(Session,Entity);
        Session.Restore(Saved);
        Assert(Look(Session,Entity)==Before&&Before.StartsWith("座る",StringComparison.Ordinal),"区画の物の、今の状態が変わった");
    }
    private static void KeptPlain(Session Session){
        var Entity=Stand(Session);
        var Lines=Trace(Session,Entity,200);
        // 1 秒見回り、0.5 秒座る。入ったティックだけ知らせる。
        var Entered=Enumerable.Range(0,201).Where(Index=>Lines[Index].Contains("入った=True",StringComparison.Ordinal)).ToArray();
        Assert(Entered is [1,61 or 62,_,_,..]&&Entered[2]-Entered[1] is 30 or 31&&Entered[3]-Entered[2]==Entered[1]-Entered[0],string.Join(",",Entered));
        Set(Session,Entity,"距離",LogicalScalar.FromInt64(4));
        Session.Frame();
        Assert(Look(Session,Entity)=="走る 追 0 入った=True 終わった=False ","追わない："+Look(Session,Entity));
        Finish(Session,Entity);
        Session.Frame();
        Assert(Look(Session,Entity)=="息をつく 追 0 入った=True 終わった=False ","次へ移らない："+Look(Session,Entity));
        Session.World.TrySetComponent(Entity,new StateTree { Asset="None.json" });
        var Written=Listen(()=>Session.Frames(3));
        Assert(Read(Session,Entity) is { Current:"",Error:not null }&&Written.Split("CGE-STATETREE").Length==2,"無いファイルを 1 回だけ知らせない");
    }
    private static void KeptMemory(Session Session){
        var Runtime=Read(Session,Stand(Session));
        Runtime.Set("距離",LogicalScalar.One);
        var Before=GC.GetAllocatedBytesForCurrentThread();
        for(var Tick=0;Tick<100;Tick++){ Runtime.Set("距離",LogicalScalar.FromInt64(Tick)); }
        Assert(GC.GetAllocatedBytesForCurrentThread()==Before,"メモリを確保した");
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
        internal void Write(string Name,string Text)=>File.WriteAllText(ContentRoot.Resolve(Name),Text);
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
