using CSharpGameEngine.Entities;

namespace CSharpGameEngine.Effects;

// 効果の System が、順番を決めるのに使う名前。ゲームでは Windows の側にある。焼く道具では世界を動かさないので、中身は要らない。
[SystemPhase(SystemPhase.PostPhysics)]
internal struct EffectSceneBegin:IWorldSystem {
    public void Update(){ }
    /// <summary>場所を調べる共通の処理が、この 2 つの部品を読む。</summary>
    public void Spawn(ref Transform Transform,ref Parent Parent){ }
}
[SystemPhase(SystemPhase.Presentation)]
internal struct EffectShowBegin:IWorldSystem {
    public void Update(){ }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(EffectShowBegin))]
internal struct EffectShowCommit:IWorldSystem {
    public void Update(){ }
}
