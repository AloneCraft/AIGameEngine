using System.Collections.Immutable;
using System.Numerics;
using AIGameEngine.Engine.Content.Models;
using AIGameEngine.Contracts;
using A=Assimp;
namespace AIGameEngine.Import.Fbx;
public sealed record CompositeMaterial(string Name,Vector4 BaseColor,Vector3 Emissive,string?ColorImage,string?NormalImage,string?EmissionImage);
public sealed record CompositeImage(string Name,byte[]Encoded,int Width,int Height,byte[]Rgba);
public sealed record FbxCompositeData(ImmutableArray<ModelNodeData>Nodes,ImmutableArray<ModelMeshData>Meshes,
    ImmutableArray<CompositeMaterial>Materials,ModelSkeletonData?Skeleton,ImmutableArray<ModelSkinData>Skins,
    ImmutableArray<ModelAnimationClipData>Clips,ImmutableArray<CompositeImage>EmbeddedImages);
/// <summary>複合FBXアダプター。アニメーション専用ファイルを含め、返す値はすべてエンジンに属する。</summary>
public static class FbxCompositeImporter{
    public static FbxCompositeData Import(string Path,ModelImportSettings Settings){
        if(!System.IO.Path.GetExtension(Path).Equals(".fbx",StringComparison.OrdinalIgnoreCase)){throw new ArgumentException("Expected FBX.");}
        return ConvertScene(FbxImporter.ReadCompositeScene(Path),Settings);
    }
    [ExternalNumericAdapter]
    internal static FbxCompositeData ConvertScene(A.Scene Scene,ModelImportSettings Settings){
        if(Scene.RootNode is null){throw new InvalidDataException("MODEL_ROOT: FBX has no root node.");}
        _=ModelImportSettings.FromOptions(Settings.ToOptions());
        var SourceNodes=new List<A.Node>();var Parents=new List<int>();var Names=new List<string>();var Used=new HashSet<string>(StringComparer.Ordinal);
        void Visit(A.Node Node,int Parent){
            if(SourceNodes.Count>=65535){throw new InvalidDataException("MODEL_LIMIT: maximum 65535 nodes.");}
            var Index=SourceNodes.Count;SourceNodes.Add(Node);Parents.Add(Parent);
            string Base;
            if(string.IsNullOrWhiteSpace(Node.Name)){
                Base="@node:"+Index;
            }else{
                Base=Node.Name.Normalize();
            }var Name=Base;var N=2;while(!Used.Add(Name)){Name=Base+"~"+N++;}Names.Add(Name);
            foreach(var Child in Node.Children){Visit(Child,Index);}
        }
        Visit(Scene.RootNode,-1);
        int NodeIndex(string Name){
            var Found=SourceNodes.Select((Node,Index)=>(Node,Index)).Where(P=>P.Node.Name==Name).ToArray();
            if(Found.Length!=1){throw new InvalidDataException("MODEL_TARGET: missing or ambiguous bone/animation node "+Name);}return Found[0].Index;
        }
        var Unit=1f;
        if(Scene.RootNode.Metadata is not null&&Scene.RootNode.Metadata.TryGetValue("UnitScaleFactor",out var Entry)){Unit=System.Convert.ToSingle(Entry.Data,System.Globalization.CultureInfo.InvariantCulture)*0.01f;}
        if(!float.IsFinite(Unit)||Unit<=0f){throw new InvalidDataException("MODEL_UNIT: invalid FBX unit scale.");}
        Vector3 Position(A.Vector3D Value)=>FbxAxisConversion.ConvertVector(new(Value.X,Value.Y,Value.Z))*Unit;
        Vector3 Direction(A.Vector3D Value)=>FbxAxisConversion.ConvertVector(new(Value.X,Value.Y,Value.Z));
        Quaternion Rotation(A.Quaternion Value)=>Quaternion.Normalize(new(-Value.X,-Value.Y,Value.Z,Value.W));
        Matrix4x4 Matrix(A.Matrix4x4 Value){
            var M=new Matrix4x4(Value.A1,Value.B1,Value.C1,Value.D1,Value.A2,Value.B2,Value.C2,Value.D2,Value.A3,Value.B3,Value.C3,Value.D3,Value.A4,Value.B4,Value.C4,Value.D4);
            var Mirror=Matrix4x4.CreateScale(1f,1f,-1f);M=Mirror*M*Mirror;M.Translation*=Unit;return M;
        }
        ModelLocalTransform Local(A.Node Node){
            if(!Matrix4x4.Decompose(Matrix(Node.Transform),out var Scale,out var Q,out var T)){throw new InvalidDataException("MODEL_TRANSFORM: FBX contains shear that requires baking.");}
            return new(T,Quaternion.Normalize(Q),Scale);
        }
        var HasRig=Settings.Skeleton&&(Scene.Meshes.Any(M=>M.HasBones)||Scene.HasAnimations);
        ModelSkeletonData?Skeleton;
        if(HasRig){
            Skeleton=new ModelSkeletonData(Names[0],[..Names],[..Parents],[..SourceNodes.Select(Local)],
            [..SourceNodes.Select(Node=>{int 選んだ値;
            if(Scene.Meshes.Any(M=>M.Bones.Any(B=>B.Name==Node.Name))){
                選んだ値=1;
            }else{
                選んだ値=0;
            }
            return(byte)選んだ値;})],Matrix4x4.Identity);
        }else{
            Skeleton=null;
        }
        var Meshes=new List<ModelMeshData>();var MeshNames=new HashSet<string>(StringComparer.Ordinal);var Skins=new List<ModelSkinData>();
        var SkinByMesh=new Dictionary<int,int>();
        if(Settings.Meshes){
            foreach(var Mesh in Scene.Meshes){
                string Base;
                if(string.IsNullOrWhiteSpace(Mesh.Name)){
                    Base="mesh["+Meshes.Count+"]";
                }else{
                    Base=Mesh.Name.Normalize();
                }var Name=Base;var Suffix=2;while(!MeshNames.Add(Name)){Name=Base+"~"+Suffix++;}
                if(Mesh.VertexCount==0||Mesh.VertexCount>4194240){throw new InvalidDataException("MODEL_MESH: invalid vertex count.");}
                var Positions=Mesh.Vertices.Select(Position).ToImmutableArray();ImmutableArray<Vector3>Normals;
                if(Mesh.HasNormals){
                    Normals=Mesh.Normals.Select(Direction).ToImmutableArray();
                }else{
                    Normals=Enumerable.Repeat(Vector3.UnitY,Mesh.VertexCount).ToImmutableArray();
                }
                var Tangents=Enumerable.Range(0,Mesh.VertexCount).Select(I=>{
                    var N=Normals[I];Vector3 T;
                    if(Mesh.HasTangentBasis){
                        T=Direction(Mesh.Tangents[I]);
                    }else{
                        Vector3 選んだ値2;
                        if(MathF.Abs(N.Y)<.99f){
                            選んだ値2=Vector3.UnitY;
                        }else{
                            選んだ値2=Vector3.UnitX;
                        }
                        T=Vector3.Normalize(Vector3.Cross(選んだ値2,N));
                    }
                    float Sign;
                    if(Mesh.HasTangentBasis&&Vector3.Dot(Vector3.Cross(N,T),Direction(Mesh.BiTangents[I]))>0f){
                        Sign=-1f;
                    }else{
                        Sign=1f;
                    }
                    return new Vector4(T,Sign);
                }).ToImmutableArray();
                var Indices=Mesh.Faces.SelectMany(F=>{IEnumerable<uint>選んだ値2;
                if(F.IndexCount==3){
                    選んだ値2=new[]{(uint)F.Indices[0],(uint)F.Indices[2],(uint)F.Indices[1]};
                }else{
                    throw new InvalidDataException("MODEL_TRIANGLES: triangulation failed.");
                }
                return 選んだ値2;}).ToImmutableArray();
                ModelSkinInfluences?Influences=null;
                if(HasRig&&Mesh.HasBones){
                    var VertexWeights=Enumerable.Range(0,Mesh.VertexCount).Select(_=>new List<(ushort Joint,float Weight)>()).ToArray();
                    foreach(var Bone in Mesh.Bones){var Joint=checked((ushort)NodeIndex(Bone.Name));foreach(var Weight in Bone.VertexWeights){VertexWeights[Weight.VertexID].Add((Joint,Weight.Weight));}}
                    var Joints=new ushort[Mesh.VertexCount*8];var Weights=new float[Joints.Length];
                    for(var V=0;V<Mesh.VertexCount;V++){
                        var Strong=VertexWeights[V].OrderByDescending(W=>W.Weight).ThenBy(W=>W.Joint).Take(8).ToArray();var Sum=Strong.Sum(W=>W.Weight);
                        if(Sum<=0f){Weights[V*8]=1f;continue;}
                        for(var I=0;I<Strong.Length;I++){Joints[V*8+I]=Strong[I].Joint;Weights[V*8+I]=Strong[I].Weight/Sum;}
                    }
                    Influences=new([..Joints],[..Weights]);
                    var Bind=Enumerable.Repeat(Matrix4x4.Identity,SourceNodes.Count).ToArray();foreach(var Bone in Mesh.Bones){Bind[NodeIndex(Bone.Name)]=Matrix(Bone.OffsetMatrix);}
                    SkinByMesh[Meshes.Count]=Skins.Count;Skins.Add(new(Name,0,[..Enumerable.Range(0,SourceNodes.Count)],[..Bind],Matrix4x4.Identity));
                }
                int Material;
                if(Settings.Materials&&Mesh.MaterialIndex>=0&&Mesh.MaterialIndex<Scene.MaterialCount){
                    Material=Mesh.MaterialIndex;
                }else{
                    Material=-1;
                }
                ImmutableArray<ImmutableArray<Vector2>>選んだ値;
                if(Mesh.HasTextureCoords(0)){
                    選んだ値=[[..Mesh.TextureCoordinateChannels[0].Select(U=>new Vector2(U.X,1f-U.Y))]];
                }else{
                    選んだ値=[];
                }
                int 選んだ値2;
                if(Material<0){
                    選んだ値2=-1;
                }else{
                    選んだ値2=0;
                }
                ImmutableArray<int>既定の素材=[];
                if(Material>=0){
                    既定の素材=[Material];
                }
                Meshes.Add(new(Name,Positions,Normals,Tangents,選んだ値,[],Indices,
                    [new(0,Indices.Length,選んだ値2)],既定の素材,Influences,[],[],new(Positions.Aggregate(Vector3.Min),Positions.Aggregate(Vector3.Max))));
            }
        }
        var Nodes=new List<ModelNodeData>();var NewIndex=new int[SourceNodes.Count];
        for(var I=0;I<SourceNodes.Count;I++){
            var Node=SourceNodes[I];NewIndex[I]=Nodes.Count;
            int Mesh;
            if(Settings.Meshes&&Node.MeshCount>0){
                Mesh=Node.MeshIndices[0];
            }else{
                Mesh=-1;
            }
            ImmutableArray<int>Slots(int M){
                if(M<0||!Settings.Materials||Scene.Meshes[M].MaterialIndex<0||Scene.Meshes[M].MaterialIndex>=Scene.MaterialCount){
                    return[];
                }else{
                    return[Scene.Meshes[M].MaterialIndex];
                }
            }
            string 前の値=Names[I];
            int 選んだ値;
            if(Parents[I]<0){
                選んだ値=-1;
            }else{
                選んだ値=NewIndex[Parents[I]];
            }
            ModelLocalTransform 前の値2=Local(Node);
            ImmutableArray<int>前の値3=Slots(Mesh);
            int 選んだ値3;
            if(SkinByMesh.TryGetValue(Mesh,out var Skin)){
                選んだ値3=Skin;
            }else{
                選んだ値3=-1;
            }
            Nodes.Add(new(前の値,選んだ値,前の値2,Mesh,前の値3,選んだ値3,0));
            if(Settings.Meshes){
                foreach(var Extra in Node.MeshIndices.Skip(1)){
                    if(!SkinByMesh.TryGetValue(Extra,out var ExtraSkin)){
                        ExtraSkin=-1;
                    }
                    Nodes.Add(new(Names[I]+"/@mesh:"+Extra,NewIndex[I],new(Vector3.Zero,Quaternion.Identity,Vector3.One),Extra,Slots(Extra),ExtraSkin,0));
                }
            }
        }
        var Clips=new List<ModelAnimationClipData>();var ClipNames=new HashSet<string>(StringComparer.Ordinal);
        if(Settings.Animations){
            foreach(var Animation in Scene.Animations){
                double Rate;
                if(Animation.TicksPerSecond>0){
                    Rate=Animation.TicksPerSecond;
                }else{
                    Rate=25d;
                }
                string Base;
                if(string.IsNullOrWhiteSpace(Animation.Name)){
                    Base="take["+Clips.Count+"]";
                }else{
                    Base=Animation.Name.Normalize();
                }var Name=Base;var Suffix=2;while(!ClipNames.Add(Name)){Name=Base+"~"+Suffix++;}
                var Tracks=Animation.NodeAnimationChannels.Select(Channel=>{
                    var Target=NodeIndex(Channel.NodeName);
                    ModelKeys<Vector3>?VectorKeys(IEnumerable<A.VectorKey>Values,bool Translate){
                        var Keys=Values.GroupBy(K=>(float)(K.Time/Rate)).Select(G=>G.Last()).OrderBy(K=>K.Time).ToArray();
                        if(Keys.Length==0){
                            return null;
                        }else{
                            return new([..Keys.Select(K=>(float)(K.Time/Rate))],[..Keys.Select(K=>{Vector3 選んだ値4;
                            if(Translate){
                                選んだ値4=Position(K.Value);
                            }else{
                                選んだ値4=new Vector3(K.Value.X,K.Value.Y,K.Value.Z);
                            }
                            return 選んだ値4;})],ModelInterpolation.Linear,[],[]);
                        }
                    }
                    var RotationKeys=Channel.RotationKeys.GroupBy(K=>(float)(K.Time/Rate)).Select(G=>G.Last()).OrderBy(K=>K.Time).ToArray();
                    string 前の値2=Names[Target];
                    int 前の値3=NewIndex[Target];
                    ModelKeys<Vector3>?前の値4=VectorKeys(Channel.PositionKeys,true);
                    ModelKeys<Quaternion>?選んだ値3;
                    if(RotationKeys.Length==0){
                        選んだ値3=null;
                    }else{
                        選んだ値3=new([..RotationKeys.Select(K=>(float)(K.Time/Rate))],[..RotationKeys.Select(K=>Rotation(K.Value))],ModelInterpolation.Linear,[],[]);
                    }
                    return new ModelTransformTrack(前の値2,前の値3,前の値4,選んだ値3,VectorKeys(Channel.ScalingKeys,false));
                }).ToImmutableArray();
                var End=MathF.Max((float)(Animation.DurationInTicks/Rate),Tracks.SelectMany(T=>(T.Translation?.Times??[]).Concat(T.Rotation?.Times??[]).Concat(T.Scale?.Times??[])).DefaultIfEmpty(0f).Max());
                Clips.Add(new(Name,0f,End,(float)Rate,0,Tracks,[],[],[],null));
            }
        }
        if(Settings.Animations){
            var Takes=Clips.ToArray();
            foreach(var Range in Settings.Clips){
                var Take=Takes.SingleOrDefault(T=>T.Name==Range.Take)??throw new InvalidDataException("MODEL_CLIP_RANGE: unknown take "+Range.Take);
                if(Clips.Any(C=>C.Name==Range.Name.Normalize())){throw new InvalidDataException("MODEL_CLIP_RANGE: duplicate clip name.");}
                Clips.Add(ModelClipSplitter.Split(Take,Range));
            }
        }
        ImmutableArray<CompositeMaterial>Materials;
        if(Settings.Materials){
            Materials=Scene.Materials.Select((M,I)=>{
            A.Color4D Color;
            if(M.HasColorDiffuse){
                Color=M.ColorDiffuse;
            }else{
                Color=new A.Color4D(1f,1f,1f,1f);
            }A.Color4D Emission;
            if(M.HasColorEmissive){
                Emission=M.ColorEmissive;
            }else{
                Emission=new A.Color4D(0f,0f,0f,1f);
            }
            string 選んだ値4;
            if(string.IsNullOrWhiteSpace(M.Name)){
                選んだ値4="material["+I+"]";
            }else{
                選んだ値4=M.Name.Normalize();
            }
            string?色の画像=null;
            if(M.HasTextureDiffuse){
                色の画像=M.TextureDiffuse.FilePath;
            }
            string?法線の画像=null;
            if(M.HasTextureNormal){
                法線の画像=M.TextureNormal.FilePath;
            }
            string?発光の画像=null;
            if(M.HasTextureEmissive){
                発光の画像=M.TextureEmissive.FilePath;
            }
            return new CompositeMaterial(選んだ値4,new(Color.R,Color.G,Color.B,Color.A),new(Emission.R,Emission.G,Emission.B),色の画像,法線の画像,発光の画像);
        }).ToImmutableArray();
        }else{
            Materials=[];
        }
        var Images=Scene.Textures.Select((T,I)=>{string 前の値="*"+I;
        byte[]選んだ値5;
        if(T.HasCompressedData){
            選んだ値5=T.CompressedData;
        }else{
            選んだ値5=[];
        }
        byte[]選んだ値;
        if(T.HasCompressedData){
            選んだ値=[];
        }else{
            選んだ値=T.NonCompressedData.SelectMany(P=>new[]{P.R,P.G,P.B,P.A}).ToArray();
        }
        return new CompositeImage(前の値,選んだ値5,T.Width,T.Height,
            選んだ値);}).ToImmutableArray();
        return new([..Nodes],[..Meshes],Materials,Skeleton,[..Skins],[..Clips],Images);
    }
}
