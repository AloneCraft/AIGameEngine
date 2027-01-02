using System.Numerics;
using AIGameEngine.Contracts;

namespace AIGameEngine.Authoring.Dcc;

/// <param name="Parts">幹、葉の順。葉を落とした冬の木は、幹だけになる。</param>
/// <param name="Collision">幹の当たり。低木では null。</param>
/// <param name="LeafColorHex">葉の色。葉がなければ null。</param>
/// <param name="MaxWindSwayMeters">風で、てっぺんが動く一番大きな幅。</param>
public sealed record DccFoliageModel(
    IReadOnlyList<DccMeshPart> Parts,
    DccMeshPart? Collision,
    string TrunkColorHex,
    string? LeafColorHex,
    float MaxWindSwayMeters,
    string Summary){
    public int TriangleCount=>this.Parts.Sum(static Part=>Part.Mesh.TriangleCount);
    public int VertexCount=>this.Parts.Sum(static Part=>Part.Mesh.Positions.Length);
}

/// <summary>木と低木の形を作る。幹も葉も閉じた形で、高さは指定の値にそろえる。</summary>
public static class DccFoliageGenerator{
    /// <summary>坂でも根元が浮かないように、地面の下へ伸ばす長さ。</summary>
    private const float Root=0.2f;

    public static DccFoliageModel Generate(DccFoliageRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Height=Math.Clamp(Recipe.HeightMeters,0.3f,20f);
        var Width=Math.Clamp(Recipe.CanopyRadiusMeters,0.2f,8f);
        var Count=Math.Clamp(Recipe.BranchCount,2,10);
        var IsBare=Recipe.Season==DccSeasonKind.Winter&&Recipe.Kind is DccFoliageKind.OakTree or DccFoliageKind.SakuraTree;
        var Random=new DccRandom(Recipe.Seed,907u);
        var Wood=new Shape();
        var Leaves=new Shape();
        var Thick=Math.Clamp(Height*0.035f,0.02f,0.4f);
        switch(Recipe.Kind){
            case DccFoliageKind.PineTree:
                Wood.Tube([new(0,-Root,0),new(0,Height*0.2f,0),new(0,Height*0.9f,0)],[Thick*1.3f,Thick,Thick*0.3f],7);
                for(var Layer=0;Layer<Count;Layer++){
                    var Part=Layer/(float)Count;
                    var Bottom=Height*(0.18f+0.72f*Part);
                    var Top=Layer==Count-1?Height:Math.Min(Height,Bottom+Height*1.35f/Count);
                    Leaves.Cone(Bottom,Top,Width*(1f-0.78f*Part),14,ref Random);
                }
                break;
            case DccFoliageKind.MeadowBush:
                for(var Index=0;Index<Count;Index++){
                    var Way=Around(Index,Count,ref Random);
                    var Away=Width*0.45f;
                    var Size=new Vector3(Width*0.55f,Height*(0.34f+0.1f*Unit(ref Random)),Width*0.55f);
                    Wood.Tube([new(Way.X*0.04f,-Root*0.5f,Way.Z*0.04f),Way*Away*0.7f+new Vector3(0,Height*0.4f,0)],[Thick,Thick*0.5f],5);
                    Leaves.Blob(Way*Away+new Vector3(0,Size.Y*0.95f,0),Size,ref Random);
                }
                Leaves.Blob(new(0,Height*0.6f,0),new(Width*0.5f,Height*0.4f,Width*0.5f),ref Random);
                break;
            default:
                var Lean=new Vector3(Unit(ref Random)-0.5f,0,Unit(ref Random)-0.5f)*Width*0.25f;
                var Fork=new Vector3(0,Height*0.42f,0)+Lean*0.5f;
                var Crown=new Vector3(0,Height*0.78f,0)+Lean;
                Wood.Tube([new(0,-Root,0),new(0,Height*0.06f,0),Fork,Crown],[Thick*1.7f,Thick*1.1f,Thick*0.8f,Thick*0.3f],8);
                for(var Index=0;Index<Count;Index++){
                    var Way=Around(Index,Count,ref Random);
                    var Tip=new Vector3(0,Height*(0.58f+0.2f*(Index%2)+0.06f*Unit(ref Random)),0)+Lean*0.7f+Way*Width*0.62f;
                    var Base=Vector3.Lerp(Fork,Crown,0.45f*Index/Count);
                    Wood.Tube([Base,Vector3.Lerp(Base,Tip,0.55f)-new Vector3(0,Height*0.02f,0),Tip],[Thick*0.55f,Thick*0.38f,Thick*0.14f],5);
                    if(IsBare){
                        // 葉のない木は、枝先を細かく分ける。
                        for(var Twig=0;Twig<4;Twig++){
                            var From=Vector3.Lerp(Base,Tip,0.55f+0.11f*Twig);
                            var Out=Around(Twig,4,ref Random)*Width*0.3f+Way*Width*0.14f+new Vector3(0,Height*0.1f,0);
                            Wood.Tube([From,From+Out],[Thick*0.2f,Thick*0.05f],4);
                        }
                    }else{Leaves.Blob(Tip,new Vector3(0.5f,0.38f,0.5f)*Width*(0.9f+0.25f*Unit(ref Random)),ref Random);}
                }
                if(!IsBare){Leaves.Blob(Crown+new Vector3(0,Height*0.04f,0),new Vector3(0.62f,0.45f,0.62f)*Width,ref Random);}
                break;
        }
        var Tallest=Math.Max(Wood.Highest,Leaves.Highest);
        var (TrunkHex,LeafHex)=ColorsOf(Recipe.Kind,Recipe.Season);
        var Parts=new List<DccMeshPart>{new("Trunk",Wood.Build(Height/Tallest),Linear(TrunkHex))};
        if(!Leaves.IsEmpty){Parts.Add(new("Leaves",Leaves.Build(Height/Tallest),Linear(LeafHex)));}
        DccMeshPart? Collision=null;
        if(Recipe.Kind!=DccFoliageKind.MeadowBush){
            var Post=new Shape();
            Post.Tube([new(0,-Root,0),new(0,Height*0.6f,0)],[Thick*1.3f,Thick],8);
            Collision=new("Trunk",Post.Build(1f),Linear(TrunkHex));
        }
        var Sway=Math.Clamp(Math.Max(Recipe.WindSpeedMps,0f)*0.012f*(1f+Math.Clamp(Recipe.WindTurbulence,0f,1f))*Height/4f,0f,Height*0.12f);
        string? Leaf=null;
        if(!Leaves.IsEmpty){Leaf=LeafHex;}
        var Model=new DccFoliageModel(Parts,Collision,TrunkHex,Leaf,Sway,"");
        return Model with{Summary=UiText.T($"「{Recipe.Name}」{NameOf(Recipe.Kind)}・{NameOf(Recipe.Season)} · 高さ {Height:0.0}m · {Model.TriangleCount} 三角形 · 揺れ 最大 {Sway*100f:0}cm",$"“{Recipe.Name}” {NameOf(Recipe.Kind)}, {NameOf(Recipe.Season)} · height {Height:0.0}m · {Model.TriangleCount} triangles · max sway {Sway*100f:0}cm",$"“{Recipe.Name}” {NameOf(Recipe.Kind)}, {NameOf(Recipe.Season)} · altura {Height:0.0} m · {Model.TriangleCount} triángulos · balanceo máx. {Sway*100f:0} cm",$"“{Recipe.Name}”{NameOf(Recipe.Kind)}·{NameOf(Recipe.Season)} · 高 {Height:0.0}m · {Model.TriangleCount} 个三角形 · 最大摇摆 {Sway*100f:0}cm",$"'{Recipe.Name}' {NameOf(Recipe.Kind)}·{NameOf(Recipe.Season)} · 높이 {Height:0.0}m · 삼각형 {Model.TriangleCount}개 · 최대 흔들림 {Sway*100f:0}cm")};
    }

    public static string NameOf(DccFoliageKind Kind)=>Kind switch{
        DccFoliageKind.OakTree=>UiText.T("広葉樹","Broadleaf tree","Árbol de hoja ancha","阔叶树","활엽수"),
        DccFoliageKind.PineTree=>UiText.T("針葉樹","Conifer","Conífera","针叶树","침엽수"),
        DccFoliageKind.SakuraTree=>UiText.T("桜","Cherry tree","Cerezo","樱树","벚나무"),
        _=>UiText.T("低木","Shrub","Arbusto","灌木","관목")
    };
    public static string NameOf(DccSeasonKind Season)=>Season switch{
        DccSeasonKind.Spring=>UiText.T("春","Spring","Primavera","春","봄"),
        DccSeasonKind.Summer=>UiText.T("夏","Summer","Verano","夏","여름"),
        DccSeasonKind.Autumn=>UiText.T("秋","Autumn","Otoño","秋","가을"),
        _=>UiText.T("冬","Winter","Invierno","冬","겨울")
    };

    private static (string Trunk,string Leaf) ColorsOf(DccFoliageKind Kind,DccSeasonKind Season)=>Kind switch{
        DccFoliageKind.SakuraTree=>("#59413A",Season switch{DccSeasonKind.Spring=>"#F6A8C8",DccSeasonKind.Summer=>"#4C8F45",_=>"#C2573A"}),
        // 針葉樹は一年中緑で、冬は雪をかぶった淡い色にする。
        DccFoliageKind.PineTree=>("#5A4030",Season switch{DccSeasonKind.Spring=>"#4A8A4C",DccSeasonKind.Summer=>"#2F6B3A",DccSeasonKind.Autumn=>"#3F6B3A",_=>"#A9C4BE"}),
        DccFoliageKind.MeadowBush=>("#63462F",Season switch{DccSeasonKind.Spring=>"#7CC45C",DccSeasonKind.Summer=>"#3B8E3A",DccSeasonKind.Autumn=>"#B8742C",_=>"#8E8C70"}),
        _=>("#63462F",Season switch{DccSeasonKind.Spring=>"#6CC45C",DccSeasonKind.Summer=>"#3B8E3A",_=>"#D96B27"})
    };

    /// <summary>画面の色（#RRGGBB）を、光の計算に使う値にする。</summary>
    internal static Vector3 Linear(string Hex){
        static float Channel(byte Value){
            var Part=Value/255f;
            if(Part<=0.04045f){return Part/12.92f;}
            return MathF.Pow((Part+0.055f)/1.055f,2.4f);
        }
        var (R,G,B)=DccAiCommandService.ParseHexColor(Hex);
        return new(Channel(R),Channel(G),Channel(B));
    }

    private static float Unit(ref DccRandom Random)=>(float)Random.NextUnit();
    private static Vector3 Around(int Index,int Count,ref DccRandom Random){
        var (Sin,Cos)=MathF.SinCos(MathF.Tau*(Index+0.5f*Unit(ref Random))/Count);
        return new(Cos,0,Sin);
    }

    /// <summary>閉じた形を足していく入れ物。</summary>
    private sealed class Shape{
        private static readonly (Vector3[] Points,int[] Indices) Ball=MakeBall();
        private readonly List<Vector3> Positions=[];
        private readonly List<Vector3> Normals=[];
        private readonly List<Vector2> Uvs=[];
        private readonly List<int> Indices=[];

        public bool IsEmpty=>this.Positions.Count==0;
        public float Highest{get;private set;}

        public DccMeshData Build(float Tall){
            var Squash=new Vector3(1f,Tall,1f);
            return new(){
                Positions=[..this.Positions.Select(Point=>Point.Y>0f?Point*Squash:Point)],
                Normals=[..this.Normals.Select(Normal=>Vector3.Normalize(Normal/Squash))],
                Uvs=[..this.Uvs],
                Indices=[..this.Indices]
            };
        }

        /// <summary>点をつなぐ管。両端をふさぐ。</summary>
        public void Tube(ReadOnlySpan<Vector3> Path,ReadOnlySpan<float> Radii,int Sides){
            var First=this.Positions.Count;
            for(var Ring=0;Ring<Path.Length;Ring++){
                var Way=Vector3.Normalize(Path[Math.Min(Ring+1,Path.Length-1)]-Path[Math.Max(Ring-1,0)]);
                var Side=Vector3.Normalize(Vector3.Cross(Way,MathF.Abs(Way.X)<0.9f?Vector3.UnitX:Vector3.UnitZ));
                var Other=Vector3.Cross(Side,Way);
                for(var Index=0;Index<Sides;Index++){
                    var (Sin,Cos)=MathF.SinCos(MathF.Tau*Index/Sides);
                    var Out=Side*Cos+Other*Sin;
                    this.Point(Path[Ring]+Out*Radii[Ring],Out,new(Index/(float)Sides,Path[Ring].Y));
                }
            }
            for(var Ring=0;Ring+1<Path.Length;Ring++){
                for(var Index=0;Index<Sides;Index++){
                    var (A,B)=(First+Ring*Sides+Index,First+Ring*Sides+(Index+1)%Sides);
                    this.Face(A,B,B+Sides);
                    this.Face(A,B+Sides,A+Sides);
                }
            }
            this.Cap(First,Sides,Path[0],Path[0]-Path[1]);
            this.Cap(First+(Path.Length-1)*Sides,Sides,Path[^1],Path[^1]-Path[^2]);
        }

        private void Cap(int Ring,int Sides,Vector3 Middle,Vector3 Out){
            Out=Vector3.Normalize(Out);
            var First=this.Positions.Count;
            for(var Index=0;Index<Sides;Index++){this.Point(this.Positions[Ring+Index],Out,this.Uvs[Ring+Index]);}
            this.Point(Middle,Out,new(0.5f,0.5f));
            for(var Index=0;Index<Sides;Index++){this.Face(First+Index,First+(Index+1)%Sides,First+Sides);}
        }

        /// <summary>縁がぎざぎざの、下をふさいだ円すい。</summary>
        public void Cone(float Bottom,float Top,float Radius,int Sides,ref DccRandom Random){
            var First=this.Positions.Count;
            var Slope=Radius/Math.Max(Top-Bottom,0.01f);
            var Turn=Unit(ref Random)*MathF.Tau;
            for(var Index=0;Index<Sides;Index++){
                var (Sin,Cos)=MathF.SinCos(Turn+MathF.Tau*Index/Sides);
                var Long=Radius*(0.84f+0.16f*(Index%2)+0.08f*(Unit(ref Random)-0.5f));
                var Out=new Vector3(Cos,Slope,Sin);
                this.Point(new(Cos*Long,Bottom-0.12f*Radius*(Index%2),Sin*Long),Out,new(Index/(float)Sides,0));
                this.Point(new(0,Top,0),Out,new(Index/(float)Sides,1));
            }
            for(var Index=0;Index<Sides;Index++){this.Face(First+Index*2,First+(Index+1)%Sides*2,First+Index*2+1);}
            var Under=this.Positions.Count;
            for(var Index=0;Index<Sides;Index++){this.Point(this.Positions[First+Index*2],-Vector3.UnitY,new(Index/(float)Sides,0));}
            this.Point(new(0,Bottom+0.1f*Radius,0),-Vector3.UnitY,new(0.5f,0.5f));
            for(var Index=0;Index<Sides;Index++){this.Face(Under+Index,Under+(Index+1)%Sides,Under+Sides);}
        }

        /// <summary>でこぼこの丸い葉の房。</summary>
        public void Blob(Vector3 Middle,Vector3 Size,ref DccRandom Random){
            var First=this.Positions.Count;
            var (Points,Faces)=Ball;
            foreach(var Point in Points){
                var Out=Point*(0.88f+0.24f*Unit(ref Random));
                this.Point(Middle+Out*Size,Point/Size,new(Point.X*0.5f+0.5f,Point.Y*0.5f+0.5f));
            }
            for(var At=0;At<Faces.Length;At+=3){this.Face(First+Faces[At],First+Faces[At+1],First+Faces[At+2]);}
        }

        private void Point(Vector3 Position,Vector3 Normal,Vector2 Uv){
            this.Positions.Add(Position);
            this.Normals.Add(Vector3.Normalize(Normal));
            this.Uvs.Add(Uv);
            this.Highest=Math.Max(this.Highest,Position.Y);
        }

        /// <summary>法線の向く側が表になる順で足す。</summary>
        private void Face(int A,int B,int C){
            var Out=Vector3.Cross(this.Positions[B]-this.Positions[A],this.Positions[C]-this.Positions[A]);
            if(Out.LengthSquared()<1e-14f){return;}
            if(Vector3.Dot(Out,this.Normals[A]+this.Normals[B]+this.Normals[C])<0f){(B,C)=(C,B);}
            this.Indices.AddRange([A,B,C]);
        }

        /// <summary>正二十面体の面を 4 つに分けた球。</summary>
        private static (Vector3[],int[]) MakeBall(){
            var T=(1f+MathF.Sqrt(5f))*0.5f;
            List<Vector3> Points=[..new Vector3[]{
                new(-1,T,0),new(1,T,0),new(-1,-T,0),new(1,-T,0),new(0,-1,T),new(0,1,T),new(0,-1,-T),new(0,1,-T),new(T,0,-1),new(T,0,1),new(-T,0,-1),new(-T,0,1)
            }.Select(Vector3.Normalize)];
            int[] Faces=[0,11,5,0,5,1,0,1,7,0,7,10,0,10,11,1,5,9,5,11,4,11,10,2,10,7,6,7,1,8,3,9,4,3,4,2,3,2,6,3,6,8,3,8,9,4,9,5,2,4,11,6,2,10,8,6,7,9,8,1];
            var Middles=new Dictionary<(int,int),int>();
            int Middle(int A,int B){
                var Key=(Math.Min(A,B),Math.Max(A,B));
                if(!Middles.TryGetValue(Key,out var Index)){
                    Index=Points.Count;
                    Points.Add(Vector3.Normalize(Points[A]+Points[B]));
                    Middles.Add(Key,Index);
                }
                return Index;
            }
            var Result=new List<int>();
            for(var At=0;At<Faces.Length;At+=3){
                var (A,B,C)=(Faces[At],Faces[At+1],Faces[At+2]);
                var (Ab,Bc,Ca)=(Middle(A,B),Middle(B,C),Middle(C,A));
                Result.AddRange([A,Ab,Ca,B,Bc,Ab,C,Ca,Bc,Ab,Bc,Ca]);
            }
            return ([..Points],[..Result]);
        }
    }
}
