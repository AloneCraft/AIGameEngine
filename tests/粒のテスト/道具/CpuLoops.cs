using System.Numerics;
using CSharpGameEngine.Entities;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>
/// 状態を持たない粒を、同じ C# の段で、CPU の上で作る。GPU の側は番号と時刻から歳を割り算で求める。
/// こちらは、1 刻みずつ粒を生んで歳を取らせる、違う道で同じ答えを出す。
/// </summary>
internal static class CpuLoops {
    internal delegate EffectSprite Made(float Age,uint Serial,uint Seed);

    /// <param name="Life">寿命の刻み。</param>
    /// <param name="Ticks">置いてから進んだ刻み。</param>
    /// <param name="Place">描画空間での、置いた物の場所。</param>
    internal static EffectSprite[]Sprites(int Count,int Life,int Ticks,float Alpha,uint Seed,Vector3 Place,Made Make){
        var Alive=new (uint Serial,int Age)?[Count];
        for(var Tick=0;Tick<Ticks;Tick++){
            for(var Part=0;Part<Count;Part++){
                if(Alive[Part] is { } Old){
                    Alive[Part]=(Old.Serial,Old.Age+1);
                    if(Old.Age+1==Life){ Alive[Part]=(Old.Serial+(uint)Count,0); }
                }else if(Tick>=(int)Math.Floor((decimal)Part*Life/Count)){
                    Alive[Part]=((uint)Part,0);
                }
            }
        }
        return [..Alive.Select(Item=>{
            if(Item is not { } Found){ return default; }
            var Sprite=Make((Found.Age+Alpha)/60f,Found.Serial,Seed);
            Sprite.Position+=Place;
            return Sprite;
        })];
    }
    private static EffectFrame Frame=>new(){ Step=1f/60f,Right=Vector3.UnitX,Up=Vector3.UnitY,Forward=Vector3.UnitZ };
    /// <param name="Anchor">置いた物の世界の場所。</param>
    internal static Made Of(Fireflies Effect,Vector3 Anchor)=>(Age,Serial,Seed)=>{
        var Placed=Frame;
        Placed.Anchor=new(Anchor.X,Anchor.Y,Anchor.Z);
        var Random=new EffectRandom(Seed,Serial);
        var Fly=Fireflies.Wander(Age,Serial,Effect,Placed,ref Random);
        Random=new(Seed,Serial,192u);
        return Fireflies.Glow(Fly,Effect,ref Random);
    };
    internal static Made Of(Mist Effect)=>(Age,Serial,Seed)=>{
        var Random=new EffectRandom(Seed,Serial);
        return Mist.Draw(Mist.Flow(Age,Effect,Frame,ref Random));
    };
    /// <summary>板が同じ順で、値も近いことを確かめる。大きさ 0 の板は、値を見ない。</summary>
    internal static void AssertSame(EffectSprite[]Wanted,EffectSprite[]Found,float Tolerance=0.002f){
        Assert.Equal(Wanted.Length,Found.Length);
        for(var Index=0;Index<Wanted.Length;Index++){
            var Left=System.Runtime.InteropServices.MemoryMarshal.Cast<EffectSprite,float>(Wanted.AsSpan(Index,1));
            var Right=System.Runtime.InteropServices.MemoryMarshal.Cast<EffectSprite,float>(Found.AsSpan(Index,1));
            for(var Word=0;Word<Left.Length;Word++){
                Assert.True(MathF.Abs(Left[Word]-Right[Word])<=Tolerance*MathF.Max(1f,MathF.Abs(Left[Word])),$"板 {Index} の語 {Word}: CPU は {Left[Word]}、GPU は {Right[Word]}");
            }
        }
    }
    /// <summary><paramref name="Found"/> を、いちばん近い場所の <paramref name="Wanted"/> の順に並べ直す。1 枚は 1 度しか使わない。</summary>
    internal static EffectSprite[]Matched(EffectSprite[]Wanted,EffectSprite[]Found){
        var Left=Found.ToList();
        return [..Wanted.Take(Left.Count).Select(Item=>{
            var Near=Left.MinBy(Other=>Vector3.DistanceSquared(Item.Position,Other.Position));
            Left.Remove(Near);
            return Near;
        })];
    }
}

internal sealed partial class Stage {
    internal Entity Add(in Transform Transform,in Fireflies Fireflies)=>this.World.Create(Transform,Fireflies);
    internal Entity Add(in Transform Transform,in Mist Mist)=>this.World.Create(Transform,Mist);
    internal Entity Add(in Transform Transform,in Lamp Lamp)=>this.World.Create(Transform,Lamp);
    internal Entity Add(in Transform Transform,in Cloud Cloud)=>this.World.Create(Transform,Cloud);
    internal void Set(Entity Entity,in Fireflies Value)=>Assert.True(this.World.TrySetComponent(Entity,Value));
}
/// <summary>置ける組を、生成器に知らせる。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct LoopSpawner:ISystem {
    public void Update(in Fireflies Fireflies){ }
    public void Spawn(ref Transform Transform,ref Fireflies Fireflies){ }
    public void Spawn(ref Transform Transform,ref Mist Mist){ }
    public void Spawn(ref Transform Transform,ref Lamp Lamp){ }
    public void Spawn(ref Transform Transform,ref Cloud Cloud){ }
}
