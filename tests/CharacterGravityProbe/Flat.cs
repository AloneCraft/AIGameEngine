using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Animation;
using CSharpGameEngine.Runtime.Character;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
namespace CharacterGravityProbe;
/// <summary>
/// 重力の源が無い平らな場面を動かし、キャラクターを「上」に合わせる前の版の記録と比べる。
/// 前からある部品と関数だけを使うので、前の版でも同じコードで記録を作れる。
/// </summary>
internal static class Flat {
    private const string RecordPath="features/physics.gravity-character/平らな場面の記録.json";
    private const int Ticks=900;
    private static readonly (string Name,Func<List<string>> Run)[] Scenes=[
        ("箱の坂と段差",static()=>Run("箱",Boxes)),
        ("メッシュの坂と段差",static()=>Run("三角形",Mesh))
    ];

    /// <summary>全部のティックのハッシュ。前の版で作り、固定する。</summary>
    internal static JsonObject Record(){
        var Result=new JsonObject();
        foreach(var (Name,Run) in Scenes){Result[Name]=new JsonArray(Run().Select(static Item=>(JsonNode)Item).ToArray());}
        return Result;
    }

    internal static JsonObject Compare(){
        var Expected=JsonNode.Parse(File.ReadAllText(Path.Combine(Root(),RecordPath)))!["measures"]!.AsObject();
        var Count=0;
        var Different=new JsonArray();
        foreach(var (Name,Run) in Scenes){
            var Before=Expected[Name]!.AsArray().Select(static Item=>Item!.GetValue<string>()).ToArray();
            var After=Run();
            Count+=Before.Length;
            var Same=Before.Zip(After).TakeWhile(static Pair=>Pair.First==Pair.Second).Count();
            if(Same<Before.Length||After.Count!=Before.Length){Different.Add(Name+" のティック "+(Same+1));}
        }
        return new(){["flatTicks"]=Count,["flatDifferences"]=Different,["flatCoverage"]=new JsonArray(Coverage.Select(static Item=>(JsonNode)Item).ToArray())};
    }

    /// <summary>場面が本当に通った動き。何も起きない場面で合格しないように残す。並び順は、PC の言語の設定で変えない。</summary>
    private static readonly SortedSet<string> Coverage=new(StringComparer.Ordinal);

    private static string Root(){
        for(var Folder=new DirectoryInfo(AppContext.BaseDirectory);Folder is not null;Folder=Folder.Parent){
            if(File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){return Folder.FullName;}
        }
        throw new InvalidOperationException("リポジトリの場所が分からない");
    }

    private static LogicalScalar N(string Text)=>LogicalScalar.ParseInvariant(Text);

    /// <summary>軸のまわりに傾けた箱。度で書く。</summary>
    private static void Box(Session Session,Logical.Vector3 Position,Logical.Vector3 Half,Logical.Vector3 Axis,int Degrees){
        Session.Require(LogicalQuaternion.TryCreateAxisAngle(Axis,LogicalMath.Pi*Degrees/180,out var Rotation));
        Session.Solid(Position,Rotation,new Collider{HalfExtents=Half});
    }

    private static void Boxes(Session Session){
        Box(Session,new(0,-1,0),new(200,1,200),Logical.Vector3.UnitU,0);
        // 登れる坂、登れない坂、段差、壁、球の丘
        Box(Session,new(8,0,0),new(4,N("0.5"),6),Logical.Vector3.UnitF,30);
        Box(Session,new(0,0,14),new(6,N("0.5"),5),Logical.Vector3.UnitR,-44);
        Box(Session,new(-14,0,0),new(5,N("0.5"),6),Logical.Vector3.UnitF,-50);
        for(var Step=0;Step<6;Step++){Box(Session,new(-3,Step*N("0.3"),-8-Step),new(3,N("0.3"),1),Logical.Vector3.UnitU,0);}
        Box(Session,new(20,2,0),new(N("0.5"),2,30),Logical.Vector3.UnitU,0);
        Box(Session,new(5,N("0.4"),-12),new(2,N("0.4"),2),Logical.Vector3.UnitU,27);
        Session.Solid(new(12,-6,-14),LogicalQuaternion.Identity,new Collider{Shape=ColliderShape.Sphere,Radius=8});
    }

    private static void Mesh(Session Session){
        // 平らな所、30 度の坂、段差のある、三角形の床
        LogicalScalar[] Heights=[0,0,N("1.2"),N("2.4"),N("2.4"),N("2.8"),N("2.8"),0,0,N("0.4"),N("0.4"),N("3")];
        List<Logical.Vector3> Points=[];
        List<int> Indices=[];
        for(var Row=0;Row<Heights.Length;Row++){
            for(var Column=0;Column<12;Column++){Points.Add(new(Column*4-22,Heights[Row]+(Column>8?N("0.3"):0),Row*3-10));}
        }
        for(var Row=0;Row+1<Heights.Length;Row++){
            for(var Column=0;Column<11;Column++){
                var First=Row*12+Column;
                Indices.AddRange([First,First+12,First+1,First+1,First+12,First+13]);
            }
        }
        Session.Physics.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("course",Points.ToArray(),Indices.ToArray()));
        Session.Solid(default,LogicalQuaternion.Identity,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset="course"});
        Box(Session,new(0,-3,0),new(200,1,200),Logical.Vector3.UnitU,0);
    }

    private static List<string> Run(string Ground,Action<Session> Build){
        using Session Session=new();
        Build(Session);
        var Rotation=CharacterMotor.FacingRotation(new Logical.Vector3(N("0.6"),0,N("0.8")));
        var Free=Session.Hero(new(0,3,0),Rotation,new CharacterMotion(),new ViewAngles{YawDegrees=37,PitchDegrees=-12});
        var Eye=Session.Camera(Free,new OrbitCamera{Pivot=new(0,N("0.6"),0),Distance=4,SocketOffset=new(N("0.3"),N("0.2"),0)});
        var Strafe=Session.Hero(new(-6,4,-4),LogicalQuaternion.Identity,new CharacterMotion{FaceMovement=false,GravityScale=2,JumpSpeed=8,BrakingFriction=1},new ViewAngles{YawDegrees=-100});
        var Side=Session.Hero(new(-5,2,N("0.2")),LogicalQuaternion.Identity,
            new CharacterMotion{ConstrainToPlane=true,PlaneNormal=new(1,0,2),SnapToPlaneAtStart=true,StepHeight=N("0.6"),WalkSpeed=3},new ViewAngles());
        var Walker=Session.Hero(new(3,2,-5),Rotation,new CharacterMotion{WalkSpeed=9},new ViewAngles());
        List<string> Result=[];
        List<PhysicsRayHit> Hits=[];
        for(var Tick=0;Tick<Ticks;Tick++){
            // 向きを少しずつ変えながら歩き、ときどき止まり、ときどき跳ぶ
            var View=Session.View(Free);
            PlayerControl.AddLook(ref View,Tick%7*0.25f,Tick%2==0?0.3f:-0.31f);
            Session.Set(Free,View);
            var Input=Session.Intent(Free);
            Input.Direction=Tick%240<200?PlayerControl.MoveDirection(View,Tick%300<150?0.3f:-0.6f,1f):default;
            Input.JumpRequested=Tick%110==60;
            Session.Set(Free,Input);
            var Look=Session.View(Strafe);
            PlayerControl.AddLook(ref Look,1.3f,0f);
            Session.Set(Strafe,Look);
            Session.Set(Strafe,Session.Place(Strafe) with{Rotation=PlayerControl.YawRotation(Look)});
            Input=Session.Intent(Strafe);
            Input.Direction=PlayerControl.MoveDirection(Look,Tick%200<100?1f:-1f,0.8f);
            Input.JumpRequested=Tick%90==5;
            Session.Set(Strafe,Input);
            Input=Session.Intent(Side);
            Input.Direction=new(Tick%400<200?1:-1,0,0);
            Input.JumpRequested=Tick%130==100;
            Session.Set(Side,Input);
            Input=Session.Intent(Walker);
            if(Tick%150==0){Input.MoveTo(new((Tick/150*7+3)%19-9,5,(Tick/150*11+2)%23-10));}
            Session.Set(Walker,Input);
            Session.Step();
            var Hash=14695981039346656037UL;
            foreach(var Hero in new[]{Free,Strafe,Side,Walker}){
                var Place=Session.Place(Hero);
                var Moving=Session.Moving(Hero);
                var Intent=Session.Intent(Hero);
                Mix(ref Hash,Place.Position);
                Mix(ref Hash,Place.Rotation);
                Mix(ref Hash,Moving.Velocity);
                Mix(ref Hash,Moving.Facing);
                Mix(ref Hash,Moving.StrideDistance.ToString()!);
                Mix(ref Hash,Moving.Mode.ToString());
                Mix(ref Hash,Intent.Direction);
                Mix(ref Hash,Intent.HasDestination.ToString());
                Locomotion Animator=new();
                LocomotionObserver.Observe(ref Animator,Moving,Intent,Session.Settings(Hero),Place);
                Mix(ref Hash,string.Create(CultureInfo.InvariantCulture,$"{Animator.Speed:R},{Animator.VerticalSpeed:R},{Animator.Direction:R},{Animator.Falling},{Animator.ShouldMove}"));
                Session.Require(RuntimeWorldTransform.TryResolveWorld(Hero,Session.World,out FixedAffineTransform World,out _)==FixedTransformResolveStatus.Success);
                var Below=FootIkUpdate.GroundHeight(Hits,Session.Physics,World,new Vector3(0.1f,-0.4f,0.05f),0.5f,1.5f);
                Mix(ref Hash,Below?.ToString("R",CultureInfo.InvariantCulture)??"なし");
                Coverage.Add(Moving.Mode.ToString());
                if(Moving.OnGround&&Place.Position.U>N("1.5")){Coverage.Add(Ground+"の高い所に立つ");}
            }
            var Camera=Session.Place(Eye);
            Mix(ref Hash,Camera.Position);
            Mix(ref Hash,Camera.Rotation);
            var Away=(Session.Eye(Free,Eye).Position-Session.Place(Free).Position).LengthSquared;
            if(Away>9){Coverage.Add("カメラが離れる");}
            if(Away<4){Coverage.Add("カメラが物に当たって近づく");}
            Mix(ref Hash,$"{Heard.Jumps},{Heard.Lands},{Heard.Steps},{Heard.Impact.ToString("R",CultureInfo.InvariantCulture)}");
            Result.Add(Hash.ToString("x16",CultureInfo.InvariantCulture));
        }
        if(Heard.Jumps>5){Coverage.Add("跳ぶ");}
        if(Heard.Lands>5){Coverage.Add("着地する");}
        if(Heard.Steps>20){Coverage.Add("足音");}
        return Result;
    }

    private static void Mix(ref ulong Hash,Logical.Vector3 Value)=>Mix(ref Hash,Value.R+","+Value.U+","+Value.F);
    private static void Mix(ref ulong Hash,LogicalQuaternion Value)=>Mix(ref Hash,Value.R+","+Value.U+","+Value.F+","+Value.W);
    private static void Mix(ref ulong Hash,string Value){
        foreach(var Letter in Value+";"){Hash=(Hash^Letter)*1099511628211UL;}
    }
}
