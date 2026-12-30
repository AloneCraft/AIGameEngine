using AIGameEngine.Lighting;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using SharpGLTF.Schema2;
using SharpGLTF.Validation;

namespace AIGameEngine.Import.Gltf;

/// <summary>
/// .gltfまたは.glbファイルから最初のメッシュ／プリミティブをインポートする。ベースカラーのテクスチャ（エンコード済みバイト列のまま。デコードしない）と
/// baseColorFactorも含む。シーングラフ、複数メッシュ、完全なPBRマテリアルには対応しない。汎用glTFインポーターではなく、最小限の垂直スライスである。
/// </summary>
public static partial class GltfImporter{
    public static GltfImportResult Import(string FilePath){
        ArgumentException.ThrowIfNullOrWhiteSpace(FilePath);

        var FullPath=Path.GetFullPath(FilePath);
        if(!File.Exists(FullPath)){
            return Failed($"glTF file not found: {FullPath}");
        }

        ModelRoot Model;
        try{
            Model=ModelRoot.Load(FullPath);
        }catch(Exception Ex) when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Ex)){
            // SharpGLTFには、不正入力に対する網羅的な例外一覧が文書化されていない。
            // 不正ファイルによる未処理例外が、このインポーターから漏れてはならない。
            return Failed($"Failed to parse glTF file '{FullPath}': {Ex.Message}");
        }

        if(Model.LogicalMeshes.Count==0){
            return Failed("glTF file contains no meshes.");
        }

        Mesh Mesh=Model.LogicalMeshes[0];
        if(Mesh.Primitives.Count==0){
            return Failed("glTF mesh contains no primitives.");
        }

        MeshPrimitive Primitive=Mesh.Primitives[0];

        Accessor?PositionAccessor=Primitive.GetVertexAccessor("POSITION");
        if(PositionAccessor is null){
            return Failed("glTF primitive has no POSITION attribute.");
        }

        Vector3[]RawPositions=[.. PositionAccessor.AsVector3Array()];

        Accessor?NormalAccessor=Primitive.GetVertexAccessor("NORMAL");
        Vector3[]?RawNormals=NormalAccessor is null?null:[.. NormalAccessor.AsVector3Array()];
        var NormalsUsable=RawNormals is not null&&RawNormals.Length==RawPositions.Length;

        Accessor?UvAccessor=Primitive.GetVertexAccessor("TEXCOORD_0");
        Vector2[]?RawUvs=UvAccessor is null?null:[.. UvAccessor.AsVector2Array()];
        var UvsUsable=RawUvs is not null&&RawUvs.Length==RawPositions.Length;

        Material?Material=Primitive.Material;
        MaterialChannel?BaseColorChannel=Material?.FindChannel("BaseColor");
        Vector4 BaseColorFactor=BaseColorChannel?.Color??new Vector4(1f,1f,1f,1f);

        List<(int A,int B,int C)>Triangles=[.. Primitive.GetTriangleIndices()];
        if(Triangles.Count==0){
            return Failed("glTF primitive has no triangles.");
        }

        List<GltfImportDiagnostic>Diagnostics=[];
        var BaseColorTextureBytes=ExtractTextureBytes(BaseColorChannel,Diagnostics,"glTF primitive");
        Vector3[]Positions;
        Vector3[]Normals;
        Vector2[]Uvs;
        uint[]Indices;

        if(!UvsUsable){
            Diagnostics.Add(new GltfImportDiagnostic(GltfImportDiagnosticSeverity.Warning,
                "TEXCOORD_0 attribute missing or inconsistent; synthesized (0,0) UV for every vertex."));
        }
        ApplyUvTransform(RawUvs,UvsUsable,ResolveUvTransform(Material,Diagnostics,"glTF primitive"));

        if(NormalsUsable){
            Positions=RawPositions;
            Normals=RawNormals!;
            Uvs=UvsUsable?RawUvs!:new Vector2[RawPositions.Length];
            Indices=new uint[Triangles.Count*3];

            for(var I=0;I<Triangles.Count;I++){
                Indices[(I*3)+0]=(uint)Triangles[I].A;
                Indices[(I*3)+1]=(uint)Triangles[I].B;
                Indices[(I*3)+2]=(uint)Triangles[I].C;
            }
        }else{
            // 1つの頂点を複数の面で共有すると、保持できる法線（NORMAL）は1つだけ。そのため、NORMAL属性がない、または
            // 一貫しない場合に、その場で修正することはできない。各三角形を共有しない3頂点へ展開し、
            // 面ごとに計算したフラット法線を持たせる。UVも同じ展開に合わせて引き継ぎ、
            // NORMALのケースを根拠とするため、別の処理は行わない。
            Diagnostics.Add(new GltfImportDiagnostic(GltfImportDiagnosticSeverity.Warning,
                $"NORMAL attribute missing or inconsistent; synthesized {Triangles.Count} flat per-face normal(s)."));

            Positions=new Vector3[Triangles.Count*3];
            Normals=new Vector3[Triangles.Count*3];
            Uvs=new Vector2[Triangles.Count*3];
            Indices=new uint[Triangles.Count*3];

            for(var I=0;I<Triangles.Count;I++){
                (var A,var B,var C)=Triangles[I];
                Vector3 Pa=RawPositions[A];
                Vector3 Pb=RawPositions[B];
                Vector3 Pc=RawPositions[C];

                Vector3 FaceNormalUnnormalized=Vector3.Cross(Pb-Pa,Pc-Pa);
                Vector3 FaceNormal=FaceNormalUnnormalized.LengthSquared()>1e-12f
                    ?Vector3.Normalize(FaceNormalUnnormalized)
                    :Vector3.UnitY;

                var BaseIndex=I*3;
                Positions[BaseIndex+0]=Pa;
                Positions[BaseIndex+1]=Pb;
                Positions[BaseIndex+2]=Pc;
                Normals[BaseIndex+0]=FaceNormal;
                Normals[BaseIndex+1]=FaceNormal;
                Normals[BaseIndex+2]=FaceNormal;
                Uvs[BaseIndex+0]=UvsUsable?RawUvs![A]:Vector2.Zero;
                Uvs[BaseIndex+1]=UvsUsable?RawUvs![B]:Vector2.Zero;
                Uvs[BaseIndex+2]=UvsUsable?RawUvs![C]:Vector2.Zero;
                Indices[BaseIndex+0]=(uint)(BaseIndex+0);
                Indices[BaseIndex+1]=(uint)(BaseIndex+1);
                Indices[BaseIndex+2]=(uint)(BaseIndex+2);
            }
        }

        ImportedMesh ImportedMesh=new(){
            Positions=Positions,
            Normals=Normals,
            Uvs=Uvs,
            BaseColorTextureBytes=BaseColorTextureBytes,
            BaseColorFactor=BaseColorFactor,
            Indices=Indices,
            Bounds=BoundingBox.FromPoints(Positions),
        };

        return GltfImportResult.Succeeded(ImportedMesh,Diagnostics);
    }

    private static GltfImportResult Failed(string Message)=>
        GltfImportResult.Failed([new GltfImportDiagnostic(GltfImportDiagnosticSeverity.Error,Message)]);

    /// <summary>
    /// glTFシーングラフ内のメッシュを持つノードとライトを持つノードをすべてインポートし、
    /// 完全に解決したワールド変換とともに<see cref="ImportedScene.Nodes"/>へ平坦化する
    ///（<see cref="ImportedSceneNode"/>を参照）。<see cref="Import(string)"/>と異なり、ノード階層全体と、
    /// すべてのマテリアルのNormal／MetallicRoughnessチャンネルをたどる。単一アセットのプレビューではなく、複数オブジェクトのレベルを移行するために必要。
    /// 既存の<see cref="Import(string)"/>利用側には影響しない、独立した追加エントリーポイントである。
    /// </summary>
    private static readonly ReadSettings SceneReadSettings=new(){Validation=ValidationMode.TryFix};

    public static GltfSceneImportResult ImportScene(string FilePath,GltfImportOptions?Options=null){
        ArgumentException.ThrowIfNullOrWhiteSpace(FilePath);
        Options??=new GltfImportOptions();
        Options.Validate();

        var FullPath=Path.GetFullPath(FilePath);
        if(!File.Exists(FullPath)){
            return SceneFailed($"glTF file not found: {FullPath}");
        }

        ModelRoot Model;
        try{
            Model=ModelRoot.Load(FullPath,SceneReadSettings);
        }catch(Exception Ex) when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Ex)){
            // Import(string)と同様、SharpGLTFには不正入力に対する網羅的な例外一覧が文書化されていない。
            // そのため、不正ファイルによる未処理例外が漏れてはならない。
            return SceneFailed($"Failed to parse glTF file '{FullPath}': {Ex.Message}");
        }

        return ImportScene(Model,Options);
    }

    /// <summary>自己完結した GLB を開いたストリームから読み込む。</summary>
    public static GltfSceneImportResult ImportGlbScene(Stream Source,GltfImportOptions?Options=null){
        ArgumentNullException.ThrowIfNull(Source);
        Options??=new GltfImportOptions();
        Options.Validate();
        ModelRoot Model;
        try{
            Model=ModelRoot.ReadGLB(Source,SceneReadSettings);
        }catch(Exception Ex) when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Ex)){
            return SceneFailed($"Failed to parse GLB: {Ex.Message}");
        }
        return ImportScene(Model,Options);
    }

    private static GltfSceneImportResult ImportScene(ModelRoot Model,GltfImportOptions Options){
        if(Model.DefaultScene is null){
            return SceneFailed("glTF file has no default scene.");
        }

        List<GltfImportDiagnostic>Diagnostics=[];

        var MeshIndexByGltfMesh=new Dictionary<Mesh,List<(int PrimitiveIndex,int MeshIndex)>>();
        List<ImportedMeshData>Meshes=[];
        var MaterialIndexByGltfMaterial=new Dictionary<Material,int>();
        List<ImportedPbrMaterial>Materials=[];
        List<ImportedLight>Lights=[];
        var LightIndexByGltfLight=new Dictionary<PunctualLight,int>();
        List<ImportedSceneNode>Nodes=[];
        List<ImportedSkin>Skins=[];
        var SkinIndexByGltfSkin=new Dictionary<Skin,int>();

        foreach(Node Node in Flatten(Model.DefaultScene.VisualChildren)){
            Mesh?Mesh=Node.Mesh;
            PunctualLight?Light=Node.PunctualLight;

            if(Mesh is null&&Light is null){
                continue;
            }

            int?LightIndex=null;
            if(Light is not null){
                if(!LightIndexByGltfLight.TryGetValue(Light,out var ExistingLightIndex)){
                    ExistingLightIndex=Lights.Count;
                    Lights.Add(ImportLight(Light));
                    LightIndexByGltfLight[Light]=ExistingLightIndex;
                }
                LightIndex=ExistingLightIndex;
            }

            if(Mesh is null){
                Nodes.Add(new ImportedSceneNode{
                    Name=Node.Name??string.Empty,
                    WorldTransform=GltfAxisConversion.ConvertWorldTransform(Node.WorldMatrix),
                    LightIndex=LightIndex,
                });
                continue;
            }

            if(!MeshIndexByGltfMesh.TryGetValue(Mesh,out List<(int PrimitiveIndex,int MeshIndex)>?PrimitiveMeshIndices)){
                PrimitiveMeshIndices=[];
                for(var PrimitiveIndex=0;PrimitiveIndex<Mesh.Primitives.Count;PrimitiveIndex++){
                    MeshPrimitive Primitive=Mesh.Primitives[PrimitiveIndex];
                    ImportedMeshData?MeshData=ImportPrimitiveGeometry(Primitive,Diagnostics,Mesh.Name??Node.Name??"(unnamed)");
                    if(MeshData is null){
                        continue;
                    }

                    PrimitiveMeshIndices.Add((PrimitiveIndex,Meshes.Count));
                    Meshes.Add(MeshData);
                }
                MeshIndexByGltfMesh[Mesh]=PrimitiveMeshIndices;
            }

            int?SkinIndex=null;
            if(Node.Skin is{}GltfSkin){
                if(!SkinIndexByGltfSkin.TryGetValue(GltfSkin,out var ExistingSkinIndex)){
                    ExistingSkinIndex=Skins.Count;
                    Skins.Add(ImportSkin(GltfSkin,Diagnostics));
                    SkinIndexByGltfSkin[GltfSkin]=ExistingSkinIndex;
                }
                SkinIndex=ExistingSkinIndex;
            }

            foreach((var PrimitiveIndex,var MeshIndex)in PrimitiveMeshIndices){
                MeshPrimitive Primitive=Mesh.Primitives[PrimitiveIndex];
                Material?Material=Primitive.Material;

                int MaterialIndex;
                if(Material is null){
                    MaterialIndex=GetOrAddDefaultMaterial(Materials,MaterialIndexByGltfMaterial);
                }else if(!MaterialIndexByGltfMaterial.TryGetValue(Material,out MaterialIndex)){
                    MaterialIndex=Materials.Count;
                    Materials.Add(ImportMaterial(Material,Options,Diagnostics));
                    MaterialIndexByGltfMaterial[Material]=MaterialIndex;
                }

                Nodes.Add(new ImportedSceneNode{
                    Name=Node.Name??string.Empty,
                    WorldTransform=GltfAxisConversion.ConvertWorldTransform(Node.WorldMatrix),
                    MeshIndex=MeshIndex,
                    MaterialIndex=MaterialIndex,
                    LightIndex=LightIndex,
                    SkinIndex=SkinIndex,
                });
            }
        }

        ImportedScene Scene=new(){
            Nodes=Nodes,
            Meshes=Meshes,
            Materials=Materials,
            Lights=Lights,
            Skins=Skins,
        };

        return GltfSceneImportResult.Succeeded(Scene,Diagnostics);
    }

    /// <summary>描画ノードの階層全体を深さ優先でたどる。ソースシーンにはTransform／ピボット用の入れ子ノードがありうるため、トップレベルの子だけとは限らない。子孫をすべて走査する。</summary>
    private static IEnumerable<Node>Flatten(IEnumerable<Node>Roots){
        foreach(Node Node in Roots){
            yield return Node;
            foreach(Node Descendant in Flatten(Node.VisualChildren)){
                yield return Descendant;
            }
        }
    }
}
