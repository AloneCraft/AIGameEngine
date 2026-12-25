using CSharpGameEngine.Entities;
using CSharpGameEngine.Kernels;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>描く側がフレームを飛ばしたときの、刻みの引き継ぎ。</summary>
public sealed class EffectBatchSpec {
    private static Transform At(float X,float Y,float Z)=>new(){ Position=new(X,Y,Z) };
    private static ulong[]TicksOf(EffectBatch Batch)=>[..Assert.Single(Batch.Works).Ticks.Select(static Tick=>Tick.Number)];

    /// <summary>描く側がフレームを飛ばしても、進めていない刻みを次へ引き継ぐ。</summary>
    [Fact]public void Take(){
        var Stage=new Stage();
        Stage.Add(At(0f,0f,0f),new Fountain());
        EffectBatch Next(EffectBatch?Before)=>new([..Stage.Frame()],Before);
        {
            //進めたフレームの刻みは、引き継がない。2 度は進めない
            var First=Next(null);
            Assert.True(First.Take());
            Assert.False(First.Take());
            var Second=Next(First);
            Assert.Equal([2ul],TicksOf(Second));
            //飛ばしたフレームの刻みは、次のフレームが古い順に引き取る。引き渡した後は、もう進めない
            var Third=Next(Second);
            Assert.Equal([2ul,3ul],TicksOf(Third));
            Assert.False(Second.Take());
            Assert.True(Third.Take());
            Assert.Equal([4ul],TicksOf(Next(Third)));
        }
    }
    [Fact]public void Fit(){
        var Stage=new Stage();
        Stage.Add(At(0f,0f,0f),new Fountain());
        EffectBatch Next(EffectBatch?Before)=>new([..Stage.Frame()],Before);
        {
            //長く止まっても、8 刻みより多くはためない
            EffectBatch?Batch=null;
            for(var Index=0;Index<20;Index++){ Batch=Next(Batch); }
            Assert.Equal(Enumerable.Range(13,8).Select(static Number=>(ulong)Number),TicksOf(Batch!));
        }
        {
            //置いたときに 1 度だけ生まれる粒は、その刻みを捨てても、残る先頭の刻みで生まれる。もうない物の粒は生まれない
            var Late=new Stage();
            var Gone=Late.Add(At(9f,0f,0f),new Fountain{ Seed=3u,Rate=0f,First=50 });
            var Kept=new Fountain{ Seed=4u,Rate=600f,First=70 };
            Late.Add(At(0f,0f,0f),Kept);
            EffectBatch?Batch=null;
            for(var Index=0;Index<30;Index++){
                if(Index==5){ Late.Remove(Gone); }
                Batch=new([..Late.Frame()],Batch);
            }
            var Work=Assert.Single(Batch!.Works);
            Assert.Equal(EffectBatch.MaximumTicks,Work.Ticks.Length);
            using var Gpu=EffectGpu.Start(Work.Program,KernelLanguage.Hlsl);
            Gpu.Advance(Work);
            var Particles=Gpu.Particles();
            //続けて生まれる分は、残った 8 刻みの 10 個ずつ。1 度だけの 70 個は、初めの刻みの 10 個の後ろの番号で、23 番目の刻みに生まれる
            Assert.Equal(70+8*10,Particles.Length);
            Assert.Equal(Enumerable.Range(10,70).Select(static Serial=>(uint)Serial),Particles.Take(70).Select(static Item=>Item.Serial));
            Assert.All(Particles.Take(70),static Item=>Assert.Equal(7f/60f,Item.Float(6),0.0001f));
        }
    }
}
