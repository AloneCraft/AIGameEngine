using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Core;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Generated;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
using CSharpGameEngine.Vehicles;
using CSharpGameEngine.World;
using Orbit=CSharpGameEngine.Runtime.Physics.Physics<CSharpGameEngine.Numerics.LogicalScalar>;
namespace GravityWorldProbe;
/// <summary>試験で作る部品の組み合わせを宣言する。</summary>
internal struct ProbeEntities:ISystem {
    public void Spawn(ref Transform Transform){}
    public void Spawn(ref Transform Transform,ref Collider Collider){}
    public void Spawn(ref Transform Transform,ref Collider Collider,ref RigidBody Body,ref PhysicsRotation Rotation,ref PhysicsVelocity Velocity){}
    public void Spawn(ref Transform Transform,ref Collider Collider,ref RigidBody Body,ref PhysicsRotation Rotation,ref PhysicsVelocity Velocity,ref Vehicle Vehicle,ref VehicleState State,ref VehicleIntent Intent){}
    public void Spawn(ref Transform Transform,ref GravitySource Source){}
    public void Spawn(ref Transform Transform,ref GravitySource Source,ref Parent Parent){}
    public void Spawn(ref Transform Transform,ref GravitySettings Settings){}
}
/// <summary>
/// 部品を置く、変える、消すことが、生成したシステムの順番どおりに剛体と乗り物へ届くことを確かめる。
/// 測った値を <c>{"measures":{名前:値}}</c> で書く。合否は進行役（tools/EngineHarness）が決める。
/// </summary>
internal static class Probe {
    private const int TickRate=60;
    private static readonly LogicalScalar Delta=LogicalScalar.FromSingle(1f/TickRate);
    private static readonly LogicalScalar Half=LogicalScalar.FromRatio(1,2);
    private static readonly LogicalScalar Standard=GravityQuery.RestingStrength;
    private static readonly string EventHash=new('0',64);
    private static readonly ReferenceFrameId Root=ReferenceFrameId.Root;
    private static readonly ReferenceFrameId Turned=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000071");
    private static readonly ReferenceFrameId Stretched=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000072");
    private static readonly ReferenceFrameId Orbiting=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000073");
    private static readonly WorldCellId Cell=new(StableId.Parse("00000000-0000-5000-8000-000000000081"));
    private static readonly List<string> Failures=[];
    private static int Checks;
    private static int Main(string[] Arguments){
        if(Arguments is not [var Output]){
            Console.Error.WriteLine("使い方: GravityWorldProbe 出力ファイル");
            return 2;
        }
        Run("方法を切り替える",Methods);
        Run("源を置く、変える、消す",Sources);
        Run("休んでいる物",Resting);
        Run("親の付いた源",Parented);
        Run("座標枠",Frames);
        Run("座標枠の移動",Transfer);
        Run("保存からの再開",Snapshot);
        Run("軌道の保存からの再開",Checkpoint);
        Run("物理の記録と再生",Cache);
        Run("乗り物",Car);
        Run("置く順番",Order);
        var Text=new JsonObject{["measures"]=new JsonObject{["checks"]=Checks,["failures"]=new JsonArray(Failures.Select(static Item=>(JsonNode)Item).ToArray())}}
            .ToJsonString(new JsonSerializerOptions{WriteIndented=true,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
        File.WriteAllText(Output,Text);
        Console.WriteLine(Text);
        return 0;
    }
    private static void Run(string Name,Action Body){
        try{Body();}
        catch(Exception Problem) when(Problem is InvalidOperationException or ArgumentException or OverflowException or KeyNotFoundException){Failures.Add(Name+"："+Problem.Message);}
    }
    private static void Check(bool Condition,string Message){
        Checks++;
        if(!Condition){Failures.Add(Message);}
    }

    private static GravitySource Directed(LogicalScalar Strength)=>new(){Shape=GravityShape.Direction,Acceleration=Strength};

    /// <summary>落ちている途中で、座標枠の全体と、物ごとの値を切り替える。速さを最後の桁まで比べる。</summary>
    private static void Methods(){
        using Session Session=new();
        var Settings=Session.World.Create(At(0,0,0),new GravitySettings());
        var Room=Session.World.Create(At(0,0,0),Directed(2) with{Area=GravityArea.Sphere,AreaRadius=500});
        var Follows=Session.Ball(At(0,100,0));
        var Keeps=Session.Ball(At(5,100,0),GravityResponse.Uniform);
        var Outside=Session.Ball(At(0,5000,0));
        LogicalScalar FollowSpeed=0,KeepSpeed=0,OutsideSpeed=0;
        foreach(var Method in new[]{GravityMethod.Automatic,GravityMethod.UniformOnly,GravityMethod.SourcesOnly,GravityMethod.Automatic}){
            Session.Set(Settings,new GravitySettings{Method=Method});
            for(var Tick=1;Tick<=10;Tick++){
                Session.Step();
                LogicalScalar Inner=2,Outer=Standard;
                if(Method==GravityMethod.UniformOnly){Inner=Standard;}
                if(Method==GravityMethod.SourcesOnly){Outer=0;}
                FollowSpeed-=Inner*Delta;
                KeepSpeed-=Standard*Delta;
                OutsideSpeed-=Outer*Delta;
                Check(Session.Speed(Follows)==new Logical.Vector3(0,FollowSpeed,0),$"方法 {Method} の {Tick}：範囲の中の物の速さが違う");
                Check(Session.Speed(Keeps)==new Logical.Vector3(0,KeepSpeed,0),$"方法 {Method} の {Tick}：標準の重力のままの物の速さが違う");
                Check(Session.Speed(Outside)==new Logical.Vector3(0,OutsideSpeed,0),$"方法 {Method} の {Tick}：範囲の外の物の速さが違う");
            }
        }
        // 物ごとの値も、次のティックから効く
        Session.Respond(Follows,GravityResponse.Uniform);
        Session.Respond(Keeps,GravityResponse.Local);
        Session.Step();
        Check(Session.Speed(Follows).U==FollowSpeed-Standard*Delta,"物ごとの値を「標準のまま」へ変えても効かない");
        Check(Session.Speed(Keeps).U==KeepSpeed-2*Delta,"物ごとの値を「場所に合わせる」へ変えても効かない");
        // 設定と源の Entity を消すと、標準の重力へ戻る
        FollowSpeed=Session.Speed(Follows).U;
        KeepSpeed=Session.Speed(Keeps).U;
        Session.World.Destroy(Settings);
        Session.World.Destroy(Room);
        Session.Step();
        Check(Session.Speed(Keeps).U==KeepSpeed-Standard*Delta,"設定と源を消しても、標準の重力へ戻らない");
    }

    private static void Sources(){
        using Session Session=new();
        var Body=Session.Ball(At(0,0,0));
        LogicalScalar Speed=0;
        void Expect(LogicalScalar Pull,string Message){
            Session.Step();
            Speed-=Pull*Delta;
            Check(Session.Speed(Body)==new Logical.Vector3(0,Speed,0),Message);
        }
        Expect(Standard,"源が無いときの重力が違う");
        var Source=Session.World.Create(At(0,0,0),Directed(3));
        Expect(3,"置いた源が次のティックから効かない");
        Session.Set(Source,Directed(5));
        Expect(5,"変えた強さが効かない");
        Session.Set(Source,Directed(5) with{Enabled=false});
        Expect(Standard,"切った源が効いている");
        Session.Set(Source,Directed(5));
        Session.World.SetComponentEnabled(Source,EcsComponentType.GravitySource,false);
        Expect(Standard,"無効にした部品が効いている");
        Session.World.SetComponentEnabled(Source,EcsComponentType.GravitySource,true);
        Expect(5,"有効に戻した部品が効かない");
        var Magnet=Session.World.Create(At(0,0,0),Directed(1) with{Mode=GravityMode.Add});
        Expect(6,"足す源が効かない");
        Session.World.Destroy(Magnet);
        // 使えない値の源は効かず、理由を調べられる
        Session.Set(Source,Directed(5) with{BlendDistance=-1});
        Expect(Standard,"使えない値の源が効いている");
        Check(Session.Host.TryGetPhysicsSyncFailure(Source,out var Reason)&&Reason==PhysicsFaultType.InvalidShape,"使えない値の理由が出ない");
        Session.Set(Source,Directed(5));
        Expect(5,"直した源が効かない");
        Check(!Session.Host.TryGetPhysicsSyncFailure(Source,out _),"直した後も、理由が残っている");
        // 中心へ引く源を、物の横に置く
        Session.World.Destroy(Source);
        Session.Set(Body,new RigidBody{GravityResponse=GravityResponse.Local});
        var Planet=Session.World.Create(At(200,0,0),new GravitySource{Acceleration=8,SurfaceRadius=100});
        Session.Step();
        var Pulled=Session.Speed(Body).R/Delta;
        Check(Pulled>LogicalScalar.FromRatio(1999,1000)&&Pulled<LogicalScalar.FromRatio(2001,1000),"中心へ引く源の向きか強さが違う");
        // 物は前のティックで少し動いている。今の場所の真ん前へ源を動かすと、前へ 2 m/s² だけ引かれる
        var Place=Session.Place(Body);
        Session.Set(Planet,At(Place.R,Place.U,Place.F+200));
        var Before=Session.Speed(Body);
        Session.Step();
        Check(Session.Speed(Body)-Before==new Logical.Vector3(0,0,2*Delta),"動かした源の場所が効かない");
    }

    /// <summary>床で休んでいる物は、ここの重力が変わったティックに起き、変わらなければ休み続ける。</summary>
    private static void Resting(){
        void Case(string Name,Func<Session,Entity> Place,Action<Session,Entity> Change,bool Wakes,GravityResponse Response=GravityResponse.Local){
            using Session Session=new();
            Session.Floor();
            var Other=Place(Session);
            var Body=Session.Ball(At(0,Half,0),Response);
            Check(Session.Rest(Body),Name+"：休まない");
            for(var Tick=0;Tick<30;Tick++){Session.Step();}
            Check(Session.Sleeping(Body),Name+"：変えないのに起きた");
            Change(Session,Other);
            Session.Step();
            Check(Session.Sleeping(Body)!=Wakes,Name);
        }
        Case("源を置く",static Session=>default,static (Session,_)=>Session.World.Create(At(0,0,0),Directed(-1)),true);
        Case("源を消す",static Session=>Session.World.Create(At(0,0,0),Directed(5)),static (Session,Source)=>Session.World.Destroy(Source),true);
        Case("源を動かす",static Session=>Session.World.Create(At(50,0,0),Directed(5) with{Area=GravityArea.Sphere}),static (Session,Source)=>Session.Set(Source,At(0,0,0)),true);
        Case("ここに効かない源を動かす",static Session=>Session.World.Create(At(50,0,0),Directed(5) with{Area=GravityArea.Sphere}),static (Session,Source)=>Session.Set(Source,At(60,0,0)),false);
        Case("方法を変える",static Session=>Session.World.Create(At(0,0,0),new GravitySettings()),static (Session,Settings)=>Session.Set(Settings,new GravitySettings{Method=GravityMethod.SourcesOnly}),true);
        Case("標準のままの物は起きない",static Session=>Session.World.Create(At(0,0,0),new GravitySettings()),static (Session,Settings)=>Session.Set(Settings,new GravitySettings{Method=GravityMethod.SourcesOnly}),false,GravityResponse.Uniform);
    }

    private static void Parented(){
        using Session Session=new();
        var Ship=Session.World.Create(At(1000,0,0));
        var Source=Session.World.Create(At(0,3,0),Directed(4) with{Area=GravityArea.Box,AreaHalfExtents=new(5,5,5)},new Parent{Value=Ship});
        var Body=Session.Ball(At(1000,0,0));
        Session.Step();
        Check(Session.Speed(Body)==new Logical.Vector3(0,-4*Delta,0),"親の場所が源に届かない");
        // 親を右へ倒すと、源の下は左か右になる
        Check(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitF,LogicalMath.Pi/2,out var Side),"回転を作れない");
        Session.Set(Ship,At(1000,0,0) with{Rotation=Side});
        var Before=Session.Speed(Body);
        Session.Step();
        Near(Session.Speed(Body)-Before,new Logical.Vector3(4*Delta,0,0),"親の向きが源に届かない");
        Session.Set(Ship,At(0,0,0));
        Before=Session.Speed(Body);
        Session.Step();
        Check(Session.Speed(Body)==Before-new Logical.Vector3(0,Standard*Delta,0),"親と一緒に離れた源が、まだ効いている");
    }

    /// <summary>回っている座標枠の中と外で、源が向きと場所を直されて効く。方法は、物がいる座標枠の設定に従う。</summary>
    private static void Frames(){
        using Session Session=new();
        Check(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitF,LogicalMath.Pi/2,out var Side),"回転を作れない");
        Session.Host.ReferenceFrames.Add(Turned,Root,new(new(100,0,0),Side,Logical.Vector3.One));
        Session.Host.ReferenceFrames.Add(Stretched,Root,new(new(-100,0,0),LogicalQuaternion.Identity,new(2,2,2)));
        Check(Session.Host.ReferenceFrames.TryInitialize(out _,out var Problem),"座標枠を作れない："+Problem.Message);
        Session.Host.Physics.ConfigureFrameSubsteps(Turned,1);
        var Outer=Session.Ball(At(0,0,0));
        var Inner=Session.Ball(At(0,0,0) with{Frame=Turned});
        // 座標枠の中の「下」は、外から見ると横（+R）
        var Source=Session.World.Create(At(0,0,0) with{Frame=Turned},Directed(2));
        Session.Step();
        Near(Session.Speed(Outer),new Logical.Vector3(2*Delta,0,0),"回った座標枠の一方向の源が、外の物に正しく効かない");
        Check(Session.Speed(Inner)==new Logical.Vector3(0,-2*Delta,0),"回った座標枠の中の物に、同じ枠の源が正しく効かない");
        // 外の源の中心へ、中の物が引かれる。外で上 10 m は、枠の中では右 10 m になる
        Session.World.Destroy(Source);
        Session.World.Create(At(100,10,0),new GravitySource{Acceleration=3,SurfaceRadius=10});
        var Before=Session.Speed(Inner);
        var Place=Session.Place(Inner);
        Session.Step();
        var Change=(Session.Speed(Inner)-Before)/Delta;
        Check(Change.R>LogicalScalar.FromRatio(299,100)&&Change.R<LogicalScalar.FromRatio(301,100),$"外の源が、回った座標枠の中の物を正しい向きへ引かない：{Change} 場所 {Place}");
        // 座標枠ごとの方法
        Session.World.Create(At(0,0,0) with{Frame=Turned},new GravitySettings{Method=GravityMethod.UniformOnly});
        Before=Session.Speed(Inner);
        var Outside=Session.Speed(Outer);
        Session.Step();
        Check(Session.Speed(Inner)-Before==new Logical.Vector3(0,-Standard*Delta,0),"座標枠の設定が、その枠の物に効かない");
        Check(Session.Speed(Outer).U>Outside.U,"座標枠の設定が、ほかの枠の物にも効いている");
        // 拡大縮小のある座標枠の源は効かせず、理由を出す
        var Lost=Session.World.Create(At(0,0,0) with{Frame=Stretched},Directed(50) with{Priority=9});
        Outside=Session.Speed(Outer);
        Session.Step();
        Check(Session.Speed(Outer).U>Outside.U,"拡大した座標枠の源が効いている");
        Check(Session.Host.TryGetPhysicsSyncFailure(Lost,out var Reason)&&Reason==PhysicsFaultType.ReferenceFrameMismatch,"拡大した座標枠の源の理由が出ない");
    }

    /// <summary>上の向きが違う座標枠へは、どちらでも標準の重力を使わない物だけが移れる。</summary>
    private static void Transfer(){
        bool Move(GravityMethod Method,GravityResponse Response,GravitySource? Source,out Session Session,out Entity Body){
            Session=new();
            Check(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitF,LogicalMath.Pi/2,out var Side),"回転を作れない");
            Session.Host.ReferenceFrames.Add(Turned,Root,new(new(100,0,0),Side,Logical.Vector3.One));
            Check(Session.Host.ReferenceFrames.TryInitialize(out _,out var Problem),"座標枠を作れない："+Problem.Message);
            Session.Host.Physics.ConfigureFrameSubsteps(Turned,1);
            Session.World.Create(At(0,0,0),new GravitySettings{Method=Method});
            Session.World.Create(At(0,0,0) with{Frame=Turned},new GravitySettings{Method=Method});
            if(Source is { } Given){Session.World.Create(At(0,0,0),Given);}
            Body=Session.Ball(At(0,0,0),Response);
            Session.Step();
            return Session.Host.TryTransferRigidBody(Body,Turned,out _);
        }
        void Case(string Name,bool Moves,GravityMethod Method,GravityResponse Response,GravitySource? Source){
            Check(Move(Method,Response,Source,out var Session,out _)==Moves,Name);
            Session.Dispose();
        }
        Case("標準の重力のまま、傾いた座標枠へ移れてしまう",false,GravityMethod.Automatic,GravityResponse.Local,null);
        Case("無重力なのに、傾いた座標枠へ移れない",true,GravityMethod.SourcesOnly,GravityResponse.Local,null);
        Case("標準の重力のままの物が、傾いた座標枠へ移れてしまう",false,GravityMethod.SourcesOnly,GravityResponse.Uniform,null);
        Case("どこにでも効く源の中なのに、傾いた座標枠へ移れない",true,GravityMethod.Automatic,GravityResponse.Local,Directed(2));
        Case("源の端で標準の重力が混ざるのに、傾いた座標枠へ移れてしまう",false,GravityMethod.Automatic,GravityResponse.Local,Directed(2) with{Area=GravityArea.Sphere,AreaRadius=2,BlendDistance=5});
        // 移った後も、同じ源に引かれ続ける
        Check(Move(GravityMethod.Automatic,GravityResponse.Local,Directed(2),out var Kept,out var Moved),"源の中で移れない");
        using(Kept){
            var Before=Kept.Speed(Moved);
            Kept.Step();
            Near(Kept.Speed(Moved)-Before,new Logical.Vector3(-2*Delta,0,0),"移った後の重力の向きが違う");
        }
    }

    /// <summary>切り替えの途中で ECS を保存し、別の状態へ進めてから戻す。続けて動かした結果と、全部のティックで同じになる。</summary>
    private static void Snapshot(){
        void Script(Session Session,Entity Settings,Entity Source,Entity Body,int Tick){
            if(Tick==20){Session.Set(Settings,new GravitySettings{Method=GravityMethod.SourcesOnly});}
            if(Tick==30){Session.Respond(Body,GravityResponse.Uniform);}
            if(Tick==40){Session.Set(Settings,new GravitySettings{Method=GravityMethod.Automatic});}
            if(Tick==50){Session.Respond(Body,GravityResponse.Local);}
            if(Tick==60){Session.Set(Source,Directed(-7));}
        }
        using Session Session=new();
        var Settings=Session.Keep(1,Session.World.Create(At(0,0,0),new GravitySettings{Method=GravityMethod.UniformOnly}));
        var Source=Session.Keep(2,Session.World.Create(At(0,0,0),Directed(3)));
        var Body=Session.Keep(3,Session.Ball(At(0,100,0)));
        byte[] Saved=[];
        List<(Logical.Vector3,Logical.Vector3)> Continued=[],Resumed=[];
        for(var Tick=1;Tick<=80;Tick++){
            Script(Session,Settings,Source,Body,Tick);
            Session.Step();
            if(Tick==25){Saved=Session.World.CaptureSnapshot(1,EventHash);}
            if(Tick>25){Continued.Add((Session.Place(Body),Session.Speed(Body)));}
        }
        var Result=Session.World.RestoreSnapshot(Saved);
        Check(Result.Succeeded,"保存を戻せない："+Result.Error);
        for(var Tick=26;Tick<=80;Tick++){
            Script(Session,Settings,Source,Body,Tick);
            Session.Step();
            Resumed.Add((Session.Place(Body),Session.Speed(Body)));
        }
        Check(Continued.SequenceEqual(Resumed),"保存から再開した結果が、続けて動かした結果と違う");
        Check(Continued.Distinct().Count()==Continued.Count,"切り替えの検査の物が動いていない");
    }

    /// <summary>
    /// 源の上で休んでいる物を、軌道ごと保存する。保存した直後に源を変えたとき、続けて動かした世界と、新しく読み込んだ世界で、同じティックに起きる。
    /// 変えないときは、どちらも休み続ける。
    /// </summary>
    private static void Checkpoint(){
        foreach(var Changes in new[]{true,false}){
            foreach(var Pull in new[]{Standard,LogicalScalar.FromInt64(4)}){
                using Session Original=new();
                using Session Restored=new();
                var First=Prepare(Original,true);
                for(var Tick=0;Tick<200;Tick++){Original.Step();}
                Check(Original.Sleeping(First.Body),"軌道の保存：休まない");
                var Artifact=Original.Host.CaptureOrbitalCheckpoint(ref Original.State,EventHash);
                var Second=Prepare(Restored,false);
                var Status=Restored.Host.RestoreOrbitalCheckpoint(Artifact,ref Restored.State);
                Check(Status==OrbitalSimulationRestoreStatus.Success,"軌道の保存を戻せない："+Status);
                if(Status!=OrbitalSimulationRestoreStatus.Success){return;}
                for(var Tick=0;Tick<90;Tick++){
                    if(Changes&&Tick==0){
                        Original.Set(First.Source,Directed(-1));
                        Restored.Set(Second.Source,Directed(-1));
                    }
                    Original.Step();
                    Restored.Step();
                    if(Original.Sleeping(First.Body)==Changes){Check(false,$"軌道の保存：重力 {Pull} の {Tick+1}、起き方が違う");break;}
                    if(Original.BodyOf(First.Body)!=Restored.BodyOf(Second.Body)){Check(false,$"軌道の保存：重力 {Pull} の {Tick+1}、再開した世界だけ動きが違う");break;}
                }
                Checks++;

                (Entity Body,Entity Source) Prepare(Session Session,bool Start){
                    Session.Host.ReferenceFrames.Add(Orbiting,Root,FramePose.Identity with{Position=new(100_000_000,0,0)});
                    Check(Session.Host.ReferenceFrames.TryInitialize(out _,out var Problem),"座標枠を作れない："+Problem.Message);
                    Session.Keep(1,Session.Floor());
                    var Source=Session.Keep(2,Session.World.Create(At(0,0,0),Directed(Pull)));
                    var Body=Session.Keep(3,Session.Ball(At(0,Half,0)));
                    var Receiver=Session.Keep(4,Session.World.Create(At(50,50,0),new Collider{Shape=ColliderShape.Sphere},new RigidBody{GravityFactor=0},new PhysicsRotation(),new PhysicsVelocity()));
                    if(Start){
                        Check(OrbitalTimeline.Create([new(1,1,new(100_000_000,0,0),new(new(2,0,0),default))],0,TickRate,60,1,out var Timeline)==OrbitalStepStatus.Success,"軌道を作れない");
                        Session.Host.ConfigureOrbitalTimeline(Timeline!,[new(Root,Receiver,new(Orbiting,0))],ref Session.State);
                    }
                    return (Body,Source);
                }
            }
        }
    }

    /// <summary>方法を切り替えた動きを記録し、再生した結果と比べる。再生から計算へ引き継いだ後も、源を変えると休んでいた物が起きる。</summary>
    private static void Cache(){
        const int Ticks=200;
        var Hash=new string('a',64);
        (Session Session,Entity Settings,Entity Source,Entity Body) Prepare(){
            Session Session=new();
            Session.Floor();
            var Settings=Session.World.Create(At(0,0,0),new GravitySettings());
            var Source=Session.World.Create(At(0,0,0),Directed(5));
            return (Session,Settings,Source,Session.Ball(At(0,2,0)));
        }
        void Script((Session Session,Entity Settings,Entity Source,Entity Body) Game,int Tick){
            if(Tick==10){Game.Session.Set(Game.Settings,new GravitySettings{Method=GravityMethod.SourcesOnly});}
            if(Tick==15){Game.Session.Set(Game.Settings,new GravitySettings{Method=GravityMethod.UniformOnly});}
            if(Tick==20){Game.Session.Set(Game.Settings,new GravitySettings{Method=GravityMethod.Automatic});}
        }
        using MemoryStream Record=new();
        List<PhysicsBodyState> Written=[];
        var Live=Prepare();
        using(Live.Session){
            var Identity=Live.Session.Host.CreatePhysicsCacheIdentity(Hash);
            using PhysicsCacheStreamWriter Writer=new(Record,Identity,Ticks);
            for(var Tick=1;Tick<=Ticks;Tick++){
                Script(Live,Tick);
                var Now=Live.Session.Tick;
                Live.Session.Step();
                Live.Session.Host.WritePhysicsCacheFrame(Writer,Now);
                Written.Add(Live.Session.BodyOf(Live.Body));
            }
            Writer.Complete();
        }
        Check(Written[^1].IsSleeping,"記録：最後に休んでいない");
        foreach(var Changes in new[]{true,false}){
            Record.Position=0;
            var Replay=Prepare();
            using(Replay.Session){
                Check(Replay.Session.Host.TryLoadPhysicsCache(Record,Replay.Session.Host.CreatePhysicsCacheIdentity(Hash),true,out var Error),"記録を読めない："+Error);
                var Same=true;
                for(var Tick=1;Tick<=Ticks;Tick++){
                    Script(Replay,Tick);
                    Replay.Session.Step();
                    Same&=Replay.Session.BodyOf(Replay.Body)==Written[Tick-1];
                }
                Check(Same,"再生した結果が、記録したときと違う");
                Check(Replay.Session.Host.TryHandoffPhysicsCache(Replay.Session.Tick),"再生から計算へ引き継げない");
                if(Changes){Replay.Session.Set(Replay.Source,Directed(-1));}
                Replay.Session.Step();
                Check(Replay.Session.Sleeping(Replay.Body)!=Changes,"再生から引き継いだ直後の起き方が違う");
            }
        }
    }

    /// <summary>車輪の荷重を「静止の荷重」だけで決める車を、重力が半分の部屋に置く。</summary>
    private static void Car(){
        using Session Session=new();
        Session.Floor();
        var Setup=new VehicleSetup();
        Setup.FrontWheel.WheelLoadRatio=0;
        Setup.RearWheel.WheelLoadRatio=0;
        VehicleWheelMount Wheel(LogicalScalar Right,LogicalScalar Forward,VehicleAxle Axle)=>new(){Position=new(Right,LogicalScalar.FromRatio(-1,4),Forward),Axle=Axle};
        var Mounts=new[]{Wheel(1,1,VehicleAxle.Front),Wheel(-1,1,VehicleAxle.Front),Wheel(1,-1,VehicleAxle.Rear),Wheel(-1,-1,VehicleAxle.Rear)};
        var Car=Session.World.Create(At(0,1,0),new Collider{HalfExtents=new(LogicalScalar.FromRatio(9,10),LogicalScalar.FromRatio(2,5),2)},new RigidBody{Mass=1500},new PhysicsRotation(),new PhysicsVelocity(),
            new Vehicle{Setup=Setup,Wheels=Mounts},new VehicleState(),new VehicleIntent());
        LogicalScalar[] Loads(){
            Check(Session.World.TryGetComponent(Car,out VehicleState State),"車の状態がない");
            return [State.Wheel0.Load,State.Wheel1.Load,State.Wheel2.Load,State.Wheel3.Load];
        }
        void Expect(LogicalScalar Strength,string Name){
            Session.Step();
            foreach(var Load in Loads()){
                // 前後左右が対称なので、ばね上の質量はどの車輪も車体の 1/4
                var Difference=Load-Setup.Mass/4*Strength;
                Check(Difference<LogicalScalar.FromRatio(1,1000)&&Difference>-LogicalScalar.FromRatio(1,1000),$"{Name}：車輪の荷重が {Load} N。{Setup.Mass/4*Strength} N のはず");
            }
        }
        for(var Tick=0;Tick<60;Tick++){Session.Step();}
        Expect(Standard,"標準の重力");
        var Source=Session.World.Create(At(0,0,0),Directed(Standard/2));
        Expect(Standard/2,"重力が半分の部屋");
        Session.Set(Car,Session.Get<RigidBody>(Car) with{GravityResponse=GravityResponse.Uniform});
        Expect(Standard,"標準の重力のままの車");
        Session.Set(Car,Session.Get<RigidBody>(Car) with{GravityResponse=GravityResponse.Local});
        Expect(Standard/2,"場所に合わせる値へ戻した車");
        Session.World.Destroy(Source);
        Expect(Standard,"源を消した後");
    }

    /// <summary>源、設定、物を作る順番を変えても、全部のティックで同じになる。</summary>
    private static void Order(){
        List<(Logical.Vector3,Logical.Vector3)> Play(bool Backward){
            using Session Session=new();
            Action[] Make=[
                ()=>Session.Keep(1,Session.World.Create(At(20,0,0),new GravitySource{Acceleration=5,SurfaceRadius=7,Priority=1,Area=GravityArea.Sphere,AreaRadius=40,BlendDistance=30})),
                ()=>Session.Keep(2,Session.World.Create(At(-20,5,0),new GravitySource{Acceleration=4,SurfaceRadius=9,Priority=1,Area=GravityArea.Sphere,AreaRadius=45,BlendDistance=20})),
                ()=>Session.Keep(3,Session.World.Create(At(0,-20,0),new GravitySource{Acceleration=2,SurfaceRadius=3,Mode=GravityMode.Add})),
                ()=>Session.Keep(4,Session.World.Create(At(0,0,0),new GravitySettings{Method=GravityMethod.SourcesOnly})),
                ()=>Session.Keep(5,Session.World.Create(At(0,0,0),new GravitySettings{Method=GravityMethod.UniformOnly})),
            ];
            foreach(var Item in Backward?Make.Reverse():Make){Item();}
            var Body=Session.Ball(At(0,0,3));
            List<(Logical.Vector3,Logical.Vector3)> Places=[];
            for(var Tick=0;Tick<120;Tick++){
                Session.Step();
                Places.Add((Session.Place(Body),Session.Speed(Body)));
            }
            return Places;
        }
        var Forward=Play(false);
        Check(Forward.SequenceEqual(Play(true)),"作る順番で結果が変わる");
        Check(Forward[^1].Item1.R!=LogicalScalar.Zero,"順番の検査で、源が効いていない");
    }

    private static void Near(Logical.Vector3 Actual,Logical.Vector3 Expected,string Message){
        var Difference=Actual-Expected;
        var Limit=LogicalScalar.ParseInvariant("0.00000000000001");
        Check(Difference.R<Limit&&-Difference.R<Limit&&Difference.U<Limit&&-Difference.U<Limit&&Difference.F<Limit&&-Difference.F<Limit,$"{Message}：{Actual}、{Expected} のはず");
    }
    private static Transform At(LogicalScalar Right,LogicalScalar Up,LogicalScalar Forward)=>new(){Position=new(Right,Up,Forward)};

    /// <summary>1 つの世界。生成したループで 1 ティックずつ進める。</summary>
    private sealed class Session:IDisposable {
        internal readonly EngineHost Host=new();
        internal State State;
        private GeneratedSystemSet Systems;
        internal Session(){
            this.State=this.Host.CreateState();
            this.State.Enabled=true;
            this.State.ExecutionMode=EngineExecutionMode.Runtime;
        }
        internal ref World World=>ref this.Host.World;
        internal ulong Tick=>this.State.FixedTick;
        internal void Step()=>GeneratedGameLoop.RunBakeTick(ref this.State,ref this.Systems,this.Host);
        internal Entity Ball(Transform Transform,GravityResponse Response=GravityResponse.Local)=>
            this.World.Create(Transform,new Collider{Shape=ColliderShape.Sphere,Radius=Half},new RigidBody{GravityResponse=Response},new PhysicsRotation(),new PhysicsVelocity());
        internal Entity Floor()=>this.World.Create(At(0,-1,0),new Collider{HalfExtents=new(500,1,500)});
        internal Entity Keep(int Number,Entity Entity)=>this.World.AttachToCell(Cell,new PersistentEntityId(StableId.Parse($"00000000-0000-5000-8000-0000000001{Number:00}")),Entity);
        internal T Get<T>(Entity Entity) where T:struct{
            if(typeof(T)==typeof(RigidBody)&&this.World.TryGetComponent(Entity,out RigidBody Body)){return (T)(object)Body;}
            throw new InvalidOperationException("部品がない");
        }
        internal void Set(Entity Entity,Transform Value)=>Require(this.World.TrySetComponent(Entity,Value));
        internal void Set(Entity Entity,GravitySource Value)=>Require(this.World.TrySetComponent(Entity,Value));
        internal void Set(Entity Entity,GravitySettings Value)=>Require(this.World.TrySetComponent(Entity,Value));
        internal void Set(Entity Entity,RigidBody Value)=>Require(this.World.TrySetComponent(Entity,Value));
        internal void Respond(Entity Entity,GravityResponse Response)=>this.Set(Entity,this.Get<RigidBody>(Entity) with{GravityResponse=Response});
        internal PhysicsBodyState BodyOf(Entity Entity){
            Require(this.World.TryGetComponent(Entity,out Transform Transform));
            Require(this.Host.Physics.World(Transform.Frame).TryGetBodyState(Entity,out var Body));
            return Body;
        }
        internal Logical.Vector3 Speed(Entity Entity)=>this.BodyOf(Entity).Velocity.Linear;
        internal Logical.Vector3 Place(Entity Entity)=>this.BodyOf(Entity).Position;
        internal bool Sleeping(Entity Entity)=>this.BodyOf(Entity).IsSleeping;
        internal bool Rest(Entity Entity){
            for(var Index=0;Index<300;Index++){
                this.Step();
                if(this.Sleeping(Entity)){return true;}
            }
            return false;
        }
        private static void Require(bool Condition){
            if(!Condition){throw new InvalidOperationException("部品か剛体を読み書きできない");}
        }
        public void Dispose(){
            GeneratedGameLoop.Shutdown(ref this.State,ref this.Systems,this.Host);
            this.Host.Dispose();
        }
    }
}
