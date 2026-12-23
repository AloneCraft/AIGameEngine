using System.Numerics;
using CSharpGameEngine.Rendering;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>縦横に点を並べた 1 枚の面。布と水面が使う。点の場所を毎フレーム渡し、法線はとなりの点から求める。</summary>
internal sealed class DynamicSheet {
    internal readonly int Columns;
    internal readonly int Rows;
    internal readonly StageDynamicVertex[]Vertices;
    /// <summary>最初に渡す形。</summary>
    internal StageMeshCreateInfo Mesh { get; }
    /// <param name="Columns">横の点の数。</param>
    /// <param name="Rows">縦の点の数。</param>
    internal DynamicSheet(int Columns,int Rows,ReadOnlySpan<Vector3>Points){
        this.Columns=Columns;
        this.Rows=Rows;
        this.Vertices=new StageDynamicVertex[Columns*Rows];
        var Indices=new uint[(Columns-1)*(Rows-1)*6];
        var Next=0;
        for(var Row=0;Row<Rows-1;Row++){
            for(var Column=0;Column<Columns-1;Column++){
                var A=(uint)(Row*Columns+Column);
                foreach(var Index in (ReadOnlySpan<uint>)[A,A+1,A+(uint)Columns,A+1,A+(uint)Columns+1,A+(uint)Columns]){ Indices[Next++]=Index; }
            }
        }
        this.Write(Points);
        this.Mesh=new(){
            Positions=Points.ToArray(),Normals=[.. this.Vertices.Select(static Vertex=>Vertex.Normal)],Tangents=[.. this.Vertices.Select(static Vertex=>Vertex.Tangent)],Uvs=[.. this.Vertices.Select(static Vertex=>Vertex.Uv)],Indices=Indices,
        };
    }
    internal void Write(ReadOnlySpan<Vector3>Points){
        for(var Row=0;Row<this.Rows;Row++){
            for(var Column=0;Column<this.Columns;Column++){
                var Index=Row*this.Columns+Column;
                var Across=Points[Row*this.Columns+Math.Min(Column+1,this.Columns-1)]-Points[Row*this.Columns+Math.Max(Column-1,0)];
                var Along=Points[Math.Min(Row+1,this.Rows-1)*this.Columns+Column]-Points[Math.Max(Row-1,0)*this.Columns+Column];
                var Normal=Vector3.Cross(Along,Across);
                Normal=Normal.LengthSquared()>1e-16f?Vector3.Normalize(Normal):Vector3.UnitY;
                var Tangent=Across.LengthSquared()>1e-16f?Vector3.Normalize(Across):Vector3.UnitX;
                this.Vertices[Index]=new(Points[Index],Normal,new(Tangent,1f),new(Column/(float)(this.Columns-1),Row/(float)(this.Rows-1)));
            }
        }
    }
}
