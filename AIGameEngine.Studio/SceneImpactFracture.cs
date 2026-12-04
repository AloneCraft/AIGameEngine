using System.Numerics;
using AIGameEngine.Engine.Core.Geometry;
using AIGameEngine.Import.Gltf;
using AIGameEngine.Numerics;

namespace AIGameEngine.Studio;

internal static class SceneImpactFracture {
    internal static void Validate(ImportedScene Scene,CancellationToken Token){
        List<Logical.Vector3> Vertices=[];
        List<int> Indices=[];
        Dictionary<Logical.Vector3,int> ByPosition=[];
        foreach(var Node in Scene.Nodes){
            if(Node.MeshIndex is not {} MeshIndex){continue;}
            if(Node.SkinIndex is not null||Node.WorldTransform.GetDeterminant()<=0){
                throw new InvalidDataException("衝突破壊には、スキンや反転のない静的なメッシュを使用してください。");
            }
            var Mesh=Scene.Meshes[MeshIndex];
            foreach(var Index in Mesh.Indices){
                Token.ThrowIfCancellationRequested();
                var P=Vector3.Transform(Mesh.Positions[(int)Index],Node.WorldTransform);
                if(!LogicalScalar.TryFromSingle(P.X,out var R)||!LogicalScalar.TryFromSingle(P.Y,out var U)||
                    !LogicalScalar.TryFromSingle(P.Z,out var F)){
                    throw new InvalidDataException("メッシュの頂点を論理座標に変換できません。");
                }
                var Position=new Logical.Vector3(R,U,F);
                if(!ByPosition.TryGetValue(Position,out var Mapped)){
                    Mapped=Vertices.Count;
                    ByPosition.Add(Position,Mapped);
                    Vertices.Add(Position);
                }
                Indices.Add(Mapped);
            }
        }
        if(!ClosedTriangleTopology.TryValidate(Vertices.Count,Indices,(A,B,C)=>!Logical.Vector3.Cross(
            Vertices[B]-Vertices[A],Vertices[C]-Vertices[A]).LengthSquared.IsZero,out var Reason)){
            throw new InvalidDataException("衝突破壊には、つながった閉じたメッシュが必要です。 "+Reason);
        }
        var Anchor=Vertices[0];
        var Volume=LogicalScalar.Zero;
        for(var Index=0;Index<Indices.Count;Index+=3){
            Token.ThrowIfCancellationRequested();
            Volume+=Logical.Vector3.Dot(Vertices[Indices[Index]]-Anchor,
                Logical.Vector3.Cross(Vertices[Indices[Index+1]]-Anchor,Vertices[Indices[Index+2]]-Anchor));
        }
        if(Volume<=LogicalScalar.Zero){
            throw new InvalidDataException("メッシュが正の体積を囲むように、面の向きを外側にそろえてください。");
        }
    }
}
