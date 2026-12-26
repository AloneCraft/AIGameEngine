using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Kernels;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>場面の風。</summary>
public sealed class WindSpec {
    public static TheoryData<KernelLanguage>Languages=>[KernelLanguage.Hlsl,KernelLanguage.Wgsl,KernelLanguage.Glsl];
    private static EffectWind Of(WindShape Shape,Vector3 Direction,float Speed,float Gust=0f)=>new(Shape,Logical.Vector3.Zero,Direction,Speed,4f,Gust,2f);
    private static uint[]Collect(EffectScene Scene,float Reach=10f,Vector3 Origin=default){
        var Near=new EffectNear(default,new(){ Origin=Origin },Reach);
        return Wind.Gather(Scene,in Near,[]);
    }
    private static Wind Read(params EffectWind[]Winds){
        var Scene=new EffectScene();
        Scene.Begin(null,90ul,60);
        foreach(var Item in Winds){ Scene.Add(in Item); }
        return new(new EffectTable(Collect(Scene)));
    }

    [Fact]public void At(){
        {
            //場面の全部に吹く風と、風のない場面
            Assert.Equal(new Vector3(0f,0f,3f),Read(Of(WindShape.Everywhere,Vector3.UnitZ,3f)).At(new(50f,0f,0f)));
            Assert.Equal(Vector3.Zero,Read().At(Vector3.Zero));
            Assert.Equal(Vector3.Zero,default(Wind).At(Vector3.Zero));
        }
        {
            //半径の中だけの風は、縁へ向かって弱くなり、外では 0
            var Fan=Read(Of(WindShape.Within,Vector3.UnitX,6f));
            Assert.InRange(Fan.At(Vector3.Zero).X,5.99f,6.01f);
            Assert.InRange(Fan.At(new(0f,2f,0f)).X,2.99f,3.01f);
            Assert.Equal(Vector3.Zero,Fan.At(new(0f,4.1f,0f)));
        }
        {
            //外へ吹く風、吸い込む風、軸のまわりを回る風
            var Burst=Read(Of(WindShape.Burst,Vector3.UnitZ,6f)).At(new(0f,2f,0f));
            Assert.True(Vector3.Distance(Burst,new(0f,3f,0f))<0.01f);
            var Pull=Read(Of(WindShape.Burst,Vector3.UnitZ,-6f)).At(new(0f,2f,0f));
            Assert.True(Vector3.Distance(Pull,new(0f,-3f,0f))<0.01f);
            var Swirl=Read(Of(WindShape.Swirl,Vector3.UnitY,6f));
            Assert.True(Vector3.Distance(Swirl.At(new(2f,0f,0f)),new(0f,0f,-3f))<0.01f);
            Assert.True(Vector3.Distance(Swirl.At(new(0f,0f,2f)),new(3f,0f,0f))<0.01f);
        }
        {
            //2 つの風は足し合わさる。乱れは、平均では吹く向きを変えない
            Assert.Equal(new Vector3(1f,0f,2f),Read(Of(WindShape.Everywhere,Vector3.UnitX,1f),Of(WindShape.Everywhere,Vector3.UnitZ,2f)).At(new(3f,1f,2f)));
            var Rough=Read(Of(WindShape.Everywhere,Vector3.UnitX,5f,0.5f));
            var Places=Enumerable.Range(0,4000).Select(Index=>Rough.At(new(Index%20*1.7f,Index/20%20*1.3f,Index/400*1.9f))).ToArray();
            var Middle=Places.Aggregate(Vector3.Zero,static (Sum,Item)=>Sum+Item)/Places.Length;
            Assert.True(Vector3.Distance(Middle,new(5f,0f,0f))<0.5f,$"{Middle}");
            Assert.InRange(Places.Average(Item=>Vector3.Distance(Item,Middle)),0.5f,5f);
        }
    }
    [Fact]public void Gather(){
        //届かない風は入らず、多すぎるときは近い風が残る
        var Scene=new EffectScene();
        Scene.Begin(null,1ul,60);
        Scene.Add(Of(WindShape.Within,Vector3.UnitX,1f) with{ Place=new(100f,0f,0f) });
        Assert.Empty(Collect(Scene));
        Assert.NotEmpty(Collect(Scene,200f));
        for(var Index=0;Index<40;Index++){ Scene.Add(Of(WindShape.Within,Vector3.UnitX,1f) with{ Place=new(40-Index,0f,0f) }); }
        var Many=new Wind(new EffectTable(Collect(Scene,100f)));
        Assert.True(Many.At(new(1f,0f,0f)).X>1f);
        Assert.Equal(Vector3.Zero,Many.At(new(39f,0f,0f)));
    }

    private sealed class CpuLeaves:CpuParticles<Leaves.Leaf> {
        internal required Leaves Effect { get; init; }
        internal required MeshSurface Tree { get; init; }
        internal required Around Around { get; init; }
        protected override ref float AgeOf(ref Leaves.Leaf Value)=>ref Value.Age;
        protected override float LifeOf(in Leaves.Leaf Value)=>Value.Life;
        protected override void Update(ref Leaves.Leaf Value,ref EffectRandom Random){
            var Scene=new EffectScene();
            Scene.Begin(this.Around,this.Tick-1u,60);
            foreach(var Item in this.Around.Winds){ Scene.Add(in Item); }
            Leaves.Blow(ref Value,new(new EffectTable(Collect(Scene,this.Effect.Reach))),this.Frame);
        }
        protected override void Bear()=>this.Add((int)this.Effect.Rate/60,(ref Leaves.Leaf Value,ref EffectRandom Random,uint _)=>Leaves.Shed(ref Value,this.Tree,ref Random));
    }
    [Theory,MemberData(nameof(Languages))]public void Blow(KernelLanguage Language){
        //形の表面から出て風に流れる GPU の粒が、CPU の粒と同じ
        var Around=new Around{ Mesh=MeshSurfaceSpec.Tent(new(1f,2f,0f)) };
        Around.Winds.AddRange([Of(WindShape.Everywhere,Vector3.UnitX,3f,0.5f),Of(WindShape.Burst,default,5f,0.2f),Of(WindShape.Swirl,Vector3.UnitY,4f)]);
        Tests.Stage.Surround(Around);
        try{
            var Leaves=new Leaves{ Seed=21u };
            var Stage=new Stage();
            Stage.Add(new(){ Position=Logical.Vector3.Zero },Leaves);
            var Cpu=new CpuLeaves{ Seed=21u,Effect=Leaves,Around=Around,Tree=MeshSurfaceSpec.Read(Around) };
            using var Gpu=EffectGpu.Start(LeavesEffect.Program,Language);
            for(var Tick=0;Tick<60;Tick++){
                Gpu.Advance(Assert.Single(Stage.Frame()));
                Cpu.Advance();
            }
            var Found=Gpu.Particles();
            Assert.InRange(Found.Length,300,600);
            Assert.Equal(Cpu.Alive.OrderBy(static Item=>Item.Serial).Select(static Item=>Item.Serial),Found.Select(static Item=>Item.Serial));
            foreach(var (Wanted,Mine) in Cpu.Alive.OrderBy(static Item=>Item.Serial).Zip(Found)){
                var Leaf=MemoryMarshal.Cast<uint,Leaves.Leaf>(Mine.Words)[0];
                Assert.True(Vector3.Distance(Wanted.Value.Position,Leaf.Position)<0.005f,$"粒 {Wanted.Serial}: CPU は {Wanted.Value.Position}、GPU は {Leaf.Position}");
                Assert.True(Vector3.Distance(Wanted.Value.Normal,Leaf.Normal)<0.001f);
            }
        }finally{ Tests.Stage.Surround(null); }
    }
}
