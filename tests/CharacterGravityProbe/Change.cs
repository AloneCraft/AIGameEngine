using System.Text.Json.Nodes;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Core;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Character;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
using CSharpGameEngine.World;
namespace CharacterGravityProbe;
/// <summary>立っている途中で重力を変えたときの傾き方と、無重力、物ごとの切り替え、保存と再開、並列数、遠い場所を確かめる。</summary>
internal static class Change {
    private static readonly LogicalScalar Half=LogicalScalar.FromRatio(1,2);
    private static readonly string EventHash=new('0',64);
    private static readonly WorldCellId Cell=new(StableId.Parse("00000000-0000-5000-8000-000000000081"));

    [ExternalNumericAdapter]
    internal static JsonObject Turning(){
        var Result=new JsonObject();
        (Result["turnTicks"],Result["turnBodyStepDegrees"],Result["turnCameraStepDegrees"],Result["turnLands"],Result["turnFacingDegrees"])=Values(Flip(new(1,0,0),360));
        (Result["slowTicks"],_,_,_,_)=Values(Flip(new(1,0,0),90));
        (Result["instantTicks"],_,_,_,_)=Values(Flip(new(1,0,0),0));
        // ちょうど反対になっても、体の向きを変えずに横へ回る
        (Result["oppositeTicks"],Result["oppositeBodyStepDegrees"],_,Result["oppositeLands"],Result["oppositeFacingDegrees"])=Values(Flip(new(0,1,0),360));
        Weightless(Result);
        Response(Result);
        Speeds(Result);
        return Result;

        static (JsonNode,JsonNode,JsonNode,JsonNode,JsonNode) Values((int Ticks,double Body,double Camera,bool Lands,double Facing) Given)=>(Given.Ticks,Given.Body,Given.Camera,Given.Lands,Given.Facing);
    }

    /// <summary>幅 8 m の部屋で、下向きの重力を <paramref name="Pull"/> の向きへ変える。上が新しい向きになるまでのティック数を返す。</summary>
    [ExternalNumericAdapter]
    private static (int Ticks,double BodyStep,double CameraStep,bool Lands,double FacingChange) Flip(Logical.Vector3 Pull,int Rate){
        using Session Session=new();
        foreach(var Axis in new Logical.Vector3[]{new(1,0,0),new(-1,0,0),new(0,1,0),new(0,-1,0)}){Session.Solid(Axis*14,LogicalQuaternion.Identity,new Collider{HalfExtents=new(10,10,10)});}
        var Source=Session.World.Create(Planet.At(default),new GravitySource{Shape=GravityShape.Direction});
        var Hero=Session.Hero(default,CharacterMotor.FacingRotation(new(LogicalScalar.FromRatio(3,5),0,LogicalScalar.FromRatio(4,5))),new CharacterMotion{UpTurnRateDegrees=Rate},new ViewAngles{YawDegrees=30,PitchDegrees=-10});
        var Eye=Session.Camera(Hero,new OrbitCamera{Distance=1,Collide=false});
        for(var Tick=0;Tick<60;Tick++){Session.Step();}
        // 一方向の源の下は-U。それを Pull へ向ける
        Session.Require(LogicalQuaternion.TryCreateAxisAngle(Pull.U.IsZero?new(0,0,1):new(1,0,0),LogicalMath.Pi*(Pull.U.IsZero?90:180)/180,out var Turn));
        Session.Set(Source,Planet.At(default) with{Rotation=Turn});
        var Facing=Session.Moving(Hero).Facing;
        var Body=Session.Place(Hero).Rotation;
        var Look=Session.Eye(Hero,Eye).Rotation;
        var (Ticks,BodyStep,CameraStep)=(0,0.0,0.0);
        for(var Tick=1;Tick<=240;Tick++){
            Session.Step();
            var Now=Session.Place(Hero).Rotation;
            var Seen=Session.Eye(Hero,Eye).Rotation;
            BodyStep=Math.Max(BodyStep,Largest(Body,Now));
            CameraStep=Math.Max(CameraStep,Largest(Look,Seen));
            (Body,Look)=(Now,Seen);
            if(Ticks==0&&Planet.Degrees(Planet.Turn(Now,Logical.Vector3.UnitU),-Pull)<1e-9){Ticks=Tick;}
        }
        return (Ticks,BodyStep,CameraStep,Session.Moving(Hero).OnGround&&Heard.Lands==2,Planet.Degrees(Facing,Session.Moving(Hero).Facing));
    }

    [ExternalNumericAdapter]
    private static double Largest(LogicalQuaternion Before,LogicalQuaternion After)=>
        new Logical.Vector3[]{new(1,0,0),new(0,1,0),new(0,0,1)}.Max(Axis=>Planet.Degrees(Planet.Turn(Before,Axis),Planet.Turn(After,Axis)));

    /// <summary>無重力では、最後の上と速さを保つ。源の外で跳び出したままになる。</summary>
    [ExternalNumericAdapter]
    private static void Weightless(JsonObject Result){
        using Session Session=new();
        Session.World.Create(Planet.At(default),new GravitySettings{Method=GravityMethod.SourcesOnly});
        Session.Solid(new(0,0,0),LogicalQuaternion.Identity,new Collider{Shape=ColliderShape.Sphere,Radius=20});
        Session.World.Create(Planet.At(default),new GravitySource{SurfaceRadius=20,Area=GravityArea.Sphere,AreaRadius=22});
        var Hero=Session.Hero(new(21,0,0),LogicalQuaternion.Identity,new CharacterMotion{JumpSpeed=20,AirBraking=0},new ViewAngles());
        for(var Tick=0;Tick<60;Tick++){Session.Step();}
        Session.Set(Hero,Session.Intent(Hero) with{JumpRequested=true});
        for(var Tick=0;Tick<30;Tick++){Session.Step();}
        var Before=Session.Moving(Hero);
        for(var Tick=0;Tick<120;Tick++){Session.Step();}
        var After=Session.Moving(Hero);
        Result["weightlessLeaningDegrees"]=Planet.Degrees(Planet.Turn(Session.Place(Hero).Rotation,Logical.Vector3.UnitU),new(1,0,0));
        Result["weightlessSpeedChange"]=Planet.Length(After.Velocity-Before.Velocity);
        Result["weightlessSpeed"]=Planet.Length(After.Velocity);
    }

    /// <summary>「標準の重力のまま」の人は、源があっても、源の無い場面と最後の桁まで同じに動く。途中で値を変えると、次のティックから従う。</summary>
    [ExternalNumericAdapter]
    private static void Response(JsonObject Result){
        List<string> Run(bool Pulled,GravityResponse Response){
            using Session Session=new();
            Session.Solid(new(0,-1,0),LogicalQuaternion.Identity,new Collider{HalfExtents=new(50,1,50)});
            if(Pulled){Session.World.Create(Planet.At(new(30,10,0)),new GravitySource{SurfaceRadius=20});}
            var Hero=Session.Hero(new(0,3,0),LogicalQuaternion.Identity,new CharacterMotion{GravityResponse=Response},new ViewAngles());
            List<string> Path=[];
            for(var Tick=0;Tick<120;Tick++){
                Session.Set(Hero,Session.Intent(Hero) with{Direction=new(Half,0,Half),JumpRequested=Tick==80});
                Session.Step();
                Path.Add(Session.Written(Hero)+Session.Moving(Hero).Velocity);
            }
            return Path;
        }
        var Alone=Run(false,GravityResponse.Local);
        Result["uniformDifferentTicks"]=Alone.Zip(Run(true,GravityResponse.Uniform)).Count(static Pair=>Pair.First!=Pair.Second);
        Result["localSameTicks"]=Alone.Zip(Run(true,GravityResponse.Local)).Count(static Pair=>Pair.First==Pair.Second);
        using Session Session=new();
        Session.World.Create(Planet.At(default),new GravitySource{Shape=GravityShape.Direction,Acceleration=-6});
        var Flier=Session.Hero(default,LogicalQuaternion.Identity,new CharacterMotion{GravityResponse=GravityResponse.Uniform,AirBraking=0},new ViewAngles());
        for(var Tick=0;Tick<10;Tick++){Session.Step();}
        var Before=Session.Moving(Flier).Velocity;
        Session.Set(Flier,Session.Settings(Flier) with{GravityResponse=GravityResponse.Local});
        Session.Step();
        Result["responseChangeError"]=Math.Abs(Planet.Length(Session.Moving(Flier).Velocity-Before)-6.0/60);
        Result["responseChangeRises"]=Session.Moving(Flier).Velocity.U>Before.U;
    }

    /// <summary>重力の向きが変わったとき、歩く速さは足の下の面に沿って向きを変え、大きさを保つ。空中の速さは、新しい重力が加えた分しか変わらない。</summary>
    [ExternalNumericAdapter]
    private static void Speeds(JsonObject Result){
        Session.Require(LogicalQuaternion.TryCreateAxisAngle(new(0,0,1),LogicalMath.Pi*30/180,out var Lean));
        using(Session Session=new()){
            Session.Solid(new(0,-1,0),LogicalQuaternion.Identity,new Collider{HalfExtents=new(50,1,50)});
            var Source=Session.World.Create(Planet.At(default),new GravitySource{Shape=GravityShape.Direction});
            var Walker=Session.Hero(new(0,1,0),LogicalQuaternion.Identity,new CharacterMotion{WalkSpeed=4,UpTurnRateDegrees=0},new ViewAngles());
            for(var Tick=0;Tick<60;Tick++){
                Session.Set(Walker,Session.Intent(Walker) with{Direction=new(1,0,0)});
                Session.Step();
            }
            // 登れる角度だけ重力を傾けるので、歩き続ける
            Session.Set(Source,Planet.At(default) with{Rotation=Lean});
            Session.Set(Walker,Session.Intent(Walker) with{Direction=Planet.Turn(Lean,new(1,0,0))});
            Session.Step();
            var Moving=Session.Moving(Walker);
            Result["walkingTurnGround"]=Moving.OnGround;
            Result["walkingTurnSpeedError"]=Planet.Length(Moving.Velocity-Planet.Turn(Lean,new(4,0,0)));
        }
        using(Session Session=new()){
            var Flier=Session.Hero(default,LogicalQuaternion.Identity,new CharacterMotion{AirBraking=0},new ViewAngles());
            for(var Tick=0;Tick<30;Tick++){Session.Step();}
            var Before=Session.Moving(Flier).Velocity;
            Session.World.Create(Planet.At(default) with{Rotation=Lean},new GravitySource{Shape=GravityShape.Direction,Acceleration=6});
            for(var Tick=0;Tick<3;Tick++){Session.Step();}
            Result["airTurnSpeedError"]=Planet.Length(Session.Moving(Flier).Velocity-Before-Planet.Turn(Lean,new(0,-LogicalScalar.FromRatio(3,10),0)));
        }
    }

    internal static JsonObject Same(){
        var Result=new JsonObject();
        Snapshot(Result);
        Far(Result);
        Workers(Result);
        return Result;
    }

    /// <summary>球の上を歩いて跳び、途中で源を動かす。傾いている途中で保存して戻し、続けて動かした結果と比べる。</summary>
    [ExternalNumericAdapter]
    private static void Snapshot(JsonObject Result){
        using Session Session=new();
        var Hero=Planet.Place(Session,default,new(2,-1,1),new CharacterMotion{UpTurnRateDegrees=60},new ViewAngles{YawDegrees=70});
        var Second=Session.World.Create(Planet.At(new(0,60,0)),new GravitySource{SurfaceRadius=20,Priority=-1});
        Keep(1,Hero);
        Keep(2,Second);
        byte[] Saved=[];
        List<string> Continued=[],Resumed=[];
        for(var Tick=1;Tick<=240;Tick++){
            Play(Tick);
            if(Tick==110){Saved=Session.World.CaptureSnapshot(1,EventHash);}
            if(Tick>110){Continued.Add(Now());}
        }
        Result["snapshotRestored"]=Session.World.RestoreSnapshot(Saved).Succeeded;
        for(var Tick=111;Tick<=240;Tick++){
            Play(Tick);
            Resumed.Add(Now());
        }
        Result["snapshotTicks"]=Resumed.Count;
        Result["snapshotDifferentTicks"]=Continued.Zip(Resumed).Count(static Pair=>Pair.First!=Pair.Second);

        void Keep(int Number,Entity Entity)=>Session.World.AttachToCell(Cell,new PersistentEntityId(StableId.Parse($"00000000-0000-5000-8000-0000000001{Number:00}")),Entity);
        string Now()=>Session.Written(Hero)+"|"+Session.Moving(Hero).Velocity+Session.Moving(Hero).Facing+Session.Moving(Hero).Up+PlayerControl.ControlRotation(Session.View(Hero));
        void Play(int Tick){
            // 100 で別の源へ切り替わり、傾き終わる前に保存する
            if(Tick==100){Session.Set(Second,new GravitySource{SurfaceRadius=20,Priority=1});}
            Session.Set(Hero,Session.Intent(Hero) with{Direction=Session.View(Hero).Planar(new(0.5f,1)),JumpRequested=Tick%60==20});
            Session.Step();
        }
    }

    /// <summary>原点から遠い場所でも、球との位置の関係が最後の桁まで同じになる。</summary>
    private static void Far(JsonObject Result){
        List<string> Run(Logical.Vector3 Center){
            using Session Session=new();
            var Hero=Planet.Place(Session,Center,new(-1,-2,1),new CharacterMotion(),new ViewAngles{YawDegrees=10});
            List<string> Path=[];
            for(var Tick=0;Tick<240;Tick++){
                Session.Set(Hero,Session.Intent(Hero) with{Direction=Session.View(Hero).Planar(new(1,1)),JumpRequested=Tick%90==80});
                Session.Step();
                Path.Add((Session.Place(Hero).Position-Center)+"|"+Session.Place(Hero).Rotation+Session.Moving(Hero).Velocity);
            }
            return Path;
        }
        var Near=Run(default);
        var Different=0;
        foreach(var Center in new Logical.Vector3[]{new(1_000_000,-2_000_000,3_000_000),new(150_000_000_000,7,-150_000_000_000)}){
            Different+=Near.Zip(Run(Center)).Count(static Pair=>Pair.First!=Pair.Second);
        }
        Result["farTicks"]=Near.Count*2;
        Result["farDifferentTicks"]=Different;
    }

    /// <summary>球の上で、転がる物に当たりながら歩く。物理を 1 本と 8 本のスレッドで動かして比べる。</summary>
    private static void Workers(JsonObject Result){
        List<string> Run(int Workers){
            DeterministicPhysicsWorld World=new(Workers);
            Add(1,new Collider{Shape=ColliderShape.Sphere,Radius=20},null,default);
            for(var Index=0;Index<60;Index++){
                Add(Index+2,new Collider{Shape=ColliderShape.Sphere,Radius=Half},new RigidBody{Mass=1},new(21+Index/12,Index%4*2-3,Index%12*2-11));
            }
            CharacterMotor Motor=new(World);
            CharacterMotionState State=new();
            Logical.Vector3 Position=new(0,21,0);
            List<string> Path=[];
            for(var Tick=1;Tick<=240;Tick++){
                World.Gravity.Begin(GravityMethod.Automatic);
                Session.Require(World.Gravity.Add(1,new GravitySource{SurfaceRadius=20},default,LogicalQuaternion.Identity) is null);
                World.Step((ulong)Tick);
                MoveIntent Intent=new();
                Intent.MoveTo(new(20,0,0));
                Intent.Steer(new CharacterMotion(),Position,State.Tilt);
                Motor.Step(new CharacterMotion(),ref Position,ref State,ref Intent,LogicalScalar.FromRatio(1,60));
                Path.Add(Position+"|"+State.Velocity+State.Up+World.ComputeStateHash());
            }
            World.ReleaseWorkers();
            return Path;

            void Add(int Id,Collider Shape,RigidBody? Body,Logical.Vector3 Place)=>
                Session.Require(World.Upsert(new(new Entity(Id,1),(ulong)Id,Shape,Body,Place,LogicalQuaternion.Identity,PhysicsVelocity.Zero))==PhysicsUpdateStatus.Success);
        }
        var Single=Run(1);
        Result["workerTicks"]=Single.Count;
        Result["workerDifferentTicks"]=Single.Zip(Run(8)).Count(static Pair=>Pair.First!=Pair.Second);
    }
}
