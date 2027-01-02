using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Contracts;
using AIGameEngine.Geometry;
using AIGameEngine.Import.Gltf;
using AIGameEngine.Studio;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public enum DccScenePointKind{Thing,PlayerStart,Character,Boss}

/// <summary>シーンの物と、その場所（世界の座標。X=右、Y=上、Z=奥）。</summary>
public sealed record DccScenePoint(string Id,string Name,Vector3 Place,DccScenePointKind Kind=DccScenePointKind.Thing);

/// <summary>
/// シーンの、動かない当たりの三角形。ゲームの物理と同じ部品（<c>StaticMeshCollider</c> と <c>Collider</c>）から集める。
/// 触れるだけの物と動く物は含めない。読めない物は <see cref="Unread"/> に残す。
/// </summary>
public sealed class DccSceneSolids{
    private const string Runtime="AIGameEngine.Runtime.";
    private readonly string GameDirectory;
    /// <summary>ひな形から作ったゲームの、素材の元の場所。ゲームに写していない素材は、ここにある。</summary>
    private readonly string? TemplateDirectory;
    private readonly Func<JsonObject,bool>? Skip;
    private readonly Dictionary<string,(Vector3[] Corners,string? Problem)> Shapes=new(StringComparer.Ordinal);
    private readonly List<Vector3> Triangles=[];
    private readonly List<int> Owners=[];
    private readonly List<DccScenePoint> Objects=[];
    private readonly List<(Vector3 Low,Vector3 High)> Spans=[];
    private readonly List<string> Problems=[];
    private readonly Dictionary<(int X,int Z),List<int>> Buckets=[];
    private float BucketSize=1f;

    private DccSceneSolids(string GameDirectory,Func<JsonObject,bool>? Skip){
        this.GameDirectory=GameDirectory;
        this.Skip=Skip;
        if(GameDirectory.Length>0){this.TemplateDirectory=TemplateAssets.SourceDirectory(GameDirectory);}
    }

    /// <summary>三角形の角。3 つずつで 1 枚。外から見た面が表になる並び。</summary>
    public IReadOnlyList<Vector3> Corners=>this.Triangles;
    public IReadOnlyList<DccScenePoint> Points=>this.Objects;
    public IReadOnlyList<string> Unread=>this.Problems;

    /// <param name="Skip">当たりを読まない物。</param>
    public static DccSceneSolids Read(string SceneText,string GameDirectory,Func<JsonObject,bool>? Skip=null){
        ArgumentNullException.ThrowIfNull(SceneText);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        var Root=JsonNode.Parse(SceneComposition.Expand(SceneText,GameDirectory))?["root"]?.AsObject()??throw new InvalidDataException(T("シーンにルートがありません。","The scene has no root.","La escena no tiene raíz.","场景没有根节点。","씬에 루트가 없습니다."));
        var Made=new DccSceneSolids(GameDirectory,Skip);
        Made.Visit(Root,Matrix4x4.Identity);
        Made.Index();
        return Made;
    }

    /// <summary>形から作る。見本と試験で使う。</summary>
    internal static DccSceneSolids FromBoxes(IEnumerable<(string Name,Vector3 Middle,Vector3 Size)> Boxes,IEnumerable<DccScenePoint> Points){
        var Made=new DccSceneSolids("",null);
        foreach(var (Name,Middle,Size) in Boxes){
            Made.Objects.Add(new(Name,Name,Middle));
            Made.Spans.Add(Empty);
            Made.Add(Corner(ProceduralMeshFactory.CreateBox(Size)),Matrix4x4.CreateTranslation(Middle));
        }
        foreach(var Point in Points){
            Made.Objects.Add(Point);
            Made.Spans.Add(Empty);
        }
        Made.Index();
        return Made;
    }

    /// <summary>物の当たりの、置いた場所からの水平の広がり（m）。当たりがなければ 0。</summary>
    internal float HalfWidth(DccScenePoint Point){
        var (Low,High)=this.Spans[this.Objects.IndexOf(Point)];
        if(Low.X>High.X){return 0f;}
        return new Vector2(High.X-Low.X,High.Z-Low.Z).Length()*0.5f;
    }

    /// <summary>全部の当たりを囲む箱。当たりがなければ null。</summary>
    public (Vector3 Low,Vector3 High)? Bounds(){
        if(this.Triangles.Count==0){return null;}
        var Low=new Vector3(float.PositiveInfinity);
        var High=new Vector3(float.NegativeInfinity);
        foreach(var Corner in this.Triangles){
            Low=Vector3.Min(Low,Corner);
            High=Vector3.Max(High,Corner);
        }
        return (Low,High);
    }

    /// <summary>
    /// その場所の地面。重なった物のうち、水平に一番広い物の、一番上の面を地面とみなす。その上に別の物（岩や建物）があれば <paramref name="IsCovered"/> を真にする。
    /// </summary>
    public bool TryGround(float X,float Z,out float Height,out Vector3 Normal,out bool IsCovered){
        Height=float.NegativeInfinity;
        Normal=Vector3.UnitY;
        IsCovered=false;
        if(!this.Buckets.TryGetValue(this.BucketOf(X,Z),out var Bucket)){return false;}
        var Ground=-1;
        var Widest=-1f;
        var Highest=float.NegativeInfinity;
        foreach(var Triangle in Bucket){
            if(!this.TryHeight(Triangle,X,Z,out var Here)){continue;}
            Highest=Math.Max(Highest,Here);
            var Owner=this.Owners[Triangle];
            var (Low,High)=this.Spans[Owner];
            var Area=(High.X-Low.X)*(High.Z-Low.Z);
            if(Owner!=Ground&&Area<=Widest||Owner==Ground&&Here<=Height){continue;}
            (Ground,Widest,Height)=(Owner,Area,Here);
            var A=this.Triangles[Triangle*3];
            Normal=Vector3.Normalize(Vector3.Cross(this.Triangles[Triangle*3+1]-A,this.Triangles[Triangle*3+2]-A));
            if(Normal.Y<0f){Normal=-Normal;}
        }
        IsCovered=Highest>Height+0.05f;
        return Ground>=0;
    }

    private bool TryHeight(int Triangle,float X,float Z,out float Height){
        var A=this.Triangles[Triangle*3];
        var B=this.Triangles[Triangle*3+1];
        var C=this.Triangles[Triangle*3+2];
        Height=0f;
        var Area=(B.X-A.X)*(C.Z-A.Z)-(C.X-A.X)*(B.Z-A.Z);
        if(MathF.Abs(Area)<1e-9f){return false;}
        var U=((X-A.X)*(C.Z-A.Z)-(C.X-A.X)*(Z-A.Z))/Area;
        var V=((B.X-A.X)*(Z-A.Z)-(X-A.X)*(B.Z-A.Z))/Area;
        if(U<-1e-5f||V<-1e-5f||U+V>1.00001f){return false;}
        Height=A.Y+(B.Y-A.Y)*U+(C.Y-A.Y)*V;
        return true;
    }

    private void Visit(JsonObject Node,Matrix4x4 Parent){
        var Components=ScenePreviewGeometry.ComponentsOf(Node);
        var World=ScenePreviewGeometry.WorldOf(Components,Parent);
        JsonObject? Part(string Type){
            var Found=Components.FirstOrDefault(Entry=>(string?)Entry["type"]==Runtime+Type);
            if(Found==null){return null;}
            return Found["members"] as JsonObject??new JsonObject();
        }
        var IsCharacter=Part("Character.CharacterMotion")!=null;
        var Name=(string?)Node["name"]??"";
        var Kind=DccScenePointKind.Thing;
        if(Components.Any(static Entry=>((string?)Entry["type"])?.EndsWith(".PlayerStart",StringComparison.Ordinal)==true)){Kind=DccScenePointKind.PlayerStart;}
        else if(Components.Any(static Entry=>(string?)Entry["type"]==DccBossScene.ComponentType)){Kind=DccScenePointKind.Boss;}
        else if(IsCharacter){Kind=DccScenePointKind.Character;}
        this.Objects.Add(new((string?)Node["id"]??"",Name,World.Translation,Kind));
        this.Spans.Add(Empty);
        var Body=Part("Physics.RigidBody");
        var IsMoving=IsCharacter||Body!=null&&(string?)Body["MotionType"]!="Static";
        if(!IsMoving&&this.Skip?.Invoke(Node)!=true){
            if(Part("Windows.Terrain")!=null){this.Problems.Add(T($"「{Name}」は標準の地形（Terrain）で、この道具では高さを読めません",$"“{Name}” is a standard Terrain, and this tool cannot read its height",$"“{Name}” es un Terrain estándar y esta herramienta no puede leer su altura",$"“{Name}”是标准地形（Terrain），此工具无法读取其高度",$"'{Name}'은(는) 표준 지형(Terrain)이라 이 도구에서는 높이를 읽을 수 없습니다"));}
            if(Part("Physics.Collider") is {} Collider){this.AddCollider(Collider,World,Name);}
            else if(Part("Physics.StaticMeshCollider") is {} MeshCollider){
                var Path=(string?)MeshCollider["CollisionMeshPath"];
                var Placed=Part("Windows.PlacedMeshes");
                var Shape=Part("Windows.PrimitiveMesh");
                if(string.IsNullOrEmpty(Path)&&(Part("Windows.StaticMesh")??Placed) is {} Look){Path=(string?)Look["AssetPath"];}
                if(!string.IsNullOrEmpty(Path)){this.AddModel(Path,(string?)Placed?["PlacementsPath"],World,Name);}
                else if(Shape!=null&&ScenePreviewGeometry.PrimitiveMesh((string?)Shape["Type"]) is {} Data){this.Add(Corner(Data),World);}
            }
        }
        if(Node["children"] is JsonArray Children){
            foreach(var Child in Children.OfType<JsonObject>()){this.Visit(Child,World);}
        }
    }

    private void AddCollider(JsonObject Collider,Matrix4x4 World,string Name){
        if((bool?)Collider["IsTrigger"]==true){return;}
        var Radius=(float?)Collider["Radius"]??0.5f;
        var Half=(float?)Collider["HalfHeight"]??0.5f;
        var Shape=(string?)Collider["Shape"]??"Box";
        ProceduralMeshData Data;
        switch(Shape){
            case "Box":Data=ProceduralMeshFactory.CreateBox(ScenePreviewGeometry.Vector(Collider["HalfExtents"],new(0.5f))*2f);break;
            case "Sphere":Data=ProceduralMeshFactory.CreateSphere(Radius);break;
            case "Capsule":Data=ProceduralMeshFactory.CreateCapsule(Radius,(Half+Radius)*2f);break;
            default:
                this.Problems.Add(T($"「{Name}」の当たり（{Shape}）は読めません",$"Cannot read the collision ({Shape}) of “{Name}”",$"No se puede leer la colisión ({Shape}) de “{Name}”",$"无法读取“{Name}”的碰撞体（{Shape}）",$"'{Name}'의 충돌({Shape})을 읽을 수 없습니다"));
                return;
        }
        this.Add(Corner(Data),Matrix4x4.CreateTranslation(ScenePreviewGeometry.Vector(Collider["Center"],Vector3.Zero))*World);
    }

    private void AddModel(string AssetPath,string? PlacementsPath,Matrix4x4 World,string Name){
        if(!this.Shapes.TryGetValue(AssetPath,out var Shape)){
            Shape=this.ReadModel(AssetPath);
            this.Shapes.Add(AssetPath,Shape);
        }
        if(Shape.Problem!=null){
            this.Problems.Add(T($"「{Name}」の当たり {AssetPath} は{Shape.Problem}",$"Collision {AssetPath} of “{Name}”: {Shape.Problem}",$"Colisión {AssetPath} de “{Name}”: {Shape.Problem}",$"“{Name}”的碰撞体 {AssetPath}：{Shape.Problem}",$"'{Name}'의 충돌 {AssetPath}: {Shape.Problem}"));
            return;
        }
        if(string.IsNullOrEmpty(PlacementsPath)){
            this.Add(Shape.Corners,World);
            return;
        }
        Matrix4x4[]? Places=null;
        if(this.Find(PlacementsPath,".cgeplaces") is {} File_){Places=ScenePreviewGeometry.ParsePlacements(File.ReadAllBytes(File_));}
        if(Places==null){
            this.Problems.Add(T($"「{Name}」の並べ方 {PlacementsPath} は読めません",$"Cannot read the placements {PlacementsPath} of “{Name}”",$"No se puede leer la disposición {PlacementsPath} de “{Name}”",$"无法读取“{Name}”的排布 {PlacementsPath}",$"'{Name}'의 배치 {PlacementsPath}을(를) 읽을 수 없습니다"));
            return;
        }
        foreach(var Place in Places){this.Add(Shape.Corners,Place*World);}
    }

    private string? Find(string AssetPath,string Extension)=>ScenePreviewGeometry.FindAsset(this.GameDirectory,AssetPath,Extension)??ScenePreviewGeometry.FindAsset(this.TemplateDirectory,AssetPath,Extension);

    private (Vector3[],string?) ReadModel(string AssetPath){
        if(!AssetPath.EndsWith(".glb",StringComparison.OrdinalIgnoreCase)){return ([],T("この道具では読めない形です","a format this tool cannot read","formato que esta herramienta no puede leer","此工具无法读取的格式","이 도구에서 읽을 수 없는 형식입니다"));}
        if(this.Find(AssetPath,".glb") is not {} PathName){return ([],T("見つかりません","not found","no se encontró","找不到","찾을 수 없습니다"));}
        var Corners=new List<Vector3>();
        try{
            if(GltfImporter.ImportScene(PathName).Scene is not {} Model){return ([],T("中身がありません","no contents","sin contenido","没有内容","내용이 없습니다"));}
            foreach(var Node in Model.Nodes){
                if(Node.MeshIndex is not {} Index){continue;}
                var Mesh=Model.Meshes[Index];
                foreach(var Corner in Corner(Mesh.Positions,Mesh.Normals,Mesh.Indices)){Corners.Add(Vector3.Transform(Corner,Node.WorldTransform));}
            }
        }catch(Exception Error) when(!ExceptionGuard.IsFatal(Error)){
            return ([],T("読めません。","unreadable. ","no se puede leer. ","无法读取。","읽을 수 없습니다. ")+Error.Message);
        }
        return ([..Corners],null);
    }

    private static Vector3[] Corner(ProceduralMeshData Data)=>Corner(Data.Positions,Data.Normals,Data.Indices);
    /// <summary>三角形の角を、法線の向く側が表になる順に並べる。</summary>
    private static Vector3[] Corner(IReadOnlyList<Vector3> Positions,IReadOnlyList<Vector3> Normals,IReadOnlyList<uint> Indices){
        var Corners=new Vector3[Indices.Count/3*3];
        for(var At=0;At<Corners.Length;At+=3){
            var (First,Second,Third)=((int)Indices[At],(int)Indices[At+1],(int)Indices[At+2]);
            var Out=Vector3.Cross(Positions[Second]-Positions[First],Positions[Third]-Positions[First]);
            if(Vector3.Dot(Out,Normals[First]+Normals[Second]+Normals[Third])<0f){(Second,Third)=(Third,Second);}
            (Corners[At],Corners[At+1],Corners[At+2])=(Positions[First],Positions[Second],Positions[Third]);
        }
        return Corners;
    }

    private static (Vector3 Low,Vector3 High) Empty=>(new(float.PositiveInfinity),new(float.NegativeInfinity));

    /// <summary>今の物の当たりに足す。</summary>
    private void Add(Vector3[] Corners,Matrix4x4 World){
        var Flips=World.GetDeterminant()<0f;
        var Owner=this.Objects.Count-1;
        var (Low,High)=this.Spans[Owner];
        for(var At=0;At<Corners.Length;At+=3){
            var A=Vector3.Transform(Corners[At],World);
            var B=Vector3.Transform(Corners[At+1],World);
            var C=Vector3.Transform(Corners[At+2],World);
            if(Flips){(B,C)=(C,B);}
            this.Triangles.AddRange([A,B,C]);
            this.Owners.Add(Owner);
            Low=Vector3.Min(Low,Vector3.Min(A,Vector3.Min(B,C)));
            High=Vector3.Max(High,Vector3.Max(A,Vector3.Max(B,C)));
        }
        this.Spans[Owner]=(Low,High);
    }

    private (int X,int Z) BucketOf(float X,float Z)=>((int)MathF.Floor(X/this.BucketSize),(int)MathF.Floor(Z/this.BucketSize));

    /// <summary>上から見た升目に三角形を分け、高さを速く調べられるようにする。</summary>
    private void Index(){
        if(this.Bounds() is not {} Whole){return;}
        this.BucketSize=Math.Max(0.5f,MathF.Sqrt(Math.Max((Whole.High.X-Whole.Low.X)*(Whole.High.Z-Whole.Low.Z),0f)/Math.Min(this.Owners.Count,40000)));
        for(var Triangle=0;Triangle<this.Owners.Count;Triangle++){
            var A=this.Triangles[Triangle*3];
            var B=this.Triangles[Triangle*3+1];
            var C=this.Triangles[Triangle*3+2];
            // 真上から見て線になる面は、高さの調べには要らない。
            if(MathF.Abs((B.X-A.X)*(C.Z-A.Z)-(C.X-A.X)*(B.Z-A.Z))<1e-9f){continue;}
            var Low=this.BucketOf(Math.Min(A.X,Math.Min(B.X,C.X)),Math.Min(A.Z,Math.Min(B.Z,C.Z)));
            var High=this.BucketOf(Math.Max(A.X,Math.Max(B.X,C.X)),Math.Max(A.Z,Math.Max(B.Z,C.Z)));
            for(var Z=Low.Z;Z<=High.Z;Z++){
                for(var X=Low.X;X<=High.X;X++){
                    if(!this.Buckets.TryGetValue((X,Z),out var Bucket)){this.Buckets.Add((X,Z),Bucket=[]);}
                    Bucket.Add(Triangle);
                }
            }
        }
    }
}
