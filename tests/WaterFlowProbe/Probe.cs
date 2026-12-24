using System.Security.Cryptography;
using System.Text.Json;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Core;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Generated;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
namespace WaterFlowProbe;
/// <summary>試験で作る部品の組み合わせを宣言する。</summary>
internal struct ProbeEntities:ISystem {
    public void Spawn(ref Transform Transform,ref WaterFlow Flow,ref WaterFlowState State){}
    public void Spawn(ref Transform Transform,ref WaterSource Source){}
    public void Spawn(ref Transform Transform,ref Terrain Terrain,ref TerrainRuntime Runtime){}
}
/// <summary>水を読む入口を、試験から使えるようにする。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
internal struct ProbeFlows:IWorldSystem {
    internal static WaterFlows?Current;
    public void Update(WaterFlows Flows,ref State State)=>Current=Flows;
}
/// <summary>部品を置いただけのゲームで、水が決めたとおりに動くかを測る。合否は決めない。</summary>
internal static class Probe {
    private static readonly string EventHash=new('0',64);
    private static int Main(string[]Args){
        var Measures=new SortedDictionary<string,object>(StringComparer.Ordinal);
        Terrain(Measures);
        Source(Measures);
        Resume(Measures);
        Far(Measures);
        Faults(Measures);
        Picture(Measures);
        var Text=JsonSerializer.Serialize(Measures);
        File.WriteAllText(Args[0],Text);
        Console.WriteLine(Text);
        return 0;
    }
    /// <summary>始めの水は、地形の底から決めた高さまで入る。地形が変わると底も変わるが、水の量は変わらない。</summary>
    private static void Terrain(SortedDictionary<string,object>Measures){
        using Session Session=new();
        var Ground=Session.Ground(default);
        var Hill=Session.Hill(Ground,new(3,0,2),1.5f);
        var Water=Session.Water(new(0,1,0),new(){ StartsWithWater=true,StartLevel=LogicalScalar.FromRatio(-1,4) });
        Session.Step(1);
        var Dry=0;
        var Seen=Session.Picture(Water);
        var Wrong=64*64-Seen.Depth.Length;
        for(var Row=0;Row<Seen.Rows;Row++){
            for(var Column=0;Column<Seen.Columns;Column++){
                // 筆の形は、縁をぼかした盛り。水面は 0.75 m なので、底が低ければその差が深さになる。
                var Height=Brushed(-8f+(Column+0.5f)*0.25f-3f,-8f+(Row+0.5f)*0.25f-2f,1.5f);
                var Expected=MathF.Max(0.75f-Height,0f);
                var Index=Row*Seen.Columns+Column;
                if(MathF.Abs(Seen.Depth[Index]-Expected)>1e-4f||MathF.Abs(Seen.Bed[Index]-(Height-1f))>1e-4f){ Wrong++; }
                if(Expected==0f&&Seen.Depth[Index]==0f){ Dry++; }
            }
        }
        Measures["terrainWrongCells"]=Wrong;
        Measures["terrainDryCells"]=Dry;
        Session.Step(60);
        var Before=Session.Total(Water);
        var Still=Session.Digest(Water);
        Session.World.TrySetComponent(Hill,new Transform { Position=new(-3,0,-2) });
        Session.Step(120);
        Measures["terrainVolumeChange"]=(long)(Session.Total(Water)-Before);
        Measures["terrainMovedWater"]=Session.Digest(Water)!=Still;
    }
    private static float Brushed(float R,float F,float Raise){
        var Rest=Math.Clamp((4f-MathF.Sqrt(R*R+F*F))/(4f*0.6f),0f,1f);
        return Raise*Rest*Rest*(3f-2f*Rest);
    }
    /// <summary>水源は 1 秒に決めた量を足し、吸い込み口は、ある分だけを吸う。上下に重なる範囲では、近いほうへ入る。</summary>
    private static void Source(SortedDictionary<string,object>Measures){
        using Session Session=new();
        var Water=Session.Water(default,new());
        var Above=Session.Water(new(0,10,0),new());
        var Tap=Session.Source(new(1,1,1),LogicalScalar.FromRatio(3,10));
        Session.Step(120);
        // 0.3 m³/s を 2 秒。1 マスは 1/16 m²。
        Measures["sourceVolumeErrorPercent"]=MathF.Abs(Session.Volume(Water)/0.6f-1f)*100f;
        Measures["sourceOtherFloor"]=Session.Volume(Above);
        Session.World.TrySetComponent(Tap,new WaterSource { Rate=-3,Radius=2 });
        var Before=Session.Volume(Water);
        Session.Step(600);
        Measures["drainLeftPercent"]=Percent(Session.Volume(Water),Before);
        Measures["drainNegative"]=Session.Cells(Water).Count(static Depth=>Depth<0);
        // 開いた辺からは出ていき、壁からは出ない。
        var Open=Session.Water(new(100,0,0),new(){ StartsWithWater=true,StartLevel=1,RightEdge=WaterFlowEdge.Open });
        var Closed=Session.Water(new(200,0,0),new(){ StartsWithWater=true,StartLevel=1 });
        Session.Step(1);
        var Full=Session.Total(Closed);
        Session.Step(600);
        Measures["openEdgeLeftPercent"]=Percent(Session.Volume(Open),Session.Volume(Closed));
        Measures["closedEdgeChange"]=(long)(Session.Total(Closed)-Full);
    }
    /// <summary>元の量が無いときは、減っていないとみなす。</summary>
    private static float Percent(float Part,float Whole){
        if(!(Whole>0f)){ return 100f; }
        return Part/Whole*100f;
    }
    /// <summary>流れている途中で保存し、続けた場合と、復元して続けた場合を、毎ティック比べる。</summary>
    private static void Resume(SortedDictionary<string,object>Measures){
        using Session Session=new();
        var Ground=Session.Ground(default);
        Session.Hill(Ground,new(-4,0,0),2f);
        var Water=Session.Water(new(0,0,0),new());
        Session.Source(new(-4,3,0),1);
        Session.Step(90);
        WorldCellId Cell=new(StableId.New());
        foreach(var Entity in Session.All){ Session.World.AttachToCell(Cell,new PersistentEntityId(StableId.New()),Entity); }
        Session.Step(30);
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        var Expected=Enumerable.Range(0,120).Select(_=>{ Session.Step(1);return Session.Digest(Water); }).ToArray();
        var Hash=Session.World.ComputeStateHash();
        var Result=Session.World.RestoreSnapshot(Saved);
        Measures["restored"]=Result.Succeeded;
        var Different=0;
        for(var Tick=0;Tick<Expected.Length;Tick++){
            Session.Step(1);
            if(Session.Digest(Water)!=Expected[Tick]){ Different++; }
        }
        Measures["resumeDifferentTicks"]=Different;
        Measures["resumeSameHash"]=Session.World.ComputeStateHash()==Hash;
        Measures["resumeDistinctTicks"]=Expected.Distinct().Count();
    }
    /// <summary>同じ置き方を、原点の近くと、とても遠い所で動かす。向きを変えた範囲も含める。</summary>
    private static void Far(SortedDictionary<string,object>Measures){
        var Near=Run(default);
        var Away=Run(new(LogicalScalar.FromInt64(1L<<45)+LogicalScalar.FromRatio(1,8),LogicalScalar.FromInt64(-(1L<<44))+LogicalScalar.FromRatio(3,8),1L<<46));
        Measures["farSame"]=Near==Away;
        Measures["digest"]=Near;
        static string Run(Logical.Vector3 Origin){
            using Session Session=new();
            var Ground=Session.Ground(Origin);
            Session.Hill(Ground,new(2,0,1),1f);
            var Water=Session.Water(Origin,new(){ StartsWithWater=true,StartLevel=LogicalScalar.FromRatio(1,3),FrontEdge=WaterFlowEdge.Open });
            // +F へ 90 度回した範囲。
            var Half=LogicalScalar.FromRatio(1,2);
            Session.World.TrySetComponent(Water,new Transform { Position=Origin,Rotation=new LogicalQuaternion(0,1,0,0) });
            Session.Source(Origin+new Logical.Vector3(2,2,1),Half);
            Session.Step(150);
            return Session.Digest(Water);
        }
    }
    /// <summary>計算できない置き方は、動かさずに理由を知らせる。直すと動く。</summary>
    private static void Faults(SortedDictionary<string,object>Measures){
        using Session Session=new();
        var Start=new WaterFlow { StartsWithWater=true,StartLevel=1 };
        var Tilted=Session.Water(default,Start);
        Session.World.TrySetComponent(Tilted,new Transform { Rotation=new LogicalQuaternion(LogicalScalar.FromRatio(3,5),0,0,LogicalScalar.FromRatio(4,5)) });
        var Scaled=Session.Water(new(50,0,0),Start);
        Session.World.TrySetComponent(Scaled,new Transform { Position=new(50,0,0),Scale=new(2,1,1) });
        var Empty=Session.Water(new(100,0,0),Start with { CellSize=0 });
        var Huge=Session.Water(new(150,0,0),Start with { Width=1000000 });
        var Deep=Session.Water(new(200,0,0),Start with { StartLevel=1L<<40 });
        var Good=Session.Water(new(250,0,0),Start);
        Session.Step(3);
        Measures["faults"]=string.Join(",",new[]{ Tilted,Scaled,Empty,Huge,Deep,Good }.Select(Session.Fault));
        Session.World.TrySetComponent(Tilted,new Transform());
        Session.Step(2);
        Measures["faultCleared"]=Session.Fault(Tilted)=="None"&&Session.Volume(Tilted)>255;
    }
    /// <summary>読み取りの写しが、正本と同じ値、同じティック、1 つ前の深さを返すか。</summary>
    private static void Picture(SortedDictionary<string,object>Measures){
        using Session Session=new();
        var Water=Session.Water(new(5,6,7),new(){ Width=4,Length=6 });
        Session.Source(new(5,7,7),1);
        Session.Step(20);
        var Before=Session.Picture(Water).Depth.ToArray();
        Session.Step(1);
        var Seen=Session.Picture(Water);
        var Volume=0f;
        foreach(var Depth in Seen.Depth){ Volume+=Depth/16f; }
        // 真ん中から湧くので、流れは中心から外へ向かい、足すと打ち消し合う。
        var Outward=Seen.SpeedR.Length==16*24&&Seen.SpeedR[12*16+12]>0f&&Seen.SpeedR[12*16+3]<0f&&Seen.SpeedF[18*16+8]>0f&&Seen.SpeedF[5*16+8]<0f;
        Measures["pictureCorrect"]=Seen is{ Columns:16,Rows:24,CellSize:0.25f }&&Seen.Centre==new Logical.Vector3(5,6,7)&&Seen.PreviousDepth.SequenceEqual(Before)&&!Seen.Depth.SequenceEqual(Before)
            &&Seen.Tick+1==Session.Tick&&MathF.Abs(Volume-Session.Volume(Water))<1e-4f&&Outward;
    }
    /// <summary>1 つの世界。生成したループで 1 ティックずつ進める。</summary>
    private sealed class Session:IDisposable {
        internal readonly EngineHost Host=new();
        internal readonly List<Entity>All=[];
        private State State;
        private GeneratedSystemSet Systems;
        internal Session(){
            this.State=this.Host.CreateState();
            this.State.Enabled=true;
            this.State.ExecutionMode=EngineExecutionMode.Runtime;
        }
        internal ref World World=>ref this.Host.World;
        internal ulong Tick=>this.State.FixedTick;
        private Entity Keep(Entity Entity){
            this.All.Add(Entity);
            return Entity;
        }
        internal Entity Ground(Logical.Vector3 Place)=>this.Keep(this.World.Create(new Transform { Position=Place },new Terrain { SizeMeters=64f },new TerrainRuntime()));
        internal Entity Hill(Entity Ground,Logical.Vector3 Place,float Raise)=>this.Keep(this.World.Create(new TerrainBrush { Radius=4f,Raise=Raise },new Transform { Position=Place },new Parent { Value=Ground }));
        internal Entity Water(Logical.Vector3 Place,WaterFlow Flow)=>this.Keep(this.World.Create(new Transform { Position=Place },Flow,new WaterFlowState()));
        internal Entity Source(Logical.Vector3 Place,LogicalScalar Rate)=>this.Keep(this.World.Create(new Transform { Position=Place },new WaterSource { Rate=Rate }));
        internal void Step(int Ticks){
            for(var Index=0;Index<Ticks;Index++){ GeneratedGameLoop.RunBakeTick(ref this.State,ref this.Systems,this.Host); }
        }
        internal WaterFlowPicture Picture(Entity Entity){
            if(ProbeFlows.Current is{ } Flows&&Flows.TryRead(Entity,out var Picture)){ return Picture; }
            return new();
        }
        internal string Fault(Entity Entity)=>this.Host.Physics.Active.TryGetSyncFailure(Entity,out var Failure)?Failure.ToString():"None";
        internal WaterFlowState Saved(Entity Entity)=>this.World.TryGetComponent(Entity,out WaterFlowState State)?State:throw new InvalidOperationException("水の状態がない");
        internal IEnumerable<long>Cells(Entity Entity)=>(this.Saved(Entity).Depth??[]).Select(static Depth=>Depth.Raw.Value);
        internal Int128 Total(Entity Entity)=>this.Cells(Entity).Aggregate((Int128)0,static(Sum,Depth)=>Sum+Depth);
        internal float Volume(Entity Entity)=>(float)this.Total(Entity)/4294967296f/16f;
        internal string Digest(Entity Entity){
            var Saved=this.Saved(Entity);
            using var Hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach(var Series in new[]{ Saved.Depth,Saved.SpeedR,Saved.SpeedF }){
                foreach(var Value in Series??[]){ Hash.AppendData(BitConverter.GetBytes(Value.Raw.Value)); }
            }
            return Convert.ToHexString(Hash.GetHashAndReset());
        }
        public void Dispose(){
            GeneratedGameLoop.Shutdown(ref this.State,ref this.Systems,this.Host);
            this.Host.Dispose();
        }
    }
}
