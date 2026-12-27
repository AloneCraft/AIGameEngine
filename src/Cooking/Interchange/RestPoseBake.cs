using System.Collections.Immutable;
using System.Numerics;
using CSharpGameEngine.Cooking;
namespace CSharpGameEngine.Interchange;
/// <summary>
/// 骨に結び付けた姿勢と、ノードの置き方（見える姿勢）が違うスキンを、見える姿勢で結び直す。
/// 頂点と形の差分を、今見えている形に直し、関節の逆行列をノードの置き方の逆にする。見た目は変わらない。
/// </summary>
internal static class RestPoseBake {
    internal static InterchangeDocument Apply(InterchangeDocument Document,Action<ImportSeverity,string,string>Report){
        var World=new Matrix4x4[Document.Nodes.Length];
        for(var Index=0;Index<World.Length;Index++){
            var Node=Document.Nodes[Index];
            World[Index]=Node.Local.ToMatrix()*(Node.ParentIndex<0?Matrix4x4.Identity:World[Node.ParentIndex]);
        }
        var Palettes=new Matrix4x4[]?[Document.Skins.Length];
        for(var SkinIndex=0;SkinIndex<Document.Skins.Length;SkinIndex++){
            var Skin=Document.Skins[SkinIndex];
            if(Skin.BindShape!=Matrix4x4.Identity){ continue; }
            var Skeleton=Document.Skeletons[Skin.SkeletonIndex];
            var Palette=new Matrix4x4[Skin.JointMap.Length];
            var Differs=false;
            for(var Joint=0;Joint<Palette.Length;Joint++){
                var Rest=World[Skeleton.JointNodes[Skin.JointMap[Joint]]];
                Palette[Joint]=Skin.InverseBindMatrices[Joint]*Rest;
                Differs|=!ModelImportPipeline.IsBound(Palette[Joint],Rest.Translation);
            }
            if(Differs){ Palettes[SkinIndex]=Palette; }
        }
        if(Palettes.All(static Palette=>Palette is null)){ return Document; }
        if(Document.Provenance.License.Restrictions.Contains("ModificationProhibited")){
            Report(ImportSeverity.Error,"IMP705",ModelImportPipeline.ModificationRefused);
            return Document;
        }
        var Inverses=new Matrix4x4[Document.Skins.Length][];
        for(var SkinIndex=0;SkinIndex<Document.Skins.Length;SkinIndex++){
            if(Palettes[SkinIndex] is null){ continue; }
            var Skin=Document.Skins[SkinIndex];
            var Skeleton=Document.Skeletons[Skin.SkeletonIndex];
            Inverses[SkinIndex]=new Matrix4x4[Skin.JointMap.Length];
            for(var Joint=0;Joint<Skin.JointMap.Length;Joint++){
                if(!Matrix4x4.Invert(World[Skeleton.JointNodes[Skin.JointMap[Joint]]],out Inverses[SkinIndex][Joint])){
                    Report(ImportSeverity.Error,"IMP105",$"Skin '{Skin.Name}' joint {Joint} has a transform that cannot be inverted.");
                    return Document;
                }
            }
            Report(ImportSeverity.Warning,"IMP107",$"Skin '{Skin.Name}' was bound in a different pose than its nodes; its meshes are rebound in the node pose.");
        }
        var Meshes=Document.Meshes.ToBuilder();
        var Nodes=Document.Nodes.ToArray();
        var Baked=new Dictionary<(int Mesh,int Skin),int>();
        var Replaced=new HashSet<int>();
        for(var Index=0;Index<Nodes.Length;Index++){
            var Node=Nodes[Index];
            if(Node.MeshIndex<0||Node.SkinIndex<0||Palettes[Node.SkinIndex] is not{ }Palette){ continue; }
            var Key=(Node.MeshIndex,Node.SkinIndex);
            if(!Baked.TryGetValue(Key,out var MeshIndex)){
                var Source=Document.Meshes[Node.MeshIndex];
                var Updated=Bake(Source,Palette);
                // 同じ形を、別のスキンや、骨を使わないノードも使っていれば、写しを作る。
                var Alone=!Replaced.Contains(Node.MeshIndex)&&Document.Nodes.All(Other=>Other.MeshIndex!=Node.MeshIndex||Other.SkinIndex==Node.SkinIndex);
                if(Alone){ MeshIndex=Node.MeshIndex;Meshes[MeshIndex]=Updated;Replaced.Add(MeshIndex); }
                else { MeshIndex=Meshes.Count;Meshes.Add(Updated with { Name=Source.Name+".bind"+Node.SkinIndex }); }
                Baked.Add(Key,MeshIndex);
            }
            Nodes[Index]=Node with { MeshIndex=MeshIndex };
        }
        return Document with {
            Nodes=[..Nodes],Meshes=Meshes.ToImmutable(),
            Skins=[..Document.Skins.Select((Skin,Index)=>Inverses[Index] is{ }Inverse?Skin with { InverseBindMatrices=[..Inverse] }:Skin)]
        };
    }
    private static InterchangeMesh Bake(InterchangeMesh Mesh,Matrix4x4[]Palette){
        var Vertices=Mesh.Vertices;
        var Influences=Vertices.Influences!;
        var Blended=new Matrix4x4[Vertices.Count];
        for(var Vertex=0;Vertex<Blended.Length;Vertex++){
            var Sum=default(Matrix4x4);
            for(var Slot=0;Slot<Influences.PerVertex;Slot++){
                var From=Vertex*Influences.PerVertex+Slot;
                var Weight=Influences.Weights[From];
                if(Weight>0f){ Sum+=Palette[Influences.Joints[From]]*Weight; }
            }
            Sum.M44=1f;
            Blended[Vertex]=Sum;
        }
        static Vector3 Turn(Vector3 Value,in Matrix4x4 Matrix){
            var Turned=Vector3.TransformNormal(Value,Matrix);
            var Length=Turned.Length();
            return Length>1e-12f?Turned/Length:Value;
        }
        var Positions=Vertices.Positions.Select((Value,Vertex)=>Vector3.Transform(Value,Blended[Vertex])).ToImmutableArray();
        var Normals=Vertices.Normals.Select((Value,Vertex)=>Turn(Value,Blended[Vertex])).ToImmutableArray();
        var Tangents=Vertices.Tangents.Select((Value,Vertex)=>new Vector4(Turn(new(Value.X,Value.Y,Value.Z),Blended[Vertex]),Value.W)).ToImmutableArray();
        ImmutableArray<Vector3>Move(ImmutableArray<Vector3>Deltas,ImmutableArray<int>Sparse)=>
            [..Deltas.Select((Value,Index)=>Vector3.TransformNormal(Value,Blended[Sparse.Length==0?Index:Sparse[Index]]))];
        return Mesh with {
            Vertices=Vertices with { Positions=Positions,Normals=Normals,Tangents=Tangents },
            MorphTargets=[..Mesh.MorphTargets.Select(Morph=>Morph with {
                PositionDeltas=Move(Morph.PositionDeltas,Morph.SparseVertices),NormalDeltas=Move(Morph.NormalDeltas,Morph.SparseVertices),TangentDeltas=Move(Morph.TangentDeltas,Morph.SparseVertices),
                InBetweens=[..Morph.InBetweens.Select(Between=>Between with { PositionDeltas=Move(Between.PositionDeltas,Morph.SparseVertices),NormalDeltas=Move(Between.NormalDeltas,Morph.SparseVertices),TangentDeltas=Move(Between.TangentDeltas,Morph.SparseVertices) })]
            })],
            Bounds=Positions.Length==0?default:new(Positions.Aggregate(Vector3.Min),Positions.Aggregate(Vector3.Max))
        };
    }
}
