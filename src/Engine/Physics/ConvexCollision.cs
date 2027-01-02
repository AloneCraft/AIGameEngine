using System.Numerics;
using System.Text.Json;
using AIGameEngine.Entities;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Runtime.Physics;
/// <summary>
/// 素材のファイルに書いた凸の形を、当たりに使えるようにする。<see cref="Collider.Asset"/> に <c>Assets/</c> で始まる JSON の場所を書くと、ここで読む。
/// ファイルの形は <c>{"convex":[{"vertices":[R,U,F,…],"indices":[…]}]}</c>（単位は m）。面の並び <c>indices</c> を省くと、点を包む形を作る。
/// 壊れる物の素材（<c>.cgefracture</c>）の場所を書くと、破片の形を全部まとめて当たりにする。
/// 凸の形が 2 つ以上なら、まとめて 1 つの当たりにする。物の大きさは、形ごとに掛けて作り分ける。
/// </summary>
public sealed class ConvexCollisionCooker{
    private const string AssetRoot="Assets/";
    private readonly record struct Hull(Logical.Vector3[]Vertices,int[]Indices);
    private readonly Dictionary<string,Hull[]?>Files=new(StringComparer.Ordinal);
    private readonly Dictionary<(string Asset,Logical.Vector3 Scale),(string Id,ColliderShape Shape)>Cooked=[];
    internal static bool Handles(in Collider Collider)=>
        Collider.Shape is ColliderShape.ConvexAsset or ColliderShape.Compound&&Collider.Asset?.StartsWith(AssetRoot,StringComparison.Ordinal)==true;
    /// <summary>大きさ <paramref name="Scale"/> の形を <paramref name="Shapes"/> に用意し、<paramref name="Collider"/> をその形を指すように書き換える。読めない・作れないときは false。</summary>
    internal bool TryResolve(PhysicsShapeCatalog Shapes,in Logical.Vector3 Scale,ref Collider Collider){
        var Key=(Collider.Asset!,Scale);
        if(!this.Cooked.TryGetValue(Key,out var Known)||!Shapes.TryGet(Known.Id,out _)){
            if(!this.TryCook(Key.Item1,Scale,out var Shape)){return false;}
            Shapes.Add(Shape);
            Known=(Shape.Id,Shape.Kind==PhysicsShapeAssetKind.Compound?ColliderShape.Compound:ColliderShape.ConvexAsset);
            this.Cooked[Key]=Known;
        }
        if(!LogicalScalar.TryMultiply(Collider.Center.R,Scale.R,out var R)||!LogicalScalar.TryMultiply(Collider.Center.U,Scale.U,out var U)
            ||!LogicalScalar.TryMultiply(Collider.Center.F,Scale.F,out var F)){return false;}
        Collider.Center=new(R,U,F);
        Collider.Asset=Known.Id;
        Collider.Shape=Known.Shape;
        return true;
    }
    private bool TryCook(string Asset,in Logical.Vector3 Scale,out PhysicsShapeAsset Shape){
        Shape=null!;
        if(Scale.R.IsZero||Scale.U.IsZero||Scale.F.IsZero){return false;}
        if(!this.Files.TryGetValue(Asset,out var Hulls)){
            try{Hulls=Load(ContentRoot.Resolve(Asset));}
            catch(Exception Failure)when(Failure is IOException or JsonException or InvalidDataException or KeyNotFoundException or InvalidOperationException or FormatException){Hulls=null;}
            this.Files.Add(Asset,Hulls);
        }
        if(Hulls is null){return false;}
        var Id="convex:"+Asset+":"+Scale;
        var Children=new List<PhysicsShapeAsset>(Hulls.Length);
        foreach(var Item in Hulls){
            var Vertices=new Logical.Vector3[Item.Vertices.Length];
            for(var Index=0;Index<Vertices.Length;Index++){
                var Point=Item.Vertices[Index];
                if(!LogicalScalar.TryMultiply(Point.R,Scale.R,out var R)||!LogicalScalar.TryMultiply(Point.U,Scale.U,out var U)||!LogicalScalar.TryMultiply(Point.F,Scale.F,out var F)){return false;}
                Vertices[Index]=new(R,U,F);
            }
            var Name=Id;
            if(Hulls.Length>1){Name+="#"+Children.Count;}
            try{Children.Add(Create(Name,Vertices,Item.Indices));}
            catch(ArgumentException){return false;}
        }
        Shape=Children[0];
        if(Children.Count>1){Shape=PhysicsShapeAsset.CreateCompound(Id,Children);}
        return true;
    }
    private static PhysicsShapeAsset Create(string Id,Logical.Vector3[]Vertices,int[]Indices){
        if(Indices.Length>0){
            // 丸めで少しへこんだ形や、つぶれた面のある形は、点だけの凸の形にする。
            try{return PhysicsShapeAsset.CreateConvexPolyhedron(Id,Vertices,Indices);}
            catch(ArgumentException){}
        }
        // 面があると、面どうしが何点でも触れるので、載せた物が揺れない。
        if(TryWrap(Vertices,out var Corners,out var Faces)){
            try{return PhysicsShapeAsset.CreateConvexPolyhedron(Id,Corners,Faces);}
            catch(ArgumentException){}
        }
        return PhysicsShapeAsset.CreateConvex(Id,Vertices);
    }
    private static bool TryWrap(Logical.Vector3[]Vertices,out Logical.Vector3[]Corners,out int[]Faces){
        Corners=[];
        Faces=[];
        var Points=new Vector3[Vertices.Length];
        for(var Index=0;Index<Points.Length;Index++){
            if(!Vertices[Index].TryToSingle(out Points[Index])){return false;}
        }
        if(!ConvexHull.TryBuild(Points,out var Cells,out Faces)){return false;}
        Corners=[.. Cells.Select(static Cell=>Cell.ToPoint())];
        return true;
    }
    /// <summary>素材の凸の形を、全部まとめて三角形の面にする。並べた形や、動かない物の当たりに使う。</summary>
    public static (Vector3[]Positions,int[]Indices)ReadSurface(string FullPath){
        var Positions=new List<Vector3>();
        var Indices=new List<int>();
        foreach(var Item in Load(FullPath)){
            var (Corners,Faces)=(Item.Vertices,Item.Indices);
            if(Faces.Length==0&&!TryWrap(Item.Vertices,out Corners,out Faces)){throw new InvalidDataException(T("点を包む面を作れない凸の形。","A convex shape whose points cannot be enclosed by faces.","Forma convexa cuyos puntos no se pueden envolver con caras.","无法生成包住各点的面的凸形状。","점을 감싸는 면을 만들 수 없는 볼록 형상입니다."));}
            var First=Positions.Count;
            foreach(var Corner in Corners){
                if(!Corner.TryToSingle(out var Point)){throw new InvalidDataException(T("凸の形の頂点が、数の範囲を超えている。","A convex shape vertex is outside the numeric range.","Un vértice de la forma convexa está fuera del rango numérico.","凸形状的顶点超出了数值范围。","볼록 형상의 꼭짓점이 수의 범위를 벗어났습니다."));}
                Positions.Add(Point);
            }
            foreach(var Face in Faces){Indices.Add(First+Face);}
        }
        return ([.. Positions],[.. Indices]);
    }
    private static readonly List<IConvexAssetLoader>Loaders=[];
    public static void RegisterLoader(IConvexAssetLoader Loader){
        ArgumentNullException.ThrowIfNull(Loader);
        lock(Loaders){
            if(!Loaders.Contains(Loader)){Loaders.Add(Loader);}
        }
    }
    private static Hull[]Load(string FullPath){
        lock(Loaders){
            foreach(var Loader in Loaders){
                if(Loader.CanLoad(FullPath)){
                    var Loaded=Loader.Load(FullPath);
                    var Result=new Hull[Loaded.Length];
                    for(var Index=0;Index<Loaded.Length;Index++){Result[Index]=new(Loaded[Index].Vertices,Loaded[Index].Indices);}
                    return Result;
                }
            }
        }
        return Read(File.ReadAllText(FullPath));
    }
    private static Hull[]Read(string Text){
        using var Document=JsonDocument.Parse(Text);
        var Result=new List<Hull>();
        foreach(var Item in Document.RootElement.GetProperty("convex").EnumerateArray()){
            var Numbers=Item.GetProperty("vertices");
            if(Numbers.GetArrayLength()%3!=0){throw new InvalidDataException(T("凸の形の頂点は、3 つの数で 1 点にする。","Convex shape vertices take three numbers per point.","Los vértices de la forma convexa usan tres números por punto.","凸形状的顶点每个点用 3 个数表示。","볼록 형상의 꼭짓점은 수 3개가 한 점입니다."));}
            var Vertices=new Logical.Vector3[Numbers.GetArrayLength()/3];
            for(var Index=0;Index<Vertices.Length;Index++){Vertices[Index]=new(Number(Numbers[Index*3]),Number(Numbers[Index*3+1]),Number(Numbers[Index*3+2]));}
            int[]Indices=[];
            if(Item.TryGetProperty("indices",out var Faces)){Indices=[.. Faces.EnumerateArray().Select(static Value=>Value.GetInt32())];}
            Result.Add(new(Vertices,Indices));
        }
        if(Result.Count==0){throw new InvalidDataException(T("凸の形が 1 つも無い。","There is no convex shape.","No hay ninguna forma convexa.","没有任何凸形状。","볼록 형상이 하나도 없습니다."));}
        return [.. Result];
    }
    private static LogicalScalar Number(JsonElement Value){
        if(!LogicalScalar.TryParseInvariant(Value.GetRawText(),out var Result)){throw new InvalidDataException(T("凸の形の頂点が、数の範囲を超えている。","A convex shape vertex is outside the numeric range.","Un vértice de la forma convexa está fuera del rango numérico.","凸形状的顶点超出了数值范围。","볼록 형상의 꼭짓점이 수의 범위를 벗어났습니다."));}
        return Result;
    }
}

/// <summary>外部プラグイン（Destruction など）が独自の凸形状アセットを <see cref="ConvexCollisionCooker"/> へ提供する契約。</summary>
public interface IConvexAssetLoader{
    bool CanLoad(string FullPath);
    (Logical.Vector3[]Vertices,int[]Indices)[]Load(string FullPath);
}
