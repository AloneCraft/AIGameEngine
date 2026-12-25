using System.Numerics;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>置いた効果 1 つを、同じ C# の段で、CPU の上で 1 個ずつ動かす。GPU の置き場も、エンジンの予定表も使わない。</summary>
internal abstract class CpuParticles<TParticle> where TParticle:struct {
    internal const float Step=1f/60f;
    internal List<(uint Serial,TParticle Value)>Alive { get; private set; }=[];
    internal required uint Seed { get; init; }
    /// <summary>置いた物の場所。固定点から測る。</summary>
    internal Vector3 Origin { get; set; }
    private uint Next;
    protected uint Tick { get; private set; }
    protected EffectFrame Frame=>new(){ Step=Step,Time=(this.Tick-1u)/60f,Origin=this.Origin,Right=Vector3.UnitX,Up=Vector3.UnitY,Forward=Vector3.UnitZ };

    protected abstract ref float AgeOf(ref TParticle Value);
    protected abstract float LifeOf(in TParticle Value);
    protected abstract void Update(ref TParticle Value,ref EffectRandom Random);
    /// <summary>全部の粒を動かした後に、もう一度動かす段。</summary>
    protected virtual void Finish(List<(uint Serial,TParticle Value)>Particles){ }
    protected abstract void Bear();
    protected delegate void Birth(ref TParticle Value,ref EffectRandom Random,uint Serial);
    private readonly List<(uint Serial,TParticle Value)>Born=[];
    protected void Add(int Count,Birth Birth){
        for(var Index=0;Index<Count;Index++){
            var Serial=this.Next++;
            var Random=new EffectRandom(this.Seed,Serial);
            var Value=default(TParticle);
            Birth(ref Value,ref Random,Serial);
            this.Born.Add((Serial,Value));
        }
    }
    internal void Advance(){
        this.Tick++;
        var Left=new List<(uint Serial,TParticle Value)>();
        foreach(var (Serial,Before) in this.Alive){
            var Value=Before;
            this.AgeOf(ref Value)+=Step;
            if(!(this.AgeOf(ref Value)<this.LifeOf(in Value))){ continue; }
            var Random=new EffectRandom(this.Seed,Serial,this.Tick*256u);
            this.Update(ref Value,ref Random);
            Left.Add((Serial,Value));
        }
        this.Finish(Left);
        this.Bear();
        Left.AddRange(this.Born);
        this.Born.Clear();
        this.Alive=Left;
    }
}

internal sealed class CpuFountain:CpuParticles<Fountain.Spark> {
    internal required Fountain Effect { get; set; }
    private decimal Owed;
    protected override ref float AgeOf(ref Fountain.Spark Value)=>ref Value.Age;
    protected override float LifeOf(in Fountain.Spark Value)=>Value.Life;
    protected override void Update(ref Fountain.Spark Value,ref EffectRandom Random){
        Fountain.Forces(ref Value,this.Effect,this.Frame);
        Fountain.Move(ref Value,this.Frame,ref Random);
    }
    protected override void Bear(){
        this.Owed+=(decimal)this.Effect.Rate;
        var Whole=(int)Math.Floor(this.Owed/60m);
        this.Owed-=Whole*60m;
        this.Add(Whole,(ref Fountain.Spark Value,ref EffectRandom Random,uint _)=>Fountain.Spray(ref Value,this.Effect,this.Frame,ref Random));
        if(this.Tick==1u){ this.Add(this.Effect.First,(ref Fountain.Spark Value,ref EffectRandom Random,uint _)=>Fountain.Pop(ref Value,this.Frame,ref Random)); }
    }
}

internal sealed class CpuPuff:CpuParticles<Puff.Dust> {
    internal required Puff Effect { get; init; }
    internal required Breeze Breeze { get; init; }
    /// <summary>この刻みに来た出来事。</summary>
    internal List<Hit>Hits { get; }=[];
    protected override ref float AgeOf(ref Puff.Dust Value)=>ref Value.Age;
    protected override float LifeOf(in Puff.Dust Value)=>Value.Life;
    protected override void Update(ref Puff.Dust Value,ref EffectRandom Random)=>Puff.Drift(ref Value,this.Effect,this.Breeze,this.Frame);
    protected override void Finish(List<(uint Serial,Puff.Dust Value)>Particles){
        var Grid=new EffectGrid<Puff.Load>(16*16*16);
        foreach(var (_,Value) in Particles){ Puff.Count(Value,ref Grid); }
        for(var Index=0;Index<Particles.Count;Index++){
            var (Serial,Value)=Particles[Index];
            Puff.Press(ref Value,Grid);
            Particles[Index]=(Serial,Value);
        }
    }
    protected override void Bear(){
        foreach(var Hit in this.Hits){ this.Add(this.Effect.PerHit,(ref Puff.Dust Value,ref EffectRandom Random,uint Serial)=>Puff.Burst(ref Value,Hit,this.Frame,ref Random,Serial)); }
        this.Hits.Clear();
    }
}
