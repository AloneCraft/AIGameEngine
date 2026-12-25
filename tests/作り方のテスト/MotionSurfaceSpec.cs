using System.Numerics;
using CSharpGameEngine.Recipes.Cook;

namespace CSharpGameEngine.Recipes.Tests;

/// <summary>動く点から求め直した、面の向き。</summary>
public sealed class MotionSurfaceSpec {
    private static MotionClip Bake(string Json){
        using var Kitchen=new Kitchen();
        return MotionClip.Read(new MemoryStream(Kitchen.Bake(Json).Values.Single()));
    }
    [Fact]public void Move(){
        {
            //箱の面は、外を向き、角は丸くならない
            var Surface=new MotionSurface(Bake("""{"recipe":"Slide","seconds":1}"""));
            Surface.Move(0.5f);
            var Center=Surface.Vertices.Aggregate(Vector3.Zero,static (Sum,Vertex)=>Sum+Vertex.Position)/Surface.Vertices.Length;
            Assert.InRange(Vector3.Distance(Center,new(1f,0.5f,0.5f)),0f,0.005f);
            foreach(var Vertex in Surface.Vertices){
                var Away=Vertex.Position-Center;
                Assert.InRange(Vector3.Dot(Vertex.Normal,Away),0.49f,0.51f);
                Assert.InRange(MathF.Max(MathF.Abs(Vertex.Normal.X),MathF.Max(MathF.Abs(Vertex.Normal.Y),MathF.Abs(Vertex.Normal.Z))),0.999f,1.001f);
                Assert.InRange(MathF.Abs(Vector3.Dot(Vertex.Normal,new(Vertex.Tangent.X,Vertex.Tangent.Y,Vertex.Tangent.Z))),0f,1e-3f);
            }
        }
        {
            //はためく旗では、どの向きも長さ 1 で、隣の点と大きく違わない
            var Surface=new MotionSurface(Bake("""{"recipe":"Flag","seconds":1}"""));
            var Still=Surface.Vertices.Select(static Vertex=>Vertex.Normal).ToArray();
            Assert.All(Still,static Normal=>Assert.InRange(Vector3.Dot(Normal,-Vector3.UnitZ),0.999f,1.001f));
            Surface.Move(0.9f);
            var Turned=0;
            for(var Point=0;Point<Surface.Vertices.Length;Point++){
                Assert.InRange(Surface.Vertices[Point].Normal.Length(),0.999f,1.001f);
                if(Vector3.Dot(Surface.Vertices[Point].Normal,Still[Point])<0.95f){ Turned++; }
            }
            Assert.InRange(Turned,50,Surface.Vertices.Length);
        }
    }
}
