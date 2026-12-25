using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Kernels;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>粒が読む水。</summary>
public sealed class WaterFieldSpec {
    public static TheoryData<KernelLanguage>Languages=>[KernelLanguage.Hlsl,KernelLanguage.Wgsl,KernelLanguage.Glsl];
    private const int Side=40;
    private const float Cell=0.25f;
    /// <summary>+X へ流れ、真ん中の崖で 2 m 落ちる川。奥ほど深い。先頭のますは (-5,0,-5)。</summary>
    private static EffectWater River(){
        var (Surface,Depth,SpeedR,SpeedF)=(new float[Side*Side],new float[Side*Side],new float[Side*Side],new float[Side*Side]);
        for(var Row=0;Row<Side;Row++){
            for(var Column=0;Column<Side;Column++){
                var At=Row*Side+Column;
                Surface[At]=-2f;
                Depth[At]=0.5f;
                SpeedR[At]=1f;
                if(Column<20){
                    Surface[At]=0.3f;
                    Depth[At]=0.3f*(Row+1)/Side;
                    SpeedR[At]=2f;
                }
            }
        }
        return new(new(-5f,0f,-5f),Cell,Side,Side,Surface,Depth,SpeedR,SpeedF);
    }
    private static WaterField Read(EffectWater?Water,float Reach=20f,Vector3 Origin=default){
        var Scene=new EffectScene();
        Scene.Begin(null,1ul,60);
        if(Water is not null){ Scene.Add(Water); }
        var Near=new EffectNear(default,new(){ Origin=Origin },Reach);
        return new(new EffectTable(WaterField.Gather(Scene,in Near,[])));
    }

    [Fact]public void At(){
        {
            //ますの間はなめらかにつなぎ、範囲の外と、水のない場面では、深さが 0
            var Water=Read(River());
            var Upper=Water.At(new(-3f,9f,-5f+Cell*19.5f));
            Assert.InRange(Upper.Height,0.2999f,0.3001f);
            Assert.InRange(Upper.Depth,0.3f*20.5f/Side-1e-4f,0.3f*20.5f/Side+1e-4f);
            Assert.Equal(new Vector3(2f,0f,0f),Upper.Velocity);
            Assert.InRange(Water.At(new(2f,0f,0f)).Height,-2.0001f,-1.9999f);
            Assert.Equal(0f,Water.At(new(-5.1f,0f,0f)).Depth);
            Assert.Equal(0f,Read(null).At(Vector3.Zero).Depth);
            Assert.Equal(0f,default(WaterField).At(Vector3.Zero).Depth);
        }
        {
            //届く所だけを写しても、同じ答えになる
            var Water=Read(River(),1f,new(-3f,0f,1f));
            Assert.InRange(Water.At(new(-3f,0f,1f)).Height,0.2999f,0.3001f);
            Assert.Equal(0f,Water.At(new(2f,0f,1f)).Depth);
        }
    }
    [Fact]public void Fall(){
        {
            //崖の下だけを、水の多い所ほど多く選ぶ。静かな水には、落ちる所がない
            var Water=Read(River());
            var (Front,Back)=(0,0);
            for(var Serial=0u;Serial<4000u;Serial++){
                var Random=new EffectRandom(5u,Serial);
                var Spot=Water.Fall(ref Random);
                Assert.InRange(Spot.Position.X,-0.001f,0.001f);
                Assert.InRange(Spot.Position.Y,-2.001f,-1.999f);
                Assert.InRange(Spot.Drop,2f,2.3f);
                Assert.InRange(Spot.Velocity.Y,-6.8f,-6.2f);
                Assert.Equal(2f,Spot.Velocity.X);
                if(Spot.Position.Z<0f){ Front++; }else{ Back++; }
            }
            //奥の半分は、深さの合計が手前の約 3 倍
            Assert.InRange(Back/(float)Front,2.5f,3.6f);
        }
        {
            var Still=new float[4];
            var Random=new EffectRandom(5u,1u);
            Assert.Equal(0f,Read(new(Logical.Vector3.Zero,1f,2,2,Still,[1f,1f,1f,1f],Still,Still)).Fall(ref Random).Drop);
            Assert.Equal(0f,default(WaterField).Fall(ref Random).Drop);
        }
    }

    private sealed class CpuSpray:CpuParticles<Spray.Drop> {
        internal required Spray Effect { get; init; }
        internal required WaterField Water { get; init; }
        protected override ref float AgeOf(ref Spray.Drop Value)=>ref Value.Age;
        protected override float LifeOf(in Spray.Drop Value)=>Value.Life;
        protected override void Update(ref Spray.Drop Value,ref EffectRandom Random)=>Spray.Move(ref Value,this.Water,this.Frame);
        protected override void Bear()=>this.Add((int)this.Effect.Rate/60,(ref Spray.Drop Value,ref EffectRandom Random,uint _)=>Spray.Rise(ref Value,this.Water,ref Random));
    }
    [Theory,MemberData(nameof(Languages))]public void Splash(KernelLanguage Language){
        //滝の下から上がり、水面に落ちて消える GPU のしぶきが、CPU の粒と同じ
        var Around=new Around{ Waters={ River() } };
        Tests.Stage.Surround(Around);
        try{
            var Spray=new Spray{ Seed=31u };
            var Stage=new Stage();
            Stage.Add(new(){ Position=Logical.Vector3.Zero },Spray);
            var Cpu=new CpuSpray{ Seed=31u,Effect=Spray,Water=Read(River(),Spray.Reach) };
            using var Gpu=EffectGpu.Start(SprayEffect.Program,Language);
            for(var Tick=0;Tick<60;Tick++){
                Gpu.Advance(Assert.Single(Stage.Frame()));
                Cpu.Advance();
            }
            var Found=Gpu.Particles().ToDictionary(static Item=>Item.Serial,static Item=>MemoryMarshal.Cast<uint,Spray.Drop>(Item.Words)[0]);
            Assert.InRange(Found.Count,200,700);
            //水面をかすめる粒は、丸めで 1 刻みずれることがある
            var Wet=Cpu.Alive.Where(static Item=>Item.Value.Age<Item.Value.Life).ToArray();
            Assert.InRange(Wet.Count(Item=>!Found.ContainsKey(Item.Serial)),0,4);
            Assert.InRange(Found.Count-Wet.Length,-4,4);
            foreach(var (Serial,Wanted) in Wet){
                if(!Found.TryGetValue(Serial,out var Drop)){ continue; }
                Assert.True(Vector3.Distance(Wanted.Position,Drop.Position)<0.005f,$"粒 {Serial}: CPU は {Wanted.Position}、GPU は {Drop.Position}");
                //川の両端より外では、落ち続ける
                Assert.True(Drop.Position.Y>-2.01f||MathF.Abs(Drop.Position.Z)>4.7f,$"{Drop.Position}");
            }
        }finally{ Tests.Stage.Surround(null); }
    }
}
