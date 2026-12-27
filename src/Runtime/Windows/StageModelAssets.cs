using System.Numerics;
using CSharpGameEngine.Content;
using CSharpGameEngine.Content.Models;
using CSharpGameEngine.Content.VirtualGeometry;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
namespace CSharpGameEngine.Runtime.Windows;
internal static class StageModelAssets {
    /// <param name="Node">元のノードの名前。</param>
    /// <param name="Slot">モデルの中での材質の番号。</param>
    internal readonly record struct Placement(int MeshIndex,int MaterialIndex,Matrix4x4 LocalTransform,string Node,int Slot);
    internal static Placement[]AppendStatic(ModelAssetBundle Bundle,List<StageMeshCreateInfo>Meshes,List<StageMaterialCreateInfo>Materials,
        MeshDistanceField?[]?Fields=null,bool Portable=false)=>Append(Bundle,Meshes,Materials,false,Fields,Portable).Placements;
    internal static (Placement[]Placements,int[]Skinned)AppendSkeletal(ModelAssetBundle Bundle,List<StageMeshCreateInfo>Meshes,List<StageMaterialCreateInfo>Materials)=>Append(Bundle,Meshes,Materials,true,null,false);
    private static (Placement[]Placements,int[]Skinned)Append(ModelAssetBundle Bundle,List<StageMeshCreateInfo>Meshes,List<StageMaterialCreateInfo>Materials,bool Skeletal,MeshDistanceField?[]?Fields,bool Portable){
        var Model=Bundle.Model;
        if(Skeletal&&Model.Skins.Length!=1){ throw new InvalidDataException("A skeletal model must have exactly one normalized skin."); }
        if(Fields is not null&&Fields.Length!=Bundle.Meshes.Length){ throw new ArgumentException("Distance field count differs from the model mesh count.",nameof(Fields)); }
        var MaterialOffset=Materials.Count;
        AppendMaterials(Bundle,Materials,Portable);
        var World=new Matrix4x4[Model.Nodes.Length];
        var Geometry=new Dictionary<(int Mesh,int Submesh,int Skin),int>();
        // 取り込みで作った仮想ジオメトリ（M0130）。スキニングするメッシュには作らないので、静的なモデルだけが持つ。
        var VirtualGeometry=!Skeletal&&!Portable?VirtualGeometryCodec.Read(Model).ToDictionary(static Entry=>(Entry.MeshIndex,Entry.SubmeshIndex),static Entry=>Entry.Mesh):null;
        var Placements=new List<Placement>();var Skinned=new List<int>();
        for(var NodeIndex=0;NodeIndex<Model.Nodes.Length;NodeIndex++){
            var Node=Model.Nodes[NodeIndex];
            World[NodeIndex]=Node.Local.ToMatrix()*(Node.ParentIndex<0?Matrix4x4.Identity:World[Node.ParentIndex]);
            if(Node.MeshIndex<0){ continue; }
            var Mesh=Bundle.Meshes[Node.MeshIndex];
            var SkinIndex=Skeletal?Node.SkinIndex:-1;
            for(var SubmeshIndex=0;SubmeshIndex<Mesh.Submeshes.Length;SubmeshIndex++){
                var Submesh=Mesh.Submeshes[SubmeshIndex];
                var Slots=Node.MaterialSlots.IsEmpty?Mesh.DefaultMaterials:Node.MaterialSlots;
                if(Submesh.MaterialSlot<0||Submesh.MaterialSlot>=Slots.Length||Slots[Submesh.MaterialSlot]<0||Slots[Submesh.MaterialSlot]>=Model.Materials.Length){ throw new InvalidDataException("A model draw has no valid material slot."); }
                var Key=(Node.MeshIndex,SubmeshIndex,SkinIndex);
                if(!Geometry.TryGetValue(Key,out var MeshIndex)){
                    StageSkinCreateInfo?Skin=null;
                    if(SkinIndex>=0){
                        if(Mesh.Influences is not{}Influences){ throw new InvalidDataException("A skinned model mesh has no joint and weight streams."); }
                        var Binding=Model.Skins[SkinIndex];var Skeleton=Bundle.Skeletons[Binding.SkeletonIndex];
                        var Joints=new ushort[Influences.JointIndices.Length];
                        for(var Index=0;Index<Joints.Length;Index++){
                            var Source=Influences.JointIndices[Index];
                            if(Source>=Binding.JointMap.Length){ throw new InvalidDataException("A mesh influence is absent from its skin joint map."); }
                            Joints[Index]=checked((ushort)Binding.JointMap[Source]);
                        }
                        Skin=new(){JointCount=Skeleton.JointNames.Length,JointIndices=Joints,Weights=Influences.Weights};
                    }
                    MeshIndex=Meshes.Count;Geometry.Add(Key,MeshIndex);
                    Meshes.Add(new(){Positions=Mesh.Positions,Normals=Mesh.Normals,Tangents=Mesh.Tangents,Uvs=Mesh.TextureCoordinates[0],
                        Indices=Mesh.Indices.AsSpan(Submesh.FirstIndex,Submesh.IndexCount).ToArray(),Skin=Skin,DistanceField=Fields?[Node.MeshIndex],
                        Extras=Extras(Mesh),
                        Morphs=Mesh.Morphs.IsEmpty?null:[.. Mesh.Morphs.Select(static Morph=>ToStage(Morph))],
                        VirtualGeometry=VirtualGeometry is not null&&VirtualGeometry.TryGetValue((Node.MeshIndex,SubmeshIndex),out var Built)?ToStage(Built):null});
                    if(Skin is not null){ Skinned.Add(MeshIndex); }
                }
                Placements.Add(new(MeshIndex,MaterialOffset+Slots[Submesh.MaterialSlot],SkinIndex>=0?Matrix4x4.Identity:World[NodeIndex],Node.Name,Slots[Submesh.MaterialSlot]));
            }
        }
        return ([..Placements],[..Skinned]);
    }
    /// <summary>頂点の色と 2 枚目からの貼り位置。どちらも無い形では null。</summary>
    private static StageVertexExtra[]?Extras(ModelMeshData Mesh){
        if(Mesh.Colors.IsEmpty&&Mesh.TextureCoordinates.Length<2){ return null; }
        var Extras=new StageVertexExtra[Mesh.Positions.Length];
        Vector2 Uv(int Set,int Vertex)=>Mesh.TextureCoordinates[Set<Mesh.TextureCoordinates.Length?Set:0][Vertex];
        for(var Vertex=0;Vertex<Extras.Length;Vertex++){
            Extras[Vertex]=new(){ Color=Mesh.Colors.IsEmpty?Vector4.One:Mesh.Colors[0][Vertex],Uv1=Uv(1,Vertex),Uv2=Uv(2,Vertex),Uv3=Uv(3,Vertex) };
        }
        return Extras;
    }
    /// <summary>動かない頂点を省く。</summary>
    private static StageMorphTarget ToStage(ModelMorphTarget Morph){
        List<int>Vertices=[];List<Vector3>Positions=[];List<Vector3>Normals=[];
        for(var Index=0;Index<Morph.Positions.Length;Index++){
            var Normal=Morph.Normals.IsEmpty?Vector3.Zero:Morph.Normals[Index];
            if(Morph.Positions[Index]==Vector3.Zero&&Normal==Vector3.Zero){ continue; }
            Vertices.Add(Morph.SparseVertices.IsEmpty?Index:Morph.SparseVertices[Index]);
            Positions.Add(Morph.Positions[Index]);
            Normals.Add(Normal);
        }
        return new(Morph.Name,[.. Vertices],[.. Positions],[.. Normals]);
    }
    /// <summary>仮想ジオメトリを、描画器の GPU の表の形へ写す。</summary>
    internal static StageVirtualGeometryCreateInfo ToStage(VirtualGeometryMesh Mesh){
        var Vertices=new StageVirtualGeometryVertex[Mesh.Vertices.Length];
        for(var Index=0;Index<Vertices.Length;Index++){
            var Vertex=Mesh.Vertices[Index];
            Vertices[Index]=new(){ Position=Vertex.Position,Normal=Vertex.Normal,Tangent=Vertex.Tangent,Uv=Vertex.Uv };
        }
        var Clusters=new StageVirtualGeometryCluster[Mesh.Clusters.Length];
        for(var Index=0;Index<Clusters.Length;Index++){
            var Cluster=Mesh.Clusters[Index];
            Clusters[Index]=new(){ FirstIndex=checked((uint)Cluster.FirstIndex),IndexCount=checked((uint)Cluster.IndexCount),Group=checked((uint)Cluster.Group),ParentGroup=Cluster.ParentGroup };
        }
        var Groups=new StageVirtualGeometryGroup[Mesh.Groups.Length];
        var TriangleSizes=Mesh.GroupTriangleSizes();
        for(var Index=0;Index<Groups.Length;Index++){
            var Group=Mesh.Groups[Index];
            Groups[Index]=new(){ BoundsCentre=Group.BoundsCentre,BoundsRadius=Group.BoundsRadius,Error=Group.Error,TriangleSize=TriangleSizes[Index] };
        }
        return new(){ Vertices=Vertices,Indices=Mesh.Indices,Clusters=Clusters,Groups=Groups,
            ObjectNormalMap=Mesh.NormalMap is{ }NormalMap?RenderArtifactCodec.CreateProceduralTexture(Mesh.NormalMapSize,Mesh.NormalMapSize,NormalMap):null };
    }
    private static void AppendMaterials(ModelAssetBundle Bundle,List<StageMaterialCreateInfo>Materials,bool Portable){
        if(Portable){
            foreach(var Reference in Bundle.Model.Materials){
                var Bytes=Bundle.ReadEnvelopeAsync(Reference).AsTask().GetAwaiter().GetResult();
                var Material=RenderArtifactCodec.ReadMaterialDefinition(Bytes);
                Materials.Add(new(){BaseColorFactor=Material.BaseColorFactor,RoughnessFactor=Material.RoughnessFactor,
                    MetallicFactor=Material.MetallicFactor,EmissiveNits=Material.EmissiveNits,
                    EmissiveTextureLuminanceScale=Material.EmissiveTextureLuminanceScale,WorldGrid=Material.WorldGrid});
            }
            return;
        }
        var Catalog=new RenderMaterialCatalog();
        foreach(var Entry in Bundle.Manifest.Entries.Where(static Entry=>Entry.Kind==ContentArtifactKind.Texture)){
            var Bytes=Bundle.ReadEnvelopeAsync(ModelReference.From(Entry.Reference)).AsTask().GetAwaiter().GetResult();
            Catalog.RegisterTexture(Entry.Reference.Key,Bytes);
        }
        foreach(var Reference in Bundle.Model.Materials){
            var Bytes=Bundle.ReadEnvelopeAsync(Reference).AsTask().GetAwaiter().GetResult();
            var Material=Catalog.RegisterMaterial(Reference.ToReference().Key,Bytes);
            Materials.Add(new(){BaseColorFactor=Material.BaseColorFactor,RoughnessFactor=Material.RoughnessFactor,MetallicFactor=Material.MetallicFactor,
                EmissiveNits=Material.EmissiveNits,EmissiveTextureLuminanceScale=Material.EmissiveTextureLuminanceScale,BaseColorTexture=Material.BaseColorTexture,
                NormalTexture=Material.NormalTexture,MetallicRoughnessTexture=Material.MetallicRoughnessTexture,EmissiveTexture=Material.EmissiveTexture,WorldGrid=Material.WorldGrid,
                Surface=Material.Look is{ }Look?Surface(Look):null});
        }
    }
    /// <summary>取り込んだ材質の透明の扱い、両面、トゥーンの陰影と輪郭線を、描画の表面にする。</summary>
    private static StageSurface Surface(StageImportedLook Look)=>new(){
        Blend=Look.Blend,MaskThreshold=Look.MaskThreshold,TwoSided=Look.TwoSided,
        Toon=Look.Toon is{ }Toon?new StageToon { ShadowEdge=Toon.ShadowEdge,Blur=Toon.Blur,ShadowColor=Toon.ShadowColor }:null,
        Outline=Look.Toon is{ OutlineWidthMeters:>0f }Line&&Look.Blend!=StageSurfaceBlend.Translucent?new StageOutline { WidthMeters=Line.OutlineWidthMeters,Color=Line.OutlineColor }:null,
    };
}
