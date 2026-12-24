using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Character;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
using CSharpGameEngine.Vehicles;
using CSharpGameEngine.World;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// 重力の入口を 1 つにして値をそろえても、値のほかは動きが変わらないことを測る。
/// 場面の計算は重力の入口の名前を使わないので、入口を作る前の版でも同じコードで記録を作れる。
/// </summary>
internal static partial class GravityProbe{
    private const string RecordPath="features/physics.gravity-query/基準のハッシュ.json";
    private const string EntrancePath="src/Runtime/Physics/GravityQuery.cs";
    private const int ManyWorkers=8;
    private static readonly (string Name,Func<int,List<ulong>> Run)[] Scenes=[
        ("積んだ箱",Piles),
        ("関節",Joints),
        ("動く座標枠と細かい刻み",MovingFrame),
        ("座標枠の移動",Transfer),
        ("横スクロール見本の足場と主人公",SideScroller),
        ("スポーツカー",SportsCar),
        ("粒子",Particles)
    ];

    /// <summary>1 本のスレッドで動かした、全部の刻みのハッシュ。入口を作る前の版に、そろえた値だけを書いた版で作り、固定する。</summary>
    internal static JsonObject Record(){
        var Result=new JsonObject();
        foreach(var (Name,Run) in Scenes){
            Result[Name]=new JsonArray(Run(1).Select(Hash=>(JsonNode)Hash.ToString("x16",CultureInfo.InvariantCulture)).ToArray());
        }
        return Result;
    }

    /// <summary>今の版を 1 本と 8 本で動かし、固定した記録と全部の刻みを比べる。</summary>
    internal static JsonObject Compare(){
        var Expected=JsonNode.Parse(File.ReadAllText(Path.Combine(Root(),RecordPath)))!["measures"]!.AsObject();
        var Ticks=0;
        var Single=new JsonArray();
        var Many=new JsonArray();
        foreach(var (Name,Run) in Scenes){
            var Before=Expected[Name]!.AsArray().Select(Item=>Item!.GetValue<string>()).ToArray();
            Ticks+=Before.Length;
            Add(Single,Run(1));
            Add(Many,Run(ManyWorkers));
            void Add(JsonArray Differences,List<ulong> Now){
                var After=Now.Select(Hash=>Hash.ToString("x16",CultureInfo.InvariantCulture)).ToArray();
                var Same=Before.Zip(After).TakeWhile(Pair=>Pair.First==Pair.Second).Count();
                if(Same<Before.Length||Before.Length!=After.Length){Differences.Add(Name+" の刻み "+(Same+1));}
            }
        }
        return new(){["scenes"]=Expected.Count,["comparedScenes"]=Scenes.Length,["ticks"]=Ticks,["differentWithOneWorker"]=Single,["differentWithManyWorkers"]=Many};
    }

    /// <summary>
    /// 入口を通さずに重力を読む行を数える。重力の値を直接書いた行と、重力の名前を式の中で使うのに入口を呼ばない行を見つける。
    /// 部品の設定を定義するだけの行、値を写すだけの行、天体の GM（GravityParameter）は数えない。
    /// </summary>
    internal static JsonObject Readers(){
        var Base=Root();
        var Direct=new JsonArray();
        var Users=new JsonArray();
        var Files=0;
        foreach(var Folder in new[]{"src","plugins","Templates","Games"}){
            foreach(var File in Directory.EnumerateFiles(Path.Combine(Base,Folder),"*.cs",SearchOption.AllDirectories).Order(StringComparer.Ordinal)){
                var Relative=Path.GetRelativePath(Base,File).Replace('\\','/');
                // 中間ファイルと、ゲームの答えを別に計算する検査は除く。
                if(Relative.Split('/') is var Parts&&(Parts.Contains("bin")||Parts.Contains("obj")||Parts.Contains("検査")||Parts.Contains("試験"))){continue;}
                if(Relative==EntrancePath){continue;}
                Files++;
                var Uses=false;
                var Number=0;
                foreach(var Line in System.IO.File.ReadLines(File)){
                    Number++;
                    var Code=Comment().Replace(Text().Replace(Line,Match=>Value().IsMatch(Match.Value)?Match.Value:"\"\""),"");
                    if(Code.Contains("GravityQuery.",StringComparison.Ordinal)){Uses=true;}
                    var Reads=Value().IsMatch(Code)||!Code.Contains("GravityQuery.",StringComparison.Ordinal)&&Arithmetic().IsMatch(Code);
                    if(Reads){Direct.Add(Relative+":"+Number+": "+Line.Trim());}
                }
                if(Uses){Users.Add(Relative);}
            }
        }
        return new(){["files"]=Files,["directReads"]=Direct.Count,["entranceUsers"]=Users.Count,["direct"]=Direct,["users"]=Users};
    }

    /// <summary>速さ。前後の版を交互に起動して比べるために、同じ仕事にかかった時間だけを返す。</summary>
    internal static JsonObject Cost(){
        var Result=new JsonObject();
        // 重力の計算の割合がいちばん大きい、何にも触れずに落ちる物。
        Result["fallingMilliseconds"]=Best(()=>{
            var World=new DeterministicPhysicsWorld(1);
            for(var Index=0;Index<2000;Index++){
                Require(World.Upsert(new(new Entity(Index+1,1),(ulong)Index+1,new Collider{Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,4)},
                    new RigidBody{Mass=1},new(Index%50*2,1000+Index/2500,Index/50*2),LogicalQuaternion.Identity,PhysicsVelocity.Zero)));
            }
            return World;
        },60);
        Result["pilesMilliseconds"]=Best(()=>PileWorld(1),90);
        return Result;

        static double Best(Func<DeterministicPhysicsWorld> Make,int Ticks){
            // 1 回目は、実行時の最適化を済ませるために捨てる。
            var Times=new List<double>();
            for(var Round=0;Round<7;Round++){
                var World=Make();
                GC.Collect();
                GC.WaitForPendingFinalizers();
                var Start=Stopwatch.GetTimestamp();
                for(var Tick=1;Tick<=Ticks;Tick++){World.Step((ulong)Tick);}
                if(Round>0){Times.Add(Stopwatch.GetElapsedTime(Start).TotalMilliseconds);}
                World.ReleaseWorkers();
            }
            return Times.Min();
        }
    }

    private static DeterministicPhysicsWorld PileWorld(int Workers){
        var World=new DeterministicPhysicsWorld(Workers);
        var Half=LogicalScalar.FromRatio(1,2);
        var Id=1;
        Require(World.Upsert(PhysicsBodyDescription.CreateStaticBox(new Entity(Id++,1),new(0,-1,0),new(200,1,200))));
        for(var Pile=0;Pile<48;Pile++){
            for(var Level=0;Level<2;Level++){
                var Position=new Logical.Vector3(Pile%8*4,LogicalScalar.FromRatio(3,4)+LogicalScalar.FromRatio(5*Level,4),Pile/8*4+LogicalScalar.FromRatio(Level,8));
                Require(World.Upsert(PhysicsBodyDescription.CreateDynamicBox(new Entity(Id++,1),Position,new(Half,Half,Half),1)));
            }
        }
        return World;
    }

    private static List<ulong> Piles(int Workers)=>Play(PileWorld(Workers),180,static(World,Tick)=>World.Step(Tick));

    /// <summary>球の関節の鎖、扉、直動、ばねを、離して多数並べる。</summary>
    private static List<ulong> Joints(int Workers){
        var World=new DeterministicPhysicsWorld(Workers);
        var Id=1;
        for(var Set=0;Set<12;Set++){
            var Offset=new Logical.Vector3(Set%4*8,10,Set/4*8);
            var Previous=0;
            for(var Link=0;Link<4;Link++){
                var Center=Offset+new Logical.Vector3(LogicalScalar.FromRatio(1+2*Link,2),0,0);
                Box(World,Id,Center,1+Link);
                Join(World,1000+Id,Id,Previous,Center-new Logical.Vector3(LogicalScalar.FromRatio(1,2),0,0),new Joint{Type=JointType.Ball});
                Previous=Id++;
            }
            var Door=Offset+new Logical.Vector3(0,0,3);
            Box(World,Id,Door,2);
            Join(World,1000+Id,Id++,0,Door-new Logical.Vector3(1,0,0),new Joint{Type=JointType.Hinge,MotorForce=20,MotorTurnRate=2});
            var Lift=Offset+new Logical.Vector3(3,0,3);
            Box(World,Id,Lift,2);
            Join(World,1000+Id,Id++,0,Lift,new Joint{Type=JointType.Slider,Stiffness=200,Damping=5});
        }
        return Play(World,180,static(World,Tick)=>World.Step(Tick));
    }

    /// <summary>回って加速する座標枠、減衰、物ごとの倍率、休み、連続の当たり判定、刻みの自動の細分を合わせる。</summary>
    private static List<ulong> MovingFrame(int Workers){
        var World=new DeterministicPhysicsWorld(Workers);
        Require(World.Upsert(PhysicsBodyDescription.CreateStaticBox(new Entity(1,1),new(0,-1,0),new(60,1,60))));
        for(var Index=0;Index<80;Index++){
            var Ccd=PhysicsCcdMode.Discrete;
            if(Index%5==0){Ccd=PhysicsCcdMode.ContinuousStatic;}
            Require(World.Upsert(new(new Entity(Index+2,1),(ulong)Index+2,
                new Collider{Shape=(ColliderShape)(Index%3),HalfExtents=new(LogicalScalar.FromRatio(1,3),LogicalScalar.FromRatio(1,3),LogicalScalar.FromRatio(1,3)),
                    Radius=LogicalScalar.FromRatio(1,3),HalfHeight=LogicalScalar.FromRatio(1,4)},
                new RigidBody{Mass=1+Index%4,GravityFactor=LogicalScalar.FromRatio(Index%7-1,3),LinearDamping=LogicalScalar.FromRatio(Index%3,10),AngularDamping=LogicalScalar.FromRatio(Index%2,5),Ccd=Ccd},
                new(Index%10*2-10,1+Index%6*2,Index/10*2-8),LogicalQuaternion.Identity,new PhysicsVelocity{Linear=new(Index%3-1,-(Index%5)*6,0),Angular=new(0,Index%2,1)})));
        }
        var Hashes=Play(World,60,static(World,Tick)=>World.StepAdaptive(Tick,60,1,8),false);
        World.ConfigureFrameDynamics(new(new(0,LogicalScalar.FromRatio(1,4),LogicalScalar.FromRatio(1,16)),
            new(new(LogicalScalar.FromRatio(1,2),0,LogicalScalar.FromRatio(-1,3)),new(0,LogicalScalar.FromRatio(1,8),0))));
        Hashes.AddRange(Play(World,60,static(World,Tick)=>World.StepAdaptive(Tick+60,60,1,8),false));
        World.ConfigureFrameDynamics(null);
        Hashes.AddRange(Play(World,120,static(World,Tick)=>World.StepAdaptive(Tick+120,60,1,8)));
        return Hashes;
    }

    /// <summary>重力を受ける物は、上の向きがそろう座標枠へだけ移れる。</summary>
    private static List<ulong> Transfer(int Workers){
        var Hashes=new List<ulong>();
        foreach(var Factor in new[]{0,1}){
            foreach(var Axis in new[]{Logical.Vector3.UnitR,Logical.Vector3.UnitU,Logical.Vector3.UnitF}){
                if(!LogicalQuaternion.TryCreateAxisAngle(Axis,LogicalScalar.FromRatio(1,2),out var Rotation)){throw new InvalidOperationException("回転を作れません。");}
                var Frame=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000007");
                var Graph=new ReferenceFrameGraph(ReferenceFrameId.Root);
                Graph.Add(Frame,ReferenceFrameId.Root,FramePose.Identity with{Position=new(20,3,0),Rotation=Rotation});
                if(!Graph.TryCommit(1,out var Frames,out var Fault)){throw new InvalidOperationException(Fault.Message);}
                var Source=new DeterministicPhysicsWorld(Workers);
                var Target=new DeterministicPhysicsWorld(Workers);
                var Body=new Entity(1,1);
                Require(Source.Upsert(PhysicsBodyDescription.CreateDynamicBox(Body,new(3,5,0),Logical.Vector3.One,1) with{RigidBody=new RigidBody{GravityFactor=Factor}}));
                Source.Step(1);
                var Moved=Source.TryTransferRigidBody(Body,Target,Frames,ReferenceFrameId.Root,Frame,out _,out _);
                Hashes.Add(Moved?1UL:0UL);
                Hashes.AddRange(Play(Moved?Target:Source,10,static(World,Tick)=>World.Step(Tick+1)));
            }
        }
        return Hashes;
    }

    /// <summary>見本のゲームの場面から足場を読み、主人公の設定で走って跳ぶ。上から箱も落とす。</summary>
    private static List<ulong> SideScroller(int Workers){
        var World=new DeterministicPhysicsWorld(Workers);
        var Folder=Path.Combine(Root(),"Games","横スクロール見本","Scenes");
        var Id=1;
        using(var Level=JsonDocument.Parse(File.ReadAllText(Path.Combine(Folder,"Lvl_森の手紙配達.json")))){
            foreach(var Node in Level.RootElement.GetProperty("root").GetProperty("children").EnumerateArray()){
                if(Members(Node,".Collider") is null||Members(Node,".Transform") is not { } Place){continue;}
                Require(World.Upsert(PhysicsBodyDescription.CreateStaticBox(new Entity(Id++,1),Vector(Place.GetProperty("Position")),Vector(Place.GetProperty("Scale"))/2)));
            }
        }
        if(Id<200){throw new InvalidOperationException("見本の場面の足場を読めません。");}
        for(var Index=0;Index<24;Index++){
            Require(World.Upsert(PhysicsBodyDescription.CreateDynamicBox(new Entity(Id++,1),new(Index*3+1,6+Index%4,0),new(LogicalScalar.FromRatio(1,4),LogicalScalar.FromRatio(1,4),LogicalScalar.FromRatio(1,4)),1)));
        }
        using var Hero=JsonDocument.Parse(File.ReadAllText(Path.Combine(Folder,"主人公.json")));
        var Written=Members(Hero.RootElement.GetProperty("root"),".CharacterMotion")!.Value;
        LogicalScalar Read(string Name)=>Scalar(Written.GetProperty(Name));
        var Settings=new CharacterMotion{
            CapsuleRadius=Read("CapsuleRadius"),CapsuleHalfHeight=Read("CapsuleHalfHeight"),WalkSpeed=Read("WalkSpeed"),MinAnalogWalkSpeed=Read("MinAnalogWalkSpeed"),
            Acceleration=Read("Acceleration"),Braking=Read("Braking"),AirBraking=Read("AirBraking"),GroundFriction=Read("GroundFriction"),JumpSpeed=Read("JumpSpeed"),
            AirControl=Read("AirControl"),GravityScale=Read("GravityScale"),StepHeight=Read("StepHeight"),FaceMovement=false,ConstrainToPlane=true,PlaneNormal=Logical.Vector3.UnitF
        };
        var Motor=new CharacterMotor(World);
        var Position=new Logical.Vector3(1,3,0);
        var State=new CharacterMotionState{Mode=CharacterMotionMode.Falling};
        var Start=1;
        var Hashes=new List<ulong>();
        for(var Tick=1;Tick<=600;Tick++){
            var Input=new MoveIntent{Direction=Logical.Vector3.UnitR,JumpRequested=Tick%50==0};
            World.Step((ulong)Tick);
            Motor.Step(Settings,ref Position,ref State,ref Input,LogicalScalar.FromRatio(1,60));
            if(Position.U<-10){
                // 穴に落ちたら、少し先からやり直す。
                Start+=12;
                Position=new(Start,3,0);
                State=new(){Mode=CharacterMotionMode.Falling};
            }
            Hashes.Add(Mix(Mix(Mix(StateHash(World),Position),State.Velocity),(ulong)State.Mode));
        }
        World.ReleaseWorkers();
        return Hashes;
    }

    /// <summary>乗り物の見本の車（SportsCar.json と同じ車体と車輪の位置）を、落としてから走らせて曲げる。</summary>
    private static List<ulong> SportsCar(int Workers){
        var World=new DeterministicPhysicsWorld(Workers);
        Require(World.Upsert(PhysicsBodyDescription.CreateStaticBox(new Entity(1,1),new(0,-1,0),new(400,1,400))));
        var Body=new Entity(2,1);
        using var Scene=JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(),"Templates","Vehicle","Scenes","SportsCar.json")));
        var Node=Scene.RootElement.GetProperty("root");
        var Shape=Members(Node,".Collider")!.Value;
        var Rigid=Members(Node,".RigidBody")!.Value;
        var Written=Members(Node,".Vehicle")!.Value;
        Require(World.Upsert(new(Body,2,new Collider{Shape=ColliderShape.Box,HalfExtents=Vector(Shape.GetProperty("HalfExtents"))},
            new RigidBody{Mass=Scalar(Rigid.GetProperty("Mass")),LinearDamping=Scalar(Rigid.GetProperty("LinearDamping")),AngularDamping=Scalar(Rigid.GetProperty("AngularDamping"))},
            new(0,2,0),LogicalQuaternion.Identity,PhysicsVelocity.Zero)));
        var Car=new Vehicle{
            Setup=new VehicleSetup(),
            Wheels=Written.GetProperty("Wheels").EnumerateArray().Select(Wheel=>new VehicleWheelMount{
                Position=Vector(Wheel.GetProperty("Position")),Axle=Enum.Parse<VehicleAxle>(Wheel.GetProperty("Axle").GetString()!)}).ToArray()
        };
        // 静止の荷重を、車輪の荷重に半分だけ混ぜる。既定の値が変わっても、荷重の計算が結果に現れるようにする。
        Car.Setup.FrontWheel.WheelLoadRatio=LogicalScalar.FromRatio(1,2);
        Car.Setup.RearWheel.WheelLoadRatio=LogicalScalar.FromRatio(1,2);
        var Motor=new VehicleMotor(World);
        var State=new VehicleState{Initialized=true};
        return Play(World,300,(World,Tick)=>{
            var Intent=new VehicleIntent{Throttle=Tick is >60 and <220?1f:0f,Brake=Tick>=220?1f:0f,Steering=Tick is >120 and <200?0.5f:0f};
            Motor.Step(Car,ref State,ref Intent,Body,Tick,LogicalScalar.FromRatio(1,60));
            World.Step(Tick);
        });
    }

    private static List<ulong> Particles(int Workers){
        var Hashes=new List<ulong>();
        foreach(var Strength in new[]{LogicalScalar.FromSingle(9.8f),LogicalScalar.FromRatio(-3,7),LogicalScalar.Zero}){
            var Settings=new ParticleBurstSettings(32,1,5,LogicalScalar.FromRatio(1,4),1,Strength,1,0,7);
            foreach(var Frame in ParticleSimulation.Simulate(Settings,60,120)){
                Hashes.Add(Frame.Particles.Aggregate(0UL,static(Hash,Particle)=>Mix(Mix(Hash,(ulong)Particle.Index),Particle.Position)));
            }
        }
        return Hashes;
    }

    private static List<ulong> Play(DeterministicPhysicsWorld World,int Ticks,Action<DeterministicPhysicsWorld,ulong> Step,bool Last=true){
        var Hashes=new List<ulong>();
        for(var Tick=1;Tick<=Ticks;Tick++){
            Step(World,(ulong)Tick);
            Hashes.Add(StateHash(World));
        }
        if(Last){World.ReleaseWorkers();}
        return Hashes;
    }

    /// <summary>世界のハッシュには姿勢と角速度が入らないので、全部の物の状態を足す。</summary>
    private static ulong StateHash(DeterministicPhysicsWorld World){
        var Hash=World.ComputeStateHash();
        for(var Index=1;Index<=World.BodyCount;Index++){
            if(!World.TryGetBodyState(new Entity(Index,1),out var Body)){throw new InvalidOperationException("剛体の状態を読めません。");}
            Hash=Mix(Mix(Mix(Hash,Body.Position),Body.Velocity.Linear),Body.Velocity.Angular);
            Hash=Mix(Mix(Hash,new Logical.Vector3(Body.Rotation.R,Body.Rotation.U,Body.Rotation.F)),Body.IsSleeping?1UL:0UL);
        }
        return Hash;
    }

    private static ulong Mix(ulong Hash,Logical.Vector3 Value)=>Mix(Mix(Mix(Hash,Value.R),Value.U),Value.F);
    private static ulong Mix(ulong Hash,LogicalScalar Value){
        Span<byte> Bytes=stackalloc byte[LogicalScalar.SerializedSize];
        Value.WriteLittleEndian(Bytes);
        foreach(var Item in Bytes){Hash=Mix(Hash,(ulong)Item);}
        return Hash;
    }
    private static ulong Mix(ulong Hash,ulong Value)=>unchecked((Hash^Value)*1099511628211UL+0x9E3779B97F4A7C15UL);

    private static void Box(DeterministicPhysicsWorld World,int Id,Logical.Vector3 Position,LogicalScalar Mass){
        var Half=LogicalScalar.FromRatio(1,5);
        Require(World.Upsert(PhysicsBodyDescription.CreateDynamicBox(new Entity(Id,1),Position,new(Half,Half,Half),Mass)));
    }

    private static void Join(DeterministicPhysicsWorld World,int Id,int First,int Second,Logical.Vector3 Point,Joint Settings){
        Logical.Vector3 Center(int Body)=>World.TryGetBodyState(new Entity(Body,1),out var State)?State.Position:Logical.Vector3.Zero;
        Entity Other=default;
        if(Second!=0){Other=new Entity(Second,1);}
        Require(World.UpsertJoint(new(new Entity(Id,1),(ulong)Id,Settings,new Entity(First,1),Other,new JointPlacement{
            FirstPoint=Point-Center(First),FirstFrame=LogicalQuaternion.Identity,SecondPoint=Point-Center(Second),SecondFrame=LogicalQuaternion.Identity})));
    }

    private static JsonElement? Members(JsonElement Node,string Suffix){
        foreach(var Component in Node.GetProperty("components").EnumerateArray()){
            if(Component.GetProperty("type").GetString()!.EndsWith(Suffix,StringComparison.Ordinal)){return Component.GetProperty("members");}
        }
        return null;
    }
    private static Logical.Vector3 Vector(JsonElement Value)=>new(Scalar(Value.GetProperty("R")),Scalar(Value.GetProperty("U")),Scalar(Value.GetProperty("F")));
    private static LogicalScalar Scalar(JsonElement Value)=>LogicalScalar.ParseInvariant(Value.GetRawText().Trim('"'));

    private static string Root(){
        for(var Folder=new DirectoryInfo(AppContext.BaseDirectory);Folder!=null;Folder=Folder.Parent){
            if(File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){return Folder.FullName;}
        }
        throw new DirectoryNotFoundException("AIGameEngine.slnx が見つかりません。");
    }

    private static void Require(PhysicsUpdateStatus Status){
        if(Status!=PhysicsUpdateStatus.Success){throw new InvalidOperationException("物理の世界へ登録できません: "+Status);}
    }

    [GeneratedRegex("\"(?:[^\"\\\\]|\\\\.)*\"")]
    private static partial Regex Text();
    [GeneratedRegex(@"//.*$")]
    private static partial Regex Comment();
    /// <summary>重力加速度の値。9.8、9.81、9.80665 と、cm や比で書いた形。</summary>
    [GeneratedRegex(@"(?<![\w.])(?:9\.8(?:[01]\d*)?[fdm]?|98[01](?:\.\d+[fdm]?|[fdm])|980665\w*|(?<=FromRatio\(\s*)98\d*)(?![\w.])",RegexOptions.CultureInvariant)]
    private static partial Regex Value();
    /// <summary>名前が Gravity で始まる値を、足す、引く、掛ける、割る、のどれかに使う。</summary>
    [GeneratedRegex(@"(?:[-+*/]=?\s*\(?-?|=\s*-)(?:\w+\.)*Gravity(?!Parameter|Query)\w*|\bGravity(?!Parameter|Query)\w*\s*[-+*/]",RegexOptions.CultureInvariant)]
    private static partial Regex Arithmetic();
}
