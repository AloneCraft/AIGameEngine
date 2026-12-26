using System.Numerics;
using CSharpGameEngine.Rendering.Pipeline;

namespace CSharpGameEngine.Drawing.Tests;

/// <summary>試験で描く形。頂点の並びは、製品の 48 バイトの頂点と同じ。</summary>
internal sealed record Shape(StageVirtualGeometryVertex[]Vertices,uint[]Indices) {
    /// <summary>原点を中心とする、半径 1 の球。</summary>
    internal static Shape Sphere(int Around=192,int Down=96)=>Grid(Around,Down,static (U,V)=>{
        var (Sin,Cos)=MathF.SinCos(U*MathF.Tau);
        var (Ring,Height)=MathF.SinCos(V*MathF.PI);
        Vector3 Point=new(Cos*Ring,Height,Sin*Ring);
        return (Point,Point);
    });

    /// <summary>Y 軸に沿う、半径 <paramref name="Radius"/>、長さ 4 の筒。両端は半球で閉じる。</summary>
    internal static Shape Capsule(float Radius)=>Grid(96,192,(U,V)=>{
        var (Sin,Cos)=MathF.SinCos(U*MathF.Tau);
        var Turn=Math.Clamp(V*4f,0f,1f)*MathF.PI*0.5f+Math.Clamp(V*4f-3f,0f,1f)*MathF.PI*0.5f;
        var Middle=2f-4f*Math.Clamp(V*2f-0.5f,0f,1f);
        var (Ring,Height)=MathF.SinCos(Turn);
        Vector3 Normal=new(Cos*Ring,Height,Sin*Ring);
        return (Normal*Radius+new Vector3(0f,Middle,0f),Normal);
    });

    /// <summary>上を向いた、一辺 2 の板。</summary>
    internal static Shape Plane()=>Grid(1,1,static (U,V)=>(new(U*2f-1f,0f,V*2f-1f),Vector3.UnitY));

    private static Shape Grid(int Across,int Down,Func<float,float,(Vector3 Point,Vector3 Normal)>At){
        var Vertices=new StageVirtualGeometryVertex[(Across+1)*(Down+1)];
        var Indices=new List<uint>(Across*Down*6);
        for(var Row=0;Row<=Down;Row++){
            for(var Column=0;Column<=Across;Column++){
                var (U,V)=((float)Column/Across,(float)Row/Down);
                var (Point,Normal)=At(U,V);
                var Side=Vector3.UnitY;
                if(MathF.Abs(Normal.Y)>0.9f){ Side=Vector3.UnitX; }
                Vertices[Row*(Across+1)+Column]=new(){ Position=Point,Normal=Normal,Tangent=new(Vector3.Normalize(Vector3.Cross(Normal,Side)),1f),Uv=new(U,V) };
                if(Row==Down||Column==Across){ continue; }
                var First=(uint)(Row*(Across+1)+Column);
                var Next=First+(uint)Across+1;
                Indices.AddRange([First,Next,First+1,First+1,Next,Next+1]);
            }
        }
        return new(Vertices,[..Indices]);
    }

    /// <summary>
    /// 2 本の骨で曲げる。Y が 0 より上の側だけが、原点を通る Z 軸の周りに <paramref name="Angle"/> だけ回る。境目の 1 m では、2 つの骨の重みが混ざる。
    /// 製品の GPU の計算と同じ、行列の重み付きの和を使う。
    /// </summary>
    internal Shape Bend(float Angle){
        var Turn=Matrix4x4.CreateRotationZ(Angle);
        return this with{ Vertices=[..this.Vertices.Select(Vertex=>{
            var Weight=Math.Clamp(Vertex.Position.Y+0.5f,0f,1f);
            var Skin=Matrix4x4.Lerp(Matrix4x4.Identity,Turn,Weight);
            Vertex.Position=Vector3.Transform(Vertex.Position,Skin);
            Vertex.Normal=Vector3.Normalize(Vector3.TransformNormal(Vertex.Normal,Skin));
            return Vertex;
        })] };
    }
}
