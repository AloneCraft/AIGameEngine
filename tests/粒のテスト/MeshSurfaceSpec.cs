using System.Numerics;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>粒を出すための、形の表面。</summary>
public sealed class MeshSurfaceSpec {
    /// <summary>広さが 9 対 1 の、2 枚の三角形。1 枚目は上、2 枚目は +X を向く。</summary>
    internal static EffectTriangles Tent(Vector3 Place)=>new(
        [new(0f,0f,0f),new(0f,0f,3f),new(3f,0f,0f),new(5f,0f,0f),new(5f,1f,0f),new(5f,0f,1f)],[0,1,2,3,4,5],Place,Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ);
    internal static MeshSurface Read(Around Around,uint[]?Last=null){
        var Scene=new EffectScene();
        Scene.Begin(Around,1ul,60);
        var Near=new EffectNear(default,new EffectFrame(),1f);
        return new(new EffectTable(MeshSurface.Gather(Scene,in Near,Last??[])));
    }
    [Fact]public void Pick(){
        {
            //広さに比例して選び、面の上に乗り、面の外を向く
            var Tree=Read(new(){ Mesh=Tent(new(10f,0f,0f)) });
            const int Count=20000;
            var (Large,Middle)=(0,Vector3.Zero);
            for(var Serial=0u;Serial<Count;Serial++){
                var Random=new EffectRandom(3u,Serial);
                var Spot=Tree.Pick(ref Random);
                var Local=Spot.Position-new Vector3(10f,0f,0f);
                if(Local.X<4f){
                    Large++;
                    Middle+=Local;
                    Assert.True(Vector3.Distance(Spot.Normal,Vector3.UnitY)<1e-4f,$"{Spot.Normal}");
                    Assert.True(MathF.Abs(Local.Y)<1e-4f&&Local.X>=-1e-4f&&Local.Z>=-1e-4f&&Local.X+Local.Z<=3.0001f,$"{Local}");
                }else{
                    Assert.True(Vector3.Distance(Spot.Normal,Vector3.UnitX)<1e-4f,$"{Spot.Normal}");
                }
            }
            Assert.InRange(Large/(float)Count,0.885f,0.915f);
            Assert.True(Vector3.Distance(Middle/Large,new(1f,0f,1f))<0.03f,$"{Middle/Large}");
        }
        {
            //回して広げた形では、場所も向きも一緒に変わる
            var Turned=Tent(Vector3.Zero) with{ Right=Vector3.UnitY*2f,Up=-Vector3.UnitX*2f };
            var Random=new EffectRandom(3u,1u);
            var Spot=Read(new(){ Mesh=Turned }).Pick(ref Random);
            Assert.True(MathF.Abs(MathF.Abs(Spot.Normal.X+Spot.Normal.Y)-1f)<1e-4f);
        }
        {
            //形がなければ、向きが 0 になる。乱数の進み方は、形があるときと同じ
            var (With,Without)=(new EffectRandom(3u,1u),new EffectRandom(3u,1u));
            Read(new(){ Mesh=Tent(default) }).Pick(ref With);
            Assert.Equal(Vector3.Zero,default(MeshSurface).Pick(ref Without).Normal);
            Assert.Equal(With.Turn,Without.Turn);
        }
    }
    [Fact]public void Gather(){
        //動かなければ前の語を使い、動けば作り直す
        var Scene=new EffectScene();
        var Tent=MeshSurfaceSpec.Tent(default);
        var Near=new EffectNear(default,new EffectFrame(),1f);
        Scene.Begin(new Around{ Mesh=Tent },1ul,60);
        var First=MeshSurface.Gather(Scene,in Near,[]);
        Assert.Same(First,MeshSurface.Gather(Scene,in Near,First));
        Scene.Begin(new Around{ Mesh=Tent with{ Place=Vector3.UnitX } },2ul,60);
        Assert.NotSame(First,MeshSurface.Gather(Scene,in Near,First));
    }
}
