using System.Numerics;
using CSharpGameEngine.Rendering;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>同じ長さの細い帯をたくさん描くための、頂点の並び。髪・リボン・軌跡が使う。帯は点の列で渡し、見る人の方へ面を向ける。</summary>
internal sealed class DynamicStrips {
    private readonly int Points;
    internal readonly StageDynamicVertex[]Vertices;
    internal DynamicStrips(int Strips,int Points){
        this.Points=Points;
        this.Vertices=new StageDynamicVertex[checked(Strips*Points*2)];
        var Indices=new uint[checked(Strips*(Points-1)*6)];
        var Next=0;
        for(var Strip=0;Strip<Strips;Strip++){
            for(var Point=0;Point<Points-1;Point++){
                var A=(uint)((Strip*Points+Point)*2);
                foreach(var Offset in (ReadOnlySpan<uint>)[0,1,2,1,3,2]){ Indices[Next++]=A+Offset; }
            }
        }
        this.Mesh=new(){
            Positions=new Vector3[this.Vertices.Length],Normals=[.. Enumerable.Repeat(Vector3.UnitY,this.Vertices.Length)],Tangents=[.. Enumerable.Repeat(new Vector4(1f,0f,0f,1f),this.Vertices.Length)],
            Uvs=new Vector2[this.Vertices.Length],Indices=Indices,
        };
    }
    /// <summary>最初に渡す形。頂点は 1 点に縮んでいる。</summary>
    internal StageMeshCreateInfo Mesh { get; }
    /// <param name="Eye">見る人の場所（この形の座標）。</param>
    /// <param name="Round">true なら、帯ではなく細い筒のように光を受ける法線にする。</param>
    internal void Write(int Strip,ReadOnlySpan<Vector3>Line,float StartWidth,float EndWidth,Vector3 Eye,bool Round){
        for(var Point=0;Point<this.Points;Point++){
            var Along=Line[Math.Min(Point+1,this.Points-1)]-Line[Math.Max(Point-1,0)];
            var View=Eye-Line[Point];
            var Side=Vector3.Cross(Along,View);
            var Length=Side.Length();
            Side=Length>1e-9f?Side/Length:Vector3.UnitX;
            var Direction=Along.LengthSquared()>1e-12f?Vector3.Normalize(Along):Vector3.UnitY;
            var Facing=Vector3.Cross(Side,Direction);
            var Fraction=Point/(float)(this.Points-1);
            var Half=(StartWidth+(EndWidth-StartWidth)*Fraction)*0.5f;
            var Spread=Round?0.7f:0f;
            var Tangent=new Vector4(Direction,1f);
            var Vertex=(Strip*this.Points+Point)*2;
            this.Vertices[Vertex]=new(Line[Point]-Side*Half,Vector3.Normalize(Facing-Side*Spread),Tangent,new(0f,Fraction));
            this.Vertices[Vertex+1]=new(Line[Point]+Side*Half,Vector3.Normalize(Facing+Side*Spread),Tangent,new(1f,Fraction));
        }
    }
}
