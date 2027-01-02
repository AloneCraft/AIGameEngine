using System.Collections.Immutable;
using System.Numerics;
using AIGameEngine.Content;
using AIGameEngine.Content.Models;
using AIGameEngine.Content.VirtualGeometry;
using AIGameEngine.Cooking.VirtualGeometry;
using AIGameEngine.Contracts;
using AIGameEngine.Cooking;
using AIGameEngine.Interchange;
namespace AIGameEngine.ContentCompiler;
/// <summary>準備した中身 1 個。保管庫へ書いた後は <paramref name="Envelope"/> を空にして、長さだけを残す。</summary>
public sealed record PreparedModelArtifact(AssetKey Key,ContentArtifactKind Kind,string Name,byte[]Envelope,AssetArtifactReference Reference,Hash256 Address,ImmutableArray<AssetKey>Dependencies,int EnvelopeBytes);
public sealed record PreparedModelSource(AssetId AssetId,string SourceUri,ImmutableArray<PreparedModelArtifact>Artifacts,ImmutableArray<ContentCompileNode>Nodes,AssetKey Root);
/// <summary>コンパイルノードを公開する前に、すべての変換とエンベロープ検証を完了する。</summary>
public static class ModelArtifactPreparation{
    public const string CurrentToolVersion="cge.model@2";
    /// <summary>
    /// 骨とモーフの無いメッシュの、サブメッシュごとの仮想ジオメトリ(ADR-0100 決定 3、M0130 単位 3)。サブメッシュが使う頂点だけに詰めてからビルドする。
    /// 骨やモーフのあるメッシュは、頂点が動くので作らない(範囲外)。
    /// </summary>
    internal static List<VirtualGeometryEntry>BuildVirtualGeometryEntries(InterchangeDocument Document){
        List<VirtualGeometryEntry>Entries=[];
        for(var MeshIndex=0;MeshIndex<Document.Meshes.Length;MeshIndex++){
            var Mesh=Document.Meshes[MeshIndex];
            if(Mesh.Vertices.Influences is not null||Mesh.MorphTargets.Length!=0){continue;}
            var V=Mesh.Vertices;
            var Uvs=V.TexCoords.Length>0?V.TexCoords[0]:default;
            for(var SubmeshIndex=0;SubmeshIndex<Mesh.Submeshes.Length;SubmeshIndex++){
                var Submesh=Mesh.Submeshes[SubmeshIndex];
                if(Submesh.IndexCount<3){continue;}
                var Remap=new Dictionary<uint,uint>();
                List<VirtualGeometryVertex>Vertices=[];
                var Indices=new uint[Submesh.IndexCount-Submesh.IndexCount%3];
                for(var Corner=0;Corner<Indices.Length;Corner++){
                    var Source=Mesh.Indices[Submesh.FirstIndex+Corner];
                    if(!Remap.TryGetValue(Source,out var Target)){
                        Target=(uint)Vertices.Count;
                        Remap.Add(Source,Target);
                        Vertices.Add(new(V.Positions[(int)Source],V.Normals[(int)Source],V.Tangents[(int)Source],Uvs.IsDefaultOrEmpty?Vector2.Zero:Uvs[(int)Source]));
                    }
                    Indices[Corner]=Target;
                }
                var Built=VirtualGeometryBuilder.Build([..Vertices],Indices);
                // 元の細かい形から物体の向きの法線マップを焼く（M0130 単位 6）。UV が重なっていれば焼かない（そのメッシュは三角形の下限を使わない）。
                var NormalMapSize=ObjectNormalMapBaker.SizeFor(Indices.Length/3);
                if(ObjectNormalMapBaker.Bake([..Vertices],Indices,NormalMapSize) is{}NormalMap){Built=Built with{NormalMapSize=NormalMapSize,NormalMap=NormalMap};}
                Entries.Add(new(MeshIndex,SubmeshIndex,Built));
            }
        }
        return Entries;
    }
    public static PreparedModelSource Prepare(AssetId AssetId,InterchangeDocument Document,Hash256 SourceHash,Hash256 OptionsHash,string ToolVersion,IEnumerable<PreparedModelArtifact>?Resources=null,bool BuildVirtualGeometry=false){
        ArgumentNullException.ThrowIfNull(Document);
        var Errors=ModelImportPipeline.ValidateEngine(Document).Where(D=>D.Severity==ImportSeverity.Error).ToArray();
        if(Errors.Length!=0){throw new InvalidDataException(string.Join(Environment.NewLine,Errors.Select(D=>D.ToString())));}
        if(!AssetId.IsValid){throw new ArgumentException("A valid asset identity is required.",nameof(AssetId));}
        var Supplied=Resources?.ToArray()??[];
        RequireCount(Document,Supplied.Length);
        var Provenance=new ArtifactProvenance(ToolVersion,Document.Provenance.SourceUri,SourceHash,Document.Provenance.ImporterIdentity,OptionsHash);
        var Artifacts=new List<PreparedModelArtifact>();
        var ByKey=new Dictionary<AssetKey,PreparedModelArtifact>();
        AssetArtifactReference?LicenseReference=null;
        var License=Document.Provenance.License;
        LicenseReference=Leaf(SubAssetKind.License,string.Empty,ContentArtifactKind.License,ModelArtifactCodec.WriteLicense(new(License.Kind,License.Confirmed,License.Credit,License.SourceUrl,License.Restrictions))).Reference;
        foreach(var Resource in Supplied){
            var Checked=Validate(Resource.Key,Resource.Name,Resource.Envelope,Provenance);
            if(Checked!=Resource&&(!Checked.Reference.Equals(Resource.Reference)||Checked.Address!=Resource.Address||Checked.Kind!=Resource.Kind||!Checked.Dependencies.SequenceEqual(Resource.Dependencies))){throw new InvalidDataException("IMP902: prepared resource metadata does not match its envelope.");}
            Add(Checked);
        }
        var Meshes=new List<ModelReference>();
        foreach(var Mesh in Document.Meshes){
            var V=Mesh.Vertices;
            if(V.Normals.Length!=V.Count||V.Tangents.Length!=V.Count){throw new InvalidDataException("IMP110: runtime mesh streams must be generated before artifact preparation.");}
            var Payload=new ModelMeshData(Mesh.Name,V.Positions,V.Normals,V.Tangents,V.TexCoords,V.Colors,Mesh.Indices,[..Mesh.Submeshes.Select(S=>new ModelSubmesh(S.FirstIndex,S.IndexCount,S.MaterialSlot))],Mesh.DefaultMaterials,
                V.Influences is{}I?new(I.Joints,I.Weights):null,[..Mesh.MorphTargets.Select(M=>new ModelMorphTarget(M.Name,M.SparseVertices,M.PositionDeltas,M.NormalDeltas,M.TangentDeltas,M.DefaultWeight,[..M.InBetweens.Select(B=>new ModelMorphInBetween(B.Weight,B.PositionDeltas,B.NormalDeltas,B.TangentDeltas))]))],
                [..V.Custom.Select(C=>new ModelCustomStream(C.Semantic,C.Components,C.Values))],new(Mesh.Bounds.Min,Mesh.Bounds.Max));
            Meshes.Add(ModelReference.From(Leaf(SubAssetKind.Mesh,Mesh.Name,ContentArtifactKind.Mesh,ModelArtifactCodec.WriteMesh(Payload)).Reference));
        }
        var Skeletons=new List<ModelReference>();
        foreach(var Skeleton in Document.Skeletons){
            var Joints=Skeleton.JointNodes;
            var JointMap=Joints.Select((Node,Index)=>(Node,Index)).ToDictionary(P=>P.Node,P=>P.Index);
            var Root=Matrix4x4.Identity;
            for(var Parent=Skeleton.RootParentNode;Parent>=0;Parent=Document.Nodes[Parent].ParentIndex){Root*=Document.Nodes[Parent].Local.ToMatrix();}
            var Payload=new ModelSkeletonData(Skeleton.Name,[..Joints.Select(N=>Document.Nodes[N].Name)],[..Joints.Select(N=>JointMap.TryGetValue(Document.Nodes[N].ParentIndex,out var Parent)?Parent:-1)],
                [..Joints.Select(N=>Pose(Document.Nodes[N].Local))],[..Skeleton.JointFlags.Select(F=>(byte)F)],Root);
            Skeletons.Add(ModelReference.From(Leaf(SubAssetKind.Skeleton,Skeleton.Name,ContentArtifactKind.Skeleton,ModelArtifactCodec.WriteSkeleton(Payload)).Reference));
        }
        foreach(var Clip in Document.Clips){
            var Payload=new ModelAnimationClipData(Clip.Name,Clip.StartSeconds,Clip.EndSeconds,Clip.SourceFramesPerSecond,(uint)Clip.Flags,
                [..Clip.Transforms.Select(T=>new ModelTransformTrack(Document.Nodes[T.NodeIndex].Name,T.NodeIndex,Keys(T.Translation),Keys(T.Rotation),Keys(T.Scale)))],
                [..Clip.MorphWeights.Select(T=>new ModelMorphWeightTrack(T.NodeIndex,T.TargetIndex,Keys(T.Weights)!))],
                [..Clip.Curves.Select(C=>new ModelCurve(C.Name,Keys(C.Keys)!))],[..Clip.Events.Select(E=>new ModelAnimationEvent(E.TimeSeconds,E.Name,E.Payload))],
                Clip.RootMotion is{}R?new(R.NodeIndex,Keys(R.Translation)!,Keys(R.Rotation)!):null);
            _=Leaf(SubAssetKind.Clip,Clip.Name,ContentArtifactKind.AnimationClip,ModelArtifactCodec.WriteClip(Payload));
        }
        var Materials=new List<ModelReference>();
        foreach(var Material in Document.Materials){
            var Key=new AssetKey(AssetId,SubAssetIdentity.Derive(SubAssetKind.Material,Material.Name));
            if(!ByKey.TryGetValue(Key,out var Prepared)||Prepared.Kind!=ContentArtifactKind.Material){throw new InvalidDataException("IMP902: material resource was not prepared: "+Material.Name);}
            Materials.Add(ModelReference.From(Prepared.Reference));
        }
        if(Document.RuntimeBlocks.Any(static Block=>Block.Schema==ModelClipOrder.Schema)){throw new InvalidDataException("IMP902: animation order is owned by model preparation.");}
        if(Document.RuntimeBlocks.Any(static Block=>Block.Schema==VirtualGeometryCodec.Schema)){throw new InvalidDataException("IMP902: virtual geometry is owned by model preparation.");}
        var RuntimeBlocks=Document.RuntimeBlocks.Select(static Block=>new ModelRuntimeBlock(Block.Schema,Block.Payload)).ToList();
        if(Document.Clips.Length!=0){RuntimeBlocks.Add(ModelClipOrder.Create(Document.Clips.Select(static Clip=>Clip.Name)));}
        if(BuildVirtualGeometry&&BuildVirtualGeometryEntries(Document) is{Count:>0}Entries){RuntimeBlocks.Add(VirtualGeometryCodec.CreateBlock(Entries));}
        var Model=new ModelData(Path.GetFileNameWithoutExtension(Document.Provenance.SourceUri),
            [..Document.Nodes.Select(N=>new ModelNodeData(N.Name,N.ParentIndex,Pose(N.Local),N.MeshIndex,N.MaterialSlots,N.SkinIndex,(uint)N.Flags))],
            [..Meshes],[..Materials],[..Skeletons],
            [..Document.Skins.Select(S=>new ModelSkinData(S.Name,S.SkeletonIndex,S.JointMap,S.InverseBindMatrices,S.BindShape))],
            [..Document.Rig.Avatars.Select(A=>new ModelAvatarData(A.SkeletonIndex,A.RootNode,[..A.Bones.Select(B=>new ModelHumanBone(B.Bone,B.JointIndex))],A.RestToReference,A.HipsHeightMeters,A.MappingSource))],
            [..RuntimeBlocks],new(Document.Space.Origin.X,Document.Space.Origin.Y,Document.Space.Origin.Z));
        var RootKey=new AssetKey(AssetId,null);
        var RootArtifact=Validate(RootKey,Model.Name,ContentArtifactCodec.Write(new(ContentArtifactKind.Model,Provenance,Artifacts.Select(A=>A.Reference),ModelArtifactCodec.WriteModel(Model))),Provenance);
        Add(RootArtifact);
        foreach(var Artifact in Artifacts){
            if(Artifact.Dependencies.IsEmpty){continue;}
            // 中身を読むのは 1 個につき 1 回だけ。依存先ごとに読み直すと、部品の数の 2 乗の時間がかかる。
            if(!ContentArtifactCodec.TryRead(Artifact.Envelope,out var Decoded,out _)||Decoded is null){throw new InvalidDataException("IMP902: prepared dependency hash is inconsistent.");}
            var Declared=Decoded.Dependencies.ToHashSet();
            foreach(var Dependency in Artifact.Dependencies){
                if(!ByKey.TryGetValue(Dependency,out var Target)){throw new InvalidDataException("IMP902: prepared dependency is missing.");}
                if(!Declared.Contains(Target.Reference)){throw new InvalidDataException("IMP902: prepared dependency hash is inconsistent.");}
            }
        }
        var Nodes=Artifacts.Select(A=>{
            ReadOnlyMemory<byte>Snapshot=A.Envelope;
            return new ContentCompileNode(A.Key,Provenance.SourceUri,SourceHash,ToolVersion,Provenance.ImporterIdentity,OptionsHash,A.Dependencies,(_,_)=>ValueTask.FromResult(Snapshot));
        }).ToImmutableArray();
        _=ContentCompileGraph.Create(Nodes);
        return new(AssetId,Provenance.SourceUri,[..Artifacts],Nodes,RootKey);
        void Add(PreparedModelArtifact Artifact){
            if(Artifact.Key.AssetId!=AssetId||!ByKey.TryAdd(Artifact.Key,Artifact)){throw new InvalidDataException("IMP010: duplicate or foreign subasset identity.");}
            Artifacts.Add(Artifact);
        }
        PreparedModelArtifact Leaf(SubAssetKind SubKind,string Name,ContentArtifactKind Kind,byte[]Payload){
            var Key=new AssetKey(AssetId,SubAssetIdentity.Derive(SubKind,Name));
            var Result=Validate(Key,Name,ContentArtifactCodec.Write(new(Kind,Provenance,LicenseReference is{}LicenseDependency?[LicenseDependency]:[],Payload)),Provenance);
            Add(Result);
            return Result;
        }
    }
    /// <summary>作る中身の数が目録の上限に収まるかを、作り始める前に調べる。2 は、モデル自身と利用条件の分。</summary>
    internal static void RequireCount(InterchangeDocument Document,int Resources)=>
        ModelContentIndex.RequireSource(Document.Provenance.SourceUri,2L+Resources+Document.Meshes.Length+Document.Skeletons.Length+Document.Clips.Length);
    public static PreparedModelArtifact Validate(AssetKey Key,string Name,byte[]Envelope,ArtifactProvenance Provenance){
        if(!Key.IsValid||!ContentArtifactCodec.TryRead(Envelope,out var Artifact,out var Error)||Artifact is null){throw new InvalidDataException("IMP902: invalid prepared envelope.");}
        if(Artifact.Provenance!=Provenance||!Envelope.AsSpan().SequenceEqual(ContentArtifactCodec.Write(Artifact))){throw new InvalidDataException("IMP902: resource envelope is noncanonical or has inconsistent provenance.");}
        return new(Key,Artifact.Kind,Name,Envelope,new(Key,Artifact.ContentHash),ContentArtifactCodec.ComputeAddress(Envelope),[..Artifact.Dependencies.Select(D=>D.Key)],Envelope.Length);
    }
    /// <summary>準備した中身を保管庫へ書き、メモリから放す。以後は、使うときに保管庫から読む。</summary>
    internal static async Task<PreparedModelSource>StoreAsync(ContentAddressedStore Store,PreparedModelSource Source,CancellationToken CancellationToken){
        if(Source.Artifacts.All(static Artifact=>Artifact.Envelope.Length==0)){return Source;}
        var Artifacts=ImmutableArray.CreateBuilder<PreparedModelArtifact>(Source.Artifacts.Length);
        foreach(var Artifact in Source.Artifacts){
            var Published=await Store.PublishAsync(Artifact.Key,Artifact.Envelope,CancellationToken);
            if(Published.Address!=Artifact.Address||Published.Reference!=Artifact.Reference){throw new InvalidDataException("IMP902: stored artifact differs from its prepared identity.");}
            Artifacts.Add(Artifact with{Envelope=[]});
        }
        var First=Source.Nodes[0];
        return Stored(Store,Source.AssetId,Source.SourceUri,Artifacts.MoveToImmutable(),First.SourceHash,First.OptionsHash,First.ToolVersion,First.ImporterIdentity);
    }
    /// <summary>保管庫にある中身から、コンパイルノードを組み立てる。</summary>
    internal static PreparedModelSource Stored(ContentAddressedStore Store,AssetId AssetId,string SourceUri,ImmutableArray<PreparedModelArtifact>Artifacts,Hash256 SourceHash,Hash256 OptionsHash,string ToolVersion,string ImporterIdentity)=>
        new(AssetId,SourceUri,Artifacts,[..Artifacts.Select(Artifact=>{
            var Address=Artifact.Address;
            return new ContentCompileNode(Artifact.Key,SourceUri,SourceHash,ToolVersion,ImporterIdentity,OptionsHash,Artifact.Dependencies,(_,Token)=>Store.ReadAsync(Address,Token));
        })],new AssetKey(AssetId,null));
    private static ModelLocalTransform Pose(InterchangeTransform T)=>new(T.Translation,T.Rotation,T.Scale);
    private static ModelKeys<T>?Keys<T>(InterchangeKeys<T>?K) where T:struct=>K is null?null:new(K.Times,K.Values,(ModelInterpolation)K.Interpolation,K.InTangents,K.OutTangents);
}
