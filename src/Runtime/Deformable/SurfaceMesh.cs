using System.Numerics;
namespace CSharpGameEngine.Runtime.Deformable;
/// <summary>三角形の面を、同じ場所の頂点を 1 つにまとめた点、辺、隣り合う三角形の組に分ける。布の計算が使う。</summary>
internal sealed class SurfaceMesh {
    /// <summary>これより近い頂点は、同じ点にまとめる（m）。</summary>
    private const float Weld=1e-5f;
    /// <summary>元の頂点ごとの点の番号。</summary>
    internal readonly int[]PointOfVertex;
    /// <summary>点ごとの、まとめる元になった頂点の番号（1 つ）。</summary>
    internal readonly int[]VertexOfPoint;
    internal readonly Vector3[]Rest;
    internal readonly int[]Triangles;
    internal readonly int[]Edges;
    /// <summary>辺を挟んで向かい合う点の組。曲げにくさに使う。</summary>
    internal readonly (int A,int B)[]Bends;
    internal SurfaceMesh(IReadOnlyList<Vector3>Positions,IReadOnlyList<int>Indices){
        this.PointOfVertex=new int[Positions.Count];
        Dictionary<(long,long,long),int>Found=[];
        List<int>Firsts=[];
        for(var Vertex=0;Vertex<Positions.Count;Vertex++){
            var Place=Positions[Vertex];
            var Key=((long)MathF.Round(Place.X/Weld),(long)MathF.Round(Place.Y/Weld),(long)MathF.Round(Place.Z/Weld));
            if(!Found.TryGetValue(Key,out var Point)){
                Found[Key]=Point=Firsts.Count;
                Firsts.Add(Vertex);
            }
            this.PointOfVertex[Vertex]=Point;
        }
        this.VertexOfPoint=[.. Firsts];
        this.Rest=[.. Firsts.Select(Vertex=>Positions[Vertex])];
        List<int>Triangles=[];List<int>Edges=[];List<(int,int)>Bends=[];
        Dictionary<(int,int),int>Opposite=[];
        for(var Index=0;Index+2<Indices.Count;Index+=3){
            var A=this.PointOfVertex[Indices[Index]];
            var B=this.PointOfVertex[Indices[Index+1]];
            var C=this.PointOfVertex[Indices[Index+2]];
            if(A==B||B==C||C==A){ continue; }
            Triangles.Add(A);Triangles.Add(B);Triangles.Add(C);
            foreach(var (P,Q,Other) in (ReadOnlySpan<(int,int,int)>)[(A,B,C),(B,C,A),(C,A,B)]){
                var Key=(Math.Min(P,Q),Math.Max(P,Q));
                if(Opposite.TryGetValue(Key,out var Across)){
                    if(Across!=Other){ Bends.Add((Across,Other)); }
                } else {
                    Opposite[Key]=Other;
                    Edges.Add(Key.Item1);Edges.Add(Key.Item2);
                }
            }
        }
        this.Triangles=[.. Triangles];
        this.Edges=[.. Edges];
        this.Bends=[.. Bends];
    }
}
