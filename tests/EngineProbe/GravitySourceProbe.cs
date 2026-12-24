using System.Text.Json.Nodes;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.World;

namespace AIGameEngine.EngineProbe;

/// <summary>重力の源の中で剛体を動かし、数式の答えや、源が無い場面と比べる。</summary>
internal static class GravitySourceProbe{
    private const int TickRate=60;
    private const int ManyWorkers=8;
    private const int SceneTicks=240;

    /// <summary>数式と比べる動き。</summary>
    internal static JsonObject Motion(){
        var Result=new JsonObject();
        Direction(Result);
        SurfaceFall(Result);
        Orbit(Result);
        Edge(Result);
        Overflow(Result);
        return Result;
    }

    /// <summary>横向きの一定の重力。n ティック後の移動は a・dt²・n(n+1)/2 になる。</summary>
    private static void Direction(JsonObject Result){
        const int Ticks=120;
        var World=new DeterministicPhysicsWorld(1);
        Require(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitF,LogicalMath.Pi/2,out var Side));
        Sources(World,GravityMethod.Automatic,(new GravitySource{Shape=GravityShape.Direction,Acceleration=6},default,Side));
        Ball(World,1,default);
        var Largest=0.0;
        for(var Tick=1;Tick<=Ticks;Tick++){
            World.Step((ulong)Tick);
            var Place=State(World,1).Position;
            Largest=Math.Max(Largest,Math.Max(Math.Abs(Number(Place.R)-6.0*Tick*(Tick+1)/2/(TickRate*TickRate)),Math.Max(Math.Abs(Number(Place.U)),Math.Abs(Number(Place.F)))));
        }
        Result["directionErrorMetres"]=Largest;
        Result["directionMetres"]=Number(State(World,1).Position.R);
    }

    /// <summary>表面で 10 m/s²、半径 100 m の球へ、50 m 上から落ちる。</summary>
    private static void SurfaceFall(JsonObject Result){
        const double Surface=10,Radius=100,Start=150;
        var Ratio=Radius/Start;
        var Exact=Math.Sqrt(Start*Start*Start/(2*Surface*Radius*Radius))*(Math.Acos(Math.Sqrt(Ratio))+Math.Sqrt(Ratio*(1-Ratio)));
        var World=new DeterministicPhysicsWorld(1);
        Sources(World,GravityMethod.Automatic,(new GravitySource{Acceleration=10,SurfaceRadius=100},default,LogicalQuaternion.Identity));
        // まっすぐ上ではなく、斜め（3:4:0）から落とす
        Ball(World,1,new(90,120,0));
        var Before=Start;
        var Reached=0.0;
        var Sideways=0.0;
        for(var Tick=1;Tick<=600&&Reached==0;Tick++){
            World.Step((ulong)Tick);
            var Place=State(World,1).Position;
            var Now=Distance(Place);
            Sideways=Math.Max(Sideways,Math.Abs(Number(Place.R)*4-Number(Place.U)*3)/5);
            if(Now<=Radius){Reached=Tick-1+(Before-Radius)/(Before-Now);}
            Before=Now;
        }
        Result["surfaceExactSeconds"]=Exact;
        Result["surfaceErrorTicks"]=Math.Abs(Reached-Exact*TickRate);
        Result["surfaceSidewaysMetres"]=Sideways;
    }

    /// <summary>表面 10 m/s²、半径 100 m の球の周りを、半径 200 m で 10 周する。</summary>
    private static void Orbit(JsonObject Result){
        var World=new DeterministicPhysicsWorld(1);
        Sources(World,GravityMethod.SourcesOnly,(new GravitySource{Acceleration=10,SurfaceRadius=100},default,LogicalQuaternion.Identity));
        Require(LogicalScalar.TrySquareRoot(500,out var Speed));
        Ball(World,1,new(200,0,0),new(){Linear=new(0,0,Speed)});
        var Largest=0.0;
        var Turned=0.0;
        var Angle=0.0;
        var Tick=0;
        for(;Turned<20*Math.PI&&Tick<60_000;){
            World.Step((ulong)++Tick);
            var Place=State(World,1).Position;
            Largest=Math.Max(Largest,Math.Abs(Distance(Place)-200)/200);
            var Next=Math.Atan2(Number(Place.F),Number(Place.R));
            Turned+=Math.IEEERemainder(Next-Angle,2*Math.PI);
            Angle=Next;
        }
        Result["orbitTurns"]=Turned/(2*Math.PI);
        Result["orbitRadiusError"]=Largest;
        Result["orbitSeconds"]=Tick/(double)TickRate;
    }

    /// <summary>
    /// 無重力の部屋の端を、下から上へ通り抜ける。混ぜない場合は 1 ティックで切り替わり、混ぜる場合は幅の中で少しずつ変わる。
    /// 部屋の外では標準の重力、中では 0 になる。
    /// </summary>
    private static void Edge(JsonObject Result){
        foreach(var (Name,Width) in new[]{("sharp",0),("blend",4)}){
            var World=new DeterministicPhysicsWorld(1);
            Sources(World,GravityMethod.Automatic,(new GravitySource{Shape=GravityShape.Direction,Acceleration=0,Area=GravityArea.Box,AreaHalfExtents=new(10,10,10),BlendDistance=Width},default,LogicalQuaternion.Identity));
            Ball(World,1,new(0,-14,0),new(){Linear=new(0,12,0)});
            var Speed=12.0;
            var Largest=0.0;
            var WrongTicks=0;
            var Previous=9.80665;
            var Partial=0;
            for(var Tick=1;Tick<=100;Tick++){
                var Place=Number(State(World,1).Position.U);
                World.Step((ulong)Tick);
                var Now=Number(State(World,1).Velocity.Linear.U);
                var Pull=(Speed-Now)*TickRate;
                Speed=Now;
                var Depth=10-Math.Abs(Place);
                var Expected=9.80665;
                if(Depth>=0){
                    Expected=0;
                    if(Depth<Width){Expected=9.80665*(1-Depth/Width);}
                }
                if(Math.Abs(Pull-Expected)>1e-6){WrongTicks++;}
                if(Expected is >0.001 and <9.8){Partial++;}
                Largest=Math.Max(Largest,Math.Abs(Pull-Previous));
                Previous=Pull;
            }
            Result[Name+"WrongTicks"]=WrongTicks;
            Result[Name+"PartialTicks"]=Partial;
            Result[Name+"LargestStep"]=Largest;
        }
    }

    /// <summary>距離を表せない源は、おかしな値のまま進めずに、壊れたことを知らせる。ほかの物は進める。</summary>
    private static void Overflow(JsonObject Result){
        var World=new DeterministicPhysicsWorld(1);
        Sources(World,GravityMethod.Automatic,(new GravitySource(),new(8_000_000_000_000_000_000,0,0),LogicalQuaternion.Identity));
        Ball(World,1,new(-8_000_000_000_000_000_000,0,0));
        Ball(World,2,default);
        World.Step(1);
        Result["overflowFaults"]=World.Events.Count(static Item=>Item.Type==PhysicsEventType.Fault&&Item.Fault==PhysicsFaultType.NumericOverflow&&Item.First.Id==1);
        Result["allFaults"]=World.Events.Count(static Item=>Item.Type==PhysicsEventType.Fault);
    }

    /// <summary>切り替えと、休み。どれも、全部のティックで比べる。</summary>
    internal static JsonObject Rules(){
        var Result=new JsonObject();
        SameAsWithoutSources(Result);
        PerBody(Result);
        Weightless(Result);
        Switching(Result);
        Resting(Result);
        Far(Result);
        return Result;
    }

    /// <summary>「標準の重力だけ」なら、源を置いても、源が無い場面と全部のティックで同じ。逆に、自動なら動きが変わる。</summary>
    private static void SameAsWithoutSources(JsonObject Result){
        var Plain=Play(1,GravityMethod.Automatic,false,GravityResponse.Local,default);
        Result["uniformOnlyDifferentTick"]=Differ(Plain,Play(1,GravityMethod.UniformOnly,true,GravityResponse.Local,default));
        Result["automaticDiffers"]=Differ(Plain,Play(1,GravityMethod.Automatic,true,GravityResponse.Local,default))>0;
        Result["sceneTicks"]=Plain.Count;
    }

    /// <summary>隣り合う 2 つの物の片方だけを「標準の重力のまま」にする。3 つの方法のどれでも、その物だけが前と同じ動きをする。</summary>
    private static void PerBody(JsonObject Result){
        var Wrong=new JsonArray();
        var Plain=new DeterministicPhysicsWorld(1);
        Ball(Plain,1,new(0,50,0));
        foreach(var Method in Enum.GetValues<GravityMethod>()){
            var World=new DeterministicPhysicsWorld(1);
            // 中では上へ 2 m/s²。3 つ目の物は範囲の外に置く
            Sources(World,Method,(new GravitySource{Shape=GravityShape.Direction,Acceleration=-2,Area=GravityArea.Sphere,AreaRadius=30},new(0,50,0),LogicalQuaternion.Identity));
            Ball(World,1,new(0,50,0),Response:GravityResponse.Uniform);
            Ball(World,2,new(5,50,0));
            Ball(World,3,new(100,50,0));
            var Fresh=new DeterministicPhysicsWorld(1);
            Ball(Fresh,1,new(0,50,0));
            LogicalScalar Inside=2,Outside=-GravityQuery.RestingStrength;
            if(Method==GravityMethod.UniformOnly){Inside=Outside;}
            if(Method==GravityMethod.SourcesOnly){Outside=0;}
            LogicalScalar InsideSpeed=0,OutsideSpeed=0;
            for(var Tick=1;Tick<=60;Tick++){
                World.Step((ulong)Tick);
                Fresh.Step((ulong)Tick);
                InsideSpeed+=Inside*Delta;
                OutsideSpeed+=Outside*Delta;
                if(State(World,1)!=State(Fresh,1)||State(World,2).Velocity.Linear!=new Logical.Vector3(0,InsideSpeed,0)||State(World,3).Velocity.Linear!=new Logical.Vector3(0,OutsideSpeed,0)){
                    Wrong.Add(Method+" の刻み "+Tick);
                    break;
                }
            }
        }
        Result["perBodyWrong"]=Wrong;
    }

    /// <summary>「源だけ」の範囲の外では、速度が最後の桁まで変わらない。</summary>
    private static void Weightless(JsonObject Result){
        var World=new DeterministicPhysicsWorld(1);
        Sources(World,GravityMethod.SourcesOnly,(new GravitySource{Area=GravityArea.Sphere,AreaRadius=3},default,LogicalQuaternion.Identity));
        var Velocity=new Logical.Vector3(1,LogicalScalar.FromRatio(1,7),-2);
        Ball(World,1,new(10,0,0),new(){Linear=Velocity});
        var Changed=0;
        for(var Tick=1;Tick<=600;Tick++){
            World.Step((ulong)Tick);
            if(State(World,1).Velocity.Linear!=Velocity){Changed++;}
        }
        Result["weightlessChangedTicks"]=Changed;
    }

    /// <summary>落ちている途中で方法と物ごとの値を切り替え、また戻す。毎ティックの速度と位置を、手で足した値と比べる。</summary>
    private static void Switching(JsonObject Result){
        var World=new DeterministicPhysicsWorld(1);
        var Side=new GravitySource{Shape=GravityShape.Direction,Acceleration=-3};
        Ball(World,1,default);
        LogicalScalar Speed=0,Height=0;
        var Wrong=0;
        for(var Tick=1;Tick<=120;Tick++){
            var Method=GravityMethod.UniformOnly;
            if(Tick is >30 and <=60){Method=GravityMethod.Automatic;}
            var Response=GravityResponse.Local;
            if(Tick is >40 and <=50){Response=GravityResponse.Uniform;}
            Sources(World,Method,(Side,default,LogicalQuaternion.Identity));
            Respond(World,1,Response);
            World.Step((ulong)Tick);
            var Pull=-GravityQuery.RestingStrength;
            if(Tick is >30 and <=40 or >50 and <=60){Pull=3;}
            Speed+=Pull*Delta;
            Height+=Speed*Delta;
            var Now=State(World,1);
            if(Now.Velocity.Linear!=new Logical.Vector3(0,Speed,0)||Now.Position!=new Logical.Vector3(0,Height,0)){Wrong++;}
        }
        Result["switchWrongTicks"]=Wrong;
    }

    /// <summary>床で休んでいる物は、重力が変わった次のティックだけで起き、変わらなければ休み続ける。</summary>
    private static void Resting(JsonObject Result){
        var Lift=new GravitySource{Shape=GravityShape.Direction,Acceleration=-1,Area=GravityArea.Sphere,AreaRadius=4};
        var Here=(Lift,new Logical.Vector3(0,0,0),LogicalQuaternion.Identity);
        var Wrong=new JsonArray();
        void Case(string Name,Action<DeterministicPhysicsWorld> Before,Action<DeterministicPhysicsWorld> Change,bool Wakes,GravityResponse Response=GravityResponse.Local,LogicalScalar? Factor=null){
            var World=new DeterministicPhysicsWorld(1);
            Require(World.Upsert(PhysicsBodyDescription.CreateStaticBox(new Entity(9,1),new(0,-2,0),new(50,1,50))));
            Ball(World,1,new(0,LogicalScalar.FromRatio(-1,2),0),Response:Response,Factor:Factor);
            Before(World);
            var Tick=0UL;
            for(;Tick<400&&!State(World,1).IsSleeping;){World.Step(++Tick);}
            for(var Quiet=0;Quiet<20;Quiet++){
                World.Step(++Tick);
                if(!State(World,1).IsSleeping){Wrong.Add(Name+"：変える前に休まない");return;}
            }
            Change(World);
            World.StepAdaptive(++Tick,TickRate,1,4);
            var Woke=World.Events.Any(static Item=>Item.Type==PhysicsEventType.Wake&&Item.First.Id==1);
            if(Woke!=Wakes||State(World,1).IsSleeping==Wakes){Wrong.Add(Name);}
        }
        Case("源を置く",static World=>{},World=>Sources(World,GravityMethod.Automatic,Here),true);
        Case("源を消す",World=>Sources(World,GravityMethod.Automatic,(Lift with{Acceleration=2},default,LogicalQuaternion.Identity)),static World=>Sources(World,GravityMethod.Automatic),true);
        Case("源を動かす",World=>Sources(World,GravityMethod.Automatic,(Lift,new(20,0,0),LogicalQuaternion.Identity)),World=>Sources(World,GravityMethod.Automatic,Here),true);
        Case("遠い源を動かしても、ここの重力は変わらない",World=>Sources(World,GravityMethod.Automatic,(Lift,new(20,0,0),LogicalQuaternion.Identity)),World=>Sources(World,GravityMethod.Automatic,(Lift,new(21,0,0),LogicalQuaternion.Identity)),false);
        Case("方法を変える",World=>Sources(World,GravityMethod.UniformOnly,Here),World=>Sources(World,GravityMethod.Automatic,Here),true);
        Case("源だけに変える",static World=>{},static World=>Sources(World,GravityMethod.SourcesOnly),true);
        Case("物ごとの値を変える",World=>Sources(World,GravityMethod.Automatic,Here),static World=>Respond(World,1,GravityResponse.Local),true,GravityResponse.Uniform);
        Case("標準の重力のままの物は起きない",static World=>{},World=>Sources(World,GravityMethod.SourcesOnly,Here),false,GravityResponse.Uniform);
        Case("重力を受けない物は起きない",static World=>{},World=>Sources(World,GravityMethod.Automatic,Here),false,Factor:0);
        Case("何も変えない",World=>Sources(World,GravityMethod.Automatic,(Lift with{Acceleration=2},default,LogicalQuaternion.Identity)),World=>Sources(World,GravityMethod.Automatic,(Lift with{Acceleration=2},default,LogicalQuaternion.Identity)),false);
        Result["restingCases"]=10;
        Result["restingWrong"]=Wrong;
    }

    /// <summary>源も物も同じだけ遠くへ動かした場面。相対の位置と速度が、全部のティックで最後の桁まで同じ。</summary>
    private static void Far(JsonObject Result){
        List<(Logical.Vector3,Logical.Vector3)> Fly(Logical.Vector3 Origin){
            var World=new DeterministicPhysicsWorld(1);
            Sources(World,GravityMethod.Automatic,
                (new GravitySource{Acceleration=8,SurfaceRadius=20,Area=GravityArea.Sphere,AreaRadius=90,BlendDistance=30},Origin,LogicalQuaternion.Identity),
                (new GravitySource{Acceleration=1,SurfaceRadius=5,Mode=GravityMode.Add},Origin+new Logical.Vector3(30,10,0),LogicalQuaternion.Identity));
            Ball(World,1,Origin+new Logical.Vector3(60,20,3),new(){Linear=new(0,2,5)});
            var Places=new List<(Logical.Vector3,Logical.Vector3)>();
            for(var Tick=1;Tick<=600;Tick++){
                World.Step((ulong)Tick);
                var Now=State(World,1);
                Places.Add((Now.Position-Origin,Now.Velocity.Linear));
            }
            return Places;
        }
        var Near=Fly(default);
        var Away=Fly(new(3_000_000_000_000_000,-2_000_000_000_000_000,1_000_000_000_000_000));
        Result["farDifferentTick"]=Near.Zip(Away).TakeWhile(static Pair=>Pair.First==Pair.Second).Count() is var Same&&Same==Near.Count?0:Same+1;
        Result["farTicks"]=Near.Count;
    }

    /// <summary>1 本と 8 本で、源のある同じ場面の全部のティックを比べる。</summary>
    internal static JsonObject Workers(){
        var Result=new JsonObject();
        var Differences=new JsonArray();
        var Ticks=0;
        foreach(var Method in Enum.GetValues<GravityMethod>()){
            var Single=Play(1,Method,true,GravityResponse.Local,default);
            var Tick=Differ(Single,Play(ManyWorkers,Method,true,GravityResponse.Local,default));
            if(Tick>0){Differences.Add(Method+" の刻み "+Tick);}
            Ticks+=Single.Count;
        }
        Result["workerTicks"]=Ticks;
        Result["workerDifferences"]=Differences;
        // 重力だけが違って、物の置き方が同じ世界は、違うハッシュになる
        var Hashes=new HashSet<ulong>();
        var Variations=0;
        foreach(var Make in new Action<DeterministicPhysicsWorld>[]{
            static _=>{},
            static World=>Sources(World,GravityMethod.SourcesOnly),
            static World=>Sources(World,GravityMethod.Automatic,(new(),default,LogicalQuaternion.Identity)),
            static World=>Sources(World,GravityMethod.SourcesOnly,(new(),default,LogicalQuaternion.Identity)),
            static World=>Sources(World,GravityMethod.Automatic,(new(),new(1,0,0),LogicalQuaternion.Identity)),
            static World=>Sources(World,GravityMethod.Automatic,(new(){Priority=1},default,LogicalQuaternion.Identity)),
            static World=>Sources(World,GravityMethod.Automatic,(new(){Acceleration=3},default,LogicalQuaternion.Identity)),
            static World=>Sources(World,GravityMethod.Automatic,(new(){SurfaceRadius=3},default,LogicalQuaternion.Identity)),
            static World=>Sources(World,GravityMethod.Automatic,(new(){Mode=GravityMode.Add},default,LogicalQuaternion.Identity)),
            static World=>Sources(World,GravityMethod.Automatic,(new(){Area=GravityArea.Sphere},default,LogicalQuaternion.Identity)),
            static World=>Sources(World,GravityMethod.Automatic,(new(){Area=GravityArea.Sphere,AreaRadius=4},default,LogicalQuaternion.Identity)),
            static World=>Sources(World,GravityMethod.Automatic,(new(){Area=GravityArea.Sphere,BlendDistance=1},default,LogicalQuaternion.Identity)),
            static World=>Sources(World,GravityMethod.Automatic,(new(){Area=GravityArea.Box},default,LogicalQuaternion.Identity)),
            static World=>Respond(World,1,GravityResponse.Uniform)}){
            var World=new DeterministicPhysicsWorld(1);
            Ball(World,1,default);
            Make(World);
            Hashes.Add(World.ComputeStateHash());
            Variations++;
        }
        Result["hashVariations"]=Variations;
        Result["differentHashes"]=Hashes.Count;
        return Result;
    }

    /// <summary>箱の山、惑星、傾いた部屋、無重力の部屋、磁石を並べ、途中で源を動かす。連続の当たり判定と細かい刻みも使う。</summary>
    private static List<ulong> Play(int Workers,GravityMethod Method,bool Placed,GravityResponse Response,Logical.Vector3 Origin){
        var World=new DeterministicPhysicsWorld(Workers);
        var Id=1;
        Require(World.Upsert(PhysicsBodyDescription.CreateStaticBox(new Entity(Id++,1),Origin+new Logical.Vector3(0,-1,0),new(100,1,100))));
        for(var Index=0;Index<72;Index++){
            var Position=Origin+new Logical.Vector3(Index%9*5-20,1+Index/36*2+LogicalScalar.FromRatio(Index%5,7),Index/9%4*6-9);
            var Ccd=PhysicsCcdMode.Discrete;
            if(Index%6==0){Ccd=PhysicsCcdMode.ContinuousStatic;}
            Require(World.Upsert(new(new Entity(Id,1),(ulong)Id++,new Collider{Shape=(ColliderShape)(Index%3),HalfExtents=new(LogicalScalar.FromRatio(1,3),LogicalScalar.FromRatio(1,3),LogicalScalar.FromRatio(1,3)),
                Radius=LogicalScalar.FromRatio(1,3),HalfHeight=LogicalScalar.FromRatio(1,4)},new RigidBody{Mass=1+Index%3,Ccd=Ccd,GravityResponse=Response},Position,LogicalQuaternion.Identity,PhysicsVelocity.Zero)));
        }
        Require(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitF,LogicalScalar.FromRatio(1,3),out var Tilted));
        var Hashes=new List<ulong>();
        for(var Tick=1;Tick<=SceneTicks;Tick++){
            if(Placed){
                Sources(World,Method,
                    (new GravitySource{Acceleration=12,SurfaceRadius=2,Area=GravityArea.Sphere,AreaRadius=9,BlendDistance=2,Priority=1},Origin+new Logical.Vector3(-15,6+LogicalScalar.FromRatio(Tick,60),0),LogicalQuaternion.Identity),
                    (new GravitySource{Shape=GravityShape.Direction,Acceleration=0,Area=GravityArea.Box,AreaHalfExtents=new(5,8,12)},Origin+new Logical.Vector3(15,0,0),LogicalQuaternion.Identity),
                    (new GravitySource{Shape=GravityShape.Direction,Acceleration=9,Area=GravityArea.Box,AreaHalfExtents=new(6,9,5),BlendDistance=1},Origin+new Logical.Vector3(0,0,8),Tilted),
                    (new GravitySource{Acceleration=2,SurfaceRadius=3,Mode=GravityMode.Add,Area=GravityArea.Sphere,AreaRadius=15},Origin+new Logical.Vector3(0,5,-5),LogicalQuaternion.Identity));
            }else{
                Sources(World,Method);
            }
            World.StepAdaptive((ulong)Tick,TickRate,1,4);
            var Hash=World.ComputeStateHash();
            for(var Body=1;Body<=World.BodyCount;Body++){
                var Now=State(World,Body);
                Hash=unchecked((Hash^(ulong)Now.Position.GetHashCode())*1099511628211UL^(ulong)Now.Velocity.GetHashCode());
                Hash=unchecked((Hash^(ulong)Now.Rotation.GetHashCode())*1099511628211UL^(ulong)Now.SleepTicks);
            }
            Hashes.Add(Hash);
        }
        World.ReleaseWorkers();
        return Hashes;
    }

    private static int Differ(List<ulong> Left,List<ulong> Right){
        var Same=Left.Zip(Right).TakeWhile(static Pair=>Pair.First==Pair.Second).Count();
        return Same==Left.Count&&Left.Count==Right.Count?0:Same+1;
    }

    private static readonly LogicalScalar Delta=LogicalScalar.FromSingle(1f/TickRate);

    private static void Sources(DeterministicPhysicsWorld World,GravityMethod Method,params (GravitySource Source,Logical.Vector3 Position,LogicalQuaternion Rotation)[] Placed){
        World.Gravity.Begin(Method);
        for(var Index=0;Index<Placed.Length;Index++){
            if(World.Gravity.Add((ulong)Index+1,Placed[Index].Source,Placed[Index].Position,Placed[Index].Rotation) is { } Fault){throw new InvalidOperationException("源を置けません: "+Fault);}
        }
    }

    private static void Ball(DeterministicPhysicsWorld World,int Id,Logical.Vector3 Position,PhysicsVelocity Velocity=default,GravityResponse Response=GravityResponse.Local,LogicalScalar? Factor=null)=>
        Require(World.Upsert(new(new Entity(Id,1),(ulong)Id,new Collider{Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,2)},
            new RigidBody{Mass=1,GravityResponse=Response,GravityFactor=Factor??LogicalScalar.One},Position,LogicalQuaternion.Identity,Velocity)));

    /// <summary>ECS の同期と同じ入口で、物ごとの値だけを変える。</summary>
    private static void Respond(DeterministicPhysicsWorld World,int Id,GravityResponse Response){
        var Now=State(World,Id);
        Require(World.Synchronize(new(new Entity(Id,1),(ulong)Id,new Collider{Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,2)},
            new RigidBody{Mass=1,GravityResponse=Response},Now.Position,Now.Rotation,Now.Velocity)));
    }

    private static PhysicsBodyState State(DeterministicPhysicsWorld World,int Id){
        if(!World.TryGetBodyState(new Entity(Id,1),out var Body)){throw new InvalidOperationException("剛体の状態を読めません。");}
        return Body;
    }

    private static double Distance(Logical.Vector3 Value)=>Math.Sqrt(Number(Value.R)*Number(Value.R)+Number(Value.U)*Number(Value.U)+Number(Value.F)*Number(Value.F));
    private static double Number(LogicalScalar Value)=>double.Parse(Value.ToStringInvariant(),System.Globalization.CultureInfo.InvariantCulture);
    private static void Require(bool Condition){
        if(!Condition){throw new InvalidOperationException("検査の準備ができません。");}
    }
    private static void Require(PhysicsUpdateStatus Status){
        if(Status!=PhysicsUpdateStatus.Success){throw new InvalidOperationException("剛体を登録できません: "+Status);}
    }
}
