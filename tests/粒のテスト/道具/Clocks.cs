using CSharpGameEngine.Entities;

namespace CSharpGameEngine.Effects.Tests {
    internal sealed partial class Stage {
        internal Entity Add(in Transform Transform,in Fountain Effect,in EffectClock Clock)=>this.World.Create(Transform,Effect,Clock);
        internal Entity Add(in Transform Transform,in Puff Effect,in Breeze Breeze,in EffectClock Clock)=>this.World.Create(Transform,Effect,Breeze,Clock);
        internal Entity Add(in Transform Transform,in Steam Effect,in EffectClock Clock)=>this.World.Create(Transform,Effect,Clock);
        internal Entity Add(in Transform Transform,in Liquid Effect,in EffectClock Clock)=>this.World.Create(Transform,Effect,Clock);
        internal Entity Add(in Transform Transform,in Fireflies Effect,in EffectClock Clock)=>this.World.Create(Transform,Effect,Clock);
        /// <summary>始めから <paramref name="Tick"/> 刻み進んだ時刻に合わせる。60 分の 1 秒は割り切れないので、少し小さい値になる。</summary>
        internal void Turn(Entity Entity,int Tick,uint Take=0u)=>
            Assert.True(this.World.TrySetComponent(Entity,new EffectClock{ Time=LogicalScalar.FromInt64(Tick)/LogicalScalar.FromInt64(60),Take=Take }));
    }
    /// <summary>時刻を外から決める効果を置けるようにする。</summary>
    [SystemPhase(SystemPhase.FixedSimulation)]
    internal struct ClockKinds:IWorldSystem {
        public void Update(in State State){ }
        public void Spawn(ref Transform Transform,ref Fountain Effect,ref EffectClock Clock){ }
        public void Spawn(ref Transform Transform,ref Puff Effect,ref Breeze Breeze,ref EffectClock Clock){ }
        public void Spawn(ref Transform Transform,ref Steam Effect,ref EffectClock Clock){ }
        public void Spawn(ref Transform Transform,ref Liquid Effect,ref EffectClock Clock){ }
        public void Spawn(ref Transform Transform,ref Fireflies Effect,ref EffectClock Clock){ }
    }
}
