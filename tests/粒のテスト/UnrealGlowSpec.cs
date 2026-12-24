using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Kernels;
using UnrealParticles;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>tools/UnrealImport がゲームへ写す効果。取り込みが書く値の全部を使って、CPU の答えと比べる。</summary>
public sealed class UnrealGlowSpec {
    public static TheoryData<KernelLanguage>Languages=>EffectScheduleSpec.Languages;

    [Theory,MemberData(nameof(Languages))]public void Move(KernelLanguage Language){
        foreach(var IsRound in new[]{ false,true }){
            var Stage=new Stage();
            var Glow=new UnrealGlow{
                Rate=150f,Burst=40,Seed=5u,Life=0.9f,LifeJitter=0.4f,Speed=3f,SpeedJitter=0.3f,Spread=0.4f,Scatter=0.2f,Area=new(0.5f,0.1f,0.3f),RoundArea=IsRound,
                Gravity=2f,Drag=0.8f,Turbulence=1.5f,TurbulenceDetail=1.2f,Attraction=0.6f,Vortex=0.9f,
                Size=new(){ Keys="0 0.02, 0.3 0.2, 1 0",High="0 0.04, 0.3 0.4, 1 0.1" },Color=new(){ Keys="0 8 4 1, 0.5 1 2 3, 1 0 0 0" },Opacity=new(){ Keys="0 0, 0.2 1, 1 0" }
            };
            Stage.Add(new Transform(),Glow);
            var Cpu=new CpuGlow{ Seed=5u,Effect=Glow };
            using var Gpu=EffectGpu.Start(UnrealGlowEffect.Program,Language);
            EffectWork Work=null!;
            for(var Tick=0;Tick<50;Tick++){
                Work=Assert.Single(Stage.Frame());
                Gpu.Advance(Work);
                Cpu.Advance();
            }
            var (Wanted,Found)=(Cpu.Alive.OrderBy(static Item=>Item.Serial).ToArray(),Gpu.Particles());
            Assert.InRange(Wanted.Length,60,250);
            Assert.Equal(Wanted.Select(static Item=>Item.Serial),Found.Select(static Item=>Item.Serial));
            for(var Index=0;Index<Wanted.Length;Index++){
                var Values=MemoryMarshal.Cast<UnrealGlow.Grain,float>(MemoryMarshal.CreateReadOnlySpan(ref Wanted[Index].Value,1));
                for(var Word=0;Word<Values.Length;Word++){ Assert.InRange(Found[Index].Float(Word),Values[Word]-0.004f,Values[Word]+0.004f); }
            }
            //寿命の途中でふくらむ大きさが、描く板に出る。始めと終わりの値だけなら 0.1 を超えない
            Assert.InRange(Gpu.Draw(Work).Max(static Item=>Item.Value.Size),0.25f,0.4f);
        }
    }
}

internal sealed class CpuGlow:CpuParticles<UnrealGlow.Grain> {
    internal required UnrealGlow Effect { get; init; }
    private float Owed;
    protected override ref float AgeOf(ref UnrealGlow.Grain Value)=>ref Value.Age;
    protected override float LifeOf(in UnrealGlow.Grain Value)=>Value.Life;
    protected override void Update(ref UnrealGlow.Grain Value,ref EffectRandom Random)=>UnrealGlow.Move(ref Value,this.Effect,this.Frame);
    protected override void Bear(){
        this.Owed+=this.Effect.Rate;
        var Whole=(int)(this.Owed/60f);
        this.Owed-=Whole*60f;
        this.Add(Whole,(ref UnrealGlow.Grain Value,ref EffectRandom Random,uint _)=>UnrealGlow.Spray(ref Value,this.Effect,this.Frame,ref Random));
        if(this.Tick==1u){ this.Add(this.Effect.Burst,(ref UnrealGlow.Grain Value,ref EffectRandom Random,uint _)=>UnrealGlow.Pop(ref Value,this.Effect,this.Frame,ref Random)); }
    }
}
internal sealed partial class Stage {
    internal Entity Add(in Transform Transform,in UnrealGlow Glow)=>this.World.Create(Transform,Glow);
}
/// <summary>置ける組を、生成器に知らせる。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct GlowSpawner:ISystem {
    public void Update(in UnrealGlow Glow){ }
    public void Spawn(ref Transform Transform,ref UnrealGlow Glow){ }
}
