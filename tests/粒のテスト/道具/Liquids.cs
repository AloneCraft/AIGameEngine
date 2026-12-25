using CSharpGameEngine.Entities;

namespace CSharpGameEngine.Effects.Tests {
    internal sealed partial class Stage {
        internal Entity Add(in Transform Transform,in Liquid Effect)=>this.World.Create(Transform,Effect);
        internal Entity Add(in Transform Transform,in LiquidSource Source)=>this.World.Create(Transform,Source);
        internal Entity Add(in Transform Transform,in Tub Effect)=>this.World.Create(Transform,Effect);
    }
    /// <summary>水を置けるようにする。</summary>
    [SystemPhase(SystemPhase.FixedSimulation)]
    internal struct LiquidKinds:IWorldSystem {
        public void Update(in State State){ }
        public void Spawn(ref Transform Transform,ref Liquid Effect){ }
        public void Spawn(ref Transform Transform,ref LiquidSource Source){ }
        public void Spawn(ref Transform Transform,ref Tub Effect){ }
    }
}
