using System.Text.Json.Nodes;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Character;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
namespace CharacterGravityProbe;
/// <summary>場面の全部を、重力ごと同じ向きへ回す。回す前の場面と同じ動きになるはずである。</summary>
internal static class Course {
    /// <summary>回す前の向きへ戻した、毎ティックの場所と、地面にいるか。</summary>
    private sealed record Trip(bool Climbed,List<(Logical.Vector3 Place,bool Ground)> Path);
    private static readonly (string Name,Logical.Vector3 Axis,int Degrees)[] Turns=[
        ("右へ 90 度",new(0,0,1),-90),
        ("前へ 90 度",new(1,0,0),90),
        ("上下さかさま",new(0,0,1),180),
        ("斜め",new(2,-1,3),73)
    ];
    private static readonly LogicalScalar Half=LogicalScalar.FromRatio(1,2);

    [ExternalNumericAdapter]
    internal static JsonObject Compare(){
        var Result=new JsonObject();
        var Flat=new[]{Slope(44),Slope(46),Step(44),Step(47),Climb(70),Climb(60),Climb(80)};
        Result["flatChoices"]=Choices(Flat);
        var Wrong=new JsonArray();
        var Largest=0.0;
        var Modes=0;
        var Compared=0;
        var FlatLate=0;
        foreach(var (Name,Axis,Angle) in Turns){
            Session.Require(LogicalQuaternion.TryCreateAxisAngle(Axis,LogicalMath.Pi*Angle/180,out var Turn));
            var Turned=new[]{Slope(44,Turn),Slope(46,Turn),Step(44,Turn),Step(47,Turn),Climb(70,Turn),Climb(60,Turn),Climb(80,Turn)};
            if(!JsonNode.DeepEquals(Choices(Flat),Choices(Turned))){Wrong.Add(Name);}
            for(var Index=0;Index<Flat.Length;Index++){
                for(var Tick=0;Tick<Flat[Index].Path.Count;Tick++){
                    var (Before,After)=(Flat[Index].Path[Tick],Turned[Index].Path[Tick]);
                    // 平らな場面は、床に着いても落下中のままになることがある（前からの動き）。そこから先は道が分かれるので、比べるのは手前まで。
                    if(!Before.Ground&&After.Ground){
                        FlatLate++;
                        break;
                    }
                    Compared++;
                    Largest=Math.Max(Largest,Planet.Length(Before.Place-After.Place));
                    if(Before.Ground!=After.Ground){Modes++;}
                }
            }
        }
        Result["turnedWrongChoices"]=Wrong;
        Result["turnedMetres"]=Largest;
        Result["turnedModeDifferences"]=Modes;
        Result["turnedComparedTicks"]=Compared;
        Result["flatLateLandings"]=FlatLate;
        Result["turnedHoveringTicks"]=Turns.Sum(static Case=>{
            Session.Require(LogicalQuaternion.TryCreateAxisAngle(Case.Axis,LogicalMath.Pi*Case.Degrees/180,out var Turn));
            return Hovering(Triangles(Turn));
        });
        // 平らな場面の動きは変えない約束なので、合否には使わず、数だけを残す
        Result["flatHoveringTicks"]=Hovering(Triangles());
        return Result;
    }

    [ExternalNumericAdapter]
    private static JsonArray Choices(Trip[] Runs)=>new(Runs.Select(static Run=>(JsonNode)Run.Climbed).ToArray());

    /// <summary>床に着いて高さが変わらないのに、落下中のままのティックの数。</summary>
    [ExternalNumericAdapter]
    private static int Hovering(Trip Run)=>Enumerable.Range(1,Run.Path.Count-1).Count(Tick=>!Run.Path[Tick].Ground&&!Run.Path[Tick-1].Ground
        &&Math.Abs(Planet.Number(Run.Path[Tick].Place.U-Run.Path[Tick-1].Place.U))<1e-6);

    /// <summary>決まった角度（度）の坂を登れるか。登れる坂は 44.765 度まで。</summary>
    [ExternalNumericAdapter]
    private static Trip Slope(int Degrees,LogicalQuaternion? Turn=null)=>Run(Turn,Session=>{
        Session.Require(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitF,LogicalMath.Pi*Degrees/180,out var Lean));
        // 坂の面が、床と R=3 で交わる
        var Along=Planet.Turn(Lean,new(6,-Half,0));
        return [(new(0,-1,0),LogicalQuaternion.Identity,new(50,1,50)),(new Logical.Vector3(3,0,0)+Along,Lean,new(6,Half,4))];
    },static _=>new(1,0,0),2);

    /// <summary>決まった高さ（cm）の段を登れるか。登れる段は 45 cm まで。箱の角は斜めの面とみなされるので、段は三角形で作る。</summary>
    private static Trip Step(int Centimetres,LogicalQuaternion? Turn=null)=>Run(Turn,Session=>{
        var Top=LogicalScalar.FromRatio(Centimetres,100);
        Session.Physics.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("step",
            [new(-20,0,-20),new(-20,0,20),new(3,0,-20),new(3,0,20),new(3,Top,-20),new(3,Top,20),new(40,Top,-20),new(40,Top,20)],
            [0,1,2,2,1,3,2,3,4,4,3,5,4,5,6,6,5,7]));
        Session.Solid(default,Turn??LogicalQuaternion.Identity,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset="step"});
        return [];
    },static _=>new(1,0,0),LogicalScalar.FromRatio(2,5));

    /// <summary>
    /// 床と坂と階段の上を、向きを変え、跳びながら歩く。平らな場面では、三角形の床に着いても、歩く向きによって落下中のままになることがある（前からの動き）。
    /// 比べる相手にそれが混ざりにくいように、床と坂は箱で作る。三角形の床への着地は <see cref="Triangles"/> で確かめる。
    /// </summary>
    private static Trip Climb(int JumpTick,LogicalQuaternion? Turn=null)=>Run(Turn,Session=>{
        // 坂の面が、R=2 の床から R=12 の高さ 5 の床へつながる
        Session.Require(LogicalScalar.TrySquareRoot(125,out var Length));
        Session.Require(new LogicalQuaternion(0,0,5,10+Length).TryNormalize(out var Lean));
        List<(Logical.Vector3,LogicalQuaternion,Logical.Vector3)> Boxes=[
            (new(-18,-1,0),LogicalQuaternion.Identity,new(20,1,20)),
            (new Logical.Vector3(7,LogicalScalar.FromRatio(5,2),0)+Planet.Turn(Lean,new(0,-Half,0)),Lean,new(Length*Half,Half,20)),
            (new(26,4,0),LogicalQuaternion.Identity,new(14,1,20))
        ];
        for(var Index=0;Index<5;Index++){Boxes.Add((new(16+Index,5,0),LogicalQuaternion.Identity,new(Half,LogicalScalar.FromRatio(Index*2+1,5),3)));}
        return Boxes;
    },static Tick=>new(1,0,LogicalScalar.FromRatio(Tick%120-60,150)),LogicalScalar.FromRatio(49,10),JumpTick);

    /// <summary>三角形の床と坂の上を、向きを変え、跳びながら歩く。</summary>
    private static Trip Triangles(LogicalQuaternion? Turn=null)=>Run(Turn,Session=>{
        Session.Physics.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("hill",
            [new(-20,0,-20),new(-20,0,20),new(2,0,-20),new(2,0,20),new(12,5,-20),new(12,5,20),new(40,5,-20),new(40,5,20)],
            [0,1,2,2,1,3,2,3,4,4,3,5,4,5,6,6,5,7]));
        Session.Solid(default,Turn??LogicalQuaternion.Identity,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset="hill"});
        return [];
    },static Tick=>new(1,0,LogicalScalar.FromRatio(Tick%120-60,150)),LogicalScalar.FromRatio(49,10),70);

    private static Trip Run(LogicalQuaternion? Turn,Func<Session,List<(Logical.Vector3 Place,LogicalQuaternion Rotation,Logical.Vector3 Half)>> Build,Func<int,Logical.Vector3> Input,LogicalScalar Height,int JumpTick=-1){
        using Session Session=new();
        var World=Turn??LogicalQuaternion.Identity;
        foreach(var (Place,Rotation,Extents) in Build(Session)){
            Session.Require(LogicalQuaternion.TryMultiply(World,Rotation,out var Turned));
            Session.Solid(Planet.Turn(World,Place),Turned,new Collider{HalfExtents=Extents});
        }
        if(Turn is not null){Session.World.Create(new Transform{Rotation=World,Scale=Logical.Vector3.One},new GravitySource{Shape=GravityShape.Direction});}
        var Hero=Session.Hero(Planet.Turn(World,new(0,1,0)),World,new CharacterMotion{WalkSpeed=4},new ViewAngles());
        List<(Logical.Vector3 Place,bool Ground)> Path=[];
        var Climbed=false;
        for(var Tick=0;Tick<360;Tick++){
            Session.Set(Hero,Session.Intent(Hero) with{Direction=Planet.Turn(World,Input(Tick)),JumpRequested=Tick%100==JumpTick});
            Session.Step();
            var Place=Planet.Turn(World.Conjugate(),Session.Place(Hero).Position);
            var Ground=Session.Moving(Hero).OnGround;
            Climbed|=Ground&&Place.U-LogicalScalar.FromRatio(9,10)>Height;
            Path.Add((Place,Ground));
        }
        return new(Climbed,Path);
    }
}
