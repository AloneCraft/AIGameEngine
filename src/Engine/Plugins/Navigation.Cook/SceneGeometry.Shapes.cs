using System.Numerics;
using System.Text.Json;
using AIGameEngine.Content.Models;
using AIGameEngine.Geometry;
using AIGameEngine.Numerics;
using AIGameEngine.Rendering;
using AIGameEngine.Runtime.Physics;
using AIGameEngine.Runtime.Windows;
namespace AIGameEngine.Navigation.Cook;
internal sealed partial class SceneGeometry{
    private const string AssetRoot="Assets/";
    /// <summary>物から見た三角形。巻き順は、外向きの法線にそろえてある。</summary>
    private sealed class LocalShape{
        internal LocalShape(Vector3[]Positions,int[]Indices){
            this.Positions=Positions;
            this.Indices=Indices;
            if(Positions.Length==0){return;}
            this.Low=new(float.PositiveInfinity);
            this.High=new(float.NegativeInfinity);
            foreach(var Position in Positions){
                this.Low=Vector3.Min(this.Low,Position);
                this.High=Vector3.Max(this.High,Position);
            }
        }
        internal Vector3[]Positions{get;}
        internal int[]Indices{get;}
        internal Vector3 Low{get;}
        internal Vector3 High{get;}
    }
    private readonly Dictionary<string,LocalShape>Shapes=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<PrimitiveType,LocalShape>Primitives=[];
    private readonly HashSet<string>MissingMeshes=new(StringComparer.OrdinalIgnoreCase);
    private Logical.Vector3 ReachLow;
    private Logical.Vector3 ReachHigh;
    /// <summary>形を貯める範囲。すべての領域を含む箱に、格子のはみ出し(1 目)を足す。</summary>
    private void MeasureReach(){
        for(var Index=0;Index<this.Volumes.Count;Index++){
            var Volume=this.Volumes[Index];
            var Side=Larger(Volume.Settings.CellSize,Volume.Settings.CellHeight);
            var Margin=new Logical.Vector3(Side,Side,Side);
            var Low=Volume.Min-Margin;
            var High=Volume.Max+Margin;
            if(Index>0){
                Low=Lowest(Low,this.ReachLow);
                High=Highest(High,this.ReachHigh);
            }
            this.ReachLow=Low;
            this.ReachHigh=High;
        }
    }
    private static Logical.Vector3 Lowest(Logical.Vector3 A,Logical.Vector3 B)=>new(Smaller(A.R,B.R),Smaller(A.U,B.U),Smaller(A.F,B.F));
    private static Logical.Vector3 Highest(Logical.Vector3 A,Logical.Vector3 B)=>new(Larger(A.R,B.R),Larger(A.U,B.U),Larger(A.F,B.F));
    private bool Reaches(Logical.Vector3 Low,Logical.Vector3 High)=>this.Volumes.Count>0
        &&High.R>=this.ReachLow.R&&Low.R<=this.ReachHigh.R&&High.U>=this.ReachLow.U&&Low.U<=this.ReachHigh.U&&High.F>=this.ReachLow.F&&Low.F<=this.ReachHigh.F;
    private bool TryReadShapes(Dictionary<string,JsonElement>Components,LogicalAffineTransform World,string Scene,string Name,out string Error){
        Error=string.Empty;
        if(Components.ContainsKey(RigidBodyType)){return true;}
        foreach(var Type in UnreadColliderTypes){
            if(Components.ContainsKey(Type)){
                this.Messages.Add($"{Scene}: warning NAV015: The {Type[(Type.LastIndexOf('.')+1)..]} of '{Name}' adds no navigation geometry, although the physics collides with it.");
            }
        }
        if(Components.TryGetValue(StaticMeshColliderType,out var MeshCollider)){
            var CollisionPath=ReadStringMember(MeshCollider,"CollisionMeshPath");
            if(Components.TryGetValue(StaticMeshType,out var Mesh)&&!this.TryAddAsset(CollisionPath,ReadStringMember(Mesh,"AssetPath"),null,World,Scene,Name,out Error)){return false;}
            if(Components.TryGetValue(PlacedMeshesType,out var Placed)
                &&!this.TryAddAsset(CollisionPath,ReadStringMember(Placed,"AssetPath"),ReadStringMember(Placed,"PlacementsPath")??string.Empty,World,Scene,Name,out Error)){return false;}
            if(Components.TryGetValue(PrimitiveMeshType,out var Primitive)&&!this.TryAddPrimitive(CollisionPath,Primitive,World,Scene,Name,out Error)){return false;}
        }
        return !Components.TryGetValue(ColliderType,out var Collider)||this.TryAddCollider(Collider,World,Scene,Name,out Error);
    }
    private bool TryAddPrimitive(string?CollisionPath,JsonElement Members,LogicalAffineTransform World,string Scene,string Name,out string Error){
        if(!string.IsNullOrEmpty(CollisionPath)){return this.TryAddAsset(CollisionPath,null,null,World,Scene,Name,out Error);}
        var Type=default(PrimitiveType);
        if(ReadStringMember(Members,"Type") is {}Text&&(!Enum.TryParse(Text,out Type)||!Enum.IsDefined(Type))){
            Error=$"{Scene}: error NAV005: The PrimitiveMesh of '{Name}' has an unknown Type '{Text}'.";
            return false;
        }
        if(!this.Primitives.TryGetValue(Type,out var Shape)){
            Shape=Outward(PrimitiveRoster.CreateProceduralMesh(Type));
            this.Primitives.Add(Type,Shape);
        }
        return this.TryAddShape(Shape,null,World,Scene,Name,out Error);
    }
    /// <summary>素材の形を、ノードの場所に足す。<paramref name="PlacementsPath"/>があれば、そのとおりに並べる。</summary>
    private bool TryAddAsset(string?CollisionPath,string?MeshPath,string?PlacementsPath,LogicalAffineTransform World,string Scene,string Name,out string Error){
        Error=string.Empty;
        var AssetPath=CollisionPath;
        if(string.IsNullOrEmpty(AssetPath)){AssetPath=MeshPath;}
        // 素材が空の物は、物理でも当たらない。
        if(string.IsNullOrEmpty(AssetPath)||PlacementsPath is {Length:0}){return true;}
        if(!this.TryReadShape(AssetPath,Scene,Name,out var Shape,out Error)){return false;}
        StageMeshInstance[]?Places=null;
        if(PlacementsPath is not null){
            try{Places=PlacedMeshes.Read(File.ReadAllBytes(this.Resolve(PlacementsPath)));}
            catch(Exception Missing)when(Missing is FileNotFoundException or DirectoryNotFoundException){this.MissingMeshes.Add(PlacementsPath);return true;}
            catch(Exception Failure)when(Failure is IOException or InvalidDataException or UnauthorizedAccessException){
                Error=$"{Scene}: error NAV006: The placement file '{PlacementsPath}' of '{Name}' could not be loaded: {Failure.Message}";
                return false;
            }
        }
        return Shape is null||this.TryAddShape(Shape,Places,World,Scene,Name,out Error);
    }
    private string Resolve(string AssetPath)=>Path.GetFullPath(Path.Combine(this.ProjectDirectory,AssetPath.Replace('/',Path.DirectorySeparatorChar)));
    /// <summary>素材の形を読む。ファイルが無ければ<see cref="MissingMeshes"/>に足し、<paramref name="Shape"/>は null で true を返す。</summary>
    private bool TryReadShape(string AssetPath,string Scene,string Name,out LocalShape?Shape,out string Error){
        Error=string.Empty;
        var FullPath=this.Resolve(AssetPath);
        if(this.Shapes.TryGetValue(FullPath,out Shape)){return true;}
        var SourceUri=Path.GetRelativePath(this.ProjectDirectory,FullPath).Replace('\\','/');
        try{
            if(FullPath.EndsWith(".json",StringComparison.OrdinalIgnoreCase)){
                var (Positions,Indices)=ConvexCollisionCooker.ReadSurface(FullPath);
                Shape=new(Positions,Indices);
            }else{
                if(this.ContentDirectory is null){throw new InvalidDataException("The model artifact directory was not supplied to navigation cooking.");}
                using var Bundle=ModelAssetBundle.OpenAsync(this.ContentDirectory,SourceUri).GetAwaiter().GetResult();
                var Geometry=ModelGeometry.FlattenStatic(Bundle);
                Shape=new([..Geometry.Positions],[..Geometry.Indices]);
            }
        }
        // ModelAssetBundle は、索引に無いモデルを FileNotFoundException(FileName はそのモデル)で知らせる。他の I/O の失敗は NAV006 のまま。
        catch(FileNotFoundException Missing)when(Missing.FileName==SourceUri||Missing.FileName==FullPath){this.MissingMeshes.Add(AssetPath);return true;}
        catch(DirectoryNotFoundException)when(!File.Exists(FullPath)){this.MissingMeshes.Add(AssetPath);return true;}
        catch(Exception Failure)when(Failure is IOException or InvalidDataException or ArgumentException or InvalidOperationException or JsonException or KeyNotFoundException or FormatException){
            Error=$"{Scene}: error NAV006: The saved mesh '{AssetPath}' of '{Name}' could not be loaded: {Failure.Message}";
            return false;
        }
        this.Shapes.Add(FullPath,Shape);
        return true;
    }
    /// <summary>計算で作る形の巻き順を、頂点の法線に合わせる。</summary>
    private static LocalShape Outward(ProceduralMeshData Mesh){
        int[]Indices=[..Mesh.Indices.Select(static Index=>(int)Index)];
        for(var Index=0;Index+2<Indices.Length;Index+=3){
            var A=Mesh.Positions[Indices[Index]];
            var Normal=Vector3.Cross(Mesh.Positions[Indices[Index+1]]-A,Mesh.Positions[Indices[Index+2]]-A);
            if(Vector3.Dot(Normal,Mesh.Normals[Indices[Index]]+Mesh.Normals[Indices[Index+1]]+Mesh.Normals[Indices[Index+2]])<0){(Indices[Index+1],Indices[Index+2])=(Indices[Index+2],Indices[Index+1]);}
        }
        return new([..Mesh.Positions],Indices);
    }
    private bool TryAddShape(LocalShape Shape,StageMeshInstance[]?Places,LogicalAffineTransform World,string Scene,string Name,out string Error){
        Error=string.Empty;
        var Mirrored=IsMirrored(World);
        var Vertices=new Logical.Vector3[Shape.Positions.Length];
        var Corners=new Logical.Vector3[8];
        StageMeshInstance[]All=Places??[new(Vector3.Zero)];
        foreach(var Place in All){
            for(var Index=0;Index<8;Index++){
                var Corner=Shape.Low;
                if((Index&1)!=0){Corner.X=Shape.High.X;}
                if((Index&2)!=0){Corner.Y=Shape.High.Y;}
                if((Index&4)!=0){Corner.Z=Shape.High.Z;}
                if(!TryMove(Place,Corner,World,out Corners[Index])){Error=OutOfRange(Scene,Name);return false;}
            }
            if(!this.Reaches(Corners.Aggregate(Lowest),Corners.Aggregate(Highest))){continue;}
            for(var Index=0;Index<Vertices.Length;Index++){
                if(!TryMove(Place,Shape.Positions[Index],World,out Vertices[Index])){Error=OutOfRange(Scene,Name);return false;}
            }
            // 鏡のような変換(負の拡縮)は巻き順を逆にするので、外向きの法線を保つために向きを戻す。
            var Reverse=Mirrored!=(Place.Scale.X*Place.Scale.Y*Place.Scale.Z<0);
            for(var Index=0;Index+2<Shape.Indices.Length;Index+=3){
                var A=Vertices[Shape.Indices[Index]];
                var B=Vertices[Shape.Indices[Index+1]];
                var C=Vertices[Shape.Indices[Index+2]];
                if(Logical.Vector3.Cross(B-A,C-A).LengthSquared.IsZero||!this.Reaches(Lowest(Lowest(A,B),C),Highest(Highest(A,B),C))){continue;}
                if(Reverse){(B,C)=(C,B);}
                this.Triangles.Add(new(A,B,C));
            }
        }
        return true;
    }
    private static string OutOfRange(string Scene,string Name)=>$"{Scene}: error NAV007: The collision shape of '{Name}' does not fit the coordinate range at its placement.";
    private static bool TryMove(in StageMeshInstance Place,Vector3 Local,LogicalAffineTransform World,out Logical.Vector3 Moved){
        Moved=default;
        var Point=StaticMeshCollisionCooker.PlacePoint(Place,Local);
        return LogicalScalar.TryFromSingle(Point.X,out var R)&&LogicalScalar.TryFromSingle(Point.Y,out var U)&&LogicalScalar.TryFromSingle(Point.Z,out var F)
            &&World.TryTransformPoint(new(R,U,F),out Moved);
    }
    /// <summary>基底の向きが逆(行列式が負)か。</summary>
    internal static bool IsMirrored(LogicalAffineTransform World)=>
        Logical.Vector3.Dot(World.RAxis,Logical.Vector3.Cross(World.UAxis,World.FAxis))<LogicalScalar.Zero;
    private bool TryAddCollider(JsonElement Members,LogicalAffineTransform World,string Scene,string Name,out string Error){
        Error=string.Empty;
        if(Members.ValueKind==JsonValueKind.Object&&Members.TryGetProperty("IsTrigger",out var Trigger)&&Trigger.ValueKind==JsonValueKind.True){return true;}
        var Half=LogicalScalar.FromRatio(1,2);
        var Center=Logical.Vector3.Zero;
        var HalfExtents=new Logical.Vector3(Half,Half,Half);
        var Radius=Half;
        var HalfHeight=Half;
        if(Members.ValueKind==JsonValueKind.Object){
            if((Members.TryGetProperty("Center",out var CenterElement)&&!TryReadVector(CenterElement,Center,out Center))
                ||(Members.TryGetProperty("HalfExtents",out var HalfElement)&&!TryReadVector(HalfElement,HalfExtents,out HalfExtents))
                ||(Members.TryGetProperty("Radius",out var RadiusElement)&&!TryReadScalar(RadiusElement,out Radius))
                ||(Members.TryGetProperty("HalfHeight",out var HeightElement)&&!TryReadScalar(HeightElement,out HalfHeight))){
                Error=$"{Scene}: error NAV005: The Collider of '{Name}' has an unreadable Center, HalfExtents, Radius or HalfHeight.";
                return false;
            }
        }
        var Kind=ReadStringMember(Members,"Shape")??"Box";
        LocalShape?Shape=null;
        switch(Kind){
            case "Box":return this.TryAddBox(Center,HalfExtents,World,Scene,Name,out Error);
            case "Sphere" or "Capsule":
                // 大きさが 0 以下の当たりは、物理でも作られない。
                if(Radius<=LogicalScalar.Zero||HalfHeight<LogicalScalar.Zero){return true;}
                Radius.TryToSingle(out var Round);
                HalfHeight.TryToSingle(out var Tall);
                if(Kind=="Capsule"&&Tall>0){Shape=Outward(ProceduralMeshFactory.CreateCapsule(Round,2*(Round+Tall)));}
                else{Shape=Outward(ProceduralMeshFactory.CreateSphere(Round));}
                break;
            case "ConvexAsset" or "Compound" when ReadStringMember(Members,"Asset") is {}Asset&&Asset.StartsWith(AssetRoot,StringComparison.Ordinal):
                if(!this.TryReadShape(Asset,Scene,Name,out Shape,out Error)){return false;}
                break;
            default:
                this.Messages.Add($"{Scene}: warning NAV008: The {Kind} collider of '{Name}' adds no navigation geometry: its shape is registered while the game runs.");
                break;
        }
        if(Shape is null){return true;}
        if(!LogicalAffineTransform.TryCreateTrs(Center,LogicalQuaternion.Identity,Logical.Vector3.One,out var Offset)||!LogicalAffineTransform.TryMultiply(Offset,World,out var Placed)){
            Error=OutOfRange(Scene,Name);
            return false;
        }
        return this.TryAddShape(Shape,null,Placed,Scene,Name,out Error);
    }
    private bool TryAddBox(Logical.Vector3 Center,Logical.Vector3 Half,LogicalAffineTransform World,string Scene,string Name,out string Error){
        Error=string.Empty;
        var Local=new Logical.Vector3[8];
        var Corners=new Logical.Vector3[8];
        for(var Index=0;Index<8;Index++){
            Local[Index]=Center+new Logical.Vector3((Index&1)==0?-Half.R:Half.R,(Index&2)==0?-Half.U:Half.U,(Index&4)==0?-Half.F:Half.F);
            if(!World.TryTransformPoint(Local[Index],out Corners[Index])){Error=OutOfRange(Scene,Name);return false;}
        }
        if(!this.Reaches(Corners.Aggregate(Lowest),Corners.Aggregate(Highest))){return true;}
        // 箱の 6 面(各面を 2 枚の三角形)。法線が外を向く巻き順にそろえる(上向き・下向きを見分けるため)。
        var Mirrored=IsMirrored(World);
        int[][]Faces=[[0,1,3,2],[4,5,7,6],[0,1,5,4],[2,3,7,6],[0,2,6,4],[1,3,7,5]];
        foreach(var Face in Faces){
            var FaceCenter=(Local[Face[0]]+Local[Face[1]]+Local[Face[2]]+Local[Face[3]])/LogicalScalar.FromInt64(4);
            var Normal=Logical.Vector3.Cross(Local[Face[1]]-Local[Face[0]],Local[Face[2]]-Local[Face[0]]);
            var Reverse=(Logical.Vector3.Dot(Normal,FaceCenter-Center)<LogicalScalar.Zero)!=Mirrored;
            int[]Order=Reverse?[Face[0],Face[3],Face[2],Face[1]]:Face;
            this.Triangles.Add(new NavTriangle(Corners[Order[0]],Corners[Order[1]],Corners[Order[2]]));
            this.Triangles.Add(new NavTriangle(Corners[Order[0]],Corners[Order[2]],Corners[Order[3]]));
        }
        return true;
    }
}
