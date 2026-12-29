using CSharpGameEngine.Entities;

namespace CSharpGameEngine.Effects.Tests {
    /// <summary>決まった間隔で、当たりの出来事を送る物。</summary>
    public struct Striker {
        public ulong Every;
        public Logical.Vector3 Place;
        public System.Numerics.Vector3 Normal;
        public float Power;
    }
    [SystemPhase(SystemPhase.FixedSimulation)]
    internal struct Strike:ISystem {
        public void Update(in Striker Striker,in EventWriter<Hit>Hits,in State State){
            if(State.FixedTick%Striker.Every==0ul){ Hits.Send(new(){ Place=Striker.Place,Normal=Striker.Normal,Power=Striker.Power }); }
        }
        public void Spawn(ref Transform Transform,ref Fountain Fountain){ }
        public void Spawn(ref Transform Transform,ref Puff Puff,ref Breeze Breeze){ }
        public void Spawn(ref Transform Transform,ref Parent Parent){ }
    }
    [SystemPhase(SystemPhase.Presentation)]
    [RunsBefore(typeof(EffectShowBegin))]
    internal struct TestEffectShowSetup:IWorldSystem {
        public void Update(EffectServer Effects){
            Effects.LookFrom(CSharpGameEngine.Effects.EffectInbox.Camera);
            Effects.OnShowCommit=static(_,Works)=>CSharpGameEngine.Effects.EffectInbox.Works!.AddRange(Works);
        }
    }
}

namespace CSharpGameEngine.Effects {
    /// <summary>試験での、描画の側への渡し先。</summary>
    internal static class EffectInbox {
        [ThreadStatic]internal static List<EffectWork>?Works;
        [ThreadStatic]internal static Logical.Vector3 Camera;
    }
}
