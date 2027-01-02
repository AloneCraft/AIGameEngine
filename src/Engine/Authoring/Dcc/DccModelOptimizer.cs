using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Cooking.VirtualGeometry;
using AIGameEngine.Import.Gltf;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>ゲームのモデルを軽くする設定。元のモデルは変えず、別の名前で書き出す。</summary>
public sealed class DccModelOptimizeRecipe{
    public const string Folder="Assets/Models";
    public const string Suffix=".optimize.json";
    public required string Name{get;set;}
    /// <summary>元のモデル。ゲームのフォルダーから見た GLB の場所。</summary>
    public string Source{get;set;}="";
    /// <summary>残す三角形の割合。</summary>
    public float Ratio{get;set;}=0.5f;
    /// <summary>当たり判定の三角形の数の上限。0 なら作らない。</summary>
    public int CollisionTriangles{get;set;}=200;

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccModelOptimizeRecipe);

    public static DccModelOptimizeRecipe ReadJson(string Json){
        var Recipe=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccModelOptimizeRecipe);
        if(Recipe==null||string.IsNullOrWhiteSpace(Recipe.Source)){throw new InvalidDataException(T("軽くする設定のデータではありません。","This is not optimization settings data.","No son datos de configuración de optimización.","不是轻量化设置数据。","경량화 설정 데이터가 아닙니다."));}
        return Recipe;
    }
}

/// <summary>GLB を読んで数えた大きさ。</summary>
public sealed record DccModelSize(int Vertices,int Triangles,int Parts,long Bytes);

/// <param name="Collision">当たり判定の GLB。作らなければ null。</param>
/// <param name="Error">元の面からのずれの見積もり。大きさに対する割合。</param>
/// <param name="Notes">軽くできなかった所と理由。</param>
public sealed record DccOptimizedModel(byte[] Glb,byte[]? Collision,DccModelSize Before,DccModelSize After,int CollisionTriangles,float Error,IReadOnlyList<string> Notes);

/// <summary>
/// GLB の三角形を減らす。頂点を動かさずに間引くので、材質、絵、骨、表情、動きはそのまま使える。
/// </summary>
public static class DccModelOptimizer{
    public static DccModelSize Measure(byte[] Glb)=>Measure(DccGlbFile.Parse(Glb,""),Glb.Length);

    public static DccModelSize MeasureFile(string ModelPath)=>Measure(DccGlbFile.Parse(File.ReadAllBytes(ModelPath),Folder(ModelPath)),new FileInfo(ModelPath).Length);

    private static string Folder(string ModelPath)=>Path.GetDirectoryName(Path.GetFullPath(ModelPath))!;

    private static DccModelSize Measure(DccGlbFile Model,long Bytes){
        var (Vertices,Triangles,Parts)=(0,0,0);
        foreach(var Primitive in Primitives(Model)){
            if(!IsTriangles(Primitive)||Primitive["attributes"]?["POSITION"] is not {} Position){continue;}
            var Points=(int)Model.Array("accessors")[(int)Position]!["count"]!;
            var Corners=Points;
            if(Primitive["indices"] is {} Indices){Corners=(int)Model.Array("accessors")[(int)Indices]!["count"]!;}
            (Vertices,Triangles,Parts)=(Vertices+Points,Triangles+Corners/3,Parts+1);
        }
        return new(Vertices,Triangles,Parts,Bytes);
    }

    private static IEnumerable<JsonObject> Primitives(DccGlbFile Model)=>Model.Array("meshes").SelectMany(static Mesh=>Mesh!["primitives"]!.AsArray()).Select(static Primitive=>Primitive!.AsObject());

    private static bool IsTriangles(JsonObject Primitive)=>((int?)Primitive["mode"]??4)==4;

    /// <param name="Ratio">残す三角形の割合（0.02～1）。</param>
    /// <param name="CollisionTriangles">当たり判定の三角形の上限。0 なら作らない。</param>
    public static DccOptimizedModel Run(string ModelPath,float Ratio,int CollisionTriangles){
        ArgumentException.ThrowIfNullOrWhiteSpace(ModelPath);
        if(!(Ratio>=0.02f&&Ratio<=1f)){throw new ArgumentOutOfRangeException(nameof(Ratio),T("残す割合は 2～100% で指定してください。","Specify a keep ratio from 2 to 100%.","Indica una proporción a conservar del 2 al 100 %.","保留比例请指定为 2～100%。","남길 비율은 2～100%로 지정하세요."));}
        if(CollisionTriangles is not(0 or >=12 and <=20000)){throw new ArgumentOutOfRangeException(nameof(CollisionTriangles),T("当たり判定の三角形は 12～20000 で指定してください。0 なら作りません。","Specify 12 to 20000 collision triangles. 0 creates none.","Indica de 12 a 20000 triángulos de colisión. Con 0 no se crea.","碰撞三角形请指定 12～20000。0 表示不创建。","충돌 삼각형은 12～20000으로 지정하세요. 0이면 만들지 않습니다."));}
        if(!ModelPath.EndsWith(".glb",StringComparison.OrdinalIgnoreCase)){throw new InvalidDataException(T("GLB のモデルを選んでください。","Choose a GLB model.","Elige un modelo GLB.","请选择 GLB 模型。","GLB 모델을 선택하세요."));}
        var Bytes=File.ReadAllBytes(ModelPath);
        var Model=DccGlbFile.Parse(Bytes,Folder(ModelPath));
        var Before=Measure(Model,Bytes.Length);
        foreach(var Name in Model.Array("extensionsUsed").Select(static Entry=>(string?)Entry)){
            if(Name is "KHR_draco_mesh_compression" or "EXT_meshopt_compression" or "EXT_mesh_gpu_instancing"){throw new InvalidDataException(T($"この GLB が使う書き方（{Name}）には対応していません。使わずに書き出してください。",$"The feature this GLB uses ({Name}) is not supported. Export without it.",$"No se admite la característica que usa este GLB ({Name}). Expórtalo sin ella.",$"不支持此 GLB 使用的写法（{Name}）。请不使用它导出。",$"이 GLB가 사용하는 방식({Name})은 지원하지 않습니다. 사용하지 말고 내보내세요."));}
        }
        if(Before.Triangles==0){throw new InvalidDataException(T("モデルに、三角形の形がありません。","The model has no triangle geometry.","El modelo no tiene geometría de triángulos.","模型中没有三角形形状。","모델에 삼각형 형태가 없습니다."));}
        var Notes=new List<string>();
        var Error=0f;
        foreach(var Mesh in Model.Array("meshes")){Error=Math.Max(Error,Simplify(Model,Mesh!.AsObject(),Ratio,Notes));}
        var Glb=Model.ToBytes();
        var After=Measure(Glb);
        if(Ratio<1f&&After.Triangles>=Before.Triangles*0.95f){Notes.Add(T("継ぎ目や角が多く、三角形をほとんど減らせませんでした。","There are many seams and corners, so triangles could hardly be reduced.","Hay muchas costuras y esquinas, así que apenas se pudieron reducir triángulos.","接缝和棱角较多，几乎无法减少三角形。","이음새와 모서리가 많아 삼각형을 거의 줄이지 못했습니다."));}
        byte[]? Collision=null;
        var CollisionCount=0;
        if(CollisionTriangles>0){
            var Shape=DccCharacterModel.Parse(Glb,"");
            if(Shape.Skeleton!=null){Notes.Add(T("骨で動く形なので、当たり判定は作っていません。カプセルなどの Collider を使ってください。","This shape is bone-animated, so no collision was created. Use a Collider such as a capsule.","Es una forma animada con huesos, así que no se creó colisión. Usa un Collider como una cápsula.","这是骨骼驱动的形状，因此未创建碰撞体。请使用胶囊体等 Collider。","뼈로 움직이는 형태라 충돌 판정을 만들지 않았습니다. 캡슐 등의 Collider를 사용하세요."));}
            else{(Collision,CollisionCount)=BuildCollision(Shape,CollisionTriangles);}
        }
        return new(Glb,Collision,Before,After,CollisionCount,Error,Notes);
    }

    /// <returns>形の大きさに対する、ずれの割合。</returns>
    private static float Simplify(DccGlbFile Model,JsonObject Mesh,float Ratio,List<string> Notes){
        var Parts=new List<(JsonObject Primitive,Vector3[] Positions,uint[] Indices)>();
        foreach(var Node in Mesh["primitives"]!.AsArray()){
            var Primitive=Node!.AsObject();
            if(!IsTriangles(Primitive)||Primitive["attributes"]?["POSITION"] is not {} Position){
                Notes.Add(T("三角形でない部分は、そのまま残しました。","Non-triangle parts were left as they are.","Las partes que no son triángulos se dejaron como estaban.","非三角形部分保持原样。","삼각형이 아닌 부분은 그대로 남겼습니다."));
                continue;
            }
            var Positions=Vectors(Model.Read((int)Position));
            uint[] Indices;
            if(Primitive["indices"] is {} Corners){
                var Values=Model.Read((int)Corners);
                Indices=new uint[Values.Count/3*3];
                for(var Index=0;Index<Indices.Length;Index++){Indices[Index]=(uint)ReadIndex(Values,Index);}
            }else{
                Indices=[..Enumerable.Range(0,Positions.Length/3*3).Select(static Index=>(uint)Index)];
            }
            if(Indices.Length==0){continue;}
            if(Indices.Any(Index=>Index>=Positions.Length)){throw new InvalidDataException(T("モデルの三角形が、ない頂点を指しています。","A model triangle refers to a missing vertex.","Un triángulo del modelo apunta a un vértice inexistente.","模型的三角形指向了不存在的顶点。","모델의 삼각형이 없는 정점을 가리킵니다."));}
            Parts.Add((Primitive,Positions,Indices));
        }
        if(Parts.Count==0||Ratio>=1f){return 0f;}
        // 材質の境目の頂点を動かすと、すき間が見える
        var Owners=new Dictionary<Vector3,int>();
        for(var Part=0;Part<Parts.Count;Part++){
            foreach(var Corner in Parts[Part].Indices){
                var Place=Parts[Part].Positions[Corner];
                if(!Owners.TryGetValue(Place,out var Owner)){Owners.Add(Place,Part);}
                else if(Owner!=Part){Owners[Place]=-1;}
            }
        }
        // 法線や絵のずれと位置のずれを、どんな大きさのモデルでも同じ重さで比べる
        var (Low,High)=(new Vector3(float.MaxValue),new Vector3(float.MinValue));
        foreach(var Place in Owners.Keys){(Low,High)=(Vector3.Min(Low,Place),Vector3.Max(High,Place));}
        var Extent=Math.Max((High-Low).X,Math.Max((High-Low).Y,(High-Low).Z));
        if(!(Extent>0f)){return 0f;}
        var Most=0f;
        foreach(var (Primitive,Positions,Indices) in Parts){
            var Attributes=Primitive["attributes"]!.AsObject();
            var Normals=Attributes["NORMAL"] is {} Normal?Vectors(Model.Read((int)Normal)):DccCharacterModel.Smooth(Positions,[..Indices.Select(static Index=>(int)Index)]);
            var Uvs=Attributes["TEXCOORD_0"] is {} Uv?Model.Read((int)Uv):null;
            var Vertices=new SimplifierVertex[Positions.Length];
            var Locked=new HashSet<uint>();
            for(var Vertex=0;Vertex<Vertices.Length;Vertex++){
                var Coordinate=Uvs==null?Vector2.Zero:new Vector2(Uvs.Number(Vertex,0),Uvs.Number(Vertex,1));
                Vertices[Vertex]=new((Positions[Vertex]-Low)/Extent,Normals[Vertex],Coordinate);
                if(Owners.TryGetValue(Positions[Vertex],out var Owner)&&Owner<0){Locked.Add((uint)Vertex);}
            }
            var Result=QuadricSimplifier.Simplify(Vertices,Indices,Locked,Math.Max(1,(int)MathF.Ceiling(Indices.Length/3*Ratio)));
            if(Result.Indices.Length==0){continue;}
            Most=Math.Max(Most,Result.Error);
            Write(Model,Primitive,Result.Indices,Positions.Length);
        }
        return Most;
    }

    /// <summary>残った頂点だけを、全部の値と一緒に詰め直す。</summary>
    private static void Write(DccGlbFile Model,JsonObject Primitive,uint[] Indices,int Count){
        var Places=new int[Count];
        Array.Fill(Places,-1);
        var Kept=new List<int>();
        var Corners=new int[Indices.Length];
        for(var Corner=0;Corner<Indices.Length;Corner++){
            var Old=(int)Indices[Corner];
            if(Places[Old]<0){
                Places[Old]=Kept.Count;
                Kept.Add(Old);
            }
            Corners[Corner]=Places[Old];
        }
        int[] Items=[..Kept];
        void Move(JsonObject Attributes){
            foreach(var (Name,Value) in Attributes.ToArray()){Attributes[Name]=Model.Add(Model.Read((int)Value!).Pick(Items),WithRange:Name=="POSITION");}
        }
        Move(Primitive["attributes"]!.AsObject());
        foreach(var Target in Primitive["targets"] as JsonArray??[]){Move(Target!.AsObject());}
        Primitive["indices"]=Model.AddIndices(Corners);
    }

    private static int ReadIndex(DccGlbValues Values,int Index){
        // 浮動小数では、大きな番号を正しく表せない
        if(Values.ComponentType==5125){return checked((int)BitConverter.ToUInt32(Values.Data,Index*4));}
        return (int)(Values with{Normalized=false}).Number(Index,0);
    }

    private static Vector3[] Vectors(DccGlbValues Values){
        if(Values.Width!=3){throw new InvalidDataException(T("モデルの頂点の書き方を読めません。","Cannot read how the model vertices are written.","No se puede leer cómo están escritos los vértices del modelo.","无法读取模型顶点的写法。","모델 정점의 작성 방식을 읽을 수 없습니다."));}
        var Result=new Vector3[Values.Count];
        for(var Index=0;Index<Result.Length;Index++){Result[Index]=new(Values.Number(Index,0),Values.Number(Index,1),Values.Number(Index,2));}
        return Result;
    }

    /// <summary>見た目の部分や材質を分けずに、1 つの粗い形にする。</summary>
    private static (byte[] Glb,int Triangles) BuildCollision(DccCharacterModel Shape,int Most){
        var Numbers=new Dictionary<Vector3,uint>();
        var Points=new List<Vector3>();
        var Indices=new List<uint>();
        foreach(var Part in Shape.Parts){
            for(var Corner=0;Corner<Part.Indices.Length;Corner+=3){
                var Face=new uint[3];
                for(var Side=0;Side<3;Side++){
                    var Place=Part.Positions[Part.Indices[Corner+Side]];
                    if(!Numbers.TryGetValue(Place,out Face[Side])){
                        Numbers.Add(Place,Face[Side]=(uint)Points.Count);
                        Points.Add(Place);
                    }
                }
                if(Face[0]!=Face[1]&&Face[1]!=Face[2]&&Face[2]!=Face[0]){Indices.AddRange(Face);}
            }
        }
        if(Indices.Count==0){throw new InvalidDataException(T("当たり判定にできる面がありません。","There are no faces usable for collision.","No hay caras utilizables para la colisión.","没有可用作碰撞体的面。","충돌 판정에 쓸 수 있는 면이 없습니다."));}
        var Size=Shape.Maximum-Shape.Minimum;
        var Extent=Math.Max(Size.X,Math.Max(Size.Y,Size.Z));
        uint[] Result=[..Indices];
        if(Result.Length/3>Most){
            SimplifierVertex[] Vertices=[..Points.Select(Place=>new SimplifierVertex((Place-Shape.Minimum)/Extent,Vector3.UnitY,Vector2.Zero))];
            var Simple=QuadricSimplifier.Simplify(Vertices,Result,new HashSet<uint>(),Most);
            if(Simple.Indices.Length>0){Result=Simple.Indices;}
        }
        int[] Used=[..Result.Distinct().Select(static Index=>(int)Index)];
        var Places=Used.Select(static (Old,Index)=>(Old,Index)).ToDictionary(static Pair=>(uint)Pair.Old,static Pair=>Pair.Index);
        // エンジンの向きから glTF の向きへ戻すと鏡になるので、面の回る向きも逆にする
        Vector3[] Written=[..Used.Select(Old=>GltfAxisConversion.ConvertVector(Points[Old]))];
        var Corners=new int[Result.Length];
        for(var Corner=0;Corner<Corners.Length;Corner+=3){(Corners[Corner],Corners[Corner+1],Corners[Corner+2])=(Places[Result[Corner]],Places[Result[Corner+2]],Places[Result[Corner+1]]);}
        var Output=new DccGlbFile();
        Output.Add("meshes",new JsonObject{["name"]="当たり判定",["primitives"]=new JsonArray(new JsonObject{
            ["attributes"]=new JsonObject{["POSITION"]=Output.AddVectors(Written),["NORMAL"]=Output.AddVectors(DccCharacterModel.Smooth(Written,Corners))},["indices"]=Output.AddIndices(Corners)
        })});
        Output.Add("nodes",new JsonObject{["name"]="当たり判定",["mesh"]=0});
        Output.Add("scenes",new JsonObject{["nodes"]=new JsonArray(0)});
        Output.Root["scene"]=0;
        return (Output.ToBytes(),Corners.Length/3);
    }
}
