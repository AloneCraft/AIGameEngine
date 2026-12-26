using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;

namespace CSharpGameEngine.Effects;

/// <summary>
/// 同じ物に付けた効果の時刻を、ほかから決める。シーケンサー（<c>effect</c> のトラック）や自分の System が書く。
/// 1 度通った時刻へは、戻しても進めても、初めに通ったときと同じ絵になる。止めておけば、絵も止まる。まだ通っていない時刻へは、今の場面の値で進める。
/// 戻せるように計算の写しを取るので、付けた物 1 つごとに、最大 256 MB の GPU のメモリーを余分に使う。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,35)]
public struct EffectClock() {
    /// <summary>効果が始まってからの秒。0 以下では、何も出ない。</summary>
    public LogicalScalar Time=LogicalScalar.Zero;
    /// <summary>撮り直しの番号。変えると、通った時刻の記録を捨て、始めから今の値で進め直す。</summary>
    public uint Take=0u;
}

/// <summary>決めた時刻を、値を集める前に伝える。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
[RunsAfter(typeof(EffectSceneBegin))]
[RunsBefore(typeof(EffectSceneReady))]
internal struct EffectClockGather:ISystem {
    public void Update(Entity Entity,in EffectClock Clock,EffectServer Effects,in State State)=>Effects.SetClock(Entity,in Clock,State.FixedTickRate);
}
