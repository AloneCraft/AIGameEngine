using System.Buffers.Binary;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using CSharpGameEngine.Content;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Core;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Generated;
using CSharpGameEngine.Input;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
namespace AudioTextProbe;
/// <summary>試験で作る部品の組み合わせを宣言する。</summary>
internal struct ProbeEntities:ISystem {
    public void Spawn(ref Transform Transform,ref AudioListener Listener){}
    public void Spawn(ref Transform Transform,ref AudioListener Listener,ref Collider Collider){}
    public void Spawn(ref Transform Transform,ref AudioSource Source,ref AudioOcclusion Occlusion,ref Collider Collider){}
    public void Spawn(ref Transform Transform,ref AudioSource Source,ref AudioOcclusion Occlusion){}
    public void Spawn(ref Transform Transform,ref AudioSource Source,ref ScreenText Text,ref Subtitles Subtitles){}
    public void Spawn(ref Transform Transform,ref Collider Collider){}
    public void Spawn(ref ScreenText Text,ref LocalizedText Localized){}
    public void Spawn(ref TextLanguage Language){}
}
/// <summary>窓を使わず、生成したシステムを動かす。</summary>
internal sealed class Session:IDisposable {
    internal readonly EngineHost Host=new();
    private State State;
    private GeneratedSystemSet Systems;
    internal Session(){
        this.State=this.Host.CreateState();
        this.State.Enabled=true;
        this.State.ExecutionMode=EngineExecutionMode.Runtime;
    }
    internal ref World World=>ref this.Host.World;
    /// <summary>1 ティックと 1 回の画面の更新を、<paramref name="Times"/> 回進める。</summary>
    private CSharpGameEngine.Runtime.Simulation.FixedTickScheduler Scheduler=new(60);
    internal void Step(int Times=1){
        // 時計を使わず、ちょうど 60 分の 1 秒ずつ進める。
        for(var Index=0;Index<Times;Index++){ GeneratedGameLoop.RunFrame(ref this.State,ref this.Systems,ref this.Scheduler,1000,60000,this.Host); }
    }
    internal AudioOcclusion OcclusionOf(Entity Entity)=>this.World.TryGetComponent(Entity,out AudioOcclusion Value)?Value:throw new InvalidOperationException("AudioOcclusion がない");
    internal AudioSource SourceOf(Entity Entity)=>this.World.TryGetComponent(Entity,out AudioSource Value)?Value:throw new InvalidOperationException("AudioSource がない");
    internal ScreenText TextOf(Entity Entity)=>this.World.TryGetComponent(Entity,out ScreenText Value)?Value:throw new InvalidOperationException("ScreenText がない");
    internal void Set(Entity Entity,AudioSource Value)=>Require(this.World.TrySetComponent(Entity,Value));
    internal void Set(Entity Entity,TextLanguage Value)=>Require(this.World.TrySetComponent(Entity,Value));
    private static void Require(bool Condition){
        if(!Condition){ throw new InvalidOperationException("部品を書けない"); }
    }
    public void Dispose(){
        GeneratedGameLoop.Shutdown(ref this.State,ref this.Systems,this.Host);
        this.Host.Dispose();
    }
}
/// <summary>測定を一つ行い、<c>{"measures":{名前:値}}</c> をファイルに書く。合否は進行役（tools/EngineHarness）が決める。</summary>
internal static class Probe {
    private static readonly JsonArray Failures=[];
    private static int Checked;
    private static void Check(bool Condition,string Message){
        Checked++;
        if(!Condition){ Failures.Add((JsonNode)Message); }
    }
    private const string Sound="Assets/Sounds/probe.wav";
    private const string Table="Assets/Text/probe.json";
    /// <summary>2 秒の音と、2 つの言語の文の表を、実行する場所に作る。</summary>
    private static void WriteContent(){
        const int Rate=48000;
        var Wave=new byte[44+Rate*4];
        "RIFF"u8.CopyTo(Wave);
        BinaryPrimitives.WriteInt32LittleEndian(Wave.AsSpan(4),Wave.Length-8);
        "WAVEfmt "u8.CopyTo(Wave.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(Wave.AsSpan(16),16);
        BinaryPrimitives.WriteInt16LittleEndian(Wave.AsSpan(20),1);
        BinaryPrimitives.WriteInt16LittleEndian(Wave.AsSpan(22),1);
        BinaryPrimitives.WriteInt32LittleEndian(Wave.AsSpan(24),Rate);
        BinaryPrimitives.WriteInt32LittleEndian(Wave.AsSpan(28),Rate*2);
        BinaryPrimitives.WriteInt16LittleEndian(Wave.AsSpan(32),2);
        BinaryPrimitives.WriteInt16LittleEndian(Wave.AsSpan(34),16);
        "data"u8.CopyTo(Wave.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(Wave.AsSpan(40),Rate*4);
        for(var Frame=0;Frame<Rate*2;Frame++){ BinaryPrimitives.WriteInt16LittleEndian(Wave.AsSpan(44+Frame*2),(short)(8000*MathF.Sin(Frame*0.3f))); }
        Write(Sound,Wave);
        Write(Table,"""{"ja":{"menu":"始める","hello":"こんにちは","bye":"さようなら"},"en":{"menu":"Start","hello":"Hello","bye":"Goodbye"}}"""u8.ToArray());
    }
    private static void Write(string Name,byte[]Data){
        var Path_=Path.Combine(ContentRoot.Directory,Name);
        Directory.CreateDirectory(Path.GetDirectoryName(Path_)!);
        File.WriteAllBytes(Path_,Data);
    }
    private static Logical.Vector3 At(float R,float U,float F)=>new(LogicalScalar.FromSingle(R),LogicalScalar.FromSingle(U),LogicalScalar.FromSingle(F));
    private static Transform Place(float R=0,float U=0,float F=0)=>new(){Position=At(R,U,F),Rotation=LogicalQuaternion.Identity,Scale=Logical.Vector3.One};
    private static Collider Box(float R,float U,float F,bool Trigger=false,int Layer=0)=>
        new(){Shape=ColliderShape.Box,HalfExtents=At(R,U,F),IsTrigger=Trigger,Layer=new((byte)Layer)};

    /// <summary>耳は原点、音源は 10 m 先。<paramref name="Setup"/> で間に物を置いて、30 回進めた後の遮られ方を返す。</summary>
    private static (AudioOcclusion Occlusion,float Gain,bool Muffled) Listen(Action<Session,Entity>Setup,AudioOcclusion?Settings=null){
        using var Session=new Session();
        Session.World.Create(Place(),new AudioListener());
        var Source=Session.World.Create(Place(F:10),new AudioSource{Sound=Sound,Loop=true,MinimumDistance=20,MaximumDistance=40},Settings??new AudioOcclusion());
        Setup(Session,Source);
        Session.Step(30);
        return (Session.OcclusionOf(Source),Session.Host.Sound.LastGain,Session.Host.Sound.LastMuffled);
    }
    private static JsonObject Occlusion(){
        var Open=Listen(static(_,_)=>{});
        Check(Open.Occlusion.Amount==0&&!Open.Muffled&&MathF.Abs(Open.Gain-1)<0.01f,$"何も無い時: {Open.Occlusion.Amount} {Open.Gain} {Open.Muffled}");
        var Wall=Listen(static(Session,_)=>Session.World.Create(Place(F:5),Box(5,3,0.2f)));
        Check(Wall.Occlusion.Amount==1&&Wall.Muffled&&MathF.Abs(Wall.Gain-0.35f)<0.01f,$"壁の時: {Wall.Occlusion.Amount} {Wall.Gain} {Wall.Muffled}");
        // 壁の端が音源の中心にかかる所。3 本のうち 2 本が遮られる。
        var Edge=Listen(static(Session,_)=>Session.World.Create(Place(R:2,F:5),Box(2.05f,3,0.2f)));
        Check(MathF.Abs(Edge.Occlusion.Amount-2f/3)<0.01f,$"角の時: {Edge.Occlusion.Amount}");
        var Trigger=Listen(static(Session,_)=>Session.World.Create(Place(F:5),Box(5,3,0.2f,Trigger:true)));
        Check(Trigger.Occlusion.Amount==0,$"通り抜けられる形を数えた: {Trigger.Occlusion.Amount}");
        var Other=Listen(static(Session,_)=>Session.World.Create(Place(F:5),Box(5,3,0.2f,Layer:3)),new AudioOcclusion{Layers=PhysicsLayerMask.FromLayer(1)});
        Check(Other.Occlusion.Amount==0,$"選んでいない層を数えた: {Other.Occlusion.Amount}");
        // 音源と耳の場所にある、自分たちの形は数えない。
        using(var Session=new Session()){
            Session.World.Create(Place(),new AudioListener(),Box(0.5f,1,0.5f));
            var Source=Session.World.Create(Place(F:10),new AudioSource{Sound=Sound,Loop=true},new AudioOcclusion(),Box(0.6f,1,0.6f));
            Session.Step(30);
            Check(Session.OcclusionOf(Source).Amount==0,$"自分の形を数えた: {Session.OcclusionOf(Source).Amount}");
        }
        // 急に切り替えず、0.15 秒ほどで変わる。
        using(var Session=new Session()){
            Session.World.Create(Place(),new AudioListener());
            var Source=Session.World.Create(Place(F:10),new AudioSource{Sound=Sound,Loop=true},new AudioOcclusion());
            Session.World.Create(Place(F:5),Box(5,3,0.2f));
            var Frames=0;
            while(Frames<60&&Session.OcclusionOf(Source).Amount<1){
                Session.Step();
                Frames++;
            }
            Check(Frames is >=8 and <=12,$"全部遮られるまで {Frames} 回");
        }
        return Result();
    }
    private static JsonObject Texts(){
        using var Session=new Session();
        var Menu=Session.World.Create(new ScreenText(),new LocalizedText{Table=Table,Key="menu"});
        Session.Step();
        Check(Session.TextOf(Menu).Text=="始める",$"言語の指定が無い時: {Session.TextOf(Menu).Text}");
        var Language=Session.World.Create(new TextLanguage{Language="en"});
        Session.Step();
        Check(Session.TextOf(Menu).Text=="Start",$"英語: {Session.TextOf(Menu).Text}");
        Session.Set(Language,new TextLanguage{Language="ja"});
        Session.Step();
        Check(Session.TextOf(Menu).Text=="始める",$"日本語へ戻す: {Session.TextOf(Menu).Text}");
        return Result();
    }
    private static JsonObject Subtitle(){
        using var Session=new Session();
        Session.World.Create(Place(),new AudioListener());
        Session.World.Create(new TextLanguage{Language="en"});
        var Voice=Session.World.Create(Place(F:2),new AudioSource{Sound=Sound},new ScreenText(),new Subtitles{Table=Table,Cues="0-0.5=hello;1-1.5=bye"});
        var Seen=new List<string>();
        for(var Frame=0;Frame<150;Frame++){
            Session.Step();
            var Text=Session.TextOf(Voice);
            var Shown=Text.Visible?Text.Text:"-";
            if(Seen.Count==0||Seen[^1]!=Shown){ Seen.Add(Shown); }
        }
        Check(string.Join(",",Seen)=="Hello,-,Goodbye,-",$"字幕の順: {string.Join(",",Seen)}");
        Check(!Session.SourceOf(Voice).Playing,"音が終わっていない");
        // 止めた音の字幕は出さない。
        var Again=Session.SourceOf(Voice);
        Again.Playing=true;
        Session.Set(Voice,Again);
        Session.Step(6);
        Check(Session.TextOf(Voice).Visible,"鳴らし直しても字幕が出ない");
        Again=Session.SourceOf(Voice);
        Again.Playing=false;
        Session.Set(Voice,Again);
        Session.Step();
        Check(!Session.TextOf(Voice).Visible,"止めた後も字幕が出ている");
        return Result();
    }
    private static JsonObject Vibration(){
        using var Session=new Session();
        Session.World.Create(Place(),new AudioListener());
        Session.Step();
        Session.Host.Rumble.Play(1,0.25f,0.1f);
        var Frames=0;
        for(var Frame=0;Frame<30;Frame++){
            Session.Step();
            if(Session.Host.Rumble.Levels==new RumbleLevels(1,0.25f)){ Frames++; }
        }
        Check(Frames==6,$"0.1 秒の振動が {Frames} 回の更新で出た");
        Check(Session.Host.Rumble.Levels==default,"終わった後も震えている");
        return Result();
    }

    /// <summary>500 個の箱がある所で、音源 64 個が遮られ方を調べる時の、画面の更新 1 回の時間。合否には使わない。</summary>
    private static JsonObject Cost(){
        float Measure(bool Occluded){
            using var Session=new Session();
            Session.World.Create(Place(),new AudioListener());
            for(var Index=0;Index<500;Index++){ Session.World.Create(Place(R:Index%25*4-50,F:Index/25*4+6),Box(0.5f,2,0.5f)); }
            for(var Index=0;Index<64;Index++){
                var Source=Place(R:Index%8*8-28,F:30+Index/8*6);
                var Settings=new AudioOcclusion();
                if(!Occluded){ Settings.Layers=PhysicsLayerMask.None; }
                Session.World.Create(Source,new AudioSource{Sound=Sound,Loop=true,MinimumDistance=100,MaximumDistance=200},Settings);
            }
            Session.Step(60);
            var Watch=System.Diagnostics.Stopwatch.StartNew();
            Session.Step(600);
            return MathF.Round(Watch.ElapsedTicks*1000f/System.Diagnostics.Stopwatch.Frequency/600,3);
        }
        var Long=new CSharpGameEngine.Audio.PcmClip(new short[48000*10*2],48000,2);
        CSharpGameEngine.Audio.SoundMuffle.Render(Long,900,false);
        var Timer=System.Diagnostics.Stopwatch.StartNew();
        CSharpGameEngine.Audio.SoundMuffle.Render(Long,900,false);
        var Muffle=MathF.Round(Timer.ElapsedTicks*1000f/System.Diagnostics.Stopwatch.Frequency,2);
        return new(){["frameMsWithoutRays"]=Measure(false),["frameMsWithRays"]=Measure(true),["muffleTenSecondStereoMs"]=Muffle};
    }
    private static JsonObject Result()=>new(){["failures"]=Failures,["checked"]=Checked};
    private static readonly Dictionary<string,Func<JsonObject>>Probes=new(){
        ["occlusion"]=Occlusion,
        ["texts"]=Texts,
        ["subtitles"]=Subtitle,
        ["rumble"]=Vibration,
        ["cost"]=Cost
    };
    private static int Main(string[]Arguments){
        if(Arguments is not [var Name,var Output]||!Probes.TryGetValue(Name,out var Run)){
            Console.Error.WriteLine("使い方: AudioTextProbe 測定名 出力ファイル\n測定名: "+string.Join("、",Probes.Keys));
            return 2;
        }
        WriteContent();
        var Text=new JsonObject{["measures"]=Run()}.ToJsonString(new JsonSerializerOptions{WriteIndented=true,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
        File.WriteAllText(Output,Text+"\n");
        Console.WriteLine(Text);
        return 0;
    }
}
