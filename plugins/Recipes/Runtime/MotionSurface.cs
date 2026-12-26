using System.Numerics;
using CSharpGameEngine.Rendering;

namespace CSharpGameEngine.Recipes;

/// <summary>動く点から、描く頂点を作る。向きは保存せず、三角形から求め直す。</summary>
internal sealed class MotionSurface {
    /// <summary>始めの形で、これより向きの近い点どうしは、同じ場所なら 1 つの丸い面とみなす。余弦で比べる。</summary>
    private const float SmoothCosine=0.8f;
    private readonly MotionClip Clip;
    private readonly Vector3[]Points;
    /// <summary>点ごとの、向きを足し合わせる先。</summary>
    private readonly int[]Shared;
    private readonly Vector3[]Normals;
    private readonly Vector3[]Tangents;
    internal StageDynamicVertex[]Vertices { get; }

    internal MotionSurface(MotionClip Clip){
        this.Clip=Clip;
        this.Points=new Vector3[Clip.PointCount];
        this.Normals=new Vector3[Clip.PointCount];
        this.Tangents=new Vector3[Clip.PointCount];
        this.Vertices=new StageDynamicVertex[Clip.PointCount];
        this.Shared=[..Enumerable.Range(0,Clip.PointCount)];
        this.Move(0f);
        this.Join();
        this.Move(0f);
    }
    /// <summary>貼り絵の継ぎ目で分かれている点を、同じ丸い面としてつなぐ。角は、向きが違うので残る。</summary>
    private void Join(){
        Dictionary<Vector3,List<int>>Places=[];
        for(var Point=0;Point<this.Points.Length;Point++){
            if(!Places.TryGetValue(this.Points[Point],out var Firsts)){
                Firsts=[];
                Places.Add(this.Points[Point],Firsts);
            }
            var Found=Firsts.FindIndex(First=>Vector3.Dot(this.Vertices[First].Normal,this.Vertices[Point].Normal)>SmoothCosine);
            if(Found<0){
                Firsts.Add(Point);
            }else{
                this.Shared[Point]=Firsts[Found];
            }
        }
    }
    internal void Move(float Seconds){
        this.Clip.Sample(Seconds,this.Points);
        Array.Clear(this.Normals);
        Array.Clear(this.Tangents);
        var Indices=this.Clip.Indices;
        var Uvs=this.Clip.Uvs;
        for(var Index=0;Index+2<Indices.Length;Index+=3){
            var (A,B,C)=((int)Indices[Index],(int)Indices[Index+1],(int)Indices[Index+2]);
            var (First,Second)=(this.Points[B]-this.Points[A],this.Points[C]-this.Points[A]);
            // 三角形の角は、表から見て逆に回る順に並ぶ。長さは広さに比例するので、広い三角形ほど強く効く。
            var Normal=Vector3.Cross(Second,First);
            var (UvFirst,UvSecond)=(Uvs[B]-Uvs[A],Uvs[C]-Uvs[A]);
            var Tangent=(First*UvSecond.Y-Second*UvFirst.Y)*MathF.Sign(UvFirst.X*UvSecond.Y-UvSecond.X*UvFirst.Y);
            foreach(var Corner in (ReadOnlySpan<int>)[A,B,C]){
                this.Normals[this.Shared[Corner]]+=Normal;
                this.Tangents[Corner]+=Tangent;
            }
        }
        for(var Point=0;Point<this.Points.Length;Point++){
            var Normal=Unit(this.Normals[this.Shared[Point]],Vector3.UnitY);
            var Other=Vector3.UnitX;
            if(MathF.Abs(Normal.X)>0.9f){ Other=Vector3.UnitZ; }
            var Along=this.Tangents[Point];
            var Tangent=Unit(Along-Normal*Vector3.Dot(Along,Normal),Vector3.Normalize(Vector3.Cross(Normal,Other)));
            this.Vertices[Point]=new(this.Points[Point],Normal,new(Tangent,1f),Uvs[Point]);
        }
    }
    private static Vector3 Unit(Vector3 Value,Vector3 Otherwise){
        var Length=Value.Length();
        if(!(Length>1e-20f)){ return Otherwise; }
        return Value/Length;
    }
    /// <summary>始めに渡す形。</summary>
    internal StageMeshCreateInfo Mesh()=>new(){
        Positions=[..this.Vertices.Select(static Vertex=>Vertex.Position)],Normals=[..this.Vertices.Select(static Vertex=>Vertex.Normal)],
        Tangents=[..this.Vertices.Select(static Vertex=>Vertex.Tangent)],Uvs=this.Clip.Uvs,Indices=this.Clip.Indices,
    };
}
