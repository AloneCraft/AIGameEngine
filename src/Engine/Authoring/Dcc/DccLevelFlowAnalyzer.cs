using System.Numerics;
using AIGameEngine.Navigation;
using AIGameEngine.Navigation.Cook;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// シーンの当たりから歩ける面を作り、始点から終点へ歩いて行けるかを調べる。面と道の計算は、ゲームの道探し（Navigation）と同じ処理を使う。
/// 飛び移る、飛び降りる、扉を開ける、乗り物で動く道は含めない。
/// </summary>
public static class DccLevelFlowAnalyzer{
    /// <summary>上から見た升目の数の上限。これを超えるときは粗くする。</summary>
    private const float MostCells=400000f;
    /// <summary>物から歩ける所まで、これより離れていたら、そこへは着けないとみなす。</summary>
    private const float NearMeters=1.5f;
    /// <summary>始点から行けない場所のうち、これより狭い物は知らせない。</summary>
    private const float SmallestIsland=1f;

    public static DccLevelFlowReport Analyze(DccLevelFlowRecipe Recipe,DccSceneSolids Scene)=>Analyze(Recipe,Scene,false);

    /// <summary>使い方を見るための、小さな迷路。シーンとは関係ない。</summary>
    public static DccLevelFlowReport AnalyzeSample(){
        var Wall=new Vector3(0.4f,2f,0.4f);
        (string,Vector3,Vector3)[] Boxes=[
            ("床",new(0,-0.25f,0),new(20.4f,0.5f,16.4f)),
            ("壁 左",new(-10,1,0),Wall with{Z=16.4f}),("壁 右",new(10,1,0),Wall with{Z=16.4f}),
            ("壁 手前",new(0,1,-8),Wall with{X=20.4f}),("壁 奥",new(0,1,8),Wall with{X=20.4f}),
            ("仕切り 1",new(-4,1,-2),Wall with{Z=12f}),
            // 1m のすき間だけ開いている。
            ("仕切り 2 手前",new(2,1,-4.4f),Wall with{Z=7.2f}),("仕切り 2 奥",new(2,1,4.1f),Wall with{Z=7.8f}),
            // どこからも入れない小部屋。
            ("小部屋 左",new(6,1,5),Wall with{Z=6.4f}),("小部屋 手前",new(8,1,2),Wall with{X=4.4f})
        ];
        DccScenePoint[] Points=[new("start","始まり",new(-7,0.9f,-6)),new("goal","ゴール",new(7,0.5f,-6))];
        return Analyze(new(){Name="見本",StartId="start",GoalId="goal"},DccSceneSolids.FromBoxes(Boxes,Points),true);
    }

    private static DccLevelFlowReport Analyze(DccLevelFlowRecipe Recipe,DccSceneSolids Scene,bool IsSample){
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(Scene);
        if(Recipe.WalkerRadiusMeters<=0f||Recipe.WalkerHeightMeters<=0f||Recipe.DetailMeters<=0f||Recipe.AroundMeters<=0f){throw new InvalidOperationException("歩く人の大きさ、調べる広さと細かさは、0 より大きくしてください。");}
        var Start=Recipe.StartIn(Scene)??throw new InvalidOperationException("歩き始める物を、シーンから選んでください。");
        var Goal=Recipe.GoalIn(Scene);
        if(Goal==null&&(Recipe.GoalId.Length>0||Recipe.GoalName.Length>0)){throw new InvalidOperationException($"終点の「{Recipe.GoalName}」が、シーンにありません。");}
        if(Scene.Bounds() is not {} Whole){throw new InvalidOperationException("シーンに、歩ける当たりがありません。床や地形に StaticMeshCollider か Collider を付けてください。"+string.Join("。",Scene.Unread.Take(3)));}

        var Notes=new List<string>(Scene.Unread);
        var Around=new Vector3(Recipe.AroundMeters);
        var Low=Vector3.Max(Whole.Low,Vector3.Min(Start.Place,(Goal??Start).Place)-Around);
        var High=Vector3.Min(Whole.High,Vector3.Max(Start.Place,(Goal??Start).Place)+Around);
        if(Low.X>=High.X||Low.Z>=High.Z){throw new InvalidOperationException($"「{Start.Name}」のまわり {Recipe.AroundMeters:0}m に、床がありません。");}
        if(Low.X>Whole.Low.X||Low.Z>Whole.Low.Z||High.X<Whole.High.X||High.Z<Whole.High.Z){Notes.Add($"始点と終点のまわり {Recipe.AroundMeters:0}m だけを調べました");}
        (Low.Y,High.Y)=(Whole.Low.Y-0.5f,Whole.High.Y+Recipe.WalkerHeightMeters+0.5f);
        var Detail=Recipe.DetailMeters;
        var Least=MathF.Sqrt((High.X-Low.X)*(High.Z-Low.Z)/MostCells);
        // 半径を升目で割り切れるようにして、壁からの余白が広がりすぎないようにする。
        Detail=Recipe.WalkerRadiusMeters/MathF.Ceiling(Recipe.WalkerRadiusMeters/Detail-0.001f);
        if(Detail<Least){
            Detail=Least;
            Notes.Add($"広いため、{Detail:0.00}m ごとに粗く調べました。細い通り道は見落とすことがあります");
        }
        var Mesh=Build(Recipe,Scene,Low,High,Detail);
        var Floor=new Floors(Mesh);
        var From=Floor.Near(Start.Place,NearMeters+Scene.HalfWidth(Start))??throw new InvalidOperationException($"「{Start.Name}」の近くに、歩ける床がありません。");
        var Groups=Floor.Groups();
        var Home=Groups[From.Polygon];
        var Reached=0f;
        var Sizes=new Dictionary<int,(float Area,Vector3 Sum)>();
        for(var Index=0;Index<Mesh.Polygons.Count;Index++){
            var Square=Floor.Square(Index,Groups[Index]==Home);
            var Area=(Square.MaxX-Square.MinX)*(Square.MaxZ-Square.MinZ);
            var Old=Sizes.GetValueOrDefault(Groups[Index]);
            Sizes[Groups[Index]]=(Old.Area+Area,Old.Sum+new Vector3(Square.MinX+Square.MaxX,Square.Y*2f,Square.MinZ+Square.MaxZ)*(Area*0.5f));
            if(Square.IsReached){Reached+=Area;}
        }
        var Raised=new HashSet<int>();
        var Islands=Sizes.Where(Entry=>Entry.Key!=Home&&Entry.Value.Area>=SmallestIsland).OrderByDescending(static Entry=>Entry.Value.Area)
            .Select(Entry=>{
                var Place=Floor.Inside(Entry.Key,Groups,Entry.Value.Sum/Entry.Value.Area);
                var Rise=Place.Y-Floor.Inside(Home,Groups,Place).Y;
                var IsRaised=Rise>Recipe.WalkerStepMeters;
                if(IsRaised){Raised.Add(Entry.Key);}
                return new DccFlowIsland(Place,Entry.Value.Area,Rise,IsRaised);
            }).ToArray();

        var Answer=DccFlowAnswer.NoGoal;
        float? Length=null;
        var Route=new List<Vector3>();
        var Narrows=new List<DccFlowNarrow>();
        if(Goal!=null){
            Answer=DccFlowAnswer.NotReached;
            var To=Floor.Near(Goal.Place,NearMeters+Scene.HalfWidth(Goal));
            if(To==null){Notes.Add($"終点「{Goal.Name}」の近くに、歩ける床がありません");}
            if(Mesh.TryFindRoute(Logic(From.Place),Logic(To?.Place??Goal.Place),out var Found)){
                Route.Add(From.Place);
                foreach(var Point in Found.Points){Route.Add(Plain(Point));}
                if(To is {} End&&!Found.IsPartial&&Groups[End.Polygon]==Home){
                    Answer=DccFlowAnswer.Reached;
                    Length=Route.Zip(Route.Skip(1),static(First,Second)=>Vector3.Distance(First,Second)).Sum();
                }
                Narrows=Floor.Narrow(Route,Recipe.NarrowMeters,Recipe.WalkerRadiusMeters,Recipe.WalkerStepMeters);
            }
        }
        if(Answer==DccFlowAnswer.NotReached){Notes.Add($"幅 {2f*(MathF.Ceiling(Recipe.WalkerRadiusMeters/Detail-0.001f)+1f)*Detail:0.0}m より狭い通り道は、実際には通れても、通れないと出ることがあります");}
        var Result=Answer switch{
            DccFlowAnswer.Reached=>$"「{Goal!.Name}」へ歩いて着けます。道のり {Length:0.0}m",
            DccFlowAnswer.NotReached=>$"「{Goal!.Name}」へは歩いて着けません",
            _=>"終点を選んでいないので、道のりは調べていません"
        };
        var Title="";
        if(IsSample){Title="【見本の迷路】";}
        var Summary=$"{Title}「{Start.Name}」から{Result}。狭い所 {Narrows.Count} か所（幅 {Recipe.NarrowMeters:0.0}m 未満）、行けない場所 {Islands.Count(static Island=>!Island.IsRaised)} か所、高くて登れない所 {Islands.Count(static Island=>Island.IsRaised)} か所、歩ける広さ {Reached:0}m²";
        return new(IsSample,Answer,Length,Route,Narrows,Islands,[..Enumerable.Range(0,Mesh.Polygons.Count).Select(Index=>Floor.Square(Index,Groups[Index]==Home) with{IsRaised=Raised.Contains(Groups[Index])})],
            From.Place,Goal?.Place,Reached,Detail,Notes,Summary);
    }

    private static NavMesh Build(DccLevelFlowRecipe Recipe,DccSceneSolids Scene,Vector3 Low,Vector3 High,float Detail){
        var Triangles=new List<NavTriangle>();
        for(var At=0;At<Scene.Corners.Count;At+=3){
            var (A,B,C)=(Scene.Corners[At],Scene.Corners[At+1],Scene.Corners[At+2]);
            var Least=Vector3.Min(A,Vector3.Min(B,C));
            var Most=Vector3.Max(A,Vector3.Max(B,C));
            if(Most.X<Low.X||Least.X>High.X||Most.Z<Low.Z||Least.Z>High.Z){continue;}
            Triangles.Add(new(Logic(A),Logic(B),Logic(C)));
        }
        var Settings=new NavMeshSettings(Scalar(Recipe.WalkerRadiusMeters),Scalar(Recipe.WalkerHeightMeters),Scalar(Recipe.WalkerStepMeters),Scalar(Math.Clamp(Recipe.WalkerSlopeDegrees,0f,89f)),Scalar(Detail),NavigationDefaults.CellHeight);
        if(!NavMeshBuilder.TryBuild(Settings,Logic(Low),Logic(High),Triangles,out var Mesh,out var Error)||Mesh==null){
            throw new InvalidOperationException("歩ける面を作れませんでした。高さの差が大きすぎないか、調べる広さを確かめてください。（"+Error+"）");
        }
        if(Mesh.Polygons.Count==0){throw new InvalidOperationException("歩ける床がありません。歩く人の大きさと坂の角度を確かめてください。");}
        return Mesh;
    }

    private static LogicalScalar Scalar(float Value)=>LogicalScalar.FromSingle(Value);
    private static Logical.Vector3 Logic(Vector3 Value)=>new(Scalar(Value.X),Scalar(Value.Y),Scalar(Value.Z));
    private static float Plain(LogicalScalar Value){
        Value.TryToSingle(out var Result);
        return Result;
    }
    private static Vector3 Plain(Logical.Vector3 Value)=>new(Plain(Value.R),Plain(Value.U),Plain(Value.F));

    /// <summary>歩ける面を、m の値で調べる。</summary>
    private sealed class Floors{
        /// <summary>道の両端では、始点と終点の物が道をふさぐので、この距離までは幅を測らない。</summary>
        private const float EndMeters=0.5f;
        private readonly NavMesh Mesh;
        private readonly Vector3 Origin;
        private readonly float Cell;
        private readonly float Step;
        private readonly Dictionary<(int X,int Z),List<int>> At=[];

        public Floors(NavMesh Mesh){
            this.Mesh=Mesh;
            this.Origin=Plain(Mesh.Origin);
            this.Cell=Plain(Mesh.CellSize);
            this.Step=Plain(Mesh.CellHeight);
            for(var Index=0;Index<Mesh.Polygons.Count;Index++){
                var Polygon=Mesh.Polygons[Index];
                for(var Z=Polygon.MinZ;Z<Polygon.MaxZ;Z++){
                    for(var X=Polygon.MinX;X<Polygon.MaxX;X++){
                        if(!this.At.TryGetValue((X,Z),out var Here)){this.At.Add((X,Z),Here=[]);}
                        Here.Add(Index);
                    }
                }
            }
        }

        public DccFlowSquare Square(int Index,bool IsReached){
            var Polygon=this.Mesh.Polygons[Index];
            return new(this.Origin.X+Polygon.MinX*this.Cell,this.Origin.Z+Polygon.MinZ*this.Cell,this.Origin.X+Polygon.MaxX*this.Cell,this.Origin.Z+Polygon.MaxZ*this.Cell,this.Origin.Y+Polygon.Y*this.Step,IsReached);
        }

        /// <summary>水平に <paramref name="Reach"/> 以内の床のうち、足元にあるもの。足元になければ、少し上の床も見る。</summary>
        public (int Polygon,Vector3 Place)? Near(Vector3 Place,float Reach){
            (int,Vector3)? Best=null;
            var Least=float.PositiveInfinity;
            for(var Index=0;Index<this.Mesh.Polygons.Count;Index++){
                var Square=this.Square(Index,false);
                var Inside=new Vector3(Math.Clamp(Place.X,Square.MinX,Square.MaxX),Square.Y,Math.Clamp(Place.Z,Square.MinZ,Square.MaxZ));
                var Away=new Vector2(Inside.X-Place.X,Inside.Z-Place.Z).Length();
                if(Away>Reach){continue;}
                // 頭の上の床は選ばない。物の置き場所が床に少し埋まっていることはある。
                var Above=Square.Y-Place.Y;
                if(Above>1f){continue;}
                var Cost=Away*2f+MathF.Abs(Above);
                if(Cost>=Least){continue;}
                Least=Cost;
                Best=(Index,Inside);
            }
            return Best;
        }

        /// <summary>歩いて行き来できる床に、同じ番号を付ける。</summary>
        public int[] Groups(){
            var Group=Enumerable.Range(0,this.Mesh.Polygons.Count).ToArray();
            int Top(int Index){
                while(Group[Index]!=Index){Index=Group[Index]=Group[Group[Index]];}
                return Index;
            }
            foreach(var Portal in this.Mesh.Portals){Group[Top(Portal.PolygonA)]=Top(Portal.PolygonB);}
            for(var Index=0;Index<Group.Length;Index++){Group[Index]=Top(Index);}
            return Group;
        }

        /// <summary>その床のまとまりの中で、<paramref name="Middle"/> に一番近い点。</summary>
        public Vector3 Inside(int Wanted,int[] Groups,Vector3 Middle){
            var Best=Middle;
            var Least=float.PositiveInfinity;
            for(var Index=0;Index<Groups.Length;Index++){
                if(Groups[Index]!=Wanted){continue;}
                var Square=this.Square(Index,false);
                var Point=new Vector3(Math.Clamp(Middle.X,Square.MinX,Square.MaxX),Square.Y,Math.Clamp(Middle.Z,Square.MinZ,Square.MaxZ));
                var Away=Vector3.DistanceSquared(Point,Middle);
                if(Away<Least){(Least,Best)=(Away,Point);}
            }
            return Best;
        }

        /// <summary>道に直角な向きの、通れる幅を測る。続いている狭い所は、一番狭い 1 点にまとめる。</summary>
        public List<DccFlowNarrow> Narrow(List<Vector3> Route,float Limit,float Radius,float Climb){
            var Result=new List<DccFlowNarrow>();
            DccFlowNarrow? Worst=null;
            for(var Index=0;Index+1<Route.Count;Index++){
                var Way=Route[Index+1]-Route[Index];
                var Flat=new Vector2(Way.X,Way.Z);
                var Length=Flat.Length();
                if(Length<0.01f){continue;}
                var Side=new Vector3(-Flat.Y/Length,0f,Flat.X/Length);
                for(var Along=0f;Along<Length;Along+=this.Cell){
                    var Place=Route[Index]+Way*(Along/Length);
                    if(Vector3.Distance(Place,Route[0])<EndMeters||Vector3.Distance(Place,Route[^1])<EndMeters){continue;}
                    var Width=this.Open(Place,Side,Limit,Climb)+this.Open(Place,-Side,Limit,Climb)+Radius*2f;
                    if(Width>=Limit){
                        if(Worst!=null){Result.Add(Worst);}
                        Worst=null;
                    }else if(Worst==null||Width<Worst.WidthMeters){Worst=new(Place,Width);}
                }
            }
            if(Worst!=null){Result.Add(Worst);}
            return Result;
        }

        private float Open(Vector3 Place,Vector3 Way,float Limit,float Climb){
            var Gone=0f;
            var Height=Place.Y;
            while(Gone<Limit){
                var Next=Place+Way*(Gone+this.Cell*0.5f);
                var Cell=((int)MathF.Floor((Next.X-this.Origin.X)/this.Cell),(int)MathF.Floor((Next.Z-this.Origin.Z)/this.Cell));
                float? Floor=null;
                foreach(var Index in this.At.GetValueOrDefault(Cell)??[]){
                    var Here=this.Origin.Y+this.Mesh.Polygons[Index].Y*this.Step;
                    if(MathF.Abs(Here-Height)<=Climb+this.Step){Floor=Here;}
                }
                if(Floor is not {} Found){break;}
                Height=Found;
                Gone+=this.Cell*0.5f;
            }
            return Gone;
        }
    }
}
