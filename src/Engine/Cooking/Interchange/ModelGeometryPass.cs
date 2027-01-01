using System.Collections.Immutable;
using System.Numerics;
using AIGameEngine.Cooking;
using AIGameEngine.Rendering;
namespace AIGameEngine.Interchange;
internal static class ModelGeometryPass{
    internal static InterchangeMesh Complete(InterchangeMesh Mesh,Action<ImportSeverity,string,string>Report){
        var V=Mesh.Vertices;
        if(V.Normals.IsEmpty){
            var Map=Mesh.Indices.Select(I=>(int)I).ToArray();
            ImmutableArray<T>Remap<T>(ImmutableArray<T>Values)=>Values.IsEmpty?[]:[..Map.Select(I=>Values[I])];
            var Positions=Remap(V.Positions);
            var Normals=new Vector3[Map.Length];
            for(var Index=0;Index<Map.Length;Index+=3){
                var N=Vector3.Cross(Positions[Index+1]-Positions[Index],Positions[Index+2]-Positions[Index]);
                N=N.LengthSquared()>1e-12f?Vector3.Normalize(N):Vector3.UnitY;
                Normals[Index]=N;Normals[Index+1]=N;Normals[Index+2]=N;
            }
            InterchangeInfluences?Influences=null;
            if(V.Influences is{}I){
                Influences=new(I.PerVertex,[..Map.SelectMany(Vertex=>I.Joints.Skip(Vertex*I.PerVertex).Take(I.PerVertex))],[..Map.SelectMany(Vertex=>I.Weights.Skip(Vertex*I.PerVertex).Take(I.PerVertex))]);
            }
            Mesh=Mesh with{
                Vertices=V with{Count=Map.Length,Positions=Positions,Normals=[..Normals],Tangents=Remap(V.Tangents),TexCoords=[..V.TexCoords.Select(Remap)],Colors=[..V.Colors.Select(Remap)],Influences=Influences,
                    Custom=[..V.Custom.Select(C=>C with{Values=[..Map.SelectMany(Vertex=>C.Values.Skip(Vertex*C.Components).Take(C.Components))]})]},
                Indices=[..Enumerable.Range(0,Map.Length).Select(I=>(uint)I)],
                MorphTargets=[..Mesh.MorphTargets.Select(M=>{
                    var Sparse=M.SparseVertices.Select((Vertex,Index)=>(Vertex,Index)).ToDictionary(P=>P.Vertex,P=>P.Index);
                    ImmutableArray<Vector3>Deltas(ImmutableArray<Vector3>Values)=>Values.IsEmpty?[]:[..Map.Select(Vertex=>M.SparseVertices.IsEmpty?Values[Vertex]:Sparse.TryGetValue(Vertex,out var Index)?Values[Index]:Vector3.Zero)];
                    return M with{SparseVertices=[],PositionDeltas=Deltas(M.PositionDeltas),NormalDeltas=Deltas(M.NormalDeltas),TangentDeltas=Deltas(M.TangentDeltas),
                        InBetweens=[..M.InBetweens.Select(B=>B with{PositionDeltas=Deltas(B.PositionDeltas),NormalDeltas=Deltas(B.NormalDeltas),TangentDeltas=Deltas(B.TangentDeltas)})]};
                })]
            };
            V=Mesh.Vertices;
            Report(ImportSeverity.Warning,"IMP110",$"'{Mesh.Name}': generated flat normals and expanded vertex streams.");
        }
        if(V.TexCoords.IsEmpty){V=V with{TexCoords=[new Vector2[V.Count].ToImmutableArray()]};}
        if(V.Tangents.IsEmpty){
            // 座標はすでにエンジンの軸と、上が 0 の絵の座標に直してある。
            V=V with{Tangents=[..StageMeshGeometry.TangentsFor(V.Positions,V.Normals,V.TexCoords[0],Mesh.Indices)]};
            Report(ImportSeverity.Info,"IMP110",$"'{Mesh.Name}': generated tangents from texture coordinates.");
        }
        return Mesh with{Vertices=V};
    }
}
