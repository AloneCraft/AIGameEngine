using System.Collections.Immutable;
using System.Numerics;
namespace AIGameEngine.Engine.Content.Models;
public readonly record struct ModelTriangleGeometry(ImmutableArray<Vector3>Positions,ImmutableArray<int>Indices);
public static class ModelGeometry{
    public static ModelTriangleGeometry FlattenStatic(ModelAssetBundle Bundle){
        var World=new Matrix4x4[Bundle.Model.Nodes.Length];
        var Positions=ImmutableArray.CreateBuilder<Vector3>();var Indices=ImmutableArray.CreateBuilder<int>();
        for(var NodeIndex=0;NodeIndex<World.Length;NodeIndex++){
            var Node=Bundle.Model.Nodes[NodeIndex];
            Matrix4x4 前の値=Node.Local.ToMatrix();
            Matrix4x4 選んだ値;
            if(Node.ParentIndex<0){
                選んだ値=Matrix4x4.Identity;
            }else{
                選んだ値=World[Node.ParentIndex];
            }
            World[NodeIndex]=前の値*選んだ値;
            if(Node.MeshIndex<0){continue;}
            var Mesh=Bundle.Meshes[Node.MeshIndex];var Offset=Positions.Count;
            foreach(var Position in Mesh.Positions){Positions.Add(Vector3.Transform(Position,World[NodeIndex]));}
            foreach(var Index in Mesh.Indices){Indices.Add(checked(Offset+(int)Index));}
        }
        return new(Positions.ToImmutable(),Indices.ToImmutable());
    }
}
