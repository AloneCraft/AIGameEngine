using System.Globalization;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Generated;
using AIGameEngine.Runtime.Behaviour;
using AIGameEngine.Runtime.Windows;
namespace AIGameEngine.Entities.Tests;
/// <summary>時間割の役を、置いた演出ごとに別の物がやる。生成したループを回し、物の場所を読む。</summary>
public sealed class SequenceRoleSpec:IDisposable{
    private const int Rate=60;
    /// <summary>扉が 2 秒で、向いている方から見て右へ 2 m 動き、縦の軸で 1/4 回転する。手本の扉は (1,0,0) で、前を向いている。</summary>
    private const string Slide="""
        {"length":2,"tracks":[
          {"node":"扉","property":"position","keys":[{"t":0,"v":[1,0,0]},{"t":2,"v":[3,0,0]}]},
          {"node":"扉","property":"rotation","keys":[{"t":0,"v":[0,0,0]},{"t":2,"v":[0,0.25,0]}]}]}
        """;
    private readonly string Folder=Directory.CreateTempSubdirectory("aige_sequence_role_").FullName;
    public void Dispose()=>Directory.Delete(this.Folder,recursive:true);

    private static LogicalScalar S(double Value)=>LogicalScalar.FromSingle((float)Value);
    private static Logical.Vector3 V(double R,double U,double F)=>new(S(R),S(U),S(F));
    private static LogicalQuaternion Turned(double Quarters)=>LogicalQuaternion.FromEulerRuf(new(LogicalScalar.Zero,S(Quarters*Math.PI/2),LogicalScalar.Zero));
    private string File_(string Json){
        var Name=Path.Combine(this.Folder,Guid.NewGuid().ToString("N")+".sequence.json");
        File.WriteAllText(Name,Json);
        return Name;
    }

    /// <summary>1 つの World と、生成したループ。</summary>
    private sealed class Stage:IDisposable{
        private GeneratedSystemSet Systems;
        private State State=new(new World()){Enabled=true};
        internal World World=>this.State.World;
        internal Entity Group(Entity?Parent=null)=>Parent is {} Up?this.World.Create(new SequenceRoleGroup(),new Parent{Value=Up}):this.World.Create(new SequenceRoleGroup());
        internal Entity Door(string Mark,Logical.Vector3 Place,Entity Parent,double Quarters=0)=>
            this.World.Create(new Transform{Position=Place,Rotation=Turned(Quarters)},new SequenceTarget{Name=Mark},new Parent{Value=Parent});
        internal Entity Play(string Asset,Entity Parent,bool Playing=true)=>this.World.Create(new Sequence{Asset=Asset,Playing=Playing},new SequenceRuntime(),new Parent{Value=Parent});
        internal Entity Cast(Entity Player,string Role,string Target,SequenceFrom From=SequenceFrom.Keys)=>
            this.World.Create(new SequenceRole{Role=Role,Target=Target,From=From},new SequenceRoleRuntime(),new Parent{Value=Player});
        internal void Run(double Seconds){
            for(var Tick=0;Tick<(int)Math.Round(Seconds*Rate);Tick++){GeneratedGameLoop.RunBakeTick(ref this.State,ref this.Systems);}
        }
        internal void Change<T>(Entity Entity,Func<T,T> Edit)where T:struct{
            Assert.True(this.World.TryGetComponent(Entity,out T Value));
            Assert.True(this.World.TrySetComponent(Entity,Edit(Value)));
        }
        internal T Get<T>(Entity Entity)where T:struct{
            Assert.True(this.World.TryGetComponent(Entity,out T Value));
            return Value;
        }
        internal void Restore(byte[]Saved,ulong Tick){
            var Result=this.World.RestoreSnapshot(Saved);
            Assert.True(Result.Succeeded,Result.Error.Message);
            this.State.SetSimulationTiming(Tick,this.State.FixedTickRate,SystemPhase.FixedSimulation);
        }
        public void Dispose()=>GeneratedGameLoop.Shutdown(ref this.State,ref this.Systems);
    }
    private static (double R,double U,double F) At(Stage Stage,Entity Entity)=>Rounded(Stage.Get<Transform>(Entity).Position);
    private static (double R,double U,double F) Rounded(Logical.Vector3 Value){
        Assert.True(Value.TryToSingle(out System.Numerics.Vector3 Single));
        return (Math.Round(Single.X,3)+0,Math.Round(Single.Y,3)+0,Math.Round(Single.Z,3)+0);
    }
    /// <summary>物の前（+F）が向いている先。</summary>
    private static (double R,double U,double F) Ahead(Stage Stage,Entity Entity){
        Assert.True(Stage.Get<Transform>(Entity).Rotation.TryRotate(Logical.Vector3.UnitF,out var Way));
        return Rounded(Way);
    }

    [Fact,Trait("Category","Unit")]public void EachPlacementMovesItsOwnDoor(){
        using var Stage=new Stage();
        var Root=Stage.Group();
        var Asset=this.File_(Slide);
        var (Left,Right)=(Stage.Door("左",V(1,0,0),Root),Stage.Door("右",V(8,0,0),Root));
        var (First,Second)=(Stage.Play(Asset,Root),Stage.Play(Asset,Root,Playing:false));
        Stage.Cast(First,"扉","左");
        Stage.Cast(Second,"扉","右",SequenceFrom.Start);
        Stage.Run(1);
        // 流した方の扉だけが動く。止めた方は、始まりの姿のまま。
        Assert.Equal((2,0,0),At(Stage,Left));
        Assert.Equal((8,0,0),At(Stage,Right));
        Stage.Change(Second,static (Sequence Value)=>Value with{Playing=true});
        Stage.Run(1);
        Assert.Equal((3,0,0),At(Stage,Left));
        Assert.Equal((9,0,0),At(Stage,Right));
    }

    [Fact,Trait("Category","Unit")]public void StartsFromThePoseOfItsOwnDoor(){
        using var Stage=new Stage();
        var Root=Stage.Group();
        // 右へ 1/4 回転した扉から見た「右」は、シーンの -F。
        var Door=Stage.Door("横の扉",V(5,1,7),Root,Quarters:1);
        Stage.Cast(Stage.Play(this.File_(Slide),Root),"扉","横の扉",SequenceFrom.Start);
        Stage.Run(1);
        Assert.Equal((5,1,6),At(Stage,Door));
        Stage.Run(1);
        Assert.Equal((5,1,5),At(Stage,Door));
        Assert.Equal((0,0,-1),Ahead(Stage,Door));
    }

    [Fact,Trait("Category","Unit")]public void UsesTheTurnOfTheModelWhenTheTimelineHasNoRotation(){
        using var Stage=new Stage();
        var Root=Stage.Group();
        // 手本の扉は 1/4 回転していて、-F へ 1 m 動く。前を向いた扉なら、右へ 1 m 動く。大きさは、始まりの 3 倍の扉が 6 倍になる。
        var Asset=this.File_("""
            {"length":1,"roles":[{"name":"扉","turn":[0,0.25,0]}],"tracks":[
              {"node":"扉","property":"position","keys":[{"t":0,"v":[4,0,4]},{"t":1,"v":[4,0,3]}]},
              {"node":"扉","property":"scale","keys":[{"t":0,"v":[1,2,1]},{"t":1,"v":[2,4,2]}]}]}
            """);
        var Door=Stage.Door("正面の扉",V(0,0,0),Root);
        Stage.Change(Door,static (Transform Value)=>Value with{Scale=V(3,3,3)});
        Stage.Cast(Stage.Play(Asset,Root),"扉","正面の扉",SequenceFrom.Start);
        Stage.Run(1);
        Assert.Equal((1,0,0),At(Stage,Door));
        Assert.Equal((6,6,6),Rounded(Stage.Get<Transform>(Door).Scale));
        // 向きのキーがないので、向きは変わらない。
        Assert.Equal((0,0,1),Ahead(Stage,Door));
    }

    [Fact,Trait("Category","Unit")]public void WithoutRolesEveryObjectOfTheNameMoves(){
        using var Stage=new Stage();
        var Root=Stage.Group();
        // 役の子を持たない、前からある置き方。同じ名前の物は、いっしょに動く。
        var (A,B)=(Stage.Door("扉",V(0,0,0),Root),Stage.Door("扉",V(0,0,9),Root));
        Stage.Play(this.File_(Slide),Root);
        Stage.Run(1);
        Assert.Equal((2,0,0),At(Stage,A));
        Assert.Equal((2,0,0),At(Stage,B));
    }

    [Fact,Trait("Category","Unit")]public void AnEmptyRoleMovesNobody(){
        using var Stage=new Stage();
        var Root=Stage.Group();
        // 役と同じ名前の物がいても、相手を外した役はだれも動かさない。
        var Door=Stage.Door("扉",V(0,0,9),Root);
        var Role=Stage.Cast(Stage.Play(this.File_(Slide),Root),"扉","");
        Stage.Run(1);
        Assert.Equal((0,0,9),At(Stage,Door));
        // 流れている間に相手を決めると、そこから動く。
        Stage.Change(Role,static (SequenceRole Value)=>Value with{Target="扉"});
        Stage.Run(0.5);
        Assert.Equal((2.5,0,0),At(Stage,Door));
    }

    [Fact,Trait("Category","Unit")]public void PicksTheNearestOfTheSameName(){
        using var Stage=new Stage();
        var Root=Stage.Group();
        var Asset=this.File_(Slide);
        // 同じ部屋を 2 つ置いた形。扉の目印はどちらも「扉」。
        var (RoomA,RoomB)=(Stage.Group(Root),Stage.Group(Root));
        var (A,B)=(Stage.Door("扉",V(0,0,0),RoomA),Stage.Door("扉",V(0,0,9),Stage.Group(RoomB)));
        Stage.Cast(Stage.Play(Asset,RoomB),"扉","扉",SequenceFrom.Start);
        Stage.Run(1);
        Assert.Equal((0,0,0),At(Stage,A));
        Assert.Equal((1,0,9),At(Stage,B));
        // 演出の子がいれば、それが一番近い。
        var Player=Stage.Play(Asset,Root);
        var Child=Stage.Door("扉",V(0,0,5),Player);
        Stage.Cast(Player,"扉","扉",SequenceFrom.Start);
        Stage.Run(1);
        Assert.Equal((1,0,5),At(Stage,Child));
        Assert.Equal((0,0,0),At(Stage,A));
    }

    [Fact,Trait("Category","Unit")]public void TakesTheStartAgainOnlyWhenItStartsAgain(){
        using var Stage=new Stage();
        var Root=Stage.Group();
        var Asset=this.File_(Slide);
        {
            // 終わった後に物を動かし、初めから流すと、動かした先から始まる。
            var Door=Stage.Door("一",V(0,0,0),Root);
            var Player=Stage.Play(Asset,Root);
            Stage.Cast(Player,"扉","一",SequenceFrom.Start);
            Stage.Run(3);
            Assert.Equal((2,0,0),At(Stage,Door));
            Stage.Change(Door,static (Transform Value)=>Value with{Position=V(0,5,0),Rotation=LogicalQuaternion.Identity});
            Stage.Change(Player,static (Sequence Value)=>Value with{Playing=true,Time=LogicalScalar.Zero});
            Stage.Run(1);
            Assert.Equal((1,5,0),At(Stage,Door));
            // 途中の時刻へ飛ばしても、始まりの姿は変わらない。
            Stage.Change(Player,static (Sequence Value)=>Value with{Playing=false,Time=S(0.5)});
            Stage.Run(0.1);
            Assert.Equal((0.5,5,0),At(Stage,Door));
            // 逆に流すと、始まりの姿へ戻る。
            Stage.Change(Player,static (Sequence Value)=>Value with{Playing=true,Speed=-LogicalScalar.One});
            Stage.Run(1);
            Assert.Equal((0,5,0),At(Stage,Door));
            Assert.Equal((0,0,1),Ahead(Stage,Door));
        }
        {
            // くり返しでは、同じ所を動き続ける。1 周は、ちょうど 128 ティックで割り切れる。
            var Door=Stage.Door("二",V(0,0,3),Root);
            var Player=Stage.Play(Asset,Root);
            Stage.Change(Player,static (Sequence Value)=>Value with{Loop=true,Speed=S(0.9375)});
            Stage.Cast(Player,"扉","二",SequenceFrom.Start);
            Stage.Run((4*128+64)/60.0);
            Assert.Equal((1,0,3),At(Stage,Door));
        }
        {
            // 止めて置いた演出は、流し始めたときの姿から始まる。
            var Door=Stage.Door("三",V(0,0,6),Root);
            var Player=Stage.Play(Asset,Root,Playing:false);
            Stage.Cast(Player,"扉","三",SequenceFrom.Start);
            Stage.Run(1);
            Stage.Change(Door,static (Transform Value)=>Value with{Position=V(0,0,7)});
            Stage.Change(Player,static (Sequence Value)=>Value with{Playing=true});
            Stage.Run(1);
            Assert.Equal((1,0,7),At(Stage,Door));
        }
    }

    [Fact,Trait("Category","Unit")]public void ANewActorStartsFromItsOwnPose(){
        using var Stage=new Stage();
        var Root=Stage.Group();
        var (A,B)=(Stage.Door("一",V(0,0,0),Root),Stage.Door("二",V(0,0,4),Root));
        var Role=Stage.Cast(Stage.Play(this.File_(Slide),Root),"扉","一",SequenceFrom.Start);
        Stage.Run(1);
        Stage.Change(Role,static (SequenceRole Value)=>Value with{Target="二"});
        Stage.Run(1);
        Assert.Equal((1,0,0),At(Stage,A));
        Assert.Equal((2,0,4),At(Stage,B));
        // 相手が消えたら、だれも動かさずに続ける。
        Stage.World.Destroy(B);
        Stage.Run(0.1);
        Assert.Equal((1,0,0),At(Stage,A));
    }

    [Fact,Trait("Category","Unit")]public void ContinuesFromASavedWorld(){
        static Entity Build(Stage Stage,string Asset){
            var Root=Stage.Group();
            var Door=Stage.Door("扉",V(5,1,7),Root,Quarters:1);
            Stage.Cast(Stage.Play(Asset,Root),"役","扉",SequenceFrom.Start);
            return Door;
        }
        var Asset=this.File_(Slide.Replace("扉","役",StringComparison.Ordinal));
        using var Stage=new Stage();
        var Door=Build(Stage,Asset);
        Stage.Run(1);
        var Saved=Stage.World.CaptureSnapshot(Rate,new('0',64));
        // 何もない World へ読み直しても、覚えていた始まりの姿から続く。
        using var Other=new Stage();
        Other.Restore(Saved,Rate);
        Other.Run(0.5);
        Stage.Run(0.5);
        Assert.Equal((5,1,5.5),At(Stage,Door));
        Assert.Equal(Stage.Get<Transform>(Door),Other.Get<Transform>(Door));
    }

    [Fact,Trait("Category","Unit")]public void ChoosesTheCameraOfTheRole(){
        using var Stage=new Stage();
        var Root=Stage.Group();
        Entity Camera(string Mark)=>Stage.World.Create(new Transform(),new Camera{Active=false},new SequenceTarget{Name=Mark},new Parent{Value=Root});
        var (Wide,Near)=(Camera("北の引き"),Camera("引き"));
        var Player=Stage.Play(this.File_("""{"length":2,"tracks":[{"property":"camera","keys":[{"t":0,"text":"引き"}]}]}"""),Root);
        Stage.Cast(Player,"引き","北の引き");
        Stage.Run(0.1);
        Assert.Equal((true,false),(Stage.Get<Camera>(Wide).Active,Stage.Get<Camera>(Near).Active));
    }

    [Fact,Trait("Category","Unit")]public void TheEditorShowsTheSamePlace(){
        // 同じ置き方のシーンを、編集の下見と、生成したループの両方で動かす。
        var Scene=JsonNode.Parse("""
            {"schemaVersion":3,"root":{"id":"root","name":"根","components":[],"children":[
              {"id":"play","name":"演出","components":[{"type":"AIGameEngine.Runtime.Behaviour.Sequence","members":{"Asset":"a"}}],"children":[
                {"id":"role","name":"扉","components":[{"type":"AIGameEngine.Runtime.Behaviour.SequenceRole","members":{"Role":"扉","Target":"横の扉","From":"Start"}}],"children":[]}]},
              {"id":"door","name":"扉","components":[
                {"type":"AIGameEngine.Entities.Transform","members":{"Position":{"R":5,"U":1,"F":7},"Rotation":{"EulerRuf":{"R":0.05,"U":0.1,"F":0.02}},"Scale":{"R":2,"U":1,"F":1}}},
                {"type":"AIGameEngine.Runtime.Behaviour.SequenceTarget","members":{"Name":"横の扉"}}],"children":[]}]}}
            """)!;
        const string Mixed="""
            {"length":2,"tracks":[
              {"node":"扉","property":"position","keys":[{"t":0,"v":[1,2,3]},{"t":2,"v":[3,1,0],"ease":"smooth"}]},
              {"node":"扉","property":"rotation","keys":[{"t":0,"v":[0.02,0.1,0]},{"t":2,"v":[0.1,0.3,0.05]}]},
              {"node":"扉","property":"scale","keys":[{"t":0,"v":[1,0,2]},{"t":2,"v":[3,2,1]}]}]}
            """;
        using var Stage=new Stage();
        var Root=Stage.Group();
        var Door=Stage.Door("横の扉",V(5,1,7),Root);
        Stage.Change(Door,static (Transform Value)=>Value with{Rotation=LogicalQuaternion.FromEulerRuf(V(0.05*Math.Tau,0.1*Math.Tau,0.02*Math.Tau)),Scale=V(2,1,1)});
        Stage.Cast(Stage.Play(this.File_(Mixed),Root),"扉","横の扉",SequenceFrom.Start);
        foreach(var Seconds in new[]{0.5,1,1.5}){
            Stage.Run(0.5);
            var Text=SceneEditing.ApplySequence(Scene.ToJsonString(),SequenceAsset.Parse(Mixed),Seconds,"play").Text;
            var Shown=JsonNode.Parse(Text)!["root"]!["children"]![1]!["components"]![0]!["members"]!;
            double Axis(string Member,string Name)=>double.Parse(Shown[Member]![Name]!.ToJsonString(),CultureInfo.InvariantCulture);
            var Now=Stage.Get<Transform>(Door);
            Assert.NotEqual((5,1,7),At(Stage,Door));
            foreach(var (Member,Value) in new[]{("Position",Now.Position),("Scale",Now.Scale)}){
                Assert.True(Value.TryToSingle(out System.Numerics.Vector3 Single));
                Assert.Equal(Single.X,Axis(Member,"R"),3);
                Assert.Equal(Single.Y,Axis(Member,"U"),3);
                Assert.Equal(Single.Z,Axis(Member,"F"),3);
            }
            var Turn=Shown["Rotation"]!["EulerRuf"]!;
            double Angle(string Name)=>double.Parse(Turn[Name]!.ToJsonString(),CultureInfo.InvariantCulture)*Math.Tau;
            Assert.True(LogicalQuaternion.FromEulerRuf(V(Angle("R"),Angle("U"),Angle("F"))).TryToSingle(out var Seen));
            Assert.True(Now.Rotation.TryToSingle(out var Played));
            Assert.Equal(1,Math.Abs(System.Numerics.Quaternion.Dot(Seen,Played)),4);
        }
    }
}
/// <summary>場所を持たない、親にするだけの物。</summary>
public struct SequenceRoleGroup{}
[RunsAfter(typeof(TankSpawn))]
internal struct SequenceRoleSpawn:ISystem{
    public void Spawn(ref SequenceRoleGroup Group){}
    public void Spawn(ref SequenceRoleGroup Group,ref Parent Parent){}
    public void Spawn(ref Transform Transform,ref SequenceTarget Target,ref Parent Parent){}
    public void Spawn(ref Transform Transform,ref Camera Camera,ref SequenceTarget Target,ref Parent Parent){}
    public void Spawn(ref Sequence Sequence,ref SequenceRuntime Runtime,ref Parent Parent){}
    public void Spawn(ref SequenceRole Role,ref SequenceRoleRuntime Runtime,ref Parent Parent){}
}
