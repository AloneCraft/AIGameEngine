using System.Numerics;
using AIGameEngine.Navigation;
using AIGameEngine.Navigation.Cook;
using static AIGameEngine.Contracts.UiText;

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
            (T("床","Floor","Suelo","地板","바닥"),new(0,-0.25f,0),new(20.4f,0.5f,16.4f)),
            (T("壁 左","Wall left","Pared izquierda","左墙","왼쪽 벽"),new(-10,1,0),Wall with{Z=16.4f}),(T("壁 右","Wall right","Pared derecha","右墙","오른쪽 벽"),new(10,1,0),Wall with{Z=16.4f}),
            (T("壁 手前","Wall near","Pared delantera","前墙","앞 벽"),new(0,1,-8),Wall with{X=20.4f}),(T("壁 奥","Wall far","Pared del fondo","后墙","뒤 벽"),new(0,1,8),Wall with{X=20.4f}),
            (T("仕切り 1","Divider 1","Tabique 1","隔墙 1","칸막이 1"),new(-4,1,-2),Wall with{Z=12f}),
            // 1m のすき間だけ開いている。
            (T("仕切り 2 手前","Divider 2 near","Tabique 2 delantero","隔墙 2 前","칸막이 2 앞"),new(2,1,-4.4f),Wall with{Z=7.2f}),(T("仕切り 2 奥","Divider 2 far","Tabique 2 del fondo","隔墙 2 后","칸막이 2 뒤"),new(2,1,4.1f),Wall with{Z=7.8f}),
            // どこからも入れない小部屋。
            (T("小部屋 左","Room left","Sala izquierda","小房间 左","작은 방 왼쪽"),new(6,1,5),Wall with{Z=6.4f}),(T("小部屋 手前","Room near","Sala delantera","小房间 前","작은 방 앞"),new(8,1,2),Wall with{X=4.4f})
        ];
        DccScenePoint[] Points=[new("start",T("始まり","Start","Inicio","起点","시작"),new(-7,0.9f,-6)),new("goal",T("ゴール","Goal","Meta","终点","도착점"),new(7,0.5f,-6))];
        return Analyze(new(){Name=T("見本","Sample","Muestra","示例","견본"),StartId="start",GoalId="goal"},DccSceneSolids.FromBoxes(Boxes,Points),true);
    }

    private static DccLevelFlowReport Analyze(DccLevelFlowRecipe Recipe,DccSceneSolids Scene,bool IsSample){
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(Scene);
        if(Recipe.WalkerRadiusMeters<=0f||Recipe.WalkerHeightMeters<=0f||Recipe.DetailMeters<=0f||Recipe.AroundMeters<=0f){throw new InvalidOperationException(T("歩く人の大きさ、調べる広さと細かさは、0 より大きくしてください。","The walker size, search area, and detail must be greater than 0.","El tamaño del caminante, el área y el detalle deben ser mayores que 0.","行走者大小、调查范围和精细度必须大于 0。","걷는 사람의 크기, 조사 범위, 세밀도는 0보다 커야 합니다."));}
        var Start=Recipe.StartIn(Scene)??throw new InvalidOperationException(T("歩き始める物を、シーンから選んでください。","Choose the object to start walking from in the scene.","Elige en la escena el objeto desde el que empezar a caminar.","请从场景中选择开始行走的物体。","씬에서 걷기 시작할 물체를 선택하세요."));
        var Goal=Recipe.GoalIn(Scene);
        if(Goal==null&&(Recipe.GoalId.Length>0||Recipe.GoalName.Length>0)){throw new InvalidOperationException(T($"終点の「{Recipe.GoalName}」が、シーンにありません。",$"The goal “{Recipe.GoalName}” is not in the scene.",$"El destino “{Recipe.GoalName}” no está en la escena.",$"场景中没有终点“{Recipe.GoalName}”。",$"종점 '{Recipe.GoalName}'이(가) 씬에 없습니다."));}
        if(Scene.Bounds() is not {} Whole){throw new InvalidOperationException(T("シーンに、歩ける当たりがありません。床や地形に StaticMeshCollider か Collider を付けてください。","The scene has no walkable collision. Add StaticMeshCollider or Collider to floors and terrain.","La escena no tiene colisiones transitables. Añade StaticMeshCollider o Collider al suelo y al terreno.","场景中没有可行走的碰撞体。请给地板或地形添加 StaticMeshCollider 或 Collider。","씬에 걸을 수 있는 충돌이 없습니다. 바닥이나 지형에 StaticMeshCollider 또는 Collider를 붙이세요.")+string.Join(T("。",". ",". ","。",". "),Scene.Unread.Take(3)));}

        var Notes=new List<string>(Scene.Unread);
        var Around=new Vector3(Recipe.AroundMeters);
        var Low=Vector3.Max(Whole.Low,Vector3.Min(Start.Place,(Goal??Start).Place)-Around);
        var High=Vector3.Min(Whole.High,Vector3.Max(Start.Place,(Goal??Start).Place)+Around);
        if(Low.X>=High.X||Low.Z>=High.Z){throw new InvalidOperationException(T($"「{Start.Name}」のまわり {Recipe.AroundMeters:0}m に、床がありません。",$"There is no floor within {Recipe.AroundMeters:0}m of “{Start.Name}”.",$"No hay suelo a menos de {Recipe.AroundMeters:0} m de “{Start.Name}”.",$"“{Start.Name}”周围 {Recipe.AroundMeters:0}m 内没有地板。",$"'{Start.Name}' 주위 {Recipe.AroundMeters:0}m에 바닥이 없습니다."));}
        if(Low.X>Whole.Low.X||Low.Z>Whole.Low.Z||High.X<Whole.High.X||High.Z<Whole.High.Z){Notes.Add(T($"始点と終点のまわり {Recipe.AroundMeters:0}m だけを調べました",$"Only {Recipe.AroundMeters:0}m around the start and goal was inspected",$"Solo se analizaron {Recipe.AroundMeters:0} m alrededor del inicio y el destino",$"仅调查了起点和终点周围 {Recipe.AroundMeters:0}m",$"시작점과 종점 주위 {Recipe.AroundMeters:0}m만 조사했습니다"));}
        (Low.Y,High.Y)=(Whole.Low.Y-0.5f,Whole.High.Y+Recipe.WalkerHeightMeters+0.5f);
        var Detail=Recipe.DetailMeters;
        var Least=MathF.Sqrt((High.X-Low.X)*(High.Z-Low.Z)/MostCells);
        // 半径を升目で割り切れるようにして、壁からの余白が広がりすぎないようにする。
        Detail=Recipe.WalkerRadiusMeters/MathF.Ceiling(Recipe.WalkerRadiusMeters/Detail-0.001f);
        if(Detail<Least){
            Detail=Least;
            Notes.Add(T($"広いため、{Detail:0.00}m ごとに粗く調べました。細い通り道は見落とすことがあります",$"The area is large, so it was inspected coarsely at {Detail:0.00}m steps. Narrow paths may be missed",$"El área es grande y se analizó a pasos de {Detail:0.00} m. Puede que se omitan pasos estrechos",$"范围较大，按 {Detail:0.00}m 粗略调查。可能漏掉狭窄通道",$"넓어서 {Detail:0.00}m 간격으로 대략 조사했습니다. 좁은 길은 놓칠 수 있습니다"));
        }
        var Mesh=Build(Recipe,Scene,Low,High,Detail);
        var Floor=new Floors(Mesh);
        var From=Floor.Near(Start.Place,NearMeters+Scene.HalfWidth(Start))??throw new InvalidOperationException(T($"「{Start.Name}」の近くに、歩ける床がありません。",$"There is no walkable floor near “{Start.Name}”.",$"No hay suelo transitable cerca de “{Start.Name}”.",$"“{Start.Name}”附近没有可行走的地板。",$"'{Start.Name}' 근처에 걸을 수 있는 바닥이 없습니다."));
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
            if(To==null){Notes.Add(T($"終点「{Goal.Name}」の近くに、歩ける床がありません",$"There is no walkable floor near the goal “{Goal.Name}”",$"No hay suelo transitable cerca del destino “{Goal.Name}”",$"终点“{Goal.Name}”附近没有可行走的地板",$"종점 '{Goal.Name}' 근처에 걸을 수 있는 바닥이 없습니다"));}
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
        if(Answer==DccFlowAnswer.NotReached){Notes.Add(T($"幅 {2f*(MathF.Ceiling(Recipe.WalkerRadiusMeters/Detail-0.001f)+1f)*Detail:0.0}m より狭い通り道は、実際には通れても、通れないと出ることがあります",$"Paths narrower than {2f*(MathF.Ceiling(Recipe.WalkerRadiusMeters/Detail-0.001f)+1f)*Detail:0.0}m may be reported as impassable even if passable",$"Los pasos de menos de {2f*(MathF.Ceiling(Recipe.WalkerRadiusMeters/Detail-0.001f)+1f)*Detail:0.0} m pueden figurar como intransitables aunque se pueda pasar",$"窄于 {2f*(MathF.Ceiling(Recipe.WalkerRadiusMeters/Detail-0.001f)+1f)*Detail:0.0}m 的通道即使实际可通行，也可能显示为无法通过",$"폭 {2f*(MathF.Ceiling(Recipe.WalkerRadiusMeters/Detail-0.001f)+1f)*Detail:0.0}m보다 좁은 길은 실제로 지날 수 있어도 못 지나는 것으로 나올 수 있습니다"));}
        var Result=Answer switch{
            DccFlowAnswer.Reached=>T($"「{Goal!.Name}」へ歩いて着けます。道のり {Length:0.0}m",$"“{Goal!.Name}” is reachable on foot. Distance {Length:0.0}m",$"Se puede llegar a pie a “{Goal!.Name}”. Recorrido {Length:0.0} m",$"可以步行到达“{Goal!.Name}”。路程 {Length:0.0}m",$"'{Goal!.Name}'까지 걸어서 갈 수 있습니다. 거리 {Length:0.0}m"),
            DccFlowAnswer.NotReached=>T($"「{Goal!.Name}」へは歩いて着けません",$"“{Goal!.Name}” is not reachable on foot",$"No se puede llegar a pie a “{Goal!.Name}”",$"无法步行到达“{Goal!.Name}”",$"'{Goal!.Name}'까지 걸어서 갈 수 없습니다"),
            _=>T("終点を選んでいないので、道のりは調べていません","No goal selected, so distance was not checked","No hay destino elegido, así que no se midió el recorrido","未选择终点，因此未调查路程","종점을 선택하지 않아 거리는 조사하지 않았습니다")
        };
        var Title="";
        if(IsSample){Title=T("【見本の迷路】","[Sample maze] ","[Laberinto de muestra] ","【示例迷宫】","[견본 미로] ");}
        var Summary=T($"{Title}「{Start.Name}」から{Result}。狭い所 {Narrows.Count} か所（幅 {Recipe.NarrowMeters:0.0}m 未満）、行けない場所 {Islands.Count(static Island=>!Island.IsRaised)} か所、高くて登れない所 {Islands.Count(static Island=>Island.IsRaised)} か所、歩ける広さ {Reached:0}m²",$"{Title}From “{Start.Name}”: {Result}. {Narrows.Count} narrow spots (width under {Recipe.NarrowMeters:0.0}m), {Islands.Count(static Island=>!Island.IsRaised)} unreachable places, {Islands.Count(static Island=>Island.IsRaised)} places too high to climb, walkable area {Reached:0}m²",$"{Title}Desde “{Start.Name}”: {Result}. {Narrows.Count} estrechamientos (ancho menor de {Recipe.NarrowMeters:0.0} m), {Islands.Count(static Island=>!Island.IsRaised)} lugares inaccesibles, {Islands.Count(static Island=>Island.IsRaised)} lugares demasiado altos, superficie transitable {Reached:0} m²",$"{Title}从“{Start.Name}”：{Result}。狭窄处 {Narrows.Count} 处（宽度小于 {Recipe.NarrowMeters:0.0}m），无法到达处 {Islands.Count(static Island=>!Island.IsRaised)} 处，过高无法攀登处 {Islands.Count(static Island=>Island.IsRaised)} 处，可行走面积 {Reached:0}m²",$"{Title}'{Start.Name}'에서: {Result}. 좁은 곳 {Narrows.Count}곳(폭 {Recipe.NarrowMeters:0.0}m 미만), 갈 수 없는 곳 {Islands.Count(static Island=>!Island.IsRaised)}곳, 높아서 못 오르는 곳 {Islands.Count(static Island=>Island.IsRaised)}곳, 걸을 수 있는 넓이 {Reached:0}m²");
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
            throw new InvalidOperationException(T("歩ける面を作れませんでした。高さの差が大きすぎないか、調べる広さを確かめてください。（","Could not build a walkable surface. Check that height differences are not too large, and the search area. (","No se pudo crear una superficie transitable. Comprueba que los desniveles no sean demasiado grandes y el área analizada. (","无法生成可行走面。请确认高低差是否过大，并检查调查范围。（","걸을 수 있는 면을 만들지 못했습니다. 높이 차가 너무 크지 않은지, 조사 범위를 확인하세요. (")+Error+T("）",")",")","）",")"));
        }
        if(Mesh.Polygons.Count==0){throw new InvalidOperationException(T("歩ける床がありません。歩く人の大きさと坂の角度を確かめてください。","There is no walkable floor. Check the walker size and slope angle.","No hay suelo transitable. Comprueba el tamaño del caminante y el ángulo de pendiente.","没有可行走的地板。请确认行走者大小和坡度角。","걸을 수 있는 바닥이 없습니다. 걷는 사람의 크기와 경사 각도를 확인하세요."));}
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
