using System.Text.Json;
using CSharpGameEngine.Cooking;
using CSharpGameEngine.Import.Gltf;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Destruction.Cook;
/// <summary>調理側が読み取った、シーン内の <c>Destructible</c> 1つ。元形状と分割設定を保持する。</summary>
/// <param name="Pieces">割ってある形を使うとき（<c>PreCut</c>）の、破片ごとの頂点。このとき <paramref name="Source"/> は無い。</param>
internal sealed record DestructibleSource(string Name,string Node,PhysicsShapeAsset?Source,IReadOnlyList<System.Numerics.Vector3[]>?Pieces,string Fingerprint,PrefractureCookSettings Settings,string SourceDescription){
    internal bool TryFracture(out PrefractureAsset?Asset,out string Error){
        if(this.Pieces is { }Pieces){ return PrefractureAssembler.TryAssemble(Pieces,this.Fingerprint,this.Settings,out Asset,out Error); }
        return PrefractureCooker.TryGenerate(this.Source!,this.Settings,out Asset,out Error);
    }
}
/// <summary>
/// シーン内のすべての <c>CSharpGameEngine.Destruction.Destructible</c> を事前破砕する（ADR-0078/M0113、UE の Fracture モード）
/// 。場面の中に置いた場面は、ビルドと同じ規則で展開してから読む。出力先は <c>Assets/Destruction/&lt;FractureAsset&gt;.cgefracture</c>。元形状はノードの座標枠における <c>Center</c> と
/// <c>HalfExtents</c> で定義される <c>Collider</c> のボックス、または <c>SourceMesh</c> で指定された閉じた凸形状の <c>.glb</c>。分割には
/// エンジンのシード付きボロノイ調理処理（<see cref="PrefractureCooker"/>）を使い、同じシーンからは同じバイト列を生成する。失敗と警告は
/// <c>file: error DSTnnn: message</c> の各行で出力し、ビルドの Exec が診断情報に変換する。
/// </summary>
public sealed class FractureCooker:IAssetCooker {
    public string Name=>"Fracture";
    public IReadOnlyList<string> InputExtensions=>[".json"];
    public CookResult Cook(CookRequest Request){
        var SceneName=Path.GetFileName(Request.InputPath);
        var Scenes=new CookScenes(Request.ProjectDirectory);
        List<string>Messages=[];
        if(!DestructibleScene.TryRead(Scenes,Request.InputPath,Request.ProjectDirectory,Messages,out var Sources,out var Error)){ return CookResult.Failure(Error); }
        if(Sources.Count==0){
            // 場面を置く場面は、中に壊れる物があるかを展開するまで分からない。無ければ、作る物が無いだけである。
            if(CookScenes.UsesScenes(File.ReadAllText(Request.InputPath))){ return new CookResult(true,[],Messages); }
            return CookResult.Failure($"{SceneName}: error DST009: The scene has no {DestructionDefaults.DestructibleType}, so there is nothing to fracture.");
        }
        List<string>Outputs=[];
        foreach(var Group in Sources.GroupBy(static Source=>Source.Name,StringComparer.Ordinal).OrderBy(static Group=>Group.Key,StringComparer.Ordinal)){
            if(Scenes.WriterInstead(Request.InputPath,DestructionDefaults.DestructibleType,"FractureAsset",string.Empty,Group.Key) is { }Writer){
                Messages.Add($"{SceneName}: Fracture '{Group.Key}': cut by {Path.GetFileName(Writer)}, which places this scene.");
                continue;
            }
            var First=Group.First();
            foreach(var Other in Group.Skip(1)){
                if(Other.Settings!=First.Settings||Other.Fingerprint!=First.Fingerprint){
                    return CookResult.Failure($"{SceneName}: error DST010: The destructibles '{First.Node}' and '{Other.Node}' share the FractureAsset '{Group.Key}' but not the source or the cut; give one of them another name.");
                }
            }
            if(!First.TryFracture(out var Asset,out var FractureError)||Asset is null){
                return CookResult.Failure($"{SceneName}: error DST008: The destructible '{First.Node}' ({First.SourceDescription}) could not be fractured: {FractureError}");
            }
            var Relative=DestructionDefaults.AssetPath(Group.Key);
            var Destination=Path.Combine(Request.OutputDirectory,Relative.Replace('/',Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(Destination)!);
            File.WriteAllBytes(Destination,PrefractureArtifact.ToBytes(Asset));
            Outputs.Add(Relative);
            Messages.Add($"{SceneName}: Fracture '{Group.Key}': {Asset.Fragments.Count} fragments, {Asset.ClusterCount} clusters, {Asset.ClusterLevelCount} cluster level(s), {Asset.Bonds.Count} bonds ({First.SourceDescription}).");
        }
        return new CookResult(true,Outputs,Messages);
    }
}
/// <summary>1つのシーン JSON から破壊可能オブジェクトを読み込む（<see cref="FractureCooker"/>）。</summary>
internal static class DestructibleScene {
    private const string TransformType="CSharpGameEngine.Entities.Transform";
    private const string ColliderType="CSharpGameEngine.Runtime.Physics.Collider";
    internal static bool TryRead(CookScenes Scenes,string ScenePath,string ProjectDirectory,List<string>Messages,out List<DestructibleSource>Sources,out string Error){
        Sources=[];
        Error=string.Empty;
        var SceneName=Path.GetFileName(ScenePath);
        JsonDocument Document;
        try {
            List<string>Problems=[];
            Document=Scenes.Read(ScenePath,Problems);
            foreach(var Problem in Problems){ Messages.Add($"{SceneName}: warning DST012: A placed scene is not fractured: {Problem}"); }
        }
        catch(Exception Exception)when(Exception is JsonException or IOException or UnauthorizedAccessException){
            Error=$"{SceneName}: error DST011: The scene could not be read: {Exception.Message}";
            return false;
        }
        using(Document){
            if(Document.RootElement.ValueKind!=JsonValueKind.Object||!Document.RootElement.TryGetProperty("root",out var Root)||Root.ValueKind!=JsonValueKind.Object){
                Error=$"{SceneName}: error DST011: The file has no scene root.";
                return false;
            }
            return TryReadNode(Root,SceneName,ProjectDirectory,Sources,out Error);
        }
    }
    private static bool TryReadNode(JsonElement Node,string SceneName,string ProjectDirectory,List<DestructibleSource>Sources,out string Error){
        Error=string.Empty;
        Dictionary<string,JsonElement>Components=new(StringComparer.Ordinal);
        if(Node.TryGetProperty("components",out var List)&&List.ValueKind==JsonValueKind.Array){
            foreach(var Component in List.EnumerateArray()){
                if(Component.ValueKind==JsonValueKind.Object&&Component.TryGetProperty("type",out var Type)&&Type.ValueKind==JsonValueKind.String){
                    Components[Type.GetString()!]=Component.TryGetProperty("members",out var Members)&&Members.ValueKind==JsonValueKind.Object?Members:default;
                }
            }
        }
        var Name=Node.TryGetProperty("name",out var NameElement)&&NameElement.ValueKind==JsonValueKind.String?NameElement.GetString()!:"(node)";
        if(Components.TryGetValue(DestructionDefaults.DestructibleType,out var Destructible)
            &&!TryReadDestructible(Destructible,Components,Name,SceneName,ProjectDirectory,Sources,out Error)){ return false; }
        if(Node.TryGetProperty("children",out var Children)&&Children.ValueKind==JsonValueKind.Array){
            foreach(var Child in Children.EnumerateArray()){
                if(Child.ValueKind==JsonValueKind.Object&&!TryReadNode(Child,SceneName,ProjectDirectory,Sources,out Error)){ return false; }
            }
        }
        return true;
    }
    private static bool TryReadDestructible(JsonElement Members,Dictionary<string,JsonElement>Components,string Node,string SceneName,string ProjectDirectory,List<DestructibleSource>Sources,out string Error){
        Error=string.Empty;
        string Problem(string Code,string Text)=>$"{SceneName}: error {Code}: The Destructible of '{Node}' {Text}";
        var FractureAsset=string.Empty;
        var FragmentCount=DestructionDefaults.FragmentCount;
        var Seed=DestructionDefaults.Seed;
        var ClusterCount=DestructionDefaults.ClusterCount;
        var ClusterLevels=DestructionDefaults.ClusterLevels;
        var SourceMesh=string.Empty;
        var PreCut=false;
        var Density=LogicalScalar.FromInt64(DestructionDefaults.Density);
        var Strength=LogicalScalar.FromInt64(DestructionDefaults.BondStrength);
        if(Members.ValueKind==JsonValueKind.Object){
            if(Members.TryGetProperty("FractureAsset",out var AssetElement)){
                if(AssetElement.ValueKind!=JsonValueKind.String){ Error=Problem("DST011","has an unreadable FractureAsset."); return false; }
                FractureAsset=AssetElement.GetString()!;
            }
            if(Members.TryGetProperty("SourceMesh",out var MeshElement)){
                if(MeshElement.ValueKind!=JsonValueKind.String){ Error=Problem("DST011","has an unreadable SourceMesh."); return false; }
                SourceMesh=MeshElement.GetString()!;
            }
            if(Members.TryGetProperty("PreCut",out var CutElement)){
                if(CutElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False)){ Error=Problem("DST011","has an unreadable PreCut."); return false; }
                PreCut=CutElement.GetBoolean();
            }
            if(!TryReadInt(Members,"FragmentCount",ref FragmentCount)||!TryReadInt(Members,"Seed",ref Seed)||!TryReadInt(Members,"ClusterCount",ref ClusterCount)
                ||!TryReadInt(Members,"ClusterLevels",ref ClusterLevels)){
                Error=Problem("DST011","has a FragmentCount, Seed, ClusterCount or ClusterLevels that is not a whole number.");
                return false;
            }
            if(!TryReadScalar(Members,"Density",ref Density)||!TryReadScalar(Members,"BondStrength",ref Strength)){
                Error=Problem("DST011","has a Density or BondStrength that is not a finite number.");
                return false;
            }
        }
        if(!DestructionDefaults.IsValidName(FractureAsset)){
            Error=Problem("DST001",$"names no valid FractureAsset ('{FractureAsset}': 1 to 64 letters, digits, '-', '_' and '.').");
            return false;
        }
        if(!PreCut&&FragmentCount is <2 or >256){
            Error=Problem("DST003",$"asks for {FragmentCount} fragments; a fracture has 2 to 256.");
            return false;
        }
        if(Density<=LogicalScalar.Zero||Strength<=LogicalScalar.Zero||ClusterCount<0){
            Error=Problem("DST003","needs a positive Density and BondStrength and a ClusterCount of 0 or more.");
            return false;
        }
        if(ClusterLevels is <1 or >PrefractureCookSettings.MaximumClusterLevels){
            Error=Problem("DST003",$"asks for {ClusterLevels} cluster levels; a fracture has 1 to {PrefractureCookSettings.MaximumClusterLevels}.");
            return false;
        }
        if(PreCut){
            if(!TryLoadPieces(SourceMesh,ProjectDirectory,out var Pieces,out var Fingerprint,out var PieceError)){
                Error=Problem("DST007",PieceError);
                return false;
            }
            Sources.Add(new DestructibleSource(FractureAsset,Node,null,Pieces,Fingerprint,new PrefractureCookSettings(Pieces.Count,0,Density,Strength,ClusterCount,ClusterLevels),$"pre-cut {SourceMesh}"));
            return true;
        }
        if(Components.TryGetValue(TransformType,out var Transform)&&Transform.ValueKind==JsonValueKind.Object&&Transform.TryGetProperty("Scale",out var ScaleElement)){
            if(!TryReadVector(ScaleElement,Logical.Vector3.One,out var Scale)||Scale!=Logical.Vector3.One){
                Error=Problem("DST004","has a scale; give the size with its Collider and keep the scale at one.");
                return false;
            }
        }
        PhysicsShapeAsset Source;
        string Description;
        if(SourceMesh.Length>0){
            if(!TryLoadMesh(FractureAsset,SourceMesh,ProjectDirectory,out Source,out var MeshError)){
                Error=Problem("DST007",MeshError);
                return false;
            }
            Description=$"mesh {SourceMesh}";
        }
        else {
            if(!Components.TryGetValue(ColliderType,out var Collider)){
                Error=Problem("DST006","has no Collider to cut and no SourceMesh.");
                return false;
            }
            var Shape=Collider.ValueKind==JsonValueKind.Object&&Collider.TryGetProperty("Shape",out var ShapeElement)&&ShapeElement.ValueKind==JsonValueKind.String?ShapeElement.GetString():"Box";
            if(Shape!="Box"){
                Error=Problem("DST006",$"has a {Shape} collider; the cook cuts a box collider or a SourceMesh.");
                return false;
            }
            var Center=Logical.Vector3.Zero;
            var Half=new Logical.Vector3(LogicalScalar.One/LogicalScalar.FromInt64(2),LogicalScalar.One/LogicalScalar.FromInt64(2),LogicalScalar.One/LogicalScalar.FromInt64(2));
            if(Collider.ValueKind==JsonValueKind.Object
                &&((Collider.TryGetProperty("Center",out var CenterElement)&&!TryReadVector(CenterElement,Center,out Center))
                    ||(Collider.TryGetProperty("HalfExtents",out var HalfElement)&&!TryReadVector(HalfElement,Half,out Half)))){
                Error=Problem("DST011","has a Collider with an unreadable Center or HalfExtents.");
                return false;
            }
            if(Half.R<=LogicalScalar.Zero||Half.U<=LogicalScalar.Zero||Half.F<=LogicalScalar.Zero){
                Error=Problem("DST006","has a Collider box without volume (every half extent must be positive).");
                return false;
            }
            Source=Box(FractureAsset,Center,Half);
            Description=$"box {Half.R.ToStringInvariant()} x {Half.U.ToStringInvariant()} x {Half.F.ToStringInvariant()} m half extents";
        }
        Sources.Add(new DestructibleSource(FractureAsset,Node,Source,null,Source.Fingerprint,new PrefractureCookSettings(FragmentCount,Seed,Density,Strength,ClusterCount,ClusterLevels),Description));
        return true;
    }
    /// <summary>ノードの座標枠内にある、外向きの巻き順を持つ12個の三角形で構成した閉じたボックス。</summary>
    internal static PhysicsShapeAsset Box(string Id,Logical.Vector3 Center,Logical.Vector3 Half){
        Logical.Vector3[]Vertices=new Logical.Vector3[8];
        for(var Index=0;Index<8;Index++){
            Vertices[Index]=Center+new Logical.Vector3((Index&1)==0?-Half.R:Half.R,(Index&2)==0?-Half.U:Half.U,(Index&4)==0?-Half.F:Half.F);
        }
        // 各面の外向き方向：-R、+R、-U、+U、-F、+F。
        int[]Indices=[0,4,6,0,6,2, 1,3,7,1,7,5, 0,1,5,0,5,4, 2,6,7,2,7,3, 0,2,3,0,3,1, 4,5,7,4,7,6];
        return PhysicsShapeAsset.CreateStaticTriangleMesh(Id,Vertices,Indices);
    }
    private static bool TryLoadMesh(string Id,string AssetPath,string ProjectDirectory,out PhysicsShapeAsset Source,out string Error){
        Source=null!;
        Error=string.Empty;
        var FullPath=Path.GetFullPath(Path.Combine(ProjectDirectory,AssetPath.Replace('/',Path.DirectorySeparatorChar)));
        if(!File.Exists(FullPath)){
            Error=$"names the SourceMesh '{AssetPath}', which was not found.";
            return false;
        }
        var Result=GltfImporter.ImportScene(FullPath);
        if(!Result.Success||Result.Scene is not { }Imported){
            Error=$"names the SourceMesh '{AssetPath}', which could not be imported: {string.Join("; ",Result.Diagnostics)}";
            return false;
        }
        List<Logical.Vector3>Vertices=[];
        List<int>Indices=[];
        foreach(var Item in Imported.Nodes){
            if(Item.MeshIndex is not { }MeshIndex){ continue; }
            var Data=Imported.Meshes[MeshIndex];
            var Offset=Vertices.Count;
            foreach(var Position in Data.Positions){
                var Placed=System.Numerics.Vector3.Transform(Position,Item.WorldTransform);
                if(!LogicalScalar.TryFromSingle(Placed.X,out var R)||!LogicalScalar.TryFromSingle(Placed.Y,out var U)||!LogicalScalar.TryFromSingle(Placed.Z,out var F)){
                    Error=$"names the SourceMesh '{AssetPath}', whose vertices are not finite numbers in range.";
                    return false;
                }
                Vertices.Add(new Logical.Vector3(R,U,F));
            }
            foreach(var Index in Data.Indices){ Indices.Add(Offset+(int)Index); }
        }
        try {
            Source=PhysicsShapeAsset.CreateStaticTriangleMesh(Id,Vertices,Indices);
            return true;
        }
        catch(Exception Exception)when(Exception is ArgumentException or OverflowException){
            Error=$"names the SourceMesh '{AssetPath}', which is not a usable triangle mesh: {Exception.Message}";
            return false;
        }
    }
    /// <summary>割ってある形の、破片ごとの頂点。同じ名前のノードを 1 つの破片とし、名前の順に並べる（描くときの並べ方と同じ）。</summary>
    private static bool TryLoadPieces(string AssetPath,string ProjectDirectory,out IReadOnlyList<System.Numerics.Vector3[]>Pieces,out string Fingerprint,out string Error){
        Pieces=[];
        Fingerprint=string.Empty;
        Error=string.Empty;
        if(AssetPath.Length==0){
            Error="is PreCut but names no SourceMesh.";
            return false;
        }
        var FullPath=Path.GetFullPath(Path.Combine(ProjectDirectory,AssetPath.Replace('/',Path.DirectorySeparatorChar)));
        if(!File.Exists(FullPath)){
            Error=$"names the SourceMesh '{AssetPath}', which was not found.";
            return false;
        }
        var Result=GltfImporter.ImportScene(FullPath);
        if(!Result.Success||Result.Scene is not { }Imported){
            Error=$"names the SourceMesh '{AssetPath}', which could not be imported: {string.Join("; ",Result.Diagnostics)}";
            return false;
        }
        using var Stream=File.OpenRead(FullPath);
        Fingerprint=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Stream));
        Pieces=[.. Imported.Nodes.Where(static Item=>Item.MeshIndex is not null).GroupBy(static Item=>Item.Name,StringComparer.Ordinal).OrderBy(static Group=>Group.Key,StringComparer.Ordinal)
            .Select(Group=>Group.SelectMany(Item=>Imported.Meshes[Item.MeshIndex!.Value].Positions.Select(Position=>System.Numerics.Vector3.Transform(Position,Item.WorldTransform))).ToArray())];
        return true;
    }
    private static bool TryReadInt(JsonElement Members,string Name,ref int Value){
        if(!Members.TryGetProperty(Name,out var Element)){ return true; }
        return Element.ValueKind==JsonValueKind.Number&&Element.TryGetInt32(out Value);
    }
    /// <summary>数値。JSON テキストをそのまま固定小数点に変換するため丸め誤差が生じない。「NaN」などの文字列は拒否する。</summary>
    private static bool TryReadScalar(JsonElement Members,string Name,ref LogicalScalar Value){
        if(!Members.TryGetProperty(Name,out var Element)){ return true; }
        return Element.ValueKind==JsonValueKind.Number&&LogicalScalar.TryParseInvariant(Element.GetRawText(),out Value);
    }
    private static bool TryReadVector(JsonElement Element,Logical.Vector3 Default,out Logical.Vector3 Value){
        Value=Default;
        if(Element.ValueKind!=JsonValueKind.Object){ return false; }
        var R=Default.R;
        var U=Default.U;
        var F=Default.F;
        if((Element.TryGetProperty("R",out var RElement)&&!TryReadNumber(RElement,out R))
            ||(Element.TryGetProperty("U",out var UElement)&&!TryReadNumber(UElement,out U))
            ||(Element.TryGetProperty("F",out var FElement)&&!TryReadNumber(FElement,out F))){ return false; }
        Value=new Logical.Vector3(R,U,F);
        return true;
    }
    private static bool TryReadNumber(JsonElement Element,out LogicalScalar Value){
        Value=default;
        return Element.ValueKind==JsonValueKind.Number&&LogicalScalar.TryParseInvariant(Element.GetRawText(),out Value);
    }
}
