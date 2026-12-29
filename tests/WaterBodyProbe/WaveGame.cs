using System.Security.Cryptography;
using System.Text;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Core;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Simulation;
using CSharpGameEngine.Runtime.Windows;
namespace WaterBodyProbe;
/// <summary>部品を置いただけのゲームで、物が落ちた水、引きずられた水、静まった水を測る。</summary>
internal static class WaveGame {
    private static readonly string EventHash=new('0',64);
    private static readonly LogicalScalar Half=LogicalScalar.FromRatio(1,2);
    private static readonly LogicalScalar Tenth=LogicalScalar.FromRatio(1,10);
    private static readonly Collider Crate=Session.Box(Tenth*3,Tenth*2,Half);
    private static readonly WaterFlow Pool=new(){ Width=8,Length=8,StartsWithWater=true,StartLevel=1 };
    private static Transform At(Logical.Vector3 Place)=>new(){ Position=Place };
    internal static void Run(SortedDictionary<string,object>Measures){
        Drop(Measures);
        Tow(Measures);
        Paddle(Measures);
        Resume(Measures);
        Far(Measures);
        Replay(Measures);
    }
    private static Int128 Total(Session Session,Entity Water)=>Session.Cells(Water).Depth!.Aggregate((Int128)0,static(Sum,Depth)=>Sum+Depth.Raw.Value);
    private static float Level(Logical.Vector3 Place){
        if(!ProbeWaters.Current!.TrySample(Place,out var Water)){ return float.NaN; }
        return Session.Number(Water.Level);
    }
    /// <summary>箱を落とす。波が 3 m 先まで届き、やがて水面は平らになり、箱は眠る。沈む重い箱でも同じ。</summary>
    private static void Drop(SortedDictionary<string,object>Measures){
        var Changed=0;
        void Fall(string Name,LogicalScalar Mass,float Volume){
            using Session Session=new();
            var Water=Session.Water(At(default),Pool);
            // 床。力で動かない物なので、水を押しのけない。
            Session.Board(At(new(0,-1,0)),WaterBodyProbe.Session.Box(6,1,6));
            Session.Step(2);
            var Before=Total(Session,Water);
            var Body=Session.Body(At(new(Tenth,2,Tenth*2)),Crate,Mass);
            var Wave=0.0f;
            Session.Step(60*4,()=>{
                if(Total(Session,Water)!=Before){ Changed++; }
                Wave=MathF.Max(Wave,MathF.Abs(Level(new(3,2,3))-1));
            });
            Measures[Name+"WaveMetres"]=Wave;
            var Ticks=0;
            while(Ticks<60*90&&(!Session.Read(Body).IsSleeping||Session.Moving(Water))){
                Session.Step(1);
                Ticks++;
            }
            Measures[Name+"QuietSeconds"]=Ticks/60;
            Measures[Name+"Sleeps"]=Session.Read(Body).IsSleeping;
            var (Low,High,Sum)=(float.MaxValue,float.MinValue,0.0f);
            for(var Index=0;Index<256;Index++){
                var Here=Level(new(LogicalScalar.FromRatio(Index%16*2-15,4),2,LogicalScalar.FromRatio(Index/16*2-15,4)));
                (Low,High,Sum)=(MathF.Min(Low,Here),MathF.Max(High,Here),Sum+Here/256);
            }
            Measures[Name+"UnevenMetres"]=High-Low;
            // 押しのけた体積の分だけ、水面が上がる。
            Measures[Name+"RiseShare"]=(Sum-1)*64/Volume;
            Measures[Name+"Faults"]=Session.Faults;
        }
        Fall("crate",120,0.12f);
        Fall("stone",600,0.24f);
        Measures["totalChangedTicks"]=Changed;
    }
    /// <summary>水平に滑り込んだ箱は、前の水を同じ向きへ引きずって、遅くなる。</summary>
    private static void Tow(SortedDictionary<string,object>Measures){
        // 抵抗の無い水でも、箱が押しのけた波は進む。抵抗のある水との差が、引きずった勢いになる。
        var (Quiet,_,_,_)=Slide(0);
        var (Gained,Lost,Flow,Overtakes)=Slide(2);
        Measures["towFlow"]=Flow;
        Measures["towOvertakes"]=Overtakes;
        Measures["towMomentumShare"]=(Gained-Quiet)/Lost;
        static (float Gained,float Lost,float Flow,float Overtakes)Slide(LogicalScalar Drag){
            using Session Session=new();
            var Water=Session.Water(At(default),Pool with{ Width=24,Drag=Drag });
            var Body=Session.Body(At(new(-2,1,0)),Crate,120);
            Session.World.TrySetComponent(Body,new PhysicsVelocity { Linear=new(5,0,0) });
            var (Flow,Overtakes)=(0.0f,0.0f);
            // 波が壁で跳ね返る前（1 秒）までを見る。
            Session.Step(60,()=>{
                if(!Session.TryRead(Body,out var State)||!ProbeWaters.Current!.TrySample(State.Position,out var Here)){ return; }
                Flow=MathF.Max(Flow,WaterBodyProbe.Session.Number(Here.Flow.R));
                Overtakes=MathF.Max(Overtakes,WaterBodyProbe.Session.Number(Here.Flow.R-State.Velocity.Linear.R));
            });
            var Cells=Session.Cells(Water);
            var Gained=0.0f;
            for(var Index=1;Index<Cells.Depth!.Length;Index++){
                Gained+=Cells.SpeedR![Index].Raw.Value/4294967296f*(Cells.Depth[Index-1].Raw.Value/4294967296f+Cells.Depth[Index].Raw.Value/4294967296f)/2/16*1000;
            }
            return (Gained,120*(5-WaterBodyProbe.Session.Number(Session.Read(Body).Velocity.Linear.R)),Flow,Overtakes);
        }
    }
    /// <summary>ゲームが動かす物も波を立てる。水をせき止める層の物は、水を押しのけない。</summary>
    private static void Paddle(SortedDictionary<string,object>Measures){
        float Wave(PhysicsLayerMask Affects){
            using Session Session=new();
            Session.Water(At(default),Pool with{ Affects=Affects });
            var Board=Session.Mover(At(new(0,2,0)),WaterBodyProbe.Session.Box(Half,Half,Half));
            var Highest=0.0f;
            // 動かす命令は、次のティックで効く。
            var Tick=0;
            Session.Step(180,()=>{
                Tick++;
                Session.Host.Physics.Active.Commands.SetKinematicTarget(Session.Tick,1,0,Board,new(0,2-LogicalScalar.FromRatio(Math.Min(Tick,60),60),0),LogicalQuaternion.Identity);
                Highest=MathF.Max(Highest,MathF.Abs(Level(new(3,2,3))-1));
            });
            Measures["paddleHeight"]=WaterBodyProbe.Session.Number(Session.Read(Board).Position.U);
            Measures["paddleFaults"]=Session.Faults;
            return Highest;
        }
        Measures["paddleWaveMetres"]=Wave(PhysicsLayerMask.All);
        Measures["paddleNotChosenMetres"]=Wave(PhysicsLayerMask.FromLayer(9));
    }
    /// <summary>箱を 3 つ落とした直後。水が激しく動き、箱も回っている。</summary>
    private static Entity[]Splash(Session Session,Logical.Vector3 Origin,out Entity Water){
        Water=Session.Water(At(Origin),Pool);
        var Bodies=Enumerable.Range(0,3).Select(Index=>Session.Body(new Transform { Position=Origin+new Logical.Vector3(Index*2-2,2,Tenth*(Index*7)),Rotation=WaterBodyProbe.Session.Turn(Logical.Vector3.UnitF,0.4f) },Crate,60+Index*50)).ToArray();
        Session.Step(40);
        return Bodies;
    }
    private static string Text(Session Session,Entity Water,Entity[]Bodies,Logical.Vector3 Origin=default)=>Session.WaterDigest(Water)+string.Concat(Bodies.Select(Body=>Session.BodyText(Body,Origin)));
    private static void Resume(SortedDictionary<string,object>Measures){
        using Session Session=new();
        var Bodies=Splash(Session,default,out var Water);
        WorldCellId Cell=new(StableId.New());
        foreach(var Entity in Session.All){ Session.World.AttachToCell(Cell,new PersistentEntityId(StableId.New()),Entity); }
        Session.Step(5);
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        List<string>Expected=[];
        Session.Step(120,()=>Expected.Add(Text(Session,Water,Bodies)));
        Measures["restored"]=Session.World.RestoreSnapshot(Saved).Succeeded;
        var (Different,Index)=(0,0);
        Session.Step(120,()=>{
            if(Text(Session,Water,Bodies)!=Expected[Index++]){ Different++; }
        });
        Measures["resumeDifferentTicks"]=Different;
        Measures["resumeDistinctTicks"]=Expected.Distinct().Count();
    }
    private static void Far(SortedDictionary<string,object>Measures){
        var Near=Travel(default);
        var Away=Travel(new(LogicalScalar.FromInt64(1L<<45)+LogicalScalar.FromRatio(1,8),LogicalScalar.FromInt64(-(1L<<44))+LogicalScalar.FromRatio(3,8),1L<<46));
        Measures["farSame"]=Near==Away;
        Measures["digest"]=Near;
        static string Travel(Logical.Vector3 Origin){
            using Session Session=new();
            var Bodies=Splash(Session,Origin,out var Water);
            var All=new StringBuilder();
            Session.Step(180,()=>All.Append(Text(Session,Water,Bodies,Origin)));
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(All.ToString())));
        }
    }
    /// <summary>剛体の記録から再生している間も、箱が水を押す力を計算し直すので、水は記録したときと同じになる。</summary>
    private static void Replay(SortedDictionary<string,object>Measures){
        const int Ticks=180;
        SimulationCacheIdentity Identity=new("physics",LogicalScalar.TotalBits.ToString(),60,"waves",PhysicsCacheSerializer.SchemaVersion);
        using MemoryStream Stored=new();
        List<string>Expected=[];
        using(Session Session=new()){
            var Bodies=Splash(Session,default,out var Water);
            using PhysicsCacheStreamWriter Writer=new(Stored,Identity,Ticks);
            Session.Step(Ticks,()=>{
                Session.Host.Physics.Active.WriteCacheFrame(Writer,Session.Tick-1);
                Expected.Add(Text(Session,Water,Bodies));
            });
            Writer.Complete();
        }
        Stored.Position=0;
        using Session Again=new();
        var Copies=Splash(Again,default,out var Same);
        Measures["cacheLoaded"]=Again.Host.Physics.Active.TryLoadCache(Stored,Identity,false,out _);
        var (Different,Index)=(0,0);
        Again.Step(Ticks,()=>{
            if(Text(Again,Same,Copies)!=Expected[Index++]){ Different++; }
        });
        Measures["cacheDifferentTicks"]=Different;
        Measures["cachePlaying"]=Again.Host.Physics.Active.CacheState==PhysicsCachePlaybackState.Playing;
    }
}
