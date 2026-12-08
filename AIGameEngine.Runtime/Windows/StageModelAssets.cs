using System.Numerics;
using AIGameEngine.Engine.Content;
using AIGameEngine.Engine.Content.Models;
using AIGameEngine.Engine.Content.VirtualGeometry;
using AIGameEngine.Contracts;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Engine.Rendering.Pipeline;
namespace AIGameEngine.Runtime.Windows;
internal static class StageModelAssets{
    internal readonly record struct Placement(int MeshIndex,int MaterialIndex,Matrix4x4 LocalTransform);
    internal static Placement[]AppendStatic(ModelAssetBundle Bundle,List<StageMeshCreateInfo>Meshes,List<StageMaterialCreateInfo>Materials,
        MeshDistanceField?[]?Fields=null,bool Portable=false,bool PortableTextures=false)=>
        Append(Bundle,Meshes,Materials,false,Fields,Portable,PortableTextures).Placements;
    internal static(Placement[]Placements,int[]Skinned)AppendSkeletal(ModelAssetBundle Bundle,List<StageMeshCreateInfo>Meshes,List<StageMaterialCreateInfo>Materials,
        bool Portable=false,bool PortableTextures=false)=>Append(Bundle,Meshes,Materials,true,null,Portable,PortableTextures);
    private static(Placement[]Placements,int[]Skinned)Append(ModelAssetBundle Bundle,List<StageMeshCreateInfo>Meshes,List<StageMaterialCreateInfo>Materials,bool Skeletal,MeshDistanceField?[]?Fields,bool Portable,bool PortableTextures=false){
        var Model=Bundle.Model;
        if(Skeletal&&Model.Skins.Length!=1){throw new InvalidDataException("A skeletal model must have exactly one normalized skin.");}
        if(Fields is not null&&Fields.Length!=Bundle.Meshes.Length){throw new ArgumentException("Distance field count differs from the model mesh count.",nameof(Fields));}
        var MaterialOffset=Materials.Count;
        AppendMaterials(Bundle,Materials,Portable,PortableTextures);
        var World=new Matrix4x4[Model.Nodes.Length];
        var Geometry=new Dictionary<(int Mesh,int Submesh,int Skin),int>();
        // 取り込みで作った仮想ジオメトリ（M0130）。スキニングするメッシュには作らないので、静的なモデルだけが持つ。
        Dictionary<(int MeshIndex,int SubmeshIndex),VirtualGeometryMesh>?VirtualGeometry;
        if(!Skeletal&&!Portable){
            VirtualGeometry=VirtualGeometryCodec.Read(Model).ToDictionary(static Entry=>(Entry.MeshIndex,Entry.SubmeshIndex),static Entry=>Entry.Mesh);
        }else{
            VirtualGeometry=null;
        }
        var Placements=new List<Placement>();var Skinned=new List<int>();
        for(var NodeIndex=0;NodeIndex<Model.Nodes.Length;NodeIndex++){
            var Node=Model.Nodes[NodeIndex];
            Matrix4x4 前の値=Node.Local.ToMatrix();
            Matrix4x4 選んだ値;
            if(Node.ParentIndex<0){
                選んだ値=Matrix4x4.Identity;
            }else{
                選んだ値=World[Node.ParentIndex];
            }
            World[NodeIndex]=前の値*選んだ値;
            if(Node.MeshIndex<0){continue;}
            var Mesh=Bundle.Meshes[Node.MeshIndex];
            int SkinIndex;
            if(Skeletal){
                SkinIndex=Node.SkinIndex;
            }else{
                SkinIndex=-1;
            }
            for(var SubmeshIndex=0;SubmeshIndex<Mesh.Submeshes.Length;SubmeshIndex++){
                var Submesh=Mesh.Submeshes[SubmeshIndex];
                System.Collections.Immutable.ImmutableArray<int>Slots;
                if(Node.MaterialSlots.IsEmpty){
                    Slots=Mesh.DefaultMaterials;
                }else{
                    Slots=Node.MaterialSlots;
                }
                if(Submesh.MaterialSlot<0||Submesh.MaterialSlot>=Slots.Length||Slots[Submesh.MaterialSlot]<0||Slots[Submesh.MaterialSlot]>=Model.Materials.Length){throw new InvalidDataException("A model draw has no valid material slot.");}
                var Key=(Node.MeshIndex,SubmeshIndex,SkinIndex);
                if(!Geometry.TryGetValue(Key,out var MeshIndex)){
                    StageSkinCreateInfo?Skin=null;
                    if(SkinIndex>=0){
                        if(Mesh.Influences is not{}Influences){throw new InvalidDataException("A skinned model mesh has no joint and weight streams.");}
                        var Binding=Model.Skins[SkinIndex];var Skeleton=Bundle.Skeletons[Binding.SkeletonIndex];
                        var(PaletteIndices,PaletteCount)=Binding.PaletteLayout(Skeleton.JointNames.Length);
                        var Joints=new ushort[Influences.JointIndices.Length];
                        for(var Index=0;Index<Joints.Length;Index++){
                            var Source=Influences.JointIndices[Index];
                            if(Source>=Binding.JointMap.Length){throw new InvalidDataException("A mesh influence is absent from its skin joint map.");}
                            Joints[Index]=checked((ushort)PaletteIndices[Source]);
                        }
                        Skin=new(){JointCount=PaletteCount,JointIndices=Joints,Weights=Influences.Weights};
                    }
                    MeshIndex=Meshes.Count;Geometry.Add(Key,MeshIndex);
                    StageVirtualGeometryCreateInfo?仮想ジオメトリ=null;
                    if(VirtualGeometry is not null&&VirtualGeometry.TryGetValue((Node.MeshIndex,SubmeshIndex),out var Built)){
                        仮想ジオメトリ=ToStage(Built);
                    }
                    Meshes.Add(new(){Positions=Mesh.Positions,Normals=Mesh.Normals,Tangents=Mesh.Tangents,Uvs=Mesh.TextureCoordinates[0],
                        Indices=Mesh.Indices.AsSpan(Submesh.FirstIndex,Submesh.IndexCount).ToArray(),Skin=Skin,DistanceField=Fields?[Node.MeshIndex],
                        VirtualGeometry=仮想ジオメトリ});
                    if(Skin is not null){Skinned.Add(MeshIndex);}
                }
                int 前の値2=MaterialOffset+Slots[Submesh.MaterialSlot];
                Matrix4x4 選んだ値2;
                if(SkinIndex>=0){
                    選んだ値2=Matrix4x4.Identity;
                }else{
                    選んだ値2=World[NodeIndex];
                }
                Placements.Add(new(MeshIndex,前の値2,選んだ値2));
            }
        }
        return([..Placements],[..Skinned]);
    }
    /// <summary>仮想ジオメトリを、描画器の GPU の表の形へ写す。</summary>
    internal static StageVirtualGeometryCreateInfo ToStage(VirtualGeometryMesh Mesh){
        var Vertices=new StageVirtualGeometryVertex[Mesh.Vertices.Length];
        for(var Index=0;Index<Vertices.Length;Index++){
            var Vertex=Mesh.Vertices[Index];
            Vertices[Index]=new(){Position=Vertex.Position,Normal=Vertex.Normal,Tangent=Vertex.Tangent,Uv=Vertex.Uv};
        }
        var Clusters=new StageVirtualGeometryCluster[Mesh.Clusters.Length];
        for(var Index=0;Index<Clusters.Length;Index++){
            var Cluster=Mesh.Clusters[Index];
            Clusters[Index]=new(){FirstIndex=checked((uint)Cluster.FirstIndex),IndexCount=checked((uint)Cluster.IndexCount),Group=checked((uint)Cluster.Group),ParentGroup=Cluster.ParentGroup};
        }
        var Groups=new StageVirtualGeometryGroup[Mesh.Groups.Length];
        var TriangleSizes=Mesh.GroupTriangleSizes();
        for(var Index=0;Index<Groups.Length;Index++){
            var Group=Mesh.Groups[Index];
            Groups[Index]=new(){BoundsCentre=Group.BoundsCentre,BoundsRadius=Group.BoundsRadius,Error=Group.Error,TriangleSize=TriangleSizes[Index]};
        }
        RenderTextureResource?法線の画像=null;
        if(Mesh.NormalMap is{}NormalMap){
            法線の画像=RenderArtifactCodec.CreateProceduralTexture(Mesh.NormalMapSize,Mesh.NormalMapSize,NormalMap);
        }
        return new(){Vertices=Vertices,Indices=Mesh.Indices,Clusters=Clusters,Groups=Groups,ObjectNormalMap=法線の画像};
    }
    private static void AppendMaterials(ModelAssetBundle Bundle,List<StageMaterialCreateInfo>Materials,bool Portable,bool PortableTextures){
        if(Portable){
            Dictionary<AssetArtifactReference,RenderTextureResource>?Textures;
            if(PortableTextures){
                Textures=new();
            }else{
                Textures=null;
            }
            RenderMaterialCatalog?TextureCatalog;
            if(PortableTextures){
                TextureCatalog=new();
            }else{
                TextureCatalog=null;
            }
            // Windows の描画器と同じ 4 枚（基本色、法線、metallic と粗さ、発光）を読む。必要な画像だけを読むので、未使用の画像は展開しない。
            foreach(var Reference in Bundle.Model.Materials){
                var Bytes=Bundle.ReadEnvelopeAsync(Reference).AsTask().GetAwaiter().GetResult();
                var Material=RenderArtifactCodec.ReadMaterialDefinition(Bytes.Span);
                Materials.Add(new(){BaseColorFactor=Material.BaseColorFactor,RoughnessFactor=Material.RoughnessFactor,
                    MetallicFactor=Material.MetallicFactor,EmissiveNits=Material.EmissiveNits,
                    EmissiveTextureLuminanceScale=Material.EmissiveTextureLuminanceScale,WorldGrid=Material.WorldGrid,
                    BaseColorTexture=Resolve(Material.BaseColorTexture),NormalTexture=Resolve(Material.NormalTexture),
                    MetallicRoughnessTexture=Resolve(Material.MetallicRoughnessTexture),EmissiveTexture=Resolve(Material.EmissiveTexture)});
            }
            RenderTextureResource?Resolve(AssetArtifactReference Reference){
                if(TextureCatalog is null||Textures is null){return null;}
                if(!Textures.TryGetValue(Reference,out var Resource)){
                    var Texture=Bundle.ReadEnvelopeAsync(ModelReference.From(Reference)).AsTask().GetAwaiter().GetResult();
                    Resource=TextureCatalog.RegisterTexture(Reference.Key,Texture.Span);
                    Textures.Add(Reference,Resource);
                }
                return Resource;
            }
            return;
        }
        var Catalog=new RenderMaterialCatalog();
        foreach(var Entry in Bundle.Manifest.Entries.Where(static Entry=>Entry.Kind==ContentArtifactKind.Texture)){
            var Bytes=Bundle.ReadEnvelopeAsync(ModelReference.From(Entry.Reference)).AsTask().GetAwaiter().GetResult();
            Catalog.RegisterTexture(Entry.Reference.Key,Bytes.Span);
        }
        foreach(var Reference in Bundle.Model.Materials){
            var Bytes=Bundle.ReadEnvelopeAsync(Reference).AsTask().GetAwaiter().GetResult();
            var Material=Catalog.RegisterMaterial(Reference.ToReference().Key,Bytes.Span);
            Materials.Add(new(){BaseColorFactor=Material.BaseColorFactor,RoughnessFactor=Material.RoughnessFactor,MetallicFactor=Material.MetallicFactor,
                EmissiveNits=Material.EmissiveNits,EmissiveTextureLuminanceScale=Material.EmissiveTextureLuminanceScale,BaseColorTexture=Material.BaseColorTexture,
                NormalTexture=Material.NormalTexture,MetallicRoughnessTexture=Material.MetallicRoughnessTexture,EmissiveTexture=Material.EmissiveTexture,WorldGrid=Material.WorldGrid});
        }
    }
}
