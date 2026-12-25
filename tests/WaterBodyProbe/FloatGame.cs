using System.Security.Cryptography;
using System.Text;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Core;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Simulation;
using CSharpGameEngine.Runtime.Windows;
namespace WaterBodyProbe;
/// <summary>水を調べる入口を、試験から使えるようにする。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
internal struct ProbeWaters:IWorldSystem {
    internal static Waters?Current;
    public void Update(Waters Waters,ref State State)=>Current=Waters;
}
/// <summary>部品を置いただけのゲームで、水が物を浮かせ、流すかを測る。</summary>
internal static class FloatGame {
    private static readonly string EventHash=new('0',64);
    private static readonly LogicalScalar Half=LogicalScalar.FromRatio(1,2);
    private static readonly LogicalScalar Tenth=LogicalScalar.FromRatio(1,10);
    /// <summary>0.6f×0.4f×1.0f m、120 kg の箱。水に 0.2f m 沈んで釣り合う。</summary>
    private static readonly Collider Crate=Session.Box(Tenth*3,Tenth*2,Half);
    private static Transform At(Logical.Vector3 Place)=>new(){ Position=Place };
    internal static void Run(SortedDictionary<string,object>Measures){
        Sample(Measures);
        Turned(Measures);
        Depth(Measures);
        Channel(Measures);
        Wake(Measures);
        Resume(Measures);
        Far(Measures);
        Replay(Measures);
    }
    /// <summary>場所を渡すと、その真下にある床の水を答える。</summary>
    private static void Sample(SortedDictionary<string,object>Measures){
        using Session Session=new();
        var Low=Session.Water(At(new(0,1,0)),new(){ StartsWithWater=true,StartLevel=Half,Density=LogicalScalar.FromRatio(3,2),Drag=3 });
        var High=Session.Water(At(new(0,10,0)),new(){ StartsWithWater=true,StartLevel=1 });
        Session.Water(At(new(40,0,0)),new());
        var Pond=Session.Surface(At(new(80,2,0)),new(){ Depth=1 });
        // 流れる水と同じ高さに重ねた、平らな水面。
        Session.Surface(At(new(0,LogicalScalar.FromRatio(3,2),0)),new(){ Width=30,Length=4 });
        Session.Step(2);
        List<string>Wrong=[];
        void Same(string Name,Logical.Vector3 Place,WaterSample?Expected){
            WaterSample?Actual=null;
            if(ProbeWaters.Current!.TrySample(Place,out var Found)){ Actual=Found; }
            if(Actual!=Expected){ Wrong.Add(Name); }
        }
        var Pool=new WaterSample(Low,LogicalScalar.FromRatio(3,2),Half,default,LogicalScalar.FromRatio(3,2),3);
        Same("under",new(1,LogicalScalar.FromRatio(6,5),1),Pool);
        Same("above",new(-3,4,5),Pool);
        Same("edge",new(LogicalScalar.FromRatio(-799,100),2,0),Pool);
        Same("below",new(1,LogicalScalar.Zero,1),null);
        Same("upper",new(1,LogicalScalar.FromRatio(51,5),1),new(High,11,1,default,1,2));
        Same("outside",new(9,2,5),null);
        Same("dry",new(40,1,0),null);
        Same("pond",new(80,1,1),new(Pond,2,1,default,1,2));
        Same("pondBottom",new(80,LogicalScalar.FromRatio(9,10),1),null);
        // 平らな水面のうち、流れる水の範囲からはみ出した所。
        Measures["sampleSurfaceOutside"]=ProbeWaters.Current!.TrySample(new(12,2,0),out var Rest)&&Rest.Level==LogicalScalar.FromRatio(3,2)&&Rest.Water!=Low;
        Measures["sampleWrong"]=string.Join(",",Wrong);
    }
    /// <summary>90 度回した範囲でも、水面と流れが、水のある向きと合う。</summary>
    private static void Turned(SortedDictionary<string,object>Measures){
        using Session Session=new();
        var Turn=WaterBodyProbe.Session.Turn(Logical.Vector3.UnitU,MathF.PI/2);
        var Place=new Logical.Vector3(3,0,-2);
        Session.Water(new Transform { Position=Place,Rotation=Turn },new(){ Width=16,Length=4,RightEdge=WaterFlowEdge.Open });
        Turn.TryRotate(new(-7,1,1),out var Tap);
        Session.Source(Place+Tap,new(){ Rate=1,Radius=1 });
        Session.Step(600);
        Turn.TryRotate(Logical.Vector3.UnitR,out var Along);
        Turn.TryRotate(new(4,1,0),out var Down);
        Turn.TryRotate(new(0,1,3),out var Side);
        Measures["turnedFlows"]=ProbeWaters.Current!.TrySample(Place+Down,out var Seen)&&WaterBodyProbe.Session.Number(Logical.Vector3.Dot(Seen.Flow,Along))>0.5f&&MathF.Abs(WaterBodyProbe.Session.Number(Seen.Flow.R))<0.05f;
        Measures["turnedOutside"]=!ProbeWaters.Current.TrySample(Place+Side,out _);
    }
    /// <summary>釣り合う深さ。流れる水、平らな水面、両方を重ねた所、拡大した物、凸の形、重い水。</summary>
    private static void Depth(SortedDictionary<string,object>Measures){
        var Worst=0.0f;
        var Overlap=0.0f;
        float Sink(bool Flow,bool Surface,int Scale,Collider Shape,LogicalScalar Bottom,LogicalScalar Mass,LogicalScalar Density,float Expected){
            using Session Session=new();
            if(Flow){ Session.Water(At(new(0,-3,0)),new(){ Width=8,Length=8,MaximumDepth=3,StartsWithWater=true,StartLevel=3,Density=Density }); }
            if(Surface){ Session.Surface(At(default),new(){ Width=8,Length=8,Density=Density }); }
            var Body=Session.Body(new Transform { Position=new(LogicalScalar.FromRatio(3,10),Half,LogicalScalar.FromRatio(-7,10)),Scale=new(Scale,Scale,Scale) },Shape,Mass);
            // 落ちた箱が立てた波が、静まるまで待つ。
            Session.Step(60*60);
            // 箱が押しのけた分だけ水面が上がるので、離れた所の、そのときの水面から測る。
            if(!ProbeWaters.Current!.TrySample(new(3,1,3),out var Here)){ return Worst=float.PositiveInfinity; }
            var Error=MathF.Abs(WaterBodyProbe.Session.Number(Here.Level-Session.Read(Body).Position.U-Bottom*Scale)/Expected-1)*100;
            Worst=MathF.Max(Worst,Error);
            return Error;
        }
        var Low=Tenth*-2;
        Sink(true,false,1,Crate,Low,120,1,0.2f);
        Sink(false,true,1,Crate,Low,120,1,0.2f);
        Overlap=Sink(true,true,1,Crate,Low,120,1,0.2f);
        Sink(true,false,2,Crate,Low,960,1,0.4f);
        Sink(false,true,2,Crate,Low,960,1,0.4f);
        Sink(false,true,1,Crate,Low,120,LogicalScalar.FromRatio(8,5),0.125f);
        Measures["depthErrorPercent"]=Worst;
        Measures["overlapErrorPercent"]=Overlap;
    }
    /// <summary>水路の上流に置いた箱は、流れに近い速さになり、流れを追い越さない。</summary>
    private static void Channel(SortedDictionary<string,object>Measures){
        using Session Session=new();
        var Body=Stream(Session,default,out _);
        var (Fastest,Last,Distance)=(0.0f,0.0f,0.0f);
        var Start=WaterBodyProbe.Session.Number(Session.Read(Body).Position.R);
        var Quickest=0.0f;
        Session.Step(60*15,()=>{
            var State=Session.Read(Body);
            Distance=WaterBodyProbe.Session.Number(State.Position.R)-Start;
            if(Distance>18||!ProbeWaters.Current!.TrySample(State.Position,out var Here)){ return; }
            var Flow=WaterBodyProbe.Session.Number(Here.Flow.R);
            var Speed=WaterBodyProbe.Session.Number(State.Velocity.Linear.R);
            // これまでに箱が通った水の、一番速い流れと比べる。
            Quickest=MathF.Max(Quickest,Flow);
            Fastest=MathF.Max(Fastest,Speed/Quickest);
            Last=Speed/Flow;
        });
        Measures["channelFastestShare"]=Fastest;
        Measures["channelLastShare"]=Last;
        Measures["channelMetres"]=Distance;
        Measures["channelFaults"]=Session.Faults;
    }
    /// <summary>長さ 32 m の水路。左から水が出て、右の開いた辺から出ていく。10 秒流してから、上流に箱を置く。</summary>
    private static Entity Stream(Session Session,Logical.Vector3 Origin,out Entity Water){
        Water=Session.Water(At(Origin),new(){ Width=32,Length=4,RightEdge=WaterFlowEdge.Open,StartsWithWater=true,StartLevel=Half });
        Session.Source(Origin+new Logical.Vector3(-15,1,0),new(){ Rate=3,Radius=1 });
        Session.Step(600);
        var Body=Session.Body(new Transform { Position=Origin+new Logical.Vector3(-12,Half,Tenth),Rotation=WaterBodyProbe.Session.Turn(Logical.Vector3.UnitU,0.3f) },Crate,120);
        // 物理への登録は、次のティックで済む。
        Session.Step(1);
        return Body;
    }
    /// <summary>浮いて眠った箱は、水が引くか増えると起きる。変わらなければ眠ったままになる。</summary>
    private static void Wake(SortedDictionary<string,object>Measures){
        using Session Session=new();
        Session.Water(At(default),new(){ StartsWithWater=true,StartLevel=1,Width=8,Length=8 });
        var Tap=Session.Source(new(3,1,3),new(){ Rate=0 });
        var Body=Session.Body(At(new(0,1,0)),Crate,120);
        // 物理への登録は、次のティックで済む。
        Session.Step(1);
        var Asleep=0;
        while(Asleep<60*40&&!Session.Read(Body).IsSleeping){
            Session.Step(1);
            Asleep++;
        }
        Measures["sleeps"]=Session.Read(Body).IsSleeping;
        var Before=Session.Read(Body).Position.U;
        var Slept=0;
        Session.Step(300,()=>{
            if(Session.Read(Body).IsSleeping){ Slept++; }
        });
        Measures["staysAsleepTicks"]=Slept;
        Session.World.TrySetComponent(Tap,new WaterSource { Rate=4,Radius=1 });
        Session.Step(60*4);
        // 64 m² に 16 m³ 足すと、水面は 0.25 m 上がる。
        Session.World.TrySetComponent(Tap,new WaterSource { Rate=0 });
        // 足した水は、器の中を長く行き来する。行き来 1 回は 2L/√(gH) で約 4.6 秒なので、10 回分の平均を取る。
        const int Waves=2742;
        var Height=0.0f;
        Session.Step(60*10);
        Session.Step(Waves,()=>Height+=WaterBodyProbe.Session.Number(Session.Read(Body).Position.U-Before)/Waves);
        Measures["raisedErrorMetres"]=MathF.Abs(Height-0.25f);
        Session.World.TrySetComponent(Tap,new WaterSource { Rate=-8,Radius=12 });
        Session.Step(60*12);
        // 底には当たりが無いので、水が引くと落ちていく。
        Measures["fallsWhenDrained"]=Session.Read(Body).Position.U<LogicalScalar.FromInt64(-1);
        // 平らな水面を消しても、眠っている物は起きて落ちる。
        using Session Pond=new();
        var Surface=Pond.Surface(At(default),new());
        var Floating=Pond.Body(At(default),Crate,120);
        Pond.Step(60*30);
        Measures["pondSleeps"]=Pond.Read(Floating).IsSleeping;
        Pond.World.TrySetComponent(Surface,new Transform { Position=new(100,0,0) });
        Pond.Step(120);
        Measures["pondFallsWhenMoved"]=Pond.Read(Floating).Position.U<LogicalScalar.FromInt64(-1);
    }
    /// <summary>流れている途中で保存し、続けた場合と、復元して続けた場合を、毎ティック比べる。</summary>
    private static void Resume(SortedDictionary<string,object>Measures){
        using Session Session=new();
        var Body=Stream(Session,default,out var Water);
        WorldCellId Cell=new(StableId.New());
        foreach(var Entity in Session.All){ Session.World.AttachToCell(Cell,new PersistentEntityId(StableId.New()),Entity); }
        Session.Step(90);
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        List<string>Expected=[];
        Session.Step(120,()=>Expected.Add(Session.WaterDigest(Water)+Session.BodyText(Body)));
        var Result=Session.World.RestoreSnapshot(Saved);
        Measures["restored"]=Result.Succeeded;
        var (Different,Index)=(0,0);
        Session.Step(120,()=>{
            if(Session.WaterDigest(Water)+Session.BodyText(Body)!=Expected[Index++]){ Different++; }
        });
        Measures["resumeDifferentTicks"]=Different;
        Measures["resumeDistinctTicks"]=Expected.Distinct().Count();
    }
    /// <summary>同じ置き方を、原点の近くと、とても遠い所で動かす。</summary>
    private static void Far(SortedDictionary<string,object>Measures){
        var Near=Travel(default);
        var Away=Travel(new(LogicalScalar.FromInt64(1L<<45)+LogicalScalar.FromRatio(1,8),LogicalScalar.FromInt64(-(1L<<44))+LogicalScalar.FromRatio(3,8),1L<<46));
        Measures["farSame"]=Near==Away;
        Measures["digest"]=Near;
        static string Travel(Logical.Vector3 Origin){
            using Session Session=new();
            var Body=Stream(Session,Origin,out var Water);
            // 触れ合う箱も置き、並列に解く組を増やす。
            var Others=Enumerable.Range(0,12).Select(Index=>Session.Body(At(Origin+new Logical.Vector3(-11+Index,1,Tenth*(Index%3*8-8))),Crate,60+Index*10)).ToArray();
            var Text=new StringBuilder();
            Session.Step(180,()=>{
                Text.Append(Session.BodyText(Body,Origin));
                foreach(var Other in Others){ Text.Append(Session.BodyText(Other,Origin)); }
            });
            Text.Append(Session.WaterDigest(Water));
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Text.ToString())));
        }
    }
    /// <summary>剛体の記録から再生している間も、計算し直した水は、記録したときと同じになる。</summary>
    private static void Replay(SortedDictionary<string,object>Measures){
        const int Ticks=180;
        SimulationCacheIdentity Identity=new("physics",LogicalScalar.TotalBits.ToString(),60,"float",PhysicsCacheSerializer.SchemaVersion);
        using MemoryStream Stored=new();
        List<string>Expected=[];
        using(Session Session=new()){
            var Body=Stream(Session,default,out var Water);
            using PhysicsCacheStreamWriter Writer=new(Stored,Identity,Ticks);
            Session.Step(Ticks,()=>{
                // 記録の番号は、進める前のティックの番号にする。
                Session.Host.Physics.Active.WriteCacheFrame(Writer,Session.Tick-1);
                Expected.Add(Session.WaterDigest(Water)+Session.BodyText(Body));
            });
            Writer.Complete();
            Measures["cacheBodyBytesPerTick"]=(int)(Stored.Length/Ticks);
            var Cells=Session.Cells(Water);
            Measures["cacheWaterBytesPerTick"]=(Cells.Depth!.Length+Cells.SpeedR!.Length+Cells.SpeedF!.Length)*8;
        }
        Stored.Position=0;
        using Session Again=new();
        var Copy=Stream(Again,default,out var Same);
        Measures["cacheLoaded"]=Again.Host.Physics.Active.TryLoadCache(Stored,Identity,false,out _);
        var (Different,Index)=(0,0);
        Again.Step(Ticks,()=>{
            if(Again.WaterDigest(Same)+Again.BodyText(Copy)!=Expected[Index++]){ Different++; }
        });
        Measures["cacheDifferentTicks"]=Different;
        Measures["cachePlaying"]=Again.Host.Physics.Active.CacheState==PhysicsCachePlaybackState.Playing;
    }
}
